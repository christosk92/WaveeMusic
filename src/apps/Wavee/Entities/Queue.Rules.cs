// ── Entities/Queue.Rules.cs ───────────────────────────────────────────────────────────────────────────────────────
// the Wave 5 queue rules: the section split, QueueSlots, QueueMovePlan, QueueOrder (move · follow · skip) and the
// session writes a verb, a drop and a controller land through
//
// Role: CORE
// Owner: Q
// Wave: 5
// Budget: 550 lines — a NAMED PARTIAL of Queue.cs, whose Wave 1 model already passed §2's 250 on its own
// Spec: ch 21 §8 (QueueSlots / QueueMovePlan / QueueOrder, ported), §6.4 (the verbs), §7 (forward-looking only);
//       gap register G-074 Q half (the cursor-aware, duplicate-safe enqueue). G-070's context load and G-080's shuffle
//       order and autoplay append are ONE path in the playback host (B3, Playback.Host.Context.cs), not restated here
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// THE DIVIDER. A queue surface shows what comes AFTER the row the deck is on, and nothing before it (ch 21 §0 #5).
// Locally that row is the reducer's cursor; for a remote device's mirrored list, or a session nothing has played yet,
// it is the NowPlaying row (`Divider`). Sections are a row's PROVENANCE, not its position: a user-queued row is
// "Next in queue", an autoplay row is "Autoplay", everything else is "Next up" (`SectionOf`).
//
// FOLLOW. The storage invariant is that buckets describe the cursor — history before it, the deck ON it, the user's
// rows next, then the continuation (Queue.cs's header). The reducer only MOVES the cursor, so something has to put the
// buckets back: `Follow` does, in one pass, never moving the cursor's own index (a retreat that leaves a continuation
// row in front of queued rows slides the queued rows forward — only rows AFTER the cursor ever move). Every write in
// this file follows first, so an edit always lands against the list the listener is actually hearing. The playback
// host should follow after each drain too, so the surfaces that read buckets directly (the NPV "Next up", the sidebar
// feed) stay exact between edits.
//
// EDITS ARE WHOLE-RUN REWRITES over a pooled copy. `EdgeTable.Insert` updates an EXISTING target in place — right for a
// like, wrong for a queue, where the same recording may legitimately sit twice — so a queue splice copies the run into
// rented buffers, edits them with the pure rules below and lands them in one `ReplaceRun`. Tens to hundreds of rows at
// human rate; nothing allocates after the pool warms (P8). A local write is authoritative, so no pending bit is set.

using System.Buffers;

namespace Wavee;

// ── 1. the vocabulary ch 21 §8 ports ───────────────────────────────────────────────────────────────────────────────

/// <summary>The three upcoming sections, in display order.</summary>
public enum QueueSection : byte { Queue, NextUp, Autoplay }

/// <summary>What one slot of the upcoming list IS. Headers and "Show more" rows are not items but still occupy a slot,
/// because the reorder geometry counts every child of the wrapped column.</summary>
public enum QueueSlotKind : byte { Row, Header, More }

/// <summary>One slot as the reorder sees it. <see cref="Pos"/> is the SECTION-relative row index for a row, the segment's index for an AI DJ
/// segment header (<see cref="IsSegmentHeader"/>), −1 otherwise.</summary>
public readonly record struct QueueSlot(QueueSlotKind Kind, QueueSection Section, int Pos)
{
    public static QueueSlot Header(QueueSection section) => new(QueueSlotKind.Header, section, -1);
    /// <summary>An AI DJ segment's header (<see cref="QueueProps.Segments"/>[<see cref="Pos"/>]) in place of its section's one header.</summary>
    public bool IsSegmentHeader => Kind == QueueSlotKind.Header && Pos >= 0;
    public static QueueSlot More(QueueSection section) => new(QueueSlotKind.More, section, -1);
    public static QueueSlot Row(QueueSection section, int pos) => new(QueueSlotKind.Row, section, pos);
    public bool IsRow => Kind == QueueSlotKind.Row;
}

/// <summary>The verdict of one flat reorder commit.</summary>
public enum QueueMoveKind : byte { NoOp, Move, Refused }

/// <summary>What a flat <c>(from, to)</c> means: a section-local move (both positions section-relative), a refusal
/// (naming what was lifted), or nothing.</summary>
public readonly record struct QueueMove(QueueMoveKind Kind, QueueSection Section, int FromPos, int ToPos)
{
    public static QueueMove NoOp => new(QueueMoveKind.NoOp, QueueSection.Queue, -1, -1);
}

/// <summary>The upcoming list FLATTENED into reorder slots — the shape the panel renders and the shape
/// <see cref="QueueMovePlan"/> decides over are one list.</summary>
public static class QueueSlots
{
    /// <summary>Rows realized under the visual pagination: whole pages, never more than the section holds, and a page
    /// count of 0 still shows page one.</summary>
    public static int Realized(int count, int pages, int pageSize)
        => Math.Min(count, Math.Max(1, pages) * Math.Max(1, pageSize));

    /// <summary>The most slots <see cref="Build"/> can write: every row, three headers, three more-rows.</summary>
    public static int Capacity(int queue, int nextUp, int autoplay) => queue + nextUp + autoplay + 6;

    /// <summary>Flatten the three sections into <paramref name="dst"/>. A section with no rows contributes NOTHING,
    /// header included; autoplay rows are listed only while the toggle is on; <paramref name="headers"/> is false for the
    /// stage's continuous list. <paramref name="lead"/> (AI DJ, <c>QueueProps.Lead</c>): Next up's first rows play before the user's
    /// queue, so they are listed first, under their own segment header; the rest of Next up follows the queue (its segments split there,
    /// <c>Shell.QueueModel.WithSegments</c>). Returns the slots written.</summary>
    public static int Build(int queue, int shownQueue, int nextUp, int shownNextUp, int autoplay, int shownAutoplay,
                            bool autoplayOn, bool headers, Span<QueueSlot> dst, ReadOnlySpan<int> segmentStarts = default, int lead = 0)
    {
        int n = 0;
        lead = queue > 0 ? Math.Clamp(lead, 0, Math.Clamp(shownNextUp, 0, nextUp)) : 0;
        if (lead > 0) Append(dst, ref n, QueueSection.NextUp, nextUp, shownNextUp, headers, segmentStarts, 0, lead);
        Append(dst, ref n, QueueSection.Queue, queue, shownQueue, headers);
        Append(dst, ref n, QueueSection.NextUp, nextUp, shownNextUp, headers, segmentStarts, lead);
        if (autoplayOn) Append(dst, ref n, QueueSection.Autoplay, autoplay, shownAutoplay, headers);
        return n;
    }

    /// <summary>The most slots <see cref="Build"/> writes with <paramref name="segments"/> segment headers in place of Next up's one.</summary>
    public static int Capacity(int queue, int nextUp, int autoplay, int segments) => Capacity(queue, nextUp, autoplay) + Math.Max(0, segments - 1);

    /// <summary>A section's slots, its rows <paramref name="from"/> to <paramref name="until"/> (−1: to its end, then its "Show more").
    /// <paramref name="segmentStarts"/> (AI DJ, ascending positions in the section) puts one header before each segment's first row in place
    /// of the section's one header: a header slot whose <see cref="QueueSlot.Pos"/> is the segment's index.</summary>
    static void Append(Span<QueueSlot> dst, ref int n, QueueSection section, int count, int shown, bool header, ReadOnlySpan<int> segmentStarts = default,
        int from = 0, int until = -1)
    {
        if (count <= 0) return;
        int rows = Math.Clamp(shown, 0, count);
        int end = until < 0 ? rows : Math.Min(until, rows);
        if (from >= end && until >= 0) return;
        bool grouped = header && !segmentStarts.IsEmpty;
        if (header && !grouped && from == 0 && n < dst.Length) dst[n++] = QueueSlot.Header(section);
        int segment = 0;
        while (segment < segmentStarts.Length && segmentStarts[segment] < from) segment++;
        for (int i = from; i < end && n < dst.Length; i++)
        {
            while (grouped && segment < segmentStarts.Length && segmentStarts[segment] <= i)
            {
                if (segmentStarts[segment] == i && n < dst.Length) dst[n++] = new QueueSlot(QueueSlotKind.Header, section, segment);
                segment++;
            }
            if (n < dst.Length) dst[n++] = QueueSlot.Row(section, i);
        }
        if (until < 0 && count > rows && n < dst.Length) dst[n++] = QueueSlot.More(section);
    }
}

/// <summary>The PURE decision behind the whole-list reorder: a flat display <c>(from, to)</c> (the engine's remove-then-
/// insert convention) → a section-local move, a refusal, or nothing. The legal window is <c>start ≤ to ≤ end − 1</c>
/// of the lifted row's own run — the shared boundary is claimed for the row's own section — so a single-row section
/// has exactly one legal slot and every other drop is a TOLD refusal, never a silent landing.</summary>
public static class QueueMovePlan
{
    public static QueueMove For(ReadOnlySpan<QueueSlot> slots, int from, int to)
    {
        if ((uint)from >= (uint)slots.Length || (uint)to >= (uint)slots.Length) return QueueMove.NoOp;
        var lifted = slots[from];
        if (!lifted.IsRow || to == from) return QueueMove.NoOp;

        int start = from, end = from + 1;
        while (start > 0 && IsRowOf(slots[start - 1], lifted.Section)) start--;
        while (end < slots.Length && IsRowOf(slots[end], lifted.Section)) end++;

        if (to < start || to > end - 1) return new QueueMove(QueueMoveKind.Refused, lifted.Section, lifted.Pos, -1);
        int toPos = to - start;
        return toPos == lifted.Pos ? QueueMove.NoOp : new QueueMove(QueueMoveKind.Move, lifted.Section, lifted.Pos, toPos);
    }

    /// <summary>Where a FOREIGN deposit at insertion slot <paramref name="slot"/> lands in the USER QUEUE: the number of
    /// queue rows above that boundary. Anywhere below the user queue appends to it; slot 0 is play-next.</summary>
    public static int InsertIndex(ReadOnlySpan<QueueSlot> slots, int slot)
    {
        int n = 0, limit = Math.Min(slot, slots.Length);
        for (int i = 0; i < limit; i++) if (IsRowOf(slots[i], QueueSection.Queue)) n++;
        return n;
    }

    static bool IsRowOf(in QueueSlot slot, QueueSection section) => slot.IsRow && slot.Section == section;
}

// ── 2. the order rules, pure over spans ────────────────────────────────────────────────────────────────────────────

/// <summary>Every rearrangement of a queue run as pure data over (packed targets, payload) spans — the move, the cursor
/// follow and the skip. Nothing here reads the live queue.</summary>
public static class QueueOrder
{
    /// <summary>Move section row <paramref name="from"/> to <paramref name="to"/> over the section's flat
    /// <paramref name="positions"/> (ascending): remove, then insert at the post-removal index — never a swap, which only
    /// coincides for ±1. Rows outside the section never shift. False for a no-op.</summary>
    public static bool Move(Span<int> targets, Span<QueueEdge> rows, ReadOnlySpan<int> positions, int from, int to)
    {
        int n = positions.Length;
        if (n == 0 || (uint)from >= (uint)n) return false;
        int at = Math.Clamp(to, 0, n - 1);
        if (at == from) return false;
        int movedTarget = targets[positions[from]];
        QueueEdge movedRow = rows[positions[from]];
        if (at > from)
            for (int k = from; k < at; k++) { targets[positions[k]] = targets[positions[k + 1]]; rows[positions[k]] = rows[positions[k + 1]]; }
        else
            for (int k = from; k > at; k--) { targets[positions[k]] = targets[positions[k - 1]]; rows[positions[k]] = rows[positions[k - 1]]; }
        targets[positions[at]] = movedTarget;
        rows[positions[at]] = movedRow;
        return true;
    }

    /// <summary>Put the buckets back around <paramref name="cursor"/>: history before it, NowPlaying on it, then the user's
    /// rows (provider Queue) and then everything else, each in its own order. The cursor's index never moves. True when
    /// anything changed; an out-of-range cursor changes nothing.
    /// <para>AI DJ: a narration on the cursor (provider Narration) keeps the context row right after it there: the clip leads into that
    /// track (a jump clip into the segment "Let DJ pick" landed on), so the user's rows wait behind the track, as behind any deck. The
    /// track takes the user queue's bucket while it waits there (the reading order stays history, now playing, user queue, next up, and
    /// the panel lists it first, where it plays); it is the deck's own row again once the clip ends.</para></summary>
    public static bool Follow(Span<int> targets, Span<QueueEdge> rows, int cursor)
    {
        if ((uint)cursor >= (uint)rows.Length) return false;
        bool changed = false;
        for (int i = 0; i < cursor; i++) changed |= SetBucket(ref rows[i], QueueBucket.History);
        changed |= SetBucket(ref rows[cursor], QueueBucket.NowPlaying);

        int from = cursor + 1;
        if (rows[cursor].Provider == (byte)QueueProvider.Narration && from < rows.Length && rows[from].Provider == (byte)QueueProvider.Context)
            changed |= SetBucket(ref rows[from++], QueueBucket.UserQueue);
        int firstOther = -1;
        for (int i = from; i < rows.Length; i++)
        {
            if (!IsUser(rows[i]))
            {
                if (firstOther < 0) firstOther = i;
                changed |= SetBucket(ref rows[i], QueueBucket.NextUp);
                continue;
            }
            changed |= SetBucket(ref rows[i], QueueBucket.UserQueue);
            if (firstOther < 0) continue;
            // A queued row behind a continuation row (a retreat put the old deck row back): slide it in front, stably.
            RotateRight(targets, rows, firstOther, i - firstOther + 1);
            firstOther++;
            changed = true;
        }
        return changed;
    }

    /// <summary>A click on upcoming row <paramref name="target"/> of a FOLLOWED list: rearrange in place and answer the
    /// index the deck lands on (−1 when the row is not upcoming). A queued row consumes its queued predecessors. A
    /// continuation or autoplay row does NOT consume the user's queue (0.2.9 <c>SkipToUpcomingIndex</c>): the queued run
    /// moves behind the target, and the continuation rows skipped over become history.</summary>
    public static int Skip(Span<int> targets, Span<QueueEdge> rows, int target)
    {
        if ((uint)target >= (uint)rows.Length) return -1;
        byte bucket = rows[target].Bucket;
        if (bucket != (byte)QueueBucket.UserQueue && bucket != (byte)QueueBucket.NextUp) return -1;
        int at = target;
        if (bucket == (byte)QueueBucket.NextUp && Queue.Range(rows, QueueBucket.UserQueue, out int user, out int users)
            && user < target)
        {
            RotateLeft(targets, rows, user, target - user + 1, users);
            at = target - users;
        }
        Follow(targets, rows, at);
        return at;
    }

    /// <summary>A repeat-context WRAP put the cursor back on the context's first row: the rows after it become the next lap.
    /// A lap is the context alone (librespot refills the next tracks from the context after its delimiter,
    /// <c>connect/src/state/tracks.rs:292-297</c>, and a queued track is consumed once played, <c>tracks.rs:113-118</c>):
    /// every row after <paramref name="cursor"/> that the context did not provide — a queued row already played, the
    /// autoplay tail — is dropped, so the walk never comes round to it again. A queued row the user has NOT heard is kept:
    /// one still in the <see cref="QueueBucket.UserQueue"/> bucket the last follow gave it is waiting (offline-app-behaviour
    /// 8.3: a row that cannot play now stays queued behind the deck and is next when the connection returns; a lap wrapping
    /// past it consumes nothing the user queued), while a played one was followed into history. The follow after the lap
    /// puts the kept rows straight behind the cursor again. Rows before the cursor and the cursor's own index never move.
    /// Answers the rows kept; an out-of-range cursor keeps them all.</summary>
    public static int DropLap(Span<int> targets, Span<QueueEdge> rows, int cursor)
    {
        if ((uint)cursor >= (uint)rows.Length) return rows.Length;
        int w = cursor + 1;
        for (int i = cursor + 1; i < rows.Length; i++)
        {
            bool waiting = rows[i].Provider == (byte)QueueProvider.Queue && rows[i].Bucket == (byte)QueueBucket.UserQueue;
            if (rows[i].Provider != (byte)QueueProvider.Context && !waiting) continue;
            targets[w] = targets[i];
            rows[w] = rows[i];
            w++;
        }
        return w;
    }

    /// <summary>Offline (offline-app-behaviour 8.3): the deck walked FORWARD from <paramref name="from"/> and landed on
    /// <paramref name="at"/>. Every row the user queued that the walk passed because it cannot play NOW
    /// (<paramref name="waiting"/>, asked by the row's index in the list as it was) moves, in its order, to straight behind
    /// <paramref name="at"/>: it stays in the queue, and is next when the connection returns. Nothing the user queued is
    /// consumed by a skip. The other passed rows (a context row with no local copy, a ruled-dead row) stay where they were
    /// and become history as before. Rows after <paramref name="at"/> keep their indices. Answers the landed row's new index
    /// (<paramref name="at"/> less the rows moved behind it).</summary>
    public static int KeepWaiting<TRows>(Span<int> targets, Span<QueueEdge> rows, int from, int at, TRows waiting)
        where TRows : struct, Queue.IWaitingRows
    {
        if ((uint)at >= (uint)rows.Length || from + 1 >= at) return at;
        // Right to left, so the row asked about still sits at its original index, and each waiting row lands straight
        // behind the deck row ahead of those moved before it: their order is kept.
        for (int i = at - 1; i > Math.Max(from, -1); i--)
        {
            if (!IsUser(rows[i]) || !waiting.Waits(i)) continue;
            RotateLeft(targets, rows, i, at - i + 1, 1);
            at--;
        }
        return at;
    }

    // THE SHUFFLE ORDER IS DELIBERATELY NOT HERE. It landed with the playback host in the same round
    // (`Playback.ShuffleOrder` in Playback.Transitions.cs, applied by Playback.Host.Context.cs's ReorderQueue, which also
    // keeps the context's saved order), and a second copy in this file would be two rules for one gesture. Rehoming it
    // here later is a move, not a rewrite.

    static bool IsUser(in QueueEdge row) => row.Provider == (byte)QueueProvider.Queue || row.Bucket == (byte)QueueBucket.UserQueue;

    static bool SetBucket(ref QueueEdge row, QueueBucket bucket)
    {
        if (row.Bucket == (byte)bucket) return false;
        row = row with { Bucket = (byte)bucket };
        return true;
    }

    /// <summary>The last element of [start, start + length) moves to <paramref name="start"/>; the rest shift up one.</summary>
    static void RotateRight(Span<int> targets, Span<QueueEdge> rows, int start, int length)
    {
        int last = start + length - 1;
        int t = targets[last];
        QueueEdge r = rows[last];
        targets.Slice(start, length - 1).CopyTo(targets.Slice(start + 1));
        rows.Slice(start, length - 1).CopyTo(rows.Slice(start + 1));
        targets[start] = t;
        rows[start] = r;
    }

    /// <summary>Rotate [start, start + length) left by <paramref name="by"/> (three reversals, in place).</summary>
    static void RotateLeft(Span<int> targets, Span<QueueEdge> rows, int start, int length, int by)
    {
        if (length <= 1 || by % length == 0) return;
        by %= length;
        Span<int> t = targets.Slice(start, length);
        Span<QueueEdge> r = rows.Slice(start, length);
        t[..by].Reverse(); r[..by].Reverse();
        t[by..].Reverse(); r[by..].Reverse();
        t.Reverse(); r.Reverse();
    }
}

// NO CONTEXT BUILD HERE EITHER. Loading a context — resolving it, laying out history · now playing · the transfer's
// queue · next up, shuffling it, starting it — is ONE path in the playback host (`Playback.PlayContext` →
// `Playback.Host.Context.cs` StartContext), shared by a local play and Connect's play/transfer. This file owns the
// rows that path writes, not a second way to write them.

// ── 3. the section reads and the session writes ────────────────────────────────────────────────────────────────────

public static partial class Queue
{
    /// <summary>The row the upcoming list starts after: <paramref name="cursorIndex"/> when it names a row (a local
    /// session), else the NowPlaying row (a mirrored remote list, a session nothing has played yet), else −1.</summary>
    public static int Divider(ReadOnlySpan<QueueEdge> rows, int cursorIndex)
        => (uint)cursorIndex < (uint)rows.Length ? cursorIndex
         : Range(rows, QueueBucket.NowPlaying, out int start, out _) ? start : -1;

    // ── the context label: what a server-generated `spotify:list:` context is called and where its header goes ───────

    /// <summary>What the owner's cluster SAID about <paramref name="Context"/>: <c>context_metadata.context_description</c>
    /// ("FLEMMING Popular") and <c>play_origin.referrer_identifier</c> (the artist page it was started from). Carried with
    /// the context it labels, so a wire that outlives a context change (a local play) is simply not read for the new one.
    /// <c>default</c> = the cluster said nothing.</summary>
    public readonly record struct ContextWire(EntityId Context, string Description, EntityId Referrer);

    /// <summary>The artist a list context names in its id's trailing segment —
    /// <c>spotify:list:popular-release-segments-main-roles:artist_&lt;22 base62&gt;</c> → <c>spotify:artist:&lt;id&gt;</c> —
    /// or <c>default</c> when the id carries none (not a list, or another shape). PURE.</summary>
    public static EntityId ListArtist(EntityId list)
    {
        if (list.Kind != EntityKind.List || list.Form != EntityForm.Text) return default;
        ReadOnlySpan<char> text = Entities.Strings.Resolve(list.TextId);
        ReadOnlySpan<char> tail = text[(text.LastIndexOf(':') + 1)..];
        const string Tag = "artist_", Scheme = "spotify:artist:";
        if (tail.Length != Tag.Length + Base62.GidChars || !tail.StartsWith(Tag, StringComparison.Ordinal)) return default;
        Span<char> uri = stackalloc char[Scheme.Length + Base62.GidChars];
        Scheme.CopyTo(uri);
        tail[Tag.Length..].CopyTo(uri[Scheme.Length..]);
        return EntityId.TryParseGid(uri, out EntityId artist) ? artist : default;
    }

    /// <summary>The entity a context's header NAMES and OPENS. A list context has no page of its own: its target is the
    /// artist the wire's referrer says it was started from, else the artist its own id names; anything else targets
    /// itself. <c>default</c> for a list that names no artist (the header then says its description and opens nothing).
    /// PURE.</summary>
    public static EntityId ContextTarget(EntityId context, in ContextWire wire)
    {
        if (context.Kind != EntityKind.List) return context;
        if (wire.Context.Equals(context) && wire.Referrer.Kind == EntityKind.Artist) return wire.Referrer;
        return ListArtist(context);
    }

    /// <summary>The name a list context carries on the wire, or null when the wire said none (or labelled another context).
    /// PURE.</summary>
    public static string? ListName(EntityId context, in ContextWire wire)
        => context.Kind == EntityKind.List && wire.Context.Equals(context) && !string.IsNullOrEmpty(wire.Description) ? wire.Description : null;

    // ── the context metadata we publish as the owner ──────────────────────────────────────────────────────────────────

    /// <summary>The <c>context_metadata</c> keys WE write on every state we publish (the player's own constants): whatever a
    /// previous owner carried under one of them never survives, ours always wins.</summary>
    public static bool OwnsContextMetadataKey(string key) => key == "player.arch";

    /// <summary>The previous owner's <c>context_metadata</c> a state we publish carries. A TAKEOVER adopts the whole map —
    /// <c>context_description</c>, <c>albumType</c>, <c>format_list_type</c>, <c>context_owner</c>… — so a viewer of what we
    /// now play still paints the context's name (the iPhone's 18 keys shrank to our <c>player.arch</c> alone, 2026-09-30
    /// capture); a context WE started carries only what we wrote ourselves, so nothing is taken from anyone. The keys we own
    /// (<see cref="OwnsContextMetadataKey"/>) are dropped either way. PURE.</summary>
    public static KeyValuePair<string, string>[] OwnedContextMetadata(ReadOnlySpan<KeyValuePair<string, string>> previousOwner, bool takeover)
    {
        if (!takeover || previousOwner.IsEmpty) return [];
        var kept = new List<KeyValuePair<string, string>>(previousOwner.Length);
        foreach (KeyValuePair<string, string> entry in previousOwner)
            if (!OwnsContextMetadataKey(entry.Key) && ContextMetadataValueSound(entry.Value)) kept.Add(entry);
        return kept.ToArray();
    }

    /// <summary>May a <c>context_metadata</c> value someone else stated be published on as it came? Not when it carries U+FFFD or
    /// a control character: that is binary run through a lossy text decode upstream. context-resolve answered an audiobook's
    /// <c>image_url</c> as the cover's raw 20-byte file id decoded that way (2026-11-17 capture: U+FFFD "gfc" NUL NUL U+FFFD "["…,
    /// the bytes of <c>ab676663000022a8…</c>), and every PUT re-published it, so the Cluster each controller reads carried it.
    /// PURE.</summary>
    public static bool ContextMetadataValueSound(string value)
    {
        foreach (char c in value)
            if (c == '�' || (char.IsControl(c) && c is not ('\t' or '\n' or '\r'))) return false;
        return true;
    }

    // ── the verb for a click on a row while ANOTHER device owns playback ────────────────────────────────────────────────

    /// <summary>What a Play that reaches a foreign owner says to it.</summary>
    public enum RowVerb : byte
    {
        /// <summary>"Play this context from this track" — a page or context play, which has no row of the owner's queue.</summary>
        PlayContext = 0,
        /// <summary>"Advance your queue to this row" — a row of the owner's mirrored next_tracks (queued, continuation or
        /// autoplay, all NextUp/UserQueue here), by its uri and uid. The only thing the official client sends for it.</summary>
        NextTrack = 1,
    }

    /// <summary>The verb for a Play forwarded to the owner. PURE. <paramref name="index"/> is the cursor's row (−1 none)
    /// and <paramref name="rowMatches"/> says that row IS the row played. Only a row the owner's next_tracks carry
    /// (<see cref="QueueBucket.UserQueue"/> / <see cref="QueueBucket.NextUp"/>) is a <see cref="RowVerb.NextTrack"/>;
    /// history, the deck and everything without a cursor stay a context play. <paramref name="itemId"/> is the row's,
    /// from which the host spells its uid.</summary>
    public static RowVerb RemoteRowVerb(ReadOnlySpan<QueueEdge> rows, int index, bool rowMatches, out ulong itemId)
    {
        itemId = 0;
        if (!rowMatches || (uint)index >= (uint)rows.Length) return RowVerb.PlayContext;
        if (rows[index].Bucket is not ((byte)QueueBucket.UserQueue or (byte)QueueBucket.NextUp)) return RowVerb.PlayContext;
        itemId = rows[index].ItemId;
        return RowVerb.NextTrack;
    }

    /// <summary>The identity of the row at a flat index — what <see cref="SkipTarget"/> compares a controller's uri
    /// against. A struct implementation (no boxing); the reducer's reads the live queue, a test hands an array.</summary>
    public interface IRowIds
    {
        EntityId IdAt(int index);
    }

    /// <summary>Row identities as a flat array — a fixture's shape. An index past the array answers <c>default</c>.</summary>
    public readonly struct RowIdArray(EntityId[] ids) : IRowIds
    {
        public EntityId IdAt(int index) => (uint)index < (uint)ids.Length ? ids[index] : default;
    }

    /// <summary>Which upcoming row an inbound <c>skip_next</c> that NAMES a track means, or -1 (name nothing, or no such
    /// row ahead: the caller advances one row). The controller's uid wins over its uri — the same recording can sit in
    /// the queue twice and only the uid says which — and the uri is the fallback for a uid we do not carry (a transfer's
    /// gid-only rows). Only rows after <paramref name="cursorIndex"/> that are not history qualify: a skip never goes
    /// BACK. The rows jumped over stay behind the cursor, which is exactly "history" to the next walk. PURE.</summary>
    public static int SkipTarget<TIds>(ReadOnlySpan<QueueEdge> rows, TIds ids, int cursorIndex, ulong itemId, EntityId uri)
        where TIds : struct, IRowIds
    {
        if (itemId == 0 && uri.IsEmpty) return -1;
        int from = cursorIndex < 0 ? 0 : cursorIndex + 1;
        if (itemId != 0)
            for (int i = from; i < rows.Length; i++)
                if (rows[i].ItemId == itemId && rows[i].Bucket != (byte)QueueBucket.History) return i;
        if (!uri.IsEmpty)
            for (int i = from; i < rows.Length; i++)
                if (rows[i].Bucket != (byte)QueueBucket.History && ids.IdAt(i).Equals(uri)) return i;
        return -1;
    }

    /// <summary>A row's section, by provenance: queued → Queue, autoplay → Autoplay, anything else → NextUp.</summary>
    public static QueueSection SectionOf(in QueueEdge row)
        => row.Provider == (byte)QueueProvider.Queue || row.Bucket == (byte)QueueBucket.UserQueue ? QueueSection.Queue
         : row.Provider == (byte)QueueProvider.Autoplay ? QueueSection.Autoplay
         : QueueSection.NextUp;

    /// <summary>Is flat row <paramref name="index"/> upcoming against <paramref name="divider"/>?</summary>
    public static bool IsUpcoming(ReadOnlySpan<QueueEdge> rows, int divider, int index)
        => (uint)index < (uint)rows.Length
           && (divider >= 0 ? index > divider
               : rows[index].Bucket is (byte)QueueBucket.UserQueue or (byte)QueueBucket.NextUp);

    /// <summary>The upcoming rows as flat indices into <paramref name="dst"/>, section by section in list order: [0, user)
    /// the queue, then the continuation, then autoplay. Returns the indices written (capped by the span).</summary>
    public static int Split(ReadOnlySpan<QueueEdge> rows, int divider, Span<int> dst, out int user, out int next, out int autoplay)
    {
        int n = 0;
        user = Collect(rows, divider, QueueSection.Queue, dst, ref n);
        next = Collect(rows, divider, QueueSection.NextUp, dst, ref n);
        autoplay = Collect(rows, divider, QueueSection.Autoplay, dst, ref n);
        return n;
    }

    static int Collect(ReadOnlySpan<QueueEdge> rows, int divider, QueueSection section, Span<int> dst, ref int n)
    {
        int count = 0;
        for (int i = divider < 0 ? 0 : divider + 1; i < rows.Length && n < dst.Length; i++)
        {
            if (!IsUpcoming(rows, divider, i) || SectionOf(rows[i]) != section) continue;
            dst[n++] = i;
            count++;
        }
        return count;
    }

    /// <summary>How many upcoming rows a section holds, and where flat row <paramref name="index"/> sits in its own
    /// section (−1 when it is not upcoming) — the menu's Move up / Move down legality.</summary>
    public static int PositionInSection(ReadOnlySpan<QueueEdge> rows, int divider, int index, out int sectionCount)
    {
        sectionCount = 0;
        if (!IsUpcoming(rows, divider, index)) return -1;
        var section = SectionOf(rows[index]);
        int pos = -1;
        for (int i = divider < 0 ? 0 : divider + 1; i < rows.Length; i++)
        {
            if (!IsUpcoming(rows, divider, i) || SectionOf(rows[i]) != section) continue;
            if (i == index) pos = sectionCount;
            sectionCount++;
        }
        return pos;
    }

    /// <summary>Where a repeat-context WRAP lands: the first row the context itself provided at or after
    /// <paramref name="contextStart"/> (<see cref="ContextStart"/>: a radio parked behind a track wraps inside the radio,
    /// not into the old context's history; a consumed queue row or an autoplay row must not replay), else the first row
    /// that is not history.</summary>
    public static int WrapIndex(ReadOnlySpan<QueueEdge> rows, int contextStart = 0)
    {
        for (int i = Math.Max(0, contextStart); i < rows.Length; i++) if (rows[i].Provider == (byte)QueueProvider.Context) return i;
        return NextIndex(rows, -1);
    }

    /// <summary>Where a repeat-context Previous on the context's first row lands: the LAST row the context itself provided
    /// that the deck may land on (librespot-java <c>StateWrapper.java:1312-1314</c>, ncspot <c>queue.rs:402-412</c>), or
    /// −1. A queued or autoplay row is never the context's last.</summary>
    public static int LastContextRow<TRows>(ReadOnlySpan<QueueEdge> rows, TRows playable, int contextStart = 0)
        where TRows : struct, IPlayableRows
    {
        for (int i = rows.Length - 1; i >= Math.Max(0, contextStart); i--)
            if (rows[i].Provider == (byte)QueueProvider.Context && playable.IsPlayable(i)) return i;
        return -1;
    }

    // ── the item-id mint ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Locally minted ids carry the top bit, so they read as a server's 16-hex-character uid when announced and
    /// never collide with the small ids a fixture or a test writes.</summary>
    const ulong LocalItemBit = 1UL << 63;
    static ulong s_mint;

    /// <summary>Reserve <paramref name="count"/> consecutive item ids and answer the first. Never 0 (the "no id" sentinel).</summary>
    public static ulong MintItemIds(int count)
    {
        ulong first = LocalItemBit | (s_mint + 1);
        s_mint += (ulong)Math.Max(1, count);
        return first;
    }

    // ── the scratch run ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A pooled copy of the live run with room for <c>extra</c> more rows. Returned with <see cref="Return"/>.</summary>
    struct Run
    {
        public int[] Targets;
        public QueueEdge[] Rows;
        public int Count;
        public readonly Span<int> T => Targets.AsSpan(0, Count);
        public readonly Span<QueueEdge> R => Rows.AsSpan(0, Count);
    }

    static Run Copy(int extra)
    {
        var packed = PackedRefs;
        var rows = Rows;
        var run = new Run
        {
            Targets = ArrayPool<int>.Shared.Rent(Math.Max(1, packed.Length + extra)),
            Rows = ArrayPool<QueueEdge>.Shared.Rent(Math.Max(1, rows.Length + extra)),
            Count = rows.Length,
        };
        packed.CopyTo(run.Targets);
        rows.CopyTo(run.Rows);
        return run;
    }

    static void Return(in Run run)
    {
        ArrayPool<int>.Shared.Return(run.Targets);
        ArrayPool<QueueEdge>.Shared.Return(run.Rows);
    }

    /// <summary>Land an edited run in one structural write.</summary>
    static void Land(in Run run) => Q.ReplaceRun(Session, run.T, run.R);

    /// <summary>Open a gap of <paramref name="n"/> rows at <paramref name="at"/>.</summary>
    static void Open(ref Run run, int at, int n)
    {
        int tail = run.Count - at;
        if (tail > 0)
        {
            Array.Copy(run.Targets, at, run.Targets, at + n, tail);
            Array.Copy(run.Rows, at, run.Rows, at + n, tail);
        }
        run.Count += n;
    }

    /// <summary>The first row a user row may precede: the first UserQueue/NextUp row, or the end.</summary>
    static int FirstUpcoming(ReadOnlySpan<QueueEdge> rows)
    {
        for (int i = 0; i < rows.Length; i++) if (Rank((QueueBucket)rows[i].Bucket) >= 2) return i;
        return rows.Length;
    }

    static int UserRun(ReadOnlySpan<QueueEdge> rows, int from)
    {
        int n = 0;
        while (from + n < rows.Length && rows[from + n].Bucket == (byte)QueueBucket.UserQueue) n++;
        return n;
    }

    // ── the session writes (UI thread, C1). Each follows `cursor` first. ───────────────────────────────────────────

    /// <summary>Re-bucket the live queue around the reducer's cursor. Idempotent: an already-followed list is not
    /// rewritten and bumps no version.</summary>
    public static bool Follow(in QueueCursor cursor)
    {
        if (cursor.IsNone || (uint)cursor.Index >= (uint)Count) return false;
        var run = Copy(0);
        try
        {
            if (!QueueOrder.Follow(run.T, run.R, cursor.Index)) return false;
            Land(in run);
            return true;
        }
        finally { Return(in run); }
    }

    /// <summary>A repeat-context wrap landed the deck on <paramref name="cursor"/>: the rows after it become the next lap, the
    /// context alone (<see cref="QueueOrder.DropLap"/>). True when anything was dropped.</summary>
    public static bool Lap(in QueueCursor cursor)
    {
        if (cursor.IsNone || (uint)cursor.Index >= (uint)Count) return false;
        var run = Copy(0);
        try
        {
            int kept = QueueOrder.DropLap(run.T, run.R, cursor.Index);
            if (kept == run.Count) return false;
            Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId, a: "lap", n0: cursor.Index, n1: run.Count - kept);
            run.Count = kept;
            Land(in run);
            return true;
        }
        finally { Return(in run); }
    }

    /// <summary>Which rows wait for the connection (offline-app-behaviour 8.3): the question <see cref="QueueOrder.KeepWaiting"/>
    /// asks of each user-queued row a forward walk passed. A struct implementation, so the walk stays allocation-free.</summary>
    public interface IWaitingRows
    {
        bool Waits(int index);
    }

    /// <summary>Offline (8.3): the reducer walked forward from <paramref name="from"/> to <paramref name="at"/>; the user-queued
    /// rows it passed that <paramref name="waiting"/> holds back move to straight behind <paramref name="at"/>
    /// (<see cref="QueueOrder.KeepWaiting"/>), so a skip never consumes them. Answers the deck row's index after the write
    /// (<paramref name="at"/> when nothing moved; nothing is written then).</summary>
    public static int KeepWaiting<TRows>(int from, int at, TRows waiting) where TRows : struct, IWaitingRows
    {
        if (from < 0 || at <= from + 1 || (uint)at >= (uint)Count) return at;
        var run = Copy(0);
        try
        {
            int landed = QueueOrder.KeepWaiting(run.T, run.R, from, at, waiting);
            if (landed == at) return at;
            Land(in run);
            Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId, a: "keep-waiting", n0: at, n1: at - landed);
            return landed;
        }
        finally { Return(in run); }
    }

    /// <summary>Insert rows into the USER QUEUE at queue-relative <paramref name="userIndex"/> (clamped; 0 is play-next,
    /// <c>int.MaxValue</c> appends), in the order given. Returns the rows inserted.</summary>
    public static int InsertUser(ReadOnlySpan<EntityRef> refs, in QueueCursor cursor, int userIndex)
    {
        int valid = 0;
        for (int i = 0; i < refs.Length; i++) if (Pack(refs[i]) != 0) valid++;
        if (valid == 0) return 0;
        var run = Copy(valid);
        try
        {
            QueueOrder.Follow(run.T, run.R, cursor.Index);
            int first = FirstUpcoming(run.R);
            int at = first + Math.Clamp(userIndex, 0, UserRun(run.R, first));
            Open(ref run, at, valid);
            int w = at;
            for (int i = 0; i < refs.Length; i++)
            {
                int packed = Pack(refs[i]);
                if (packed == 0) continue;
                run.Targets[w] = packed;
                run.Rows[w] = new QueueEdge(Playback.MintQueuedItemId(), (byte)QueueProvider.Queue, (byte)QueueBucket.UserQueue);   // a q<n> uid each
                w++;
            }
            Land(in run);
            Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId,
                a: userIndex == 0 ? "play-next" : "add-to-queue", n0: at, n1: valid);
            return valid;
        }
        finally { Return(in run); }
    }

    /// <summary>"Play next": the head of the user queue.</summary>
    public static int PlayNext(ReadOnlySpan<EntityRef> refs, in QueueCursor cursor) => InsertUser(refs, cursor, 0);

    /// <summary>"Add to queue": after everything already queued.</summary>
    public static int AddToQueue(ReadOnlySpan<EntityRef> refs, in QueueCursor cursor) => InsertUser(refs, cursor, int.MaxValue);

    /// <summary>Take an UPCOMING row out (✕, swipe, the menu). History and the deck's own row are refused: removing one
    /// would shift the reducer's cursor under it.</summary>
    public static bool RemoveUpcoming(int index, in QueueCursor cursor)
    {
        var rows = Rows;
        if (!IsUpcoming(rows, Divider(rows, cursor.Index), index)) return false;
        Q.RemoveAt(Session, index);
        Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId, a: "remove", n0: index);
        return true;
    }

    /// <summary>Remove by the stable item id.</summary>
    public static bool RemoveItem(ulong itemId, in QueueCursor cursor) => RemoveUpcoming(IndexOfItem(itemId), cursor);

    /// <summary>"Clear": drop every row still waiting in the user queue. Returns how many went.</summary>
    public static int ClearUserQueue(in QueueCursor cursor)
    {
        var run = Copy(0);
        try
        {
            QueueOrder.Follow(run.T, run.R, cursor.Index);
            int first = FirstUpcoming(run.R), n = UserRun(run.R, first);
            if (n == 0) return 0;
            Array.Copy(run.Targets, first + n, run.Targets, first, run.Count - first - n);
            Array.Copy(run.Rows, first + n, run.Rows, first, run.Count - first - n);
            run.Count -= n;
            Land(in run);
            Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId, a: "clear-user-queue", n0: n);
            return n;
        }
        finally { Return(in run); }
    }

    /// <summary>The ONE move path behind the drag reorder and the menu's ±1 verbs: section row <paramref name="from"/> to
    /// <paramref name="to"/> (section-relative, remove-then-insert).</summary>
    public static bool MoveInSection(QueueSection section, int from, int to, in QueueCursor cursor)
    {
        var run = Copy(0);
        int[] positions = ArrayPool<int>.Shared.Rent(Math.Max(1, run.Count));
        try
        {
            QueueOrder.Follow(run.T, run.R, cursor.Index);
            int divider = Divider(run.R, cursor.Index), n = 0;
            for (int i = divider < 0 ? 0 : divider + 1; i < run.Count; i++)
                if (IsUpcoming(run.R, divider, i) && SectionOf(run.Rows[i]) == section) positions[n++] = i;
            if (!QueueOrder.Move(run.T, run.R, positions.AsSpan(0, n), from, to)) return false;
            Land(in run);
            // `section.ToString()` would allocate unconditionally as an eagerly-evaluated argument — guarded on
            // `Capture.Enabled` first so the off-path never pays for it (§2.4).
            if (Capture.Enabled)
                Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId, a: "move", b: section.ToString(), n0: from, n1: to);
            return true;
        }
        finally { ArrayPool<int>.Shared.Return(positions); Return(in run); }
    }

    /// <summary>A click on an upcoming row: rearrange (<see cref="QueueOrder.Skip"/>) and answer the cursor the caller
    /// posts with <c>Playback.PlayNow</c>. False when the row is not upcoming.</summary>
    public static bool SkipTo(int index, in QueueCursor current, out QueueCursor cursor)
    {
        cursor = QueueCursor.None;
        var run = Copy(0);
        try
        {
            QueueOrder.Follow(run.T, run.R, current.Index);
            if (!IsUpcoming(run.R, Divider(run.R, current.Index), index)) return false;
            int at = QueueOrder.Skip(run.T, run.R, index);
            if (at < 0) return false;
            Land(in run);
            cursor = CursorOf(at);
            Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId, a: "skip-to", n0: index, n1: at);
            return true;
        }
        finally { Return(in run); }
    }

}

/// <summary><c>queued_by</c> on a queued row. PURE. The only value in every capture is the account's canonical username (never a
/// device id or display name), and the Web Player sometimes sends "". An owner's value is kept exactly; this device stamps
/// the signed-in user only on rows it queued itself (so another person's row in a Jam is never relabelled); a signed-out
/// device stamps nothing. <c>manually_queued</c> follows the same rule — written when this answers a name.</summary>
public static class QueueAttribution
{
    public static string QueuedBy(string? carried, bool queuedHere, string? canonicalUser)
        => carried is { Length: > 0 } ? carried : queuedHere && canonicalUser is { Length: > 0 } ? canonicalUser : "";
}

/// <summary>The context a forwarded `play` envelope names. PURE. A single playable is never the context of a DIFFERENT
/// track: the owner cannot start "track B" inside "the context that is track A" — it answers with an empty session and
/// leaves (2026-10-01, a stale owner-painted single-track context). Such a pair sends the track as its own context, as
/// the desktop plays a single track; an empty context names the track too, and a real context passes through.
///
/// <para>THE LIKED RULE (<see cref="Liked"/>, remote-play plan 1.1, 2026-11-20). A Liked Songs collection spelling
/// (<see cref="EntityUri.IsLikedCollection(ReadOnlySpan{char})"/>: <c>spotify:collection:tracks</c>,
/// <c>spotify:user:&lt;u&gt;:collection</c>, …) is NEVER a forwarded play context. The gateway answered
/// <c>spotify:collection:tracks</c> with 403 six times of six and the phone stopped (Wavee log lines 1241-1243, 6623-6645),
/// while the official desktop names the account's Liked Songs PLAYLIST, 13 of 13 answered 200 (bro.saz 352-507, sppp.saz
/// 156-539). Both forward paths (the reducer's row click, <c>Playback.PlayContext</c> while another device owns playback)
/// send through <c>Playback.SendPlay</c>, which applies this rule and sends the playlist, or nothing.</para></summary>
public static class ForwardPlayEnvelope
{
    public static EntityId For(EntityId context, EntityId track)
    {
        if (context.IsEmpty) return track;
        if (track.IsEmpty) return context;
        return context.IsPlayable && !context.Equals(track) ? track : context;
    }

    /// <summary>What a forwarded play does with its context under the Liked rule.</summary>
    public enum LikedVerdict : byte
    {
        /// <summary>Not a Liked Songs spelling: the context goes as it is.</summary>
        NotLiked,
        /// <summary>A Liked Songs spelling, and the account's Liked Songs playlist is known: the playlist goes instead.</summary>
        Playlist,
        /// <summary>A Liked Songs spelling with no playlist known: learn it first; with none learned, send NOTHING.</summary>
        Unknown,
    }

    /// <summary>The Liked rule for <paramref name="context"/> (a <see cref="For"/> answer), given the account's Liked Songs
    /// playlist as far as it is known (<paramref name="knownPlaylist"/>, "" = not known). UI thread: a collection id's text is
    /// the interner's.</summary>
    public static LikedVerdict Liked(EntityId context, string knownPlaylist)
        => !IsLikedSpelling(context) ? LikedVerdict.NotLiked
         : knownPlaylist.Length > 0 ? LikedVerdict.Playlist
         : LikedVerdict.Unknown;

    /// <summary>Is <paramref name="context"/> a Liked Songs collection, in any spelling? A collection is always the text form,
    /// so only a collection-kind text id resolves anything. UI thread.</summary>
    public static bool IsLikedSpelling(EntityId context)
        => context.Kind == EntityKind.Collection && context.Form == EntityForm.Text
           && EntityUri.IsLikedCollection(Entities.Strings.Resolve(context.TextId));
}
