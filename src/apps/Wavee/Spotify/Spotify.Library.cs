// ── Spotify/Spotify.Library.cs ────────────────────────────────────────────────────────────────────────────────────────
// the library host: the login-time sync, dealer pushes, the sidebar's library write seam, the ylpin pin bridge, and the
// pre-save drop scheduler's attach. The library-set writes (like, save, follow, pin) are outbox actions:
// Spotify.Library.Actions.cs (offline plan §7, O10)
//
// Role: SHELL
// Owner: F (L3: the list pushes, the reconnect's list revalidation, the planner's Online gate — wave D3)
// Wave: gap batch B2; D3
// Budget: 1100 lines (the per-list half lives in Spotify.Library.Lists.cs, a named partial)
// Spec: gap register G-042 (sync), G-043, G-048, G-049, G-062, G-089; decision D11 ("a Spotify library host implements
//       Sidebar.LibraryWrites and the sync; App.cs installs it; pages never call Spotify.Api directly");
//       docs/plans/wavee/cache-integrity-and-playlist-diff-implementation.md §3.3 (dealer), §3.5 (the Online gate)
//
// NOTHING HERE DECIDES. When to sync, which relation a push names, which op a gesture is, whether a pin is swept, what
// a body's bytes are — all of that is `Spotify.Encode.cs` (CORE, tested). This file feeds those rules values off the
// session and the tables, sends what they build through `Spotify.Api`, and posts the answers back (C1, C9):
//
//     Spotify.Status ─┐                         ┌─ RefreshEdge(rootlist, pins, liked, artists, shows, recents)
//     ScopeEpoch ─────┼─ WatchSession ─ Decide ─┤    (the provider walks them; the commit lands them)
//                     │                         └─ ReleaseDrops.Attach (G-089)
//     edges.Changed ──┴─ WatchEdges ─ AfterPublish ─ paging · pins → LibraryPinSync · rootlist rows · owned caps · drops
//     dealer push ─── OnDealerPush ─ Classify ─┬─ collections, rootlist: 250 ms settle ─ RefreshEdge (rootlist: by head)
//                                              └─ one playlist: DecodePush ─ post ─ ListPush.Decide ─ replay in place ·
//                                                 dirty · /diff now (Spotify.Library.Lists.cs)
//     Online ──────── the planner's gate opens (Fetch.CanSend) ─ Fetch.Pump: the held boot burst leaves as full batches
//     User.Add/Remove ─ Dispatch ─ Outbox (Spotify.Library.Actions.cs) ─ Api.CollectionAdd/Remove ─ the overlay settles
//     sidebar gesture ─ Writes = Edits.* ─ ApplyLocally + LandRootlist (optimistic) ─ Outbox ─ PlaylistActions (Spotify.Playlist.Actions.cs)
//
// WATCHING WITHOUT A COMPONENT. The session phase and the edge tables publish as engine signals, and this host is not
// in the render tree. It owns a private `ReactiveRuntime` whose two `Effect`s subscribe to those signals; the runtime's
// frame request POSTS one flush through `Spotify.Post` (the UI poster), and each effect only POSTS its work — so nothing
// runs inside a tracked computation, and nothing here runs off the UI thread except the blocking sends on the api
// workers (`Spotify.Api.Run`).
//
// WRITES ARE OPTIMISTIC, ANNOUNCED AFTER THE SERVER AGREES. A rootlist gesture lands the locally applied stream at once
// (the reply is bookkeeping only, so this IS the new tree) and toasts only on the 200; a refusal reads the rootlist back
// and says why. A library-set write (like, save, follow, pin) is written down in the outbox first and delivered when the
// connection is steady, across a restart if it must be (offline plan §7): Spotify.Library.Actions.cs.
//
// THE HELD HEAD UNDER AN OPTIMISTIC TREE (wave D3). Landing the tree FORGETS the rootlist's held revision
// (`LandRootlistTree` → `Entities.ForgetListRevision`): the tree is no longer the list that head describes, and a
// `/rootlist/diff` from it would replay our own ops over a tree that already holds them. The 200's head is held again
// only when it is provably that tree (`AdoptRootlistHead`, rule `OptimisticHead.MayAdopt`); otherwise, and after every
// refusal (`ReadRootlistBack`), the next rootlist ask is a full read. The disk keeps the pre-edit pair until then.

using InfoBarSeverity = FluentGpu.Controls.InfoBarSeverity;
using Loc = FluentGpu.Localization.Loc;
using Pl = Wavee.Protocol.Playlist;

namespace Wavee;

public static partial class Spotify
{
    /// <summary>The library host. SHELL; UI thread unless a member says otherwise. See the file header; the per-list
    /// section (dealer pushes for one list, the stamps, the reconnect's revalidation) is Spotify.Library.Lists.cs.</summary>
    public static partial class Library
    {
        // ══ 1. install ══════════════════════════════════════════════════════════════════════════════════════════════

        static bool s_installed;
        static FluentGpu.Signals.ReactiveRuntime? s_runtime;
        static FluentGpu.Signals.Effect? s_sessionWatch, s_edgeWatch, s_outboxWatch;
        static bool s_flushPosted;
        static LibraryPinSync? s_pinSync;
        static LibrarySyncMemo s_syncMemo;
        static bool s_dropsAttached;

        static readonly Action s_flush = static () => { s_flushPosted = false; s_runtime?.Flush(); };
        static readonly Func<CancellationToken, ValueTask> s_syncBeforeReplay = SyncBeforeReplayAsync;
        static readonly Action s_syncNow = SyncNow;
        static readonly Action s_pumpFetch = static () => Fetch.Pump(PumpVia.External);   // the unreachable edge's pump (fetch.send via=External)
        /// <summary>The Online transition: whatever an auth refusal or an unreachable session failed is planned again
        /// (<see cref="Fetch.Resume"/>, so a page that failed during the outage fills by itself), then the held asks leave.</summary>
        static readonly Action s_resumeFetch = static () => { Fetch.Resume(); Fetch.Pump(PumpVia.External); };
        static bool s_wasOnline, s_wasUnreachable;
        static readonly Action s_afterPublish = AfterPublish;
        static readonly Action s_flushPushes = FlushPushes;
        static readonly Action s_pumpWaiters = PumpWaiters;
        static readonly Action s_settleProgress = static () =>
        {
            if (Entities.Current is { } scope) Telemetry.SettleProgressUnreachable(scope);
        };

        /// <summary>THE sidebar's library write seam (<see cref="Sidebar.LibraryWrites"/>), every member implemented.</summary>
        public static SidebarLibraryWrites Writes { get; } = new()
        {
            MoveRootlist = Edits.MoveRootlist,
            DepositTracks = Edits.DepositTracks,
            CreatePlaylist = Edits.CreatePlaylist,
            CreatePlaylistWith = Edits.CreatePlaylistWith,
            NewFolderWith = Edits.NewFolderWith,
            RenameFolder = Edits.RenameFolder,
            DeleteFolder = Edits.DeleteFolder,
            ResolveTracks = ResolveTracks,
        };

        /// <summary>Compose the host, once, on the UI thread, AFTER <c>Entities.Boot</c>, <c>Spotify.Boot</c> and
        /// <c>Sidebar.Boot</c> (the pin store must be loaded before the bridge takes its local-change hook) and BEFORE
        /// <c>Shell.InstallUi</c> (the pane reads the seam at mount). Idempotent. No request goes out here: the sync waits for
        /// the session to reach Online — and so does the planner (<see cref="Fetch.CanSend"/>, below).</summary>
        public static void Install()
        {
            if (s_installed) return;
            s_installed = true;
            // THE PLANNER'S ONLINE GATE (plan §3.5): a Spotify bucket is HELD — never dropped, never un-asked — until the
            // session is Online, so the boot burst leaves as a few full batches instead of as unauthenticated requests to
            // the fallback spclient that 401 and retry. The Online transition pumps (WatchSession). Local files, modules
            // and the fake catalog are never held; the disk leg is never gated.
            Fetch.CanSend = static p => p != EntityProvider.Spotify || Spotify.Current.IsOnline;
            // …and while the session's own verdict is that this device cannot reach Spotify (Reconnecting, Failed), a held
            // ask is not held but FAILED (remembered for the Online transition's Resume): a page shows its offline vacancy,
            // never a skeleton for the length of an outage. The unreachable edge pumps (WatchSession), so it happens at once.
            Fetch.Unreachable = static p => p == EntityProvider.Spotify && Telemetry.ProgressUnreachable(Spotify.Current.Phase);
            Sidebar.LibraryWrites = Writes;
            s_pinSync = new LibraryPinSync(Sidebar.Pins, Sidebar.PinLatch, WritePin, IsPinWritePending, static id => "");
            s_runtime = new FluentGpu.Signals.ReactiveRuntime { FrameRequested = RequestFlush };
            s_sessionWatch = new FluentGpu.Signals.Effect(s_runtime, WatchSession);
            s_edgeWatch = new FluentGpu.Signals.Effect(s_runtime, WatchEdges);
            // The library sets' writes are outbox actions (offline plan 7.2): the provider, the reconnect sync, and the
            // overlay that follows the outbox (the account follows the scope: AttachOverlay).
            InstallActions();   // O11: Library.ListActions = the playlist/rootlist adapter, and the create hand-off (Spotify.Playlist.Actions.cs)
            Outbox.Use(s_actions);
            Outbox.SyncBeforeReplay = s_syncBeforeReplay;
            s_outboxWatch = new FluentGpu.Signals.Effect(s_runtime, WatchOutbox);
            Log.Info("library", "library host installed (sync on Online, planner held until Online, sidebar writes, pin bridge, library actions)");
        }

        /// <summary>The exit tail: stop watching, drop the timers, hand the pin store's hook back. Idempotent; UI thread.</summary>
        public static void Shutdown()
        {
            s_sessionWatch?.Dispose();
            s_edgeWatch?.Dispose();
            s_outboxWatch?.Dispose();
            s_sessionWatch = s_edgeWatch = s_outboxWatch = null;
            if (ReferenceEquals(Outbox.SyncBeforeReplay, s_syncBeforeReplay)) Outbox.SyncBeforeReplay = null;
            s_pushTimer?.Dispose();
            s_waiterTimer?.Dispose();
            s_pinSync?.Dispose();
            if (ReferenceEquals(Sidebar.LibraryWrites, Writes)) Sidebar.LibraryWrites = null;
            for (int i = 0; i < s_waiters.Count; i++) s_waiters[i].Done.TrySetResult([]);
            s_waiters.Clear();
            s_installed = false;
        }

        /// <summary>The api workers the host sends through, and the calls it makes — one place, so the network half is a
        /// value a test can replace and a reader can audit.</summary>
        public sealed class Transport
        {
            public Func<Action, bool> Run = Api.Run;
            public Func<string, LibraryEdgeKind, string, Api.Result> CollectionAdd =
                static (username, set, uri) => Api.CollectionAdd(username, set, [uri], CancellationToken.None);
            public Func<string, LibraryEdgeKind, string, Api.Result> CollectionRemove =
                static (username, set, uri) => Api.CollectionRemove(username, set, [uri], CancellationToken.None);
            public Func<string, Api.Result> Rootlist = static username => Api.Rootlist(username, CancellationToken.None);
            public Func<string, byte[], Api.Result> RootlistChanges =
                static (username, body) => Api.RootlistChanges(username, body, CancellationToken.None);
            public Func<string, byte[], Api.Result> PlaylistCreate =
                static (id, body) => Api.PlaylistCreate(id, body, CancellationToken.None);
            public Func<string, byte[], Api.Result> PlaylistChanges =
                static (id, body) => Api.PlaylistChanges(id, body, CancellationToken.None);
            public Func<string, Api.Result> Playlist = static id => Api.Playlist(id, CancellationToken.None);
            /// <summary>#48 Mix: one <c>/signals</c> POST (Spotify.Mixes) — the playlist id, the route it travels (lens header and
            /// sync-reason) and the body; the answer unwrapped. <c>--fake</c> puts its recording server here
            /// (Entities.Fake.MixServer.cs).</summary>
            public Func<string, SignalRoute, byte[], Api.Result> PlaylistSignals =
                static (id, route, body) => Api.PlaylistSignals(id, route, body, CancellationToken.None);
            /// <summary>#48 Mix M8, Smart reorder: the list read through the <c>harmonize</c> lens (Spotify.MixLists); never folded.</summary>
            public Func<string, Api.Result> PlaylistHarmonized = static id => Api.PlaylistHarmonized(id, CancellationToken.None);
            /// <summary>A list read through one of its filter chips (Wavee.ListFilters); never folded. The playlist id, then the chip id.</summary>
            public Func<string, string, Api.Result> PlaylistLens = static (id, lens) => Api.PlaylistLens(id, lens, CancellationToken.None);
            /// <summary>#48 Mix M8, Duplicate Mix: the mix-list-lens <c>duplicate</c> POST (JSON body in, <c>{"playlist_uri"}</c> out).</summary>
            public Func<byte[], Api.Result> MixDuplicate = static body => Api.MixDuplicate(body, CancellationToken.None);
            /// <summary>One user follow / unfollow (<c>Library.FollowUser</c>): the bare, unescaped username and the direction.</summary>
            public Func<string, bool, Api.Result> FollowUsers =
                static (bareId, follow) => Api.ProfileQueries.Follow(bareId, follow, CancellationToken.None);
            /// <summary>A playlist cover's first two hops: the JPEG to the image service, then the token it answered to
            /// <c>register-image</c> (<c>Spotify.PlaylistEdits.SetCover</c>).</summary>
            public Func<byte[], Api.Result> CoverUpload = static jpeg => Api.CoverUpload(jpeg, CancellationToken.None);
            public Func<string, string, Api.Result> CoverRegister =
                static (id, token) => Api.CoverRegister(id, token, CancellationToken.None);
        }

        /// <summary>The live transport.</summary>
        public static Transport Net { get; set; } = new();

        static void RequestFlush()
        {
            if (s_flushPosted) return;
            s_flushPosted = true;
            Post(s_flush);
        }

        /// <summary>The signed-in account's scope: a Spotify catalog scope whose account row resolved.</summary>
        static bool IsAccountScope([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] Scope? scope)
            => scope is not null && scope.Key.Provider == "spotify" && scope.MeSlot > Table.None && scope.Key.Account.Length > 0;

        static long UnixNowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        static void Unavailable()
            => Notify.Say(Loc.Get("drag.libraryUnavailable"), InfoBarSeverity.Warning, dedupeKey: "library.unavailable");

        static void Announce(string text)
        {
            if (FluentGpu.Input.Announcer.IsAvailable) FluentGpu.Input.Announcer.SayThrottled(text);
        }

        // ══ 2. the login-time sync (G-042) ══════════════════════════════════════════════════════════════════════════

        /// <summary>Tracked: re-runs when the phase or the scope generation moves. Posts; never works inline. The
        /// transition INTO Online also opens the planner's gate: one pump, so what <see cref="Fetch.CanSend"/> held while
        /// the session was connecting leaves now — a held bucket is not a wake deadline, and an idle window would otherwise
        /// hold it until something unrelated ticked. A reconnect the sync's 30 s guard skips still pumps. A session that
        /// cannot reach Spotify never syncs, so it settles the podcast hydrate FAILED instead
        /// (<see cref="Telemetry.ProgressUnreachable"/>: Reconnecting or Failed — an offline launch included; podcast plan §6.1).</summary>
        static void WatchSession()
        {
            var phase = Status.Value;
            uint scopeGeneration = Entities.ScopeEpoch.Value;
            bool online = phase == SessionPhase.Online;
            if (online && !s_wasOnline)
            {
                Post(s_resumeFetch);
                Outbox.AuthRestored();   // an AuthRequired answer held the outbox: the session is live again
            }
            s_wasOnline = online;
            bool unreachable = Telemetry.ProgressUnreachable(phase);
            if (unreachable && !s_wasUnreachable) Post(s_pumpFetch);   // the held asks fail now (Fetch.Unreachable), not at the next ask
            s_wasUnreachable = unreachable;
            if (unreachable) Post(s_settleProgress);
            var verdict = LibrarySyncRules.Decide(ref s_syncMemo, online, IsAccountScope(Entities.Current),
                                                  Current.Epoch, scopeGeneration, Environment.TickCount64);
            if (verdict == LibrarySyncVerdict.Sync) Post(s_syncNow);
            else if (verdict == LibrarySyncVerdict.RateLimited)
                Log.Info("library", "reconnect resync skipped: the last sync of this scope is under 30 s old");
        }

        /// <summary>Ask for the whole library again. The provider walks each relation (the rootlist and recents through
        /// their held revisions, the collection sets page by page) and the commit lands them; the edge watch does the rest.
        /// Saved albums ride the shared <c>collection</c> walk the Liked ask pays for (Api's edge walk stages both), so
        /// they are not asked twice. A SECOND sync of the same scope is a reconnect: the lists on screen and the dirty ones
        /// are revalidated, every other stamp forgotten (<see cref="RevalidateListsAfterReconnect"/>).</summary>
        static void SyncNow()
        {
            var scope = Entities.Current;
            if (!IsAccountScope(scope) || !Current.IsOnline) return;
            // FIRST: whatever a 401/403 un-asked before the session authorised (an artist's top tracks, a page's rows)
            // is planned again now that it will be answered — the pages that asked have long since mounted and nothing
            // else re-asks for them (Fetch.Resume; the seed's SeedRetryOn is the same verdict) — and it leaves at once,
            // with whatever the Online gate was holding.
            Fetch.Resume();
            Fetch.Pump();
            int me = scope.MeSlot;
            Entities.RefreshEdge(FetchEdge.Rootlist, me, FetchPriority.Visible);
            Entities.RefreshEdge(FetchEdge.Pins, me, FetchPriority.Visible);
            Entities.RefreshEdge(FetchEdge.Liked, me, FetchPriority.Visible);
            Entities.RefreshEdge(FetchEdge.FollowedArtists, me, FetchPriority.Visible);
            Entities.RefreshEdge(FetchEdge.SavedShows, me, FetchPriority.Visible);
            Entities.RefreshEdge(FetchEdge.Recents, me, FetchPriority.Prefetch);
            Entities.Ensure(new User(me), UserFields.Identity, FetchPriority.Visible);
            // #48 Mix: "Listen without Mix" choices Spotify has not taken yet (offline, refused, or the per-PC list's one-time
            // migration) go out now that the account can write (Entities/Mix.cs, MixOptOut).
            MixOptOut.OnSessionReady();
            // Podcast progress: ONE ListCurrentStates for every resume point touched in the last 180 days, folded into the
            // episode rows (podcast plan §5.8). Every sync of the scope — a reconnect catches up on what another device
            // played meanwhile, and keeps the scope's settled hydrate rather than resetting it.
            Telemetry.HydrateProgress(scope);
            SyncBans(scope);
            _ = Podcasts.ReadSavedAsync(CancellationToken.None);
            if (ReferenceEquals(scope, s_syncedScope)) RevalidateListsAfterReconnect(scope);
            s_syncedScope = scope;
            if (!s_dropsAttached)
            {
                s_dropsAttached = true;
                Notify.ReleaseDrops.Attach(ResolveDrops);          // G-089: reconciles once now, then on every saved-set change
            }
            Log.Info("library", "library sync asked: rootlist, pins, liked + albums, artists, shows, recents, podcast progress");
        }

        // ══ 3. the edge watch ═══════════════════════════════════════════════════════════════════════════════════════

        /// <summary>Tracked: every relation the host follows, read AFTER the scope generation so a switch re-subscribes to
        /// the new table set. Posts the work.</summary>
        static void WatchEdges()
        {
            _ = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            var e = scope.Edges;
            _ = e.Rootlist.Changed.Value;
            _ = e.Pins.Changed.Value;
            _ = e.Liked.Changed.Value;
            _ = e.SavedAlbums.Changed.Value;
            _ = e.FollowedArtists.Changed.Value;
            _ = e.SavedShows.Changed.Value;
            _ = e.AlbumTracks.Changed.Value;
            _ = e.PlaylistTracks.Changed.Value;
            _ = scope.Playlists.Changed.Value;
            Post(s_afterPublish);
        }

        static Scope? s_seenScope;
        static uint s_seenRootlist, s_seenPins, s_seenSavedAlbums, s_seenCapsRootlist, s_seenPlaylists;
        static readonly List<PinWire> s_pinWires = new();
        static int[] s_rowScratch = new int[64];

        static readonly FetchEdge[] s_pagedEdges =
            [FetchEdge.Liked, FetchEdge.SavedAlbums, FetchEdge.FollowedArtists, FetchEdge.SavedShows, FetchEdge.Pins];

        /// <summary>After a publication: finish a partial relation, converge the pins, keep the sidebar's rows and the
        /// owned playlists' capabilities asked, reconcile the pre-save drops, and finish any track resolve that was
        /// waiting. Each step runs only when the version it depends on moved.</summary>
        static void AfterPublish()
        {
            var scope = Entities.Current;
            if (!ReferenceEquals(scope, s_seenScope))
            {
                s_seenScope = scope;
                s_seenRootlist = s_seenPins = s_seenSavedAlbums = s_seenCapsRootlist = s_seenPlaylists = uint.MaxValue;
                // A scope switch — a sign-in, a sign-out, a market change: every freshness stamp described a list of the
                // scope that is gone (C7), and a stale "revalidated" would let a restored baseline paint unasked.
                ListStamps.ForgetAll();
                s_rootlistAskedFor = null;
                // Q1b: the sidebar's pin store follows the ACCOUNT before any pin of this scope is converged onto it (the pane's
                // own ScopeEpoch effect may run later, in another runtime). The grace marks are forgotten ONLY when the
                // account really changed: a market / locale / tier switch keeps the account, and a mark dropped there would
                // let the next converged walk sweep a pin whose ylpin write is still in flight (IsSweepable).
                if (scope is not null) Sidebar.EnsureAccount(scope.Key);
                s_pinWrites.Rebind(Sidebar.AccountKey);
                Reconcile();   // the outbox's account and the overlay follow the scope (Spotify.Library.Actions.cs)
            }
            if (s_waiters.Count > 0) PumpWaiters();
            if (!IsAccountScope(scope)) return;
            int me = scope.MeSlot;
            var e = scope.Edges;

            // A relation answered in pages stays Partial until its length reaches the total: ask the next page.
            foreach (var edge in s_pagedEdges)
            {
                if (Fetch.EdgeTableOf(scope, edge) is not { } table || table.State(me) != EdgeState.Partial) continue;
                int have = table.Count(me);
                if (have > 0 && !table.WasAsked(me, have)) Entities.EnsureEdge(edge, me, have, FetchPriority.Prefetch);
            }
            // The shared walk stages albums beside liked tracks; a liked answer that landed without them asks once.
            if (e.Liked.State(me) == EdgeState.Complete && e.SavedAlbums.State(me) == EdgeState.Unknown
                && !e.SavedAlbums.WasAsked(me, 0))
                Entities.EnsureEdge(FetchEdge.SavedAlbums, me, 0, FetchPriority.Prefetch);

            uint pins = e.Pins.Version(me);
            if (pins != s_seenPins)
            {
                s_seenPins = pins;
                if (s_pinSync is not null)
                {
                    Encode.PinWires(new User(me), s_pinWires);
                    s_pinSync.ApplyServer(s_pinWires, e.Pins.State(me) == EdgeState.Complete);
                }
            }

            uint albums = e.SavedAlbums.Version(me);
            if (albums != s_seenSavedAlbums)
            {
                s_seenSavedAlbums = albums;
                if (s_dropsAttached) Notify.ReleaseDrops.RequestReconcile();
            }

            uint rootlist = e.Rootlist.Version(me);
            if (rootlist != s_seenRootlist)
            {
                s_seenRootlist = rootlist;
                EnsureRootlistRows(scope, me);
            }

            // G-048: the owned rows' capability block, whenever the rootlist or a playlist header moved.
            uint playlists = scope.Playlists.Changed.Peek();
            if (rootlist != s_seenCapsRootlist || playlists != s_seenPlaylists)
            {
                s_seenCapsRootlist = rootlist;
                s_seenPlaylists = playlists;
                var staging = Staging.Rent();
                staging.Epoch = scope.Epoch;
                if (LibraryCaps.StageOwned(scope, staging) > 0)
                {
                    Entities.Commit(staging);
                    Entities.Publish();
                }
                Staging.Return(staging);
            }
        }

        /// <summary>The sidebar paints every rootlist row: ask their titles and covers as ONE batched metadata POST
        /// (<see cref="PlaylistFields.Row"/>), markers skipped. The planner dedupes rows already known or asked.</summary>
        static void EnsureRootlistRows(Scope scope, int me)
        {
            var targets = scope.Edges.Rootlist.Targets(me);
            if (s_rowScratch.Length < targets.Length) s_rowScratch = new int[Math.Max(targets.Length, s_rowScratch.Length * 2)];
            int n = 0;
            for (int i = 0; i < targets.Length; i++) if (targets[i] > Table.None) s_rowScratch[n++] = targets[i];
            if (n > 0) Entities.Ensure(scope.Playlists, s_rowScratch.AsSpan(0, n), (uint)PlaylistFields.Row, FetchPriority.Prefetch);
        }

        /// <summary>The release-drop scheduler's resolver (G-089): the account's saved prereleases, with their covers. A
        /// fresh list per call — the scheduler reads it after this returns.</summary>
        static IReadOnlyList<Notify.DropLink> ResolveDrops()
        {
            var scope = Entities.Current;
            var links = new List<Notify.DropLink>();
            if (IsAccountScope(scope))
                LibraryDrops.Resolve(scope, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), links, Controls.ArtUrl);
            return links;
        }

        // ══ 4. dealer pushes ════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>How long a burst of pushes for the same relations folds into one read. The dealer sends the rootlist
        /// head twice (v2 and legacy topics) and a multi-select edit elsewhere as several collection pushes. A push for ONE
        /// playlist is never settled: its ops chain, each push's parent the previous one's head.</summary>
        public const int PushSettleMs = 250;

        static int s_pendingPush;
        static System.Threading.Timer? s_pushTimer;

        /// <summary>A dealer MESSAGE: its topic and its decoded body. ANY THREAD (the dealer's). A push for ONE playlist
        /// (<see cref="LibraryPush.Playlist"/>) is decoded here — pure (<see cref="PlaylistOps.DecodePush"/>), off the UI
        /// thread — and POSTED as it is, in arrival order (<c>PlaylistPushed</c>, Spotify.Library.Lists.cs). A rootlist
        /// push leaves its head for the settle's dedupe; every library push folds into the pending set and arms the
        /// settle. The one caller is <c>Spotify.Connect.OnDealer</c>'s fall-through for frames it does not read itself.
        /// <paramref name="payload"/> is a view into the dealer thread's scratch: decoded before this returns, never kept.
        /// An empty one decodes as an unreadable push, which marks the list dirty — never applies.
        /// Returns whether the library TOOK the frame — a ban, show or saved-episodes push, a playlist push posted for the
        /// UI thread to replay or mark dirty (its verdict is the UI thread's, later), or a relation folded into the settle —
        /// so the caller can tell a handled push from a topic nobody reads (<see cref="DealerFrameDisposition"/>).</summary>
        public static bool OnDealerPush(ReadOnlySpan<byte> topic, ReadOnlySpan<byte> payload = default)
        {
            if (OnBanPush(topic)) return true;
            if (OnShowPush(topic, payload)) return true;
            if (Podcasts.OnSavedEpisodesPush(topic)) return true;
            var push = LibraryPushRules.Classify(topic);
            if (push == LibraryPush.None) return false;
            if (push == LibraryPush.Playlist)
            {
                PostPlaylistPush(System.Text.Encoding.UTF8.GetString(LibraryPushRules.PlaylistId(topic)), DecodePushBody(payload));
                return true;
            }
            if ((push & LibraryPush.Rootlist) != 0) NoteRootlistPush(payload);
            int before, after;
            do
            {
                before = Volatile.Read(ref s_pendingPush);
                after = before | (int)push;
            } while (Interlocked.CompareExchange(ref s_pendingPush, after, before) != before);
            if (before != 0) return true;                                   // a settle is already armed; this folds into it
            var timer = LazyInitializer.EnsureInitialized(ref s_pushTimer,
                static () => new System.Threading.Timer(static _ => Post(s_flushPushes), null, Timeout.Infinite, Timeout.Infinite));
            timer.Change(PushSettleMs, Timeout.Infinite);
            return true;
        }

        static void FlushPushes()
        {
            var push = (LibraryPush)Interlocked.Exchange(ref s_pendingPush, 0);
            var scope = Entities.Current;
            if (push == LibraryPush.None || !IsAccountScope(scope)) return;
            int me = scope.MeSlot;
            if ((push & LibraryPush.Rootlist) != 0) FlushRootlistPush(scope, me);
            if ((push & (LibraryPush.Liked | LibraryPush.SavedAlbums)) != 0) Entities.RefreshEdge(FetchEdge.Liked, me);
            if ((push & LibraryPush.FollowedArtists) != 0) Entities.RefreshEdge(FetchEdge.FollowedArtists, me);
            if ((push & LibraryPush.SavedShows) != 0) Entities.RefreshEdge(FetchEdge.SavedShows, me);
            if ((push & LibraryPush.Pins) != 0) Entities.RefreshEdge(FetchEdge.Pins, me);
        }

        // ══ 5. the pin writes' sweep guard ═════════════════════════════════════════════════════════════════════════
        // The writes themselves (User.Dispatch, WritePin) are outbox actions: Spotify.Library.Actions.cs.

        // ══ 5b. the delta apply (gap-fix "library delta sync", stage 2) ═════════════════════════════════════════════

        /// <summary>THE apply: posted from <see cref="Api.TryCollectionDelta"/> after a clean delta answer decodes off
        /// the network thread (<c>Spotify.Api.Library.cs</c>). UI THREAD ONLY (C1) — this is the one place stage 2's
        /// adds and removes touch a live relation, through the SAME primitives an optimistic write uses
        /// (<c>EdgeTable&lt;TEdge&gt;.Insert</c> / <c>.Remove</c>), never through the Staging/commit pipeline the full
        /// walk uses (that pipeline only knows whole-list replace, which is exactly why a delta cannot ride it).
        ///
        /// <para>THE LEDGER'S INVARIANT, enforced here and nowhere else: apply only when the live list's count still
        /// matches the baseline the delta was asked against — a local optimistic like/unlike since then is exactly the
        /// doubt that must force a fallback, never an apply on top of a moved target. After applying, the resulting
        /// count must reconcile with what the delta's own items implied, or the whole apply is worthless and is simply
        /// never persisted: the relation is asked for again, and with no ledger entry surviving, that next ask is a
        /// FULL walk — never a second delta stacked on an unverified one.</para></summary>
        internal static void ApplyCollectionDelta(LibraryEdgeKind set, string username, List<CollectionDeltaItem> items,
            LedgerEntry asked, string newSyncToken)
        {
            var scope = Entities.Current;
            if (!IsAccountScope(scope) || !string.Equals(scope.Key.Account, username, StringComparison.Ordinal)) return;
            int me = scope.MeSlot;
            var relation = User.Relation(set);

            // The baseline is the ledger's count NOW when it still holds the token this delta was asked with: a delivery
            // that settled while the ask was out moved it (SettleOverlay), and the live list moved with it.
            LedgerEntry current = LibrarySyncLedger.Decode(Store.MetaGet(Api.CollectionMetaKey(username, set)));
            int baselineCount = !current.IsEmpty && string.Equals(current.SyncToken, asked.SyncToken, StringComparison.Ordinal)
                ? current.ItemCount : asked.ItemCount;
            // Judged on the server's rows: a like waiting in the outbox is in the live list but not on the server.
            int serverBefore = ServerCount(set, me);
            if (!LibrarySyncLedger.BaselineMatches(serverBefore, new LedgerEntry(newSyncToken, baselineCount)))
            {
                // Drifted since the ask went out (an optimistic write, a concurrent full walk, a scope hiccup):
                // never guess which of the delta's items still apply — fall back to the full, authoritative walk.
                ForfeitLedger(set, username, me, "baseline", serverBefore, baselineCount);
                return;
            }

            // Counted over what THIS relation can hold, never over the raw answer: `collection` is ONE wire set for
            // two relations (liked tracks, saved albums), so a delta asked for one carries the other's items too, and
            // counting those made every such delta "fail to reconcile" (2026-09-18).
            int added = 0, removed = 0;
            foreach (var item in items)
            {
                if (!TryResolveDeltaTarget(scope, set, item.Uri, out int targetSlot, out byte flags)) continue;
                // Count only what CHANGED the list. A delta routinely names a remove for something we never held (liked and
                // unliked between two syncs, or a row the other relation of this wire set owns) and an add for something we
                // already hold (an optimistic like that landed first); `Remove` answers false and `Insert` updates in place
                // for those, so counting them made `baseline + added - removed` drift off the real count by one and the
                // whole, valid delta was thrown away for a full walk.
                // A row only this PC holds (a like waiting in the outbox) is not the server's: a remove of it is the
                // server's old news and the waiting add owns the row; an add of it is the server taking it (delivered, or
                // liked elsewhere too), so it counts as added and is the server's row from now on.
                bool localOnly = IsLocalOnly(set, targetSlot);
                if (item.Removed) { if (!localOnly && relation.Remove(me, targetSlot)) removed++; }
                else
                {
                    bool had = relation.Contains(me, targetSlot) && !localOnly;
                    if (localOnly) s_localOnly.Remove((set, targetSlot));
                    relation.Insert(me, targetSlot, new LibraryEdge(item.AddedAt, flags), at: 0);
                    if (!had) added++;
                }
            }

            int serverAfter = ServerCount(set, me);
            if (!LibrarySyncLedger.PostApplyMatches(baselineCount, serverAfter, added, removed))
            {
                // The delta's own items did not reconcile with what actually landed (a duplicate add, a remove that
                // named nothing we held): discard it — never persist the new token — and ask again.
                ForfeitLedger(set, username, me, "reconcile", serverAfter, baselineCount + added - removed);
                return;
            }

            Store.MetaSet(Api.CollectionMetaKey(username, set), LibrarySyncLedger.Encode(newSyncToken, serverAfter));
            Reconcile();   // a delta's insert or remove went through an overlaid edge: the waiting actions' overlay goes back
            Entities.Publish();
        }

        /// <summary>A delta that cannot be trusted FORFEITS its ledger entry before the relation is asked for again.
        /// Without the erase the re-ask was handed the SAME token and count (<c>Fetch.FillRevisions</c> reads this
        /// key), took the delta path again, failed the same check again and re-asked again — an unbounded
        /// <c>/collection/v2/delta</c> loop, hundreds of 200s a minute, for as long as the app ran (2026-09-18). An
        /// empty entry decodes as <see cref="LedgerEntry.Empty"/>, so the next ask is the FULL walk — which the doc on
        /// <see cref="ApplyCollectionDelta"/> always promised and the code never did.</summary>
        static void ForfeitLedger(LibraryEdgeKind set, string username, int me, string why, int have, int want)
        {
            Log.Warn("library", "collection delta discarded (" + set + ", " + why + ": have " + have + ", want " + want
                                 + ") — ledger forfeited, falling back to the full walk");
            Store.MetaSet(Api.CollectionMetaKey(username, set), "");
            Entities.RefreshEdge(EdgeFor(set), me);
        }

        /// <summary>Move one relation's ledger count by <paramref name="shift"/>, its token kept: a delivered outbox action
        /// changed the server's list, which the ledger counts (<c>SettleOverlay</c>, Spotify.Library.Actions.cs). Nothing
        /// stored, nothing to move: the next ask is the full walk anyway. UI thread.</summary>
        static void ShiftLedger(LibraryEdgeKind set, int shift)
        {
            var scope = Entities.Current;
            string what = "collection ledger " + set + " " + (shift > 0 ? "+" : "") + shift + " (an outbox action delivered)";
            LedgerEntry stored = LedgerEntry.Empty;
            string key = IsAccountScope(scope) ? Api.CollectionMetaKey(scope!.Key.Account, set) : "";
            if (key.Length > 0) stored = LibrarySyncLedger.Decode(Store.MetaGet(key));
            if (stored.IsEmpty) { Log.Info("library", what + ": no ledger stored"); return; }
            int count = Math.Max(0, stored.ItemCount + shift);
            Store.MetaSet(key, LibrarySyncLedger.Encode(stored.SyncToken, count));
            Log.Info("library", what + " -> " + count);
        }

        static FetchEdge EdgeFor(LibraryEdgeKind set) => set switch
        {
            LibraryEdgeKind.SavedAlbums => FetchEdge.SavedAlbums,
            LibraryEdgeKind.FollowedArtists => FetchEdge.FollowedArtists,
            LibraryEdgeKind.SavedShows => FetchEdge.SavedShows,
            LibraryEdgeKind.Pins => FetchEdge.Pins,
            _ => FetchEdge.Liked,
        };

        /// <summary>A delta item's uri → the target slot it names (interning it if new, exactly like an optimistic
        /// write would) and, for <see cref="LibraryEdgeKind.Pins"/> only, the <see cref="PinKind"/> byte the payload's
        /// <c>Flags</c> carries (<see cref="MirrorPin"/>'s own shape). Everything else is filtered to its own
        /// relation's kind, exactly like the full walk's fold (<c>Decode.LibraryRelationOf</c>) — a wrong-kind uri in
        /// the answer is skipped, never miss-filed.</summary>
        static bool TryResolveDeltaTarget(Scope scope, LibraryEdgeKind set, string uri, out int targetSlot, out byte flags)
        {
            targetSlot = Table.None;
            flags = 0;
            if (set == LibraryEdgeKind.Pins)
            {
                bool pinned = PinOf(scope, uri, out PinKind kind, out targetSlot) && targetSlot > Table.None;
                if (pinned) flags = (byte)kind;
                return pinned;
            }

            EntityKind wantKind = set switch
            {
                LibraryEdgeKind.SavedAlbums => EntityKind.Album,
                LibraryEdgeKind.FollowedArtists => EntityKind.Artist,
                LibraryEdgeKind.SavedShows => EntityKind.Show,
                _ => EntityKind.Track,
            };
            var id = EntityId.Parse(uri.AsSpan());
            if (id.Kind != wantKind) return false;
            var table = Entities.TableFor(id.Kind);
            if (table is null) return false;
            targetSlot = table.Slot(id);
            if (targetSlot > Table.None) LocalLibrary.RuleItem(id);   // a liked spotify:local: file (report 3.2): its uri's face, matched here
            return targetSlot > Table.None;
        }

        // A pin whose write is in flight — or settled in the last minute, before any read could reflect it — is never
        // swept by the bridge: a pins read that raced the write would otherwise un-pin what the user just pinned.
        static readonly PinWriteMarks s_pinWrites = new();

        static void NotePinWrite(string uri, bool inFlight) => s_pinWrites.Note(uri, inFlight);

        /// <summary>A pin whose action waits in the outbox (offline included), or that was answered in the last minute.</summary>
        static bool IsPinWritePending(string uri) => s_pinWrites.IsPending(uri) || Outbox.IsPending(s_setTargets[(int)LibrarySet.Pins], uri);

        /// <summary>Reflect an accepted pin write in the Pins edge, so the bridge's next look agrees with the server without
        /// a read. Rebuilt whole rather than spliced: a pin's target is only an identity WITH its kind byte, and a
        /// target-keyed splice could collide a folder's id value with a row slot.</summary>
        static void MirrorPin(Scope scope, string wireUri, bool pinned)
        {
            int me = scope.MeSlot;
            var relation = scope.Edges.Pins;
            if (!PinOf(scope, wireUri, out var kind, out int target)) return;
            var targets = relation.Targets(me);
            var payload = relation.Payload(me);
            var nextTargets = new List<int>(targets.Length + 1);
            var nextPayload = new List<LibraryEdge>(targets.Length + 1);
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] == target && (PinKind)payload[i].Flags == kind) continue;
                nextTargets.Add(targets[i]);
                nextPayload.Add(payload[i]);
            }
            if (pinned)
            {
                nextTargets.Add(target);
                nextPayload.Add(new LibraryEdge((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), (byte)kind));
            }
            var state = relation.State(me);
            relation.Replace(me, nextTargets.ToArray(), nextPayload.ToArray(), state == EdgeState.Unknown ? EdgeState.Partial : state,
                             nextTargets.Count);
        }

        /// <summary>A wire pin uri → its kind and target, the same resolution the staged commit applies.</summary>
        static bool PinOf(Scope scope, string wireUri, out PinKind kind, out int target)
        {
            kind = PinKind.Unknown;
            target = Table.None;
            Span<byte> utf8 = stackalloc byte[256];
            if (System.Text.Encoding.UTF8.GetByteCount(wireUri) > utf8.Length) return false;
            int n = System.Text.Encoding.UTF8.GetBytes(wireUri, utf8);
            var bytes = utf8[..n];
            if (User.IsLikedPinUri(bytes)) { kind = PinKind.Liked; return true; }
            var folder = User.FolderIdOf(bytes);
            if (!folder.IsEmpty) { kind = PinKind.Folder; target = Entities.Intern(folder).Value; return true; }
            if (EntityUri.IsPrerelease(wireUri.AsSpan())) return false;
            var id = EntityId.Parse(wireUri.AsSpan());
            kind = User.PinKindFor(id.Kind);
            var table = kind == PinKind.Unknown ? null : Entities.TableFor(id.Kind);
            if (table is null) { kind = PinKind.Unknown; return false; }
            target = table.Slot(id);
            return true;
        }

        // ══ 6. the rootlist writes (Sidebar.LibraryWrites) ══════════════════════════════════════════════════════════

        /// <summary>Build a gesture's ops against the stream the account holds now.</summary>
        delegate bool RootlistPlan(IReadOnlyList<RootlistEntry> entries, long nowMs, out List<PlaylistOp> ops,
                                   out RootlistMoveCheck reason);

        /// <summary>What a rootlist write's optimistic landing leaves for its confirm (<see cref="AdoptRootlistHead"/>):
        /// <paramref name="Base"/>, the head the landed tree was computed over — the base the write sends; "" when none was
        /// held — and <paramref name="Version"/>, the rootlist edge's version right after the landing.</summary>
        public readonly record struct OptimisticRootlist(string Base, uint Version);

        /// <summary>THE OPTIMISTIC HALF OF EVERY ROOTLIST WRITE (the moves, follow/unfollow, the folder verbs, a create's
        /// filing, a delete): land the locally applied <paramref name="tree"/> as the account's rootlist and FORGET the held
        /// head (<see cref="Entities.ForgetListRevision"/>) — the tree is no longer the list that head describes, so the next
        /// rootlist ask is a full read, never a <c>/rootlist/diff</c> whose ops (our own, echoed) replay over a tree that
        /// already holds them. The disk keeps the pre-edit pair. Returns the head the tree was computed over and the
        /// version the landing left. UI thread; the caller publishes. Public for the facts (no <c>InternalsVisibleTo</c>).</summary>
        public static OptimisticRootlist LandRootlistTree(Scope scope, IReadOnlyList<RootlistEntry> tree)
        {
            ArgumentNullException.ThrowIfNull(scope);
            int me = scope.MeSlot;
            var held = scope.Edges.RootlistRevision(me);
            string based = held.IsEmpty ? "" : Entities.Strings.Resolve(held);
            Encode.LandRootlist(new User(me), tree);
            Entities.ForgetListRevision(scope, EdgeRelation.Rootlist, me);
            return new OptimisticRootlist(based, scope.Edges.Rootlist.Version(me));
        }

        /// <summary>A write's 200: hold its reply <paramref name="head"/> again ONLY when it is provably the tree
        /// <paramref name="landed"/> put there (<see cref="OptimisticHead.MayAdopt"/>: the direct successor of the base the
        /// tree was computed over, with nothing replacing the rows or re-arming a head since). True when held; otherwise the
        /// head stays forgotten and the next rootlist ask — usually this write's own dealer echo — reads in full. UI thread.</summary>
        public static bool AdoptRootlistHead(Scope scope, OptimisticRootlist landed, string head)
        {
            ArgumentNullException.ThrowIfNull(scope);
            int me = scope.MeSlot;
            bool untouched = scope.Edges.Rootlist.Version(me) == landed.Version && scope.Edges.RootlistRevision(me).IsEmpty;
            if (!OptimisticHead.MayAdopt(landed.Base, head, untouched)) return false;
            scope.Edges.SetRootlistRevision(me, Entities.Strings.Intern(head));
            return true;
        }

        /// <summary>The landed tree is not the server's — a refused write, a create that did not file where it landed, a
        /// delete either way: FORGET whatever head is held, then read the rootlist back. A FULL read: a <c>/diff</c> from
        /// any held head would be answered about a tree the server never had ("unchanged", or ops replayed onto it). UI
        /// thread, in <paramref name="scope"/> = the current one. Public for the facts.</summary>
        public static void ReadRootlistBack(Scope scope)
        {
            ArgumentNullException.ThrowIfNull(scope);
            Entities.ForgetListRevision(scope, EdgeRelation.Rootlist, scope.MeSlot);
            Entities.RefreshEdge(FetchEdge.Rootlist, scope.MeSlot);
        }

        /// <summary>Follow / unfollow a playlist through the rootlist: an outbox action (offline plan §7.3, O11).</summary>
        public static void FollowPlaylist(string playlistUri, bool follow) => Edits.FollowPlaylist(playlistUri, follow);

        // ══ 9. resolve an entity's tracks (for a deposit) ═══════════════════════════════════════════════════════════

        /// <summary>How long a resolve waits for a relation that has not landed before it answers with what is resident.</summary>
        public const int ResolveTimeoutMs = 15_000;

        sealed class Waiter(FetchEdge edge, int parent, Scope scope, TaskCompletionSource<Track[]> done, CancellationToken ct, long deadline)
        {
            public readonly FetchEdge Edge = edge;
            public readonly int Parent = parent;
            public readonly Scope Scope = scope;
            public readonly TaskCompletionSource<Track[]> Done = done;
            public readonly CancellationToken Ct = ct;
            public readonly long Deadline = deadline;
        }

        static readonly List<Waiter> s_waiters = new();
        static System.Threading.Timer? s_waiterTimer;

        /// <summary>The seam's resolver: a track is itself; an album's, a playlist's and the Liked collection's tracks are
        /// their relation, asked through the edge door and answered once it lands (Complete, or failed, or the timeout —
        /// whatever is resident then). A show answers nothing: its members are episodes, not tracks. Any thread in; the
        /// work is posted.</summary>
        static Task<Track[]> ResolveTracks(string uri, CancellationToken ct)
        {
            var done = new TaskCompletionSource<Track[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (ct.IsCancellationRequested) { done.TrySetCanceled(ct); return done.Task; }
            Post(() => BeginResolve(uri, done, ct));
            return done.Task;
        }

        static void BeginResolve(string uri, TaskCompletionSource<Track[]> done, CancellationToken ct)
        {
            var scope = Entities.Current;
            var id = EntityId.Parse(uri.AsSpan());
            FetchEdge edge;
            int parent;
            switch (id.Kind)
            {
                case EntityKind.Track:
                    done.TrySetResult([Entities.Track(id)]);
                    return;
                case EntityKind.Album:
                    edge = FetchEdge.AlbumTracks;
                    parent = scope.Albums.Slot(id);
                    break;
                case EntityKind.Playlist:
                    edge = FetchEdge.PlaylistTracks;
                    parent = scope.Playlists.Slot(id);
                    break;
                case EntityKind.Collection when EntityUri.IsLikedCollection(uri.AsSpan()) && scope.MeSlot > Table.None:
                    edge = FetchEdge.Liked;
                    parent = scope.MeSlot;
                    break;
                default:
                    done.TrySetResult([]);
                    return;
            }
            var waiter = new Waiter(edge, parent, scope, done, ct, Environment.TickCount64 + ResolveTimeoutMs);
            if (TryFinish(waiter)) return;
            Entities.EnsureEdge(edge, parent, 0, FetchPriority.Visible);
            s_waiters.Add(waiter);
            if (ct.CanBeCanceled) ct.Register(static () => Post(s_pumpWaiters));
            s_waiterTimer ??= new System.Threading.Timer(static _ => Post(s_pumpWaiters), null, Timeout.Infinite, Timeout.Infinite);
            s_waiterTimer.Change(ResolveTimeoutMs + 50, Timeout.Infinite);
        }

        static void PumpWaiters()
        {
            for (int i = s_waiters.Count - 1; i >= 0; i--)
                if (TryFinish(s_waiters[i])) s_waiters.RemoveAt(i);
        }

        static bool TryFinish(Waiter w)
        {
            if (w.Ct.IsCancellationRequested) { w.Done.TrySetCanceled(w.Ct); return true; }
            if (!ReferenceEquals(w.Scope, Entities.Current)) { w.Done.TrySetResult([]); return true; }
            if (Fetch.EdgeTableOf(w.Scope, w.Edge) is not { } table) { w.Done.TrySetResult([]); return true; }
            var state = table.Readiness(w.Parent);
            bool expired = Environment.TickCount64 >= w.Deadline;
            if (state == EdgeState.Partial && !expired)
            {
                int have = table.Count(w.Parent);
                if (!table.WasAsked(w.Parent, have)) Entities.EnsureEdge(w.Edge, w.Parent, have, FetchPriority.Visible);
                return false;
            }
            if (state is EdgeState.Unknown && !expired) return false;
            ReadOnlySpan<int> slots = w.Edge switch
            {
                FetchEdge.AlbumTracks => w.Scope.Edges.AlbumTracks.Targets(w.Parent),
                FetchEdge.PlaylistTracks => w.Scope.Edges.PlaylistTracks.Targets(w.Parent),
                _ => w.Scope.Edges.Liked.Targets(w.Parent),
            };
            // A playlist target slot only indexes Tracks when its own membership row says Track (PlaylistItemKind):
            // an episode member's slot indexes Episodes, and wrapping it in `new Track(slot)` would read the wrong
            // table entirely. This resolver answers a DEPOSIT (Track[] only — no Episode leg), so an episode member
            // is skipped rather than mis-typed; AlbumTracks and Liked are never mixed and need no such guard.
            bool mixed = w.Edge == FetchEdge.PlaylistTracks;
            ReadOnlySpan<PlaylistTrackEdge> payload = mixed ? w.Scope.Edges.PlaylistTracks.Payload(w.Parent) : default;
            int n = 0;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] > Table.None && (!mixed || payload[i].Kind == PlaylistItemKind.Track)) n++;
            var tracks = new Track[n];
            for (int i = 0, k = 0; i < slots.Length; i++)
                if (slots[i] > Table.None && (!mixed || payload[i].Kind == PlaylistItemKind.Track)) tracks[k++] = new Track(slots[i]);
            w.Done.TrySetResult(tracks);
            return true;
        }
    }
}
