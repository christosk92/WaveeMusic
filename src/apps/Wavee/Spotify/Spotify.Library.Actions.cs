// ── Spotify/Spotify.Library.Actions.cs ───────────────────────────────────────────────────────────────────────────────
// the library sets behind the outbox: like, save, follow and pin (and their opposites) written down as outbox actions,
// the Spotify IActionProvider that delivers them, ResolveAsync for a lost answer, the reconnect sync, and the overlay of
// waiting actions on the library relations
//
// Role: SHELL (offline-app-behaviour-implementation.md §7.2, 7.3, 7.5, 7.6, 7.6.1, 7.7, 7.9; package O10)
//
//     heart · save · follow ─ User.Add/Remove (the edge flips, EdgePending) ─ Dispatch ─┐
//     sidebar pin ─ LibraryPinSync ─ WritePin ─────────────────────────────────────────┼─ Enqueue ─ Outbox.EnqueueAsync
//     episode save ─ Podcasts.ToggleSaved / SetSavedAsync ─────────────────────────────┤      (written down first,
//     user follow ─ FollowUser (UserFollowWrite.Apply) ────────────────────────────────┘       coalesced, then delivered)
//
//     Outbox ─ SpotifyActions.ApplyAsync ─ the SAME requests as before: Api.CollectionAdd/Remove (one per action, on the
//                                          api workers), the Your Episodes playlist batch, the profile follow
//            ─ SpotifyActions.ResolveAsync ─ set membership from the set's current state (7.6.1)
//            ─ SyncBeforeReplay ─ the set relations are read again before the rebase and the resolution (7.6 step 1)
//
//     Outbox.Version ─ Reconcile ─┬─ a waiting action's overlay on its relation: the pending bit (7.5)
//     relation.Landed ─ OnLanded ─┘  a server snapshot landed: rebase (7.6 step 2), the server facts, the overlay back
//
// THE PENDING BIT IS THE OVERLAY. An edge whose action waits keeps EdgePending (Add: shown liked; Remove: shown unliked)
// until the action leaves the outbox. Then Settle: ok when it was delivered or coalesced away (the opposite pair "like,
// unlike" leaves nothing, and Settle of the pending Remove drops the edge the like put there), not ok when it failed
// (the overlay ends, the page shows the server's truth again). Nothing is reverted because the network is down: the
// outbox waits for a steady connection (7.6).
//
// Set targets are this adapter's own spelling (`spotify:set:liked`, …): one lane per set (7.4). Rootlist, playlist and
// folder kinds are O11's (`ListActions`); until it is set they are NotSupported here.

using InfoBarSeverity = FluentGpu.Controls.InfoBarSeverity;
using Loc = FluentGpu.Localization.Loc;

namespace Wavee;

/// <summary>The library seam of the optimistic write path (User.cs §5): the Spotify library host writes it down.</summary>
public readonly partial struct User
{
    static partial void Dispatch(LibraryEdgeKind kind, bool add, int userSlot, int targetSlot, EntityId targetId, bool fresh)
        => Spotify.Library.Dispatch(kind, add, userSlot, targetSlot, targetId, fresh);
}

public static partial class Spotify
{
    public static partial class Library
    {
        // ══ 10. the sets, as outbox targets ═════════════════════════════════════════════════════════════════════════

        /// <summary>The provider id rows of a Spotify account carry ("spotify:&lt;account&gt;").</summary>
        public const string ActionProviderId = "spotify";

        /// <summary>One library set: one outbox lane (offline plan 7.4).</summary>
        internal enum LibrarySet : byte { Liked, Albums, Artists, Shows, Pins, Episodes, Users }

        const int SetCount = 7;

        static readonly string[] s_setTargets =
        [
            "spotify:set:liked", "spotify:set:albums", "spotify:set:artists", "spotify:set:shows", "spotify:set:pins",
            "spotify:set:episodes", "spotify:set:users",
        ];

        /// <summary>The outbox target of a library relation: <c>Outbox.IsPending(SetTarget(kind), uri)</c> is "does an
        /// action on this item wait" (the row's pending mark, O12).</summary>
        public static string SetTarget(LibraryEdgeKind kind) => s_setTargets[(int)SetOf(kind)];

        /// <summary>The outbox target of the saved episodes (Your Episodes).</summary>
        public static string SavedEpisodesTarget => s_setTargets[(int)LibrarySet.Episodes];

        /// <summary>The outbox target of the followed users.</summary>
        public static string FollowedUsersTarget => s_setTargets[(int)LibrarySet.Users];

        static LibrarySet SetOf(LibraryEdgeKind kind) => kind switch
        {
            LibraryEdgeKind.SavedAlbums => LibrarySet.Albums,
            LibraryEdgeKind.FollowedArtists => LibrarySet.Artists,
            LibraryEdgeKind.SavedShows => LibrarySet.Shows,
            LibraryEdgeKind.Pins => LibrarySet.Pins,
            _ => LibrarySet.Liked,
        };

        static LibraryEdgeKind EdgeKindOf(LibrarySet set) => set switch
        {
            LibrarySet.Albums => LibraryEdgeKind.SavedAlbums,
            LibrarySet.Artists => LibraryEdgeKind.FollowedArtists,
            LibrarySet.Shows => LibraryEdgeKind.SavedShows,
            LibrarySet.Pins => LibraryEdgeKind.Pins,
            _ => LibraryEdgeKind.Liked,
        };

        /// <summary>The four sets whose membership is an edge the overlay owns (pins are the sidebar store's; episodes and
        /// users have their own overlays below).</summary>
        static bool IsEdgeSet(LibrarySet set) => set <= LibrarySet.Shows;

        static bool TrySetOf(string target, out LibrarySet set)
        {
            for (int i = 0; i < SetCount; i++)
                if (string.Equals(s_setTargets[i], target, StringComparison.Ordinal)) { set = (LibrarySet)i; return true; }
            set = default;
            return false;
        }

        static string FactKey(LibrarySet set, string subject) => s_setTargets[(int)set] + "\n" + subject;

        /// <summary>O11's half of the provider: the rootlist, playlist and folder kinds. Null until set: those kinds are
        /// NotSupported here, and their writes keep their own path.</summary>
        internal static IActionProvider? ListActions { get; set; }

        /// <summary>O11's half of the reconnect sync (its list revalidation), awaited after the sets'.</summary>
        internal static Func<CancellationToken, ValueTask>? ListSyncBeforeReplay { get; set; }

        static readonly SpotifyActions s_actions = new();

        /// <summary>The account key the outbox's rows carry for a Spotify scope, or null for any other scope.</summary>
        static string? AccountKeyOf(Scope? scope)
            => scope is not null && scope.Key.Provider == "spotify" && scope.Key.Account.Length > 0
                ? ActionProviderId + ":" + scope.Key.Account
                : null;

        /// <summary>Does this scope's library write go to the outbox? The signed-in account of a Spotify scope, or any
        /// scope while the inspector's memory outbox runs (developer mode / --inspect only). Any other scope (fake, local)
        /// keeps its write local and sends nothing (D17).</summary>
        internal static bool TakesActions(Scope? scope) => Outbox.InMemory || IsAccountScope(scope);

        // ══ 11. the verbs: write it down (UI thread) ════════════════════════════════════════════════════════════════

        /// <summary>User.cs's shell seam. The edge already flipped (EdgePending); the action is written down and the
        /// overlay ends when it leaves the outbox (<see cref="Reconcile"/>). A local like stays local: settled at once.
        /// <paramref name="fresh"/>: the add put a row in that the list did not hold (<see cref="s_localOnly"/>).</summary>
        internal static void Dispatch(LibraryEdgeKind kind, bool add, int userSlot, int targetSlot, EntityId targetId, bool fresh = false)
        {
            var scope = Entities.Current;
            if (scope is null || targetSlot <= Table.None) return;
            var user = new User(userSlot);
            if (userSlot != scope.MeSlot || kind == LibraryEdgeKind.Pins || !TakesActions(scope) || !Egress.Admits(targetId))
            {
                user.Settle(kind, targetSlot, ok: true);
                return;
            }
            string uri = targetId.Text;
            s_marked[(kind, targetSlot)] = uri;
            if (add && fresh) s_localOnly.Add((kind, targetSlot));
            _ = Enqueue(SetOf(kind), add, uri);
        }

        /// <summary>The pin bridge's write: one pin or unpin of a wire uri (a row, Liked, or a folder).</summary>
        static void WritePin(string wireUri, bool pinned)
        {
            var scope = Entities.Current;
            if (wireUri.Length == 0 || !TakesActions(scope) || !Egress.Admits(wireUri.AsSpan())) return;
            _ = Enqueue(LibrarySet.Pins, pinned, wireUri);
        }

        /// <summary>A save or unsave of an episode (Your Episodes), written down. UI thread.</summary>
        internal static Task<EnqueueResult> EnqueueSavedEpisode(string episodeUri, bool saved) => Enqueue(LibrarySet.Episodes, saved, episodeUri);

        /// <summary>A follow or unfollow of a user profile, written down. UI thread.</summary>
        static Task<EnqueueResult> EnqueueFollow(string userUri, bool follow) => Enqueue(LibrarySet.Users, follow, userUri);

        /// <summary>Write one set action down (offline plan 7.2). The subject is counted as in flight until the answer is
        /// back, so a reconcile in between does not end its overlay. A refusal records nothing: the control reverts and the
        /// sentence says why (7.3).</summary>
        static Task<EnqueueResult> Enqueue(LibrarySet set, bool add, string subject)
        {
            ActionKind kind = set == LibrarySet.Pins ? (add ? ActionKind.PinAdd : ActionKind.PinRemove)
                                                     : (add ? ActionKind.LibraryAdd : ActionKind.LibraryRemove);
            string key = FactKey(set, subject);
            s_enqueuing[key] = s_enqueuing.TryGetValue(key, out int n) ? n + 1 : 1;
            Task<EnqueueResult> written = Outbox.EnqueueAsync(new ActionDraft(kind, s_setTargets[(int)set], subject, default));
            written.ContinueWith(t =>
            {
                EnqueueResult r = t.IsCompletedSuccessfully ? t.Result : new EnqueueResult(OutboxRefusal.Storage, 0);
                Post(() => Enqueued(set, subject, key, r));
            }, TaskScheduler.Default);
            return written;
        }

        static void Enqueued(LibrarySet set, string subject, string key, EnqueueResult result)
        {
            if (s_enqueuing.TryGetValue(key, out int n)) { if (n <= 1) s_enqueuing.Remove(key); else s_enqueuing[key] = n - 1; }
            if (!result.Recorded)
            {
                // Nothing was recorded: unless an earlier action on the subject still waits (its overlay stays), the
                // control goes back to what the server has.
                if (!IsWaiting(set, subject)) Revert(set, subject);
                Log.Info("library", "library action refused before it was written down (" + set + ", " + result.Refusal + ")");
                Notify.Say(Loc.Get("drag.libraryUnavailable"), InfoBarSeverity.Warning, dedupeKey: "library.unavailable");
            }
            Reconcile();
        }

        /// <summary>The overlay of one refused action ends at once (the reconcile would read "nothing waits" as delivered).</summary>
        static void Revert(LibrarySet set, string subject)
        {
            var scope = Entities.Current;
            if (scope is null) return;
            if (IsEdgeSet(set))
            {
                var kind = EdgeKindOf(set);
                if (TrySlot(scope, set, subject, intern: false, out int slot))
                {
                    if (scope.MeSlot > Table.None) SettleOverlay(kind, scope.MeSlot, slot, ok: false);
                    s_marked.Remove((kind, slot));
                }
                Entities.Publish();
            }
            else if (set == LibrarySet.Users)
            {
                foreach (var (slot, held) in s_followSnaps)
                {
                    if (!string.Equals(held.Subject, subject, StringComparison.Ordinal)) continue;
                    if (slot < scope.Users.Count) UserFollowWrite.Revert(scope.Users, slot, in held.Snap);
                    s_followSnaps.Remove(slot);
                    Entities.Publish();
                    break;
                }
            }
        }

        /// <summary>UI thread: does a Pending, Sending or Uncertain action on <paramref name="subject"/> wait in its set?</summary>
        static bool IsWaiting(LibrarySet set, string subject) => Outbox.IsPending(s_setTargets[(int)set], subject);

        // ══ 12. the overlay (offline plan 7.5), UI thread ═══════════════════════════════════════════════════════════

        /// <summary>Edges whose pending bit an action of the outbox owns: (relation, slot) → the subject uri.</summary>
        static readonly Dictionary<(LibraryEdgeKind Kind, int Slot), string> s_marked = new();
        /// <summary>Rows the outbox's adds put in that the server did not hold when they went in (a like of a track the list
        /// lacked; never a re-add over a row the list holds). The collection sync ledger counts the SERVER's rows, so a delta
        /// is judged against the live count less these (<see cref="ServerCount"/>), and one confirmed by delivery moves the
        /// ledger's count with it (<see cref="SettleOverlay"/>). Without either, every waiting or just-delivered like failed
        /// the delta's count check and forced a full walk of the whole collection (V14: "have 485, want 482", three times
        /// around one replay).</summary>
        static readonly HashSet<(LibraryEdgeKind Kind, int Slot)> s_localOnly = new();
        /// <summary>Subjects whose enqueue has not answered yet (FactKey → count).</summary>
        static readonly Dictionary<string, int> s_enqueuing = new(StringComparer.Ordinal);
        /// <summary>User follows the overlay applied: slot → the subject and the row as it was.</summary>
        static readonly Dictionary<int, (string Subject, FollowSnapshot Snap)> s_followSnaps = new();
        /// <summary>The server's membership for subjects with actions (FactKey → present, unix ms it was seen), from a
        /// network snapshot or an answered action. ResolveAsync reads it (7.6.1). UI thread only: an answer's fact is
        /// posted, and ResolveAsync reads it through Post.</summary>
        static readonly Dictionary<string, (bool Present, long AtMs)> s_server = new(StringComparer.Ordinal);
        /// <summary>Unix ms each set's server snapshot last landed from the network; read by SyncBeforeReplay off the UI thread.</summary>
        static readonly long[] s_landedAtMs = new long[SetCount];
        /// <summary>Failed rows already told about once (a toast; the Sync group lists them, O12).</summary>
        static readonly HashSet<long> s_toldFailed = new();
        static Scope? s_overlayScope;
        static readonly Action s_reconcile = Reconcile;

        /// <summary>A new scope: its relations get the Landed hook, the account its rows, and nothing of the old scope's
        /// overlay survives (its tables are gone, C7).</summary>
        static void AttachOverlay(Scope? scope)
        {
            s_overlayScope = scope;
            s_marked.Clear();
            s_localOnly.Clear();
            s_followSnaps.Clear();
            s_server.Clear();
            s_toldFailed.Clear();
            for (int i = 0; i < SetCount; i++) Volatile.Write(ref s_landedAtMs[i], 0);
            if (!Outbox.InMemory) Outbox.SetAccount(AccountKeyOf(scope));
            if (scope is null) return;
            var e = scope.Edges;
            e.Liked.Landed = static parent => OnLanded(LibrarySet.Liked, parent);
            e.SavedAlbums.Landed = static parent => OnLanded(LibrarySet.Albums, parent);
            e.FollowedArtists.Landed = static parent => OnLanded(LibrarySet.Artists, parent);
            e.SavedShows.Landed = static parent => OnLanded(LibrarySet.Shows, parent);
            e.Pins.Landed = static parent => OnLanded(LibrarySet.Pins, parent);
        }

        /// <summary>The waiting action that decides each subject: the last row per (set, subject) in id order.</summary>
        static Dictionary<string, PendingAction> LastPerSubject(PendingAction[] rows, LibrarySet? only)
        {
            var last = new Dictionary<string, PendingAction>(StringComparer.Ordinal);
            foreach (PendingAction r in rows)
            {
                if (r.Subject is null || !OutboxRules.IsSetKind(r.Kind) || !TrySetOf(r.Target, out var set)) continue;
                if (only is { } o && o != set) continue;
                last[FactKey(set, r.Subject)] = r;
            }
            return last;
        }

        /// <summary>Make every relation agree with the outbox: a waiting action's overlay on, an ended one settled
        /// (delivered or coalesced: ok; failed: reverted). Runs when the outbox publishes, after an enqueue answers and at
        /// a scope switch. Idempotent; cheap when nothing waits.</summary>
        static void Reconcile()
        {
            var scope = Entities.Current;
            if (!ReferenceEquals(scope, s_overlayScope)) AttachOverlay(scope);
            if (scope is null || scope.MeSlot <= Table.None) return;
            int me = scope.MeSlot;
            PendingAction[] rows = Outbox.Rows;
            Dictionary<string, PendingAction> last = LastPerSubject(rows, null);
            bool changed = false;

            // 1. on: every waiting action's overlay
            var episodes = new Dictionary<EntityId, bool>();
            foreach (PendingAction r in last.Values)
            {
                if (r.State == ActionState.Failed || !TrySetOf(r.Target, out var set)) continue;
                bool add = OutboxRules.IsSetAdd(r.Kind);
                if (IsEdgeSet(set)) changed |= Overlay(scope, set, r);
                else if (set == LibrarySet.Episodes)
                {
                    if (EntityId.TryParseGid(r.Subject!.AsSpan(), out var id)) episodes[id] = add;
                }
                else if (set == LibrarySet.Users) changed |= OverlayFollow(scope, r.Subject!, add);
            }
            Podcasts.SetSavedOverlay(scope, episodes);

            // 2. off: overlays whose action left the outbox
            if (s_marked.Count > 0)
            {
                var ended = new List<(LibraryEdgeKind, int)>();
                foreach (var ((kind, slot), subject) in s_marked)
                {
                    string key = FactKey(SetOf(kind), subject);
                    last.TryGetValue(key, out PendingAction? r);
                    if (r is not null && r.State != ActionState.Failed || s_enqueuing.ContainsKey(key)) continue;
                    SettleOverlay(kind, me, slot, ok: r is null);
                    ended.Add((kind, slot));
                }
                foreach (var k in ended) s_marked.Remove(k);
                changed |= ended.Count > 0;
            }
            if (s_followSnaps.Count > 0)
            {
                var ended = new List<int>();
                foreach (var (slot, held) in s_followSnaps)
                {
                    string key = FactKey(LibrarySet.Users, held.Subject);
                    last.TryGetValue(key, out PendingAction? r);
                    if (r is not null && r.State != ActionState.Failed || s_enqueuing.ContainsKey(key)) continue;
                    if (slot < scope.Users.Count)
                    {
                        if (r is null) UserFollowWrite.Confirm(scope.Users, slot, in held.Snap);
                        else UserFollowWrite.Revert(scope.Users, slot, in held.Snap);
                    }
                    ended.Add(slot);
                }
                foreach (int slot in ended) s_followSnaps.Remove(slot);
                changed |= ended.Count > 0;
            }

            // 3. a set action that failed is said once (the Sync group lists it, O12)
            foreach (PendingAction r in rows)
            {
                if (r.State != ActionState.Failed || !TrySetOf(r.Target, out _) || !s_toldFailed.Add(r.Id)) continue;
                Log.Warn("library", "library action failed (" + r.Kind + " on " + r.Target + ", " + r.Error + ")");
                Notify.Say(Loc.Get("library.writeFailed"), InfoBarSeverity.Error, dedupeKey: "library.write-failed");
            }
            if (changed) Entities.Publish();
        }

        /// <summary>One waiting action's overlay on its relation. Only a COMPLETE list takes it: an insert into a list that
        /// is still arriving in pages would shift every later page, and one into an Unknown list would make it read as a
        /// known one-row list (the relation's Landed hook overlays it when it completes). True when the table changed.</summary>
        static bool Overlay(Scope scope, LibrarySet set, PendingAction r)
        {
            int me = scope.MeSlot;
            var kind = EdgeKindOf(set);
            var relation = User.Relation(kind);
            if (relation.State(me) != EdgeState.Complete) return false;
            bool add = OutboxRules.IsSetAdd(r.Kind);
            if (!TrySlot(scope, set, r.Subject!, intern: add, out int slot)) return false;
            bool changed;
            if (add)
            {
                if (!relation.Contains(me, slot))
                {
                    relation.Insert(me, slot, new LibraryEdge(AddedAtOf(r), 0), 0, EdgePending.Add);
                    s_localOnly.Add((kind, slot));
                    changed = true;
                }
                else
                {
                    // A row with no pending bit came from the server (a landing, a delta, a delivery already confirmed).
                    if (relation.PendingOf(me, slot) == EdgePending.None) s_localOnly.Remove((kind, slot));
                    changed = relation.PendingOf(me, slot) != EdgePending.Add && relation.SetPending(me, slot, EdgePending.Add);
                }
            }
            else
            {
                if (!relation.Contains(me, slot)) return false;
                changed = relation.PendingOf(me, slot) != EdgePending.Remove && relation.SetPending(me, slot, EdgePending.Remove);
            }
            s_marked[(kind, slot)] = r.Subject!;
            return changed;
        }

        /// <summary>An overlaid row's action left the outbox: settle the row (<c>EdgeTable.Settle</c>) and keep the collection
        /// sync ledger on the server's count. A delivered add of a row only this PC held is now one more server row; a
        /// delivered remove that took a server row out is one fewer. The delta that later names the same change finds it
        /// applied (an add held, a remove of nothing) and counts nothing, so its check holds.</summary>
        static void SettleOverlay(LibraryEdgeKind kind, int me, int slot, bool ok)
        {
            var relation = User.Relation(kind);
            bool local = s_localOnly.Remove((kind, slot));
            bool had = relation.Contains(me, slot);
            if (!relation.Settle(me, slot, ok) || !ok) return;
            bool has = relation.Contains(me, slot);
            int shift = local ? (has ? 1 : 0) : (had && !has ? -1 : 0);
            if (shift != 0) ShiftLedger(kind, shift);
        }

        /// <summary>The server's count of one relation as this PC knows it: the live list less the rows only this PC holds
        /// (waiting adds, <see cref="s_localOnly"/>). A waiting remove keeps its row, and the server still holds it.</summary>
        static int ServerCount(LibraryEdgeKind kind, int me)
        {
            var relation = User.Relation(kind);
            int n = relation.Count(me);
            foreach (var (k, slot) in s_localOnly)
                if (k == kind && relation.Contains(me, slot)) n--;
            return n;
        }

        static bool IsLocalOnly(LibraryEdgeKind kind, int slot) => s_localOnly.Contains((kind, slot));

        static int AddedAtOf(PendingAction r)
        {
            long unix = r.CreatedAtUtcMs / 1000;
            return unix <= 0 ? User.AddedNow() : unix >= int.MaxValue ? int.MaxValue : (int)unix;
        }

        /// <summary>A waiting follow's overlay: the user row shows the follow (held against a profile answer that has not
        /// seen it, <see cref="UserFollowWrite"/>), the row as it was kept for the end.</summary>
        static bool OverlayFollow(Scope scope, string subject, bool follow)
        {
            UserTable users = scope.Users;
            if (!users.TryGetSlot(subject.AsSpan(), out int slot) || slot == scope.MeSlot) return false;
            if (new User(slot).IsFollowedByViewer == follow) return false;
            FollowSnapshot snap = UserFollowWrite.Apply(users, slot, follow);
            if (!s_followSnaps.ContainsKey(slot)) s_followSnaps[slot] = (subject, snap);
            return true;
        }

        /// <summary>The slot a set's subject names in its table (a pin: its target, by <see cref="PinOf"/>).</summary>
        static bool TrySlot(Scope scope, LibrarySet set, string subject, bool intern, out int slot)
        {
            slot = Table.None;
            if (set == LibrarySet.Pins) return PinOf(scope, subject, out _, out slot) && slot > Table.None;
            var id = EntityId.Parse(subject.AsSpan());
            if (Entities.TableFor(id.Kind) is not { } table) return false;
            if (intern) slot = table.Slot(id);
            else table.TryGetSlot(id, out slot);
            return slot > Table.None;
        }

        /// <summary>The server holds <paramref name="subject"/>: read off a relation that has just landed (no overlay on
        /// it yet). A pin is matched by its kind as well as its target.</summary>
        static bool ServerHas(Scope scope, LibrarySet set, string subject)
        {
            int me = scope.MeSlot;
            if (set == LibrarySet.Pins)
            {
                if (!PinOf(scope, subject, out PinKind kind, out int target)) return false;
                var pins = scope.Edges.Pins;
                ReadOnlySpan<int> targets = pins.Targets(me);
                ReadOnlySpan<LibraryEdge> payload = pins.Payload(me);
                for (int i = 0; i < targets.Length; i++)
                    if (targets[i] == target && (PinKind)payload[i].Flags == kind) return true;
                return false;
            }
            return TrySlot(scope, set, subject, intern: false, out int slot) && User.Relation(EdgeKindOf(set)).Contains(me, slot);
        }

        /// <summary>A relation's whole list (or its last page) landed, its pending bits cleared. From the network that is
        /// the server's current state: what it says is recorded for ResolveAsync, and the waiting actions it already shows
        /// are settled as satisfied (7.6 step 2; a restored copy is yesterday's and judges nothing). Then the overlay goes
        /// back on, in the same turn, so nothing draws the bare list.</summary>
        static void OnLanded(LibrarySet set, int parent)
        {
            var scope = Entities.Current;
            if (scope is null || parent != scope.MeSlot || !ReferenceEquals(scope, s_overlayScope)) return;
            if (User.Relation(EdgeKindOf(set)).State(parent) != EdgeState.Complete) return;
            bool network = !Store.LandingFromDisk;
            long now = UnixNowMs();
            if (network) Volatile.Write(ref s_landedAtMs[(int)set], now);
            PendingAction[] rows = Outbox.Rows;
            if (rows.Length == 0) return;
            var lane = new List<PendingAction>();
            string target = s_setTargets[(int)set];
            foreach (PendingAction r in rows) if (r.Subject is not null && string.Equals(r.Target, target, StringComparison.Ordinal)) lane.Add(r);
            if (lane.Count == 0) return;
            if (network)
            {
                var present = new HashSet<string>(StringComparer.Ordinal);
                foreach (PendingAction r in lane)
                {
                    bool has = ServerHas(scope, set, r.Subject!);
                    if (has) present.Add(r.Subject!);
                    s_server[FactKey(set, r.Subject!)] = (has, now);
                }
                var satisfied = new List<long>();
                OutboxRules.RebaseSet(present, lane, satisfied);
                if (satisfied.Count > 0) _ = Outbox.Satisfy(satisfied);
            }
            if (!IsEdgeSet(set)) return;
            foreach (PendingAction r in LastPerSubject([.. lane], set).Values)
                if (r.State != ActionState.Failed) Overlay(scope, set, r);
        }

        /// <summary>Your Episodes landed from the network (Podcasts.LandSaved): its membership is the server's current
        /// state for the episodes lane (ResolveAsync, SyncBeforeReplay). UI thread.</summary>
        internal static void SavedEpisodesLanded(IReadOnlySet<EntityId> saved)
        {
            long now = UnixNowMs();
            Volatile.Write(ref s_landedAtMs[(int)LibrarySet.Episodes], now);
            string target = s_setTargets[(int)LibrarySet.Episodes];
            foreach (PendingAction r in Outbox.Rows)
                if (r.Subject is not null && string.Equals(r.Target, target, StringComparison.Ordinal)
                    && EntityId.TryParseGid(r.Subject.AsSpan(), out var id))
                    s_server[FactKey(LibrarySet.Episodes, r.Subject)] = (saved.Contains(id), now);
        }

        /// <summary>The outbox published: reconcile on the next turn (tracked by the host's runtime; posts, never inline).</summary>
        static void WatchOutbox()
        {
            _ = Outbox.Version.Value;
            Post(s_reconcile);
        }

        // ══ 13. the reconnect sync (7.6 step 1) ═════════════════════════════════════════════════════════════════════

        /// <summary>Outbox.SyncBeforeReplay: before the rebase and the resolution, the sets with waiting actions are read
        /// again, and the pass waits (10 s at most) for them to land, so each lane has the server's current state. Then
        /// O11's list revalidation, when it is set. Any thread.</summary>
        static async ValueTask SyncBeforeReplayAsync(CancellationToken ct)
        {
            var wait = new bool[SetCount];
            bool any = false;
            foreach (PendingAction r in Outbox.Snapshot())
                if (r.State != ActionState.Failed && TrySetOf(r.Target, out var set) && set != LibrarySet.Users) { wait[(int)set] = true; any = true; }
            if (any)
            {
                var asked = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                Post(() => asked.TrySetResult(AskSets(wait)));
                long since = await asked.Task.WaitAsync(ct).ConfigureAwait(false);
                for (int tick = 0; since > 0 && tick < 40; tick++)
                {
                    bool landed = true;
                    for (int i = 0; i < SetCount; i++)
                        if (wait[i] && Volatile.Read(ref s_landedAtMs[i]) < since) { landed = false; break; }
                    if (landed) break;
                    await Task.Delay(250, ct).ConfigureAwait(false);
                }
            }
            if (ListSyncBeforeReplay is { } lists) await lists(ct).ConfigureAwait(false);
        }

        /// <summary>UI thread: ask the sets again. Returns the unix ms of the ask, or 0 when nothing can be asked (no account
        /// scope, a session that is not online).</summary>
        static long AskSets(bool[] wait)
        {
            var scope = Entities.Current;
            if (!IsAccountScope(scope) || !Current.IsOnline) return 0;
            long now = UnixNowMs();
            int me = scope.MeSlot;
            if (wait[(int)LibrarySet.Liked] || wait[(int)LibrarySet.Albums]) Entities.RefreshEdge(FetchEdge.Liked, me, FetchPriority.Visible);
            if (wait[(int)LibrarySet.Artists]) Entities.RefreshEdge(FetchEdge.FollowedArtists, me, FetchPriority.Visible);
            if (wait[(int)LibrarySet.Shows]) Entities.RefreshEdge(FetchEdge.SavedShows, me, FetchPriority.Visible);
            if (wait[(int)LibrarySet.Pins]) Entities.RefreshEdge(FetchEdge.Pins, me, FetchPriority.Visible);
            if (wait[(int)LibrarySet.Episodes]) _ = Podcasts.ReadSavedAsync(CancellationToken.None);
            return now;
        }

        // ══ 14. the provider adapter ════════════════════════════════════════════════════════════════════════════════

        /// <summary>A Spotify answer as an outbox outcome (offline plan 7.6's table).</summary>
        internal static ActionResult WriteOutcome(int status, int retryAfterSeconds) => status switch
        {
            >= 200 and < 300 => ActionResult.Of(ActionOutcome.Applied),
            401 => ActionResult.Of(ActionOutcome.AuthRequired),
            403 => ActionResult.Of(ActionOutcome.Forbidden, "status 403"),
            404 or 410 => ActionResult.Of(ActionOutcome.Gone, "status " + status),
            409 => ActionResult.Of(ActionOutcome.Conflict, "status 409"),
            429 or >= 500 => new ActionResult(ActionOutcome.RetryLater, null, null, Math.Max(0, retryAfterSeconds) * 1000, "status " + status),
            _ => ActionResult.Of(ActionOutcome.Invalid, "status " + status),
        };

        static ActionResult[] All(int n, ActionOutcome outcome)
        {
            var results = new ActionResult[n];
            Array.Fill(results, ActionResult.Of(outcome));
            return results;
        }

        /// <summary>The Spotify IActionProvider: the existing write code, moved behind the interface, sending exactly what
        /// it sent before. Set membership is repeat-safe (a set), so a resend of the same key cannot apply twice.</summary>
        sealed class SpotifyActions : IActionProvider
        {
            public string ProviderId => ActionProviderId;

            public ActionSupport Supports(ActionKind kind, string target)
            {
                if (TrySetOf(target, out _)) return OutboxRules.IsSetKind(kind) ? ActionSupport.Deferrable : ActionSupport.NotSupported;
                return ListActions?.Supports(kind, target) ?? ActionSupport.NotSupported;
            }

            public ValueTask<ActionResult[]> ApplyAsync(ReadOnlyMemory<PendingAction> run, CancellationToken ct)
            {
                if (run.Length == 0) return ValueTask.FromResult(Array.Empty<ActionResult>());
                PendingAction[] rows = run.ToArray();
                if (!TrySetOf(rows[0].Target, out var set))
                    return ListActions?.ApplyAsync(run, ct) ?? ValueTask.FromResult(All(rows.Length, ActionOutcome.Invalid));
                var done = new TaskCompletionSource<ActionResult[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                Post(() => StartRun(set, rows, done, ct));
                return new ValueTask<ActionResult[]>(done.Task);
            }

            public async ValueTask<ResolveResult[]> ResolveAsync(ReadOnlyMemory<PendingAction> uncertain, CancellationToken ct)
            {
                if (uncertain.Length == 0) return [];
                PendingAction[] rows = uncertain.ToArray();
                if (!TrySetOf(rows[0].Target, out var set))
                {
                    if (ListActions is { } lists) return await lists.ResolveAsync(uncertain, ct).ConfigureAwait(false);
                    var none = new ResolveResult[rows.Length];
                    Array.Fill(none, new ResolveResult(Resolved.Ambiguous, null, null));
                    return none;
                }
                var done = new TaskCompletionSource<ResolveResult[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                Post(() => done.TrySetResult(ResolveOnUi(set, rows)));
                return await done.Task.WaitAsync(ct).ConfigureAwait(false);
            }
        }

        /// <summary>7.6.1 for set membership: the set's current state answers it. Present is Applied for an add, absent is
        /// Applied for a remove; a state seen before the lost send cannot tell, and then the answer is NotApplied, which is
        /// safe for a set: the resend of the same membership cannot apply twice. Never ambiguous. UI thread.</summary>
        static ResolveResult[] ResolveOnUi(LibrarySet set, PendingAction[] rows)
        {
            var results = new ResolveResult[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                PendingAction r = rows[i];
                bool applied = r.Subject is not null && s_server.TryGetValue(FactKey(set, r.Subject), out var fact)
                               && fact.AtMs >= r.SentAtUtcMs && fact.Present == OutboxRules.IsSetAdd(r.Kind);
                results[i] = new ResolveResult(applied ? Resolved.Applied : Resolved.NotApplied, null, null);
            }
            return results;
        }

        /// <summary>UI thread: the run is the live account's and the session can send; then it goes to the api workers.</summary>
        static void StartRun(LibrarySet set, PendingAction[] run, TaskCompletionSource<ActionResult[]> done, CancellationToken ct)
        {
            var scope = Entities.Current;
            if (Outbox.InMemory || !IsAccountScope(scope) || !string.Equals(AccountKeyOf(scope), run[0].Account, StringComparison.Ordinal))
            {
                done.TrySetResult(All(run.Length, ActionOutcome.AuthRequired));   // another account is signed in: its rows wait for it
                return;
            }
            if (!Current.IsOnline)
            {
                done.TrySetResult(All(run.Length, ActionOutcome.Unreachable));    // nothing left
                return;
            }
            string username = scope.Key.Account;
            var net = Net;
            bool queued = net.Run(() =>
            {
                try { done.TrySetResult(SendRun(net, scope, username, set, run, ct)); }
                catch (Exception ex) { done.TrySetException(ex); }
            });
            if (!queued) done.TrySetResult(All(run.Length, ActionOutcome.Unreachable));
        }

        /// <summary>API THREAD. One request per action, as before (<see cref="Transport.CollectionAdd"/> /
        /// <see cref="Transport.CollectionRemove"/>; a follow through <see cref="Transport.FollowUsers"/>), or the episodes'
        /// one playlist batch. No answer (status 0) stops the run there: that action and the rest are answered by nothing,
        /// so the outbox makes them Uncertain and resolves them (7.6.1).</summary>
        static ActionResult[] SendRun(Transport net, Scope scope, string username, LibrarySet set, PendingAction[] run, CancellationToken ct)
        {
            bool add = OutboxRules.IsSetAdd(run[0].Kind);
            if (set == LibrarySet.Episodes)
            {
                var uris = new string[run.Length];
                for (int i = 0; i < run.Length; i++) uris[i] = run[i].Subject ?? "";
                ActionResult[] episodes = Podcasts.ApplySavedRun(scope, uris, add, ct);
                for (int i = 0; i < episodes.Length; i++) Answered(scope, set, run[i].Subject, add, episodes[i].Outcome);
                return episodes;
            }
            var results = new List<ActionResult>(run.Length);
            LibraryEdgeKind kind = EdgeKindOf(set);
            foreach (PendingAction a in run)
            {
                if (ct.IsCancellationRequested) break;
                string uri = a.Subject ?? "";
                ActionResult result;
                if (set == LibrarySet.Users)
                {
                    Api.Result r = net.FollowUsers(Api.UsernameOf(uri), add);
                    if (r.Status == 0) break;
                    result = r.Ok && Api.ProfileFollowAnswer.WriteSucceeded(r.Body, add) ? ActionResult.Of(ActionOutcome.Applied)
                           : r.Ok ? ActionResult.Of(ActionOutcome.Invalid, "follow not applied")
                           : WriteOutcome(r.Status, r.RetryAfterSeconds);
                }
                else
                {
                    Api.Result r = add ? net.CollectionAdd(username, kind, uri) : net.CollectionRemove(username, kind, uri);
                    if (r.Status == 0) { if (set == LibrarySet.Pins) Post(() => NotePinWrite(uri, inFlight: false)); break; }
                    result = WriteOutcome(r.Status, r.RetryAfterSeconds);
                }
                results.Add(result);
                Answered(scope, set, uri, add, result.Outcome);
            }
            return [.. results];
        }

        /// <summary>API THREAD: what an answer means on the UI thread, posted. Applied: the server now holds the action's
        /// state (a fact for ResolveAsync), a pin is mirrored into the Pins edge, a saved prerelease is scheduled. A pin
        /// answered either way starts its sweep grace (<see cref="PinWriteMarks"/>).</summary>
        static void Answered(Scope scope, LibrarySet set, string? subject, bool add, ActionOutcome outcome)
        {
            if (subject is null) return;
            bool applied = outcome is ActionOutcome.Applied or ActionOutcome.AlreadyApplied;
            Post(() =>
            {
                if (set == LibrarySet.Pins) NotePinWrite(subject, inFlight: false);
                if (!applied || !ReferenceEquals(scope, Entities.Current)) return;   // C7: the scope moved on
                s_server[FactKey(set, subject)] = (add, UnixNowMs());
                if (set == LibrarySet.Pins) { MirrorPin(scope, subject, add); Entities.Publish(); }
                else if (set == LibrarySet.Albums && scope.Albums.TryGetSlot(EntityId.Parse(subject.AsSpan()), out int album)
                         && new Album(album).IsPreRelease)
                {
                    var link = LibraryDrops.LinkOf(new Album(album), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                    Notify.ReleaseDrops.OnSavedChanged(in link, add);
                }
            });
        }
    }
}
