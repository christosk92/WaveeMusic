// ── Entities/Playlist.Page.cs ──────────────────────────────────────────────────────────────────────────────────────
// owner O's composition: InstallPages (the six routes + O's seams + the playlist verbs), the playlist page over the shared
// detail frame (identity, FrameSpec, TableProfile, the whole-model demand, the hero ⋯ menu, the cover drag, the deposits),
// Local Files' helpers (its header settled locally, a dropped / picked file imported and played; the `local` route itself is the
// "On this PC" page, LocalCollection.Page.cs), and the deposit-target adapter the track menu reads (ch 01 item 42)
//
// Role: UI
// Owner: O
// Wave: 5
// Budget: 2300 lines
// Spec: ch 06 §9; ch 15 §11 (local); ch 03 items 41-50; ch 04 items 56 / 71; ch 01 item 42;
//       docs/plans/wavee/cache-integrity-and-playlist-diff-implementation.md §2 + §3.3 "Freshness" (§6, wave D3)
//
// ── WHAT THE FRAME ALREADY DRAWS (do not duplicate) ──────────────────────────────────────────────────────────────────
//
// Detail.Frame owns the rail and hero scaffolds, the Play pill, the heart, Share, the meta row and its shimmer, the notice
// strip, the chart caption, the tone plane and the table. This page hands it a FrameSpec VALUE, a TableProfile and the
// slots Playlist.UI.cs builds:
//   Cover        → CoverSlot         the editor (hover scrim · JPEG drop · saving) or the art / mosaic
//   Title        → TitleSlot         the inline editor (AnimatedSwap box + the status row)
//   Attribution  → AttributionSlot   the pile / owner row + the invite affordance
//   Description  → DescriptionSlot   the inline description editor (EditableMetadata only)
//   Pulse        → DaylistStrip      the flip countdown (daylist only)
//   LikedFacts   → User.FactsPanel   the facts bento (owner B), when FactsHas
//
// ── ROW 2 (P5 Z6b1, contract 1.26) ───────────────────────────────────────────────────────────────────────────────────
//
// A band-style structure (Zune) draws the page's title, its views and its actions in its band's row 2, so the page publishes them through the
// `PageChromeSink` the content host provides around the page (the album's pattern, Album.Page.cs): the view "Songs" (current: the page itself) and the
// actions Play and Shuffle (disabled while the list is known to be empty) and, on a playlist that is not the viewer's own, Save / Saved (the word follows
// the saved set). The inputs are folded into a value the render computes; a keyed effect hands it to a signal, and an auto-tracked effect (it also reads
// the saved set) publishes the row, so a save elsewhere re-words the action without re-rendering the page. Classic draws its own head and reads none of it.
//
// ── DEMAND (the GateAlbumPage pattern) ───────────────────────────────────────────────────────────────────────────────
//
// Once per (playlist slot, scope epoch): PlaylistFields.All + the membership through THE OPEN RULE (§6: ListOpen.Open,
// Surface.Page) — the first open of a session revalidates (an Unknown list comes off the disk and the edge door chains its
// /diff), a fresh list paints, a stale one paints what it holds and revalidates behind it; only a rolling list (a daylist)
// holds the reveal on its /diff, for at most ListFreshness.BlockingBudgetMs (ListOpenPolicy.HoldsReveal). The hold reaches the table through its own readiness (HeldRows: the reveal gate reads State/Count), never a page probe. A
// parked page coming back opens again as a Revisit (asks, never holds). As the membership lands: the member rows
// (Row | Audio | Tags | Video), the owner + adders' profiles, and the facts refold (Playlist.Refold — the Added-by / Date /
// Video column facts and the meta line's duration, written only when they moved).

using System.Runtime.InteropServices;
using System.Text;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Contracts = Wavee.Theming.Contracts;

namespace Wavee;

public readonly partial struct Playlist
{
    // ══ 1. INSTALL ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Owner O's ONE install. Called once by the composition root after <c>Track.InstallActions()</c>: the six
    /// routes (WP-5.O §2.1), the seams still unassigned (§2.6; <c>Playback.Audio.LocalPath</c> is WP-6.T's, amendment 3),
    /// and the playlist verbs nobody registered before (first registration wins).</summary>
    public static void InstallPages()
    {
        Shell.SetPage(Shell.RouteKind.Playlist, PageFor);
        Shell.SetPage(Shell.RouteKind.MixTransition, static (in Shell.Route _) => Embed.Comp(static () => new MixEditorPage()));   // #48 Mix: the editor full-page
        Shell.SetPage(Shell.RouteKind.Local, LocalCollectionPage.PageFor);   // #240 P2: "On this PC", the collection page (Songs = this list's table)
        Shell.SetPage(Shell.RouteKind.Liked, User.LikedPageFor);
        Shell.SetPage(Shell.RouteKind.LibraryAlbums, User.LibraryPageFor);
        Shell.SetPage(Shell.RouteKind.LibraryArtists, User.LibraryPageFor);
        Shell.SetPage(Shell.RouteKind.LibraryPodcasts, User.LibraryPageFor);
        Shell.SetPage(Shell.RouteKind.LibraryAudiobooks, User.LibraryPageFor);
        // Spotify's listen-later playlist is Your Episodes: every navigation to it (a pin, a menu, history) opens the
        // Podcasts library's Your Episodes view instead of a playlist page.
        Shell.Redirect = static route => IsYourEpisodesRoute(route) ? User.YourEpisodesRoute() : null;

        Fetch.ListSettled = ListOpen.Settled;   // wave D3: an unchanged /diff releases a page's reveal hold at once (Playlist.Open.cs)
        Controls.Library ??= User.LibrarySeam;
        User.InstallSaveVerb();   // the container menus' Save / Follow, through that same seam
        Drag.LikedChipArt ??= User.LikedChipArt();
        Shell.PickAndPlayFile ??= PickAndPlay;
        Track.MenuSeams.RemoveRows ??= static (host, _) =>
        {
            if (Entities.Current.Playlists.TryGetSlot(host.Playlist.Id, out int slot))
                Spotify.PlaylistEdits.RemoveRows(new Playlist(slot), host.Rows);
        };
        Track.MenuSeams.MoveRows ??= Spotify.PlaylistEdits.MoveToPlaylist;
        RegisterActions();
    }

    /// <summary><see cref="Shell.RouteKind.Playlist"/> (subject = the playlist uri). The Local Files list opened by its uri is the "On this PC"
    /// page, as its own route is (#240 P2).</summary>
    // MOUNT POINT (stage B contract)
    public static Element PageFor(in Shell.Route route)
    {
        if (route.Subject.IsValid && route.Subject.Text == LocalFilesUri) return LocalCollectionPage.PageFor(route);
        string routeKey = Shell.NameOf(route);
        // The AI DJ's list is a station, not a list of rows: its own page (Entities/Dj.Page.cs). A cold row learns it later: the page below.
        if (DjScreen.Is(route.Subject)) return DjScreen.PageFor(route.Subject, routeKey);
        return Embed.Comp(new PageProps(route.Subject, routeKey), static () => new PlaylistPage())
            with { Key = "playlist-page:" + routeKey };
    }

    sealed record PageProps(EntityUri Subject, string RouteKey);

    /// <summary>Is this a playlist route to the account's Your Episodes (<see cref="Playlist.IsYourEpisodes"/>)? The
    /// row's format when this session has one, else the account's known listen-later uri.</summary>
    static bool IsYourEpisodesRoute(in Shell.Route route)
    {
        if (route.Kind != Shell.RouteKind.Playlist || !route.Subject.IsValid) return false;
        string uri = route.Subject.Text;
        var format = Entities.Current.Playlists.TryGetSlot(uri.AsSpan(), out int slot) ? new Playlist(slot).Format : PlaylistFormat.None;
        return YourEpisodesRules.Is(format, uri, Spotify.Podcasts.KnownSavedUri);
    }

    /// <summary>0.2.9 <c>PlaylistCreateIntent</c>: a create that NAVIGATED arms its uri (the shared patch to
    /// <c>Spotify.Library.StartCreate</c>); the title editor takes it once and opens in edit mode (item 37).</summary>
    public static class PlaylistCreateIntent
    {
        static readonly HashSet<string> s_armed = new(StringComparer.Ordinal);
        public static void Arm(string uri) { if (uri.Length > 0) s_armed.Add(uri); }
        /// <summary>True exactly once per <see cref="Arm"/>.</summary>
        public static bool Take(string uri) => uri.Length > 0 && s_armed.Remove(uri);
    }

    /// <summary>The overlay the last mounted playlist page saw — where a context-menu verb with no overlay seam of its
    /// own (rename, invite, the picker) opens (<see cref="ActionServices"/> carries none; see the report's gaps).</summary>
    static readonly RootState<IOverlayService?> s_overlayState = new("Playlist.Overlay");   // ROOT-LIFETIME (RootScope.cs)
    static IOverlayService? s_overlay { get => s_overlayState.Value; set => s_overlayState.Value = value; }

    static IOverlayService? ActionOverlay => !Controls.IsNullOverlay(s_overlay) ? s_overlay
                                           : !Controls.IsNullOverlay(Track.DrawerOverlay) ? Track.DrawerOverlay : null;

    /// <summary>A Spotify account scope with a session that can send (0.2.9 <c>SpotifyEditsLive</c>). SUBSCRIBES to the
    /// session phase — read it in a render.</summary>
    static bool EditsLiveNow()
    {
        var scope = Entities.Current;
        bool account = scope is not null && scope.Key.Provider == "spotify" && scope.MeSlot > Table.None && scope.Key.Account.Length > 0;
        return SpotifyEditsLiveOf(account, Spotify.Status.Value == Spotify.SessionPhase.Online);
    }

    // ══ 2. THE PAGE ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The page render's gate value (W3-A3, the value gates): exactly what <c>PlaylistPage.Render</c> and its
    /// <c>IdentityOf</c> read off the tables — the playlist row (title, cover, saves, count, caps, flags, description,
    /// chart, daylist, share, notice), the membership edge's state and version plus every member's version (the meta
    /// line's duration and its "durations known" arm), the owner row (name, avatar), the recommendations edge's state
    /// (the Recommended section's mount), the tuning edge's version (the Tune affordance), the session's edit-path
    /// verdict, the facts bento's presence, and whether the open's revalidation is HOLDING the list (<see cref="ListOpen"/>:
    /// the meta line's count and duration are the list's, so they wait with it). The seven table counters are read INSIDE
    /// the memo that computes this, so a publication that leaves it equal — a cover grading, an unrelated row, a straggler
    /// on another page's edge — never re-renders the page, rebuilds its <c>Detail.Identity</c> or pushes a new
    /// <c>FrameSpec</c>.</summary>
    /// <param name="Membership">The membership edge's READINESS (<c>EdgeTableBase.Readiness</c>, G-050), never its raw
    /// <c>State</c>: an Unknown list whose last ask failed — or was answered with nothing — must reach the identity as
    /// <see cref="EdgeState.Failed"/>, because the meta line's loading arm is the membership's (see
    /// <see cref="PageRules.MetaArmFor"/>).</param>
    public readonly record struct PageStamp(uint Epoch, int Slot, uint Row, EdgeState Membership, uint MembersEdge, ulong Members,
                                            int OwnerSlot, uint Owner, EdgeState Recommendations, uint Tuning, bool EditsLive, bool Facts,
                                            bool Holding, int TrackCount, bool CountKnown, int Saves, bool SavesKnown, MetaParts Parts = MetaParts.Whole);

    /// <summary>Is there more to come for the meta line: a song's duration, or the owner whose name stands on it (<c>PlaylistPage.PartsOf</c>)?</summary>
    public enum MetaParts : byte
    {
        /// <summary>No: every part is there, or its request ended without it (Absent, Failed: without internet every request ends at once).</summary>
        Whole,
        /// <summary>A part is missing that nobody has asked for yet (the page's own ask is about to go out), or the list itself is still landing.</summary>
        Open,
        /// <summary>A request for a missing part is out.</summary>
        Coming,
    }

    /// <summary>What the hero's meta line ("N songs · 2 hr 59 min") shows. THREE answers, never a fourth.</summary>
    public enum MetaArm : byte
    {
        /// <summary>A fact is genuinely on its way: the open's own budgeted hold, or a membership nobody has answered
        /// YET. <c>Detail.MetaRow</c> paints the shimmer bar shaped "00 songs · 0 hr 00 min".</summary>
        Loading,
        /// <summary>A count can be stated.</summary>
        Text,
        /// <summary>Nothing can be stated and nothing more is coming. The row leaves the hero entirely
        /// (<c>Detail.Identity.Meta</c> null + <c>MetaLoading</c> false ⇒ the hero's <c>Meta</c> flag is false and the
        /// block is never added) rather than shimmer at a fact that will not arrive.</summary>
        Absent,
    }

    /// <summary>WHAT A RUN OF THE PAGE'S DEMAND EFFECT WILL ACTUALLY DO — and therefore the one thing besides the slot
    /// and the scope epoch that its dep key must carry (<see cref="PageRules.DemandArmFor"/>).</summary>
    public enum DemandArm : byte
    {
        /// <summary>NOTHING: the playlist ROW is not valid yet, so <c>Demand</c> returns before it asks for anything —
        /// and THE OPEN (<c>ListOpen.Open</c> + <c>HeldRows.Opened</c>) sits behind that guard.</summary>
        Bail,
        /// <summary>The whole demand, ending in THE OPEN.</summary>
        Open,
    }

    /// <summary>What <c>DemandRows</c> should ask of the owner slot. CollaboratorSlots often excludes the owner, so
    /// Identity=0 is not "Ensure above owns this" — the owner has to be named explicitly.</summary>
    public enum OwnerAsk : byte
    {
        /// <summary>The owner row is Full (or there is no slot): do not ask.</summary>
        None,
        /// <summary>Identity is not known: <c>Entities.Ensure</c> the owner for <see cref="UserFields.Identity"/>.</summary>
        Ensure,
        /// <summary>Identity is known at Thin: invalidate so the Full profile/avatar can land.</summary>
        Invalidate,
    }

    /// <summary>The playlist page's engine-free decisions (the pure half <c>Wavee.Tests</c> pins): which optional
    /// sections mount, the meta line's arm, when the demand effect must run again, and the two value-cache masks the
    /// render keys its profile and slots on.</summary>
    public static class PageRules
    {
        /// <summary>THE DEMAND EFFECT'S ARM (the fix for an eternal shimmer, take two — the OPEN side of it).
        /// <para>The demand runs once per (playlist slot, scope epoch) and opens the list at its end. It bails first on
        /// a row that is not yet valid — and NEITHER the slot NOR the scope epoch moves when that row lands: only the
        /// row's own version does. So a cold navigation whose first effect drain saw a not-yet-valid row never ran the
        /// demand again, <c>HeldRows.Opened</c> was never reached, and the page's reveal source stayed on its PRE-open
        /// rule (<c>ListOpen.WouldHold</c> — a re-decide with nothing to wake it) for the life of the page. The meta
        /// line therefore shimmered until an unrelated re-render asked again.</para>
        /// <para>This is what the dep key carries instead: WHAT the run will do, not merely which row it is about. The
        /// arm moves exactly once per page, when the row lands, which is the one transition that strands the open —
        /// and a re-run is cheap, because <c>Opened</c> is idempotent and an open that JOINS its own record writes
        /// nothing (<c>ListOpenPolicy.Decide</c>: no ask, no stamp, the same hold).</para></summary>
        public static DemandArm DemandArmFor(bool rowValid)
            => !rowValid ? DemandArm.Bail : DemandArm.Open;

        /// <summary>What to ask of the playlist's owner row. Identity unknown ⇒ Ensure (Pathfinder refuses to seal
        /// Identity on a nameless ownerV2, so a page that never Ensures the owner paints a blank name forever).
        /// Identity known below Full ⇒ Invalidate the Thin card/header name so the profile/avatar can land.
        /// Full ⇒ nothing.</summary>
        public static OwnerAsk OwnerAskFor(bool knownIdentity, Authority authority)
            => !knownIdentity ? OwnerAsk.Ensure
             : authority < Authority.Full ? OwnerAsk.Invalidate
             : OwnerAsk.None;

        /// <summary>THE META LINE'S ARM (the fix for an eternal shimmer). <c>Detail.MetaRow</c> paints a
        /// <c>SkelRegionEl</c> whose <c>Pending</c> is hard-wired true and whose <c>Failed</c> is hard-wired false, so
        /// an identity that says "loading" and never stops says it FOREVER — the page is the only thing that can end
        /// that state, and it must be able to end it in every case.
        /// <list type="bullet">
        /// <item><paramref name="holding"/> (the open's revalidation hold, <see cref="ListOpen"/>) ⇒
        /// <see cref="MetaArm.Loading"/>: the count and duration ARE the list's, so they wait with it — and that hold
        /// carries its own budget (<see cref="ListFreshness.BlockingBudgetMs"/>), so it always ends.</item>
        /// <item>a count the page can state ⇒ <see cref="MetaArm.Text"/>: the header's own length
        /// (<paramref name="countKnown"/>), resident rows, or a membership that ANSWERED — Complete with no rows is a
        /// real, renderable "0 songs" (ch 03 §7).</item>
        /// <item>a membership that FAILED, with no count to fall back on ⇒ <see cref="MetaArm.Absent"/>.</item>
        /// <item>otherwise ⇒ <see cref="MetaArm.Loading"/>: the ask is out (the page's own
        /// <c>ListOpen.Open</c>) and its answer — landing, failing or answering with nothing — moves
        /// <paramref name="readiness"/> off Unknown.</item>
        /// </list>
        /// <para><b>Why the count cannot simply be demanded.</b> <see cref="PlaylistFields.TrackCount"/> is named by no
        /// route in <see cref="FetchRoutes"/> (its own doc says so: "no route names this bit in its Primary/Groups") —
        /// only the one decoder that actually sees the wire's length fills it, and that decoder IS the membership read.
        /// "Ask for the count" is not a thing this page can do, so the meta line's loading state is the MEMBERSHIP's,
        /// and it must therefore read the membership's FAILURE too. <paramref name="readiness"/> is
        /// <c>EdgeTableBase.Readiness</c>, which is the only reading that ever answers
        /// <see cref="EdgeState.Failed"/>.</para></summary>
        public static MetaArm MetaArmFor(bool holding, EdgeState readiness, bool countKnown, int residentRows)
        {
            if (holding) return MetaArm.Loading;
            if (countKnown || residentRows > 0 || readiness is EdgeState.Complete or EdgeState.Partial) return MetaArm.Text;
            return readiness == EdgeState.Failed ? MetaArm.Absent : MetaArm.Loading;
        }

        /// <summary>The Recommended Songs section mounts for an editable Spotify playlist on a remote route, once a live
        /// edit path exists OR the recommendations edge has already answered (a signed-out reopen keeps a landed
        /// batch; item 58: absent under <c>--fake</c> until the edge lands).</summary>
        public static bool ShowsRecommendations(bool editable, bool spotify, bool editsLive, EdgeState recommendations)
            => editable && spotify && (editsLive || recommendations != EdgeState.Unknown);

        /// <summary>The <c>TableProfile</c> cache key: every input that changes the profile VALUE, and nothing else.</summary>
        public static int ProfileMask(bool editable, bool recs, bool tune, float lensExtent)
            => (editable ? 1 : 0) | (recs ? 2 : 0) | (tune ? 4 : 0) | ((int)lensExtent << 4);

        /// <summary>The <c>FrameSlots</c> cache key: which optional slots are present.</summary>
        public static int SlotsMask(bool editableMeta, bool daylist, bool facts, bool recs = false)
            => (editableMeta ? 1 : 0) | (daylist ? 2 : 0) | (facts ? 4 : 0) | (recs ? 8 : 0);
    }

    sealed class PlaylistPage : Component
    {
        Scope? _scope;
        EntityUri _subject;
        Playlist _playlist;
        string? _visibleCover;
        /// <summary>The meta line's words while the line stands on this page (<see cref="IdentityOf"/>); null until it has been shown whole.</summary>
        string? _metaStands;
        IOverlayService? _overlay;
        /// <summary>The open's revalidation holds the list (<see cref="PageStamp.Holding"/>), and with it the parts of the head that turn over with
        /// the list (<see cref="HeldCover"/>, <see cref="IdentityOf"/>).</summary>
        bool _headHeld;

        // value caches: an equal re-render costs the frame and the table nothing
        HeldRows? _source;
        int _sourceSlot = -1;
        Track.TableProfile? _profile;
        int _profileMask = -1;
        Detail.FrameSlots? _slots;
        int _slotsMask = -1;
        // The identity VALUE, rebuilt only when the stamp it was computed under moved: IdentityOf walks the whole
        // membership and mints half a dozen strings, and the frame's own _spec.SetIfChanged already short-circuits an
        // equal spec — so an unmoved identity must cost nothing above the compare.
        Detail.Identity? _identity;
        PageStamp _identityFor;
        /// <summary>The owner slot whose thin profile this page already re-asked (<see cref="DemandOwner"/>).</summary>
        int _ownerAsked = Table.None;
        readonly User.LensCell _lens = new();

        readonly Detail.FrameActions _actions, _actionsReadOnly;
        readonly Action _inviteAction;
        Detail.FrameActions? _actionsShown;
        readonly Func<ColorF> _accent;
        readonly Func<PageStamp> _stamp;
        readonly Action _demand, _demandRows, _observe, _activated, _tune, _holdExpired, _toYourEpisodes, _bindTune;
        /// <summary>#48 Mix: the list bar's toggle and its lit read (built once; they read the page's playlist at call time).</summary>
        readonly Action _mixToggle;
        readonly Func<bool> _mixLit;
        readonly Func<IReadOnlyList<MenuFlyoutItem>> _mixMenu;
        /// <summary>#48 Mix M8: Smart reorder's panel on this page (Entities/Mix.Reorder.cs); it takes the slot while open.</summary>
        readonly MixReorderSession _mixReorder = new();
        readonly Func<Element?> _mixStrip;
        readonly Action _bindMix;
        /// <summary>Tune's strip and its state on this page (the strip opens inline under the list bar).</summary>
        readonly TuneSession _tuneSession = new();
        /// <summary>The list's own filter chips on this page (Entities/Playlist.Filters.cs): which is on and the rows it brought.</summary>
        readonly ListFilterSession _filterSession = new();
        readonly Func<Element?> _filterBar;
        /// <summary>Do the list's rows carry notes (the filter bar's Notes toggle)?</summary>
        readonly Func<bool> _hasNotes;
        readonly Action _bindFilters;
        string _routeKey = "";
        /// <summary>The open hold's deadline wake (<see cref="HoldExpired"/>), re-armed from its own fire while the hold
        /// still has budget — a wake that lands a frame early must not be the last one.</summary>
        TimerHandle _holdWake;
        /// <summary>The demand's dep key as the last render keyed it, and as the demand last ran it: unequal while a run of the demand is QUEUED
        /// (keyed effects drain after the frame's present, so a render that moved the key has an open on its way). <see cref="HoldExpired"/>
        /// reads the pair: a pre-open window whose open is queued is not spent.</summary>
        DepKey _demandKey, _demandRan;
        readonly Func<bool> _editable;
        readonly Func<DragPayload, int?, bool> _deposit;
        readonly Func<ReadOnlySpan<RowRef>, int, bool> _moveRows;
        readonly Func<float> _lensExtent;
        readonly Action<IReadOnlyList<int>> _removeRows;
        readonly Func<Element?> _recs, _lensHeader;
        readonly Func<Element> _recsAside;
        readonly Func<float, Element> _cover, _compactCover, _attribution, _description, _facts;
        readonly Func<float, float, Element> _title;
        readonly Func<Element> _pulse;

        // ── row 2 (P5 Z6b1): what the band draws for this page (see the file header) ──
        Contracts.PageChromeSink _sink = Contracts.PageChromeSink.None;
        ChromeInputs _chromeNext;
        readonly Signal<ChromeInputs> _chromeIn = new(default);
        readonly Action _syncChrome, _publishChrome, _playChrome, _shuffleChrome, _noView;

        /// <summary>What row 2 says: the playlist, its title once known, the heart's presence (not the viewer's own, not Local Files) and whether the list is
        /// known to be empty (Play and Shuffle are drawn disabled then).</summary>
        readonly record struct ChromeInputs(bool Valid, EntityUri Subject, string? Title, bool Save, bool Empty, bool Pending = false, bool Dj = false);

        public PlaylistPage()
        {
            _accent = () => AccentOf(_playlist);
            _stamp = Stamp;
            _demand = Demand;
            _demandRows = DemandRows;
            _observe = () => ListOpen.Observe(_playlist.Slot);
            _holdExpired = HoldExpired;
            _toYourEpisodes = ToYourEpisodes;
            _activated = Activated;
            _tune = _tuneSession.Toggle;
            _bindTune = () => _tuneSession.Bind(_playlist);
            _bindFilters = () => _filterSession.Bind(_playlist);
            _hasNotes = () => _source?.HasNotes ?? false;
            _filterBar = () => Embed.Comp(new ListChipBarProps(_filterSession, _playlist, _hasNotes), static () => new ListChipBar()) with { Key = "list-chips" };
            _mixToggle = () => MixMenu.Toggle(_playlist);
            _mixMenu = () => MixMenu.Items(_playlist, _mixReorder.Open);
            _bindMix = () => _mixReorder.Bind(_playlist);
            _mixStrip = () => _mixReorder.Strip();
            _mixLit = () => { _ = Entities.Current.Playlists.Changed.Value; return MixMenu.Lit(_playlist); };
            _editable = () => _playlist.Editable;
            _deposit = Deposit;
            _moveRows = (rows, at) => Spotify.PlaylistEdits.MoveRows(_playlist, rows, at);
            _lensExtent = () => User.LensExtentFor(_lens, DetailKind.Playlist);
            _removeRows = rows => Spotify.PlaylistEdits.RemoveRows(_playlist, rows);
            _recs = () => RecommendationsSection(_playlist);
            _recsAside = () => RecommendationsSection(_playlist);
            _lensHeader = () => User.LensHeader(_lens, DetailKind.Playlist);
            _cover = size => HeldCover(size, CoverSlot(_playlist, size));
            // The rail's strip cover (Classic, Zune) hands over in place like the hero's (a regenerated Mix's new cover).
            _compactCover = size => HeldCover(size, CoverArt(_playlist, size, handOver: true));
            _attribution = w => AttributionSlot(_playlist, w);
            _description = w => DescriptionSlot(_playlist, w);
            _facts = w => User.FactsPanel(_source!, DetailKind.Playlist, _lens, w, false);
            _title = (size, lineHeight) => TitleSlot(_playlist, size, lineHeight);
            _pulse = () => DaylistStrip(_playlist, compact: true, _accent);
            _syncChrome = () => _chromeIn.SetIfChanged(_chromeNext);
            _publishChrome = PublishChrome;
            _playChrome = () => { var pl = _playlist; if (pl.IsValid) DetailVerbs.PlayContext(pl.Uri)(); };
            _shuffleChrome = Shuffle;
            _noView = static () => { };
            _actions = new Detail.FrameActions
            {
                Shuffle = Shuffle, More = MoreMenu, CoverDrag = CoverPayload, DepositOnPage = _deposit,
                GoLibrary = static () => Shell.GoTo(new Shell.Route(Shell.RouteKind.LibraryAlbums)),
            };
            _actionsReadOnly = _actions with { DepositOnPage = null };
            _inviteAction = () => { var pl = _playlist; if (pl.IsValid && !Controls.IsNullOverlay(_overlay)) OpenAccessPanel(_overlay, pl, null, FlyoutPlacement.BottomEdgeAlignedLeft); };
        }

        public override Element Render()
        {
            var p = UseProps<PageProps>();
            uint scopeEpoch = Entities.ScopeEpoch.Value;          // FIRST: a scope switch re-points every table below
            var scope = Entities.Current;
            var overlay = UseContext(Overlay.Service);
            _overlay = overlay;
            if (!Controls.IsNullOverlay(overlay)) s_overlay = overlay;

            if (!ReferenceEquals(_scope, scope) || !_subject.Equals(p.Subject))
            {
                _scope = scope;
                _subject = p.Subject;
                // The factory allocates an empty row for an unseen uri: the page binds it at once and Ensure fills it.
                _playlist = p.Subject.IsValid && p.Subject.Kind == EntityKind.Playlist ? Entities.Playlist(p.Subject) : default;
                _source = null;
                _identity = null;
                _visibleCover = null;
                _metaStands = null;
                _ownerAsked = Table.None;
            }
            _routeKey = p.RouteKey;
            var pl = _playlist;
            // The source BEFORE the gate: the stamp's Facts arm scans it (User.FactsHas), so it must exist by then. It is the
            // playlist's rows with the open's hold folded into their readiness (HeldRows) — the table's reveal gate reads it.
            if (pl.IsValid && (_source is null || _sourceSlot != pl.Slot))
            {
                _source = new HeldRows(pl);
                _sourceSlot = pl.Slot;
            }
            // THE DEMAND, keyed on what a run of it will DO (PageRules.DemandArmFor) as well as on which row it is
            // about: the demand bails on a row that is not valid yet, and neither the slot nor the scope epoch moves
            // when that row lands — so without the arm a cold navigation stranded the open behind that guard forever
            // and the page kept its PRE-open reveal rule for good. Re-running the demand is cheap (HeldRows.Opened is
            // idempotent; an open that joins its own record asks nothing and stamps nothing).
            _demandKey = DepKey.From(pl.Slot, (int)scopeEpoch, (int)PageRules.DemandArmFor(pl.IsValid), 0);
            UseEffect(_demand, _demandKey);
            UseEffect(_demandRows);
            // The open's revalidation: subscribed to the tables that publish its answer, settled when the model says how it ended.
            UseEffect(_observe);
            // Shell.Redirect's late half: a cold open of Your Episodes (format unknown, account's listen-later uri never
            // discovered) only learns what this list is from the page's own read — then the page hands its history
            // entry to the Podcasts library's Your Episodes view.
            UseEffect(_toYourEpisodes, DepKey.From(pl.IsValid && pl.IsYourEpisodes ? 1 : 0));
            // …and the OTHER way that hold ends: its budget simply running out. That edge is the wall clock's, not a
            // table's — nothing settles and nothing publishes — so this page, the only surface holding, arms it on the
            // frame clock and settles it itself (ListOpen.ExpireHold ⇒ Changed ⇒ the Stamp memo below re-runs with
            // Holding false and the meta line's arm flips off Loading). Without it the shimmer stood until something
            // unrelated re-rendered the page, which is exactly why resizing the window "fixed" it.
            // UseTimeout arms from mount and RE-ARMS on a dep change, so the fire that counts is the one keyed on the
            // hold this page actually took; HoldExpired re-checks rather than assuming, and re-arms itself while
            // budget is left.
            // The SAME wake also bounds the PRE-open window. The first frames render before the demand effect has
            // opened anything, and until then the source answers by RE-DECIDING the plan (ListOpen.WouldHold) — a
            // clock-dependent answer with no record behind it, so nothing settles, nothing publishes and ExpireHold
            // has nothing to do. HeldRows.HeldForMs is whichever bound is live (the record's remaining budget after
            // the open, the re-decide's own deadline before it), so one timer covers both.
            int holdLeftMs = _source?.HeldForMs ?? 0;
            _holdWake = UseTimeout(_holdExpired, holdLeftMs + ListOpenPolicy.HoldWakeSlackMs, DepKey.From(pl.Slot, holdLeftMs));
            // 0 while no lens is on, 36 while one is (ch 04 item 34): a memo, so a filter edit that does not flip the answer
            // never re-renders the page. Hooks before the early return.
            var lensMemo = UseComputed(_lensExtent);
            // THE gate (W3-A3): the seven table counters and the session phase are subscribed inside this memo, and the
            // memo's equality cut-off resolves an equal stamp CLEAN without running the body below — in real mode the
            // tables publish nearly every frame while rows and covers stream in, and only a stamp that moved rebuilds
            // the identity and the frame spec.
            var stamp = UseComputed(_stamp).Value;
            // Coming back to a parked page: the daylist rollover ladder re-decides and the list opens again as a Revisit
            // (a preallocated delegate — no per-render alloc).
            UseActivation(onActivated: _activated);

            // Row 2 (P5 Z6b1): the inputs this render knows, handed to the publishing effect. Hooks before any early return.
            _sink = UseContext(Contracts.PageChromeSink.Context);
            _chromeNext = ChromeOf(pl);
            UseEffect(_syncChrome, DepKey.From(_chromeNext.GetHashCode()));
            UseEffect(_publishChrome);
            // Another playlist on this page starts with Tune shut and nothing applying.
            UseEffect(_bindTune, DepKey.From(pl.Slot));
            UseEffect(_bindFilters, DepKey.From(pl.Slot));
            UseEffect(_bindMix, DepKey.From(pl.Slot));

            if (!pl.IsValid) return Controls.Vacancy(Controls.VacancyVoice.Error);
            // A cold row whose attributes say it is the DJ: the DJ's own page from here on (Entities/Dj.Page.cs).
            if (pl.IsDj) return DjScreen.PageFor(pl.Uri, p.RouteKey);

            // Your own playlist has no heart (tuned Classic D1): following it means nothing; a followed one keeps it as Unfollow.
            var cfg = pl.IsOwner ? Detail.Config.Playlist with { Heart = HeartMode.None }
                : Detail.Config.Playlist;
            bool editable = pl.Editable;
            bool recs = PageRules.ShowsRecommendations(editable, pl.Uri.Provider == EntityProvider.Spotify, stamp.EditsLive, stamp.Recommendations);
            bool tune = HasTuneChoice(pl) && pl.TuningCurrent;
            bool facts = stamp.Facts;
            float lensExtent = lensMemo.Value;

            // #48 Mix: the toggle shows on a mixed playlist, or on the user's own one Spotify says may be mixed (kind 235).
            bool mixable = MixMenu.Offered(pl);
            // The list's own chips (Your Top Songs' "Performances"…): the chip rail, and while one is on its rows in place of the list's. Those
            // rows' indexes are not the list's, so nothing that writes the list by index (move, remove, drop, the recommendations' add) stands.
            bool chips = ListFilters.Of(pl).Length > 0;
            var chipRows = chips ? _filterSession.Source : null;
            bool filtered = chipRows is not null;
            if (filtered) { editable = false; recs = false; }
            int profileMask = PageRules.ProfileMask(editable, recs, tune, lensExtent) ^ (mixable ? 1 << 30 : 0) ^ (chips ? 1 << 29 : 0) ^ (filtered ? 1 << 28 : 0);
            if (_profile is null || _profileMask != profileMask)
            {
                _profileMask = profileMask;
                _profile = Track.TableProfile.From(cfg) with
                {
                    Editable = filtered ? null : _editable,
                    Deposit = editable ? _deposit : null,
                    MoveRows = editable ? _moveRows : null,
                    RemoveRows = editable ? _removeRows : null,
                    Recommendations = recs ? _recs : null,
                    Tune = tune ? _tune : null,
                    TuneStrip = tune ? _tuneSession.Strip : mixable ? _mixStrip : null,
                    TuneLit = tune ? _tuneSession.Lit : null,
                    MixToggle = mixable ? _mixToggle : null,
                    MixLit = mixable ? _mixLit : null,
                    MixMenu = mixable ? _mixMenu : null,
                    LensHeader = _lensHeader,
                    LensExtent = lensExtent,
                    ContentFilterBar = chips ? _filterBar : null,
                    // While a chip is on, its caption line stands under the rail (ListFilterBarProps.Caption).
                    ContentFilterExtent = chips ? Controls.ChipRailExtent + (filtered ? Theming.Contracts.ListFilterBarProps.CaptionLine : 0f) : 0f,
                    Drawer = Track.DrawerSeam,
                };
            }

            bool editableMeta = pl.EditableMetadata;
            bool daylist = pl.DaylistExpiresAt > 0;
            int slotsMask = PageRules.SlotsMask(editableMeta, daylist, facts, recs);
            if (_slots is null || _slotsMask != slotsMask)
            {
                _slotsMask = slotsMask;
                _slots = new Detail.FrameSlots
                {
                    Cover = _cover,
                    CompactCover = _compactCover,
                    Title = editableMeta ? _title : null,
                    Attribution = _attribution,
                    Description = editableMeta ? _description : null,
                    Pulse = daylist ? _pulse : null,
                    LikedFacts = facts ? _facts : null,
                    // The Huge aside's body (C-Playlist-Huge): the recommended songs move there from the list's tail while it is docked.
                    Aside = recs ? _recsAside : null,
                };
            }

            // editableMeta is a function of the row's caps and notice — both inside stamp.Row — so the stamp alone keys
            // the identity cache.
            var identity = _identity;
            if (identity is null || stamp != _identityFor)
            {
                _identityFor = stamp;
                identity = IdentityOf(pl, editableMeta, stamp.Holding, stamp.Parts);
                _identity = identity;
            }
            // The cover slot reads it when the frame invokes it (the identity moves with it, so the hero re-renders).
            _headHeld = stamp.Holding;

            return Detail.Frame(new Detail.FrameSpec
            {
                Identity = identity,
                Config = cfg,
                Source = chipRows ?? _source,
                Profile = _profile,
                Actions = ActionsFor(editable ? _actions : _actionsReadOnly, tune, InviteAllowed(pl)),
                Slots = _slots,
                RouteKey = p.RouteKey,
            });
        }

        /// <summary>The frame's verbs with the hero's optional pair: Tune (the list has a tune choice) and Invite (<see cref="InviteAllowed"/>). Equality is
        /// presence only, so the instance is kept while the presence holds.</summary>
        Detail.FrameActions ActionsFor(Detail.FrameActions basis, bool tune, bool invite, bool shuffle = true)
        {
            // The DJ forbids shuffle (dj-disallow): its page offers no Shuffle beside Play.
            var next = basis with { Tune = tune ? _tune : null, TuneLit = tune ? _tuneSession.Lit : null, Invite = invite ? _inviteAction : null,
                                    Shuffle = shuffle ? basis.Shuffle : null };
            if (_actionsShown is { } shown && shown.Equals(next) && ReferenceEquals(shown.DepositOnPage, basis.DepositOnPage)) return shown;
            return _actionsShown = next;
        }

        /// <summary>The cover, behind the head's hold (<see cref="IdentityOf"/>: the held copy's art is never shown): its skeleton square while the
        /// list is held on its revalidation, then the cover, crossfading in over it. ONE region in both states, so a page that was never held
        /// mounts its cover directly and a held one dissolves (never a cut).</summary>
        Element HeldCover(float size, Element cover)
            => new SkelRegionEl(
                Pending: _headHeld ? s_held : s_free, Failed: s_free, Content: () => cover,
                ShimmerSource: () => new BoxEl { Width = size, Height = size, Corners = CornerRadius4.All(Radii.Card) },
                OnFailed: null, Reveal: SkelReveal.FadeOnly, Style: Design.Skeleton, Group: null, SmoothResize: false);

        static readonly Func<bool> s_held = static () => true, s_free = static () => false;

        /// <summary>The invite affordance's gate, the owner menu's (<see cref="AppendOwnerItems"/>): an owner who can administrate the permissions, on a live edit
        /// path (item 58: absent under <c>--fake</c>).</summary>
        bool InviteAllowed(Playlist pl) => pl.IsOwner && pl.Live && pl.CanAdministratePermissions && EditsLiveNow();

        /// <summary>Row 2's inputs for <paramref name="pl"/> (default while there is no playlist).</summary>
        ChromeInputs ChromeOf(Playlist pl)
            => !pl.IsValid
                ? default
                : new ChromeInputs(true, pl.Uri, TitleOf(pl), Save: !pl.IsOwner, Empty: !pl.IsDj && pl.RowsState(0) == PlaylistRowsState.Empty,
                                   Pending: !pl.Knows(PlaylistFields.Identity), Dj: pl.IsDj);   // Identity.HeaderPending's own test

        /// <summary>Publishes row 2 (an auto-tracked effect: it reads the inputs signal and the saved set, so either moving re-publishes).</summary>
        void PublishChrome()
        {
            var c = _chromeIn.Value;
            if (!c.Valid) return;
            var views = new List<Contracts.PageView>(1) { new("songs", Loc.Get(Strings.Search.Songs), true, _noView) };
            var actions = new List<Contracts.PageAction>(3)
            {
                new("play", Loc.Get(Strings.Detail.Play), _playChrome, Contracts.PageActionKind.Play, !c.Empty),
                new("shuffle", Loc.Get(Strings.Detail.Shuffle), _shuffleChrome, Contracts.PageActionKind.Shuffle, !c.Empty && !c.Dj),   // the DJ forbids shuffle
            };
            if (c.Save && Controls.Library is { } lib)
            {
                string target = c.Subject.Text, title = c.Title ?? "";
                bool saved = lib.IsSaved(target);
                actions.Add(new Contracts.PageAction("save", Loc.Get(saved ? Strings.Menu.Saved : Strings.Menu.Save), () => lib.ToggleSaved(target, title),
                    Reserve: Loc.Get(saved ? Strings.Menu.Save : Strings.Menu.Saved)));
            }
            // The head unread keeps the verbs a shimmer with the head (contract 1.82, audit FU2b).
            _sink.Publish(new Contracts.PageChromeRow(views, actions, new Contracts.PageBackdrop(Bleed: null, TallWash: true), c.Title) { ActionsPending = c.Pending });
        }

        /// <summary>The gate's compute (the <c>UseComputed</c> body): reads the seven counters this page depends on —
        /// tracked, so a drain of any of them wakes the memo — plus the session phase and, through
        /// <c>_source.Held</c>, the source's own one-shot "the open has run" signal (<see cref="HeldRows.Opened"/>:
        /// <c>Held</c> answers by a DIFFERENT rule either side of it, so the flip has to reach this memo), and folds
        /// what the render and <see cref="IdentityOf"/> read into a <see cref="PageStamp"/>. <c>_playlist</c> and
        /// <c>_source</c> are Render's fields, written before the memo is read; the page is keyed on its route, so they
        /// change only together with a scope epoch the memo tracks. Runs one member loop (the fold) and the facts
        /// bento's early-exit scan per publication; allocates nothing once the open has run (the pre-open preview reads
        /// the list's stamps by uri — the first frame only, see <see cref="HeldRows"/>).</summary>
        PageStamp Stamp()
        {
            uint epoch = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            var e = scope.Edges;
            _ = scope.Playlists.Changed.Value;
            _ = scope.Tracks.Changed.Value;
            _ = scope.Users.Changed.Value;
            _ = e.PlaylistTracks.Changed.Value;
            _ = e.PlaylistTuning.Changed.Value;
            _ = e.PlaylistRecs.Changed.Value;
            _ = e.TrackArtists.Changed.Value;          // FactsHas: a keyed credit alone earns the bento
            _ = ListOpen.Changed.Value;                // the open's hold: taken, answered, out of budget
            // The open ITSELF — HeldRows.Held switches rule at it — is the source's own signal, read through Held below.
            bool editsLive = EditsLiveNow();           // subscribes to the session phase (item 58)
            var pl = _playlist;
            if (!pl.IsValid)
                return new PageStamp(epoch, pl.Slot, 0, EdgeState.Unknown, 0, RowFold.Seed, Table.None, 0, EdgeState.Unknown, 0, editsLive, false, false, 0, false, 0, false);
            int slot = pl.Slot;
            var owner = pl.Owner;
            bool holding = _source is not null && _source.Held;
            bool facts = _source is not null && User.FactsHas(_source, DetailKind.Playlist);
            // Readiness, not State: a failed / unanswered membership must MOVE the stamp, or the identity is never
            // rebuilt and the meta line keeps the shimmer it can no longer earn (PageRules.MetaArmFor).
            // TrackCount / Saves / Knows bits: IdentityOf reads them, so a quiet publish after HeldRows releases
            // must not keep an equal stamp (the Korean-page "tracks live, meta still shimmer until resize" failure).
            return new PageStamp(epoch, slot, pl.Version, e.PlaylistTracks.Readiness(slot), e.PlaylistTracks.Version(slot),
                                 RowFold.Rows(scope.Tracks, pl.TrackSlots), owner.Slot, RowFold.Version(scope.Users, owner.Slot),
                                 e.PlaylistRecs.State(slot), e.PlaylistTuning.Version(slot), editsLive, facts, holding,
                                 pl.TrackCount, pl.Knows(PlaylistFields.TrackCount), pl.Saves, pl.Knows(PlaylistFields.Saves),
                                 PartsOf(pl));
        }

        /// <summary>Is a later part of the meta line still on its way (<see cref="MetaParts"/>)? A row whose duration is unknown (the line gains
        /// "· 98 hr 18 min" when it lands), or the owner whose name is unknown (the line gains "QmusicNL" and the avatar): coming while their fields
        /// are in flight, whole once nothing is and nothing will be (offline, an answer that named nothing). One pass over the membership per
        /// publication, the same order as the fold beside it; allocates nothing.</summary>
        static MetaParts PartsOf(Playlist pl)
        {
            var scope = Entities.Current;
            bool open = pl.MembershipState != EdgeState.Complete && !scope.Edges.PlaylistTracks.IsFailed(pl.Slot);
            var owner = pl.Owner;
            if (owner.IsValid && NameOf(owner).Length == 0)
            {
                if (scope.Users.Inflight[owner.Slot] != 0) return MetaParts.Coming;
                open |= scope.Users.StateOf(owner.Slot, (uint)UserFields.Identity) == GroupState.Unasked;
            }
            var slots = pl.TrackSlots;
            for (int i = 0; i < slots.Length; i++)
            {
                var t = new Track(slots[i]);
                if (t.Knows(TrackFields.Duration)) continue;
                if (t.InFlight) return MetaParts.Coming;
                open |= scope.Tracks.StateOf(t.Slot, (uint)TrackFields.Duration) == GroupState.Unasked;
            }
            return open ? MetaParts.Open : MetaParts.Whole;
        }

        /// <summary>The identity snapshot every arm renders (ch 06 §7's table, read off the columns and the membership).
        /// Called only when the <see cref="PageStamp"/> moved (the cache in Render). <paramref name="holding"/>: the open's
        /// revalidation holds the list, and the meta line's count and duration ARE the list's — they shimmer with it
        /// rather than paint yesterday's numbers and then change.
        /// <para>THE HEAD WAITS WITH THE LIST (the owner's recording, 2026-11-15, Heartbreak Mix): the head the disk restores came with the list it
        /// describes (the membership answer owns the playlist-v2 header), so while the list is held on its revalidation the head is as unconfirmed
        /// as the rows. A personalised Mix regenerates under the same uri: its page showed yesterday's cover and description ("Justin Bieber, Avril
        /// Lavigne, Huh Gak and more"), then blanked the cover to grey and swapped both when the fresh answer landed. So the parts that turn over
        /// with the list (the cover, a followed list's description, the meta line) hold on their skeletons with the rows and land with them; the
        /// title, the owner and the verbs, which identify the list, paint at once. The hold is bounded by its budget
        /// (<see cref="ListFreshness.BlockingBudgetMs"/>): past it the held copy paints, and a later answer that moves it crossfades.</para></summary>
        Detail.Identity IdentityOf(Playlist pl, bool editableMeta, bool holding, MetaParts parts)
        {
            bool headHeld = holding;
            var slots = pl.TrackSlots;
            var state = pl.MembershipState;
            // THE reveal discipline the rest of the app already reads (EdgeTableBase.Readiness, G-050): an Unknown list
            // whose last ask FAILED — or was answered with nothing (MarkUnanswered's NoRoute) — reads Failed here. Raw
            // State never answers Failed, which is exactly why this line shimmered forever on a list nobody could read.
            var readiness = Entities.Current.Edges.PlaylistTracks.Readiness(pl.Slot);
            long totalMs = 0;
            bool durationsKnown = state == EdgeState.Complete;
            for (int i = 0; i < slots.Length; i++)
            {
                var t = new Track(slots[i]);
                totalMs += t.DurationMs;
                if (!t.Knows(TrackFields.Duration)) durationsKnown = false;
            }
            // A count this page can state WITHOUT the membership: the bit the one length-bearing decoder sets (a real
            // `length: 0` included, bug A1), or a nonzero count some answer wrote beside Identity.
            bool countKnown = (pl.Knows(PlaylistFields.TrackCount) || (pl.Knows(PlaylistFields.Identity) && pl.TrackCount > 0));
            var arm = PageRules.MetaArmFor(holding, readiness, countKnown, slots.Length);
            // The DJ's meta line is its list's own line ("All kinds of music, picked by your own AI DJ"), never "0 songs".
            if (pl.IsDj) arm = MetaArm.Text;
            bool metaLoading = arm == MetaArm.Loading;
            // THE META LINE'S DECISION, ALWAYS ON. This shimmer has now been diagnosed confidently and fixed twice,
            // and come back twice, because every diagnosis was an argument about which of these four inputs was
            // wrong rather than a reading of them. IdentityOf runs only when the PageStamp actually moved, so this
            // is a handful of lines per navigation, not per frame — and its ABSENCE is as diagnostic as its content:
            // a page that shimmers with no further line after the hold settles has stopped rebuilding its identity
            // at all, which is a different bug from any of the four inputs being wrong.
            Log.Event(WaveeLogLevel.Info, "list", "list.meta", "", null, -1, null,
                WaveeLogField.Of("uri", pl.Uri.Text), WaveeLogField.Of("arm", arm.ToString()),
                WaveeLogField.Of("holding", holding), WaveeLogField.Of("readiness", readiness.ToString()),
                WaveeLogField.Of("countKnown", countKnown), WaveeLogField.Of("rows", slots.Length),
                WaveeLogField.Of("state", state.ToString()));
            int count = countKnown && pl.TrackCount > 0 ? pl.TrackCount : slots.Length;
            string? meta = arm != MetaArm.Text ? null
                : pl.IsDj ? (pl.DjTranscriptId.IsEmpty ? Loc.Get(Strings.Player.DjName) : Entities.Strings.Resolve(pl.DescriptionId))
                : Detail.Text.PlaylistMeta(count, totalMs, durationsKnown && slots.Length > 0, pl.Knows(PlaylistFields.Saves) ? pl.Saves : 0, pl.EpisodeCount);
            // #48 Mix: a mixed playlist says so on the meta line, with how many of its transitions are edited (Entities/Mix.Menu.cs).
            if (meta is not null && MixMenu.MetaSuffix(pl) is { } mixed) meta += " · " + mixed;

            // The header has not answered: the rail and the hero shimmer as a whole until it does.
            // A header that will never land must STOP shimmering, exactly as the meta line does
            // (`PageRules.MetaArmFor`'s Absent arm). Pending and Failed are two different states and a
            // two-state gate cannot say "nothing is coming" - which is how a header whose Identity fetch was
            // sealed shimmered forever.
            bool headerPending = !pl.Knows(PlaylistFields.Identity) && !Entities.Current.Playlists.IsFailed(pl.Slot, (uint)PlaylistFields.Identity);

            // THE LINE THAT STANDS STAYS. The wait for a missing part (MetaSettling) is a first opening's: it lets the line appear once, whole. Without
            // internet nothing is on its way, so the line stands with what is saved; when the connection comes back the missing part is asked for
            // again, and the line went away until the answer. Shown whole once, it keeps its words until the next ones are whole and takes them in
            // place. A line the page takes away itself (another list, another market, a list held or not read yet) starts over.
            if (arm != MetaArm.Text || headerPending) _metaStands = null;
            else if (parts == MetaParts.Whole) _metaStands = meta;

            // While the head waits with the list, no cover is latched: the held copy's art is never shown, so it can never be swapped out.
            string? incoming = Controls.ArtUrl(pl.ImageId);
            if (!headHeld) _visibleCover = Detail.CoverLatch.PreferVisible(incoming, _visibleCover);

            var owner = pl.Owner;
            bool spotify = pl.Uri.Provider == EntityProvider.Spotify;
            string title = TitleOf(pl);
            return new Detail.Identity
            {
                Subject = pl.Uri,
                Kind = DetailKind.Playlist,
                HeaderPending = headerPending,
                Title = title,
                CoverUrl = headHeld ? null : _visibleCover,
                CoverGenerated = GeneratesCover(pl),
                CardAccent = pl.Accent,
                Eyebrow = Detail.Text.Eyebrow(DetailKind.Playlist, BadgeStyle.OwnerRow, AlbumKind.Album, 0, pl.IsCollaborative, pl.IsPublic,
                                          pl.Knows(PlaylistFields.Visibility)),
                Meta = _metaStands ?? meta,
                MetaLoading = metaLoading,
                MetaSettling = parts == MetaParts.Coming && _metaStands is null,
                MetaStands = _metaStands is not null,
                OwnerName = NameOf(owner),
                OwnerImageUrl = Controls.ArtUrl(owner.ImageId),
                Owner = owner.IsValid ? owner.Uri : default,
                Collaborative = pl.IsCollaborative,
                IsPublic = pl.Knows(PlaylistFields.Visibility) && pl.IsPublic,
                // The DJ's page says what its DJ says (its card's words, home.card.dj.transcript_text) where a list has its description.
                DescriptionHtml = headHeld && !editableMeta ? null
                    : pl.IsDj && !pl.DjTranscriptId.IsEmpty ? Entities.Strings.Resolve(pl.DjTranscriptId) : Entities.Strings.Resolve(pl.DescriptionId),
                ChartNewEntries = pl.ChartNewEntries,
                ChartUpdatedAtMs = pl.ChartUpdatedAt * 1000L,
                DaylistExpiresAtMs = pl.DaylistExpiresAt * 1000L,
                DaylistCreatedAtMs = pl.DaylistCreatedAt * 1000L,
                ShareUrl = !pl.ShareUrlId.IsEmpty ? Entities.Strings.Resolve(pl.ShareUrlId)
                         : spotify ? "https://open.spotify.com/playlist/" + new string(EntityUri.IdOf(pl.Uri.Text.AsSpan())) : null,
                Notice = pl.Notice,
                EditableMetadata = editableMeta,
                // The DJ list has no rows of its own but always plays (its session's): never "empty" (its Play stays live).
                Empty = !pl.IsDj && pl.RowsState(0) == PlaylistRowsState.Empty,
            };
        }

        void Demand()
        {
            _demandRan = _demandKey;
            var pl = _playlist;
            if (!pl.IsValid) return;
            // Membership owns the playlist-v2 header and revision. Asking its groups here races
            // an unconditional full read against the list-open disk/diff path.
            // #48 Mix: the three Mix kinds ride the same batched extended-metadata POST (Entities/Mix.cs).
            Entities.Ensure(pl, PlaylistFields.Visibility | PlaylistFields.Saves | PlaylistFields.Accent | PlaylistFields.MixKinds);
            // The list goes through THE open rule (§6): an Unknown one is asked once — the disk leg, then the /diff the edge
            // door chains itself — a fresh one paints, a stale one paints and is revalidated behind it (a rolling one holds the
            // reveal on the answer: ListOpenPolicy.HoldsReveal).
            ListOpen.Open(pl, ListOpenPolicy.Surface.Page);
            _source?.Opened();
        }

        /// <summary>The page came back from being parked (KeepAlive, an un-minimize): the daylist rollover ladder
        /// re-decides, and the list opens again as a <see cref="ListOpenPolicy.Surface.Revisit"/> — past the window it is
        /// revalidated, and never held (its rows are on screen). A scope that moved while it was parked is the next
        /// render's to re-bind, not this callback's.</summary>
        void Activated()
        {
            Home.Feeds.RearmDaylist();
            var pl = _playlist;
            if (!pl.IsValid || !ReferenceEquals(_scope, Entities.Current)) return;
            ListOpen.Open(pl, ListOpenPolicy.Surface.Revisit);
        }

        /// <summary>This list turned out to be Your Episodes while its page is the one showing: swap the history entry
        /// for the Podcasts library's Your Episodes view. A PARKED page does nothing — <see cref="Shell.Redirect"/>
        /// already catches the next arrival at it, now that the format is known.</summary>
        void ToYourEpisodes()
        {
            if (!_playlist.IsValid || !_playlist.IsYourEpisodes) return;
            if (!string.Equals(Shell.NameOf(Shell.Current.Peek()), _routeKey, StringComparison.Ordinal)) return;
            Shell.ReplaceCurrent(User.YourEpisodesRoute());
        }

        /// <summary>THE OPEN HOLD'S DEADLINE, as an event (the eternal meta-line shimmer). The timer arms from mount and
        /// re-arms on its dep key, so a fire can land with no hold at all (the mount's own), or a frame before a live
        /// one's deadline on a clock that is not the deadline's — <see cref="ListOpen.ExpireHold"/> re-checks both and
        /// settles nothing it should not. Whatever is left of the budget after that is re-armed here, so an early or an
        /// unrelated fire is never the last word; the settle itself writes <see cref="ListOpen.Changed"/>, which is what
        /// re-runs <see cref="Stamp"/> and repaints the meta line with no resize and no pointer input.
        /// <para>…and the PRE-OPEN half of the same edge. Before the demand effect has opened anything there is no
        /// record to settle — <see cref="ListOpen.ExpireHold"/> correctly no-ops — and the source is answering off a
        /// re-decide (<see cref="ListOpen.WouldHold"/>) that nothing will ever wake. So when this fires with the open
        /// still not run and that re-decide still holding, the page LATCHES its pre-open window spent
        /// (<see cref="HeldRows.PreOpenSpent"/>, a signal write the same memos read): one bound, one write, and the
        /// shimmer can no longer outlive the budget it was predicting.</para></summary>
        void HoldExpired()
        {
            int slot = _playlist.Slot;
            ListOpen.ExpireHold(slot);
            // Not while the open is QUEUED: a render keyed a run of the demand that has not drained yet (the window was parked, covered or
            // minimized, so no frame presented and no effect ran), and it runs at the end of this very frame. Latching here painted the
            // copy the open is about to hold, and the open then took it back to its skeleton (the owner's log, 2026-11-15: a launch into a
            // restored playlist under a covered window, uncovered five minutes later: the list, then its skeleton, then the list).
            bool openQueued = _demandRan != _demandKey;
            if (_source is { } source && !source.OpenRan && !openQueued && source.HeldForMs > 0) source.PreOpenSpent();
            int left = _source?.HeldForMs ?? 0;
            if (left > 0) _holdWake.RestartIn(left + ListOpenPolicy.HoldWakeSlackMs);
        }

        void DemandRows()
        {
            _ = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            _ = scope.Edges.PlaylistTracks.Changed.Value;
            _ = scope.Tracks.Changed.Value;
            // The OWNER arrives with the playlist ROW, not with the membership: a page opened before its header landed
            // has no owner slot to ask about on its first run, and without this subscription the effect never ran again
            // on a list whose membership never publishes. That is why the owner avatar was "not always resolved".
            _ = scope.Playlists.Changed.Value;
            _ = ListOpen.Changed.Value;                // the open's hold releasing (below)
            var pl = _playlist;
            if (!pl.IsValid) return;
            // THE HEAD'S OWN ASK, once its carrier has settled without it. The membership answer owns the header (Demand's note), so the head is
            // never asked beside it; but a membership that answered (or failed) while the head is still not known means nothing in flight carries
            // the head any more, and an unasked head would leave the page's pending head with nothing coming. Asking it on its own route makes
            // its state total (in flight, then Known, Absent or Failed: the frame's head readiness, Detail.UI.cs). Not while the open still holds
            // the list for its revalidation (its answer carries the head).
            if (!pl.Knows(PlaylistFields.Identity) && scope.Edges.PlaylistTracks.Readiness(pl.Slot) != EdgeState.Unknown
                && !ListOpen.Holding(pl.Slot))
                Entities.Ensure(pl, PlaylistFields.Identity);
            var slots = pl.TrackSlots;
            if (slots.Length > 0)
                Entities.Ensure(MemoryMarshal.Cast<int, Track>(slots), TrackFields.Row | TrackFields.Audio | TrackFields.Tags | TrackFields.Video);
            if (slots.Length > 0 && PlaylistVideo.IsVideoFirst(pl)) DemandVideoLengths(scope, slots);
            Span<int> people = stackalloc int[64];
            int n = pl.CollaboratorSlots(people);
            if (n > 0) Entities.Ensure(scope.Users, people[..n], (uint)UserFields.Identity);
            DemandOwner(scope, pl.Owner.Slot);
            if (pl.MembershipState == EdgeState.Partial) Entities.EnsureEdge(FetchEdge.PlaylistTracks, pl.Slot, pl.TrackSlots.Length);
            pl.Refold();
        }

        /// <summary>A video-first list shows each row's MUSIC VIDEO length (<see cref="PlaylistVideo"/>): kind 99 names the video and nothing
        /// else, so the videos' identities need one Prefetch ask (the album page's DemandVideos rule). A row whose video has not landed keeps its
        /// own length — an upgrade, never a blank.</summary>
        static void DemandVideoLengths(Scope scope, ReadOnlySpan<int> slots)
        {
            var tracks = scope.Tracks;
            int[] wanted = System.Buffers.ArrayPool<int>.Shared.Rent(slots.Length);
            int n = 0;
            try
            {
                foreach (int slot in slots)
                {
                    if ((uint)slot >= (uint)tracks.Count) continue;
                    var video = new Track(slot).VideoCounterpart;
                    if (video.IsValid && !video.Knows(TrackFields.Duration)) wanted[n++] = video.Slot;
                }
                if (n > 0) Entities.Ensure(tracks, wanted.AsSpan(0, n), (uint)TrackFields.Identity, FetchPriority.Prefetch);
            }
            finally { System.Buffers.ArrayPool<int>.Shared.Return(wanted); }
        }

        /// <summary>THE OWNER'S NAME AND PORTRAIT. CollaboratorSlots often excludes the owner, so Identity=0 was
        /// never Ensured — Pathfinder also refuses to seal Identity on a nameless ownerV2, and the hero stayed blank
        /// until a resize. <see cref="PageRules.OwnerAskFor"/> is the rule: Ensure when the bit is off, Invalidate
        /// when a Thin card/header name still needs the Full profile. One invalidate per (page, owner slot).</summary>
        void DemandOwner(Scope scope, int owner)
        {
            if (owner <= Table.None || owner >= scope.Users.Count) return;
            bool known = (scope.Users.Known[owner] & (uint)UserFields.Identity) != 0;
            var ask = PageRules.OwnerAskFor(known, (Authority)scope.Users.IdentityAuthority[owner]);
            if (ask == OwnerAsk.Ensure)
            {
                Entities.Ensure(scope.Users, new ReadOnlySpan<int>(in owner), (uint)UserFields.Identity);
                return;
            }
            if (ask != OwnerAsk.Invalidate || owner == _ownerAsked) return;
            _ownerAsked = owner;
            Entities.Invalidate(scope.Users, new ReadOnlySpan<int>(in owner), (uint)UserFields.Identity);
        }

        void Shuffle()
        {
            var pl = _playlist;
            if (!pl.IsValid) return;
            var slots = pl.TrackSlots;
            if (slots.Length == 0) return;
            var rows = new EntityRef[slots.Length];
            for (int i = 0; i < rows.Length; i++) rows[i] = new EntityRef(EntityKind.Track, slots[i]);
            Playback.PlayRows(rows, -1, pl.Id, shuffle: true);
        }

        /// <summary>The hero/rail ⋯ (ch 03 item 49): the one container menu, on-page (Play next · Add to queue · Copy to
        /// playlist ▸ · Pin · Share — "Copy to playlist" is a playlist page's label for owned and followed alike, Heart is
        /// Follow for both), then the owner pair as the page's own tail, each self-gated.</summary>
        ContextMenuModel? MoreMenu()
        {
            var pl = _playlist;
            if (!pl.IsValid) return null;
            var tracks = TracksOf(pl);
            var target = ActionTarget.ForPlaylist(pl.Uri, TitleOf(pl), new PlaylistHost(pl.Uri, pl.Caps, Array.Empty<int>()));
            var tail = new List<MenuFlyoutItem>(4);
            // "Video" (PlaylistVideo): play this list's music videos, remembered for the list. A list with Spotify's own "Video" chip keeps
            // the chip (Tune) as its switch.
            if (PlaylistVideo.OffersToggle(pl))
            {
                string uri = pl.Uri.Text;
                bool on = PlaylistVideo.ToggledOn(uri);
                tail.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Player.Video), on, () => PlaylistVideo.SetToggle(uri, !on), Icons.Movie));
            }
            AppendOwnerItems(tail, pl, _overlay);
            string owner = pl.Owner.IsValid ? Entities.Strings.Resolve(pl.Owner.NameId) : "";
            return Menus.Container(in target, Controls.ArtUrl(pl.ImageId), owner.Length > 0 ? owner : null, new ContainerExtras
            {
                OnPage = true,
                Deposit = tracks.Length > 0 ? DepositMenu(Loc.Get(Strings.Detail.CopyToPlaylist), tracks, pl.Uri, _overlay) : null,
                Tail = tail,
            });
        }

        object? CoverPayload()
        {
            var pl = _playlist;
            if (!pl.IsValid) return null;
            string uri = pl.Uri.Text;
            Track[]? tracks = pl.MembershipState == EdgeState.Complete ? TracksOf(pl) : null;
            Func<CancellationToken, Task<Track[]>>? resolver = null;
            if (tracks is null && Sidebar.LibraryWrites?.ResolveTracks is { } resolve) resolver = ct => resolve(uri, ct);
            return new DragPayload(DragKind.Playlist, uri, uri, TitleOf(pl), new EntityRef(EntityKind.Playlist, pl.Slot),
                                   Tracks: tracks, TrackResolver: resolver, ArtUrl: Controls.ArtUrl(pl.ImageId));
        }

        bool Deposit(DragPayload payload, int? at) => DepositTracks(_playlist, payload, at);
    }

    /// <summary>Copy into the list at <paramref name="at"/>, or append when no slot was picked.</summary>
    internal static bool DepositTracks(Playlist pl, DragPayload payload, int? at)
    {
        if (!pl.IsValid || !Drag.TabAcceptsDeposit(pl.Uri.Text, pl.Editable, payload.CanCopyTracks, payload.SourcePlaylistUri, payload.Uri))
            return false;
        var scope = Entities.Current;
        string[] episodes = payload.EpisodeUris();
        Task<Track[]> resolving;
        try { resolving = payload.ResolveTracksAsync(); }
        catch (Exception ex) { Log.Warn("playlist", "a deposit's tracks could not be resolved", ex); return false; }
        resolving.ContinueWith(t =>
        {
            Track[] tracks = t.IsCompletedSuccessfully ? t.Result : [];
            Spotify.Post(() =>
            {
                if (ReferenceEquals(scope, Entities.Current))
                    Spotify.PlaylistEdits.AddTracks(pl, tracks, at, episodes: episodes);
            });
        }, TaskScheduler.Default);
        return true;
    }

    /// <summary>THE PAGE'S TABLE SOURCE: the playlist's rows with the open's revalidation hold folded into the readiness
    /// the table's reveal gate already reads (<c>TableRules.RowsPending</c> over State / Count / Total). While
    /// <see cref="ListOpen"/> holds this list — a stale baseline whose <c>/diff</c> is out, for at most
    /// <see cref="ListFreshness.BlockingBudgetMs"/> — it reads as a list nobody has answered yet: Unknown, no rows. The
    /// shimmer stays up, and what the reveal ramp then shows is the revalidated list, never yesterday's copy painted and
    /// swapped. Everything else is the plain playlist source's.
    /// <para>BEFORE THE OPEN. The page's first frame renders before its demand effect runs the open (keyed effects drain
    /// after present), and one frame of yesterday's rows is exactly the paint-then-swap the hold exists to prevent — so
    /// until <see cref="Opened"/>, the source reads the hold the open WILL take (<see cref="ListOpen.WouldHold"/>, the
    /// same pure rule over the same facts). Subscribe reads <see cref="ListOpen.Changed"/>, so the table's memos re-read
    /// on every take, answer and budget.</para>
    /// <para><b>AND THAT PRE-OPEN ANSWER IS BOUNDED.</b> <see cref="ListOpen.WouldHold"/> re-decides from the clock and
    /// the list's stamps with NO record behind it, so nothing settles and nothing publishes when it goes stale — the
    /// same unwakeable clock edge the hold's own budget had, one step earlier. A demand that bailed (a row not valid at
    /// the first effect drain) leaves the page on this rule for good, and the shimmer then stands until an unrelated
    /// re-render happens to ask again. So the page arms its ONE deadline wake off <see cref="HeldForMs"/> on either
    /// side of the open, and a wake that lands with the open still not run latches <see cref="PreOpenSpent"/>: the
    /// re-decide stops being honoured, that signal write reaches every memo, and the reveal resolves with no resize and
    /// no pointer input.</para>
    /// <para><b>THE INVARIANT (a fix, not a decoration).</b> <see cref="Held"/> switches RULE at the open —
    /// <see cref="ListOpen.WouldHold"/> before, <see cref="ListOpen.Holding"/> after — and the two do not agree in
    /// general: <c>WouldHold</c> re-decides the plan and looks at neither <c>Observed</c>, nor a spent budget, nor a
    /// record gone stale, all of which <c>Holding</c> consults. So the flip is a REAL change of the answer, and every
    /// memo derived from it — the page's <see cref="PageStamp"/> folds <c>Held</c> into <c>Holding</c> and, through
    /// <c>Count</c>, into <c>Facts</c> — must be able to see it. It is therefore a SIGNAL, written from the demand
    /// EFFECT and read (tracked) everywhere <c>Held</c> is. As a plain field it flipped with no write for a memo to
    /// track, and <see cref="ListOpen.Open"/>'s own bump only masked it: the bump is skipped whenever the open JOINS a
    /// record whose hold is already exactly this one (a re-mount inside <see cref="ListFreshness.BlockingBudgetMs"/>,
    /// another surface that got there first) and whenever it plans no ask at all. A page whose entity tables then go
    /// quiet kept its PRE-open stamp for good: zero rows for <c>User.FactsHas</c>, so the facts bento — and the
    /// Insights toggle behind it — never appeared.</para></summary>
    sealed class HeldRows(Playlist playlist) : Track.TableSource
    {
        readonly Playlist _playlist = playlist;
        readonly Track.TableSource _rows = Track.TableSource.ForPlaylist(playlist);
        /// <summary>One-shot, and TRACKED: see the invariant on the class. Written only by <see cref="Opened"/>.</summary>
        readonly Signal<bool> _opened = new(false);
        /// <summary>One-shot, and TRACKED: the PRE-open window's bound, elapsed. See <see cref="PreOpenSpent"/>.</summary>
        readonly Signal<bool> _preOpenSpent = new(false);

        /// <summary>The page's demand effect ran <see cref="ListOpen.Open"/>: the model's record is the truth from here.
        /// A signal write, so it must stay on the EFFECT path (<c>PlaylistPage.Demand</c>) — never a render body.
        /// Idempotent: <c>Signal.Value</c> is set-if-changed, so a re-run of the demand costs nothing.</summary>
        internal void Opened() => _opened.Value = true;

        /// <summary>Has the open run? UNTRACKED — this is what the deadline wake asks, and a timer callback is not a
        /// memo that may subscribe itself to the answer.</summary>
        internal bool OpenRan => _opened.Peek();

        /// <summary>THE PRE-OPEN WINDOW IS SPENT: the page's deadline wake fired while the open still had not run and
        /// the re-decide still said hold (<c>PlaylistPage.HoldExpired</c>). From here the source stops honouring
        /// <see cref="ListOpen.WouldHold"/> — the pre-open answer is a clock-dependent decision with no record behind
        /// it, so nothing else can ever end it. One-shot, and a signal write: the TIMER / effect path only, never a
        /// render body.</summary>
        internal void PreOpenSpent() => _preOpenSpent.Value = true;

        /// <summary>Is the list held right now? The rule either side of the open — a TRACKED read of <see cref="Opened"/>
        /// (so a memo over this source re-runs when the open lands), and an untracked read of the model's record
        /// (<see cref="Subscribe"/>, or <see cref="ListOpen.Changed"/>, is that half). Before the open the re-decide
        /// only stands for its own bound (<see cref="PreOpenSpent"/>).</summary>
        internal bool Held => _opened.Value ? ListOpen.Holding(_playlist.Slot)
                            : !_preOpenSpent.Value && PreOpenStamps() && ListOpen.WouldHold(_playlist, ListOpenPolicy.Surface.Page);

        /// <summary>The pre-open re-decide reads the list's freshness stamps (<see cref="ListStamps"/>), so the memo that asks it subscribes to
        /// them: a revalidation that lands for this list before the page's own open (the library's, a queue's) turns the re-decide's hold
        /// into a paint, and a memo that did not hear it kept the hold with nothing left to end it (the pre-open wake finds no hold to
        /// latch). Always true.</summary>
        static bool PreOpenStamps()
        {
            _ = ListStamps.Changed.Value;
            return true;
        }

        /// <summary>HOW LONG THE CURRENT <see cref="Held"/> ANSWER MAY STAND, in milliseconds — what the page arms its
        /// one deadline wake with, on either side of the open: the record's remaining budget after it
        /// (<see cref="ListOpen.RemainingHoldMs"/>), the re-decide's own deadline before it
        /// (<see cref="ListOpen.WouldHoldMs"/>). ZERO when nothing is held, so <c>Held</c> and the bound can never
        /// disagree and a page never arms a wake for a hold it is not taking.</summary>
        internal int HeldForMs => _opened.Value ? ListOpen.RemainingHoldMs(_playlist.Slot)
                                : _preOpenSpent.Value ? 0
                                : ListOpen.WouldHoldMs(_playlist, ListOpenPolicy.Surface.Page);

        public override EntityUri Context => _rows.Context;
        public override int Count => Held ? 0 : _rows.Count;
        public override int Total => Held ? 0 : _rows.Total;
        /// <summary>The rows the hold keeps back still prefetch their covers: an unchanged answer (the common one) reveals them with their art.</summary>
        public override int PrefetchCount => _rows.Count;
        public override EdgeState State => Held ? EdgeState.Unknown : _rows.State;
        public override uint Version => _rows.Version;
        // Index reads are gated by Count (0 while held), so they go straight through.
        public override Track At(int index) => _rows.At(index);
        public override int AddedAt(int index) => _rows.AddedAt(index);
        public override User AddedBy(int index) => _rows.AddedBy(index);
        public override StringId ItemId(int index) => _rows.ItemId(index);
        public override byte ChartStatus(int index) => _rows.ChartStatus(index);
        public override int RowPlays(int index) => _rows.RowPlays(index);
        public override StringId Note(int index) => _rows.Note(index);
        public override bool HasRowPlays => _rows.HasRowPlays;
        public override bool HasNotes => _rows.HasNotes;
        public override Track TopTrack => _rows.TopTrack;
        public override bool HasDateAdded => _rows.HasDateAdded;
        public override bool HasAddedBy => _rows.HasAddedBy;
        public override bool HasVideo => _rows.HasVideo;
        public override void Subscribe()
        {
            _rows.Subscribe();
            _ = ListOpen.Changed.Value;
            _ = _opened.Value;          // the other edge of Held: a consumer that subscribes here and reads Count later
            _ = _preOpenSpent.Value;    // …and the pre-open window's bound, which ends a hold no table publishes
            if (!_opened.Value) _ = ListStamps.Changed.Value;   // …and, before the open, the stamps the re-decide reads
        }
        internal override void Retry() => _rows.Retry();
        internal override Playlist HostPlaylist => _rows.HostPlaylist;
        public override bool Equals(object? obj) => obj is HeldRows o && o._playlist.Slot == _playlist.Slot;
        public override int GetHashCode() => HashCode.Combine(4, _playlist.Slot);
    }

    /// <summary>Any row carries a NAMED Choice — the allocation-free half of <c>PlaylistTuneMenuModel.IsEligible</c> the
    /// render asks (the source is the Spotify signals write, always wired; a signed-out click reports it).</summary>
    static bool HasTuneChoice(Playlist p)
    {
        var options = p.TuningOptions;
        for (int i = 0; i < options.Length; i++)
            if (options[i].Kind == (byte)TuningOptionKind.Choice && !options[i].DisplayName.IsEmpty) return true;
        return false;
    }

    static Track[] TracksOf(Playlist p)
    {
        var slots = p.TrackSlots;
        var tracks = new Track[slots.Length];
        for (int i = 0; i < tracks.Length; i++) tracks[i] = new Track(slots[i]);
        return tracks;
    }

    // ══ 3. THE OWNER ITEMS AND THE DEPOSIT SUBMENU (W18, W19, W20) ═══════════════════════════════════════════════════

    /// <summary>W18's owner pair, each self-gated: "Invite collaborators" + its separator only with
    /// <c>CanAdministratePermissions</c>; "Delete playlist" for an owner. Both need a live Spotify edit path and no
    /// notice (item 58: absent under <c>--fake</c>).</summary>
    static void AppendOwnerItems(List<MenuFlyoutItem> rows, Playlist p, IOverlayService? overlay)
    {
        AppendCoverItems(rows, p);
        if (!p.IsOwner || !p.Live || !EditsLiveNow()) return;
        if (p.CanAdministratePermissions && !Controls.IsNullOverlay(overlay))
        {
            Actions.Menu.OpenGroup(rows);
            var svc = overlay;
            rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Detail.Edit.InviteCollaborators), Icons.Friends, true,
                () => OpenAccessPanel(svc, p, null, FlyoutPlacement.BottomEdgeAlignedRight)));
        }
        Actions.Menu.OpenGroup(rows);
        rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Detail.Edit.DeletePlaylist), Icons.Delete, true, () => ConfirmDelete(p, overlay)));
    }

    /// <summary>The cover pair (#155): "Change cover" (the same picker the cover's hover affordance opens) and, when
    /// the playlist has a cover of its own, "Remove cover". Gated by <see cref="PlaylistCover.CanEdit"/> — which,
    /// unlike the owner pair, holds under <c>--fake</c>: the offline cover backend is how the flow is exercised.</summary>
    static void AppendCoverItems(List<MenuFlyoutItem> rows, Playlist p)
    {
        if (!p.Live || !PlaylistCover.CanEdit(p)) return;
        Actions.Menu.OpenGroup(rows);
        rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Detail.Edit.ChangeCover), Icons.Camera, true, () => PlaylistCover.Pick(p)));
        if (PlaylistCover.HasOwnCover(p))
            rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Detail.Edit.RemoveCover), Icons.Delete, true, () => PlaylistCover.Remove(p)));
    }

    /// <summary>"Delete this playlist? …" then the rootlist remove and home (item 31).</summary>
    static void ConfirmDelete(Playlist p, IOverlayService? overlay)
    {
        string label = Loc.Get(Strings.Detail.Edit.DeletePlaylist);
        if (!Controls.IsNullOverlay(overlay))
            Controls.Confirm(overlay, label, Loc.Get(Strings.Detail.Edit.DeletePlaylistConfirm), label, () => Spotify.PlaylistEdits.Delete(p));
        else if (Actions.Services.Confirm is { } confirm)
            confirm(new ConfirmRequest(Strings.Detail.Edit.DeletePlaylist, Strings.Detail.Edit.DeletePlaylistConfirm,
                                       Strings.Detail.Edit.DeletePlaylist, () => Spotify.PlaylistEdits.Delete(p)));
    }

    /// <summary>The ONE deposit submenu shape (<c>Actions.Menu.Deposit</c>) over <see cref="DepositTargetsFor"/>'s order:
    /// New playlist · ≤ 10 playlists · — · More playlists… (the picker over the SAME order, W19).</summary>
    static MenuFlyoutItem DepositMenu(string title, Track[] tracks, EntityUri exclude, IOverlayService? overlay)
    {
        var arts = new List<string?>();
        var ordered = DepositTargetsFor(exclude, arts);
        var writes = Sidebar.LibraryWrites;
        bool canAdd = tracks.Length > 0 && writes?.DepositTracks is not null && writes.CreatePlaylistWith is not null;
        var payload = new DragPayload(DragKind.Track, "", "", "", Tracks: tracks);
        Action<Actions.Menu.DepositTarget> deposit = target => Sidebar.LibraryWrites?.DepositTracks?.Invoke(target.Uri.Text, target.Name, payload);
        Action create = () => Sidebar.LibraryWrites?.CreatePlaylistWith?.Invoke(payload);
        Action? more = !canAdd || Controls.IsNullOverlay(overlay) ? null : () => OpenPicker(overlay, title, ordered, arts, deposit, create);
        return Actions.Menu.Deposit(title, Icons.Add, canAdd, ordered, deposit, create, more);
    }

    /// <summary>W19 in the platform's picker dialog: "New playlist" pinned first, then the rows with their art (a cover-less
    /// playlist's row takes its FIRST member cover — the dialog's rows carry one url, see the report's gaps).</summary>
    static void OpenPicker(IOverlayService overlay, string title, List<Actions.Menu.DepositTarget> ordered, List<string?> arts,
                           Action<Actions.Menu.DepositTarget> deposit, Action create)
    {
        const string NewKey = "new";
        var items = new Actions.PickerItem[ordered.Count + 1];
        items[0] = new Actions.PickerItem(NewKey, Loc.Get(Strings.Detail.NewPlaylist), Glyph: Icons.Add, Pinned: true, Plated: true);
        for (int i = 0; i < ordered.Count; i++)
        {
            var target = ordered[i];
            bool collaborator = Entities.Current.Playlists.TryGetSlot(target.Uri.Id, out int s) && new Playlist(s) is { IsOwner: false } pl && pl.Editable;
            items[i + 1] = new Actions.PickerItem(i.ToString(System.Globalization.CultureInfo.InvariantCulture), target.Name,
                Subtitle: collaborator ? Loc.Get(Strings.Detail.Collaborator) : null, ArtUrl: i < arts.Count ? arts[i] : null);
        }
        Actions.OpenPicker(overlay, new Actions.PickerSpec(title, items, pick =>
        {
            if (pick.Key == NewKey) { create(); return; }
            if (int.TryParse(pick.Key, out int index) && (uint)index < (uint)ordered.Count) deposit(ordered[index]);
        })
        {
            Placeholder = Loc.Get(Strings.Detail.FindPlaylist),
            EmptyText = Loc.Get(Strings.Detail.NoPlaylists),
            PanelPadding = 8f,
        });
    }

    /// <summary>ch 01 item 42 / ch 06 §0.14: the playlists a deposit can land in, MOST-RECENTLY-FILED FIRST then rootlist
    /// order (<see cref="PlaylistDepositTargets.Order"/> over the account's rootlist and the persisted MRU), the source
    /// excluded; <paramref name="arts"/> receives each row's art in step. The track menu's shared patch calls this.</summary>
    public static List<Actions.Menu.DepositTarget> DepositTargetsFor(EntityUri exclude, List<string?> arts)
    {
        var list = new List<Actions.Menu.DepositTarget>();
        var me = User.Me;
        if (me.Slot <= Table.None) return list;
        var slots = me.RootlistSlots;
        var edges = me.Rootlist;
        int n = Math.Min(slots.Length, edges.Length);
        var candidates = new List<DepositCandidate>(n);
        for (int i = 0; i < n; i++)
        {
            if (edges[i].Kind != (byte)RootlistKind.Item || slots[i] <= Table.None) continue;
            var p = new Playlist(slots[i]);
            if (!p.IsValid || p.Uri.Provider != EntityProvider.Spotify) continue;
            candidates.Add(new DepositCandidate(p.Uri.Text, Entities.Strings.Resolve(p.TitleId), p.Editable, p.Slot));
        }
        var recents = PlaylistDepositPref.Recents();
        var ordered = PlaylistDepositTargets.Order(candidates, recents, exclude.IsValid ? exclude.Text : null);
        var tiles = new string[1];
        foreach (var c in ordered)
        {
            var p = new Playlist(c.Slot);
            list.Add(new Actions.Menu.DepositTarget(p.Uri, c.Name));
            string? art = Controls.ArtUrl(p.ImageId);
            if (art is null && MosaicTiles(p, tiles) > 0) art = tiles[0];
            arts.Add(art);
        }
        return list;
    }

    /// <summary>Record a successful deposit in the MRU — written only when the serialized list actually changed, so
    /// re-filing into the front playlist costs no settings write (ch 06 §6.3).</summary>
    public static void RememberDeposit(string uri)
    {
        PlaylistDepositPref.Remember(uri);
    }

    // ══ 4. THE PLAYLIST VERBS (ActionServices rows the sidebar, cards and queue menus ask for) ═══════════════════════

    static void RegisterActions()
    {
        AppActions.Register(new AppAction
        {
            Id = ActionId.RenamePlaylist, IconKey = ActionIcons.Rename,
            Label = static _ => Loc.Get(Strings.Menu.Rename),
            IsEnabled = static c => ActionOverlay is not null && TargetPlaylist(c) is { } p && p.EditableMetadata && Spotify.PlaylistEdits.CanWrite(out _, out _),
            Execute = static c =>
            {
                if (TargetPlaylist(c) is not { } p || ActionOverlay is not { } overlay) return;
                string current = TitleOf(p);
                Controls.Prompt(overlay, Loc.Get(Strings.Menu.Rename), Loc.Get(Strings.Detail.Edit.Save), current, typed =>
                {
                    string next = (typed ?? "").Trim();
                    if (next.Length > 0 && !string.Equals(next, current, StringComparison.Ordinal))
                        Spotify.PlaylistEdits.Rename(p, next, current, null);
                });
            },
        });

        AppActions.Register(new AppAction
        {
            Id = ActionId.TogglePlaylistPublic, IconKey = ActionIcons.Globe,
            Label = static c => Loc.Get(TargetPlaylist(c) is { IsPublic: true } ? Strings.Menu.MakePrivate : Strings.Menu.MakePublic),
            IsEnabled = static c => TargetPlaylist(c) is { } p && p.EditableMetadata && Spotify.PlaylistEdits.CanWrite(out _, out _),
            Execute = static c => { if (TargetPlaylist(c) is { } p) Spotify.PlaylistEdits.SetVisibility(p, !p.IsPublic); },
        });

        AppActions.Register(new AppAction
        {
            Id = ActionId.InviteCollaborators, IconKey = ActionIcons.People,
            Label = static _ => Loc.Get(Strings.Detail.Edit.InviteCollaborators),
            IsEnabled = static c => ActionOverlay is not null && TargetPlaylist(c) is { } p && p.IsOwner && p.Live && p.CanAdministratePermissions
                                    && Spotify.PlaylistEdits.CanWrite(out _, out _),
            Execute = static c =>
            {
                if (TargetPlaylist(c) is { } p && ActionOverlay is { } overlay) OpenAccessPanel(overlay, p, null, FlyoutPlacement.BottomEdgeAlignedRight);
            },
        });

        AppActions.Register(new AppAction
        {
            Id = ActionId.DeletePlaylist, IconKey = ActionIcons.Delete, Destructive = true,
            Label = static _ => Loc.Get(Strings.Detail.Edit.DeletePlaylist),
            IsEnabled = static c => TargetPlaylist(c) is { } p && p.IsOwner && Spotify.PlaylistEdits.CanWrite(out _, out _)
                                    && (ActionOverlay is not null || c.S.Confirm is not null),
            Execute = static c => { if (TargetPlaylist(c) is { } p) ConfirmDelete(p, ActionOverlay); },
        });

        AppActions.Register(new AppAction
        {
            Id = ActionId.AddToPlaylist, IconKey = ActionIcons.Add,
            Label = static _ => Loc.Get(Strings.Detail.AddToPlaylist),
            IsEnabled = static c => c.Target.Count > 0 && ActionOverlay is not null && Sidebar.LibraryWrites?.DepositTracks is not null,
            Execute = static c => PickAndDeposit([.. c.Target.Tracks], default),
        });

        AppActions.Register(new AppAction
        {
            Id = ActionId.AddContextToPlaylist, IconKey = ActionIcons.Add,
            Label = static _ => Loc.Get(Strings.Detail.AddToPlaylist),
            IsEnabled = static c => c.Target.Uri.IsValid && ActionOverlay is not null && Sidebar.LibraryWrites?.ResolveTracks is not null,
            Execute = static c =>
            {
                if (Sidebar.LibraryWrites?.ResolveTracks is not { } resolve) return;
                var uri = c.Target.Uri;
                resolve(uri.Text, CancellationToken.None).ContinueWith(t =>
                {
                    Track[] tracks = t.IsCompletedSuccessfully ? t.Result : [];
                    Spotify.Post(() => PickAndDeposit(tracks, uri));
                }, TaskScheduler.Default);
            },
        });
    }

    /// <summary>A playlist-kind target's row (a sidebar/card container target, or a track set's host).</summary>
    static Playlist? TargetPlaylist(in ActionContext c)
    {
        var uri = c.Target.Kind == TargetKind.Playlist ? c.Target.Uri : c.Target.Host.Playlist;
        if (!uri.IsValid || uri.Kind != EntityKind.Playlist) return null;
        return Entities.Current.Playlists.TryGetSlot(uri.Id, out int slot) ? new Playlist(slot) : null;
    }

    static void PickAndDeposit(Track[] tracks, EntityUri exclude)
    {
        if (tracks.Length == 0)
        {
            Notify.Say(Loc.Get("library.nothingToAdd"), InfoBarSeverity.Informational, dedupeKey: "library.nothing-to-add");
            return;
        }
        if (ActionOverlay is not { } overlay) return;
        var arts = new List<string?>();
        var ordered = DepositTargetsFor(exclude, arts);
        var payload = new DragPayload(DragKind.Track, "", "", "", Tracks: tracks);
        OpenPicker(overlay, Loc.Get(Strings.Detail.AddToPlaylist), ordered, arts,
            target => Sidebar.LibraryWrites?.DepositTracks?.Invoke(target.Uri.Text, target.Name, payload),
            () => Sidebar.LibraryWrites?.CreatePlaylistWith?.Invoke(payload));
    }

    // ══ 5. LOCAL FILES (G-110; ch 15 §11; 0.2.9 LocalFileActions) ════════════════════════════════════════════════════

    /// <summary>Give the Local Files row its header when nobody has (0.2.9 <c>LocalSource</c>): "Local Files", owned, items
    /// and metadata editable. SEED authority, so the fake seed or a real local source always wins.</summary>
    public static void EnsureLocalFilesHeader()
    {
        var local = LocalFiles;
        if (local.Knows(PlaylistFields.Identity)) return;
        var scope = Entities.Current;
        var staging = Staging.Rent();
        staging.Epoch = scope.Epoch;
        ref var row = ref staging.Playlists.RowFor(new StagedId(staging.AddText(Encoding.UTF8.GetBytes(LocalFilesUri))), Authority.Seed,
            (uint)(PlaylistFields.Identity | PlaylistFields.Capabilities));
        row.Title = staging.AddText(Encoding.UTF8.GetBytes(Loc.Get("localFile.playlistTitle")));
        row.Description = staging.AddText(Encoding.UTF8.GetBytes(Loc.Get("localFile.playlistDescription")));
        row.Caps = (byte)(PlaylistCaps.CanView | PlaylistCaps.CanEditItems | PlaylistCaps.CanEditMetadata | PlaylistCaps.IsOwner);
        Entities.Commit(staging);
        Staging.Return(staging);
        Entities.Publish();
    }

    /// <summary>Import one file, reading its tags here (<see cref="LocalTags.TryRead(string, out Spotify.Audio.Format, out LocalTagSet, out string)"/>).
    /// For a caller that is not the UI thread (the headless <c>--file</c> host); the drop reads the tags off the UI thread first.</summary>
    public static Track ImportLocalFile(string path)
    {
        LocalTags.TryRead(path, out _, out LocalTagSet tags, out _);
        return ImportLocalFile(path, in tags);
    }

    /// <summary>Import one file into the Local Files membership: a COMPLETE row at construction (0.2.9 <c>ForLocalFile</c>, #240 P1a):
    /// its title tag (else the file name), its artists as the credit line, its album, its length, availability stated; appended to
    /// the local list. The artist and album are names, not rows (<see cref="LocalNamesOf"/>).</summary>
    public static Track ImportLocalFile(string path, in LocalTagSet tags)
    {
        var scope = Entities.Current;
        string uri = LocalFileUri(path);
        string artists = LocalArtistLine(in tags);
        var staging = Staging.Rent();
        staging.Epoch = scope.Epoch;
        ref var row = ref staging.Tracks.RowFor(new StagedId(staging.AddText(Encoding.UTF8.GetBytes(uri))), Authority.Local,
            (uint)(TrackFields.Identity | TrackFields.Availability) | LocalVideoFields(in tags));
        string title = string.IsNullOrWhiteSpace(tags.Title) ? LocalTitleOf(path) : tags.Title;
        row.Title = staging.AddText(Encoding.UTF8.GetBytes(title));
        if (artists.Length > 0) row.ArtistLine = staging.AddText(Encoding.UTF8.GetBytes(artists));
        row.DurationMs = Math.Max(0, tags.DurationMs);
        row.Flags = (uint)TrackFlags.Local;
        StateLocalVideo(ref row, in tags);
        // A video's cover is a still of it (LocalArt): the one a session already has, else it is asked for here and the row is re-stated
        // with it when it lands (StageLocalImages).
        if (tags.Kind == LocalKind.Video && LocalArt.FileCoverUri(path) is { } still) row.Image = staging.AddText(Encoding.UTF8.GetBytes(still));
        NoteLocalNames(uri, artists, tags.Album ?? "");
        Entities.Commit(staging);
        Staging.Return(staging);
        if (!scope.Tracks.TryGetSlot(uri.AsSpan(), out int slot)) return default;

        EnsureLocalFilesHeader();
        var local = LocalFiles;
        var e = scope.Edges.PlaylistTracks;
        if (e.State(local.Slot) == EdgeState.Unknown)
            e.Replace(local.Slot, ReadOnlySpan<int>.Empty, ReadOnlySpan<PlaylistTrackEdge>.Empty, EdgeState.Complete, 0);
        e.Insert(local.Slot, slot, new PlaylistTrackEdge(default, (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 0, 0, 0, 0, 0));
        local.Refold();
        Entities.Publish();
        return new Track(slot);
    }

    /// <summary>The track groups a local file's row states beyond its identity: a video file's row also speaks for the Video group
    /// (<see cref="StateLocalVideo"/>). Every place that stages a local file's row asks for these with it.</summary>
    public static uint LocalVideoFields(in LocalTagSet tags) => tags.Kind == LocalKind.Video ? (uint)TrackFields.Video : 0u;

    /// <summary>A local VIDEO file's row (#240 local video): <see cref="TrackFlags.LocalVideoFile"/> (it plays on the video host with its
    /// picture, its cover is a still of it, it wears the film glyph) and the picture's size (the surface opens at the video's own aspect
    /// before its first frame: <c>Video.NaturalSeed</c>'s catalogue size). Nothing for an audio file. The row must be staged with
    /// <see cref="LocalVideoFields"/>.</summary>
    public static void StateLocalVideo(ref StagedTrack row, in LocalTagSet tags)
    {
        if (tags.Kind != LocalKind.Video) return;
        row.Flags |= (uint)TrackFlags.LocalVideoFile;
        row.VideoW = (ushort)Math.Clamp(tags.VideoWidth, 0, ushort.MaxValue);
        row.VideoH = (ushort)Math.Clamp(tags.VideoHeight, 0, ushort.MaxValue);
    }

    /// <summary>Dropped files' covers landed (<see cref="LocalArt.FileCoverUri"/>): re-state each file's row with its cover, so every surface
    /// that draws a track's cover (the rows, the player bar, Now playing, the OS media card) shows it through the row's own Image column.
    /// Only the cover changes: the title, the credit and the flags are the row's own. UI thread.</summary>
    public static void StageLocalImages(IReadOnlyList<(string Path, string Uri)> covers)
    {
        var scope = Entities.Current;
        var staging = Staging.Rent();
        staging.Epoch = scope.Epoch;
        int n = 0;
        foreach (var (path, cover) in covers)
        {
            string uri = LocalFileUri(path);
            if (!scope.Tracks.TryGetSlot(uri.AsSpan(), out int slot)) { LocalLibrary.StageStill(path); continue; }   // an indexed file's row (~id)
            var t = new Track(slot);
            if (!t.IsValid || !t.ImageId.IsEmpty) continue;
            ref var row = ref staging.Tracks.RowFor(new StagedId(staging.AddText(Encoding.UTF8.GetBytes(uri))), Authority.Local, (uint)TrackFields.Identity);
            row.Image = staging.AddText(Encoding.UTF8.GetBytes(cover));
            row.DurationMs = t.DurationMs;
            row.Flags = t.FlagBits & (uint)TrackFlags.IdentityMask;
            n++;
        }
        if (n > 0) Entities.Commit(staging);
        Staging.Return(staging);
        if (n > 0) Entities.Publish();
        LocalLink.RefreshVideoPictures();   // a linked video's still landed: its Spotify song's video picture (#240 version cards)
    }

    /// <summary>"Remove from Local Files" on a dropped file's row: its membership leaves the list (the file stays on disk). Returns where it was (for
    /// <see cref="RestoreLocalFile"/>), or -1 when it was not listed. UI thread.</summary>
    public static int RemoveLocalFile(int trackSlot)
    {
        var local = LocalFiles;
        if (!local.IsValid) return -1;
        var e = Entities.Current.Edges.PlaylistTracks;
        int at = e.Targets(local.Slot).IndexOf(trackSlot);
        if (at < 0) return -1;
        s_removedEdge = e.Payload(local.Slot)[at];
        e.RemoveAt(local.Slot, at);
        local.Refold();
        Entities.Publish();
        return at;
    }

    /// <summary>Undo of <see cref="RemoveLocalFile"/>: the row goes back where it was, with its added date. UI thread.</summary>
    public static void RestoreLocalFile(int trackSlot, int at)
    {
        var local = LocalFiles;
        if (!local.IsValid || !new Track(trackSlot).IsValid) return;
        var e = Entities.Current.Edges.PlaylistTracks;
        if (e.Targets(local.Slot).IndexOf(trackSlot) >= 0) return;
        e.Insert(local.Slot, trackSlot, s_removedEdge, Math.Min(at, e.Targets(local.Slot).Length));
        local.Refold();
        Entities.Publish();
    }

    static PlaylistTrackEdge s_removedEdge;

    /// <summary>The file picker's play (0.2.9 <c>LocalFileActions.PlayDropped</c>): audio wins over video; nothing
    /// playable is an Error toast; no local playback wired is Informational; a video file plays as a video.</summary>
    static void PlayFiles(IReadOnlyList<string> paths)
    {
        var action = ClassifyDrop(paths, out string path);
        if (action == LocalDropAction.None) { Notify.Say(Loc.Get(Strings.LocalFile.Rejected), InfoBarSeverity.Error); return; }
        if (Playback.Audio.LocalPath is null) { Notify.Say(Loc.Get(Strings.LocalFile.NotReady), InfoBarSeverity.Informational); return; }
        // The tags are read off the UI thread (one head read, maybe a tail read: a slow drive must not stall a frame), then the row
        // is staged and played back on it.
        _ = Task.Run(() =>
        {
            bool read = LocalTags.TryRead(path, out Spotify.Audio.Format format, out LocalTagSet tags, out string why);
            Spotify.Post(() => PlayImported(path, format, tags, read, why));
        });
    }

    /// <summary>UI thread: the picked file's row (a library entry, "Added files": LocalLibrary.Added.cs), then played (a video file as a
    /// video: its row says so).</summary>
    static void PlayImported(string path, Spotify.Audio.Format format, LocalTagSet tags, bool read, string why)
    {
        var track = LocalLibrary.AddFile(path, format, in tags, read, why);
        if (!track.IsValid) { Notify.Say(Loc.Get(Strings.LocalFile.Rejected), InfoBarSeverity.Error); return; }
        // A video file is its own row's video (TrackFlags.LocalVideoFile, from its tags): it plays on the video host with no attachment.
        ReadOnlySpan<EntityRef> rows = [new EntityRef(EntityKind.Track, track.Slot)];
        Playback.PlayRows(rows, 0, LocalFiles.Id);
    }

    /// <summary><c>Shell.PickAndPlayFile</c> (0.2.9 <c>LocalFileActions.PickAndPlay</c>): one playable-files row in the
    /// system picker, then the drop path.</summary>
    static void PickAndPlay()
    {
        Pickers.Pick(
            PickerRequest.Open(Loc.Get(Strings.LocalFile.PickTitle), Video.LinkedVideoUx.PlayableFilter(Loc.Get(Strings.LocalFile.Filter))),
            done: picked => { if (picked is { Length: > 0 }) PlayFiles([picked]); },
            failed: ex => Log.Warn("localfile", "file picker failed", ex));
    }
}
