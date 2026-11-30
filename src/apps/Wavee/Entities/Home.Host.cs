// ── Entities/Home.Host.cs ──────────────────────────────────────────────────────────────────────────────────────────
// THE install method for Home / Search / Browse / Recents, and the feed host (what's new + gander → the notification
// centre; userTopContent → the podium; the daylist rollover note). There is no other SHELL file for Home.
//
// The Wave-5 layout persistence this file used to own — `HomeLayoutStore` (home-layout.json off the UI thread) and
// `HomePreferences` (the customizer's document owner) — went with the rest of the superseded Home UI
// (docs/plans/wavee/home-rebuild-implementation.md §7): their one caller was `Home.Customizer.cs`/`HomeCustomizerPage`,
// deleted alongside them. The new Home page persists its layout through `Wavee.HomeUi.LayoutFile` instead.
//
// Role: SHELL
// Owner: P
// Wave: 5
// Spec: ch 10 §7 (the chrome feeds), ch 11 §7 DATA GAPS (top content), ch 19 §7 (the merge); WP-5.P contract §7; gaps
//   G-088, G-089, G-045 (the P halves); 0.2.9 `SpotifyLive/SpotifyWhatsNewService.cs`, `SpotifyLive/SpotifyUserTopService.cs`
//
// THE FEED HOST WATCHES WITHOUT A COMPONENT (the `Spotify.Library` precedent): a private `ReactiveRuntime` whose effects
// read the session phase, the scope generation, the update observation and the Home / playlist tables, and only POST
// their work. Network runs on the api workers (`Spotify.Api.Run`, bounded — a full queue is a failure the host answers
// for); every table write and every signal write lands on the UI thread.
//
// NOTHING HERE DECIDES WHAT A ROW IS: the folds are `Spotify.Decode.WhatsNew / Notifications / UserTop` (CORE, tested),
// the merge is `Notify.Rebuild`, the update row is `Update.FeedRow`.

using System.Globalization;
using System.Text;
using FluentGpu.Dsl;
using FluentGpu.Signals;
using FluentGpu.WindowsApi.Power;

namespace Wavee;

public readonly partial struct Home
{
    /// <summary>THE install method (contract §7): the eight routes owner P renders, the omnibar's suggestion source, and
    /// every notification seam the feed host fills. The composition calls it once, from App.cs, after
    /// <c>Track.InstallActions</c>. UI thread. Assignments: <c>Shell.SetPage</c> × 8, <c>Shell.Omnibar.Source</c>
    /// (live builds ask Spotify, <c>--fake</c> the fake catalogue), <c>Notify.RefreshFeeds</c>, and the feed host's
    /// three watches (<see cref="Feeds"/>: the feeds once per online session, the update row merge, the daylist note).</summary>
    public static void InstallPages()
    {
        // Home C1 go-live: the new Wavee.HomeUi screens replace HomeLandingView/HomeSectionPageView/HomeCustomizerPage
        // (the old LandingPageFor/SectionPageFor/CustomizerPageFor factories, deleted with the rest of the Wave-5 Home
        // UI). The three factories below already forward to the new screens — only their names are 0.3's own.
        Shell.SetPage(Shell.RouteKind.Home, Wavee.HomeUi.HomeScreen.PageFor);
        Shell.SetPage(Shell.RouteKind.HomeSection, HomeSectionPageFor);
        Shell.SetPage(Shell.RouteKind.BrowseSection, BrowseSectionPageFor);
        Shell.SetPage(Shell.RouteKind.Search, Search.PageFor);
        Shell.SetPage(Shell.RouteKind.Browse, Browse.DirectoryPageFor);
        Shell.SetPage(Shell.RouteKind.BrowseCategory, Browse.CategoryPageFor);
        Shell.SetPage(Shell.RouteKind.Recents, Recents.PageFor);
        Shell.Omnibar.Source = Platform.Args.Fake ? Entities.FakeSuggestAsync : async (query, ct) =>
        {
            CatalogSuggestions answer = await Spotify.Api.SuggestAsync(query, ct).ConfigureAwait(false);
            return new Shell.Omnibar.Suggestions(answer.Queries,
                answer.Items.Select(static item => new Shell.Omnibar.Item((Shell.Omnibar.ItemKind)item.Kind,
                    item.Uri, item.Title, item.Subtitle, item.ImageUrl, item.ReleaseKind)).ToArray());
        };
        Notify.RefreshFeeds = Feeds.Refresh;
        Feeds.Install();
    }

    // ── Home C1's own three page factories (the new Wavee.HomeUi screens) ──────────────────────────────────────────

    static Element HomeSectionPageFor(in Shell.Route route) => Wavee.HomeUi.SectionScreen.For(SectionRouteUri(route), SectionRouteTitle(route), route, browse: false);
    static Element BrowseSectionPageFor(in Shell.Route route) => Wavee.HomeUi.SectionScreen.For(SectionRouteUri(route), SectionRouteTitle(route), route, browse: true);

    static string SectionRouteUri(in Shell.Route route) => SectionRouteSubject.Of(route.Subject);
    static string? SectionRouteTitle(in Shell.Route route) => route.Arg.IsEmpty ? null : Entities.Strings.Resolve(route.Arg);

    /// <summary>The feed host (G-088 / G-089 / G-045, the P halves). UI thread unless a member says otherwise.</summary>
    public static class Feeds
    {
        /// <summary>The podium's load verdict: Idle (never asked — offline, <c>--fake</c>), Pending (in flight with nothing
        /// held), Ready, Failed (the last ask failed and nothing is held).</summary>
        public static Signal<HomeLoad> TopContentState { get; } = new(HomeLoad.Idle);

        /// <summary>A real top-content answer holds this long (0.2.9 <c>CacheTtl</c>).</summary>
        public const long TopContentFreshMs = 30 * 60 * 1000;
        /// <summary>A failed one only this long (0.2.9 <c>FailureTtl</c>): one hiccup must not blank the row for 30 min.</summary>
        public const long TopContentRetryMs = 60 * 1000;
        /// <summary>The page size both remote feeds are asked for (0.2.9's what's-new limit).</summary>
        public const int FeedLimit = 50;
        /// <summary>The podium's rank depth (0.2.9 <c>TopArtists</c>).</summary>
        public const int TopLimit = 10;

        // ── the watches ─────────────────────────────────────────────────────────────────────────────────────────────

        static ReactiveRuntime? s_runtime;
        // Never read on purpose: the fields hold the three app-lifetime watches (the effects' owner references).
        static Effect? s_sessionWatch, s_updateWatch, s_daylistWatch;
        static bool s_flushPosted;
        static readonly Action s_flush = static () => { s_flushPosted = false; s_runtime?.Flush(); };
        static readonly Action s_onlineOnce = OnlineOnce;
        static readonly Action s_rebuild = RebuildFromHeld;
        static readonly Action s_noteDaylist = NoteDaylist;

        /// <summary>Start the three watches. Idempotent. No request goes out here: the feeds wait for Online.</summary>
        internal static void Install()
        {
            if (s_runtime is not null) return;
            s_runtime = new ReactiveRuntime { FrameRequested = RequestFlush };
            s_sessionWatch = new Effect(s_runtime, WatchSession);
            s_updateWatch = new Effect(s_runtime, WatchUpdate);
            s_daylistWatch = new Effect(s_runtime, WatchDaylist);
            // Playback.Os holds the PowerSession subscription; a handler attached later is still raised.
            try { PowerSession.Resumed += OnResumed; }
            catch (Exception ex) { Log.Warn("home", "power resume subscribe failed", ex); }
            Log.Info("home", "feed host installed (feeds on Online, update row merge, daylist note + rollover)");
        }

        static void RequestFlush()
        {
            if (s_flushPosted) return;
            s_flushPosted = true;
            Spotify.Post(s_flush);
        }

        static bool IsAccountScope(Scope scope)
            => scope.Key.Provider == "spotify" && scope.MeSlot > Table.None && scope.Key.Account.Length > 0;

        static bool CanAsk(out Scope scope)
        {
            scope = Entities.Current;
            return IsAccountScope(scope) && Spotify.Current.IsOnline;   // a --fake scope is not a spotify account scope
        }

        static uint s_onlineForGeneration = uint.MaxValue, s_onlineForSession = uint.MaxValue;

        /// <summary>Tracked: the phase and the scope generation. Both feeds and the top content, ONCE per (scope
        /// generation, session epoch) that reaches Online. Posts; never works inline.</summary>
        static void WatchSession()
        {
            var phase = Spotify.Status.Value;
            uint generation = Entities.ScopeEpoch.Value;
            if (phase != Spotify.SessionPhase.Online) return;
            uint session = Spotify.Current.Epoch;
            if (generation == s_onlineForGeneration && session == s_onlineForSession) return;
            s_onlineForGeneration = generation;
            s_onlineForSession = session;
            Spotify.Post(s_onlineOnce);
        }

        static void OnlineOnce()
        {
            Refresh();
            EnsureTopContent();
        }

        static AppUpdateSnapshot s_seenUpdate = AppUpdateSnapshot.Idle;

        /// <summary>Tracked: the update observation. Progress, recovery actions and state changes refresh the pinned row
        /// (G-088: <c>Update.FeedRow</c> had no caller).</summary>
        static void WatchUpdate()
        {
            var snapshot = Notify.Update.Value;
            if (snapshot == s_seenUpdate) return;
            s_seenUpdate = snapshot;
            Spotify.Post(s_rebuild);
        }

        // ── the remote feeds → the centre (G-088) ────────────────────────────────────────────────────────────────────

        static IReadOnlyList<Notification> s_social = [], s_releases = [];
        static bool s_refreshing, s_refreshAgain;

        /// <summary>Refetch what's new AND gander, then <c>Notify.Rebuild</c> with the update row. Single-flight (a call
        /// while one runs queues exactly one more); assigned to <c>Notify.RefreshFeeds</c>. Offline, <c>--fake</c> or an
        /// accountless scope asks nothing (offline reads Offline on a feed that holds no rows); <c>--fake</c> lands its
        /// seeded gander rows instead (Entities.Fake.Notify.cs).</summary>
        public static void Refresh()
        {
            if (Platform.Args.Fake)
            {
                s_social = Entities.FakeSocialFeed(Platform.Clock.SeedEpoch);
                Notify.SocialState.Value = Notify.FeedState.Populated;
                RebuildFromHeld();
                return;
            }
            if (!CanAsk(out var scope))
            {
                if (IsAccountScope(scope) && !Spotify.Current.IsOnline)
                {
                    if (s_social.Count == 0) Notify.SocialState.Value = Notify.FeedState.Offline;
                    if (s_releases.Count == 0) Notify.ReleasesState.Value = Notify.FeedState.Offline;
                }
                return;
            }
            if (s_refreshing) { s_refreshAgain = true; return; }
            s_refreshing = true;
            if (s_social.Count == 0) Notify.SocialState.Value = Notify.FeedState.Loading;
            if (s_releases.Count == 0) Notify.ReleasesState.Value = Notify.FeedState.Loading;

            uint epoch = scope.Epoch;
            bool queued = Spotify.Api.Run(() =>
            {
                var releases = new List<Notification>(FeedLimit);
                var social = new List<Notification>(FeedLimit);
                bool releasesOk = false, socialOk = false;
                try
                {
                    var answer = Spotify.Api.WhatsNew(0, FeedLimit, onlyUnplayed: false, CancellationToken.None);
                    if (answer.Ok) { Spotify.Decode.WhatsNew(answer.Bytes, releases); releasesOk = true; }
                    else Log.Warn("home", "what's new answered " + answer.Status.ToString(CultureInfo.InvariantCulture));
                }
                catch (Exception ex) { Log.Warn("home", "what's new failed", ex); }
                try
                {
                    var answer = Spotify.Api.Notifications(FeedLimit, CancellationToken.None);
                    if (answer.Ok) { Spotify.Decode.Notifications(answer.Bytes, social); socialOk = true; }
                    else Log.Warn("home", "gander answered " + answer.Status.ToString(CultureInfo.InvariantCulture));
                }
                catch (Exception ex) { Log.Warn("home", "gander failed", ex); }
                Spotify.Post(() => LandFeeds(epoch, releases, releasesOk, social, socialOk));
            });
            if (!queued)
            {
                s_refreshing = false;
                if (s_social.Count == 0) Notify.SocialState.Value = Notify.FeedState.Error;
                if (s_releases.Count == 0) Notify.ReleasesState.Value = Notify.FeedState.Error;
            }
        }

        /// <summary>UI thread: a stale scope's answer is dropped; a failed feed keeps what it held; the text-form subjects
        /// the decoder could not intern are parsed here; then ONE rebuild with the update row.</summary>
        static void LandFeeds(uint epoch, List<Notification> releases, bool releasesOk, List<Notification> social, bool socialOk)
        {
            s_refreshing = false;
            if (Entities.Current.Epoch == epoch)
            {
                if (releasesOk)
                {
                    for (int i = 0; i < releases.Count; i++)
                        if (!releases[i].Subject.IsValid && releases[i].Id.Length > 0)
                            releases[i] = releases[i] with { Subject = EntityUri.Parse(releases[i].Id.AsSpan()) };
                    s_releases = releases;
                    Notify.ReleasesState.Value = releases.Count == 0 ? Notify.FeedState.Empty : Notify.FeedState.Populated;
                }
                else if (s_releases.Count == 0) Notify.ReleasesState.Value = Notify.FeedState.Error;

                if (socialOk)
                {
                    s_social = social;
                    Notify.SocialState.Value = social.Count == 0 ? Notify.FeedState.Empty : Notify.FeedState.Populated;
                }
                else if (s_social.Count == 0) Notify.SocialState.Value = Notify.FeedState.Error;

                RebuildFromHeld();
                Log.Info("home", "feeds landed: releases=" + (releasesOk ? releases.Count.ToString(CultureInfo.InvariantCulture) : "failed")
                    + " social=" + (socialOk ? social.Count.ToString(CultureInfo.InvariantCulture) : "failed"));
            }
            if (s_refreshAgain) { s_refreshAgain = false; Refresh(); }
        }

        /// <summary>The centre from the held remote rows and the CURRENT update row. The local activity journal has no
        /// source yet (ch 19 DATA GAP 3), so its list is empty.</summary>
        static void RebuildFromHeld()
            => Notify.Rebuild(Update.FeedRow(Notify.Update.Peek()), s_social, s_releases, []);

        // ── the account's top content (G-045 P half) ─────────────────────────────────────────────────────────────────

        static Scope? s_topScope;
        static long s_topAskedAtMs = long.MinValue / 2;
        static bool s_topOk, s_topInflight;

        /// <summary><c>userTopContent</c> → <c>Edges.UserTopArtists / UserTopTracks</c> on the account row. A real answer is
        /// fresh for <see cref="TopContentFreshMs"/>, a failure for <see cref="TopContentRetryMs"/>; one request at a time.
        /// Idempotent from a mount effect. Nothing is asked offline / <c>--fake</c> (the seed's relations stand).</summary>
        public static void EnsureTopContent()
        {
            var scope = Entities.Current;
            if (!ReferenceEquals(scope, s_topScope))
            {
                s_topScope = scope;
                s_topAskedAtMs = long.MinValue / 2;
                s_topOk = s_topInflight = false;
                if (TopContentState.Peek() != HomeLoad.Idle) TopContentState.Value = HomeLoad.Idle;
            }
            if (s_topInflight || !CanAsk(out _)) return;
            long now = Playback.FrameNowMs();                        // the app's monotonic clock (D22), never TickCount64
            if (now - s_topAskedAtMs < (s_topOk ? TopContentFreshMs : TopContentRetryMs)) return;

            int me = scope.MeSlot;
            string meUri = scope.Users.Id[me].Text;
            if (meUri.Length == 0) return;
            s_topAskedAtMs = now;
            s_topInflight = true;
            if (TopContentState.Peek() is HomeLoad.Idle or HomeLoad.Failed) TopContentState.Value = HomeLoad.Pending;

            uint epoch = scope.Epoch;
            byte[] meBytes = Encoding.UTF8.GetBytes(meUri);
            bool queued = Spotify.Api.Run(() =>
            {
                var s = Staging.Rent();
                s.Epoch = epoch;
                bool ok = false;
                try
                {
                    var answer = Spotify.Api.UserTop("SHORT_TERM", TopLimit, CancellationToken.None);
                    if (answer.Ok) { Spotify.Decode.UserTop(answer.Bytes, meBytes, s); ok = s.TopRuns.Count > 0; }
                    else Log.Warn("home", "userTopContent answered " + answer.Status.ToString(CultureInfo.InvariantCulture));
                }
                catch (Exception ex) { Log.Warn("home", "userTopContent failed", ex); }
                Spotify.Post(() => LandTopContent(scope, s, ok));
            });
            if (!queued)
            {
                s_topInflight = false;
                s_topOk = false;
                TopContentState.Value = HomeLoad.Failed;
            }
        }

        static void LandTopContent(Scope scope, Staging s, bool ok)
        {
            bool owned = false;
            try
            {
                if (!ReferenceEquals(scope, s_topScope) || !ReferenceEquals(scope, Entities.Current)) return;
                s_topInflight = false;
                s_topOk = ok;
                int me = scope.MeSlot;
                if (ok)
                {
                    Entities.Commit(s);                       // drops the batch whole if the scope moved (C7)
                    Entities.Publish();
                    owned = Store.WriteBehind(s);
                    TopContentState.Value = HomeLoad.Ready;
                    Log.Info("home", "top content landed: artists=" + scope.Edges.UserTopArtists.Count(me).ToString(CultureInfo.InvariantCulture)
                        + " tracks=" + scope.Edges.UserTopTracks.Count(me).ToString(CultureInfo.InvariantCulture));
                }
                else TopContentState.Value = scope.Edges.UserTopArtists.Count(me) > 0 ? HomeLoad.Ready : HomeLoad.Failed;
            }
            finally
            {
                if (!owned) Staging.Return(s);
            }
        }

        // ── the daylist rollover note (G-089 P half) ─────────────────────────────────────────────────────────────────

        /// <summary>Tracked: the Home subjects and the playlist table. Posts the scan.</summary>
        static void WatchDaylist()
        {
            _ = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            _ = scope.Homes.Changed.Value;
            _ = scope.Playlists.Changed.Value;
            Spotify.Post(s_noteDaylist);
        }

        static Scope? s_daylistScope;
        static int s_daylistSlot;
        static int s_daylistExpiresAt;
        static int s_daylistHome = Table.None;       // the feed row whose decode staged the card's daylist extras
        static int s_daylistSection = Table.None;    // the band the card was found in
        static int s_rolloverAttempts;
        static long s_rolloverLastFireMs;
        static long s_rolloverArmedAt;               // the fireAt the timer currently holds; 0 = stopped
        static System.Threading.Timer? s_rolloverWake;
        static readonly Action s_rolloverFire = RolloverFire;
        static readonly Action s_rearm = RearmDaylist;

        /// <summary>Where the rollover ladder stands, for the daylist clock and the playlist strip (<see cref="DaylistClockFace"/>
        /// decides what they show). Written only by the ladder below, on the UI thread, every time it decides.</summary>
        public static Signal<DaylistRolloverState> RolloverState { get; } = new(DaylistRolloverState.Idle);

        /// <summary>The unfiltered feed's daylist card: <c>Notify.Daylist.Note</c> once per (card, window), then the
        /// rollover ladder is (re)armed against the held window. Only a live Spotify scope — a demo launch must not
        /// schedule OS toasts or refetches.</summary>
        static void NoteDaylist()
        {
            var scope = Entities.Current;
            if (scope.Key.Provider != "spotify") { StopRollover(); RolloverState.Value = DaylistRolloverState.Idle; return; }
            if (!ReferenceEquals(scope, s_daylistScope))
            {
                s_daylistScope = scope;
                s_daylistSlot = Table.None;
                s_daylistExpiresAt = 0;
                s_daylistHome = Table.None;
                s_daylistSection = Table.None;
                s_rolloverAttempts = 0;
                s_hydratedSlot = Table.None;
                s_hydratedExpiresAt = 0;
            }
            ScanDaylist(scope);
            ArmRollover();
        }

        static void ScanDaylist(Scope scope)
        {
            if (!scope.Homes.TryGetSlot(FeedUri.AsSpan(), out int homeSlot)) return;
            var home = new Home(homeSlot);
            if (!home.IsValid) return;
            var playlists = scope.Playlists;
            foreach (int sectionSlot in home.SectionSlots)
            {
                var section = new Section(sectionSlot);
                if (!section.IsValid) continue;
                var targets = section.CardSlots;
                var kinds = section.CardKinds;
                for (int i = 0; i < targets.Length && i < kinds.Length; i++)
                {
                    if (kinds[i].Kind != EntityKind.Playlist) continue;
                    int slot = targets[i];
                    if (slot <= Table.None || slot >= playlists.Count) continue;
                    if ((PlaylistFormat)playlists.Format[slot] != PlaylistFormat.Daylist) continue;
                    int expires = playlists.DaylistExpiresAt[slot];
                    if (expires > 0) HydrateDaylist(scope, slot, expires);
                    if (expires <= 0 || (slot == s_daylistSlot && expires == s_daylistExpiresAt)) continue;
                    // A new (card, window): a fresh ladder. A known window replaced by the next is the daylist rolling over (hints #12).
                    if (s_daylistExpiresAt != 0) HintFacts.DaylistRolled();
                    s_daylistSlot = slot;
                    s_daylistExpiresAt = expires;
                    s_daylistHome = homeSlot;
                    s_daylistSection = sectionSlot;
                    s_rolloverAttempts = 0;
                    var title = playlists.Title[slot];
                    Notify.Daylist.Note(new EntityUri(playlists.Id[slot]), expires * 1000L,
                        title.IsEmpty ? null : Entities.Strings.Resolve(title));
                    return;
                }
            }
        }

        // ── the daylist's own header, once per (card, window) ──────────────────────────────────────────────────────────────
        //
        // The feed card is not the daylist's last word. Around a rollover the feed serves the playlist in its GENERIC pre-title state (the name
        // equals `daylist_pretitle`, "daylist", with empty `localized_terms` / `recsplanation_localized_terms` and a provisional window), and
        // its window can differ from the one the playlist's own header states. The playlist page re-asks that header on open, so the page
        // and the Home card disagreed: the card kept the feed's generic name, no tags, no basis and the feed's window. The 0.2.9
        // HomeDaylistHydrator asked the header for the card; this is that ask: the same groups the rollover ladder re-asks, once per
        // (card, window), so both surfaces read one header (a later window from it is a new (card, window): one more ask, then it settles).

        static int s_hydratedSlot = Table.None;
        static int s_hydratedExpiresAt;

        static void HydrateDaylist(Scope scope, int slot, int expires)
        {
            if (slot == s_hydratedSlot && expires == s_hydratedExpiresAt) return;
            s_hydratedSlot = slot;
            s_hydratedExpiresAt = expires;
            var playlists = scope.Playlists;
            bool generic = playlists.Title[slot].IsEmpty || playlists.Title[slot] == playlists.GenericTitle[slot]
                || playlists.DaylistTerms[slot].IsEmpty;
            Log.Info("home", "daylist header: window " + expires.ToString(CultureInfo.InvariantCulture)
                + (generic ? " generic or without words" : " from the feed") + " — asking the playlist's own header");
            Entities.Invalidate(playlists, new ReadOnlySpan<int>(in slot), (uint)DaylistRollover.Groups,
                generic ? FetchPriority.Visible : FetchPriority.Prefetch);
        }

        // ── the rollover ladder (DaylistRollover decides; this owns the clock, the timer and the attempts) ───────────

        static void StopRollover()
        {
            if (s_rolloverArmedAt == 0) return;
            s_rolloverArmedAt = 0;
            s_rolloverWake?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>Decide against the wall clock: Fire now, or arm the one-shot timer for the due instant. Called
        /// on every daylist scan, so an unchanged due instant costs one compare and never touches the timer.</summary>
        static void ArmRollover()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            int windowEnd = s_daylistSlot > Table.None ? s_daylistExpiresAt : 0;
            var verdict = DaylistRollover.Decide(windowEnd, s_rolloverAttempts, now, out long fireAt);
            RolloverState.Value = DaylistRollover.StateOf(verdict, s_rolloverAttempts);   // before the Fire arm: an offline fire answers Idle itself
            switch (verdict)
            {
                case DaylistRollover.Verdict.Fire:
                    // A decide far past the window (a resume hours later) must not walk the whole ladder at once:
                    // each rung waits its own step after the previous fire.
                    long earliest = s_rolloverAttempts > 0 ? s_rolloverLastFireMs + DaylistRollover.RetryMs[s_rolloverAttempts - 1] : now;
                    if (earliest > now) ArmAt(earliest, now);
                    else RolloverFire();
                    break;
                case DaylistRollover.Verdict.Arm:
                    ArmAt(fireAt, now);
                    break;
                default:
                    StopRollover();
                    break;
            }
        }

        static void ArmAt(long fireAt, long now)
        {
            if (fireAt == s_rolloverArmedAt) return;
            s_rolloverArmedAt = fireAt;
            s_rolloverWake ??= new System.Threading.Timer(static _ => Spotify.Post(s_rolloverFire), null, Timeout.Infinite, Timeout.Infinite);
            s_rolloverWake.Change(DaylistRollover.DelayMs(fireAt, now), Timeout.Infinite);
        }

        /// <summary>UI thread. One rung: re-ask the daylist row's edition groups, its tracks and the feed row's section
        /// list, then arm the next rung. The rows keep rendering the old edition while the answer is on the wire; a
        /// later window in the answer is a new (card, window) for <see cref="ScanDaylist"/>, which resets the ladder.</summary>
        static void RolloverFire()
        {
            s_rolloverArmedAt = 0;
            var scope = Entities.Current;
            if (!ReferenceEquals(scope, s_daylistScope) || s_daylistSlot <= Table.None) return;
            if (!Spotify.Current.IsOnline)           // the next scan or activation re-arms; nothing is on its way meanwhile
            {
                RolloverState.Value = DaylistRolloverState.Idle;
                return;
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            // The timer may run early or a stale post may land late: re-decide before spending a rung.
            if (DaylistRollover.Decide(s_daylistExpiresAt, s_rolloverAttempts, now, out _) != DaylistRollover.Verdict.Fire)
            {
                ArmRollover();
                return;
            }
            s_rolloverAttempts++;
            s_rolloverLastFireMs = now;
            int slot = s_daylistSlot;
            Log.Info("home", "daylist rollover: window " + s_daylistExpiresAt.ToString(CultureInfo.InvariantCulture)
                + " ended; attempt " + s_rolloverAttempts.ToString(CultureInfo.InvariantCulture)
                + " — invalidating row, tracks, band " + s_daylistSection.ToString(CultureInfo.InvariantCulture));
            Entities.Invalidate(scope.Playlists, new ReadOnlySpan<int>(in slot), (uint)DaylistRollover.Groups, FetchPriority.Visible);
            Entities.InvalidateEdge(FetchEdge.PlaylistTracks, slot);
            // Only the feed decode (Decode.HomeFeed → CardOf) stages the masthead, generic title and window; the
            // homeSection page route stages a bare card. So the feed row's Sections group is re-asked, not the band's
            // cards edge.
            int home = s_daylistHome;
            if (home > Table.None && home < scope.Homes.Count)
                Entities.Invalidate(scope.Homes, new ReadOnlySpan<int>(in home), (uint)HomeFields.Sections, FetchPriority.Prefetch);
            ArmRollover();
        }

        /// <summary>A page activation or an OS resume: restart the ladder when the window has ended and the last fire
        /// is old enough (<see cref="DaylistRollover.ResetsOnActivation"/>), then decide again.</summary>
        public static void RearmDaylist()
        {
            if (s_daylistScope is null || s_daylistSlot <= Table.None) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (DaylistRollover.ResetsOnActivation(s_daylistExpiresAt, s_rolloverLastFireMs, now)) s_rolloverAttempts = 0;
            ArmRollover();
        }

        /// <summary>The clock's "Check again" (a user pull): restart the ladder from attempt 0 whatever the last fire's age —
        /// the user asked, so <see cref="DaylistRollover.MinRefireMs"/> (which guards the automatic triggers) does not
        /// apply — then decide again. The window has ended, so that decides Fire: <see cref="RolloverFire"/> is the one
        /// fetch path. UI thread.</summary>
        public static void CheckDaylistAgain()
        {
            if (s_daylistScope is null || s_daylistSlot <= Table.None) return;
            s_rolloverAttempts = 0;
            ArmRollover();
        }

        static void OnResumed() => Spotify.Post(s_rearm);
    }
}
