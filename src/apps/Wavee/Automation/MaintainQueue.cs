using System.Globalization;
using System.Text.Json.Nodes;

namespace Wavee;

/// <summary>Session-bound local queue automation. The approval manager owns the rule and its persisted status.</summary>
internal static partial class MaintainQueue
{
    const int BatchLimit = 25;
    const int FillLimit = 100;
    const int RecentLimit = 256;
    const long MinuteMs = 60_000;
    const long RecentChoiceMs = 30 * MinuteMs;
    static readonly Guid s_host = Guid.NewGuid();
    static Run? s_run;

    internal readonly record struct Spec(int BelowMinutes, int FillToMinutes)
    {
        public bool IsValid => BelowMinutes > 0 && FillToMinutes > BelowMinutes;
        internal long BelowMs => BelowMinutes * MinuteMs;
        internal long FillMs => FillToMinutes * MinuteMs;
    }

    internal readonly record struct Account(uint Scope, bool SignedIn, int User)
    {
        internal static Account Current()
        {
            var session = Spotify.Current;
            return new(Entities.ScopeEpoch.Peek(), session.LoggedIn, session.Username.Value);
        }
    }

    internal readonly record struct Binding(Guid Host, Account Account, ulong Device, long Ownership,
        long Started, EntityId Context, EntityId Item, uint LoadEpoch, QueueCursor Cursor, uint QueueVersion,
        int IndexVersion, int IndexEpoch);

    internal readonly record struct Status(string State, string? Reason, long? UpcomingMs, int AddedCount,
        long AddedMs, long TotalAddedCount, long TotalAddedMs, string? LastAppliedAtUtc)
    {
        public JsonObject ToJson() => new()
        {
            ["state"] = State, ["reason"] = Reason, ["upcomingMs"] = UpcomingMs,
            ["addedCount"] = AddedCount, ["addedMs"] = AddedMs, ["totalAddedCount"] = TotalAddedCount,
            ["totalAddedMs"] = TotalAddedMs, ["lastAppliedAtUtc"] = LastAppliedAtUtc
        };
    }

    internal static bool TryPreview(Spec spec, out Binding binding, out JsonObject preview, out JsonObject? error)
    {
        binding = default;
        preview = new();
        error = null;
        if (!spec.IsValid)
        {
            error = Error("INVALID_ARGUMENTS", "Use 0 < belowMinutes < fillToMinutes.");
            return false;
        }
        Playback.FlushForHostRead();
        var state = Playback.Snap();
        if (!LocalSession(in state))
        {
            error = Error(state.Owner == Playback.Owner.Foreign ? "FOREIGN_OWNER" : "NOT_AVAILABLE",
                "Start playback on this device before approving a listening-session rule.");
            return false;
        }
        if (s_run is { IsTerminal: false })
        {
            error = Error("CONFLICT", "This listening session already has a maintain-queue rule.");
            return false;
        }

        binding = CurrentBinding(in state);
        QueueSample sample = ReadQueue(in state);
        long? estimated = sample.Known ? (sample.DurationMs < spec.BelowMs ? spec.FillMs - sample.DurationMs : 0L) : null;
        preview = new JsonObject
        {
            ["template"] = "maintain_queue", ["lifetime"] = "this_listening_session", ["target"] = "this_device",
            ["source"] = new JsonObject { ["kind"] = "local_tracks" },
            ["belowMinutes"] = spec.BelowMinutes, ["fillToMinutes"] = spec.FillToMinutes,
            ["state"] = sample.Known ? "ready" : "waiting_for_queue",
            ["upcomingMs"] = sample.Known ? sample.DurationMs : (long?)null, ["estimatedAdditionalMs"] = estimated,
            ["maxBatchEntries"] = BatchLimit, ["maxFillEntries"] = FillLimit
        };
        return true;
    }

    internal static bool TryStart(Spec spec, Binding binding, Func<bool> canAppend, Action<Status> changed,
        out Run? run, out JsonObject? error)
    {
        run = null;
        error = null;
        Playback.FlushForHostRead();
        var state = Playback.Snap();
        if (!spec.IsValid)
            error = Error("INVALID_ARGUMENTS", "Use 0 < belowMinutes < fillToMinutes.");
        else if (!canAppend())
            error = Error("PERMISSION_DENIED", "The initiating client no longer has the local search and queue grants.");
        else if (!LocalSession(in state) || Playback.LocalCommandBlocked || binding != CurrentBinding(in state))
            error = Error("STALE_REVISION", "Playback, the queue or the local index changed. Review a new preview.");
        else if (s_run is { IsTerminal: false })
            error = Error("CONFLICT", "This listening session already has a maintain-queue rule.");
        if (error is not null) return false;

        run = new Run(spec, binding, canAppend, changed);
        s_run = run;
        return true;
    }

    static JsonObject Error(string code, string message) => HostApiError.Create(code, message);

    static bool LocalSession(in Playback.State state) => Entities.Current is not null && state.Owner == Playback.Owner.Us
        && state.RoutesLocal && state.HasCurrent && state.StartedPlayingAtMs != 0
        && state.Phase is Playback.Phase.Playing or Playback.Phase.Paused or Playback.Phase.Loading;

    static Binding CurrentBinding(in Playback.State state) => new(s_host, Account.Current(), state.Us,
        Playback.LocalOwnershipGeneration, state.StartedPlayingAtMs, state.Context, state.CurrentId, state.LoadEpoch,
        state.Cursor, Queue.Version, LocalLibrary.Index.Version, LocalLibrary.Epoch.Peek());

    internal static void EntryRemoved(ulong entry) => s_run?.ObserveRemoved(entry);
    internal static void UserCleared() => s_run?.ObservePause("manual_clear");
    internal static void ExternalQueueReplacement() => s_run?.ObservePause("external_queue_replacement");
    internal static void LocalQueueReplacement() => s_run?.ObserveEnd("queue_replaced");
    internal static void SessionReleased() => s_run?.ObserveEnd("session_released");
    internal static void OwnershipLost(bool transferring)
    {
        if (transferring) s_run?.ObserveHandoff();
        else s_run?.ObserveEnd("session_released");
    }

    internal static void PlaybackCommitted(in Playback.State state) => s_run?.ObserveCommit(in state);

    readonly record struct QueueSample(bool Known, long DurationMs, int UserRows, HashSet<long> LocalIds);

    static QueueSample ReadQueue(in Playback.State state)
    {
        var localIds = new HashSet<long>();
        if (Entities.Current is null || Queue.State != EdgeState.Complete || state.MorePages || state.AutoplayPages)
            return new(false, 0, 0, localIds);

        var rows = Queue.Rows;
        var pending = Queue.Pending;
        int divider = Queue.Divider(rows, state.Cursor.Index);
        long duration = 0;
        int user = 0;
        bool complete = true;
        for (int i = 0; i < rows.Length; i++)
        {
            if (!Queue.IsUpcoming(rows, divider, i)) continue;
            if (Queue.SectionOf(rows[i]) == QueueSection.Queue) user++;
            if (i < pending.Length && pending[i] != 0) complete = false;
            var row = Queue.RefAt(i);
            EntityId id = row.Id;
            int? itemDuration = Duration(in row);
            if (itemDuration is null) continue;          // explicitly unplayable
            if (itemDuration == 0) complete = false;   // missing row or unknown duration
            duration += itemDuration.Value;
            long localId = LocalLibrary.LocalIdOf(id);
            if (localId == 0) localId = LocalLibrary.PlayAsOf(id);
            if (localId != 0) localIds.Add(localId);
        }

        // The current item is outside the duration budget and must still be excluded from the next batch.
        long currentLocalId = LocalLibrary.LocalIdOf(state.CurrentId);
        if (currentLocalId == 0) currentLocalId = LocalLibrary.PlayAsOf(state.CurrentId);
        if (currentLocalId != 0) localIds.Add(currentLocalId);
        return new(complete, duration, user, localIds);
    }

    static int? Duration(in EntityRef row) => row.Kind switch
    {
        EntityKind.Track when new Track(row.Slot) is { IsValid: true } track =>
            track.IsPlayable ? Math.Max(0, track.DurationMs) : null,
        EntityKind.Episode when new Episode(row.Slot) is { IsValid: true } episode =>
            (episode.Flags & EpisodeFlags.Unplayable) == 0 ? Math.Max(0, episode.DurationMs) : null,
        _ => 0
    };

    readonly record struct Candidate(long LocalId, int RootId, int DurationMs);

    static Candidate[] ReadIndex() => LocalLibrary.Index.Snapshot()
        .Where(static entry => entry.Playable && entry.State == LocalState.Present && entry.Tags.DurationMs > 0)
        .Select(static entry => new Candidate(entry.LocalId, entry.RootId, entry.Tags.DurationMs))
        .OrderBy(static candidate => candidate.LocalId).ToArray();

    static string UtcNow() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
}
