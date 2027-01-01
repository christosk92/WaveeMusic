// ── Entities/Store.RowEdges.cs — SHELL (the row's own relations on disk; 2026-12-16) ───────────────────────────────────
//
// A ROW'S OWN RUNS. Some groups are not columns: a track's `Artists` bit IS its `TrackArtists` run (the credit line and the
// click targets behind it), its `Tags` bit IS its `TrackTags` run, an album's `Artists` bit IS its `AlbumArtists` run. Until
// this file nothing persisted those runs, so the shapes masked the three bits out of what a restart restores (bug C,
// 2026-09-15: a bit with no data behind it is a promise the disk cannot keep). The cost of that mask was the owner's report
// on 2026-12-16: every track of every playlist reopened after a relaunch re-asked TrackV4 + kind 6 for its credits and chips
// — on a slow link the whole list's metadata again, every launch — and every album re-asked AlbumV4 for its billed artists.
//
// The runs now live in the tables built for them, `edge` + `edge_state`, keyed by the persisted `EdgeRelation` numbers that
// already existed (TrackArtists 1, AlbumArtists 2, TrackTags 16). NO DDL changes, so the file's fingerprint stays put and
// nobody's cache is dropped to make room.
//
//   WRITE  `RowWriter.SaveRun`, from a shape's `Save`, INSIDE the row's own write-behind transaction: the whole run the same
//          answer staged for that row — never one off a live table — and its `edge_state` marker. The shape adds the group
//          bit to the row's persisted `known` ONLY when the run was written, so `known` and the run are true together or
//          not at all (the upsert ORs `known`, so the bit outlives a thinner later answer exactly as the run does).
//   READ   a shape's `Load` keeps the bit OFF and calls `RowReader.WantRun`; after the rows, ONE query per relation per
//          read (`ReadRuns`) fetches the runs that exist, and `KindShape.LandRun` stages each one exactly as the decoder
//          stages it — then, and only then, sets the bit. A row whose run is missing keeps the bit off and is asked again:
//          the pre-2026-12-16 behaviour, never a blank line sealed as known.
//   REFS   A cached row is only as good as the rows it is NAMED through: a track paints its album's title and its artists'
//          names off THEIR rows, an album its billed artists', an episode its show's. `ReadRefs` loads those in the same
//          read, so Commit fills them instead of allocating empty stubs, and `VerifyRefs` takes back the bit of a
//          reference the disk has no name for: `Album`, `Show`, or `Artists` with its run. A hole is asked for again.
//   SWEEP  an evicted row takes its runs with it (`DeleteRows`); "Clear metadata" already drops every non-library edge.
//
// PAYLOADS. `TrackArtists`: children are the artists' uris; ordinal 0's payload is the row's credit line as the decoder
// joined it (UTF-8), so the line comes back byte-identical without a join over artist rows. `AlbumArtists`: children only.
// `TrackTags`: no children (the payload IS the row, Edges.cs) — each edge's payload is the chip's text, and an EMPTY run is
// a real answer ("this track has none", finding 27), which is what the `edge_state` marker is for.
//
// And the LRU clock: `TouchRead` moves `touched` forward for rows a page read off the disk. The sweep ranks by it
// (`SweepRow.Touched`: "when a page last read it"), but only a provider's answer ever wrote it — so a row served from
// the cache every day aged as if nobody used it, and the 30-day TTL took exactly the rows the cache was serving.
//
// Rules: C1 (store thread only; the arena is read, never interned), P4 (one IN query per relation per read).

using System.Text;
using Microsoft.Data.Sqlite;

namespace Wavee;

/// <summary>One persisted run read back: its children's uris and their payloads, in ordinal order. Empty for an
/// empty run whose <c>edge_state</c> marker says it was answered. Reused across a read (store thread).</summary>
public sealed class RowRun
{
    public readonly List<string> Children = new();
    public readonly List<byte[]?> Payloads = new();
    public int Count => Children.Count;
    internal void Clear() { Children.Clear(); Payloads.Clear(); }
}

public sealed partial class RowWriter
{
    SqliteConnection? _conn;
    SqliteTransaction? _tx;
    SqliteCommand? _edgeDelete, _edgeInsert, _edgeState;
    SqliteParameter? _pdKind, _pdParent, _piKind, _piParent, _piOrdinal, _piChild, _piPayload, _psKind, _psParent, _psTotal, _psAt;
    Staging? _indexed;
    readonly Dictionary<(Relation, string), int> _runs = new();

    internal void BeginBatch(SqliteConnection conn, SqliteTransaction tx)
    {
        _conn = conn;
        _tx = tx;
    }

    internal void EndBatch()
    {
        _edgeDelete?.Dispose(); _edgeInsert?.Dispose(); _edgeState?.Dispose();
        _edgeDelete = _edgeInsert = _edgeState = null;
        _conn = null; _tx = null;
        _indexed = null;
        _runs.Clear();
    }

    /// <summary>The WHOLE, Complete run this answer closed for <paramref name="relation"/> under <paramref name="parent"/>
    /// (its index into <see cref="StagedEdgeList.Runs"/>), or -1. The last one wins: a staging that closed the same
    /// parent twice carries the later answer last.</summary>
    public int RunOf(Relation relation, in StagedId parent)
    {
        if (!ReferenceEquals(_indexed, S))
        {
            _indexed = S;
            _runs.Clear();
            if (S.EdgesOrNull is { RunCount: > 0 } list)
            {
                var runs = list.Runs;
                for (int i = 0; i < runs.Length; i++)
                {
                    ref readonly var run = ref runs[i];
                    if (run.Offset >= 0 || run.State != EdgeState.Complete) continue;   // a page is a window, not the run
                    if (Store.KeyText(S, in run.Parent) is { } key) _runs[(run.Relation, key)] = i;
                }
            }
        }
        if (_runs.Count == 0 || Store.KeyText(S, in parent) is not { } wanted) return -1;
        return _runs.TryGetValue((relation, wanted), out int at) ? at : -1;
    }

    /// <summary>Write staged run <paramref name="run"/> as <paramref name="persisted"/> under <paramref name="parent"/>, in
    /// this row's transaction: the old run and marker go, the new ones land. <paramref name="line"/>, when set, rides as
    /// ordinal 0's payload (a track's credit line); <paramref name="textPayload"/> writes each edge's own text as its
    /// payload instead (descriptor chips). False — and nothing written — when a child cannot be spelled on this thread
    /// (a text-form id in the packed slot: <see cref="Store.BadKey"/>); the caller then leaves the group bit off.</summary>
    public bool SaveRun(int run, EdgeRelation persisted, in StagedId parent, TextRef line, bool textPayload)
    {
        if (run < 0 || _conn is null || S.EdgesOrNull is not { } list || run >= list.RunCount) return false;
        if (Store.KeyText(S, in parent) is not { } parentKey) return false;
        ref readonly var r = ref list.Runs[run];
        var edges = list.Span;
        if (r.Start < 0 || r.Length < 0 || r.Start + r.Length > edges.Length) return false;

        // Spell every child first: a run that cannot be written whole is not written at all.
        int n = r.Length;
        string[] children = n == 0 ? [] : new string[n];
        for (int i = 0; i < n; i++)
        {
            ref readonly var e = ref edges[r.Start + i];
            if (textPayload) { children[i] = ""; continue; }
            if (Store.KeyText(S, in e.Target) is not { } child) return false;
            children[i] = child;
        }

        PrepareEdgeCommands();
        _pdKind!.Value = _piKind!.Value = _psKind!.Value = (long)(byte)persisted;
        _pdParent!.Value = _piParent!.Value = _psParent!.Value = parentKey;
        _edgeDelete!.ExecuteNonQuery();
        int ordinal = 0;
        for (int i = 0; i < n; i++)
        {
            ref readonly var e = ref edges[r.Start + i];
            object payload = DBNull.Value;
            if (textPayload)
            {
                if (e.Text.IsEmpty) continue;                       // the commit skips an empty chip too
                payload = S.Utf8(e.Text).ToArray();
            }
            else if (ordinal == 0 && !line.IsEmpty) payload = S.Utf8(line).ToArray();
            _piOrdinal!.Value = (long)ordinal++;
            _piChild!.Value = children[i];
            _piPayload!.Value = payload;
            _edgeInsert!.ExecuteNonQuery();
        }
        _psTotal!.Value = (long)ordinal;
        _psAt!.Value = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _edgeState!.ExecuteNonQuery();
        return true;
    }

    void PrepareEdgeCommands()
    {
        if (_edgeDelete is not null) return;
        long scope = Store.ScopeIdForStore;
        _edgeDelete = _conn!.CreateCommand();
        _edgeDelete.Transaction = _tx;
        _edgeDelete.CommandText = "DELETE FROM edge WHERE scope_id=$s AND kind=$k AND parent=$p;";
        _edgeDelete.Parameters.Add(new SqliteParameter("$s", scope));
        _edgeDelete.Parameters.Add(_pdKind = new SqliteParameter("$k", 0L));
        _edgeDelete.Parameters.Add(_pdParent = new SqliteParameter("$p", ""));

        _edgeInsert = _conn.CreateCommand();
        _edgeInsert.Transaction = _tx;
        _edgeInsert.CommandText = "INSERT OR REPLACE INTO edge(scope_id,kind,parent,ordinal,child,payload) VALUES($s,$k,$p,$o,$c,$y);";
        _edgeInsert.Parameters.Add(new SqliteParameter("$s", scope));
        _edgeInsert.Parameters.Add(_piKind = new SqliteParameter("$k", 0L));
        _edgeInsert.Parameters.Add(_piParent = new SqliteParameter("$p", ""));
        _edgeInsert.Parameters.Add(_piOrdinal = new SqliteParameter("$o", 0L));
        _edgeInsert.Parameters.Add(_piChild = new SqliteParameter("$c", ""));
        _edgeInsert.Parameters.Add(_piPayload = new SqliteParameter("$y", DBNull.Value));

        _edgeState = _conn.CreateCommand();
        _edgeState.Transaction = _tx;
        _edgeState.CommandText = "INSERT OR REPLACE INTO edge_state(scope_id,kind,parent,state,total,version,fetched_at) VALUES($s,$k,$p,$t,$n,0,$f);";
        _edgeState.Parameters.Add(new SqliteParameter("$s", scope));
        _edgeState.Parameters.Add(_psKind = new SqliteParameter("$k", 0L));
        _edgeState.Parameters.Add(_psParent = new SqliteParameter("$p", ""));
        _edgeState.Parameters.Add(new SqliteParameter("$t", (long)(byte)EdgeState.Complete));
        _edgeState.Parameters.Add(_psTotal = new SqliteParameter("$n", 0L));
        _edgeState.Parameters.Add(_psAt = new SqliteParameter("$f", 0L));
    }
}

public sealed partial class RowReader
{
    internal readonly record struct PendingRun(EdgeRelation Relation, string Parent, int Index);

    internal readonly List<PendingRun> Pending = new();
    internal readonly List<string> StaleTouches = new();
    int _touchBefore = int.MinValue;

    internal bool HasPendingRuns => Pending.Count > 0;
    internal bool HasStaleTouches => StaleTouches.Count > 0;

    /// <summary>Ask for this row's persisted <paramref name="relation"/> once the read's rows are in.
    /// <paramref name="index"/> is the row's index in its kind's staged list (what <see cref="KindShape.LandRun"/> gets).</summary>
    public void WantRun(EdgeRelation relation, int index)
    {
        if (R.IsDBNull(0)) return;
        Pending.Add(new PendingRun(relation, R.GetString(0), index));
    }

    /// <summary>The read loop's per-row hook, before the shape's <c>Load</c>: a row last touched more than
    /// <see cref="Store.TouchSeconds"/> ago is queued for <see cref="Store.TouchRead"/>.</summary>
    internal void NoteRead()
    {
        if (_touchBefore == int.MinValue) _touchBefore = Entities.Now - Store.TouchSeconds;
        if (Touched < _touchBefore && !R.IsDBNull(0)) StaleTouches.Add(R.GetString(0));
    }
}

public static partial class Store
{
    /// <summary>A cache hit moves a row's <c>touched</c> at most once a day: the LRU is coarse on purpose, and a page
    /// mount must not turn every read into a write.</summary>
    public const int TouchSeconds = 24 * 60 * 60;

    /// <summary>The scope id the store thread binds — for the row writer's edge commands.</summary>
    internal static long ScopeIdForStore => s_scopeId;

    /// <summary>A <see cref="StagedId"/> as the uri text the <c>edge</c> table keys by: the arena's text, or a GID
    /// formatted here. Null for an empty id, and for a TEXT-form id in the packed slot, which this thread may not resolve
    /// (counted, like <see cref="RowWriter.Emit(in StagedId,uint,int,int)"/>'s drop).</summary>
    internal static string? KeyText(Staging s, in StagedId id)
    {
        if (!id.Text.IsEmpty) return Encoding.UTF8.GetString(s.Utf8(id.Text));
        if (id.Packed.IsEmpty) return null;
        if (id.Packed.Form != EntityForm.Gid) { BadKey(id.Packed.Form); return null; }
        Span<char> chars = stackalloc char[EntityId.MaxGidTextChars];
        return new string(chars[..id.Packed.Format(chars)]);
    }

    /// <summary>The persisted relations of <paramref name="shape"/> as a sql list, or null when it keeps none.</summary>
    static string? RowEdgeKinds(KindShape shape)
    {
        var kinds = shape.RowRelations;
        if (kinds.IsEmpty) return null;
        var sb = new StringBuilder(8);
        for (int i = 0; i < kinds.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append((byte)kinds[i]);
        }
        return sb.ToString();
    }

    /// <summary>The read's wanted runs: one query per relation per <see cref="ReadChunk"/> parents, each found run handed
    /// to <see cref="KindShape.LandRun"/>. A failure is a miss (the bits stay off), never a fault the read dies of.</summary>
    static void ReadRuns(Db db, KindShape shape, RowReader reader, Staging staging)
    {
        var pending = reader.Pending;
        var run = new RowRun();
        try
        {
            var relations = shape.RowRelations;
            for (int k = 0; k < relations.Length; k++)
            {
                EdgeRelation relation = relations[k];
                var parents = new List<RowReader.PendingRun>();
                foreach (var p in pending) if (p.Relation == relation) parents.Add(p);
                for (int from = 0; from < parents.Count; from += ReadChunk)
                {
                    int take = Math.Min(ReadChunk, parents.Count - from);
                    var byParent = new Dictionary<string, int>(take, StringComparer.Ordinal);
                    using var cmd = db.Read.CreateCommand();
                    var sb = new StringBuilder(256);
                    // The marker LEFT JOIN its edges: an answered-empty run is one row with a NULL ordinal.
                    sb.Append("SELECT st.parent, e.ordinal, e.child, e.payload FROM edge_state st LEFT JOIN edge e ")
                      .Append("ON e.scope_id=st.scope_id AND e.kind=st.kind AND e.parent=st.parent ")
                      .Append("WHERE st.scope_id=$s AND st.kind=$k AND st.parent IN (");
                    cmd.Parameters.Add(new SqliteParameter("$s", s_scopeId));
                    cmd.Parameters.Add(new SqliteParameter("$k", (long)(byte)relation));
                    for (int i = 0; i < take; i++)
                    {
                        var p = parents[from + i];
                        byParent[p.Parent] = p.Index;
                        if (i > 0) sb.Append(',');
                        sb.Append("$p").Append(i);
                        cmd.Parameters.Add(new SqliteParameter("$p" + i, p.Parent));
                    }
                    sb.Append(") ORDER BY st.parent, e.ordinal;");
                    cmd.CommandText = sb.ToString();

                    using SqliteDataReader r = cmd.ExecuteReader();
                    string? current = null;
                    while (r.Read())
                    {
                        string parent = r.GetString(0);
                        if (!string.Equals(parent, current, StringComparison.Ordinal))
                        {
                            if (current is not null && byParent.TryGetValue(current, out int at)) shape.LandRun(staging, at, relation, run);
                            current = parent;
                            run.Clear();
                        }
                        if (r.IsDBNull(1)) continue;                            // the empty run's marker row
                        run.Children.Add(r.IsDBNull(2) ? "" : r.GetString(2));
                        run.Payloads.Add(r.IsDBNull(3) ? null : r.GetFieldValue<byte[]>(3));
                    }
                    if (current is not null && byParent.TryGetValue(current, out int last)) shape.LandRun(staging, last, relation, run);
                    run.Clear();
                }
            }
        }
        catch (Exception ex) { s_faults++; Fault("read.runs", ex); }
        finally { pending.Clear(); }
    }

    /// <summary>Load the rows the ones just read are named through (a track's album and credited artists, an album's billed
    /// artists, an episode's show) into the same staging, then <see cref="VerifyRefs"/>. Returns the rows it read.</summary>
    static int ReadRefs(Db db, KindShape shape, Staging staging)
    {
        if (shape.Kind is not (EntityKind.Track or EntityKind.Album or EntityKind.Episode)) return 0;
        int rows = 0;
        try
        {
            if (shape.Kind == EntityKind.Track
                && s_shapes[(byte)EntityKind.Album] is { } albumSql
                && staging.TracksOrNull is { Count: > 0 } tracks)
            {
                var albumUris = new HashSet<string>(StringComparer.Ordinal);
                foreach (ref readonly var row in tracks.Span)
                    if (!row.AlbumUri.IsEmpty && KeyText(staging, in row.AlbumUri) is { Length: > 0 } key)
                        albumUris.Add(key);
                rows += ReadByUris(db, albumSql, albumUris, staging, readRuns: true);
            }

            if (s_shapes[(byte)EntityKind.Artist] is { } artistSql
                && staging.EdgesOrNull is { RunCount: > 0 } edges)
            {
                var artistUris = new HashSet<string>(StringComparer.Ordinal);
                var edgeSpan = edges.Span;
                foreach (ref readonly var run in edges.Runs)
                {
                    if (run.Relation is not (Relation.TrackArtists or Relation.AlbumArtists)) continue;
                    int end = Math.Min(run.Start + run.Length, edgeSpan.Length);
                    for (int j = Math.Max(0, run.Start); j < end; j++)
                        if (KeyText(staging, in edgeSpan[j].Target) is { Length: > 0 } key)
                            artistUris.Add(key);
                }
                rows += ReadByUris(db, artistSql, artistUris, staging, readRuns: false);
            }

            if (shape.Kind == EntityKind.Episode
                && s_shapes[(byte)EntityKind.Show] is { } showSql
                && staging.EpisodesOrNull is { Count: > 0 } episodes)
            {
                var showUris = new HashSet<string>(StringComparer.Ordinal);
                foreach (ref readonly var row in episodes.Span)
                    if (!row.ShowUri.IsEmpty && KeyText(staging, in row.ShowUri) is { Length: > 0 } key)
                        showUris.Add(key);
                rows += ReadByUris(db, showSql, showUris, staging, readRuns: false);
            }
        }
        catch (Exception ex) { s_faults++; Fault("read.refs", ex); }
        finally { VerifyRefs(shape.Kind, staging); }
        return rows;
    }

    static int ReadByUris(Db db, ShapeSql sql, HashSet<string> uriSet, Staging staging, bool readRuns)
    {
        if (uriSet.Count == 0) return 0;
        var uris = new List<string>(uriSet);
        var reader = new RowReader { S = staging };
        int loaded = 0;
        for (int from = 0; from < uris.Count; from += ReadChunk)
        {
            int take = Math.Min(ReadChunk, uris.Count - from);
            using var cmd = db.Read.CreateCommand();
            cmd.CommandText = SelectSql(sql, take);
            cmd.Parameters.Add(new SqliteParameter("$s", s_scopeId));
            for (int i = 0; i < take; i++)
                cmd.Parameters.Add(new SqliteParameter("$u" + i, uris[from + i]));
            using SqliteDataReader r = cmd.ExecuteReader();
            reader.R = r;
            while (r.Read())
            {
                reader.NoteRead();
                sql.Shape.Load(reader, staging);
                loaded++;
            }
        }
        if (readRuns && reader.HasPendingRuns) ReadRuns(db, sql.Shape, reader, staging);
        if (reader.HasStaleTouches) TouchRead(db, sql.Shape.Table, reader);
        return loaded;
    }

    /// <summary>A reference with no name behind it is not an answer (the decoders' rule, <c>Node.ContainerNamed</c>): its bit comes
    /// off and the planner asks for it. An album with no title takes <see cref="TrackFields.Album"/>, a show
    /// <see cref="EpisodeFields.Show"/>. An artist with no name takes the Artists bit AND the run: a run that landed without its
    /// names drew ", ," for as long as the answer took.</summary>
    static void VerifyRefs(EntityKind kind, Staging staging)
    {
        if (kind == EntityKind.Episode)
        {
            if (staging.EpisodesOrNull is not { Count: > 0 } episodes) return;
            var namedShows = new HashSet<string>(StringComparer.Ordinal);
            if (staging.ShowsOrNull is { Count: > 0 } shows)
                foreach (ref readonly var w in shows.Span)
                    if ((w.Known & (uint)ShowFields.Title) != 0 && !w.Title.IsEmpty && KeyText(staging, in w.Id) is { Length: > 0 } k)
                        namedShows.Add(k);
            foreach (ref var row in episodes.Span)
                if ((row.Known & (uint)EpisodeFields.Show) != 0 && !row.ShowUri.IsEmpty
                    && (KeyText(staging, in row.ShowUri) is not { Length: > 0 } k || !namedShows.Contains(k)))
                    row.Known &= ~(uint)EpisodeFields.Show;
            return;
        }

        var namedArtists = new HashSet<string>(StringComparer.Ordinal);
        if (staging.ArtistsOrNull is { Count: > 0 } artists)
            foreach (ref readonly var a in artists.Span)
                if ((a.Known & (uint)ArtistFields.Identity) != 0 && !a.Name.IsEmpty && KeyText(staging, in a.Id) is { Length: > 0 } k)
                    namedArtists.Add(k);

        if (kind == EntityKind.Track && staging.TracksOrNull is { Count: > 0 } stagedTracks)
        {
            var namedAlbums = new HashSet<string>(StringComparer.Ordinal);
            if (staging.AlbumsOrNull is { Count: > 0 } albums)
                foreach (ref readonly var a in albums.Span)
                    if ((a.Known & (uint)AlbumFields.Identity) != 0 && !a.Title.IsEmpty && KeyText(staging, in a.Id) is { Length: > 0 } k)
                        namedAlbums.Add(k);

            foreach (ref var row in stagedTracks.Span)
                if ((row.Known & (uint)TrackFields.Album) != 0 && !row.AlbumUri.IsEmpty
                    && (KeyText(staging, in row.AlbumUri) is not { Length: > 0 } k || !namedAlbums.Contains(k)))
                    row.Known &= ~(uint)TrackFields.Album;
        }

        if (staging.EdgesOrNull is not { RunCount: > 0 } edges) return;

        HashSet<string>? badTracks = null, badAlbums = null;
        var edgeSpan = edges.Span;
        var runs = edges.Runs;
        for (int i = 0; i < runs.Length; i++)
        {
            ref readonly var run = ref runs[i];
            if (run.Relation is not (Relation.TrackArtists or Relation.AlbumArtists)) continue;
            int end = Math.Min(run.Start + run.Length, edgeSpan.Length);
            bool missing = false;
            for (int j = Math.Max(0, run.Start); j < end; j++)
                if (KeyText(staging, in edgeSpan[j].Target) is not { Length: > 0 } k || !namedArtists.Contains(k))
                    { missing = true; break; }
            if (!missing || KeyText(staging, in run.Parent) is not { Length: > 0 } parent) continue;
            if (run.Relation == Relation.TrackArtists) (badTracks ??= new(StringComparer.Ordinal)).Add(parent);
            else (badAlbums ??= new(StringComparer.Ordinal)).Add(parent);
            edges.DropRun(i);      // last: it empties the parent `run` still points at
        }

        if (badTracks is not null && staging.TracksOrNull is { Count: > 0 } tracks)
            foreach (ref var row in tracks.Span)
                if (KeyText(staging, in row.Id) is { Length: > 0 } k && badTracks.Contains(k))
                    row.Known &= ~(uint)TrackFields.Artists;
        if (badAlbums is not null && staging.AlbumsOrNull is { Count: > 0 } albums2)
            foreach (ref var row in albums2.Span)
                if (KeyText(staging, in row.Id) is { Length: > 0 } k && badAlbums.Contains(k))
                    row.Known &= ~(uint)AlbumFields.Artists;
    }

    /// <summary>UI thread: drop referenced album/artist/show rows (and the albums' <c>AlbumArtists</c> runs) already answered in
    /// this session so a stale disk read cannot overwrite newer provider data.</summary>
    static void PruneAnsweredRefs(Scope scope, EntityKind kind, Staging staging)
    {
        if (kind == EntityKind.Episode)
        {
            if (staging.ShowsOrNull is { Count: > 0 } shows)
                foreach (ref var row in shows.Span)
                    if (TryFind(scope.Shows, staging, in row.Id, out int slot)
                        && scope.Shows.FetchedAt[slot] != 0 && !scope.Shows.Title[slot].IsEmpty)
                        row.Id = default;
            return;
        }
        if (kind is not (EntityKind.Track or EntityKind.Album)) return;
        if (kind == EntityKind.Track && staging.AlbumsOrNull is { Count: > 0 } albums)
            foreach (ref var row in albums.Span)
                if (TryFind(scope.Albums, staging, in row.Id, out int slot)
                    && scope.Albums.FetchedAt[slot] != 0 && !scope.Albums.Title[slot].IsEmpty)
                    row.Id = default;
        if (staging.ArtistsOrNull is { Count: > 0 } artists)
            foreach (ref var row in artists.Span)
                if (TryFind(scope.Artists, staging, in row.Id, out int slot)
                    && scope.Artists.FetchedAt[slot] != 0 && !scope.Artists.Name[slot].IsEmpty)
                    row.Id = default;
        if (kind == EntityKind.Track && staging.EdgesOrNull is { RunCount: > 0 } edges)
        {
            var runs = edges.Runs;
            for (int i = 0; i < runs.Length; i++)
                if (runs[i].Relation == Relation.AlbumArtists
                    && TryFind(scope.Albums, staging, in runs[i].Parent, out int slot)
                    && scope.Albums.FetchedAt[slot] != 0)
                    edges.DropRun(i);
        }
    }

    static bool TryFind(Table table, Staging s, in StagedId id, out int slot)
    {
        if (!id.Text.IsEmpty) return table.TryGetSlot(s.Utf8(id.Text), out slot);
        if (!id.Packed.IsEmpty) return table.TryGetSlot(id.Packed, out slot);
        slot = Table.None;
        return false;
    }

    /// <summary>Move <c>touched</c> to now for the rows a read found more than a day stale. One transaction per read, on
    /// the write connection; a failure only leaves the clock where it was.</summary>
    static void TouchRead(Db db, string table, RowReader reader)
    {
        var uris = reader.StaleTouches;
        try
        {
            lock (db.WriteLock)
            {
                using SqliteTransaction tx = db.Write.BeginTransaction();
                using var cmd = db.Write.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"UPDATE {table} SET touched=max(touched,$t) WHERE scope_id=$s AND uri=$u;";
                cmd.Parameters.Add(new SqliteParameter("$t", ToUnix(Entities.Now)));
                cmd.Parameters.Add(new SqliteParameter("$s", s_scopeId));
                var pu = new SqliteParameter("$u", "");
                cmd.Parameters.Add(pu);
                foreach (string uri in uris)
                {
                    pu.Value = uri;
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }
        catch (Exception ex) { s_faults++; Fault("touch", ex); }
        finally { uris.Clear(); }
    }

}
