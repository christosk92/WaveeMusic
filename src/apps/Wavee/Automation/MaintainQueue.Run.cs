using System.Text.Json.Nodes;
using FluentGpu.Signals;

namespace Wavee;

internal static partial class MaintainQueue
{
    internal sealed class Run : IDisposable
    {
        readonly Spec _spec;
        readonly Binding _binding;
        readonly Func<bool> _canAppend;
        readonly Action<Status> _changed;
        readonly CancellationTokenSource _lifetime = new();
        readonly HashSet<ulong> _managed = [];
        readonly HashSet<long> _recent = [];
        readonly Queue<(long Id, long Chosen)> _recentOrder = new();
        readonly ulong[] _witness = new ulong[16];

        ReactiveRuntime? _runtime;
        Effect? _watch;
        Observation? _observed;
        Candidate[] _pool = [];
        int _poolVersion = -1;
        int _witnessCount;
        int _remaining;
        int _generation;
        long _started;
        bool _activated, _watchPosted, _posted, _working, _dirty, _writing, _disposed, _handoff;
        string? _pause;
        string? _end;

        readonly record struct Observation(Binding Binding, Playback.Owner Owner, Playback.Phase Phase,
            EdgeState QueueState, uint TrackFacts, uint EpisodeFacts, bool MailboxBlocked, bool MorePages);

        readonly record struct Proposal(Binding Binding, int Generation, Candidate[] Pool, Candidate[] Selected,
            long UpcomingMs, bool Scanning);

        internal Run(Spec spec, Binding binding, Func<bool> canAppend, Action<Status> changed)
        {
            _spec = spec;
            _binding = binding;
            _canAppend = canAppend;
            _changed = changed;
            _started = binding.Started;
            Current = new("active", null, null, 0, 0, 0, 0, null);
        }

        internal Status Current { get; private set; }
        internal bool IsTerminal => _disposed || _end is not null;

        /// <summary>Arm the worker only after the manager durably commits approval and the rule's initial state.</summary>
        internal void Activate()
        {
            if (_disposed || _activated) return;
            _activated = true;
            Playback.FlushForHostRead();
            var current = Playback.Snap();
            if (!LocalSession(in current) || _binding != CurrentBinding(in current))
                ObserveEnd("approval_target_changed");
            if (IsTerminal)
            {
                Reconcile();
                return;
            }
            HostGrants.Changed += GrantsChanged;
            _runtime = new ReactiveRuntime { FrameRequested = RequestWatchFlush };
            _watch = new Effect(_runtime, () =>
            {
                _ = Entities.ScopeEpoch.Value;
                _ = LocalLibrary.Epoch.Value;
                _ = Spotify.Status.Value;
                if (Entities.Current is { } scope)
                {
                    _ = scope.Edges.Queue.Changed.Value;
                    _ = scope.Tracks.Changed.Value;
                    _ = scope.Episodes.Changed.Value;
                }
                Playback.State playback = Playback.Snap();
                ObserveCommit(in playback);
            });
            Reconcile();
        }

        void RequestWatchFlush()
        {
            if (_watchPosted || _disposed) return;
            _watchPosted = true;
            Playback.ToUi(() =>
            {
                _watchPosted = false;
                _runtime?.Flush();
            });
        }

        void GrantsChanged()
        {
            if (!_canAppend()) ObservePause("permission_revoked");
        }

        internal void Pause()
        {
            if (IsTerminal) return;
            ObservePause("requested_pause");
            SetStatus("suspended", _pause, Current.UpcomingMs);
        }

        internal JsonObject? Resume()
        {
            if (IsTerminal) return Error("SESSION_EXPIRED", "This listening session has ended.");
            Playback.FlushForHostRead();
            var playback = Playback.Snap();
            ObserveCommit(in playback);
            if (IsTerminal) return Error("SESSION_EXPIRED", "This listening session has ended.");
            if (!LocalSession(in playback) || _handoff || playback.Context != _binding.Context)
                return Error(playback.Owner == Playback.Owner.Foreign ? "FOREIGN_OWNER" : "NOT_AVAILABLE",
                    "Bring the bound listening session back to this device before resuming.");
            if (!_canAppend()) return Error("PERMISSION_DENIED", "The initiating client no longer has the local search and queue grants.");
            _pause = null;
            _generation++;
            Reconcile();
            return null;
        }

        internal void ObserveRemoved(ulong entry)
        {
            if (_managed.Remove(entry)) ObservePause("managed_entry_removed");
        }

        internal void ObservePause(string reason)
        {
            if (IsTerminal || _pause == reason) return;
            _pause = reason;
            _generation++;
            _remaining = 0;
            Reconcile();
        }

        internal void ObserveEnd(string reason)
        {
            if (IsTerminal) return;
            _end = reason;
            _generation++;
            _remaining = 0;
            Reconcile();
        }

        internal void ObserveHandoff()
        {
            if (IsTerminal) return;
            _handoff = true;
            ObservePause("ownership_handoff");
        }

        internal void ObserveCommit(in Playback.State playback, bool schedule = true)
        {
            if (_disposed || !_activated) return;
            if (Account.Current() != _binding.Account)
            {
                ObserveEnd("account_changed");
                return;
            }
            if (Entities.Current is not { } scope) return;

            if (_handoff && playback.Owner == Playback.Owner.Us)
            {
                if (!SameQueue(in playback)) ObserveEnd("queue_replaced");
                else
                {
                    _handoff = false;
                    _started = playback.StartedPlayingAtMs;
                }
            }
            else if (!_handoff && (!LocalSession(in playback) || playback.StartedPlayingAtMs != _started))
                ObserveEnd("session_released");
            else if (_handoff && playback.Owner == Playback.Owner.Nobody && playback.Own.Cause == Playback.NobodyCause.FromForeign)
                ObserveEnd("session_released");

            if (IsTerminal) return;
            if (playback.Owner == Playback.Owner.Us && playback.Context != _binding.Context)
            {
                ObserveEnd("queue_replaced");
                return;
            }

            bool waitingForMetadata = Current.State == "waiting_for_queue";
            var next = new Observation(CurrentBinding(in playback), playback.Owner, playback.Phase, Queue.State,
                waitingForMetadata ? scope.Tracks.Changed.Peek() : 0u,
                waitingForMetadata ? scope.Episodes.Changed.Peek() : 0u,
                Playback.LocalCommandBlocked, playback.MorePages || playback.AutoplayPages);
            if (_observed == next) return;

            bool queueMoved = _observed is not { } old || old.Binding.QueueVersion != next.Binding.QueueVersion
                || old.Binding.Cursor != next.Binding.Cursor || old.Binding.Ownership != next.Binding.Ownership;
            _observed = next;
            if (queueMoved && !_handoff && playback.Owner == Playback.Owner.Us)
            {
                TrackManagedRows(in playback);
                CaptureWitness(in playback);
            }
            if (schedule && !_writing) Reconcile();
        }

        void CaptureWitness(in Playback.State playback)
        {
            _witnessCount = 0;
            var rows = Queue.Rows;
            int divider = Queue.Divider(rows, playback.Cursor.Index);
            if ((uint)divider < (uint)rows.Length && rows[divider].ItemId != 0)
                _witness[_witnessCount++] = rows[divider].ItemId;
            for (int index = Math.Max(0, divider + 1); index < rows.Length && _witnessCount < _witness.Length; index++)
            {
                if (rows[index].ItemId != 0 && Queue.IsUpcoming(rows, divider, index))
                    _witness[_witnessCount++] = rows[index].ItemId;
            }
        }

        bool SameQueue(in Playback.State playback)
        {
            if (playback.Context != _binding.Context || !LocalSession(in playback) || _witnessCount == 0) return false;
            int divider = Queue.Divider(Queue.Rows, playback.Cursor.Index);
            // If there were any upcoming entries, a common context alone or the previously playing row does not
            // demonstrate continuity. A surviving upcoming UID is required.
            int first = _witnessCount > 1 ? 1 : 0;
            for (int i = first; i < _witnessCount; i++)
                if (Queue.IndexOfItem(_witness[i]) is int index and >= 0 && index >= divider) return true;
            return false;
        }

        void TrackManagedRows(in Playback.State playback)
        {
            if (_managed.Count == 0) return;
            int divider = Queue.Divider(Queue.Rows, playback.Cursor.Index);
            foreach (ulong entry in _managed.ToArray())
            {
                int index = Queue.IndexOfItem(entry);
                if (index >= 0 && index > divider) continue;
                _managed.Remove(entry);
                if (index < 0 && !_writing)
                    ObservePause("unverified_queue_edit");
            }
        }

        internal void Reconcile()
        {
            if (_disposed || !_activated) return;
            if (_working) { _dirty = true; return; }
            if (_posted) return;
            _posted = true;
            var token = _lifetime.Token;
            _ = Task.Run(() => DispatchAsync(token));
        }

        async Task DispatchAsync(CancellationToken token)
        {
            try { await HostRuntime.OnWriterAsync<bool>(() => EvaluateAsync(token), token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Log.Warn("automation", "Maintain queue could not reconcile.", ex);
                try
                {
                    await HostRuntime.OnWriterAsync(() =>
                    {
                        if (!_disposed) { _posted = false; _working = false; SetStatus("suspended", "reconcile_failed", null); _pause = "reconcile_failed"; }
                        return true;
                    }, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (InvalidOperationException) { }
            }
        }

        async ValueTask<bool> EvaluateAsync(CancellationToken token)
        {
            _posted = false;
            if (_disposed) return false;
            if (_working) { _dirty = true; return false; }
            if (_end is { } end)
            {
                SetStatus("expired", end, null);
                Dispose();
                return false;
            }
            if (_pause is { } pause)
            {
                SetStatus("suspended", pause, Current.UpcomingMs);
                return false;
            }
            if (!_canAppend())
            {
                ObservePause("permission_revoked");
                return false;
            }

            Playback.State playback = Playback.Snap();
            ObserveCommit(in playback, schedule: false);
            if (IsTerminal || _pause is not null) return false;
            if (Playback.LocalCommandBlocked || playback.Owner != Playback.Owner.Us)
            {
                SetStatus("waiting_for_queue", "ownership_settling", null);
                return false;
            }

            QueueSample queue = ReadQueue(in playback);
            if (!queue.Known)
            {
                SetStatus("waiting_for_queue", "upcoming_duration_unknown", null);
                return false;
            }
            if (queue.DurationMs >= _spec.FillMs || (_remaining == 0 && queue.DurationMs >= _spec.BelowMs))
            {
                _remaining = 0;
                SetStatus("active", null, queue.DurationMs);
                return true;
            }

            int room = Queue.MaxHostUserRows - queue.UserRows;
            if (room <= 0)
            {
                _remaining = 0;
                SetStatus("pool_exhausted", "queue_limit", queue.DurationMs);
                return false;
            }
            if (_remaining == 0) _remaining = FillLimit;
            int limit = Math.Min(room, Math.Min(_remaining, BatchLimit));
            var binding = CurrentBinding(in playback);
            var existing = queue.LocalIds;
            ForgetOldChoices();
            existing.UnionWith(_recent);
            var inactiveRoots = LocalLibrary.Index.Roots()
                .Where(static root => LocalLibrary.StateOf(root.Path) is LocalRootState.Offline or LocalRootState.SignInNeeded)
                .Select(static root => root.RootId).ToHashSet();
            bool scanning = LocalLibrary.Scanning;
            long wantedMs = _spec.FillMs - queue.DurationMs;
            var pool = _poolVersion == binding.IndexVersion ? _pool : null;
            int generation = _generation;
            _working = true;
            try
            {
                Proposal proposal = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    Candidate[] inventory = pool ?? ReadIndex();
                    return new Proposal(binding, generation, inventory,
                        Select(inventory, existing, inactiveRoots, wantedMs, limit), queue.DurationMs, scanning);
                }, token).ConfigureAwait(false);
                return await HostRuntime.OnWriterAsync(() => Apply(proposal), token).ConfigureAwait(false);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    await HostRuntime.OnWriterAsync(() =>
                    {
                        _working = false;
                        if (_dirty)
                        {
                            _dirty = false;
                            Reconcile();
                        }
                        return true;
                    }, token).ConfigureAwait(false);
                }
            }
        }

        static Candidate[] Select(Candidate[] pool, HashSet<long> excluded, HashSet<int> inactiveRoots, long targetMs, int limit)
        {
            var selected = new List<Candidate>(limit);
            long plannedMs = 0;
            foreach (Candidate candidate in pool)
            {
                if (inactiveRoots.Contains(candidate.RootId) || excluded.Contains(candidate.LocalId)) continue;
                selected.Add(candidate);
                plannedMs += candidate.DurationMs;
                if (selected.Count >= limit || plannedMs >= targetMs) break;
            }
            return selected.ToArray();
        }

        bool Apply(Proposal proposal)
        {
            if (IsTerminal || _pause is not null || proposal.Generation != _generation) return false;
            _writing = true;
            try
            {
                return Playback.RunLocalCommand(() => Append(proposal));
            }
            finally { _writing = false; }
        }

        bool Append(Proposal proposal)
        {
            if (IsTerminal || _pause is not null || proposal.Generation != _generation) return false;
            if (!_canAppend())
            {
                ObservePause("permission_revoked");
                return false;
            }
            Playback.State playback = Playback.Snap();
            if (!LocalSession(in playback) || Playback.LocalCommandBlocked || _handoff)
            {
                _dirty = true;
                return false;
            }
            if (CurrentBinding(in playback) != proposal.Binding)
            {
                _dirty = true;
                return false;
            }
            QueueSample liveQueue = ReadQueue(in playback);
            if (!liveQueue.Known)
            {
                SetStatus("waiting_for_queue", "upcoming_duration_unknown", null);
                return false;
            }
            if (liveQueue.DurationMs != proposal.UpcomingMs)
            {
                _dirty = true;
                return false;
            }

            _pool = proposal.Pool;
            _poolVersion = proposal.Binding.IndexVersion;
            if (proposal.Selected.Length == 0)
            {
                _remaining = 0;
                SetStatus(proposal.Scanning ? "waiting_for_local_index" : "pool_exhausted", "no_eligible_tracks", proposal.UpcomingMs);
                return false;
            }

            Span<EntityRef> refs = stackalloc EntityRef[BatchLimit];
            Span<ulong> entries = stackalloc ulong[BatchLimit];
            Span<long> locals = stackalloc long[BatchLimit];
            Span<int> durations = stackalloc int[BatchLimit];
            int count = 0;
            bool unstaged = false;
            foreach (Candidate candidate in proposal.Selected)
            {
                if (liveQueue.LocalIds.Contains(candidate.LocalId) || !LocalLibrary.Index.TryGet(candidate.LocalId, out LocalEntry? file)
                    || file.State != LocalState.Present || !file.Playable || file.Tags.DurationMs != candidate.DurationMs
                    || LocalLibrary.RootAway(file.RootId)) continue;

                var id = EntityId.Parse(LocalLibrary.UriOf(candidate.LocalId));
                if (LocalLibrary.LocalIdOf(id) != candidate.LocalId) { unstaged = true; continue; }
                EntityRef row = Entities.Ref(id);
                if (new Track(row.Slot) is not { IsValid: true, IsPlayable: true }) continue;
                refs[count] = row;
                locals[count] = candidate.LocalId;
                durations[count++] = candidate.DurationMs;
            }

            if (count == 0)
            {
                _remaining = 0;
                SetStatus(unstaged ? "waiting_for_local_index" : "pool_exhausted",
                    unstaged ? "index_rows_committing" : "no_eligible_tracks", proposal.UpcomingMs);
                return false;
            }

            int added = Queue.AppendMaintained(refs[..count], playback.Cursor, entries);
            long addedMs = 0;
            for (int i = 0; i < added; i++)
            {
                _managed.Add(entries[i]);
                RememberChoice(locals[i]);
                addedMs += durations[i];
            }
            if (added == 0) return false;
            Shell.QueueVerbs.Changed();
            _remaining -= added;
            long afterMs = proposal.UpcomingMs + addedMs;
            bool continueFill = _remaining > 0 && !unstaged && added == BatchLimit && afterMs < _spec.FillMs;
            if (continueFill) _dirty = true;

            string state = "active";
            string? reason = null;
            if (unstaged && afterMs < _spec.FillMs)
            {
                state = "waiting_for_local_index";
                reason = "index_rows_committing";
            }
            else if (!continueFill && afterMs < _spec.FillMs)
            {
                state = "pool_exhausted";
                reason = _remaining == 0 ? "append_limit" : "insufficient_eligible_duration";
            }
            if (!continueFill) _remaining = 0;
            Publish(new(state, reason, afterMs, added, addedMs,
                Current.TotalAddedCount + added, Current.TotalAddedMs + addedMs, UtcNow()));
            Log.Info("automation", "maintain_queue added=" + added + " durationMs=" + addedMs + " upcomingMs=" + afterMs);
            return true;
        }

        void RememberChoice(long localId)
        {
            if (!_recent.Add(localId)) return;
            _recentOrder.Enqueue((localId, Environment.TickCount64));
            if (_recentOrder.Count > RecentLimit) _recent.Remove(_recentOrder.Dequeue().Id);
        }

        void ForgetOldChoices()
        {
            long cutoff = Environment.TickCount64 - RecentChoiceMs;
            while (_recentOrder.TryPeek(out var first) && first.Chosen < cutoff)
                _recent.Remove(_recentOrder.Dequeue().Id);
        }

        void SetStatus(string state, string? reason, long? upcomingMs)
            => Publish(Current with { State = state, Reason = reason, UpcomingMs = upcomingMs });

        void Publish(Status status)
        {
            if (status == Current) return;
            Current = status;
            _changed(status);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (ReferenceEquals(s_run, this)) s_run = null;
            HostGrants.Changed -= GrantsChanged;
            _watch?.Dispose();
            _watch = null;
            _runtime = null;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _managed.Clear();
            _recent.Clear();
            _recentOrder.Clear();
            _pool = [];
        }
    }
}
