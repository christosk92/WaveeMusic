// ── Entities/Store.Lists.cs — SHELL with a CORE gate (owner L1, wave D2; plan §3.2) ──────────────────────────────────
//
// LISTS ON DISK (docs/plans/wavee/cache-integrity-and-playlist-diff-implementation.md §3.2). Until wave D2 a playlist's
// membership, the account's rootlist and the revision each was answered at never reached the file, so every launch
// re-read every playlist a surface showed, in full, and a `/diff` across launches was impossible (plan §1.2: session
// a7ce5209, ~30 full `GET /playlist/v2/playlist/{id}` three minutes after the previous launch, zero diffs). This named
// partial of Store.cs is the whole of it:
//
//     list_head(scope_id, list, revision, total, written_at, written_by, mix)        one row per list (mix: #48, a mixed
//                                                                                    list's Mix half, Mix.Persist.cs)
//     list_item(scope_id, list, position, uri, item_id, added_at, added_by,           one row per member, in order
//               chart_status, chart_pos, chart_prev, flags, kind, depth, wire_pos, folder_id, folder_name)
//
// `list` is the playlist's uri, or `rootlist:<account uri>` — ONE table for both, because a rootlist IS a playlist4 list
// (its last five columns are the marker stream's). Account isolation is the existing `scope_id`. Every string is TEXT:
// the in-memory edge holds slots and interned ids, and neither means anything after a restart.
//
// THE WRITE. `WriteBehind` — the call every wire answer's commit is followed by — snapshots, on the UI thread, every list
// the batch settled, and ONE store-thread transaction per list replaces its rows, upserts its head and rewrites the
// playlist row's count: rows + revision + total together or not at all (0.2.9 `SqliteColdStore.ReplaceMembership`: "a
// torn write can never leave a half-applied membership"). The gate is PURE (`ListWrite.MayPersist`): not Complete, a
// partial window, an optimistic row, or a revision that is not a well-formed playlist4 head ⇒ nothing is written. And
// the revision must be the one THIS batch carried for THIS list — never whatever the live row happens to hold — because
// a revision whose contents were not applied is never stored (plan §2).
//
// THE READ. `ReadList` stages what it read EXACTLY as the wire decoder stages a full read — a `PlaylistTracks` run of
// identities (a catalog uri as its packed gid, anything else as text) with the adder as a user uri and the item id as
// hex, or a `StagedRootlist` marker stream — plus the head's revision and count, and lands it through `Entities.Commit`.
// Interning, AddRef ownership, the adder's user row, the membership fold (`Playlist.Refold`) and every derived fact are
// therefore the wire's own, by construction; nothing here knows a payload's layout on the way back. The staged answer
// is COMMITTED and never written behind: it came from this file. It lands only on a list that is still Unknown — a
// live answer that beat the disk is never overwritten.
//
// THE STAGING IS SHARED (wave D3, plan §3.3). One per-row staging — `ListRow`s in, a whole-list run (or marker
// stream) + the revision + the count out — serves the disk read (its count at Thin) and every LIVE list that is not a
// wire read: the `/diff` replay (Spotify.Api.Library.cs's `ListReplay`, landed by `Spotify.Decode.PlaylistReplay`/
// `RootlistReplay`) and a dealer push applied in place, both through the public `StageList` (its count at Full). It
// touches the staging and nothing else, so the API thread may call it; a replayed list therefore commits exactly like a
// disk read, and — being a live answer with a revision beside a whole run — is written behind like a full read.
// `SnapshotList` is the other half: the settled list as text, taken on the UI thread and handed to the provider in the
// `FetchBatch` (`Fetch.FillBaselines`), because the provider may never read a live table.
//
// NOT HERE: a list completed by several pages (a page answer describes its window, and pages can straddle revisions,
// so it is never stored), the dealer.
//
// Rules: C1 (the UI thread snapshots and lands; the store thread reads, writes and never interns), C7 (a read carries its
// scope epoch, and a replaced scope's answer is dropped with its continuation), C8 (a refused read falls through to the
// network; a refused write is a cache miss), P7 (a member's instant is the wire's UNIX seconds already — stored as is).

using System.Buffers;
using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Wavee;

// ── 1. CORE: the row, and the gate ───────────────────────────────────────────────────────────────────────────────────

/// <summary>One persisted list member, as TEXT: what survives a restart of a <see cref="PlaylistTrackEdge"/> or a
/// <see cref="RootlistEdge"/>. A slot, an interned id and a text-form <see cref="EntityId"/>'s payload are all
/// process-local, so no field is one. A playlist member fills the first eight fields and is an
/// <see cref="RootlistKind.Item"/> at depth 0; a rootlist row fills <paramref name="Uri"/> (empty for a folder marker),
/// <paramref name="AddedAt"/> and the last five.</summary>
/// <param name="Uri">The member's uri. EMPTY for a rootlist folder marker — and, inside the WRITE snapshot, for a GID
/// member, whose key the store thread formats (Store.cs's header: the format stays off the frame). A replay baseline
/// (<see cref="Store.SnapshotList"/>) always carries it: its reader has no table to format from.</param>
/// <param name="ItemId">The playlist4 <c>item_id</c> as lowercase hex — the reconciler's key; null when the wire gave none.</param>
/// <param name="AddedAt">UNIX seconds — the wire's own unit on both relations; 0 = none.</param>
/// <param name="AddedBy">The adder's user uri (<c>spotify:user:&lt;name&gt;</c>), or null.</param>
/// <param name="WirePos">The rootlist's wire position (<see cref="RootlistEdge.Position"/>), which a skipped
/// non-playlist item makes differ from the row's index.</param>
/// <param name="ItemKind">A playlist member's <see cref="PlaylistItemKind"/> (plan §3.1) — 0 Track, 1 Episode; the
/// meaningless default for a rootlist row, whose own <paramref name="Kind"/> already says item vs. folder marker.
/// The <c>list_item.item_kind</c> column round-trips it so a restored playlist's episode rows resolve into
/// <c>Current.Episodes</c> without re-deriving the kind from the uri text a second time.</param>
/// <param name="Plays">A playlist member's own play count (<see cref="PlaylistTrackEdge.Plays"/>); 0 = none.</param>
/// <param name="Note">A playlist member's own line (<see cref="PlaylistTrackEdge.Note"/>), or null.</param>
public readonly record struct ListRow(
    string Uri, string? ItemId, int AddedAt, string? AddedBy,
    byte ChartStatus, ushort ChartPos, ushort ChartPrev, byte Flags,
    RootlistKind Kind, byte Depth, ushort WirePos, string? FolderId, string? FolderName, byte ItemKind = PlaylistItemKind.Track,
    int Plays = 0, string? Note = null);

/// <summary>THE list-write gate and the list head's rules — pure, no table, no file, no clock (plan §2: "one revision
/// gate: only a well-formed revision may be stored, on every writer"). 0.2.9 persisted a rootlist push's URI BYTES as a
/// revision once, and it "would keep failing every equality gate forever"; a poisoned persisted list is forever too
/// (plan §7), which is why this refuses on any doubt and the head carries a stamp a later fix can refuse by.</summary>
public static class ListWrite
{
    /// <summary>A playlist4 revision's hash in the wire spelling: 20 bytes as 40 lowercase hex characters. Every
    /// revision in the four 2026-09 captures is a 4-byte counter + a 20-byte hash (24 bytes — the length the tune
    /// route's own revision check also demands), and both formatters (<c>Spotify.Api.FormatRevision</c>,
    /// <c>Spotify.Decode.Revision</c>) spell it <c>{counter},{hex}</c>.</summary>
    public const int HashHexChars = 40;

    /// <summary>The counter is an unsigned 32-bit number: at most ten decimal digits.</summary>
    public const int MaxCounterDigits = 10;

    /// <summary>THE LIST DECODER'S GENERATION, stamped into every <c>list_head.written_by</c>. Bump it when a decoder
    /// fix means lists written before it cannot be trusted (plan §7's poison mitigation): every head stamped with an
    /// older generation then reads as a miss, and the list is read from the network and written again — no migration,
    /// no schema change, no file dropped.</summary>
    public const int Generation = 1;

    /// <summary>The <c>list</c> key prefix of an account's rootlist: <c>rootlist:spotify:user:&lt;name&gt;</c>.</summary>
    public const string RootlistPrefix = "rootlist:";

    static readonly string s_stampPrefix = "g" + Generation.ToString(CultureInfo.InvariantCulture) + " ";

    /// <summary>May this list be written to disk? All of it must hold, or nothing is written:
    /// <list type="bullet">
    /// <item>the list is <see cref="EdgeState.Complete"/> — Unknown has nothing to write and Partial is a window;</item>
    /// <item><paramref name="wholeAnswer"/>: the batch that settled it rewrote the WHOLE list. A list completed by pages
    /// was read across requests that may straddle revisions, and one revision cannot vouch for all of them;</item>
    /// <item><paramref name="rows"/> equals <paramref name="total"/> — fewer rows than the list says it has is a
    /// partial window whatever its state claims;</item>
    /// <item>no row is optimistic (<paramref name="anyPending"/>: the table's <see cref="EdgePending"/> column — the
    /// pending bits live there, never in <see cref="PlaylistTrackEdge.Flags"/>, which carries wire flags only). Only
    /// SETTLED membership is written: 0.2.9 stored optimistic rows under the old revision, safe there only because a
    /// durable outbox replayed them, and 0.3's pending state is in memory;</item>
    /// <item><paramref name="revision"/> is well-formed (<see cref="IsWellFormedRevision"/>).</item>
    /// </list></summary>
    public static bool MayPersist(EdgeState state, int rows, int total, bool wholeAnswer, bool anyPending, string? revision)
        => IsSettled(state, rows, total, anyPending) && wholeAnswer && IsWellFormedRevision(revision);

    /// <summary>Is the list a SETTLED whole — <see cref="EdgeState.Complete"/>, every row the list says it has, no
    /// optimistic row? The half of <see cref="MayPersist"/> that is about the rows alone, and the whole of what a replay
    /// baseline needs (<see cref="Store.SnapshotList"/>): ops replayed over a window, or over rows the server has not
    /// confirmed, describe a list nobody has.</summary>
    public static bool IsSettled(EdgeState state, int rows, int total, bool anyPending)
        => state == EdgeState.Complete && rows >= 0 && rows == total && !anyPending;

    /// <summary>Is this a playlist4 revision in its wire spelling? Precisely: 1 to <see cref="MaxCounterDigits"/>
    /// ASCII digits whose value fits a <c>uint</c>, ONE comma, then exactly <see cref="HashHexChars"/> LOWERCASE hex
    /// characters — nothing before, between or after. Empty, null, a uri, a truncated hash, an upper-case one and a
    /// negative counter all fail.</summary>
    public static bool IsWellFormedRevision(ReadOnlySpan<char> revision)
    {
        int comma = revision.IndexOf(',');
        if (comma < 1 || comma > MaxCounterDigits) return false;
        ulong counter = 0;
        for (int i = 0; i < comma; i++)
        {
            char c = revision[i];
            if (c is < '0' or > '9') return false;
            counter = counter * 10 + (ulong)(c - '0');
        }
        if (counter > uint.MaxValue) return false;
        ReadOnlySpan<char> hash = revision[(comma + 1)..];
        if (hash.Length is < 8 or > 56 || (hash.Length & 1) != 0) return false;
        for (int i = 0; i < hash.Length; i++)
            if (hash[i] is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))) return false;
        return true;
    }

    /// <summary>Does any row carry an optimistic bit? One vectorized scan over the table's pending column.</summary>
    public static bool AnyPending(ReadOnlySpan<byte> pending) => pending.IndexOfAnyExcept((byte)0) >= 0;

    /// <summary><c>list_head.written_by</c>: the generation, then the build that wrote it (diagnostics only — which
    /// build wrote this list is what a poisoned-list report has to be able to answer).</summary>
    public static string Stamp(string? build) => s_stampPrefix + (string.IsNullOrEmpty(build) ? "unknown" : build);

    /// <summary>May a list whose head carries this stamp be read back? Only this <see cref="Generation"/>'s.</summary>
    public static bool Trusts(string? writtenBy)
        => writtenBy is not null && writtenBy.StartsWith(s_stampPrefix, StringComparison.Ordinal);

    /// <summary>The <c>list</c> key of an account's rootlist.</summary>
    public static string RootlistKey(string userUri) => RootlistPrefix + userUri;
}

// ── 2. SHELL: the tables, the write, the read ────────────────────────────────────────────────────────────────────────

public static partial class Store
{
    /// <summary>The two list tables and their one secondary index, appended verbatim to <see cref="Ddl"/> — so they are
    /// part of the fingerprint that NAMES the file: a column added here opens a new file, never a migration.
    /// <c>ix_list_item_uri</c> answers "which lists hold this uri", the dealer's question (wave D3).</summary>
    const string ListDdl =
        "CREATE TABLE IF NOT EXISTS list_head(scope_id INT NOT NULL, list TEXT NOT NULL, revision TEXT NOT NULL, total INT NOT NULL, written_at INT NOT NULL, written_by TEXT NOT NULL, mix BLOB, PRIMARY KEY(scope_id,list)) WITHOUT ROWID;\n" +
        // `mix` (#48 M2): a mixed list's Mix half (recipes, signal templates, the lens etag; Entities/Mix.Persist.cs), true at
        // the same revision as the rows; null for every other list. Added here, never migrated: the file's name moves with it.
        // `item_kind` (plan §3.1, ledger row 12): a playlist member's PlaylistItemKind (0 Track, 1 Episode) — added
        // here, never migrated, so opening this DDL text moves every install onto a fresh file (Store.cs's
        // Fingerprint hashes it verbatim) and a playlist saved by the pre-fix decoder, which always assumed Track, is
        // simply re-read from the network rather than trusted with the wrong table for its episode rows.
        // `plays`, `note`: a member's own play count and line (PlaylistTrackEdge.Plays / Note, Your Top Songs). Added the same way:
        // a list saved without them is re-read once rather than shown without its notes.
        "CREATE TABLE IF NOT EXISTS list_item(scope_id INT NOT NULL, list TEXT NOT NULL, position INT NOT NULL, uri TEXT NOT NULL, item_id TEXT, added_at INT, added_by TEXT, chart_status INT, chart_pos INT, chart_prev INT, flags INT, kind INT, depth INT, wire_pos INT, folder_id TEXT, folder_name TEXT, item_kind INT, plays INT, note TEXT, PRIMARY KEY(scope_id,list,position)) WITHOUT ROWID;\n" +
        "CREATE INDEX IF NOT EXISTS ix_list_item_uri ON list_item(scope_id, uri);\n";

    /// <summary>The list saves one <see cref="WriteBehind"/> prepared, held until its row job has been accepted.
    /// UI thread only (C1), reused (P8).</summary>
    static readonly List<Action> s_listJobs = new(4);

    static string? s_buildStamp;

    /// <summary><c>list_head.written_by</c> for this build: <see cref="ListWrite.Stamp"/> over the informational
    /// version (the version and the commit it was built from). Resolved once, on the UI thread.</summary>
    static string BuildStamp => s_buildStamp ??= ListWrite.Stamp(
        typeof(Store).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    // ── the write ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Persist ONE parent's list as it stands in the live table — its SETTLED membership and the revision it is
    /// true at, together or not at all. UI thread (C1): the rows are snapshotted here, as text, and one store-thread
    /// transaction replaces the list's rows, upserts its head and, for a playlist, rewrites the row's count.
    /// <paramref name="relation"/> is <see cref="EdgeRelation.PlaylistTracks"/> (parent = a playlist slot) or
    /// <see cref="EdgeRelation.Rootlist"/> (parent = the account's user slot).
    /// <para>The caller vouches that <paramref name="revision"/> describes the WHOLE live list. That is why
    /// <see cref="WriteBehind"/> does not come through here blind: it passes the revision the committed batch carried
    /// for that very list, and only for a whole-list answer. Returns false, writing nothing, with no store, when the
    /// gate refuses (<see cref="ListWrite.MayPersist"/>), when a member has no identity, or when the queue is full (C8:
    /// a dropped write is a cache miss).</para></summary>
    public static bool SaveList(Scope scope, EdgeRelation relation, int parent, string? revision)
    {
        ListSnapshot? list = Snapshot(scope, relation, parent, revision, wholeAnswer: true);
        return list is not null && Enqueue(list.Save);
    }

    /// <summary>UI THREAD, from <see cref="WriteBehind"/> right after <c>Entities.Commit</c> landed the same staging:
    /// prepare a save for every list the batch settled — each <see cref="Relation.PlaylistTracks"/> run and each
    /// staged rootlist — into <see cref="s_listJobs"/>. Read off the LIVE tables (the commit already landed this batch)
    /// and paired with the revision the batch carried for that list; a list the batch named without one is not written.</summary>
    static void PrepareListsTouchedBy(Staging staging)
    {
        s_listJobs.Clear();
        if (staging.Epoch != 0 && staging.Epoch != Entities.Current.Epoch) return;   // C7: the scope moved on
        Scope scope = Entities.Current;

        if (staging.EdgesOrNull is { RunCount: > 0 } edges)
        {
            ReadOnlySpan<StagedRun> runs = edges.Runs;
            for (int i = 0; i < runs.Length; i++)
            {
                ref readonly StagedRun run = ref runs[i];
                if (run.Relation is not (Relation.PlaylistTracks or Relation.ShowEpisodes)) continue;
                bool show = run.Relation == Relation.ShowEpisodes;
                int parent = SlotOf(staging, show ? scope.Shows : scope.Playlists, in run.Parent);
                if (parent == Table.None) continue;
                // A live answer for a playlist: its age is its header's again, not the disk copy's (offline plan 6.3, O7).
                if (!show && run.Offset < 0) Fetch.ListAnswered(scope.Playlists.Id[parent]);
                // Its outbox lane waits: the table shows the overlay (offline plan 7.5, Playlist.Overlay.cs), not the list the
                // revision names. The next landing after the lane drains writes it.
                if (!show && PlaylistOverlay.Waits(scope.Playlists.Id[parent].Text)) continue;
                // Only a WHOLE-list rewrite (`Offset < 0`) is the list the revision describes; a page is a window.
                ListSnapshot? list = Snapshot(scope, show ? EdgeRelation.ShowEpisodes : EdgeRelation.PlaylistTracks, parent,
                                              show ? ShowRevisionStagedFor(staging, scope.Shows, parent) : RevisionStagedFor(staging, scope.Playlists, parent), wholeAnswer: run.Offset < 0);
                if (list is not null) s_listJobs.Add(list.Save);
            }
        }

        if (staging.StagedRootlists is { Count: > 0 } rootlists)
        {
            ReadOnlySpan<StagedRootlist> lists = rootlists.Span;
            for (int i = 0; i < lists.Length; i++)
            {
                ref readonly StagedRootlist list = ref lists[i];
                int parent = SlotOf(staging, scope.Users, in list.Parent);
                if (parent == Table.None) continue;
                // A live rootlist answer: the library count lines' age is its again, not the disk copy's (plan 10.4, O7 R6).
                // A disk landing passes here too; LandList registers the copy's age after its commit, so that one wins.
                Fetch.ListAnswered(scope.Users.Id[parent]);
                // A stream with no revision (the pathfinder's libraryV3) lands in memory and never on disk.
                if (list.Revision.IsEmpty) continue;
                ListSnapshot? snapshot = Snapshot(scope, EdgeRelation.Rootlist, parent, Utf16Of(staging, list.Revision),
                                                  wholeAnswer: true);
                if (snapshot is not null) s_listJobs.Add(snapshot.Save);
            }
        }

        PrepareEntityListsTouchedBy(staging, scope);
    }

    /// <summary>UI THREAD, the entity-list half of <see cref="PrepareListsTouchedBy"/> (offline plan §5.1, O6): every
    /// album or artist list this batch wrote — a whole run OR a page, because these lists carry no revision to vouch for
    /// a window, and what is written is the LIVE list once it is a settled whole (the page that completed it included).
    /// One save per (relation, parent) per batch: a batch may carry several runs for one artist (the chart merge appends
    /// its own).</summary>
    static void PrepareEntityListsTouchedBy(Staging staging, Scope scope)
    {
        if (staging.EdgesOrNull is not { RunCount: > 0 } edges) return;
        ReadOnlySpan<StagedRun> runs = edges.Runs;
        s_entitySeen.Clear();
        for (int i = 0; i < runs.Length; i++)
        {
            ref readonly StagedRun run = ref runs[i];
            if (!EntityLists.Persists(run.Relation)) continue;
            Table? parents = EntityLists.ParentTable(scope, run.Relation);
            if (parents is null) continue;
            int parent = SlotOf(staging, parents, in run.Parent);
            if (parent == Table.None) continue;
            // A live album track list: the album's age is its header's again (O7 R5; a disk landing passes here too, and
            // LandEntityList registers the copy's age after its commit, so that one wins).
            if (run.Relation == Relation.AlbumTracks) Fetch.ListAnswered(parents.Id[parent]);
            long seen = ((long)run.Relation << 32) | (uint)parent;
            if (s_entitySeen.Contains(seen)) continue;
            s_entitySeen.Add(seen);
            ListSnapshot? list = SnapshotEntityList(scope, run.Relation, parent);
            if (list is not null) s_listJobs.Add(list.Save);
        }
    }

    /// <summary><see cref="PrepareEntityListsTouchedBy"/>'s per-batch dedupe. UI thread only (C1), reused (P8).</summary>
    static readonly List<long> s_entitySeen = new(8);

    /// <summary>UI THREAD: queue what <see cref="PrepareListsTouchedBy"/> prepared, behind the row job just accepted.</summary>
    static void EnqueuePreparedLists()
    {
        for (int i = 0; i < s_listJobs.Count; i++) Enqueue(s_listJobs[i]);
        s_listJobs.Clear();
    }

    /// <summary>The revision this batch carried for <paramref name="parent"/>: the playlist rows it staged with a
    /// revision, the last one winning exactly as it does at commit. Null when the batch carried none — a pathfinder
    /// page, an answer that named no revision — and then the list is not written: its rows were never vouched for by a
    /// revision. (A <c>/diff</c> answered with <c>contents</c> and no attributes DOES carry one since wave D3:
    /// <c>Spotify.Decode.PlaylistFormatAttributes</c> stages the revision whenever the answer carries rows.)</summary>
    static string? ShowRevisionStagedFor(Staging staging, Table shows, int parent)
    {
        if (staging.ShowsOrNull is not { Count: > 0 } staged) return null;
        string? revision = null;
        foreach (ref readonly var row in staged.Span)
            if (!row.ListRevision.IsEmpty && SlotOf(staging, shows, in row.Id) == parent)
                revision = Utf16Of(staging, row.ListRevision);
        return revision;
    }

    static string? RevisionStagedFor(Staging staging, Table playlists, int parent)
    {
        if (staging.StagedPlaylists is not { Count: > 0 } staged) return null;
        ReadOnlySpan<StagedPlaylist> rows = staged.Span;
        string? revision = null;
        for (int i = 0; i < rows.Length; i++)
            if (!rows[i].Revision.IsEmpty && SlotOf(staging, playlists, in rows[i].Id) == parent)
                revision = Utf16Of(staging, rows[i].Revision);
        return revision;
    }

    /// <summary>A staged identity's slot in <paramref name="table"/> WITHOUT allocating one: a batch that was committed
    /// has every row it names, and one that was not must not grow a live table from the write path.</summary>
    static int SlotOf(Staging staging, Table table, in StagedId id)
    {
        if (id.IsEmpty) return Table.None;
        int slot;
        bool found = id.Packed.IsEmpty ? table.TryGetSlot(staging.Utf8(id.Text), out slot) : table.TryGetSlot(id.Packed, out slot);
        return found ? slot : Table.None;
    }

    static string? Utf16Of(Staging staging, TextRef text) => text.IsEmpty ? null : Encoding.UTF8.GetString(staging.Utf8(text));

    static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    /// <summary>UI THREAD. The gate, then the WRITE snapshot: null when there is no store or the list may not be written
    /// (<see cref="ListWrite.MayPersist"/> for this revision and this window).</summary>
    static ListSnapshot? Snapshot(Scope scope, EdgeRelation relation, int parent, string? revision, bool wholeAnswer)
    {
        if (!s_open) return null;
        ListRow[]? rows;
        EntityId[] ids;
        string key;
        if (relation is EdgeRelation.PlaylistTracks or EdgeRelation.ShowEpisodes)
            rows = SnapshotPlaylist(scope, parent, baseline: false, revision, wholeAnswer, out ids, out key, relation == EdgeRelation.ShowEpisodes);
        else if (relation == EdgeRelation.Rootlist)
            rows = SnapshotRootlist(scope, parent, baseline: false, revision, wholeAnswer, out ids, out key);
        else return null;
        if (rows is null) return null;
        // #48 Mix: a mixed list's Mix half rides with the rows it was read with (Mix.Persist.cs), so a cold start owes no lens read.
        byte[]? mix = relation == EdgeRelation.PlaylistTracks ? MixPersist.Encode(scope, parent) : null;
        return new ListSnapshot(key, revision!, rows, ids, relation == EdgeRelation.PlaylistTracks ? key : null,
                                Entities.Now, BuildStamp, mix);
    }

    /// <summary>UI THREAD (C1). ONE parent's settled list as TEXT — the BASELINE a <c>/diff</c>'s ops are replayed over
    /// on an API thread, which may never read a live table (<c>Fetch.FillBaselines</c> puts it in the batch; plan §3.3).
    /// <paramref name="relation"/> is <see cref="EdgeRelation.PlaylistTracks"/> (parent = a playlist slot) or
    /// <see cref="EdgeRelation.Rootlist"/> (parent = the account's user slot).
    /// <para>The rows the write snapshot takes, with ONE difference: a GID member's uri is formatted here (the reader has
    /// no table to format from — one ~80 ns format per catalog row, once per revalidation). Null — no baseline, so a
    /// diff with ops is read in full — for a list that is not a settled whole (<see cref="ListWrite.IsSettled"/>:
    /// Unknown, a Partial window, an optimistic row), for a member with no identity, and for any other relation. The store
    /// need not be open: a replay is a network optimisation, not a disk one.</para></summary>
    public static ListRow[]? SnapshotList(Scope scope, EdgeRelation relation, int parent)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (relation is EdgeRelation.PlaylistTracks or EdgeRelation.ShowEpisodes)
            return SnapshotPlaylist(scope, parent, baseline: true, null, false, out _, out _, relation == EdgeRelation.ShowEpisodes);
        if (relation == EdgeRelation.Rootlist)
            return SnapshotRootlist(scope, parent, baseline: true, null, false, out _, out _);
        return null;
    }

    /// <summary>A playlist's membership as text. The adder is resolved to its user URI and the item id to its hex HERE,
    /// where resolving is legal (C1); a text-form member's uri too (the string exists). For the WRITE a GID member
    /// carries its packed id in <paramref name="ids"/> and an empty uri — the store thread formats its key
    /// (<see cref="KeyOf"/>), as every other write does; for a <paramref name="baseline"/> the uri is formatted here. A
    /// member with no identity is a hole, and a list with a hole is neither written nor replayed over. The gate is
    /// <see cref="ListWrite.MayPersist"/> for a write and <see cref="ListWrite.IsSettled"/> for a baseline.
    /// <para>A <see cref="EdgeRelation.PlaylistTracks"/> row's target slot lives in a DIFFERENT table per row — the
    /// edge's own <see cref="PlaylistTrackEdge.Kind"/> (<see cref="PlaylistItemKind"/>, plan §3.1) says which, the
    /// same way <c>Edges.Staging.cs</c>'s commit decided it. <paramref name="show"/> (a <see cref="EdgeRelation.ShowEpisodes"/>
    /// list) is ALWAYS episodes, so it short-circuits the per-row check; a plain playlist mixes the two on one page.
    /// <c>id.Kind</c> — carried by the identity itself, never by which table it sits in — is what lets a GID member's
    /// key format with the right <c>spotify:episode:</c>/<c>spotify:track:</c> prefix either way (<see cref="KeyOf"/>).</para></summary>
    static ListRow[]? SnapshotPlaylist(Scope scope, int parent, bool baseline, string? revision, bool wholeAnswer,
                                       out EntityId[] ids, out string key, bool show = false)
    {
        ids = [];
        key = "";
        Table playlists = show ? scope.Shows : scope.Playlists;
        if (parent <= Table.None || parent >= playlists.Count) return null;
        EdgeTable<PlaylistTrackEdge> edges = show ? scope.Edges.ShowEpisodes : scope.Edges.PlaylistTracks;
        ReadOnlySpan<int> targets = edges.Targets(parent);
        ReadOnlySpan<PlaylistTrackEdge> payload = edges.Payload(parent);
        bool pending = ListWrite.AnyPending(edges.Pending(parent));
        if (baseline ? !ListWrite.IsSettled(edges.State(parent), targets.Length, edges.Total(parent), pending)
                     : !ListWrite.MayPersist(edges.State(parent), targets.Length, edges.Total(parent), wholeAnswer, pending, revision))
            return null;
        key = KeyText(playlists.Id[parent]);
        if (key.Length == 0) return null;

        Table tracks = scope.Tracks, episodes = scope.Episodes;
        UserTable users = scope.Users;
        int n = targets.Length;
        ListRow[] rows = n == 0 ? Array.Empty<ListRow>() : new ListRow[n];
        EntityId[] packed = n == 0 || baseline ? Array.Empty<EntityId>() : new EntityId[n];
        for (int i = 0; i < n; i++)
        {
            PlaylistTrackEdge edge = payload[i];
            bool isEpisode = show || edge.Kind == PlaylistItemKind.Episode;
            Table member = isEpisode ? episodes : tracks;
            int target = targets[i];
            if (target <= Table.None || target >= member.Count) return null;
            EntityId id = member.Id[target];
            if (id.Form == EntityForm.None) return null;
            string uri = id.Form == EntityForm.Text ? Entities.Strings.Resolve(id.TextId) : baseline ? KeyOf(in id, null) : "";
            if (baseline && uri.Length == 0) return null;
            if (!baseline) packed[i] = id;
            int by = edge.AddedBy;
            string? addedBy = by > Table.None && by < users.Count ? NullIfEmpty(KeyText(users.Id[by])) : null;
            rows[i] = new ListRow(uri, edge.ItemId.IsEmpty ? null : Entities.Strings.Resolve(edge.ItemId), edge.AddedAt,
                                  addedBy, edge.ChartStatus, edge.ChartPos, edge.ChartPrev, edge.Flags, RootlistKind.Item, 0, 0,
                                  null, null, isEpisode ? PlaylistItemKind.Episode : PlaylistItemKind.Track,
                                  edge.Plays, edge.Note.IsEmpty ? null : Entities.Strings.Resolve(edge.Note));
        }
        ids = packed;
        return rows;
    }

    /// <summary>The account's rootlist marker stream as text: an item's playlist uri (or, for the write, its packed id),
    /// every marker's kind, depth, wire position, folder id and name. A marker has no uri — its identity is the folder id
    /// (and, for a start marker, its name). Same two gates as <see cref="SnapshotPlaylist"/>.</summary>
    static ListRow[]? SnapshotRootlist(Scope scope, int parent, bool baseline, string? revision, bool wholeAnswer,
                                       out EntityId[] ids, out string key, bool show = false)
    {
        ids = [];
        key = "";
        UserTable users = scope.Users;
        if (parent <= Table.None || parent >= users.Count) return null;
        EdgeTable<RootlistEdge> edges = scope.Edges.Rootlist;
        ReadOnlySpan<int> targets = edges.Targets(parent);
        ReadOnlySpan<RootlistEdge> payload = edges.Payload(parent);
        bool pending = ListWrite.AnyPending(edges.Pending(parent));
        if (baseline ? !ListWrite.IsSettled(edges.State(parent), targets.Length, edges.Total(parent), pending)
                     : !ListWrite.MayPersist(edges.State(parent), targets.Length, edges.Total(parent), wholeAnswer, pending, revision))
            return null;
        string user = KeyText(users.Id[parent]);
        if (user.Length == 0) return null;
        key = ListWrite.RootlistKey(user);

        Table playlists = show ? scope.Shows : scope.Playlists;
        int n = targets.Length;
        ListRow[] rows = n == 0 ? Array.Empty<ListRow>() : new ListRow[n];
        EntityId[] packed = n == 0 || baseline ? Array.Empty<EntityId>() : new EntityId[n];
        for (int i = 0; i < n; i++)
        {
            RootlistEdge edge = payload[i];
            var kind = (RootlistKind)edge.Kind;
            string uri = "";
            if (kind == RootlistKind.Item)
            {
                int target = targets[i];
                if (target <= Table.None || target >= playlists.Count) return null;
                EntityId id = playlists.Id[target];
                if (id.Form == EntityForm.None) return null;
                if (id.Form == EntityForm.Text) uri = Entities.Strings.Resolve(id.TextId);
                else if (baseline) uri = KeyOf(in id, null);
                if (baseline && uri.Length == 0) return null;
                if (!baseline) packed[i] = id;
            }
            rows[i] = new ListRow(uri, null, edge.AddedAt, null, 0, 0, 0, 0, kind, edge.Depth, edge.Position,
                                  edge.FolderId.IsEmpty ? null : Entities.Strings.Resolve(edge.FolderId),
                                  edge.FolderName.IsEmpty ? null : Entities.Strings.Resolve(edge.FolderName));
        }
        ids = packed;
        return rows;
    }

    /// <summary>One list's snapshot: taken on the UI thread, written on the store thread by <see cref="Save"/>. A class —
    /// one allocation per list saved — rather than a closure over seven locals, because the job IS this object's method.</summary>
    sealed class ListSnapshot(string key, string revision, ListRow[] rows, EntityId[] ids, string? playlistUri, int now,
                              string stamp, byte[]? mix = null)
    {
        /// <summary>#48 Mix: the list's Mix half (Mix.Persist.cs), or null for a list that is not read through the mix lens.</summary>
        public readonly byte[]? Mix = mix;
        public readonly string Key = key;
        public readonly string Revision = revision;
        public readonly ListRow[] Rows = rows;
        /// <summary>Parallel to <see cref="Rows"/>: a GID member's packed identity, whose uri the store thread formats;
        /// default for a member whose uri is already text and for a folder marker.</summary>
        public readonly EntityId[] Ids = ids;
        /// <summary>The playlist whose row count this list rewrites (its own key); null for the rootlist.</summary>
        public readonly string? PlaylistUri = playlistUri;
        /// <summary>App seconds when it was taken (P7): the head's <c>written_at</c> and the row's LRU touch.</summary>
        public readonly int Now = now;
        public readonly string Stamp = stamp;

        public void Save() => SaveListCore(this);
    }

    /// <summary>STORE THREAD. ONE transaction: the list's rows are deleted and written again in order, its head is
    /// upserted (revision, total, when, by whom) and — for a playlist whose kind shape is registered — the row's count
    /// and count-known bit are rewritten, so the header a cold start reads agrees with the list it restores. A failure
    /// anywhere rolls ALL of it back: the previous head and the previous rows stand. (v1 rewrites the rows; a positional
    /// <c>SaveListDelta(ops)</c> is the plan's recorded follow-up once the replayer exists.)</summary>
    static void SaveListCore(ListSnapshot list)
    {
        Db? db = s_db;
        if (db is null) return;
        try
        {
            lock (db.WriteLock)
            {
                using SqliteTransaction tx = db.Write.BeginTransaction();
                using (var delete = db.Write.CreateCommand())
                {
                    delete.Transaction = tx;
                    delete.CommandText = "DELETE FROM list_item WHERE scope_id=$s AND list=$l;";
                    delete.Parameters.Add(new SqliteParameter("$s", s_scopeId));
                    delete.Parameters.Add(new SqliteParameter("$l", list.Key));
                    delete.ExecuteNonQuery();
                }
                if (list.Rows.Length > 0) InsertItems(db, tx, list);
                using (var head = db.Write.CreateCommand())
                {
                    head.Transaction = tx;
                    head.CommandText = "INSERT OR REPLACE INTO list_head(scope_id,list,revision,total,written_at,written_by,mix) VALUES($s,$l,$r,$n,$w,$b,$m);";
                    head.Parameters.Add(new SqliteParameter("$s", s_scopeId));
                    head.Parameters.Add(new SqliteParameter("$l", list.Key));
                    head.Parameters.Add(new SqliteParameter("$r", list.Revision));
                    head.Parameters.Add(new SqliteParameter("$n", (long)list.Rows.Length));
                    head.Parameters.Add(new SqliteParameter("$w", ToUnix(list.Now)));
                    head.Parameters.Add(new SqliteParameter("$b", list.Stamp));
                    head.Parameters.Add(new SqliteParameter("$m", list.Mix is { } mix ? mix : DBNull.Value));
                    head.ExecuteNonQuery();
                }
                if (list.PlaylistUri is { } uri && s_shapes[(byte)EntityKind.Playlist] is { Shape: PlaylistShape shape })
                {
                    using var count = db.Write.CreateCommand();
                    count.Transaction = tx;
                    count.CommandText = $"UPDATE {shape.Table} SET {PlaylistShape.CountColumn}=$n, known=known|$k, touched=max(touched,$t) WHERE scope_id=$s AND uri=$u;";
                    count.Parameters.Add(new SqliteParameter("$n", (long)list.Rows.Length));
                    count.Parameters.Add(new SqliteParameter("$k", (long)(uint)PlaylistFields.TrackCount));
                    count.Parameters.Add(new SqliteParameter("$t", ToUnix(list.Now)));
                    count.Parameters.Add(new SqliteParameter("$s", s_scopeId));
                    count.Parameters.Add(new SqliteParameter("$u", uri));
                    count.ExecuteNonQuery();
                }
                tx.Commit();
            }
            s_writes++;
            s_writeRows += list.Rows.Length;
        }
        catch (Exception ex) { s_faults++; Fault("list.write", ex); }
    }

    /// <summary>STORE THREAD, inside <see cref="SaveListCore"/>'s transaction: one prepared insert, rebound per row.
    /// <c>position</c> is the row's index, so the primary key is dense and ordered whatever the rows say.</summary>
    static void InsertItems(Db db, SqliteTransaction tx, ListSnapshot list)
    {
        using var insert = db.Write.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO list_item(scope_id,list,position,uri,item_id,added_at,added_by,chart_status,chart_pos,chart_prev,flags,kind,depth,wire_pos,folder_id,folder_name,item_kind,plays,note) " +
                             "VALUES($s,$l,$p,$u,$i,$a,$b,$cs,$cp,$cv,$f,$k,$d,$w,$fi,$fn,$ik,$pl,$no);";
        insert.Parameters.Add(new SqliteParameter("$s", s_scopeId));
        insert.Parameters.Add(new SqliteParameter("$l", list.Key));
        SqliteParameter position = Param(insert, "$p"), uri = Param(insert, "$u"), itemId = Param(insert, "$i"),
                        addedAt = Param(insert, "$a"), addedBy = Param(insert, "$b"), chartStatus = Param(insert, "$cs"),
                        chartPos = Param(insert, "$cp"), chartPrev = Param(insert, "$cv"), flags = Param(insert, "$f"),
                        kind = Param(insert, "$k"), depth = Param(insert, "$d"), wirePos = Param(insert, "$w"),
                        folderId = Param(insert, "$fi"), folderName = Param(insert, "$fn"), itemKind = Param(insert, "$ik"),
                        plays = Param(insert, "$pl"), note = Param(insert, "$no");
        ListRow[] rows = list.Rows;
        for (int i = 0; i < rows.Length; i++)
        {
            ref readonly ListRow row = ref rows[i];
            position.Value = (long)i;
            uri.Value = row.Uri.Length > 0 ? row.Uri : KeyOf(list.Ids[i], null);
            itemId.Value = DbText(row.ItemId);
            addedAt.Value = (long)row.AddedAt;
            addedBy.Value = DbText(row.AddedBy);
            chartStatus.Value = (long)row.ChartStatus;
            chartPos.Value = (long)row.ChartPos;
            chartPrev.Value = (long)row.ChartPrev;
            flags.Value = (long)row.Flags;
            kind.Value = (long)(byte)row.Kind;
            depth.Value = (long)row.Depth;
            wirePos.Value = (long)row.WirePos;
            folderId.Value = DbText(row.FolderId);
            folderName.Value = DbText(row.FolderName);
            itemKind.Value = (long)row.ItemKind;
            plays.Value = (long)row.Plays;
            note.Value = DbText(row.Note);
            insert.ExecuteNonQuery();
        }
    }

    static SqliteParameter Param(SqliteCommand command, string name)
    {
        var parameter = new SqliteParameter(name, DBNull.Value);
        command.Parameters.Add(parameter);
        return parameter;
    }

    static object DbText(string? text) => text is null ? DBNull.Value : text;

    // ── the read ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Read one parent's persisted list back and land it — the disk leg the edge door never had
    /// (<c>Fetch.PlanEdge</c>) and the rootlist's warm (<see cref="Warm"/>). <paramref name="relation"/> is
    /// <see cref="EdgeRelation.PlaylistTracks"/> (parent = the playlist's identity) or
    /// <see cref="EdgeRelation.Rootlist"/> (parent = the account's).
    /// <para>The store thread reads the head and the rows in order and stages them as the wire decoder stages a full
    /// read; the UI thread then commits that staging — the rows <see cref="EdgeState.Complete"/> with their total, the
    /// playlist's revision and count, or the rootlist's markers and revision — IF the list is still Unknown (a live
    /// answer is never overwritten by yesterday's copy), and then runs <paramref name="then"/>.</para>
    /// <para>Returns false when there is no store, the relation is not a persisted list, or the queue refused (C8): the
    /// caller then goes straight to the network, as a refused <see cref="Read"/> does. True means
    /// <paramref name="then"/> WILL run on the UI thread — true when a list landed, false for a miss (nothing stored, a
    /// head this build does not trust, a list a live answer already filled) — unless the scope was replaced meanwhile
    /// (C7), in which case nobody continues anything.</para></summary>
    public static bool ReadList(Scope scope, EdgeRelation relation, EntityId parent, Action<bool>? then = null)
    {
        if (!s_open || parent.IsEmpty) return false;
        if (relation is not (EdgeRelation.PlaylistTracks or EdgeRelation.Rootlist or EdgeRelation.ShowEpisodes)) return false;
        string parentText = KeyText(parent);                 // UI thread: a text-form id resolves here, and only here
        return parentText.Length > 0 && ReadListJob(scope, relation, parentText, parent, then);
    }

    // The closure lives in its own method for the reason `Store.Read`'s summary gives: Roslyn builds the display class at
    // the top of the method that declares it, so a guard in the same method would not keep a refusal free.
    static bool ReadListJob(Scope scope, EdgeRelation relation, string parentText, EntityId parent, Action<bool>? then)
    {
        uint epoch = scope.Epoch;
        return Enqueue(() => ReadListCore(scope, relation, parentText, parent, epoch, then));
    }

    /// <summary>STORE THREAD. Stage the list, then post the landing. A miss with nobody to tell (the warm) posts nothing.</summary>
    static void ReadListCore(Scope scope, EdgeRelation relation, string parentText, EntityId parent, uint epoch,
                             Action<bool>? then)
    {
        Db? db = s_db;
        Staging? found = null;
        int writtenAt = 0;
        if (db is not null)
        {
            Staging staging = Staging.Rent();
            try
            {
                if (StageDiskList(db, relation, parentText, staging, epoch, out int rows, out writtenAt))
                {
                    found = staging;
                    s_readRows += rows;
                }
            }
            catch (Exception ex) { s_faults++; Fault("list.read", ex); }
            if (found is null) Staging.Return(staging);
        }
        s_reads++;
        if (found is null && then is null) return;
        Post(() => LandList(scope, relation, parent, epoch, found, writtenAt, then));
    }

    /// <summary>UI THREAD. C7 first; then the list lands through <c>Entities.Commit</c> only while it is still Unknown;
    /// then the continuation — in a <c>finally</c>, like <see cref="Read"/>'s, so a landing that throws still hands the
    /// parent to the network rather than leaving it asked forever.</summary>
    static void LandList(Scope scope, EdgeRelation relation, EntityId parent, uint epoch, Staging? staging, int writtenAt,
                         Action<bool>? then)
    {
        bool live = false, landed = false;
        try
        {
            if (scope.Epoch != epoch || !ReferenceEquals(scope, Entities.Current)) return;   // C7
            live = true;
            if (staging is not null && StillUnknown(scope, relation, parent))
            {
                Entities.Commit(staging);
                landed = true;
                // The list's own age (offline plan 6.2, the stamp 10.4): yesterday's copy says how old it is until a live
                // answer for it lands (PrepareListsTouchedBy → Fetch.ListAnswered). The rootlist's registers under the
                // account's user id (its parent), which the library count lines read (Detail.LibraryStampTail, O7 R6).
                if (relation is EdgeRelation.PlaylistTracks or EdgeRelation.Rootlist) Fetch.ListWritten(parent, writtenAt);
            }
        }
        finally
        {
            if (staging is not null) Staging.Return(staging);
            if (live) then?.Invoke(landed);
        }
    }

    static bool StillUnknown(Scope scope, EdgeRelation relation, EntityId parent)
    {
        if (relation == EdgeRelation.Rootlist)
            return scope.Users.TryGetSlot(parent, out int me) && scope.Edges.Rootlist.State(me) == EdgeState.Unknown;
        if (relation == EdgeRelation.ShowEpisodes)
            return scope.Shows.TryGetSlot(parent, out int show) && scope.Edges.ShowEpisodes.State(show) == EdgeState.Unknown;
        return scope.Playlists.TryGetSlot(parent, out int slot) && scope.Edges.PlaylistTracks.State(slot) == EdgeState.Unknown;
    }

    /// <summary>STORE THREAD. The head, then the rows in order, staged into <paramref name="s"/> through the one list
    /// staging (<see cref="StageList(Staging,EdgeRelation,string,ReadOnlySpan{ListRow},string)"/>'s per-row halves) —
    /// exactly as the wire decoder stages a full read
    /// (<c>Spotify.Decode.PlaylistRevision</c> + <c>PlaylistFormatAttributes</c>, or <c>Spotify.Decode.Rootlist</c>),
    /// nothing interned. The header is staged at <see cref="Authority.Thin"/>: yesterday's count fills a hole and never
    /// overrules one a live answer settled. False — a miss — for no head, a head this build does not trust
    /// (<see cref="ListWrite.Trusts"/>, a malformed revision), a member with no uri, or a row count that disagrees with the
    /// head: the transaction makes the last impossible, and a list that is not exactly what was written is not a list to
    /// paint.</summary>
    static bool StageDiskList(Db db, EdgeRelation relation, string parentText, Staging s, uint epoch, out int rows, out int writtenAt)
    {
        rows = 0;
        writtenAt = 0;
        string key = relation == EdgeRelation.Rootlist ? ListWrite.RootlistKey(parentText) : parentText;
        string revision;
        int total;
        byte[]? mix;
        using (var head = db.Read.CreateCommand())
        {
            head.CommandText = "SELECT revision,total,written_by,mix,written_at FROM list_head WHERE scope_id=$s AND list=$l;";
            head.Parameters.Add(new SqliteParameter("$s", s_scopeId));
            head.Parameters.Add(new SqliteParameter("$l", key));
            using SqliteDataReader r = head.ExecuteReader();
            if (!r.Read()) return false;
            revision = ColumnText(r, 0) ?? "";
            total = r.IsDBNull(1) ? -1 : (int)r.GetInt64(1);
            if (total < 0 || !ListWrite.IsWellFormedRevision(revision) || !ListWrite.Trusts(ColumnText(r, 2))) return false;
            mix = relation == EdgeRelation.PlaylistTracks && !r.IsDBNull(3) ? (byte[])r.GetValue(3) : null;
            writtenAt = r.IsDBNull(4) ? 0 : Store.ToApp(r.GetInt64(4));
        }

        s.Epoch = epoch;
        s.Authority = Authority.Thin;
        ListMark mark = MarkOf(s);
        StagedId parent = Stage(s, parentText);
        using var items = db.Read.CreateCommand();
        items.CommandText = "SELECT uri,item_id,added_at,added_by,chart_status,chart_pos,chart_prev,flags,kind,depth,wire_pos,folder_id,folder_name,item_kind,plays,note " +
                            "FROM list_item WHERE scope_id=$s AND list=$l ORDER BY position;";
        items.Parameters.Add(new SqliteParameter("$s", s_scopeId));
        items.Parameters.Add(new SqliteParameter("$l", key));
        using SqliteDataReader read = items.ExecuteReader();
        while (read.Read())
        {
            ListRow row = new(ColumnText(read, 0) ?? "", ColumnText(read, 1), (int)ColumnInt(read, 2), ColumnText(read, 3),
                              (byte)ColumnInt(read, 4), (ushort)ColumnInt(read, 5), (ushort)ColumnInt(read, 6),
                              (byte)ColumnInt(read, 7), (RootlistKind)(byte)ColumnInt(read, 8), (byte)ColumnInt(read, 9),
                              (ushort)ColumnInt(read, 10), ColumnText(read, 11), ColumnText(read, 12), (byte)ColumnInt(read, 13),
                              (int)Math.Clamp(ColumnInt(read, 14), 0L, int.MaxValue), ColumnText(read, 15));
            if (!StageRow(s, relation, in row)) return false;
            rows++;
        }
        if (rows != total) return false;
        CloseList(s, relation, in parent, in mark, rows, revision, Authority.Thin);
        // #48 Mix: the Mix half the list was written with, staged as its lens read staged it (a blob that does not parse is left
        // out: the list then owes the one lens read it owed before M2).
        if (mix is not null && !MixPersist.Stage(s, parentText, mix)) Log.Warn("mix", "a persisted Mix half did not parse; the list owes a lens read");
        return true;
    }

    static string? ColumnText(SqliteDataReader r, int ordinal) => r.IsDBNull(ordinal) ? null : r.GetString(ordinal);

    static long ColumnInt(SqliteDataReader r, int ordinal) => r.IsDBNull(ordinal) ? 0L : r.GetInt64(ordinal);

    // ── the list staging, shared (the disk read above, and the /diff replay — wave D3) ──────────────────────────────

    /// <summary>THE LIST STAGING, for a LIVE list. <paramref name="rows"/> — a whole list, in order, true at
    /// <paramref name="revision"/> — into <paramref name="s"/> exactly as the wire decoders stage a full read: for
    /// <see cref="EdgeRelation.PlaylistTracks"/> ONE whole-list <see cref="Relation.PlaylistTracks"/> run (Complete, its
    /// total = its length) — a catalog uri as its packed gid, anything else as text, the item id as hex, the adder as a
    /// user uri — plus a header row carrying <paramref name="revision"/> and the count
    /// (<see cref="PlaylistFields.TrackCount"/> at <see cref="Authority.Full"/>: a live answer, so it MOVES a count an
    /// earlier full read settled, where the disk read's Thin one only fills a hole); for <see cref="EdgeRelation.Rootlist"/>
    /// ONE <see cref="StagedRootlist"/> marker stream (kind, depth, wire position, folder id and name exactly as the rows
    /// carry them — the caller recomputes a replayed stream's) with its revision. <paramref name="parentUri"/> is the
    /// playlist's uri, or the account's user uri.
    /// <para>ANY THREAD: it writes <paramref name="s"/> and nothing else — no interner, no live table, no store state —
    /// which is why a <c>/diff</c> replay on the provider's thread (<c>Spotify.Decode.PlaylistReplay</c>/
    /// <c>RootlistReplay</c>) and a dealer push applied in place both land through it and commit exactly like a disk
    /// read; and, their staging carrying the revision beside a whole run, <see cref="WriteBehind"/> persists them like a
    /// full read (<see cref="PrepareListsTouchedBy"/> → <see cref="ListWrite.MayPersist"/>).</para>
    /// <para>False, with the staging left exactly as it was (other parents' answers may share it), for a relation that is
    /// not a list, an empty parent, a revision that is not well-formed (<see cref="ListWrite.IsWellFormedRevision"/> —
    /// the one revision gate, on every writer), or a member with no identity.</para></summary>
    public static bool StageList(Staging s, EdgeRelation relation, string parentUri, ReadOnlySpan<ListRow> rows,
                                 string revision)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (relation is not (EdgeRelation.PlaylistTracks or EdgeRelation.Rootlist or EdgeRelation.ShowEpisodes) || string.IsNullOrEmpty(parentUri)
            || !ListWrite.IsWellFormedRevision(revision)) return false;
        ListMark mark = MarkOf(s);
        StagedId parent = Stage(s, parentUri);
        for (int i = 0; i < rows.Length; i++)
        {
            if (StageRow(s, relation, in rows[i])) continue;
            Rewind(s, in mark);
            return false;
        }
        CloseList(s, relation, in parent, in mark, rows.Length, revision, Authority.Full);
        return true;
    }

    /// <summary>Where a list's staging began: the edge array, the marker rows and the text arena, so a list that fails
    /// halfway leaves nothing behind in a staging other lists share.</summary>
    readonly record struct ListMark(int Edges, int Markers, int Text);

    static ListMark MarkOf(Staging s) => new(s.Edges.Count, s.RootlistRows.Count, s.TextMark);

    static void Rewind(Staging s, in ListMark mark)
    {
        s.Edges.Rewind(mark.Edges);
        s.RootlistRows.Rewind(mark.Markers);
        s.RewindText(mark.Text);
    }

    /// <summary>One row of either relation. A playlist member fills the union a <see cref="Relation.PlaylistTracks"/>
    /// run reads (Edges.Staging.cs): Target, Text = the item id, At, Aux = the adder, B1 = chart status, U0/U1 = chart
    /// position/previous, B0 = the wire flags. A rootlist row is a <see cref="StagedRootlistRow"/>; only an item names a
    /// target (a marker's identity is its folder id). False for a member or an item with no uri.</summary>
    static bool StageRow(Staging s, EdgeRelation relation, in ListRow row)
    {
        if (relation == EdgeRelation.Rootlist)
        {
            ref StagedRootlistRow marker = ref s.RootlistRows.Add();
            marker.Kind = row.Kind;
            marker.Depth = row.Depth;
            marker.Position = row.WirePos;
            marker.AddedAt = row.AddedAt;
            marker.FolderId = Arena(s, row.FolderId);
            marker.Name = Arena(s, row.FolderName);
            if (row.Kind != RootlistKind.Item) return true;
            marker.Target = Stage(s, row.Uri);
            return !marker.Target.IsEmpty;
        }
        ref StagedEdge edge = ref s.Edges.Add();
        edge.Target = Stage(s, row.Uri);
        if (edge.Target.IsEmpty) return false;
        // A local file: its own uri is its face, re-stated with every landing of the list (Track.LocalUri.cs).
        if (relation == EdgeRelation.PlaylistTracks && LocalTrackUri.Is(row.Uri)) LocalTrackUri.StageFace(s, in edge.Target, row.Uri);
        edge.Text = Arena(s, row.ItemId);
        edge.At = row.AddedAt;
        edge.Aux = Stage(s, row.AddedBy);
        edge.B1 = row.ChartStatus;
        edge.U0 = row.ChartPos;
        edge.U1 = row.ChartPrev;
        edge.B0 = row.Flags;
        edge.Count = row.Plays;
        edge.Note = Arena(s, row.Note);
        return true;
    }

    /// <summary>Close the list staged since <paramref name="mark"/>: the whole-list run and its header (the revision the
    /// rows are true at, and the count — which the list's total IS; no Identity: a list knows none), or the rootlist's
    /// stream and its revision.</summary>
    static void CloseList(Staging s, EdgeRelation relation, in StagedId parent, in ListMark mark, int count, string revision,
                          Authority authority)
    {
        if (relation == EdgeRelation.Rootlist)
        {
            ref StagedRootlist list = ref s.Rootlists.Add();
            list.Parent = parent;
            list.Revision = Arena(s, revision);
            list.Start = mark.Markers;
            list.Length = count;
            return;
        }
        if (relation == EdgeRelation.ShowEpisodes)
        {
            s.Edges.Run(Relation.ShowEpisodes, in parent, mark.Edges, count, EdgeState.Complete, count);
            ref var show = ref s.Shows.RowFor(parent, authority, 0);
            show.ListRevision = Arena(s, revision);
            show.EpisodesAsked = count;
            return;
        }
        s.Edges.Run(Relation.PlaylistTracks, in parent, mark.Edges, count, EdgeState.Complete, count);
        ref StagedPlaylist header = ref s.Playlists.RowFor(parent, authority, (uint)PlaylistFields.TrackCount);
        header.TrackCount = count;
        header.Revision = Arena(s, revision);
    }

    /// <summary>A uri → its staged identity, the wire decoder's own rule (<c>Spotify.Decode.Identity</c>): a catalog uri
    /// parses to the packed gid with no text anywhere (<see cref="EntityId.TryParseGid(ReadOnlySpan{char},out EntityId)"/>
    /// is pure and thread-safe), anything else keeps its bytes in the arena for the commit to resolve.</summary>
    static StagedId Stage(Staging s, string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return default;
        return EntityId.TryParseGid(uri.AsSpan(), out EntityId id) ? new StagedId(id) : new StagedId(Arena(s, uri));
    }

    /// <summary>ANY THREAD (the store thread's read, the provider's replay): UTF-16 into the staging arena as UTF-8, never
    /// through the interner — the copy <see cref="RowReader"/> makes for a column. Short text goes through the stack, long
    /// text through the pool.</summary>
    static TextRef Arena(Staging s, string? text)
    {
        if (string.IsNullOrEmpty(text)) return default;
        int max = Encoding.UTF8.GetMaxByteCount(text.Length);
        if (max <= 512)
        {
            Span<byte> buffer = stackalloc byte[512];
            return s.AddText(buffer[..Encoding.UTF8.GetBytes(text, buffer)]);
        }
        byte[] scratch = ArrayPool<byte>.Shared.Rent(max);
        try { return s.AddText(scratch.AsSpan(0, Encoding.UTF8.GetBytes(text, scratch))); }
        finally { ArrayPool<byte>.Shared.Return(scratch); }
    }
}

// ── 3. CORE + SHELL: album and artist lists (offline plan §5.1, package O6) ──────────────────────────────────────────
//
// An album's track list and an artist's lists (popular songs, albums, singles, compilations, appears on, related
// artists) were never written: a restart, or an offline launch, found the album's header and no songs (F6). They are
// NEW LIST KINDS — rows of the same two tables under a new `list` spelling, `<kind>:<parent uri>` — so the schema and
// the file name do not move (plan §5.5). These lists carry no provider revision: the head's revision is EMPTY and the
// list is judged by `written_at` (plan §6.2). Everything else is the playlist's rule: only a settled whole is written
// (Complete, every row present, no optimistic row, no hole), it lands only on a list that is still Unknown, and a
// live answer is never overwritten by the disk.
//
// R7, CONFIRMED (2026-12-09, V1 on a real profile): an album member's disc and number live on the EDGE
// (`AlbumTrackEdge(byte Disc, ushort Number)`), never on the track row (`track` has no such column). `list_item.depth`
// (INT) carries the disc and `wire_pos` (INT) the number; both were read only by the rootlist. "Appears on"'s
// release kind (`DiscographyEdge.Kind`, a byte) rides `flags`. No DDL change.

/// <summary>Which relations are persisted as entity lists, and how each one's <c>list</c> key is spelled. Pure.</summary>
public static class EntityLists
{
    /// <summary>The key prefix of a relation's lists, or null for a relation that is not one.</summary>
    public static string? Prefix(Relation relation) => relation switch
    {
        Relation.AlbumTracks => "album.tracks:",
        Relation.ArtistPopular => "artist.popular:",
        Relation.ArtistAlbums => "artist.albums:",
        Relation.ArtistSingles => "artist.singles:",
        Relation.ArtistCompilations => "artist.compilations:",
        Relation.ArtistAppearsOn => "artist.appears:",
        Relation.ArtistRelated => "artist.related:",
        _ => null,
    };

    /// <summary>Is this relation written to disk as an entity list?</summary>
    public static bool Persists(Relation relation) => Prefix(relation) is not null;

    /// <summary>The <c>list</c> key of one parent's list: the prefix, then the parent's uri.</summary>
    public static string Key(Relation relation, string parentUri) => Prefix(relation) + parentUri;

    /// <summary>The relation an edge-door ask reads from disk first, or null for one that is not an entity list.</summary>
    public static Relation? Of(FetchEdge edge) => edge switch
    {
        FetchEdge.AlbumTracks => Relation.AlbumTracks,
        FetchEdge.ArtistPopular => Relation.ArtistPopular,
        FetchEdge.ArtistAlbums => Relation.ArtistAlbums,
        FetchEdge.ArtistSingles => Relation.ArtistSingles,
        FetchEdge.ArtistCompilations => Relation.ArtistCompilations,
        FetchEdge.ArtistRelated => Relation.ArtistRelated,
        _ => null,
    };

    /// <summary>The table the relation's PARENTS live in.</summary>
    public static Table? ParentTable(Scope scope, Relation relation) => relation switch
    {
        Relation.AlbumTracks => scope.Albums,
        Relation.ArtistPopular or Relation.ArtistAlbums or Relation.ArtistSingles or Relation.ArtistCompilations
            or Relation.ArtistAppearsOn or Relation.ArtistRelated => scope.Artists,
        _ => null,
    };

    /// <summary>The table the relation's CHILDREN live in.</summary>
    public static Table? ChildTable(Scope scope, Relation relation) => relation switch
    {
        Relation.AlbumTracks or Relation.ArtistPopular => scope.Tracks,
        Relation.ArtistAlbums or Relation.ArtistSingles or Relation.ArtistCompilations or Relation.ArtistAppearsOn => scope.Albums,
        Relation.ArtistRelated => scope.Artists,
        _ => null,
    };

    /// <summary>The live relation in <paramref name="scope"/>.</summary>
    public static EdgeTableBase? Edges(Scope scope, Relation relation) => relation switch
    {
        Relation.AlbumTracks => scope.Edges.AlbumTracks,
        Relation.ArtistPopular => scope.Edges.ArtistPopular,
        Relation.ArtistAlbums => scope.Edges.ArtistAlbums,
        Relation.ArtistSingles => scope.Edges.ArtistSingles,
        Relation.ArtistCompilations => scope.Edges.ArtistCompilations,
        Relation.ArtistAppearsOn => scope.Edges.ArtistAppearsOn,
        Relation.ArtistRelated => scope.Edges.ArtistRelated,
        _ => null,
    };

    /// <summary>The artist lists an artist page offers to the disk on mount (the popular list and the facets also ride the
    /// edge door; the overview's two never do).</summary>
    public static ReadOnlySpan<Relation> ArtistRelations =>
    [
        Relation.ArtistPopular, Relation.ArtistAlbums, Relation.ArtistSingles, Relation.ArtistCompilations,
        Relation.ArtistAppearsOn, Relation.ArtistRelated,
    ];
}

public static partial class Store
{
    // ── the write ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>UI THREAD (C1). One parent's album or artist list as text, gated as a playlist's is minus the revision
    /// (<see cref="ListWrite.IsSettled"/>): null when the store is closed, the list is not a settled whole, or a member
    /// has no identity (a hole: an album page that did not arrive, a member the commit skipped).</summary>
    static ListSnapshot? SnapshotEntityList(Scope scope, Relation relation, int parent)
    {
        if (!s_open) return null;
        Table? parents = EntityLists.ParentTable(scope, relation), children = EntityLists.ChildTable(scope, relation);
        if (parents is null || children is null || parent <= Table.None || parent >= parents.Count) return null;
        string parentUri = KeyText(parents.Id[parent]);
        if (parentUri.Length == 0) return null;
        ListRow[]? rows;
        EntityId[] ids;
        switch (relation)
        {
            case Relation.AlbumTracks:
                {
                    var edges = scope.Edges.AlbumTracks;
                    rows = EntityRows(edges, parent, children, out ids);
                    if (rows is null) return null;
                    ReadOnlySpan<AlbumTrackEdge> payload = edges.Payload(parent);
                    for (int i = 0; i < rows.Length; i++)
                        rows[i] = rows[i] with { Depth = payload[i].Disc, WirePos = payload[i].Number };
                    break;
                }
            case Relation.ArtistAppearsOn:
                {
                    var edges = scope.Edges.ArtistAppearsOn;
                    rows = EntityRows(edges, parent, children, out ids);
                    if (rows is null) return null;
                    ReadOnlySpan<DiscographyEdge> payload = edges.Payload(parent);
                    for (int i = 0; i < rows.Length; i++) rows[i] = rows[i] with { Flags = payload[i].Kind };
                    break;
                }
            case Relation.ArtistPopular: rows = EntityRows(scope.Edges.ArtistPopular, parent, children, out ids); break;
            case Relation.ArtistAlbums: rows = EntityRows(scope.Edges.ArtistAlbums, parent, children, out ids); break;
            case Relation.ArtistSingles: rows = EntityRows(scope.Edges.ArtistSingles, parent, children, out ids); break;
            case Relation.ArtistCompilations: rows = EntityRows(scope.Edges.ArtistCompilations, parent, children, out ids); break;
            case Relation.ArtistRelated: rows = EntityRows(scope.Edges.ArtistRelated, parent, children, out ids); break;
            default: return null;
        }
        if (rows is null) return null;
        // No revision (an empty head revision: judged by written_at), no playlist row count to rewrite, no Mix half.
        return new ListSnapshot(EntityLists.Key(relation, parentUri), "", rows, ids, null, Entities.Now, BuildStamp);
    }

    /// <summary>The members of one settled list: a text-form member's uri here, a GID member's packed id for the store
    /// thread to format (<see cref="KeyOf"/>). Null for a list that is not a settled whole or holds a hole.</summary>
    static ListRow[]? EntityRows<TEdge>(EdgeTable<TEdge> edges, int parent, Table children, out EntityId[] ids) where TEdge : unmanaged
    {
        ids = [];
        ReadOnlySpan<int> targets = edges.Targets(parent);
        if (!ListWrite.IsSettled(edges.State(parent), targets.Length, edges.Total(parent), ListWrite.AnyPending(edges.Pending(parent))))
            return null;
        int n = targets.Length;
        ListRow[] rows = n == 0 ? Array.Empty<ListRow>() : new ListRow[n];
        EntityId[] packed = n == 0 ? Array.Empty<EntityId>() : new EntityId[n];
        for (int i = 0; i < n; i++)
        {
            int target = targets[i];
            if (target <= Table.None || target >= children.Count) return null;
            EntityId id = children.Id[target];
            if (id.Form == EntityForm.None) return null;
            string uri = id.Form == EntityForm.Text ? Entities.Strings.Resolve(id.TextId) : "";
            packed[i] = id;
            rows[i] = new ListRow(uri, null, 0, null, 0, 0, 0, 0, RootlistKind.Item, 0, 0, null, null);
        }
        ids = packed;
        return rows;
    }

    // ── the read ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Read one parent's persisted album or artist list back and land it — <see cref="ReadList"/>'s twin for the
    /// entity lists (the edge door's disk leg, <c>Fetch.PlanEdge</c>, and the artist page's mount). The landing is the
    /// same: through <c>Entities.Commit</c>, Complete with its total, only while the live list is still Unknown, then
    /// <paramref name="then"/> (true when it landed). An artist's popular list restores the chart's answered bit with it
    /// (<see cref="ArtistFields.Chart"/> at <see cref="Authority.Thin"/>): the chart IS that list, and without the bit an
    /// offline page could never show the songs it has.
    /// <para>False when there is no store, the relation is not an entity list, or the queue refused (C8): the caller
    /// goes to the network. True means <paramref name="then"/> will run on the UI thread unless the scope was replaced (C7).</para></summary>
    public static bool ReadEntityList(Scope scope, Relation relation, EntityId parent, Action<bool>? then = null)
    {
        if (!s_open || parent.IsEmpty || !EntityLists.Persists(relation)) return false;
        string parentText = KeyText(parent);                 // UI thread: a text-form id resolves here, and only here
        return parentText.Length > 0 && ReadEntityListJob(scope, relation, parentText, parent, then);
    }

    /// <summary>The artist page's mount (offline plan §6.6): offer each of the artist's lists to the disk ONCE per scope
    /// (the edge door's own <see cref="EdgeTableBase.MarkDiskAsked"/> mark, so the door and the page never read one list
    /// twice), for every list nothing has answered yet. The overview's two lists (appears on, related) have no edge ask
    /// of their own, so without this they could never come from disk.</summary>
    public static void OfferArtistLists(Scope scope, int artist)
    {
        if (!s_open || artist <= Table.None || artist >= scope.Artists.Count) return;
        EntityId id = scope.Artists.Id[artist];
        if (id.IsEmpty) return;
        ReadOnlySpan<Relation> relations = EntityLists.ArtistRelations;
        for (int i = 0; i < relations.Length; i++)
        {
            EdgeTableBase? edges = EntityLists.Edges(scope, relations[i]);
            if (edges is null || edges.State(artist) != EdgeState.Unknown || edges.WasDiskAsked(artist)) continue;
            edges.MarkDiskAsked(artist);
            ReadEntityList(scope, relations[i], id);
        }
    }

    // The closure in its own method: `ReadListJob`'s reason.
    static bool ReadEntityListJob(Scope scope, Relation relation, string parentText, EntityId parent, Action<bool>? then)
    {
        uint epoch = scope.Epoch;
        return Enqueue(() => ReadEntityListCore(scope, relation, parentText, parent, epoch, then));
    }

    /// <summary>STORE THREAD. Stage the list, then post the landing (a miss with nobody to tell posts nothing).</summary>
    static void ReadEntityListCore(Scope scope, Relation relation, string parentText, EntityId parent, uint epoch, Action<bool>? then)
    {
        Db? db = s_db;
        Staging? found = null;
        int writtenAt = 0;
        if (db is not null)
        {
            Staging staging = Staging.Rent();
            try
            {
                if (StageEntityList(db, relation, parentText, staging, epoch, out int rows, out writtenAt))
                {
                    found = staging;
                    s_readRows += rows;
                }
            }
            catch (Exception ex) { s_faults++; Fault("list.read", ex); }
            if (found is null) Staging.Return(staging);
        }
        s_reads++;
        if (found is null && then is null) return;
        Post(() => LandEntityList(scope, relation, parent, epoch, found, writtenAt, then));
    }

    /// <summary>UI THREAD. <see cref="LandList"/>'s rule for an entity list: C7, then the commit only while the live list
    /// is still Unknown, then the continuation in a <c>finally</c>.</summary>
    static void LandEntityList(Scope scope, Relation relation, EntityId parent, uint epoch, Staging? staging, int writtenAt,
                               Action<bool>? then)
    {
        bool live = false, landed = false;
        try
        {
            if (scope.Epoch != epoch || !ReferenceEquals(scope, Entities.Current)) return;   // C7
            live = true;
            if (staging is not null && EntityLists.ParentTable(scope, relation) is { } parents
                && parents.TryGetSlot(parent, out int slot) && EntityLists.Edges(scope, relation) is { } edges
                && edges.State(slot) == EdgeState.Unknown)
            {
                Entities.Commit(staging);
                landed = true;
                // An album's track list says how old it is (offline plan 6.2/6.3, O7 R5): registered under the album, which
                // the page's stamp reads (Fetch.AnsweredAt) until a live answer lands (PrepareEntityListsTouchedBy). Only the
                // album's: an artist's six lists share one parent id, and none of them is the page's stamp.
                if (relation == Relation.AlbumTracks) Fetch.ListWritten(parent, writtenAt);
            }
        }
        finally
        {
            if (staging is not null) Staging.Return(staging);
            if (live) then?.Invoke(landed);
        }
    }

    /// <summary>STORE THREAD. The head, then the rows in order, staged as ONE whole-list run (Complete, total = rows)
    /// exactly as a wire answer stages it: the disc and number on <c>B0</c>/<c>U0</c> for an album, the release kind on
    /// <c>B0</c> for "appears on". False — a miss — for no head, a head this build does not trust
    /// (<see cref="ListWrite.Trusts"/>), a member with no uri, or a row count that disagrees with the head.</summary>
    static bool StageEntityList(Db db, Relation relation, string parentText, Staging s, uint epoch, out int rows, out int writtenAt)
    {
        rows = 0;
        writtenAt = 0;
        string key = EntityLists.Key(relation, parentText);
        int total;
        using (var head = db.Read.CreateCommand())
        {
            head.CommandText = "SELECT total,written_by,written_at FROM list_head WHERE scope_id=$s AND list=$l;";
            head.Parameters.Add(new SqliteParameter("$s", s_scopeId));
            head.Parameters.Add(new SqliteParameter("$l", key));
            using SqliteDataReader r = head.ExecuteReader();
            if (!r.Read()) return false;
            total = r.IsDBNull(0) ? -1 : (int)r.GetInt64(0);
            if (total < 0 || !ListWrite.Trusts(ColumnText(r, 1))) return false;
            writtenAt = r.IsDBNull(2) ? 0 : Store.ToApp(r.GetInt64(2));
        }

        s.Epoch = epoch;
        s.Authority = Authority.Thin;
        ListMark mark = MarkOf(s);
        StagedId parent = Stage(s, parentText);
        if (parent.IsEmpty) return false;
        using (var items = db.Read.CreateCommand())
        {
            items.CommandText = "SELECT uri,flags,depth,wire_pos FROM list_item WHERE scope_id=$s AND list=$l ORDER BY position;";
            items.Parameters.Add(new SqliteParameter("$s", s_scopeId));
            items.Parameters.Add(new SqliteParameter("$l", key));
            using SqliteDataReader read = items.ExecuteReader();
            while (read.Read())
            {
                StagedId target = Stage(s, ColumnText(read, 0));
                if (target.IsEmpty) { Rewind(s, in mark); return false; }
                ref StagedEdge edge = ref s.Edges.Add();
                edge.Target = target;
                if (relation == Relation.AlbumTracks)
                {
                    edge.B0 = (byte)ColumnInt(read, 2);
                    edge.U0 = (ushort)ColumnInt(read, 3);
                }
                else if (relation == Relation.ArtistAppearsOn) edge.B0 = (byte)ColumnInt(read, 1);
                rows++;
            }
        }
        if (rows != total) { Rewind(s, in mark); return false; }
        s.Edges.Run(relation, in parent, mark.Edges, rows, EdgeState.Complete, rows);
        // The chart is the popular list: the bit that says "the chart answered" comes back with it (Thin: any live
        // answer replaces it), so an offline artist page shows the songs it saved (offline plan §6.6).
        if (relation == Relation.ArtistPopular) s.Artists.RowFor(parent, Authority.Thin, (uint)ArtistFields.Chart);
        return true;
    }
}
