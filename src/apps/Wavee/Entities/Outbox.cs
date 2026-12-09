// ── Entities/Outbox.cs ───────────────────────────────────────────────────────────────────────────────────────────────
// ActionKind, ActionOutcome, ActionResult, ActionSupport, ActionState, ActionError, Resolved, ResolveResult,
// ActionPayload, ActionDraft, PendingAction, IActionProvider, OutboxRefusal, ListItem, LaneView, Verdict, OutboxRules
//
// Role: CONTRACTS + PURE RULES (offline-app-behaviour-implementation.md §7.1-§7.7, 7.6.1)
//
// Rule: an action the user took is written down before anything else happens to it, online or not. The UI shows the
// result at once; delivery is a separate job (Outbox.Host.cs) that may take a second or a week.
//
// Nothing here names a provider, touches a file or a signal: the provider implements IActionProvider, the host
// (Outbox.Host.cs) owns the rows and the worker, Outbox.Db.cs owns the SQL. OutboxRules is pure: the lane of an action,
// coalescing at enqueue (§7.4), the next run of a lane (§7.6), what an answer does to a row (§7.6 table, 7.6.1), the
// overlay of pending actions on a server snapshot (§7.5) and the rebase at a reconnect (§7.6 step 2).
//
// One deviation from §7.1, recorded: `error` stores an ActionError (0 = none), not the ActionOutcome, because Applied is
// 0 and the column's default is 0. ActionError names every outcome that can fail a row plus the outbox's own reasons
// (KeptRefusing, Unconfirmed, DependencyFailed).

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Wavee;

// ══ contracts (§7.2) ═════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>What an action changes. The number is stored (outbox.kind): never renumber.</summary>
internal enum ActionKind : byte
{
    /// <summary>Like, save, follow: target = the set, subject = the item.</summary>
    LibraryAdd = 1, LibraryRemove = 2,
    ListAdd = 10, ListRemove = 11, ListMove = 12, ListRename = 13, ListDescribe = 14,
    /// <summary>RootAdd / RootRemove: follow / unfollow a playlist (subject), on the rootlist (target).</summary>
    ListCreate = 20, RootAdd = 21, RootRemove = 22, RootMove = 23,
    FolderCreate = 24, FolderRename = 25, FolderRemove = 26,
    PinAdd = 30, PinRemove = 31,
    ShowRate = 40,
}

/// <summary>A provider's answer to one action.</summary>
internal enum ActionOutcome : byte
{
    /// <summary>Done.</summary>
    Applied, AlreadyApplied,
    /// <summary>The target changed; the result carries the current revision.</summary>
    Conflict,
    /// <summary>Refused for good, with a reason.</summary>
    Forbidden, Gone, Invalid,
    /// <summary>Answered: busy or limited.</summary>
    RetryLater,
    /// <summary>Nothing answered. The adapter answers this only when it knows the request did not leave.</summary>
    Unreachable,
    /// <summary>The account must sign in first.</summary>
    AuthRequired,
}

internal readonly record struct ActionResult(ActionOutcome Outcome, string? NewRevision, string? AssignedUri, int RetryAfterMs, string? Detail)
{
    public static ActionResult Of(ActionOutcome outcome, string? detail = null) => new(outcome, null, null, 0, detail);
}

internal enum ActionSupport : byte { Deferrable, OnlineOnly, NotSupported }

/// <summary>outbox.state. Stored: never renumber.</summary>
internal enum ActionState : byte
{
    Pending = 0,
    /// <summary>The request is out (sent_at_utc set in the same transaction, before it left).</summary>
    Sending = 1,
    /// <summary>Refused for good, or unconfirmed: waits in the Sync group for Try again or Discard.</summary>
    Failed = 2,
    /// <summary>The request left and no answer came back (exit, crash, cancel, timeout). Never resent before ResolveAsync (7.6.1).</summary>
    Uncertain = 3,
}

/// <summary>outbox.error: why a row failed, or the one conflict it has had (a Pending row). Stored: never renumber.</summary>
internal enum ActionError : byte
{
    None = 0,
    /// <summary>On a Pending row: one conflict, rebased and sent again. On a Failed row: the second conflict.</summary>
    Conflict = 1,
    Forbidden = 2,
    Gone = 3,
    Invalid = 4,
    /// <summary>"The server kept refusing this change": 8 answered RetryLater.</summary>
    KeptRefusing = 5,
    /// <summary>ResolveAsync answered Ambiguous: "Create it" / "Add again" sends it with a new key.</summary>
    Unconfirmed = 6,
    /// <summary>The action it depends on (a create) failed or was discarded.</summary>
    DependencyFailed = 7,
}

/// <summary>7.6.1: for an action whose outcome is unknown, is it already applied?</summary>
internal enum Resolved : byte { Applied, NotApplied, Ambiguous }

internal readonly record struct ResolveResult(Resolved State, string? AssignedUri, string? NewRevision);

/// <summary>Why an action is refused before it is written down (§7.3). The words are the Sync UI's (O12).</summary>
internal enum OutboxRefusal : byte
{
    None,
    /// <summary>"Sign in to do this."</summary>
    SignIn,
    /// <summary>The provider cannot do this at all.</summary>
    NotSupported,
    /// <summary>An online-only action while offline ("Deleting a playlist needs a connection.").</summary>
    NeedsConnection,
    /// <summary>"Too many changes are waiting to sync. Connect to continue." (5,000 per account)</summary>
    TooMany,
    /// <summary>offline.db refused the insert (not open, read-only, full): nothing was recorded, the control reverts.</summary>
    Storage,
}

/// <summary>A playlist item as the overlay sees it: its identity, falling back to the uri. <paramref name="Row"/> is the
/// snapshot row it came from (the caller's index, kept through the overlay's moves), or -1 for a row a waiting add put
/// there; a provider that compares items by identity ignores it.</summary>
internal readonly record struct ListItem(string ItemId, string Uri, int Row = -1);

/// <summary>What one list lane shows: its rows in order, its name and its description. A snapshot is the server's (a
/// full read, a <c>/diff</c>, a push, the disk copy); <see cref="OutboxRules.Overlay(LaneView, IReadOnlyList{PendingAction})"/>
/// gives what the UI shows over it.</summary>
internal sealed record LaneView(IReadOnlyList<ListItem> Items, string? Name, string? Description);

/// <summary>The per-kind payload (outbox.payload), versioned. Each field is optional; a reader skips tags it does not
/// know, so a newer field never breaks an older build.</summary>
internal readonly record struct ActionPayload
{
    /// <summary>The new text: a rename, a description, a create's or a folder's name.</summary>
    public string? Name { get; init; }
    /// <summary>The text the user saw before the change (rename resolution, 7.6.1).</summary>
    public string? Seen { get; init; }
    /// <summary>The item's identity in its list (a remove, a move, an add's local identity).</summary>
    public string? ItemId { get; init; }
    /// <summary>The neighbour's item identity: an add or a move goes after it.</summary>
    public string? Anchor { get; init; }
    /// <summary>The index the user saw (a fallback when the anchor is gone).</summary>
    public int? Position { get; init; }
    /// <summary>A move's destination index.</summary>
    public int? To { get; init; }
    /// <summary>How many copies an add inserts (1 when absent).</summary>
    public int? Count { get; init; }
    /// <summary>The occurrences of the song near the anchor when the add was sent (7.6.1).</summary>
    public int? Occurrences { get; init; }
    /// <summary>A show rating.</summary>
    public int? Rating { get; init; }

    const byte Version = 1;
    const byte TName = 1, TSeen = 2, TItemId = 3, TAnchor = 4, TPosition = 5, TTo = 6, TCount = 7, TOccurrences = 8, TRating = 9;

    public int CountOrOne => Count is > 0 and int c ? c : 1;

    /// <summary>version byte, then (tag, varint length, bytes) per present field; ints are 4 bytes little-endian.</summary>
    public byte[] Encode()
    {
        var buf = new List<byte>(32) { Version };
        Str(buf, TName, Name); Str(buf, TSeen, Seen); Str(buf, TItemId, ItemId); Str(buf, TAnchor, Anchor);
        Int(buf, TPosition, Position); Int(buf, TTo, To); Int(buf, TCount, Count); Int(buf, TOccurrences, Occurrences); Int(buf, TRating, Rating);
        return [.. buf];

        static void Str(List<byte> b, byte tag, string? s)
        {
            if (s is null) return;
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            b.Add(tag);
            Len(b, bytes.Length);
            b.AddRange(bytes);
        }

        static void Int(List<byte> b, byte tag, int? v)
        {
            if (v is not int i) return;
            b.Add(tag);
            Len(b, 4);
            Span<byte> four = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(four, i);
            foreach (byte x in four) b.Add(x);
        }

        static void Len(List<byte> b, int n)
        {
            uint u = (uint)n;
            while (u >= 0x80) { b.Add((byte)(u | 0x80)); u >>= 7; }
            b.Add((byte)u);
        }
    }

    /// <summary>A payload this build cannot read (an empty blob, a newer version) decodes as empty: the action is
    /// still sent; the provider's adapter reads what it can.</summary>
    public static ActionPayload Decode(ReadOnlySpan<byte> bytes)
    {
        var p = new ActionPayload();
        if (bytes.Length == 0 || bytes[0] != Version) return p;
        int i = 1;
        while (i < bytes.Length)
        {
            byte tag = bytes[i++];
            int len = 0, shift = 0;
            while (i < bytes.Length)
            {
                byte b = bytes[i++];
                len |= (b & 0x7F) << shift;
                if (b < 0x80) break;
                shift += 7;
                if (shift > 28) return p;
            }
            if (len < 0 || i + len > bytes.Length) return p;
            ReadOnlySpan<byte> v = bytes.Slice(i, len);
            i += len;
            switch (tag)
            {
                case TName: p = p with { Name = Encoding.UTF8.GetString(v) }; break;
                case TSeen: p = p with { Seen = Encoding.UTF8.GetString(v) }; break;
                case TItemId: p = p with { ItemId = Encoding.UTF8.GetString(v) }; break;
                case TAnchor: p = p with { Anchor = Encoding.UTF8.GetString(v) }; break;
                case TPosition when len == 4: p = p with { Position = BinaryPrimitives.ReadInt32LittleEndian(v) }; break;
                case TTo when len == 4: p = p with { To = BinaryPrimitives.ReadInt32LittleEndian(v) }; break;
                case TCount when len == 4: p = p with { Count = BinaryPrimitives.ReadInt32LittleEndian(v) }; break;
                case TOccurrences when len == 4: p = p with { Occurrences = BinaryPrimitives.ReadInt32LittleEndian(v) }; break;
                case TRating when len == 4: p = p with { Rating = BinaryPrimitives.ReadInt32LittleEndian(v) }; break;
            }
        }
        return p;
    }
}

/// <summary>What a caller (O10's library verbs, O11's playlist verbs) hands <c>Outbox.EnqueueAsync</c>. The host adds
/// the key, the account, the lane, the dependency on a pending create (found by the local uri), the state and the times.</summary>
internal readonly record struct ActionDraft(ActionKind Kind, string Target, string? Subject, ActionPayload Payload, string? BaseRevision = null);

/// <summary>One row of the outbox (§7.1). Immutable: the host replaces a row with <c>with</c>.</summary>
internal sealed record PendingAction
{
    /// <summary>Order of entry.</summary>
    public required long Id { get; init; }
    /// <summary>Idempotency key: 128 random bits as hex, made once, sent with every try.</summary>
    public required string Key { get; init; }
    /// <summary>The provider id and the account key; never a display name.</summary>
    public required string Account { get; init; }
    /// <summary>What the action changes: a library set, a playlist, the rootlist (<see cref="OutboxRules.LaneOf"/>).</summary>
    public required string Lane { get; init; }
    public required ActionKind Kind { get; init; }
    /// <summary>The uri of the thing changed.</summary>
    public required string Target { get; init; }
    /// <summary>The uri of the item acted on, when there is one.</summary>
    public string? Subject { get; init; }
    public byte[] Payload { get; init; } = [];
    /// <summary>The list revision the user was looking at.</summary>
    public string? BaseRevision { get; init; }
    /// <summary>An earlier action that must be done first (a create before an add); 0 = none.</summary>
    public long DependsOn { get; init; }
    public ActionState State { get; init; }
    /// <summary>Unix ms the last try left; set with Sending, read by ResolveAsync.</summary>
    public long SentAtUtcMs { get; init; }
    /// <summary>Answers received, not tries.</summary>
    public int Attempts { get; init; }
    /// <summary>Unix ms; 0 = as soon as the connection is steady.</summary>
    public long NextAtUtcMs { get; init; }
    public ActionError Error { get; init; }
    public string? ErrorDetail { get; init; }
    public long CreatedAtUtcMs { get; init; }
    public long UpdatedAtUtcMs { get; init; }

    public ActionPayload Read() => ActionPayload.Decode(Payload);
}

/// <summary>What a provider implements so that Wavee can replay user actions. Wavee does not know how it sends them.
/// The idempotency contract is the provider's to keep: where its service has no repeat-safe token, its adapter makes the
/// verb safe to repeat (membership is a set; a list edit names the item's identity, not only its position). Wavee only
/// promises to send the same key every time.</summary>
internal interface IActionProvider
{
    string ProviderId { get; }

    ActionSupport Supports(ActionKind kind, string target);

    /// <summary>Applies a run of actions on one lane, in order, and answers one result per action. Repeating an action
    /// with the same key must not apply it twice. Answer <see cref="ActionOutcome.Unreachable"/> only when the request
    /// did not leave; a throw or a cancel after it left makes every row of the run Uncertain (7.6.1).</summary>
    ValueTask<ActionResult[]> ApplyAsync(ReadOnlyMemory<PendingAction> run, CancellationToken ct);

    /// <summary>For actions whose outcome is unknown: is each one already applied? Reads only; never applies (7.6.1).
    /// One result per action, in order.</summary>
    ValueTask<ResolveResult[]> ResolveAsync(ReadOnlyMemory<PendingAction> uncertain, CancellationToken ct);
}

// ══ the rules (pure) ═════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>What an answer does to a row.</summary>
internal enum VerdictKind : byte
{
    /// <summary>Delete the row, log the outcome; a create's assigned uri is mapped onto its dependants.</summary>
    Settle,
    /// <summary>Fail this row (and the create's dependants).</summary>
    Fail,
    /// <summary>Fail this row and every Pending row behind it on its lane (Forbidden, Gone of a non-remove).</summary>
    FailLane,
    /// <summary>Back to Pending at <see cref="Verdict.NextAtUtcMs"/> with <see cref="Verdict.Attempts"/>.</summary>
    Retry,
    /// <summary>Back to Pending; the first conflict is recorded and the revision taken.</summary>
    Rebase,
    /// <summary>Back to Pending; the outbox waits for the account (nothing fails).</summary>
    AuthWait,
}

internal readonly record struct Verdict(VerdictKind Kind, ActionOutcome Logged, ActionError Error, long NextAtUtcMs, int Attempts, string? Detail,
    string? AssignedUri, string? Revision);

internal static class OutboxRules
{
    public const int MaxPendingPerAccount = 5_000;
    public const int MaxAnsweredTries = 8;
    public const int MaxLanesAtOnce = 4;
    public const int MaxRun = 50;
    /// <summary>Unreachable is not an attempt; the lane waits this long (and for Steady) before it tries again.</summary>
    public const int UnreachableWaitMs = 5_000;
    /// <summary>A ResolveAsync that threw is asked again after this.</summary>
    public const int ResolveRetryMs = 30_000;
    /// <summary>A pending action older than this is listed with "Waiting since {date}" (§7.6). It never expires.</summary>
    public const long LongWaitMs = 30L * 24 * 60 * 60 * 1000;
    /// <summary>outbox_log.outcome for a row the user discarded, and for one the rebase found already true.</summary>
    public const byte LogDiscarded = 100, LogSatisfied = 101;

    /// <summary>RetryLater without the provider's delay: 5 s, 15 s, 60 s, 5 min, then 15 min (the cap).</summary>
    static ReadOnlySpan<int> BackoffMs => [5_000, 15_000, 60_000, 300_000, 900_000];

    public const string LocalScheme = "wavee:local:";

    // ── lanes and kinds ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A lane is one library set, one playlist, or the rootlist (§7.4). Lanes are independent.</summary>
    public static string LaneOf(ActionKind kind, string target) => kind switch
    {
        ActionKind.LibraryAdd or ActionKind.LibraryRemove or ActionKind.PinAdd or ActionKind.PinRemove => "set:" + target,
        ActionKind.ListAdd or ActionKind.ListRemove or ActionKind.ListMove or ActionKind.ListRename or ActionKind.ListDescribe => "list:" + target,
        ActionKind.ShowRate => "rate:" + target,
        _ => "root",
    };

    /// <summary>Membership of a set: the set's current state answers resolution, never ambiguous (7.6.1).</summary>
    public static bool IsSetKind(ActionKind k) => k is ActionKind.LibraryAdd or ActionKind.LibraryRemove or ActionKind.PinAdd
        or ActionKind.PinRemove or ActionKind.RootAdd or ActionKind.RootRemove;

    public static bool IsSetAdd(ActionKind k) => k is ActionKind.LibraryAdd or ActionKind.PinAdd or ActionKind.RootAdd;

    /// <summary>A remove: a Gone answer satisfies it.</summary>
    public static bool IsRemove(ActionKind k) => k is ActionKind.LibraryRemove or ActionKind.PinRemove or ActionKind.RootRemove
        or ActionKind.ListRemove or ActionKind.FolderRemove;

    public static bool IsCreate(ActionKind k) => k is ActionKind.ListCreate or ActionKind.FolderCreate;

    public static ActionKind Opposite(ActionKind k) => k switch
    {
        ActionKind.LibraryAdd => ActionKind.LibraryRemove, ActionKind.LibraryRemove => ActionKind.LibraryAdd,
        ActionKind.PinAdd => ActionKind.PinRemove, ActionKind.PinRemove => ActionKind.PinAdd,
        ActionKind.RootAdd => ActionKind.RootRemove, ActionKind.RootRemove => ActionKind.RootAdd,
        _ => k,
    };

    /// <summary>A new local uri for a playlist or folder made while its create is pending: "wavee:local:playlist:&lt;hex&gt;".</summary>
    public static string NewLocalUri(ActionKind create) =>
        LocalScheme + (create == ActionKind.FolderCreate ? "folder:" : "playlist:") + RandomNumberGenerator.GetHexString(16, lowercase: true);

    public static bool IsLocal(string? uri) => uri is not null && uri.StartsWith(LocalScheme, StringComparison.Ordinal);

    /// <summary>The idempotency key: 128 random bits, made once.</summary>
    public static string NewKey() => RandomNumberGenerator.GetHexString(32, lowercase: true);

    // ── refusal (§7.3) ───────────────────────────────────────────────────────────────────────────────────────────────

    public static OutboxRefusal Allowed(ActionSupport support, bool signedIn, bool offline, int pendingForAccount)
    {
        if (!signedIn) return OutboxRefusal.SignIn;
        if (support == ActionSupport.NotSupported) return OutboxRefusal.NotSupported;
        if (support == ActionSupport.OnlineOnly && offline) return OutboxRefusal.NeedsConnection;
        if (pendingForAccount >= MaxPendingPerAccount) return OutboxRefusal.TooMany;
        return OutboxRefusal.None;
    }

    // ── coalescing (§7.4) ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What enqueueing does, decided inside the insert transaction against the account's rows.</summary>
    /// <param name="Append">Insert the new action.</param>
    /// <param name="Delete">Rows that go (the earlier action the new one cancels, a cancelled create's dependants).</param>
    /// <param name="Update">An earlier row that takes the new text or destination and keeps its place (the new one is
    /// not appended).</param>
    internal readonly record struct Coalesced(bool Append, long[] Delete, PendingAction? Update)
    {
        public static Coalesced Plain => new(true, [], null);
    }

    /// <summary>Only Pending rows of the same lane are touched; a Sending or Uncertain row never is: the new action is
    /// appended behind it. <paramref name="rows"/> are the account's rows in id order.</summary>
    public static Coalesced Coalesce(IReadOnlyList<PendingAction> rows, ActionDraft draft, string lane, long nowUtcMs)
    {
        ActionKind k = draft.Kind;
        if (IsSetKind(k))
        {
            // The latest row for this item on the lane decides: opposite pending → both go; same pending → one stays.
            PendingAction? last = LastOn(rows, lane, r => r.Subject == draft.Subject && IsSetKind(r.Kind));
            if (last is null || last.State != ActionState.Pending) return Coalesced.Plain;
            if (last.Kind == Opposite(k)) return new(false, [last.Id], null);
            if (last.Kind == k) return new(false, [], null);
            return Coalesced.Plain;
        }
        switch (k)
        {
            case ActionKind.ListRename or ActionKind.ListDescribe or ActionKind.FolderRename:
            {
                string? text = draft.Payload.Name;
                // A rename of a playlist (folder) whose create is pending: the create takes the new name.
                if (k != ActionKind.ListDescribe && IsLocal(draft.Target))
                {
                    PendingAction? create = CreateOf(rows, draft.Target);
                    if (create is not null && create.State == ActionState.Pending)
                        return new(false, [], create with { Payload = (create.Read() with { Name = text }).Encode(), UpdatedAtUtcMs = nowUtcMs });
                }
                PendingAction? same = LastOn(rows, lane, r => r.Kind == k && r.Target == draft.Target);
                if (same is not null && same.State == ActionState.Pending)
                    return new(false, [], same with { Payload = (same.Read() with { Name = text }).Encode(), UpdatedAtUtcMs = nowUtcMs });
                return Coalesced.Plain;
            }
            case ActionKind.ListRemove:
            {
                // A remove of an item a pending add put there: both go.
                string? item = draft.Payload.ItemId;
                if (item is null) return Coalesced.Plain;
                PendingAction? add = LastOn(rows, lane, r => r.Kind == ActionKind.ListAdd && r.Read().ItemId == item);
                if (add is not null && add.State == ActionState.Pending)
                {
                    // Moves of that item go with it.
                    var gone = new List<long> { add.Id };
                    foreach (PendingAction r in rows)
                        if (r.Lane == lane && r.Kind == ActionKind.ListMove && r.State == ActionState.Pending && r.Read().ItemId == item) gone.Add(r.Id);
                    return new(false, [.. gone], null);
                }
                return Coalesced.Plain;
            }
            case ActionKind.ListMove:
            {
                // A pending move of the same item with nothing between them on the lane: one move, first origin to last
                // destination.
                PendingAction? last = LastOn(rows, lane, static _ => true);
                if (last is not null && last.State == ActionState.Pending && last.Kind == ActionKind.ListMove
                    && last.Read().ItemId is { } item && item == draft.Payload.ItemId)
                {
                    ActionPayload merged = last.Read() with { To = draft.Payload.To, Anchor = draft.Payload.Anchor };
                    return new(false, [], last with { Payload = merged.Encode(), UpdatedAtUtcMs = nowUtcMs });
                }
                return Coalesced.Plain;
            }
            case ActionKind.FolderRemove:
            {
                // Remove of a folder whose create is pending: the create and its dependants all go.
                PendingAction? create = IsLocal(draft.Target) ? CreateOf(rows, draft.Target) : null;
                if (create is not null && create.State == ActionState.Pending) return new(false, CancelCreate(rows, create.Id), null);
                return Coalesced.Plain;
            }
            default:
                return Coalesced.Plain;
        }
    }

    /// <summary>The ids a cancelled create takes with it: itself and every row that depends on it, transitively.</summary>
    public static long[] CancelCreate(IReadOnlyList<PendingAction> rows, long createId)
    {
        var ids = new List<long> { createId };
        for (int i = 0; i < ids.Count; i++)
            foreach (PendingAction r in rows)
                if (r.DependsOn == ids[i] && !ids.Contains(r.Id)) ids.Add(r.Id);
        return [.. ids];
    }

    /// <summary>The pending create that made <paramref name="localUri"/>; null when none.</summary>
    public static PendingAction? CreateOf(IReadOnlyList<PendingAction> rows, string localUri)
    {
        foreach (PendingAction r in rows)
            if (IsCreate(r.Kind) && r.Target == localUri) return r;
        return null;
    }

    /// <summary>The create (still in the outbox) that <paramref name="draft"/> must wait for: its target or subject is
    /// the create's local uri. 0 = none.</summary>
    public static long DependencyOf(IReadOnlyList<PendingAction> rows, in ActionDraft draft)
    {
        if (IsCreate(draft.Kind)) return 0;
        if (IsLocal(draft.Target) && CreateOf(rows, draft.Target) is { } c) return c.Id;
        if (IsLocal(draft.Subject) && CreateOf(rows, draft.Subject!) is { } s) return s.Id;
        return 0;
    }

    static PendingAction? LastOn(IReadOnlyList<PendingAction> rows, string lane, Func<PendingAction, bool> match)
    {
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            PendingAction r = rows[i];
            if (r.Lane == lane && r.State != ActionState.Failed && match(r)) return r;
        }
        return null;
    }

    // ── delivery: which rows go next (§7.6, 7.6.1) ───────────────────────────────────────────────────────────────────

    /// <summary>Binary search by id; <paramref name="sorted"/> is in id order. -1 when absent.</summary>
    public static int IndexOf(IReadOnlyList<PendingAction> sorted, long id)
    {
        int lo = 0, hi = sorted.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            long v = sorted[mid].Id;
            if (v == id) return mid;
            if (v < id) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    /// <summary>True when the row's dependency (a create) is still in the outbox and not settled: the row waits. A
    /// failed dependency is cascaded by the host when it fails; an Unconfirmed one keeps its dependants waiting for the
    /// user's choice.</summary>
    public static bool WaitsOnDependency(IReadOnlyList<PendingAction> all, PendingAction row) =>
        row.DependsOn != 0 && IndexOf(all, row.DependsOn) >= 0;

    /// <summary>The lane's next run: its leading Pending actions of one kind (for example 40 likes), due and not
    /// waiting on a create, at most <see cref="MaxRun"/>. Empty when the lane is blocked: a Sending or Uncertain row
    /// leads it, or its first Pending row waits. Failed rows do not block. <paramref name="all"/> is the account's rows
    /// in id order.</summary>
    public static List<PendingAction> NextRun(IReadOnlyList<PendingAction> all, string lane, long nowUtcMs)
    {
        var run = new List<PendingAction>();
        foreach (PendingAction r in all)
        {
            if (r.Lane != lane || r.State == ActionState.Failed) continue;
            if (run.Count > 0)
            {
                if (r.State != ActionState.Pending || r.Kind != run[0].Kind || run.Count >= MaxRun
                    || r.NextAtUtcMs > nowUtcMs || WaitsOnDependency(all, r)) break;
                run.Add(r);
                continue;
            }
            if (r.State != ActionState.Pending) return run;                            // Sending / Uncertain leads: blocked
            if (r.NextAtUtcMs > nowUtcMs || WaitsOnDependency(all, r)) return run;   // the head waits; order holds
            run.Add(r);
        }
        return run;
    }

    /// <summary>The lane's Uncertain rows that can be resolved now: due, and not waiting on a create that is itself
    /// unresolved (an add that depends on the create is resolved only after the create is, 7.6.1).</summary>
    public static List<PendingAction> Resolvable(IReadOnlyList<PendingAction> all, string lane, long nowUtcMs)
    {
        var list = new List<PendingAction>();
        foreach (PendingAction r in all)
        {
            if (r.Lane != lane || r.State != ActionState.Uncertain || r.NextAtUtcMs > nowUtcMs) continue;
            if (r.DependsOn != 0)
            {
                int d = IndexOf(all, r.DependsOn);
                if (d >= 0 && all[d].State is ActionState.Uncertain or ActionState.Sending or ActionState.Pending) continue;
            }
            list.Add(r);
        }
        return list;
    }

    /// <summary>The ms until the earliest Pending or Uncertain row with a time comes due; -1 when none waits on a time.</summary>
    public static long NextDueInMs(IReadOnlyList<PendingAction> all, long nowUtcMs)
    {
        long best = long.MaxValue;
        foreach (PendingAction r in all)
            if (r.State is ActionState.Pending or ActionState.Uncertain && r.NextAtUtcMs > nowUtcMs && r.NextAtUtcMs < best) best = r.NextAtUtcMs;
        return best == long.MaxValue ? -1 : best - nowUtcMs;
    }

    // ── answers (§7.6 table) ─────────────────────────────────────────────────────────────────────────────────────────

    public static int BackoffFor(int attempts) => BackoffMs[Math.Clamp(attempts - 1, 0, BackoffMs.Length - 1)];

    /// <summary>What <paramref name="result"/> does to <paramref name="row"/>.</summary>
    public static Verdict Decide(PendingAction row, in ActionResult result, long nowUtcMs)
    {
        switch (result.Outcome)
        {
            case ActionOutcome.Applied or ActionOutcome.AlreadyApplied:
                return new(VerdictKind.Settle, result.Outcome, ActionError.None, 0, row.Attempts + 1, null, result.AssignedUri, result.NewRevision);
            case ActionOutcome.Conflict:
                // Rebase once against the state in the result and send again; a second conflict fails the action.
                return row.Error == ActionError.Conflict
                    ? new(VerdictKind.Fail, result.Outcome, ActionError.Conflict, 0, row.Attempts + 1, result.Detail, null, result.NewRevision)
                    : new(VerdictKind.Rebase, result.Outcome, ActionError.Conflict, 0, row.Attempts + 1, result.Detail, null, result.NewRevision);
            case ActionOutcome.Forbidden:
                return new(VerdictKind.FailLane, result.Outcome, ActionError.Forbidden, 0, row.Attempts + 1, result.Detail, null, null);
            case ActionOutcome.Gone:
                return IsRemove(row.Kind)
                    ? new(VerdictKind.Settle, result.Outcome, ActionError.None, 0, row.Attempts + 1, null, null, null)
                    : new(VerdictKind.FailLane, result.Outcome, ActionError.Gone, 0, row.Attempts + 1, result.Detail, null, null);
            case ActionOutcome.Invalid:
                return new(VerdictKind.Fail, result.Outcome, ActionError.Invalid, 0, row.Attempts + 1, result.Detail, null, null);
            case ActionOutcome.RetryLater:
            {
                int attempts = row.Attempts + 1;
                if (attempts >= MaxAnsweredTries)
                    return new(VerdictKind.Fail, result.Outcome, ActionError.KeptRefusing, 0, attempts, result.Detail, null, null);
                int wait = result.RetryAfterMs > 0 ? result.RetryAfterMs : BackoffFor(attempts);
                return new(VerdictKind.Retry, result.Outcome, row.Error, nowUtcMs + wait, attempts, null, null, null);
            }
            case ActionOutcome.AuthRequired:
                return new(VerdictKind.AuthWait, result.Outcome, row.Error, 0, row.Attempts, null, null, null);
            default:   // Unreachable: not an attempt
                return new(VerdictKind.Retry, result.Outcome, row.Error, nowUtcMs + UnreachableWaitMs, row.Attempts, null, null, null);
        }
    }

    /// <summary>What a resolution does (7.6.1): Applied settles (a create's uri maps onto its dependants), NotApplied
    /// returns the row to Pending to be sent with the same key, Ambiguous fails it softly as Unconfirmed: never resent
    /// automatically.</summary>
    public static Verdict DecideResolved(PendingAction row, in ResolveResult result) => result.State switch
    {
        Resolved.Applied => new(VerdictKind.Settle, ActionOutcome.Applied, ActionError.None, 0, row.Attempts + 1, null, result.AssignedUri, result.NewRevision),
        Resolved.NotApplied => new(VerdictKind.Retry, ActionOutcome.Unreachable, row.Error, 0, row.Attempts, null, null, result.NewRevision),
        _ => new(VerdictKind.Fail, ActionOutcome.Conflict, ActionError.Unconfirmed, 0, row.Attempts, "unconfirmed", null, null),
    };

    // ── the overlay (§7.5) ───────────────────────────────────────────────────────────────────────────────────────────

    // A pure function (§7.5): the server's state for a lane plus that lane's waiting actions, in order, is what the UI
    // shows. It runs whenever either side changes (a snapshot lands, an action is written down, settles or fails), so it
    // must be IDEMPOTENT over a snapshot that already holds some of the actions (a run the server applied before its
    // answer came back, a disk copy written with them): membership is a set, an add whose item identity is already
    // there is that add, a remove of an item that is gone is done, a move by identity lands where it lands. Failed rows
    // are never applied: their overlay ends, and the snapshot shows through.

    /// <summary>Set membership (§7.5): a copy of <paramref name="snapshot"/> with the lane's waiting actions applied in
    /// order, by uri.</summary>
    public static HashSet<string> Overlay(IReadOnlySet<string> snapshot, IReadOnlyList<PendingAction> pending)
    {
        var members = new HashSet<string>(snapshot, StringComparer.Ordinal);
        foreach (PendingAction r in pending)
        {
            if (r.State == ActionState.Failed || !IsSetKind(r.Kind) || r.Subject is null) continue;
            if (IsSetAdd(r.Kind)) members.Add(r.Subject); else members.Remove(r.Subject);
        }
        return members;
    }

    /// <summary>A list (§7.5): a copy of <paramref name="snapshot"/> with the lane's waiting edits applied in order. Edits
    /// are by item identity, falling back to the uri's first occurrence. An add whose item is already there is skipped
    /// (the server has it); an action whose item is no longer there is skipped (it settles as satisfied at replay).</summary>
    public static LaneView Overlay(LaneView snapshot, IReadOnlyList<PendingAction> pending)
    {
        var items = new List<ListItem>(snapshot.Items.Count + pending.Count);
        items.AddRange(snapshot.Items);
        string? name = snapshot.Name, description = snapshot.Description;
        foreach (PendingAction r in pending)
        {
            if (r.State == ActionState.Failed) continue;
            ActionPayload p = r.Read();
            switch (r.Kind)
            {
                case ActionKind.ListAdd:
                {
                    string id = p.ItemId ?? r.Key;
                    int at = InsertIndex(items, p.Anchor, p.Position);
                    for (int c = 0, put = 0; c < p.CountOrOne; c++)
                    {
                        string copy = c == 0 ? id : id + "#" + c.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (Find(items, copy, null) >= 0) continue;
                        items.Insert(Math.Min(at + put++, items.Count), new ListItem(copy, r.Subject ?? ""));
                    }
                    break;
                }
                case ActionKind.ListRemove:
                {
                    int i = Find(items, p.ItemId, r.Subject);
                    if (i >= 0) items.RemoveAt(i);
                    break;
                }
                case ActionKind.ListMove:
                {
                    int i = Find(items, p.ItemId, r.Subject);
                    if (i < 0) break;
                    ListItem it = items[i];
                    items.RemoveAt(i);
                    items.Insert(InsertIndex(items, p.Anchor, p.To), it);
                    break;
                }
                case ActionKind.ListRename: name = p.Name; break;
                case ActionKind.ListDescribe: description = p.Name; break;
            }
        }
        return new LaneView(items, name, description);
    }

    /// <summary>Is this a kind the list overlay applies (an edit of one playlist's rows, name or description)?</summary>
    public static bool IsListKind(ActionKind k) => k is ActionKind.ListAdd or ActionKind.ListRemove or ActionKind.ListMove
        or ActionKind.ListRename or ActionKind.ListDescribe;

    /// <summary>After the anchor when it is there; else at the position when it is in range; else at the end.</summary>
    static int InsertIndex(List<ListItem> items, string? anchor, int? position)
    {
        if (anchor is not null)
            for (int i = 0; i < items.Count; i++)
                if (items[i].ItemId == anchor) return i + 1;
        if (position is int p && p >= 0 && p <= items.Count) return p;
        return items.Count;
    }

    static int Find(List<ListItem> items, string? itemId, string? uri)
    {
        if (itemId is not null)
        {
            for (int i = 0; i < items.Count; i++) if (items[i].ItemId == itemId) return i;
            return -1;
        }
        if (uri is not null)
            for (int i = 0; i < items.Count; i++) if (items[i].Uri == uri) return i;
        return -1;
    }

    // ── the rebase at a reconnect (§7.6 step 2, §7.7) ────────────────────────────────────────────────────────────────

    /// <summary>A set lane against the server's current set: pending actions already true are satisfied. Later rows
    /// see the effect of earlier ones.</summary>
    public static void RebaseSet(IReadOnlySet<string> server, IReadOnlyList<PendingAction> laneRows, List<long> satisfied)
    {
        var state = new HashSet<string>(server, StringComparer.Ordinal);
        foreach (PendingAction r in laneRows)
        {
            if (r.State != ActionState.Pending || !IsSetKind(r.Kind) || r.Subject is null) continue;
            bool add = IsSetAdd(r.Kind);
            if (state.Contains(r.Subject) == add) satisfied.Add(r.Id);
            else if (add) state.Add(r.Subject);
            else state.Remove(r.Subject);
        }
    }

    /// <summary>A list lane against the server's rows: a remove of an item already gone and a rename to the name it
    /// already has are satisfied; a move whose item or anchor is gone is dropped (one notice per playlist, §7.7).
    /// Adds are never rebased: a list allows duplicates.</summary>
    public static void RebaseList(IReadOnlyList<ListItem> server, string? serverName, string? serverDescription, IReadOnlyList<PendingAction> laneRows,
        List<long> satisfied, List<long> dropped)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (ListItem it in server) ids.Add(it.ItemId);
        foreach (PendingAction r in laneRows)
        {
            if (r.State != ActionState.Pending) continue;
            ActionPayload p = r.Read();
            switch (r.Kind)
            {
                case ActionKind.ListAdd when p.ItemId is not null:
                    ids.Add(p.ItemId);
                    break;
                case ActionKind.ListRemove when p.ItemId is not null && !ids.Contains(p.ItemId):
                    satisfied.Add(r.Id);
                    break;
                case ActionKind.ListMove when p.ItemId is null || !ids.Contains(p.ItemId) || (p.Anchor is not null && !ids.Contains(p.Anchor)):
                    dropped.Add(r.Id);
                    break;
                case ActionKind.ListRename when p.Name == serverName:
                case ActionKind.ListDescribe when p.Name == serverDescription:
                    satisfied.Add(r.Id);
                    break;
            }
        }
    }

    // ── words for diagnostics (the inspector, the logs; never UI text) ───────────────────────────────────────────────

    public static string Word(ActionState s) => s switch
    {
        ActionState.Pending => "pending", ActionState.Sending => "sending", ActionState.Failed => "failed", _ => "uncertain",
    };

    public static bool TryParseKind(string word, out ActionKind kind)
    {
        foreach (ActionKind k in Enum.GetValues<ActionKind>())
            if (string.Equals(k.ToString(), word, StringComparison.OrdinalIgnoreCase)) { kind = k; return true; }
        kind = default;
        return false;
    }
}
