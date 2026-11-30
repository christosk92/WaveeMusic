// ── Playback/Playback.Host.Remote.cs ─────────────────────────────────────────────────────────────────────────────────
// The Connect intake: the mailbox and the host's own Connect intakes (a play / transfer body, a controller's set_queue /
// update_context body) taken in ARRIVAL order, the hold an inbound context resolve puts on the mailbox, and a controller's
// rows applied behind the deck
//
// Role: SHELL
// Owner: G
// Wave: gap batch B3c (+ R4-1: a newer load supersedes one still resolving; update_context reshuffles)
// Budget: 300 lines
// Spec: gap register G-071 (the inbound load), G-074 (set_queue / update_context), G-075 (uids), G-036 (closed sessions),
//       G-244, G-245
//
// A NAMED PARTIAL OF `Playback.Host.cs`, declared when `Playback.Host.Context.cs` would have passed 30 % over its budget.
// The same SHELL rules: dealer-thread entry points only take the gate and wake; everything else is the UI thread's drain;
// every decision is a pure rule in `Playback.Transitions.cs` (`IntakeQueue`, `HoldsMailbox`, `SpliceQueue`, `UidBook`).
//
// ONE DEALER THREAD FILLS TWO STRUCTURES, AND THE REDUCER MUST SEE ONE ORDER:
//
//   dealer   play ─▶ RemoteLoadArrived ─▶ s_intakes (ahead = mailbox items already waiting)
//            pause ─▶ Connect mailbox
//   drain    1. a resolved context start (`StartResolved`) — its Play steps inline, and it releases the hold
//            2. an inbound context resolve in flight (≤ InboundHoldMs)? stop: everything that came after the load waits —
//               unless a NEWER play / transfer is waiting: the resolving one is superseded (G-244) and the drain goes on
//            3. the oldest intake, once no mailbox item is ahead of it ─▶ RunLoad / RunQueue
//            4. else the next mailbox item ─▶ FoldItem, and every waiting intake is one item closer
//
// So a phone's "play, then pause" pauses the play instead of pausing the old deck and leaving the play playing.

using System.Buffers;
using System.Text;

using ClusterBuffer = Wavee.Spotify.Decode.ClusterBuffer;
using ClusterTrack = Wavee.Spotify.Decode.ClusterTrack;
using RemoteCmd = Wavee.Spotify.Decode.RemoteCmd;
using RemoteLoad = Wavee.Spotify.Decode.RemoteLoad;
using RemoteQueue = Wavee.Spotify.Decode.RemoteQueue;

namespace Wavee;

public static partial class Playback
{
    // ── 1. the dealer-thread entry points ──────────────────────────────────────────────────────────────────────────

    static readonly IntakeQueue s_intakes = new(static buffer => ClusterBuffer.Return(buffer));
    static long s_holdSeq, s_holdUntilMs;

    /// <summary>DEALER THREAD. The Connect glue acked a <c>play</c> / <c>transfer</c> REQUEST and decoded its body with
    /// <c>Decode.ConnectLoad</c> into <paramref name="buffer"/>; this takes ownership of the buffer. A newer load still
    /// waiting supersedes an older one (its buffer goes back). The drain folds the command's claim and then starts what
    /// the body asks for, in arrival order with the mailbox — so the glue enqueues NO command item for these two verbs.</summary>
    public static void RemoteLoadArrived(in Spotify.Decode.RemoteCommand command, in RemoteLoad load, ClusterBuffer buffer,
        uint sessionEpoch)
        => Arrive(new Intake { Kind = IntakeKind.Load, Command = command, Load = load, Buffer = buffer, Epoch = sessionEpoch });

    /// <summary>DEALER THREAD. The Connect glue acked a <c>set_queue</c> / <c>update_context</c> REQUEST and decoded its body
    /// with <c>Decode.ConnectQueue</c> into <paramref name="buffer"/>; this takes ownership of the buffer. The drain folds
    /// the command (set_queue's claim, the PUT's attribution) and applies the rows behind the deck, in arrival order with
    /// the mailbox — so the glue enqueues NO command item for these two verbs either (G-074).</summary>
    public static void RemoteQueueArrived(in Spotify.Decode.RemoteCommand command, in RemoteQueue queue, ClusterBuffer buffer,
        uint sessionEpoch)
        => Arrive(new Intake { Kind = IntakeKind.Queue, Command = command, Rows = queue, Buffer = buffer, Epoch = sessionEpoch });

    static void Arrive(in Intake intake)
    {
        bool wake;
        lock (s_gate)
        {
            // Under the gate no drain dequeue is in flight, so `Pending` is exactly the mailbox items that came first.
            s_intakes.Arrive(in intake, Spotify.Connect.Pending);
            wake = !s_wakeQueued;
            s_wakeQueued = true;
        }
        if (wake) ToUi(s_drain);
    }

    /// <summary>How many Connect intakes (play / transfer / queue bodies) wait for a drain — the diagnostics row, and the
    /// dealer glue's test (G-250): a body the glue handed over is taken by the next drain, never left behind.</summary>
    public static int PendingIntakes { get { lock (s_gate) return s_intakes.Count; } }

    // ── 2. the drain's first phase (UI thread) ─────────────────────────────────────────────────────────────────────

    /// <summary>Drain `Spotify.Connect`'s bounded mailbox and the host's intakes in ARRIVAL order (see the file header).
    /// Decode results become inputs here and nowhere else.</summary>
    static void DrainConnect(long now)
    {
        FoldFakePush(now);                                 // `--fake`'s Connect stand-in answers a transfer as a push would (FakeConnect)
        FoldInspectClusters(now);                          // the inspector's `dj do=cluster` (FakeConnect)
        if (!GuardedResolution) StartResolved(now);
        while (true)
        {
            bool loadWaiting;
            lock (s_gate) loadWaiting = s_intakes.HasLoad;
            if (SupersedesHold(s_holdSeq, s_contextSeq, now, s_holdUntilMs, loadWaiting))
            {
                // G-244: the resolving load's start will find the sequence moved on and drop; the items that came between
                // the two loads fold now, in arrival order, and then the newer load runs.
                ++s_contextSeq;
                s_holdSeq = 0;
                Log.Info("playback", "inbound load superseded by a newer one while its context resolved");
            }
            if (HoldsMailbox(s_holdSeq, s_contextSeq, now, s_holdUntilMs)) return;
            Spotify.Connect.Item item = default;
            Intake intake;
            bool hasItem = false, hasIntake;
            lock (s_gate)
            {
                hasIntake = s_intakes.TryTake(mailboxEmpty: false, out intake);
                if (!hasIntake)
                {
                    hasItem = Spotify.Connect.TryDequeue(out item);
                    if (hasItem) s_intakes.Taken();
                    else hasIntake = s_intakes.TryTake(mailboxEmpty: true, out intake);
                }
            }
            if (hasIntake)
            {
                RunIntake(in intake, now);
                if (intake.Epoch == Spotify.Current.Epoch && intake.Command.Ok)
                    PublishCommandOutcome(in intake.Command);
            }
            else if (hasItem)
            {
                FoldItem(in item, now);
                if (item.Epoch == Spotify.Current.Epoch && item.Kind == Spotify.Connect.ItemKind.RemoteCommand && item.Command.Ok)
                    PublishCommandOutcome(in item.Command);
                // Bug I: a mirrored cluster can leave a real current row next to a queue nobody ever `Replace`d.
                if (item.Kind == Spotify.Connect.ItemKind.Cluster) SeedQueueFromCluster();
            }
            else
            {
                if (GuardedResolution) StartResolved(now);
                return;
            }
        }
    }

    static void PublishCommandOutcome(in Spotify.Decode.RemoteCommand command)
    {
        Log.Info("connect", "cmd endpoint=" + command.Kind + " outcome=published phase=" + s_state.Phase
            + " fault=" + s_state.Error + " messageId=" + command.MessageId);
        Spotify.Connect.PublishCommand(SnapshotForConnect(PublishReason.PlayerStateChanged));
    }

    /// <summary>An inbound context load's resolve answered (or was refused): the mailbox behind it may move again.</summary>
    static void ReleaseHold(long seq)
    {
        if (s_holdSeq == 0 || s_holdSeq != seq) return;
        s_holdSeq = 0;
        if (!s_draining) RequestDrain();
    }

    static void RunIntake(in Intake intake, long now)
    {
        if (intake.Buffer is not { } buffer) return;
        if (intake.Epoch != Spotify.Current.Epoch) { ClusterBuffer.Return(buffer); return; }   // a closed session's (G-036)
        if (intake.Kind == IntakeKind.Load) { RunLoad(in intake.Command, in intake.Load, buffer, now); return; }
        try { RunQueue(in intake.Command, in intake.Rows, buffer, now); }
        finally { ClusterBuffer.Return(buffer); }
    }

    /// <summary>Fold the claim, then start what the load names — its embedded rows, or the context it names resolved on an
    /// api thread (holding the mailbox until it answers), or (a transfer with no context) the remote's current row alone.
    /// The buffer is this call's to return, or the resolve's.</summary>
    static void RunLoad(in Spotify.Decode.RemoteCommand command, in RemoteLoad load, ClusterBuffer buffer, long now)
    {
        // D11 (#240 §3.14): a controller's play (or transfer) of ITS Local Files names the row only by a uid that client made up for its own
        // list (report 3.5); Wavee cannot know which file was meant, and starting another song is worse than starting none. Refused whole:
        // no claim, no load, no origin captured, the deck untouched.
        if (load.Kind is RemoteCmd.Play or RemoteCmd.Transfer && !load.ContextUri.IsEmpty && Spotify.Egress.NamesLocalFiles(buffer.Utf8(load.ContextUri)))
        {
            Log.Info("playback", "remote " + (load.Kind == RemoteCmd.Play ? "play" : "transfer") + " of spotify:local-files refused (D11): its rows are another device's files");
            ClusterBuffer.Return(buffer);
            return;
        }
        if (load.Kind == RemoteCmd.Transfer) Video.WarmForClaim();   // the owner's row comes here: start the runtime now
        MixPreview.Abandon("a controller's " + load.Kind);   // #48 M5: a new load ends a preview without a restore (the load replaces it)
        StepOne(Input.Controller(in command, now));      // the claim and its is_active announce, in THIS drain
        if (load.Kind is not (RemoteCmd.Play or RemoteCmd.Transfer)) { ClusterBuffer.Return(buffer); return; }

        long seq = ++s_contextSeq;
        var cause = load.Kind == RemoteCmd.Transfer ? ClaimCause.InboundTransfer : ClaimCause.InboundPlay;
        bool embedded = load.Kind == RemoteCmd.Play && load.TrackCount > 0;
        if (embedded || load.ContextUri.IsEmpty)
        {
            try { StartContext(seq, in load, buffer, embedded ? load.TrackStart : 0, embedded ? load.TrackCount : 0, cause, now); }
            finally { ClusterBuffer.Return(buffer); }
            return;
        }
        s_holdSeq = seq;
        s_holdUntilMs = now + InboundHoldMs;
        ResolveContext(seq, Encoding.UTF8.GetString(buffer.Utf8(load.ContextUri)), load, buffer, cause);
    }

    // ── 3. a controller's rows (G-074) ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Apply a controller's rows behind the deck (<see cref="SpliceQueue"/>), never reloading what plays.
    /// <c>set_queue</c>: history and the current row stay; what follows becomes the controller's <c>next_tracks</c> — its
    /// user queue first, then the context and the autoplay tail. <c>update_context</c>: the context on the deck changed its
    /// rows; the current track and the user's still-waiting queue stay, and the rows after the current track (every row,
    /// when it is no longer in the context) follow them. An update for another context, or rows with no local deck to go
    /// behind, are ignored.</summary>
    static void RunQueue(in Spotify.Decode.RemoteCommand command, in RemoteQueue body, ClusterBuffer buffer, long now)
    {
        StepOne(Input.Controller(in command, now));      // set_queue's claim, and the PUT attributed to the sender
        if (Entities.Current is null || body.Kind is not (RemoteCmd.SetQueue or RemoteCmd.UpdateContext)) return;
        int deck = s_state.Cursor.Index;
        if (s_state.Cursor.IsNone || !FollowsQueue(in s_state, Queue.RefAt(deck)))
        {
            Log.Info("playback", "controller queue ignored: no local deck to go behind");
            return;
        }
        if (body.Kind == RemoteCmd.UpdateContext && !body.ContextUri.IsEmpty
            && !EntityId.Parse(buffer.Utf8(body.ContextUri)).Equals(s_state.Context))
        {
            Log.Info("playback", "update_context ignored: not the context on the deck");
            return;
        }
        // An update that restates the context's metadata (its sort, filter, title) WITHOUT its rows is what the official
        // client sends (1.3.10: bigone:605, bigone:729, fresh:512, fresh:533; no pages). It says nothing about the rows, so
        // the deck's run stands: splicing zero rows would keep only the user's queue and drop every context row after the
        // current track (remote-play gap analysis, found while building 5.3).
        if (body.Kind == RemoteCmd.UpdateContext && body.TrackCount == 0)
        {
            Log.Info("playback", "update_context without rows: the deck's run is kept");
            return;
        }

        // The kept history and deck, the kept user queue and the controller's rows: never more than twice the live run
        // plus what came in.
        int room = Math.Max(1, 2 * Queue.Count + (body.Kind == RemoteCmd.SetQueue ? body.NextCount : body.TrackCount));
        EntityRef[] refs = ArrayPool<EntityRef>.Shared.Rent(room);
        QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(room);
        int[] next = ArrayPool<int>.Shared.Rent(room);
        int[] packed = ArrayPool<int>.Shared.Rent(room);
        QueueEdge[] laid = ArrayPool<QueueEdge>.Shared.Rent(room);
        try
        {
            int n = 0;
            // The history and the deck the splice keeps: a controller's row may repeat a uid they carry (a repeated
            // context's next lap), and must not take their item id.
            ReadOnlySpan<QueueEdge> kept = Queue.Rows[..Math.Min(deck + 1, Queue.Rows.Length)];
            if (body.Kind == RemoteCmd.SetQueue)
            {
                ReadOnlySpan<ClusterTrack> tracks = buffer.Tracks(body.NextStart, body.NextCount);
                for (int k = 0; k < tracks.Length; k++) AddRow(buffer, in tracks[k], QueueBucket.NextUp, refs, rows, ref n, distinct: true, kept);
            }
            else
            {
                AddKeptQueue(refs, rows, ref n, room);
                ReadOnlySpan<ClusterTrack> tracks = buffer.Tracks(body.TrackStart, body.TrackCount);
                for (int k = CurrentIndexIn(buffer, tracks) + 1; k < tracks.Length; k++)
                    AddRow(buffer, in tracks[k], QueueBucket.NextUp, refs, rows, ref n, distinct: true, kept);
            }
            Queue.Pack(refs.AsSpan(0, n), next);
            int written = SpliceQueue(Queue.PackedRefs, Queue.Rows, deck, next.AsSpan(0, n), rows.AsSpan(0, n),
                packed.AsSpan(0, room), laid.AsSpan(0, room));
            if (written < 0) return;
            s_orderRefs = null;                           // a saved unshuffle order no longer describes these rows
            s_orderRows = null;
            // G-245: update_context restates the context in its own order — shuffle it again (saving THAT order for an
            // unshuffle); set_queue is already the order the controller wants played.
            if (ReshufflesAfter(body.Kind, s_state.Shuffle))
                Reorder(packed.AsSpan(0, written), laid.AsSpan(0, written), deck, shuffle: true);
            Queue.Replace(packed.AsSpan(0, written), laid.AsSpan(0, written), Math.Min(Queue.ContextStart, deck + 1));
            if (body.Kind == RemoteCmd.SetQueue) MaintainQueue.ExternalQueueReplacement();
            s_uids.Retain(Queue.Rows);
            EnsureQueueIdentities(deck);                  // a controller's body names rows by uri alone
            WatchQueue(now);                              // re-arm the next row (and announce the queue) inside this drain
            Log.Info("playback", (body.Kind == RemoteCmd.SetQueue ? "set_queue" : "update_context")
                + " applied rows=" + written + " deck=" + deck);
        }
        finally
        {
            ArrayPool<EntityRef>.Shared.Return(refs);
            ArrayPool<QueueEdge>.Shared.Return(rows);
            ArrayPool<int>.Shared.Return(next);
            ArrayPool<int>.Shared.Return(packed);
            ArrayPool<QueueEdge>.Shared.Return(laid);
        }
    }

    /// <summary>Where the row on the deck sits in a controller's context rows — its uid first, then its uri — or −1.</summary>
    static int CurrentIndexIn(ClusterBuffer buffer, ReadOnlySpan<ClusterTrack> tracks)
    {
        if (s_state.CurrentId.IsEmpty || tracks.IsEmpty || s_state.CurrentId.FormattedLength > 256) return -1;
        Span<byte> utf8 = stackalloc byte[512];                     // ASCII uris: a char is a byte, with headroom
        string uid = CurrentUid();
        TextRef uidRef = uid.Length is > 0 and <= UidBook.MaxChars ? buffer.AddText(utf8[..Encoding.UTF8.GetBytes(uid, utf8)]) : default;
        TextRef uriRef = buffer.AddText(utf8[..s_state.CurrentId.Format(utf8)]);
        return RemotePlan.StartIndex(buffer, tracks, uidRef, uriRef, -1);
    }

    // ── 4. the seed (bug I): a mirrored cluster with a real current row and no Replace ever run ───────────────────

    /// <inheritdoc cref="SeedQueueFromCluster(bool)"/>
    static void SeedQueueFromCluster() => SeedQueueFromCluster(takeover: false);

    /// <summary>A cluster item just landed and folded (<see cref="FoldCluster"/> already ran, so <c>s_state</c> and
    /// <c>s_foreign</c> are both current): if it left a real <see cref="State.HasCurrent"/> next to a queue that never
    /// saw a <c>Queue.Replace</c>, seed it — from the cluster's own prev/next tracks when the mirrored owner is
    /// Foreign and carried any, else the bare current row alone. While Foreign, <see cref="Queue.DecideMirror"/> decides
    /// first and keeps the rows the owner's (replace on a new session / queue revision / absent current row, else
    /// follow); <see cref="Queue.DecideSeed"/> decides for everything else, and a queue that already answered "what plays
    /// next" (a real Play, or an earlier seed) is never touched by it — UNLESS <paramref name="takeover"/>.
    ///
    /// <para><paramref name="takeover"/> is the reducer's <c>Effects.TakeoverSeed</c> (A4), called from
    /// <c>Playback.Host.cs</c>'s <c>Execute()</c> after a <c>DoResume</c>/<c>DoPlay</c> Step claimed a row the local
    /// session never queued — a mirrored (Foreign) row that ownership has, by the time <c>Execute()</c> runs, already
    /// folded to <see cref="Owner.Us"/>. So <paramref name="takeover"/> ALSO stands in for "was Foreign a moment
    /// ago" when reading <c>s_foreign</c> — the cache <see cref="Owner.Foreign"/> would normally gate — because
    /// nothing has cleared it since (only a FRESH cluster's own <see cref="FoldCluster"/> does that), and it
    /// overrides <see cref="Queue.DecideSeed"/>'s "never re-seed a queue that left <c>EdgeState.Unknown</c>" rule so
    /// the takeover replaces whatever unrelated rows were sitting there, even with no cluster rows cached at all
    /// (then <see cref="Queue.SeedSource.CurrentOnly"/> still un-sticks the cursor).</para></summary>
    static void SeedQueueFromCluster(bool takeover)
    {
        if (takeover) AdoptForeignOrigin();                         // the owner's context description rides our first state
        if (Entities.Current is null) return;
        bool foreign = takeover || s_state.Own.Kind == Owner.Foreign;
        bool hasClusterTracks = foreign && (s_foreign.PrevCount > 0 || s_foreign.NextCount > 0);
        // Bug (b), realtime-capture-implementation.md: a foreign session whose first fold carried no prev/next tracks
        // must still resolve the owner's context (`s_state.Context`, painted by `MirrorRemote`) instead of falling
        // straight to `SeedSource.CurrentOnly` (an empty queue, only the card).
        bool hasContext = foreign && !s_state.Context.IsEmpty;

        // While ANOTHER device owns playback the panel IS the owner's: re-derive the rows from its cluster whenever its
        // session or queue revision moved, the row it plays is not in ours, or ours were never loaded — the local
        // queue is dropped, not parked. Otherwise just re-bucket around the row now playing.
        if (!takeover && foreign)
        {
            // The owner's new track is an id until `Execute()` re-points the deck slot — one step AFTER this runs. Resolve it
            // now (the same call Execute makes, which then no-ops), or `found` is −1 and the replace has no deck to lay out.
            if (s_state.Current.IsNone && !s_state.CurrentId.IsEmpty) EnsureRow(s_state.CurrentId);
            bool deckResolved = Queue.DeckResolved(s_state.Current, s_state.CurrentId);
            ReadOnlySpan<QueueEdge> mirrorRows = Queue.Rows;
            int foundIndex = -1;
            for (int k = 0; k < mirrorRows.Length; k++)
                if (Queue.RefAt(k) == s_state.Current) { foundIndex = k; break; }
            byte foundBucket = foundIndex >= 0 ? mirrorRows[foundIndex].Bucket : (byte)0;
            Queue.MirrorDecision mirror = Queue.DecideMirror(s_state.Own.Kind, Queue.State, deckResolved, hasClusterTracks,
                s_foreign.Changed, foundIndex, foundBucket);
            if (mirror != Queue.MirrorDecision.None)
                Capture.Decision(CaptureKind.QueueSeed, Capture.AmbientUiCauseId, mirror, reason: "mirror");
            // One line per foreign cluster (the owner's pushes are edge-paced): the only evidence of WHY the panel shows
            // the rows it does — diff it against queue.panel.rows.
            Log.Info("queue", "queue.mirror decision=" + mirror + " stamp=" + (s_foreign.Changed ? "moved" : "same")
                + " found=" + foundIndex + " rows=" + mirrorRows.Length + " prev=" + s_foreign.PrevCount + " next=" + s_foreign.NextCount
                + " deck=" + (deckResolved ? "resolved" : "none") + " state=" + Queue.State + " ctx=" + s_state.Context.Text);
            if (mirror == Queue.MirrorDecision.ReplaceFromCluster)
            {
                SeedFromForeignQueue();
                CancelArmedSeedRetry();
                return;
            }
            if (mirror == Queue.MirrorDecision.FollowMirror)
            {
                QueueCursor followCursor = Queue.CursorOf(foundIndex);
                if (Queue.Follow(followCursor))
                {
                    s_state.Cursor = followCursor;
                    Capture.Point(CaptureKind.QueueMutation, Capture.AmbientUiCauseId,
                        a: "follow-mirror", n0: foundIndex, n1: foundBucket);
                    RequestDrain();
                }
                return;
            }
        }

        Queue.SeedSource source = Queue.DecideSeed(Queue.State, s_state.HasCurrent, hasClusterTracks, hasContext, takeover);
        // Our own deck's context seed is on its way (or waits for the session): a LOCAL cluster echo has nothing richer to seed from
        // (its rows are ours), and the bare row would answer "what plays next" first, so the seed would land on an answered queue and be
        // dropped. A foreign owner's rows still win (above, and the Cluster / Context branches below).
        if (!foreign && source != Queue.SeedSource.None && (s_seedInFlight != 0 || s_seedArmed))
        {
            Log.Info("queue", "queue seed from the cluster held: the deck's own context seed is " + (s_seedArmed ? "waiting for the session" : "in flight"));
            return;
        }
        Capture.Decision(CaptureKind.QueueSeed, Capture.AmbientUiCauseId, source, reason: foreign ? "foreign" : "local");
        switch (source)
        {
            case Queue.SeedSource.Cluster:
                SeedFromForeignQueue();
                CancelArmedSeedRetry();     // a boot-time seed waiting on Online (Restore) is answered by this instead
                break;
            case Queue.SeedSource.Context:
                // The same background resolve `Restore`'s own SeedSource.Context branch uses (Playback.Host.Context.cs)
                // — landed later by `LandSeedContext`, never blocking this drain. A full api queue falls back to the
                // bare current row exactly like `CurrentOnly` below.
                if (!ResolveSeedContext(++s_seedSeq, s_state.Context, s_state.CurrentId))
                {
                    SeedCurrentRow(s_state.Current);
                    s_state.Cursor = Queue.CursorOf(0);
                    RequestDrain();
                }
                CancelArmedSeedRetry();
                break;
            case Queue.SeedSource.CurrentOnly:
                SeedCurrentRow(s_state.Current);
                s_state.Cursor = Queue.CursorOf(0);      // nothing else relocates a None cursor once the queue changes
                RequestDrain();
                CancelArmedSeedRetry();     // ditto
                break;
        }
    }

    /// <summary>Build the queue from the cluster's own prev/next tracks (<see cref="s_foreign"/>, already copied out of
    /// the pooled cluster buffer by <see cref="FoldCluster"/> — safe to read here even though that buffer is long since
    /// returned). Queued rows land first (their own UserQueue bucket), then the rest as NextUp, so
    /// <see cref="Queue.IsOrdered"/> still holds. The deck's own uid is not on this wire (only its uri, resolved into
    /// <see cref="State.CurrentId"/> well before this runs), so its edge carries item id 0 — <see cref="SeedCurrentRow"/>'s
    /// own convention for a row this session did not queue itself.</summary>
    static void SeedFromForeignQueue()
    {
        EntityRef current = s_state.Current;
        int currentPacked = Queue.DeckResolved(current, s_state.CurrentId) ? Queue.Pack(current) : 0;
        if (currentPacked == 0)
        {
            // Never silent: a skipped replace leaves the last rows on screen, which is exactly what a frozen panel looks like.
            Log.Info("queue", "queue.mirror.skipped reason=deck-unresolved id=" + s_state.CurrentId.Text);
            return;
        }
        int prevN = s_foreign.PrevCount, nextN = s_foreign.NextCount, total = prevN + nextN, cap = total + 1;
        Queue.MirrorRow[] source = ArrayPool<Queue.MirrorRow>.Shared.Rent(Math.Max(1, total));
        int[] targets = ArrayPool<int>.Shared.Rent(Math.Max(1, total));
        int[] origin = ArrayPool<int>.Shared.Rent(cap);
        int[] packed = ArrayPool<int>.Shared.Rent(cap);
        QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(cap);
        int deck;
        try
        {
            for (int k = 0; k < total; k++)
                source[k] = ForeignRow(k < prevN ? k : k - prevN, next: k >= prevN, out targets[k]);
            int n = Queue.LayoutMirror(source.AsSpan(0, prevN), source.AsSpan(prevN, nextN), rows.AsSpan(0, cap), origin.AsSpan(0, cap), out deck);
            for (int i = 0; i < n; i++) packed[i] = origin[i] < 0 ? currentPacked : targets[origin[i]];

            Queue.Replace(packed.AsSpan(0, n), rows.AsSpan(0, n));
            s_uids.Retain(Queue.Rows);
        }
        finally
        {
            ArrayPool<Queue.MirrorRow>.Shared.Return(source);
            ArrayPool<int>.Shared.Return(targets);
            ArrayPool<int>.Shared.Return(origin);
            ArrayPool<int>.Shared.Return(packed);
            ArrayPool<QueueEdge>.Shared.Return(rows);
        }
        s_state.Cursor = Queue.CursorOf(deck);
        EnsureQueueIdentities(deck);                  // the owner's rows were stubs: their titles (and video facts) paint
        RequestDrain();
    }

    /// <summary>The queue as it now stands → <see cref="EnsureRestoredIdentities"/> around <paramref name="deck"/>: a foreign
    /// owner's rows (and a controller's spliced body) arrive as bare uris, and "Up next" paints titles only once their
    /// identities land. Once per queue rewrite, never per heartbeat.</summary>
    static void EnsureQueueIdentities(int deck)
    {
        int n = Queue.Rows.Length;
        if (n == 0) return;
        EntityRef[] refs = ArrayPool<EntityRef>.Shared.Rent(n);
        try
        {
            for (int i = 0; i < n; i++) refs[i] = Queue.RefAt(i);
            EnsureRestoredIdentities(refs.AsSpan(0, n), Math.Clamp(deck, 0, n - 1));
        }
        finally { ArrayPool<EntityRef>.Shared.Return(refs); }
    }

    /// <summary>One foreign-queue row as the pure layout reads it (<see cref="Queue.LayoutMirror"/>) plus the packed target
    /// it resolves to (0 = no playable identity, or one this scope cannot resolve — the layout drops it rather than
    /// queueing a hole). Provenance comes off the wire: queued, autoplay, else context. The item id is the row's own: a
    /// uid the owner repeats (every lap of a repeated context, a track both behind and ahead) is booked per occurrence
    /// (<see cref="UidBook.ItemIdOf(ReadOnlySpan{byte}, int)"/>), so no two rows share one and the panel's keys, a play or a
    /// remove each name the row they came from.</summary>
    static Queue.MirrorRow ForeignRow(int index, bool next, out int target)
    {
        target = 0;
        ReadOnlySpan<byte> uri = s_foreign.Utf8Uri(next, index);
        if (!uri.IsEmpty)
        {
            EntityId id = EntityId.Parse(uri);
            if (id.IsPlayable)
            {
                target = Queue.Pack(Entities.Ref(id));
                LocalLibrary.RuleItem(id);   // the owner's spotify:local: row: its uri's face, lit when this PC has the file
            }
        }
        ReadOnlySpan<byte> uid = s_foreign.Utf8Uid(next, index);
        ulong itemId = target == 0 || uid.IsEmpty ? 0UL : s_uids.ItemIdOf(uid, s_foreign.UidOccurrence(next, index));
        if (itemId != 0 && s_foreign.IsQueued(next, index))          // the owner's own account of who queued it travels with the row
            s_uids.NoteQueuedBy(itemId, Encoding.UTF8.GetString(s_foreign.Utf8QueuedBy(next, index)));
        return new Queue.MirrorRow(target != 0, s_foreign.IsQueued(next, index), s_foreign.IsAutoplay(next, index), itemId);
    }

    // ── 5. test seam ───────────────────────────────────────────────────────────────────────────────────────────────

    static void ResetRemoteForTests()
    {
        lock (s_gate) s_intakes.Clear();
        s_holdSeq = 0;
        s_holdUntilMs = 0;
    }
}
