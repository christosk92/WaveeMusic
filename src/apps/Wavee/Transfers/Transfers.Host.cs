// ── Transfers/Transfers.Host.cs ──────────────────────────────────────────────────────────────────────────────────────
// Transfers: Post, Use, Register, Shutdown, the verbs, the inbox (Cmd), Board, Watch, SetWatching, RootPath, Stage, the
// 4 Hz apply
//
// Role: HOST (plan offline-transfer-engine-implementation.md §3.5, §4.1, §11.2, §13.1)
//
//   any thread       every verb is one Cmd into the scheduler's inbox (a bounded BlockingCollection, TryAdd only). A full
//                    inbox drops a worker event and never a verb: a verb that is not taken waits in the overflow and is
//                    offered again every 100 ms, in order. While the inspector's staged board stands, every verb is inert.
//   scheduler        "wavee-transfers" (Transfers.Engine.cs, WP-6) drains the inbox, owns every row, and publishes:
//                    structure through PublishStructure (posts on events), figures through PublishFigures (one cached
//                    delegate, at most one in the queue, only while someone watches).
//   UI thread        the Board's signals, the observers, the root paths. Nothing here reads a file or the database.
//
// The engine never names a provider: providers, the playback delegate and the poster arrive from the composition root.

using System.Collections.Concurrent;
using FluentGpu.Signals;

namespace Wavee;

internal static partial class Transfers
{
    // ══ composition ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The UI poster. Assigned in Shell.AssignPosters, where the GUI and the headless host point every seam.</summary>
    public static Action<Action> Post { get; set; } = static a => a();

    /// <summary>Once per profile, from App.BootCore (the GUI arm), and from the inspector's `downloads do=start`: take the lock
    /// file, open offline.db (WP-2), start the scheduler thread (Transfers.Engine.cs). The stored policy follows from the
    /// composition root (<see cref="SetPolicy"/>), which knows the settings. A second call while an engine runs stops that
    /// one first (the inspector's restart). Returns at once: the scheduler opens, migrates, recovers and loads on its thread.</summary>
    internal static void Use(TransferOptions options)
    {
        if (Volatile.Read(ref s_engine) is not null) StopEngine(2_000);
        s_options = options;
        s_rootPaths.Clear();
        foreach (TransferRoot root in options.Roots) s_rootPaths[root.Id] = root.Path;
        Volatile.Write(ref s_closed, 0);
        var engine = new Engine(options);
        Volatile.Write(ref s_engine, engine);
        engine.Start();
    }

    /// <summary>A provider joins. Rows of a provider that has not registered stay stored and unscheduled until it does.</summary>
    internal static void Register(ITransferProvider provider) => Send(new Cmd(CmdKind.Register, default, provider.Id, 0, 0, provider));

    /// <summary>A root joins after <see cref="Use"/> (the diag link's fixture root). Its row in `roots` is made if new.</summary>
    internal static void AddRoot(TransferRoot root)
    {
        s_rootPaths[root.Id] = root.Path;
        Send(new Cmd(CmdKind.AddRoot, default, root.Id, 0, 0, root));
    }

    /// <summary>Exit tail, after Playback.Audio.Shutdown and before Store.Shutdown: 2 s deadline (plan §9.4). Stops admission,
    /// stops every worker, writes the last batch, checkpoints and closes offline.db, releases the lock and joins the thread.</summary>
    public static void Shutdown()
    {
        Volatile.Write(ref s_closed, 1);                                // the inbox takes no new verb
        StopEngine(2_000);
    }

    // ══ verbs: any thread, each is one command into the scheduler's inbox ═══════════════════════════════════════════

    /// <summary>Idempotent by Id.</summary>
    internal static void Enqueue(TransferRequest request)
    {
        if (Staged || !request.Id.IsValid) return;
        Send(new Cmd(CmdKind.Enqueue, request.Id, request.GroupId, 0, 0, request));
    }

    internal static void Enqueue(IReadOnlyList<TransferRequest> requests)
    {
        if (Staged || requests.Count == 0) return;
        Send(new Cmd(CmdKind.EnqueueMany, default, "", requests.Count, 0, requests));
    }

    public static void PauseAll(bool paused)
    {
        if (Staged) return;
        Send(new Cmd(CmdKind.PauseAll, default, "", paused ? 1 : 0, 0, null));
    }

    public static void PauseGroup(string groupId, bool paused)
    {
        if (Staged) return;
        Send(new Cmd(CmdKind.PauseGroup, default, groupId, paused ? 1 : 0, 0, null));
    }

    public static void Cancel(TransferId id)
    {
        if (Staged || !id.IsValid) return;
        Send(new Cmd(CmdKind.Cancel, id, "", 0, 0, null));
    }

    public static void CancelGroup(string groupId)
    {
        if (Staged) return;
        Send(new Cmd(CmdKind.CancelGroup, default, groupId, 0, 0, null));
    }

    /// <summary>Clears Failed / RetryAt, zeroes the attempt counters.</summary>
    public static void Retry(TransferId id)
    {
        if (Staged || !id.IsValid) return;
        Send(new Cmd(CmdKind.Retry, id, "", 0, 0, null));
    }

    public static void RetryGroup(string groupId)
    {
        if (Staged) return;
        Send(new Cmd(CmdKind.RetryGroup, default, groupId, 0, 0, null));
    }

    /// <summary>Stamps the row with a rising counter so it runs next in its class. "Download now" on a blocked row is
    /// <c>Boost(id, GateOverride.All)</c>.</summary>
    public static void Boost(TransferId id, GateOverride gates = GateOverride.None)
    {
        if (Staged || !id.IsValid) return;
        Send(new Cmd(CmdKind.Boost, id, "", (long)gates, 0, null));
    }

    /// <summary>A Done row whose file the owner removed.</summary>
    public static void Forget(TransferId id)
    {
        if (Staged || !id.IsValid) return;
        Send(new Cmd(CmdKind.Forget, id, "", 0, 0, null));
    }

    /// <summary>The resumable root move job (plan §8.4). <see cref="Cmd.Group"/> carries the root, <see cref="Cmd.Ref"/> the path.</summary>
    public static void MoveRoot(string rootId, string newPath, RootMoveMode mode)
    {
        if (Staged) return;
        Send(new Cmd(CmdKind.MoveRoot, default, rootId, (long)mode, 0, newPath));
    }

    public static void ClearIssues()
    {
        if (Staged) return;
        Send(new Cmd(CmdKind.ClearIssues, default, "", 0, 0, null));
    }

    /// <summary>The Settings verbs, and once at Use. Packed into the command's two longs: no allocation.</summary>
    public static void SetPolicy(in TransferPolicy policy)
    {
        if (Staged) return;
        Send(Cmd.Policy(in policy));
    }

    /// <summary>A provider signed in again: lifts its Auth gate.</summary>
    internal static void AuthRestored(string providerId)
    {
        if (Staged) return;
        Send(new Cmd(CmdKind.AuthRestored, default, providerId, 0, 0, null));
    }

    /// <summary>A mounted consumer of the 4 Hz figures (the page's activation). With none, the scheduler meters but posts
    /// nothing.</summary>
    public static void SetWatching(bool on)
    {
        if (on) Interlocked.Increment(ref s_watchers);
        else if (Interlocked.Decrement(ref s_watchers) < 0) Interlocked.Exchange(ref s_watchers, 0);
    }

    /// <summary>UI thread: the live path of a root, for the Settings caption; "" when the root is not registered.</summary>
    public static string RootPath(string rootId) => s_rootPaths.TryGetValue(rootId, out string? path) ? path : "";

    // ── the inspector's behaviour doors (plan §13.2): commands like the verbs ─────────────────────────────────────────

    /// <summary>`downloads do=env`: the environment the scheduler samples, in place of the OS (the headless host installs no
    /// cost host). null: sample the OS again.</summary>
    internal static void StageEnvironment(TransferEnvironment? environment)
        => Send(new Cmd(CmdKind.Environment, default, "", 0, 0, environment));

    /// <summary>`downloads do=env free= total=`: the drive facts of every volume, in place of DriveInfo. Negative: real again.</summary>
    internal static void StageVolume(long freeBytes, long totalBytes)
        => Send(new Cmd(CmdKind.Volume, default, "", freeBytes, totalBytes, null));

    /// <summary>`downloads do=suspend` and the engine's own PowerSession.Suspending.</summary>
    internal static void Suspend() => Send(new Cmd(CmdKind.Suspend, default, "", 0, 0, null));

    /// <summary>`downloads do=resume` and the engine's own PowerSession.Resumed.</summary>
    internal static void Resume() => Send(new Cmd(CmdKind.Resume, default, "", 0, 0, null));

    /// <summary>`downloads do=sweep`: the orphan sweep now (plan §8.5).</summary>
    internal static void SweepNow() => Send(new Cmd(CmdKind.Sweep, default, "", 0, 0, null));

    // ══ the inbox (§4.1) ═════════════════════════════════════════════════════════════════════════════════════════════

    internal enum CmdKind : byte
    {
        // verbs (never dropped)
        Enqueue, EnqueueMany, PauseAll, PauseGroup, Cancel, CancelGroup, Retry, RetryGroup, Boost, Forget, MoveRoot,
        ClearIssues, SetPolicy, AuthRestored, Register, Environment, Volume, Suspend, Resume, Sweep, Shutdown,
        /// <summary>A root after Use. Ref = the <see cref="TransferRoot"/>.</summary>
        AddRoot,
        /// <summary>The diagnostics snapshot (§13.3): Ref = a TaskCompletionSource of the JSON bytes. Also a barrier: it is
        /// answered after every command queued before it.</summary>
        Snapshot,
        /// <summary>A root move's swap is durable: Group = the root, Ref = the new path.</summary>
        RootSwapped,
        /// <summary>A root move's job returned: Ref = its final <see cref="RootMoveRecord"/>.</summary>
        MoveEnded,
        /// <summary>A managed run's ticket asks for a bigger reservation: Ref = the ask (the worker waits on it).</summary>
        Resize,
        // worker events (dropped by a full inbox only when they are progress; see TrySendEvent)
        /// <summary>A resume point: A = durable bytes (flushed), B = the run.</summary>
        Durable,
        /// <summary>A = <see cref="TransferPhase"/>, B = the run.</summary>
        Phase,
        /// <summary>A source's first response: A = the source ordinal, B = the run, Ref = the validators.</summary>
        Validators,
        /// <summary>A run ended: B = the run, Ref = its outcome.</summary>
        RunEnded,
    }

    /// <summary>One command: a kind, a transfer, a group, two longs and one reference, so no command allocates. The
    /// meaning of each field per kind is the kind's own (the verbs above show theirs).</summary>
    internal readonly record struct Cmd(CmdKind Kind, TransferId Id, string Group, long A, long B, object? Ref)
    {
        /// <summary>A = flags (PausedAll 1, AllowMetered 2, AllowOnBattery 4) | WindowStart &lt;&lt; 3 | WindowEnd &lt;&lt; 14 |
        /// cap &lt;&lt; 25; B = quota.</summary>
        public static Cmd Policy(in TransferPolicy p)
        {
            long flags = (p.PausedAll ? 1L : 0) | (p.AllowMetered ? 2L : 0) | (p.AllowOnBattery ? 4L : 0);
            long a = flags | (long)(p.WindowStart & 0x7FF) << 3 | (long)(p.WindowEnd & 0x7FF) << 14
                | Math.Clamp(p.CapBytesPerSecond, 0, (1L << 38) - 1) << 25;
            return new Cmd(CmdKind.SetPolicy, default, "", a, Math.Max(0, p.QuotaBytes), null);
        }

        /// <summary>The policy a <see cref="CmdKind.SetPolicy"/> command carries.</summary>
        public TransferPolicy AsPolicy() => new(
            PausedAll: (A & 1) != 0, AllowMetered: (A & 2) != 0, AllowOnBattery: (A & 4) != 0,
            WindowStart: (int)(A >> 3 & 0x7FF), WindowEnd: (int)(A >> 14 & 0x7FF), CapBytesPerSecond: A >> 25, QuotaBytes: B);
    }

    const int InboxCapacity = 4_096;

    /// <summary>The scheduler's inbox. Written with TryAdd only; drained by the scheduler thread (WP-6).</summary>
    static readonly BlockingCollection<Cmd> s_inbox = new(InboxCapacity);
    /// <summary>Verbs a full inbox did not take, in order. Offered again every 100 ms.</summary>
    static readonly Queue<Cmd> s_overflow = new();
    static Timer? s_overflowTimer;

    /// <summary>A verb: never dropped. While anything waits in the overflow, it queues behind it, so verbs keep their order.</summary>
    static void Send(in Cmd cmd)
    {
        if (Volatile.Read(ref s_closed) != 0) return;                   // after Shutdown: closed to new verbs (plan §9.4)
        lock (s_overflow)
        {
            if (s_overflow.Count == 0 && TryAddInbox(in cmd)) return;
            s_overflow.Enqueue(cmd);
            (s_overflowTimer ??= new Timer(static _ => DrainOverflow())).Change(100, Timeout.Infinite);
        }
    }

    /// <summary>A worker event: false when the inbox is full (a progress event may be dropped; the scheduler's next sample
    /// of the counters carries the truth).</summary>
    internal static bool TrySendEvent(in Cmd cmd) => TryAddInbox(in cmd);

    static bool TryAddInbox(in Cmd cmd)
    {
        try { return s_inbox.TryAdd(cmd); }
        catch (InvalidOperationException) { return false; }        // CompleteAdding at shutdown
    }

    static void DrainOverflow()
    {
        lock (s_overflow)
        {
            while (s_overflow.TryPeek(out Cmd next) && TryAddInbox(in next)) s_overflow.Dequeue();
            if (s_overflow.Count > 0 && !s_inbox.IsAddingCompleted) s_overflowTimer?.Change(100, Timeout.Infinite);
        }
    }

    // ══ observation: UI thread ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The engine's state for the screen (plan §11).</summary>
    public static TransferBoard Board { get; } = new();

    /// <summary>A consumer of its own group's progress and endings. Counts as a watcher while it stands.</summary>
    internal static IDisposable Watch(string groupId, ITransferObserver observer)
    {
        var watch = new Watcher(groupId, observer);
        s_observers.Add(watch);
        s_observed.AddOrUpdate(groupId, 1, static (_, n) => n + 1);
        SetWatching(true);
        return watch;
    }

    /// <summary>The groups an observer watches, with how many watch each: the scheduler reads it (any thread) to post group
    /// progress only for these.</summary>
    static readonly ConcurrentDictionary<string, int> s_observed = new(StringComparer.Ordinal);

    /// <summary>A whole-engine stop: Shutdown, or the inspector's restart and `do=stop`. False when the thread outlived the
    /// deadline (its rows stay Active; recovery settles them).</summary>
    internal static bool StopEngine(int deadlineMs)
    {
        Engine? engine = Interlocked.Exchange(ref s_engine, null);
        if (engine is null) return true;
        bool joined = engine.Stop(deadlineMs);
        Post(s_zeroFigures);                                            // a stopped engine publishes no last idle frame
        return joined;
    }

    /// <summary>The inspector's `do=crash` and the fixture's `crashcommit`: drop the engine with no flush and no batch write, so
    /// the next <see cref="Use"/> runs recovery. Any thread.</summary>
    internal static void CrashNow()
    {
        if (Interlocked.Exchange(ref s_engine, null) is not { } engine) return;
        engine.Crash();
        Post(s_zeroFigures);
    }

    /// <summary>UI thread, posted when an engine stops: its live figures go to zero. The scheduler publishes figures only while
    /// something runs and once as it goes idle, so an engine stopped mid-transfer would leave its last speed on the page
    /// (and on the next engine's, until that one runs something).</summary>
    static readonly Action s_zeroFigures = static () => { if (!Staged) ResetFigures(); };

    /// <summary>The engine's diagnostics snapshot (§13.3), written on the scheduler thread after every command queued before
    /// this call. Null when no engine runs.</summary>
    internal static Task<byte[]>? SnapshotAsync()
    {
        if (Volatile.Read(ref s_engine) is null) return null;
        var done = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!TryAddInbox(new Cmd(CmdKind.Snapshot, default, "", 0, 0, done))) done.TrySetException(new InvalidOperationException("the inbox is full"));
        return done.Task;
    }

    /// <summary>True while an engine runs (after <see cref="Use"/>, before <see cref="Shutdown"/> or a crash).</summary>
    internal static bool Running => Volatile.Read(ref s_engine) is not null;

    /// <summary>What the scheduler counted at the end of its last pass (any thread): the inspector's `wait`.</summary>
    internal static TransferStatus Status => Volatile.Read(ref s_engine)?.Status ?? default;

    /// <summary>UI thread: a root move's swap is durable (rootId, new path). The composition root writes the setting key here
    /// (plan §8.4: "the setting key is written after it").</summary>
    internal static Action<string, string>? RootMoved { get; set; }

    /// <summary>UI thread, posted by the scheduler: the root's live path changed.</summary>
    static void ApplyRootPath(string rootId, string path)
    {
        s_rootPaths[rootId] = path;
        RootMoved?.Invoke(rootId, path);
    }

    /// <summary>UI thread: hand a group's progress to its observers (the scheduler posts it).</summary>
    internal static void NotifyProgress(string groupId, in TransferGroupProgress progress)
    {
        for (int i = 0; i < s_observers.Count; i++)
            if (string.Equals(s_observers[i].GroupId, groupId, StringComparison.Ordinal)) s_observers[i].Observer.OnProgress(in progress);
    }

    /// <summary>UI thread: an item of a group ended for good.</summary>
    internal static void NotifyEnded(TransferRequest request, in TransferEnd end)
    {
        for (int i = 0; i < s_observers.Count; i++)
            if (string.Equals(s_observers[i].GroupId, request.GroupId, StringComparison.Ordinal)) s_observers[i].Observer.OnEnded(request, in end);
    }

    sealed class Watcher(string groupId, ITransferObserver observer) : IDisposable
    {
        public readonly string GroupId = groupId;
        public readonly ITransferObserver Observer = observer;
        bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            s_observers.Remove(this);
            if (s_observed.AddOrUpdate(GroupId, 0, static (_, n) => n - 1) <= 0) s_observed.TryRemove(GroupId, out _);
            SetWatching(false);
        }
    }

    // ══ structure: events, from the scheduler ════════════════════════════════════════════════════════════════════════

    /// <summary>Scheduler thread: a new immutable picture of the rows, the totals and the issues (null: unchanged). Posts
    /// once; this allocates, and that is fine: it happens on events, not on frames.</summary>
    internal static void PublishStructure(IReadOnlyList<TransferRowFacts> rows, TransferTotals totals, IReadOnlyList<TransferIssue>? issues)
        => Post(() => ApplyStructure(rows, totals, issues));

    static void ApplyStructure(IReadOnlyList<TransferRowFacts> rows, in TransferTotals totals, IReadOnlyList<TransferIssue>? issues)
    {
        s_realRows = rows; s_realTotals = totals;
        if (issues is not null) s_realIssues = issues;
        if (Staged) return;                                          // the staged board stands; Stage(null) restores this
        Board.Rows.Value = rows;
        Board.Totals.Value = totals;
        if (issues is not null) Board.Issues.Value = issues;
        Board.Version.Value = Board.Version.Peek() + 1;
    }

    // ══ figures: 4 Hz, from the scheduler, without allocating (§11.2) ════════════════════════════════════════════════

    // Two fixed arrays swapped under a lock: the scheduler fills the front, the UI copies it out. One slot more than
    // the board's for the totals (TransferBoard.TotalSlot).
    static readonly LiveFigures[] s_front = new LiveFigures[TransferBoard.Slots + 1], s_ui = new LiveFigures[TransferBoard.Slots + 1];
    static int s_frontCount, s_tickPosted, s_watchers;
    static readonly Action s_applyTick = ApplyTick;                      // ONE delegate, cached

    /// <summary>True while a page or an observer watches the figures.</summary>
    internal static bool Watched => Volatile.Read(ref s_watchers) > 0;

    /// <summary>Scheduler thread, in Tick(): the frame of the running rows' figures (and the totals, slot
    /// <see cref="TransferBoard.TotalSlot"/>). Posts at most one apply at a time, and only while someone watches.</summary>
    internal static void PublishFigures(ReadOnlySpan<LiveFigures> frame)
    {
        int n = Math.Min(frame.Length, s_front.Length);
        lock (s_front) { frame[..n].CopyTo(s_front); s_frontCount = n; }
        if (Watched && Interlocked.Exchange(ref s_tickPosted, 1) == 0) Post(s_applyTick);
    }

    static void ApplyTick()                                             // UI thread
    {
        Volatile.Write(ref s_tickPosted, 0);
        if (Staged) return;                                             // the staged figures stand
        int n; lock (s_front) { n = s_frontCount; Array.Copy(s_front, s_ui, n); }
        for (int i = 0; i < n; i++) ApplyFigures(in s_ui[i]);
    }

    static void ApplyFigures(in LiveFigures f)
    {
        float fraction = f.Total > 0 ? (float)Math.Clamp((double)f.Done / f.Total, 0, 1) : 0f;
        if (f.Slot == TransferBoard.TotalSlot)
        {
            Board.TotalFraction.SetIfChanged(fraction);
            Board.TotalSpeedKey.Value = TransferRules.SpeedKey(f.Rate);   // a Signal<int> write of an equal value is a no-op
            Board.TotalEtaKey.Value = f.Eta;
            Board.TotalDoneKey.Value = TransferRules.BytesKey(f.Done);
            return;
        }
        if ((uint)f.Slot >= (uint)TransferBoard.Slots) return;
        LiveSlot slot = Board.Live[f.Slot];
        slot.Fraction.SetIfChanged(fraction);
        slot.SpeedKey.Value = TransferRules.SpeedKey(f.Rate);
        slot.EtaKey.Value = f.Eta;
        slot.DoneKey.Value = TransferRules.BytesKey(f.Done);
    }

    static void ResetFigures()
    {
        var zero = new LiveFigures { Done = 0, Total = 0, Rate = 0, Eta = -1 };
        for (int i = 0; i < TransferBoard.Slots; i++) { zero.Slot = i; ApplyFigures(in zero); }
        zero.Slot = TransferBoard.TotalSlot;
        ApplyFigures(in zero);
    }

    // ══ the headless inspector's door (§13.1) ════════════════════════════════════════════════════════════════════════

    /// <summary>True while the inspector's fabricated board stands: the page draws it, and every verb is inert.</summary>
    public static bool Staged { get; private set; }

    /// <summary>The inspector's `state kind=downloads`: publish <paramref name="board"/> as the board without the engine,
    /// or put the real board back (<c>null</c>; empty when the engine never ran). UI thread.</summary>
    internal static void Stage(TransferStaged? board)
    {
        Staged = board is not null;
        ResetFigures();
        Board.Rows.Value = board?.Rows ?? s_realRows;
        Board.Totals.Value = board?.Totals ?? s_realTotals;
        Board.Issues.Value = board?.Issues ?? s_realIssues;
        Board.Version.Value = Board.Version.Peek() + 1;
        if (board is null) return;
        foreach (LiveFigures f in board.Figures) ApplyFigures(in f);
    }

    // ══ state ════════════════════════════════════════════════════════════════════════════════════════════════════════

    static TransferOptions? s_options;
    /// <summary>The options of the last <see cref="Use"/>; null before it.</summary>
    internal static TransferOptions? Options => s_options;
    static Engine? s_engine;
    static int s_closed;
    static readonly ConcurrentDictionary<string, string> s_rootPaths = new(StringComparer.Ordinal);           // UI thread writes
    static readonly List<Watcher> s_observers = [];                                                            // UI thread
    static IReadOnlyList<TransferRowFacts> s_realRows = Array.Empty<TransferRowFacts>();                       // UI thread
    static TransferTotals s_realTotals;                                                                        // UI thread
    static IReadOnlyList<TransferIssue> s_realIssues = Array.Empty<TransferIssue>();                           // UI thread
}
