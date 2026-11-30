namespace Wavee;

public static partial class Playback
{
    static int s_localCommandThread;
    static long s_localOwnershipGeneration;
    static ContextCommand? s_contextCommand;
    static Func<bool>? s_contextPermission;
    static Task<LocalPlayResult>? s_requestedContext;

    internal enum LocalPlayResult : byte { Applied, NotAvailable, Stale, ForeignOwner, PermissionDenied }

    sealed record ContextCommand(long Sequence, uint Account, long Ownership, EntityId Item, uint Load,
        uint Seek, Phase Phase, bool Shuffle, Spotify.Decode.RepeatMode Repeat, Func<bool>? CanCommit,
        TaskCompletionSource<LocalPlayResult> Completion);

    internal static long LocalOwnershipGeneration => s_localOwnershipGeneration;
    internal static bool LocalCommandBlocked => HoldsMailbox(s_holdSeq, s_contextSeq, FrameNowMs(), s_holdUntilMs);
    internal static Refusal LocalCommandRefusal => s_fx.Refused;
    internal static void FlushForHostRead()
    {
        if (!s_draining) Drain();
    }

    internal static T RunLocalCommand<T>(Func<T> command)
    {
        if (s_draining) throw new InvalidOperationException("A local command requires the writer outside a playback drain.");
        T result = default!;
        Drain(() => result = command());
        return result;
    }

    static bool IsLocalCommand => s_localCommandThread == Environment.CurrentManagedThreadId;

    static void PostTransport(in Input input)
    {
        if (IsLocalCommand) Apply(in input);
        else Post(in input);
    }

    internal static Task<LocalPlayResult>? PlayContextForLocalCommand(EntityId context, Func<bool>? canCommit)
    {
        if (!IsLocalCommand || s_state.Owner == Owner.Foreign) return null;
        s_contextPermission = canCommit;
        try
        {
            PlayContext(context);
            return s_requestedContext;
        }
        finally
        {
            s_contextPermission = null;
            s_requestedContext = null;
        }
    }

    static void GuardLocalContext(long sequence)
    {
        if (!IsLocalCommand) return;
        if (s_contextCommand is { } previous) CompleteLocalContext(previous.Sequence, LocalPlayResult.Stale);
        var completion = new TaskCompletionSource<LocalPlayResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        s_contextCommand = new ContextCommand(sequence, Entities.ScopeEpoch.Peek(), s_localOwnershipGeneration,
            s_state.CurrentId, s_state.LoadEpoch, s_state.SeekGen, s_state.Phase, s_state.Shuffle, s_state.Repeat,
            s_contextPermission, completion);
        s_requestedContext = completion.Task;
    }

    static bool GuardedResolution => s_resolvedBuffer is not null && s_contextCommand?.Sequence == s_resolvedSeq;

    static LocalPlayResult CheckContext(long sequence)
    {
        if (s_contextCommand is not { } guard || guard.Sequence != sequence) return LocalPlayResult.Applied;
        // A different command, account or owner can have committed while the provider resolved the earlier target.
        if (s_state.Owner == Owner.Foreign) return LocalPlayResult.ForeignOwner;
        if (guard.Sequence != s_contextSeq || guard.Account != Entities.ScopeEpoch.Peek()
            || guard.Ownership != s_localOwnershipGeneration || !guard.Item.Equals(s_state.CurrentId)
            || guard.Load != s_state.LoadEpoch || guard.Seek != s_state.SeekGen || guard.Phase != s_state.Phase
            || guard.Shuffle != s_state.Shuffle || guard.Repeat != s_state.Repeat)
            return LocalPlayResult.Stale;
        return guard.CanCommit?.Invoke() == false ? LocalPlayResult.PermissionDenied : LocalPlayResult.Applied;
    }

    static void CompleteLocalContext(long sequence, LocalPlayResult result)
    {
        if (s_contextCommand is not { } guard || guard.Sequence != sequence) return;
        s_contextCommand = null;
        guard.Completion.TrySetResult(result);
    }

    static void AbandonInvalidLocalContext()
    {
        if (s_contextCommand is { } guard && CheckContext(guard.Sequence) is { } result && result != LocalPlayResult.Applied)
        {
            if (s_contextSeq == guard.Sequence) s_contextSeq++;
            CompleteLocalContext(guard.Sequence, result);
        }
    }

    internal static void CancelLocalContext(Task<LocalPlayResult> task)
    {
        if (s_contextCommand is not { } guard || !ReferenceEquals(guard.Completion.Task, task)) return;
        if (s_contextSeq == guard.Sequence) s_contextSeq++;
        CompleteLocalContext(guard.Sequence, LocalPlayResult.NotAvailable);
    }
}
