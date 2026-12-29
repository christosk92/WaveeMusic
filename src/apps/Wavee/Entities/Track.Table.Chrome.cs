// ── Entities/Track.Table.Chrome.cs ────────────────────────────────────────────────────────────────────────────────
// the detail track table's CHROME: the command bar (labeled commands promoted into the measured pane, the rest evicted
// into "…" with 16-DIP promotion hysteresis and a fit latch while search is open), the in-list search disclosure
// (66 → 160…280 over 260 ms, Reflow), the context band's words Find · Filter · Play, the column header (one ColumnSet +
// one TrackSize[] with the rows, keyed cells, sort carets), the Sort / More flyouts (Row size lives in "…"), the 368-wide filter card
// and the selection command bar's commands. The TableHost partial of Track.Table.cs.
// T8b: the PICTURES of the header, the command bar's buttons and surface (the selection bar rides it), the filter card and the
// placeholder row are the structure's (`TrackListStyle.Chrome`, Classic: `Themes\Classic\Structure\Lists\ClassicTrackChrome.cs`);
// what stays here is every decision, signal and overlay behind them.
// Plus, at STRUCT level, the embedded arm's lane constants (§6) — what the library's album pane shimmers under before a tracklist has answered (library rework §5.5;
// the header shim and the counted shimmer are Classic's `ClassicLibraryAlbumPane`, T10c1).
//
// Role: UI
// Owner: M
// Wave: 4.5
// Budget: 2600 lines (this file + Track.Table.cs)
// Spec: ch 01 §9 / ch 04 §9 (W4 · W10 · W11 · W21, §5 motion, §6 interaction)
//
// Every piece here that re-renders often is its OWN component reading its own signals (the header on shape/sort/checks,
// the search host on query/focus, the sort/density/select/filter buttons on their state), so typing a query or flipping
// a sort never re-renders the host and never touches the rows. The command bar itself is a Responsive box over ONE
// cached builder: it rebuilds on its measured width and on the signals the builder reads, not on a host render.

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee;

public readonly partial struct Track
{
    sealed partial class TableHost
    {
        /// <summary>The ONE search-disclosure duration: the width tween, the icon↔field cross-fade, the chrome brush fade
        /// and the underline all run on it, so the box growing and its styling resolving read as one motion.</summary>
        const float SearchExpandMs = 260f, SearchCollapseMs = 180f;
        /// <summary>What the bar's lane takes from the measured width before the commands fit: its own horizontal padding, both sides (the
        /// surface's 6 + 6). Named from the lane it describes, so the fit and the picture cannot drift apart (TC5 resolved the old literal 12).</summary>
        const float ToolbarPaneInset = 2f * Detail.VerticalLayout.ToolbarSurfacePadX;

        Action<Action>? _post;
        InputHooks? _hooks;

        /// <summary>The structure's command-bar kit (T8b); a host with no registry gets one that draws nothing (logged with the rows).</summary>
        /// <summary>The structure's kit as drawn in this table's tiers, read TRACKED (the calling render re-runs on a crossing).</summary>
        ITrackCommandKit Kit => (_listStyle?.Chrome.Commands ?? NoChromeKit.Instance).In(TiersNow());
        readonly Signal<bool> _searchExpanded = new(false);
        readonly Signal<bool> _searchFocused = new(false);
        bool _restoreSearchFocus;
        NodeHandle _searchButtonNode;

        // Conservative first-frame LABELED widths (Play next · Tune · Shuffle · Sort · Filter), refined by the measured commands; the
        // fit resolves against these and the pane.
        readonly Signal<int> _toolbarEpoch = new(0);
        readonly float[] _toolbarWidths =
            [CommandBarLayout.Nominal.Play, CommandBarLayout.Nominal.Tune, CommandBarLayout.Nominal.Shuffle, CommandBarLayout.Nominal.Sort, CommandBarLayout.Nominal.Filter];
        CommandBarFit? _toolbarFit;
        // The fit LATCHED when search opened, with the pane it resolved against: promoting/evicting mid-flight re-measures,
        // bumps the epoch and would hand the width tween a new target. A genuine pane resize drops the latch.
        (float Available, CommandBarFit Fit)? _searchOpenFit;
        int _selectionPrevCount;
        // A structure's worded Find and inline Select (ITrackCommandKit.FindCommand / SelectCommand): their measured widths join the fit's budget (the
        // first frame resolves against the nominals), and an inline Select leaves the "…" menu.
        float _findWordW = FindWordNominal, _selectW = SelectNominal;
        Action<RectF>? _measureFindWord;
        bool _inlineSelect;
        const float FindWordNominal = 72f, SelectNominal = 64f;

        Func<float, Element> _buildToolbar = null!;
        Func<Element> _barLive = null!;
        Func<bool> _barPending = null!;
        Func<Element> _headerShape = null!;
        Func<int, Element> _selectionCommands = null!;
        Action _openSearch = null!, _toggleFind = null!, _exitSelection = null!, _selectAllTracks = null!;
        Action<NodeHandle> _captureSearchButton = null!;
        // the shared selection lane's providers (cached: the lane's "…" re-reads them when it OPENS)
        Func<IReadOnlyList<Track>> _laneTracks = null!;
        Func<IReadOnlyList<Episode>> _laneEpisodes = null!;
        Func<PlaylistHost> _laneHost = null!;
        // the unavailable-songs bar (contract 1.22): its verb, whether it is on (the hero arm's clip inset follows it), and its cached tally
        Action _hideUnavailable = null!, _showUnavailable = null!;
        Action? _dismissUnavailable;
        /// <summary>The list bar's Tune verb, built once (the profile's own verb, read at click time).</summary>
        Action? _tuneToggle;
        readonly Signal<bool> _unavailableShown = new(false);
        /// <summary>The bar carries its second verb (Review, #240 S6): a structure may give it another band.</summary>
        readonly Signal<bool> _unavailableSecondary = new(false);
        UnavailableTally _tally;
        uint _tallyVersion, _tallyPublication;
        bool _tallySeeded;

        void InitChrome()
        {
            _buildToolbar = BuildToolbar;
            _barLive = LiveToolbar;
            _barPending = BarPending;
            _headerShape = HeaderOf;
            _hideUnavailable = () => SetFilters(_filters.Peek().WithPlayable(FilterFlags.PlayableOnly));
            // The bar's "Show them" and its way back, one verb: the list narrows to the songs the bar counts, and "Show all songs" puts every row back.
            _showUnavailable = () =>
            {
                var f = _filters.Peek();
                SetFilters(f.WithPlayable(f.UnplayableOnly ? FilterFlags.None : FilterFlags.UnplayableOnly));
            };
            _selectionCommands = SelectionCommands;
            _openSearch = () => _searchExpanded.Value = true;
            _toggleFind = () => { if (_searchExpanded.Peek()) CollapseSearch(restoreFocus: false); else _searchExpanded.Value = true; };
            _exitSelection = () => { _selection.ClearSelection(); if (_multi.Peek()) SetMultiSelect(false); };
            _selectAllTracks = SelectAllTracks;
            _laneTracks = SelectedTracks;
            _laneEpisodes = SelectedEpisodes;
            _laneHost = HostFor;
            _captureSearchButton = CaptureSearchButton;
        }

        // Reflow, never Reveal: the field must PUSH its neighbours through real layout. No ExitDynamics — the width runs
        // 260 ms both ways; only the swap and the underline take the 180 ms exit.
        static readonly LayoutTransition s_searchDisclosure = new(TransitionChannels.Position | TransitionChannels.Size,
            TransitionDynamics.Tween(SearchExpandMs, Easing.SmoothOut), Size: SizeMode.Reflow, Axes: SizeAxes.Width);

        static readonly LayoutTransition s_searchSwap = new(TransitionChannels.Opacity,
            TransitionDynamics.Tween(SearchExpandMs, Easing.SmoothOut),
            Enter: new EnterExit(Opacity: 0f, Active: true), Exit: new EnterExit(Opacity: 0f, Active: true),
            ExitDynamics: TransitionDynamics.Tween(SearchCollapseMs, Easing.FluentAccelerate));

        internal static PopupOptions MenuPopup => new(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss) { ConstrainToRootBounds = false };
        /// <summary>#48 M8: the Premium upsell is a content flyout (the FlyoutPresenter chrome), not a menu.</summary>
        static PopupOptions UpsellPopup => new(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup) { ConstrainToRootBounds = false };

        // ══ 1. THE CHROME STACK ══════════════════════════════════════════════════════════════════════════════════════

        /// <summary>Toolbar · [unavailable bar] · chips · lens · header (two-column); lens · header (no toolbar); [unavailable bar] · chips · lens ·
        /// header (the hero arm, whose toolbar lives in the hero). The chips sit BETWEEN the bar and the header — they change what
        /// the rows contain — and the lens directly above the header, in the header's own register (W18). No fill: the
        /// stuck stratum is an unpainted omission and the rows are clipped at its lower edge.</summary>
        Element Chrome(in Shape shape, Element? chips, Element? lens, bool tuneInline = true)
        {
            // An empty list that shows its recommendations lead has nothing to sort, filter or head: a theme that says so draws no chrome over it (one box, so a row of chrome
            // that comes back with the first song does so as a change of the box's height, not of the tree).
            if (EmptyLeadHides) return new BoxEl { Key = "chrome", Height = 0f, Shrink = 0f, HitTestVisible = false };
            float padX = RowMetrics.PadXFor(shape.Set.Tier);
            bool vertical = VerticalArm;
            bool toolbar = !vertical && _latest.ShowToolbar;
            // The header pays its OWN horizontal padding (the structure's header template insets its rule to the row plates' left
            // edge, tuned Classic D9 / V10); the toolbar sits at the plates' edge less the bar's own 6-DIP inset and keeps the
            // rows' right inset (the list bar's 6 / 14, board C-Album); the chips and the lens keep the rows' gutter (the chips: the page's, where it insets the list).
            Element Gutter(Element e) => new BoxEl { Direction = 1, MinWidth = 0f, Padding = new Edges4(padX, 0f, padX, 0f), Children = [e] };
            // A hero list the page already insets (the structure's page gutter, WinUI) has its rows' plates on that gutter, and the chips are plates
            // too: they stand on it, not a row gutter further in (WinUI's chips led at 35 under a band and rows on 16).
            float chipPad = vertical && _args.Value is { Embedded: false } args && ListPageInset(args) > 0f ? 0f : padX;
            // The loading band derives its shimmer from this chrome: each opaque part names its resting shape (audit B7 r2: the header, the
            // unavailable bar and the lens each shimmered as a default 10-DIP bar, so the band's chrome was 30 where the loaded hero form's is a
            // 1-DIP rule, and 34 where the columns form's header is 37 + 4: the rows moved by the difference on load). The header shimmers its own
            // template (the hero form's rule, the columns form's labels as bars).
            Element header = Embed.Comp(() => new TableHeader(this)) with { Key = "header", SkeletonProxy = _headerShape };
            var stack = new List<Element>(4);
            // The page bar (a page with no rail, tuned Classic D16) sits under the page head: its commands start on the head's words (the
            // rows' 8-DIP plate inset less the bar's own 6) on both sides, it carries the chips inline (D8), and 4 DIP of air part it from
            // the column header (board C-Liked: the head is 156).
            bool pageBar = PageBar;
            float pageBarInset = RowMetrics.RowInset - Detail.VerticalLayout.ToolbarSurfacePadX;
            if (toolbar)
                stack.Add(new BoxEl
                {
                    Key = "chrome:bar", Direction = 1, MinWidth = 0f,
                    Padding = pageBar ? new Edges4(pageBarInset, 0f, pageBarInset, 0f) : new Edges4(0f, 0f, RowMetrics.RowInset, 0f),
                    Margin = pageBar ? new Edges4(0f, 0f, 0f, Spacing.XS) : default,
                    Children = [Toolbar()],
                });
            // The Tune strip (contract 1.120): under the list bar while Tune is open. ONE slot, mounted whenever the list can be tuned, whose height eases
            // through real layout as the strip opens and shuts, so the rows slide instead of jumping (the chips slot's form below). The hero list's item
            // places it itself, outside the pinned part (ChromeItem).
            if (P.TuneStrip is not null && tuneInline) stack.Add(TuneSlot(padX));
            // The unavailable-songs bar (boards C-Unavailable / C-Unavailable-Compact, contract 1.22) leads what narrows the rows: under the
            // list bar in the two-column arm, first in the hero arm's pinned chrome (the hero above it). Its slot stays mounted on a track list
            // and eases its own height, so it never moves the rows by a snap.
            if (HasUnavailableBar)
                stack.Add(Embed.Comp(() => new TableUnavailableBar(this)) with { Key = "chrome:unavailable", SkeletonProxy = s_shut });
            // The chips stand in the page bar where the columns form draws one, else here: ONE slot in both forms whose height eases through real layout
            // (audit B9: Liked's crossing moved the rows by the chips' 40 at once), the chips themselves cross-fading between their two places.
            if (chips is not null && (vertical || _latest.ShowToolbar))
                stack.Add(new BoxEl
                {
                    Key = "chrome:chips-slot", Direction = 1, MinWidth = 0f, ClipToBounds = true, Layout = ChromeResize,
                    Children = pageBar ? [] : [new BoxEl { Key = "chrome:chips", Direction = 1, MinWidth = 0f, Padding = new Edges4(chipPad, 0f, chipPad, 0f), Children = [chips.Value] }],
                });
            if (lens is not null) stack.Add(Gutter(lens.Value) with { Key = "chrome:lens" });
            stack.Add(header);
            // The air under the header follows the bar above it: the two-column arm's, and the hero list's columns form, which draws the bar in its hero
            // (audit B9). An easing spacer (a margin cannot ease) in one wrapper in every form, so the form never re-parents the header.
            stack.Add(new BoxEl
            {
                Key = "chrome:air", Height = toolbar || ColumnsForm ? Spacing.XS : 0f, Shrink = 0f, HitTestVisible = false,
                Animate = MotionRecipes.CardResizeHeight,
            });
            Element[] children = [new BoxEl { Direction = 1, MinWidth = 0f, Children = stack.ToArray() }];
            // The 8 DIP above the header is AIR UNDER THE TOOLBAR, so an arm with no toolbar must not pay it: the
            // embedded pane's shimmer draws its own header shim (`ClassicLibraryAlbumPane`, compact), which states none, and the 8 the real
            // chrome used to add anyway moved every row down by that much on the frame the shimmer released.
            return new BoxEl
            {
                Key = "chrome", Direction = 1,
                // The hero arm's chrome lives in the list's own scroller: a find brings it back to its pin line (#230).
                OnRealized = vertical ? _captureChrome ??= n => _chromeNode = n : null,
                Padding = new Edges4(0f, toolbar ? Spacing.S : 0f, 0f, 0f),
                Children = children,
            };
        }

        /// <summary>The list bar (Find, Filter, the order, Select, its "…"). While the page's head has not answered (<see cref="TableArgs.HeadPending"/>)
        /// it SHIMMERS with the page, in its own place and size, and turns live with the region's one cross-fade when the head lands (owner 2026-10-25:
        /// a live bar stood beside the shimmering head). The shimmer is the bar itself, derived: its command components draw what they render
        /// (<see cref="BarPart"/>), and a shimmering bar reports no widths to the fit (<see cref="BuildToolbar"/>), so the live bar resolves against
        /// its real commands.</summary>
        Element Toolbar() => new SkelRegionEl(
            Pending: _barPending, Failed: s_barNeverFails, Content: _barLive, ShimmerSource: null, OnFailed: null,
            Reveal: SkelReveal.FadeOnly, Style: Design.Skeleton, Group: null, SmoothResize: false);

        Element LiveToolbar() => Responsive.Of("detail-track-commandbar", _buildToolbar, fallback: _lastW > 0f ? _lastW : 760f);

        /// <summary>Is the page's head still unanswered (the bar shimmers)? Tracked through the frame's own flag; false for a table with none.</summary>
        bool BarPending() => _args.Value?.HeadPending?.Invoke() ?? false;

        static readonly Func<bool> s_barNeverFails = static () => false;
        static readonly Action<float> s_noWidth = static _ => { };

        /// <summary>An opaque command component of the bar (the sort, filter, search and "…" buttons, the play-next split, the insights toggle) as it
        /// shimmers (<see cref="Detail.Skeleton.Derivable"/>): their renders only draw, and the anchors they capture are their own.</summary>
        static Element BarPart(Element part) => Detail.Skeleton.Derivable(part);

        // ══ 2. THE COMMAND BAR ══════════════════════════════════════════════════════════════════════════════════════

        /// <summary>The facts sheet's toggle this table's bar carries (tuned Classic I1): the frame's own answer, threaded down as
        /// the presence of the toggle object — the vertical arm's through its spec, the two-column arm's through the args.</summary>
        Detail.InsightsToggle? BarInsights => VerticalArm ? _latest.Vertical?.Insights : _latest.Insights;

        /// <summary>The list bar is the PAGE's bar (tuned Classic D16): a page with no rail (<see cref="Detail.Config.Rail"/> false) in its
        /// wide arm leads the bar with its Play split, a labelled Shuffle and its chips, under the page head.</summary>
        bool PageBar => (!VerticalArm || ColumnsForm) && !_latest.Embedded && !Cfg.Rail;

        /// <summary>The list bar (tuned Classic D3, decisions D-6 / D-10): left [Play next │ ⌄] [Shuffle] [Tune]; right [Filter (n)]
        /// [Sort ⌄] [Find] [Insights] [⋯]. Row size, Select and the column opt-ins live in "…" only.</summary>
        Element BuildToolbar(float available)
        {
            _ = _toolbarEpoch.Value;   // measured labeled widths refine the first-frame budgets
            if (_selectionVisible?.Value == true && _dockHost is null) return SelectionSurface("selection");
            // The bar this build draws shimmers (the page's head is unread): its commands are bars of guessed widths, so they report none to the fit and
            // anchor nothing. Untracked: the region swaps the bar when the head lands, and the live bar is a fresh build.
            bool live = !Reactive.Untrack(_barPending);
            // The insights toggle ARRIVES when the page's facts settle, which can be after this bar has drawn (a playlist's facts are a scan of its
            // rows): a live bar that drew without it fades it in as its slot opens (see below). One that has it from its first live build shows it
            // as it always did, and a bar that shimmers again (the head pending once more) starts over.
            if (live)
            {
                if (BarInsights is not null && !_barHadInsights && _barLiveBuilt) _insightsArrives = true;
                _barHadInsights = BarInsights is not null;
                _barLiveBuilt = true;
            }
            else _barLiveBuilt = _barHadInsights = _insightsArrives = false;

            // The hero list's columns form (audit B9) draws the two-column arm's bar; the read is tracked, so a crossing that flips the form rebuilds it.
            bool vertical = VerticalArm && HeroFormLive;
            bool pageBar = PageBar;
            // A structure that draws Tune in its hero at this tier (DetailTableTier.TuneInHero, WinUI) leaves it off the bar: one home per verb.
            bool hasTune = P.Tune is not null && !(vertical && ShellPolicy.Tracked.DetailTiers.For(TiersNow()).Table.TuneInHero);
            // #48 Mix: the Mix toggle rides Tune's slot (and its measured width) on a playlist that has no Tune.
            bool hasMix = !hasTune && P.MixToggle is not null;
            bool hasTuneSlot = hasTune || hasMix;
            var insights = BarInsights;
            bool explicitSearch = _searchExpanded.Value;
            var w = _toolbarWidths;
            // The page bar's lead (split · Shuffle · divider) is ONE measured command in the Play slot and Shuffle never leaves it; the chips
            // keep their least width (D8), so the view commands are what a narrow bar evicts.
            Element? chips = pageBar ? P.ContentFilterBar?.Invoke() : null;
            var widths = new CommandWidths(w[0], w[1], pageBar ? 0f : w[2], w[3], w[4]);
            float pane = HeldPane(MathF.Max(0f, available - ToolbarPaneInset));
            float fitPane = chips is null ? pane : MathF.Max(0f, pane - CommandBarLayout.InlineChipsMin - CommandBarLayout.InlineChipsTrail);
            // A structure's worded Find and inline Select take their measured room before the ladder runs (the fit itself reserves the 32-DIP glyph).
            bool findWord = !explicitSearch && Kit.FindCommand("", false, _openSearch, _captureSearchButton) is not null;
            Element? select = Cfg.Selection != ItemsSelectionMode.None
                ? Kit.SelectCommand(Loc.Get(Strings.Detail.Select), false, () => SetMultiSelect(!_multi.Peek()))
                : null;
            _inlineSelect = select is not null;
            if (findWord) fitPane = MathF.Max(0f, fitPane - MathF.Max(0f, _findWordW - CommandBarLayout.SearchIconWidth));
            if (select is not null) fitPane = MathF.Max(0f, fitPane - CommandBarLayout.Gap - _selectW);
            var fit = CommandBarLayout.Resolve(fitPane, in widths, vertical, hasTuneSlot, insights is not null, explicitSearch, _toolbarFit);
            if (pageBar) fit = fit with { Inline = fit.Inline | InlineCommand.Shuffle };
            if (!explicitSearch) _searchOpenFit = null;
            else if (_searchOpenFit is { } latched && MathF.Abs(latched.Available - pane) <= 0.5f) fit = latched.Fit;
            else _searchOpenFit = (pane, fit);
            fit = HoldThroughCrossing(fit, available);
            _toolbarFit = fit;

            var left = new List<Element>(3);
            if (pageBar)
                left.Add(MeasuredCommand(0, "cmd:page-lead:" + _contextText,
                    Kit.PageLead(_latest.Source.Context, _accent, _playAll, Loc.Get(Strings.Detail.Shuffle), _shuffle), live));
            else if (!vertical)
            {
                IReadOnlyList<MenuFlyoutItem> playItems =
                [
                    new(Loc.Get(Strings.Detail.AddToQueue), ActionIcons.Resolve(ActionIcons.Queue), true,
                        () => RunOnContext(ActionId.AddToQueue)),
                ];
                left.Add(MeasuredCommand(0, "cmd:play-next:" + _contextText,
                    BarPart(Kit.PlayNext(Loc.Get(Strings.Detail.PlayNext), () => RunOnContext(ActionId.PlayNext), playItems)), live));
            }
            if (!pageBar && fit.Has(InlineCommand.Shuffle))
                left.Add(MeasuredCommand(2, "cmd:shuffle", Kit.Labeled(Icons.Shuffle, Loc.Get(Strings.Detail.Shuffle), false, Shuffle, null), live));
            // Tune is the structure's AI action (contract 1.120), lit while the mix is tuned or its strip is open: the read is tracked, so the bar follows it.
            if (hasTune)
                left.Add(MeasuredCommand(1, "cmd:tune", ToolTip.Wrap(
                    Kit.TuneCommand(Loc.Get(Strings.Detail.Tuning.Tune), P.TuneLit?.Invoke() ?? false, _tuneToggle ??= () => _latest.Profile.Tune?.Invoke()),
                    Loc.Get(Strings.Detail.Tuning.Tooltip)), live));
            else if (hasMix)
                left.Add(MeasuredCommand(1, "cmd:mix", BarPart(Embed.Comp(() => new MixSplitButton(this))), live));

            var view = new List<Element>(2);
            if (fit.Has(InlineCommand.Filter))
                view.Add(FilterCommandSlot(fit.Has(InlineCommand.FilterLabel), live));
            if (fit.Has(InlineCommand.Sort))
                view.Add(MeasuredCommand(3, "cmd:sort", BarPart(Embed.Comp(() => new TableSortButton(this))), live));

            var overflow = (InlineCommand.Shuffle | InlineCommand.Filter | InlineCommand.Sort) & ~fit.Inline;
            _moreOverflow = overflow;
            if (_latest.MenuBridge is { } bridge) bridge.List = _bridgeList ??= BridgeListItems;
            var tailList = new List<Element>(3);
            // The toggle sits in a slot that is in EVERY build: empty (0 wide, its leading gap taken back) until the page's facts settle. A toggle
            // that arrives late opens the slot through real layout, so the commands before it slide over to make room instead of moving 42 at once
            // (audit FU2c), and fades in as it opens. The slot is there before the toggle on purpose: a slot that mounted WITH it would be an
            // entering reflow, which the commit does not lay out at its start before the other commands' FLIPs are measured (AppHost.SeedReflowsFirst
            // seeds the nodes that were there), so each command counted the room twice (drawn 42 to the right, sliding back). The arrival is often a
            // frame-clock timer's commit (the list's hold running out of its budget), which the engine captures for since FU2c.
            tailList.Add(new BoxEl
            {
                Key = "cmd:insights-slot", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, ClipToBounds = true,
                Margin = s_insightsSlotMargin, Padding = insights is null ? default : s_insightsSlotPad,
                Animate = Design.Reduced ? null : s_insightsSlotMotion,
                Children = insights is null ? [] : [ArrivingToggle(BarPart(Detail.InsightsBarButton(insights)))],
            });
            if (select is not null)
                tailList.Add(Kit.Command("cmd:select", select.Value, live ? w => MeasureExtra(ref _selectW, w) : s_noWidth));
            // Where the tier gives the page ONE "…" in the hero (Zune and WinUI Compact), the bar draws none: the hero's carries the list options. The
            // button is keyed on the page alone (the evicted commands are a re-pushed prop, never a key), and it fades in and out across the edge.
            if (PageMenuNow() != global::Wavee.Theming.DetailPageMenu.Hero)
                tailList.Add(BarPart(Embed.Comp(new MoreProps(overflow), () => new TableMoreButton(this))
                    with { Key = "cmd:more:" + _contextText, Enter = MoreFade, Exit = MoreFade, Transition = MoreFadeMotion }));
            Element[] tail = tailList.ToArray();

            Element search = BarPart(Embed.Comp(new SearchProps(fit.SearchExpanded, fit.SearchWidth, false, Funnel: false), () => new TableSearchHost(this))
                with { Key = "search-host" });
            // One slot in every fit (audit B9): the worded Find measures its width through it, the glyph form simply sits in it, so a crossing that
            // gives Find its word or takes it keeps the search host's node (and a typed query) instead of re-parenting it.
            search = new BoxEl
            {
                Key = "search-host:slot", Direction = 1, Shrink = 0f, OnRealized = live ? _anchorFilter ??= h => _filterAnchor.Value = h : null,
                OnBoundsChanged = findWord && live ? _measureFindWord ??= r => { if (!_searchExpanded.Peek()) MeasureExtra(ref _findWordW, r.W); } : null,
                Children = [search],
            };
            return Kit.Surface("normal", Kit.Bar(left.ToArray(), view.ToArray(), search, tail, chips));
        }

        Element MeasuredCommand(int slot, string key, Element command, bool live)
            => Kit.Command(key, command, live ? w => MeasureToolbarCommand(slot, w) : s_noWidth);

        /// <summary>The list bar's "…" coming or going where a tier moves the page's ONE "…" to the hero: an opacity fade, never a cut.</summary>
        static readonly EnterExit MoreFade = new(Opacity: 0f, Active: true);

        /// <summary>The insights toggle's slot opening (closing) through real layout when the toggle arrives late (leaves), so the commands before it
        /// ride the re-solve. Size only: the toggle fades itself (<see cref="ArrivingToggle"/>). On the commands' own motion (every theme's
        /// <c>CommandMotion</c> is a 220 ms SmoothOut slide): a command the same commit refits (a Filter folding its word) slides on its FLIP while the
        /// slot shoves it, and the two sum to one glide only on the same curve (on the 260 ms disclosure it dipped 24 left and came back).</summary>
        static readonly LayoutTransition s_insightsSlotMotion = new(TransitionChannels.Size, TransitionDynamics.Tween(InsightsSlotMs, Easing.SmoothOut),
            Size: SizeMode.Reflow, Anchor: SizeAnchor.Trailing, Axes: SizeAxes.Width);

        const float InsightsSlotMs = 220f;

        /// <summary>The slot takes the bar's gap before it back (an empty slot adds no room) and carries it inside once it holds the toggle.</summary>
        static readonly Edges4 s_insightsSlotMargin = new(-CommandBarLayout.Gap, 0f, 0f, 0f), s_insightsSlotPad = new(CommandBarLayout.Gap, 0f, 0f, 0f);

        /// <summary>A toggle that arrives after the bar's first live build fades in (and out) with the "…" button's fade; one the bar has from its first
        /// live build lands with the bar.</summary>
        Element ArrivingToggle(Element toggle)
            => _insightsArrives ? toggle with { Enter = MoreFade, Exit = MoreFade, Transition = MoreFadeMotion } : toggle;

        /// <summary>The bar has had a live build, it held the insights toggle at its last one, and the toggle has arrived after the first (its slot eases).</summary>
        bool _barLiveBuilt, _barHadInsights, _insightsArrives;
        static global::FluentGpu.Animation.MotionTokenDef MoreFadeMotion => global::FluentGpu.Animation.MotionTok.ControlFast;
        Action<NodeHandle>? _anchorFilter;

        // ── the fit across a crossing (audit B9) ──
        global::Wavee.Theming.TierFacts _fitTiers;
        global::Wavee.Theming.Contracts.DetailForm _fitForm;
        float _fitAvail = -1f;
        bool _refitPosted;
        Action? _refit;

        /// <summary>A crossing re-builds this bar on its commit frame with the width it measured BEFORE the commit (the bar measures again only after that
        /// frame's layout). A fit against that stale width can evict a command the new width keeps, and a command evicted and promoted again a frame later
        /// is rebuilt (it left on its exit, so the next one is a new node). So until the bar has measured again, a crossing only ADDS what the new fit
        /// promotes, and the frame after re-fits for real (a genuine eviction then leaves on its own motion). Tracked: the tiers and the form are this
        /// bar's inputs anyway.</summary>
        CommandBarFit HoldThroughCrossing(CommandBarFit fit, float available)
        {
            var tiers = TiersNow();
            var form = _args.Value!.Form;
            bool crossed = _fitAvail >= 0f && (tiers.Window != _fitTiers.Window || tiers.Content != _fitTiers.Content || form != _fitForm);
            if (crossed && MathF.Abs(available - _fitAvail) < 0.5f && _toolbarFit is { } held)
            {
                fit = fit with { Inline = fit.Inline | held.Inline };
                if (!_refitPosted && _post is { } post)
                {
                    _refitPosted = true;
                    post(_refit ??= () =>
                    {
                        _refitPosted = false;
                        _fitTiers = (_facts ?? global::Wavee.Theming.ThemeHost.Facts).Peek().Tiers;
                        _fitForm = _latest.Form;
                        _toolbarEpoch.Value = _toolbarEpoch.Peek() + 1;
                    });
                }
            }
            else
            {
                _fitTiers = tiers;
                _fitForm = form;
            }
            _fitAvail = available;
            return fit;
        }

        /// <summary>The pane the bar's fit last resolved against, and the hold that pins it while the filter card is open: a resize that
        /// would evict the Filter button (the card's anchor) re-fits only after the card closes, so the card is never closed by its own
        /// bar. <see cref="Overlay"/>'s PinsAnchor is the auto-hide scope's contract, not this one.</summary>
        float _barPane;
        float? _filterHoldPane;

        float HeldPane(float pane)
        {
            _barPane = pane;
            return _filterHoldPane ?? pane;
        }

        /// <summary>The filter card opened (holds the bar's rung) or closed (releases it and re-fits to the pane as it is now).</summary>
        void HoldBarForFilterCard(bool open)
        {
            if (open) { _filterHoldPane = _barPane > 0f ? _barPane : null; return; }
            if (_filterHoldPane is null) return;
            _filterHoldPane = null;
            _toolbarEpoch.Value = _toolbarEpoch.Peek() + 1;
        }

        /// <summary>Open or close the filter card under <paramref name="anchor"/>, holding the bar's rung while it is open.</summary>
        void ToggleFilterCard(IOverlayService overlay, Ref<NodeHandle> anchor, Ref<OverlayHandle?> handle)
        {
            // Where the structure draws menus as a sheet (Classic Compact, board C-Flyouts-Compact) the card opens in that sheet, not anchored.
            if (!Controls.IsNullOverlay(overlay) && handle.Value is not { IsOpen: true } && ContextSheets.SheetNow())
            {
                var sheet = ContextSheets.OpenContent(overlay, () => Embed.Comp(() => new TableFilterFlyout(this)),
                    () => { handle.Value = null; HoldBarForFilterCard(false); });
                handle.Value = sheet;
                HoldBarForFilterCard(true);
                return;
            }
            ToggleOverlay(overlay, anchor, handle, () => Embed.Comp(() => new TableFilterFlyout(this)), FilterPopup, () => HoldBarForFilterCard(false));
            if (handle.Value is { IsOpen: true }) HoldBarForFilterCard(true);
        }

        /// <summary>The inline Filter command of the bar. Its props carry the label, so a rung that drops the word re-renders the SAME
        /// button (an open card keeps its anchor and handle); only the labelled form reports its width to the fit.</summary>
        Element FilterCommandSlot(bool labelled, bool live)
            => MeasuredCommand(labelled ? 4 : -1, "cmd:filter",
                BarPart(Embed.Comp(new FilterCommandProps(labelled), () => new TableFilterButton(this, textMode: false, command: true))), live);

        void MeasureExtra(ref float slot, float width)
        {
            if (width <= 1f || MathF.Abs(slot - width) <= 0.5f) return;
            slot = width;
            _toolbarEpoch.Value = _toolbarEpoch.Peek() + 1;
        }

        void MeasureToolbarCommand(int slot, float width)
        {
            if ((uint)slot >= (uint)_toolbarWidths.Length || width <= 1f) return;
            if (MathF.Abs(_toolbarWidths[slot] - width) <= 0.5f) return;
            _toolbarWidths[slot] = width;
            _toolbarEpoch.Value = _toolbarEpoch.Peek() + 1;
        }

        /// <summary>The sort's one word: the list's own order reads "Album order" on an album and "Custom order" elsewhere.</summary>
        string SortLabelFor(SortColumn c) => c switch
        {
            SortColumn.Index => Loc.Get(Cfg.Kind == DetailKind.Album ? Strings.Detail.Sort.AlbumOrder : Strings.Detail.Sort.CustomOrder),
            SortColumn.Title => Loc.Get(Strings.Detail.Sort.Title),
            SortColumn.Artist => Loc.Get(Strings.Detail.Sort.Artist),
            SortColumn.Album => Loc.Get(Strings.Detail.Sort.Album),
            SortColumn.DateAdded => Loc.Get(Strings.Detail.Sort.DateAdded),
            SortColumn.Duration => Loc.Get(Strings.Detail.Sort.Duration),
            SortColumn.Plays => Loc.Get(Strings.Detail.Column.Plays),
            _ => "",
        };

        /// <summary>The sort FIELDS the surface can honour as a radio group, then the direction pair. Plays is offered only
        /// while its lane is visible — sorting by a column the reader cannot see reorders for no stated reason.</summary>
        List<MenuFlyoutItem> SortItems()
        {
            var cur = _sort.Peek();
            var cfg = Cfg;
            var items = new List<MenuFlyoutItem>(10);
            void Field(SortColumn col) => items.Add(MenuFlyoutItem.RadioItem(SortLabelFor(col), cur.Column == col,
                () => SetSort(col == SortColumn.Index ? SortSpec.Default : new SortSpec(col, _sort.Peek().Descending))));
            Field(SortColumn.Index);
            Field(SortColumn.Title);
            Field(SortColumn.Artist);
            if (cfg.ShowAlbumColumn) Field(SortColumn.Album);
            if (_latest.Source.HasDateAdded) Field(SortColumn.DateAdded);
            if (TableColumnsPref.PlaysVisible(cfg.ShowPlays, cfg.PlaysColumnOptIn, TableColumnsPref.PlaysNow()) || _latest.Source.HasRowPlays) Field(SortColumn.Plays);
            Field(SortColumn.Duration);
            // Direction applies to custom order too: descending is the explicit "invert this list".
            items.Add(MenuFlyoutItem.Separator);
            items.Add(MenuFlyoutItem.RadioItem(Loc.Get(Strings.Detail.Sort.Ascending), !cur.Descending,
                () => SetSort(_sort.Peek() with { Descending = false })));
            items.Add(MenuFlyoutItem.RadioItem(Loc.Get(Strings.Detail.Sort.Descending), cur.Descending,
                () => SetSort(_sort.Peek() with { Descending = true })));
            return items;
        }

        // ══ 3. SEARCH ═══════════════════════════════════════════════════════════════════════════════════════════════

        sealed record SearchProps(bool Expanded, float Width, bool Compact, bool Funnel = true);

        /// <summary>The context band's search field. Its width is DERIVED: the band is <paramref name="availW"/> wide with
        /// the gutter either side, and the right cluster is its words plus one cluster gap — the identity block is
        /// unmounted while search is open, so all of that room is the field's.
        /// <para><paramref name="insights"/> = this arm hosts the facts sheet, so the cluster is FOUR words, not three
        /// (<see cref="Detail.InsightsSheet.BandActionsWidth"/>). Threaded from the frame's own answer, never
        /// re-derived — the field must reserve for exactly the cluster <see cref="BandActions"/> builds.</para></summary>
        Element CompactSearch(float availW, float left, bool insights)
        {
            float claim = Detail.BandActionsClaim(Loc.Get(Strings.Detail.Filter.Find), Loc.Get(Strings.Detail.Filter.Short),
                                                  Loc.Get(Strings.Detail.Play), insights);
            float room = availW - left * 2f - claim - Detail.BandLayout.ClusterGap;
            float width = MathF.Max(CommandBarLayout.SearchWithFilterWidth, MathF.Min(room, CommandBarLayout.SearchMax));
            return Embed.Comp(new SearchProps(false, width, true), () => new TableSearchHost(this)) with { Key = "compact-search-host" };
        }

        /// <summary>The band's RIGHT cluster: Find · Filter · [Insights ·] Play as plateless words — the same handlers the
        /// rest-state search glyph, the funnel, the sheet's hero toggle and the play FAB carry. Find keeps its node
        /// capture so a collapse restores focus.
        /// <para><paramref name="insights"/> non-null ⇒ this arm hosts the facts SHEET and the pinned band is where its
        /// toggle stays reachable after the hero has collapsed (Detail.Insights.cs §7 carries the whole argument, and
        /// why the hero keeps its own). It sits between the view verbs and the terminal primary.</para></summary>
        Element BandActions(Detail.InsightsToggle? insights)
        {
            Element[] kids = insights is null
                ?
                [
                    Controls.TextAction(Loc.Get(Strings.Detail.Filter.Find), _toggleFind) with { Key = "band:find", OnRealized = _captureSearchButton },
                    Embed.Comp(() => new TableFilterButton(this, textMode: true)) with { Key = "band:filter" },
                    Controls.TextAction(Loc.Get(Strings.Detail.Play), _playAll, primary: true) with { Key = "band:play" },
                ]
                :
                [
                    Controls.TextAction(Loc.Get(Strings.Detail.Filter.Find), _toggleFind) with { Key = "band:find", OnRealized = _captureSearchButton },
                    Embed.Comp(() => new TableFilterButton(this, textMode: true)) with { Key = "band:filter" },
                    Detail.InsightsBandAction(insights),
                    Controls.TextAction(Loc.Get(Strings.Detail.Play), _playAll, primary: true) with { Key = "band:play" },
                ];
            return new BoxEl
            {
                Direction = 0, Gap = Detail.BandLayout.ActionGap, Shrink = 0f, AlignItems = FlexAlign.Center,
                Children = kids,
            };
        }

        void CaptureSearchButton(NodeHandle node)
        {
            _searchButtonNode = node;
            if (!_restoreSearchFocus) return;
            _restoreSearchFocus = false;
            var hooks = _hooks;
            _post?.Invoke(() => hooks?.FocusNode?.Invoke(node, true));
        }

        void CollapseSearch(bool restoreFocus)
        {
            _restoreSearchFocus |= restoreFocus;
            _searchFocused.Value = false;
            _searchExpanded.Value = false;
            // The button that opened the field is already mounted when the field closed from the band (Find stays up):
            // hand focus back now rather than waiting for a capture that will not re-run.
            if (restoreFocus && !_searchButtonNode.IsNull && VerticalArm) CaptureSearchButton(_searchButtonNode);
        }

        /// <summary>The search host: two keyed LAYERS (icon, field) cross-fading inside a box whose WIDTH reflows; the
        /// chrome (corners, border width) is mounted at all times and only its colours fade, because neither radius nor
        /// border width is an animatable channel.</summary>
        sealed class TableSearchHost(TableHost host) : Component
        {
            public override Element Render()
            {
                var h = host;
                var p = UseProps<SearchProps>();
                bool expanded = p.Compact ? h._searchExpanded.Value : p.Expanded;
                float edge = h.Kit.CommandEdge;   // the structure's command edge at this tier (Classic Compact: 40)
                float width = p.Compact && !expanded ? CommandBarLayout.SearchWithFilterWidth : p.Width;
                if (!expanded) width = MathF.Max(width, edge);
                bool queryActive = h._query.Value.Length > 0;
                bool focused = expanded && h._searchFocused.Value;
                // A structure's worded Find (ITrackCommandKit.FindCommand) sizes to its word at rest; the open field keeps the fit's width.
                Element? word = !expanded && !p.Compact
                    ? h.Kit.FindCommand(Loc.Get(Strings.Detail.Filter.Find), queryActive, h._openSearch, h._captureSearchButton)
                    : null;
                if (word is not null) width = float.NaN;
                Element query = expanded
                    ? new BoxEl
                    {
                        Key = "search:field", Direction = 1, Height = edge, Animate = s_searchSwap,
                        Children = [Embed.Comp(() => new TableSearchField(h, band: p.Compact))],
                    }
                    : word is not null
                    ? new BoxEl
                    {
                        Key = "search:word", Direction = 1, Height = edge, JustifySelf = FlexAlign.Start, Animate = s_searchSwap,
                        Children = [ToolTip.Wrap(word.Value, Loc.Get(Strings.Detail.Filter.SearchThisList))],
                    }
                    : new BoxEl
                    {
                        Key = "search:icon", Direction = 1, Width = edge, Height = edge, JustifySelf = FlexAlign.Start, Animate = s_searchSwap,
                        Children = [ToolTip.Wrap(h.Kit.IconButton(Icons.Search, queryActive, h._openSearch, h._captureSearchButton),
                                                 Loc.Get(Strings.Detail.Filter.SearchThisList))],
                    };
                // No explicit row width: it fills the host whose width is the tween, so the funnel rides the right edge
                // for the whole flight instead of hanging past a narrower clip. The query region SHRINKS (G-254): a ZStack
                // measures its widest layer and the engine's flex items do not shrink by default (MinWidth 0 is no stand-in),
                // so without it a long query, or the 66-DIP start of the expand tween, pushes the fixed 32-DIP funnel out.
                var row = new BoxEl
                {
                    Direction = 0, Gap = expanded ? 0f : CommandBarLayout.Gap, Height = edge, AlignItems = FlexAlign.Center,
                    Children =
                    [
                        new BoxEl { Key = "search-query-region", ZStack = true, Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = edge, ClipToBounds = true, Children = [query] },
                    ],
                };
                // STABLE key: keying on capabilities would remount the funnel and orphan an open flyout. The command bar's host has no
                // funnel: its Filter is a command of its own.
                if (p.Funnel)
                    row = row with { Children = [.. row.Children, Embed.Comp(() => new TableFilterButton(h, textMode: false)) with { Key = "search-filter" }] };
                Element[] layers = focused
                    ?
                    [
                        row,
                        new BoxEl
                        {
                            Key = "search-underline", Height = 2f, AlignSelf = FlexAlign.End, Fill = Prop.Of(static () => Tok.AccentDefault),
                            HitTestVisible = false, Animate = s_searchSwap,
                        },
                    ]
                    : [row];
                return new BoxEl
                {
                    ZStack = true, Width = width, Height = edge, Shrink = 0f, Corners = Radii.ControlAll,
                    Fill = expanded ? (focused ? Tok.FillControlInputActive : Tok.FillControlDefault) : ColorF.Transparent,
                    BorderWidth = 1f,
                    BorderColor = expanded ? Tok.StrokeControlDefault : ColorF.Transparent,
                    BrushTransitionMs = SearchExpandMs,
                    Animate = s_searchDisclosure,
                    ClipToBounds = true,
                    Children = layers,
                };
            }
        }

        /// <summary>The chromeless editor on the host's query signal. It collapses itself on the query-EMPTY edge (✕ or
        /// backspacing out) and on Esc — both handing focus back — and on a blur while empty, without restoring focus.
        /// <para><paramref name="band"/>: this is the vertical arm's sticky-band copy. The hero bar and the band both mount a
        /// field on the same expand, so only the one that owns input (<c>_compactInteractive</c>) takes focus on realize:
        /// two focus requests made the loser blur while empty, and that blur collapsed the find the moment it opened.</para></summary>
        sealed class TableSearchField(TableHost host, bool band = false) : Component
        {
            public override Element Render()
            {
                var h = host;
                var hooks = UseContext(InputHooks.Current);
                var post = UsePost();
                bool hasQuery = h._query.Value.Length > 0;
                var hadQuery = UseRef(hasQuery);
                UseEffect(() =>
                {
                    bool had = hadQuery.Value;
                    hadQuery.Value = hasQuery;
                    if (had && !hasQuery) post(() => h.CollapseSearch(restoreFocus: true));
                }, DepKey.From(hasQuery));
                var parts = UseMemo(() => new TemplateParts
                {
                    [EditableText.PartRoot] = b => b with
                    {
                        OnRealized = n =>
                        {
                            // The band owns input only where it SHOWS: the hero form's collapsed band once the chrome pins. The columns form pins the
                            // hero whole and draws no band, so its hidden copy taking focus there (scrolled: the chrome engaged) was refused, blurred
                            // while empty and collapsed the find on the frame it opened.
                            bool bandOwns = h._compactInteractive.Peek() && !h.ColumnsForm;
                            if (!h.VerticalArm || band == bandOwns) post(() => hooks.FocusNode?.Invoke(n, false));
                        },
                    },
                }, DepKey.Empty);
                // The field mounts once (its props freeze): the clear affix is a live component of its own, not a field.
                return Embed.Comp(() => new EditableText
                {
                    Text = h._query,
                    Width = float.NaN,
                    Height = 32f,
                    Chromeless = true,
                    Placeholder = Loc.Get(Strings.Detail.Filter.SearchThisList),
                    LeftAffix = new BoxEl
                    {
                        Width = 28f, Height = 32f, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                        HitTestVisible = false, Children = [Icon(Icons.Search, 13f, Tok.TextTertiary)],
                    },
                    RightAffix = Embed.Comp(() => new TableSearchClear(h)),
                    OnCancel = () => h.CollapseSearch(restoreFocus: true),
                    OnFocusChanged = isFocused =>
                    {
                        h._searchFocused.Value = isFocused;
                        if (!isFocused && h._query.Peek().Length == 0) post(() => h.CollapseSearch(restoreFocus: false));
                    },
                    Parts = parts,
                });
            }
        }

        sealed class TableSearchClear(TableHost host) : Component
        {
            public override Element Render()
            {
                var h = host;
                bool hasQuery = h._query.Value.Length > 0;
                return new BoxEl
                {
                    Direction = 0, Gap = 1f, Height = 32f, AlignItems = FlexAlign.Center, Padding = new Edges4(0f, 0f, 3f, 0f),
                    Children = hasQuery
                        ?
                        [
                            ToolTip.Wrap(new BoxEl
                            {
                                Width = 26f, Height = 26f, AlignSelf = FlexAlign.Center, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                                Corners = Radii.ControlAll, Focusable = true, Role = AutomationRole.Button,
                                OnClick = () => h._query.Value = "",
                                Children = [Icon(Icons.ClearText, 12f, Tok.TextSecondary)],
                            }.Interactive(Interaction.Subtle), Loc.Get(Strings.Detail.Filter.Clear)),
                        ]
                        : [],
                };
            }
        }

        // ══ 4. THE COLUMN HEADER ════════════════════════════════════════════════════════════════════════════════════

        /// <summary>The header grid over the SAME TrackSize[] the rows use, keyed exactly like the row cells so a lane that
        /// leaves at a breakpoint is removed rather than reconciled against its neighbour. Shifts +28 while the check lane
        /// is in (333 ms), with a 1-DIP divider as the band's single hairline.</summary>
        sealed class TableHeader(TableHost host) : Component
        {
            public override Element Render() => host.HeaderOf();
        }

        /// <summary>The structure's column header over the current shape, sort and form (the header component's render, and its shape in a loading band).</summary>
        Element HeaderOf()
        {
            var shape = ShapeValue;
            var template = _listStyle?.Chrome.Header;
            if (template is null) return new BoxEl();
            return template(new TrackHeaderArgs
            {
                Set = shape.Set, Tracks = shape.Tracks, Sort = _sort.Value, SortSignal = _sort,
                Checks = _checksVisible?.Value ?? false, Vertical = HeroFormLive,
                OnSort = SortBy,
                EpisodeRows = Cfg.Content == DetailContent.Episodes, NarrowEpisode = shape.NarrowEpisode,
            });
        }

        /// <summary>A part that rests shut until the rows say otherwise (the unavailable bar while no row is known): its loading shape is nothing.</summary>
        static readonly Func<Element> s_shut = static () => new BoxEl { Height = 0f, HitTestVisible = false };

        /// <summary>A header was clicked: the sort cycle (<see cref="TableRules.NextSort"/>) is the core's.</summary>
        void SortBy(SortColumn col, bool artistColumn) => SetSort(TableRules.NextSort(_sort.Peek(), col, artistColumn));

        // ══ 5. THE FLYOUT BUTTONS ═══════════════════════════════════════════════════════════════════════════════════

        /// <summary>One anchored overlay at a time per button: a second click closes it.</summary>
        internal static void ToggleOverlay(IOverlayService overlay, Ref<NodeHandle> anchor, Ref<OverlayHandle?> handle,
                                  Func<Element> content, PopupOptions options, Action? closed = null)
        {
            if (Controls.IsNullOverlay(overlay)) return;
            if (handle.Value is { IsOpen: true } open) { open.Close(); return; }
            var opened = overlay.Open(() => anchor.Value, content, FlyoutPlacement.BottomEdgeAlignedRight, options);
            handle.Value = opened;
            opened.ClosedAction = () => { handle.Value = null; closed?.Invoke(); };
        }

        /// <summary>#48: the list bar's Mix split: the toggle (it reserves "Mix on"'s width) and the chevron that opens the Mix menu.</summary>
        sealed class MixSplitButton(TableHost host) : Component
        {
            public override Element Render()
            {
                var h = host;
                var overlay = UseContext(Overlay.Service);
                var anchor = UseRef<NodeHandle>(default);
                var handle = UseRef<OverlayHandle?>(null);
                bool on = h.P.MixLit?.Invoke() ?? false;
                // #48 M8: a Free account's Mix button (toggle and chevron) opens the Premium upsell, never the menu or a write.
                void Toggle() { if (MixMenu.Upsell) Menu(); else h._latest.Profile.MixToggle?.Invoke(); }
                void Menu()
                {
                    if (MixMenu.Upsell) ToggleOverlay(overlay, anchor, handle, () => MixUpsell.Card(() => handle.Value?.Close()), UpsellPopup);
                    else ToggleOverlay(overlay, anchor, handle,
                        () => MenuFlyout.Create(h._latest.Profile.MixMenu?.Invoke() ?? [], () => handle.Value?.Close(), size: OverlayFit.MenuSize), MenuPopup);
                }
                var split = UseRef<NodeHandle>(default);
                var kids = new List<Element>(3)
                {
                    ToolTip.Wrap(h.Kit.MixCommand(Loc.Get(Strings.Mix.Label), Loc.Get(Strings.Mix.LabelOn), on, Toggle), Loc.Get(Strings.Mix.Label)),
                };
                if (h.P.MixMenu is not null) kids.Add(ToolTip.Wrap(h.Kit.MixMenuButton(Menu, n => anchor.Value = n) with { Key = "cmd:mix:menu" }, Loc.Get(Strings.Mix.Menu)));
                // The Mix lesson's one-time offer points at the split (a zero box after the keyed children: it moves nothing).
                kids.Add(Hints.Pointer(HintSurfaces.MixBar, () => split.Value));
                return new BoxEl { Key = "cmd:mix:split", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, OnRealized = n => split.Value = n, Children = kids.ToArray() };
            }
        }

        sealed class TableSortButton(TableHost host) : Component
        {
            public override Element Render()
            {
                var h = host;
                var overlay = UseContext(Overlay.Service);
                var anchor = UseRef<NodeHandle>(default);
                var handle = UseRef<OverlayHandle?>(null);
                var current = h._sort.Value;
                bool active = TableRules.SortDiffersFromDefault(current, h.P.DefaultSort);
                void Toggle() => ToggleOverlay(overlay, anchor, handle,
                    () => MenuFlyout.Create(h.SortItems(), () => handle.Value?.Close(), size: OverlayFit.MenuSize), MenuPopup);
                return h.Kit.SortCommand(h.SortLabelFor(current.Column), active, Toggle, n => anchor.Value = n);
            }
        }

        /// <summary>The list bar's "…" props: the commands the bar's fit evicted (a re-pushed prop, never a key: the button keeps its node as the fit moves).</summary>
        sealed record MoreProps(InlineCommand Overflow);

        /// <summary>"…": the evicted commands first (Shuffle · Sort ▸ · Filter…), then what the bar never carries (tuned Classic D3):
        /// Row size ▸, the two column opt-ins and the Select toggle; then a separator and the playlist deposit ("Copy to playlist" on a
        /// playlist/Liked, "Add to playlist" on an album). Never accent-lit (W21). Where the tier gives the page ONE "…" in the bar
        /// (<see cref="global::Wavee.Theming.DetailPageMenu.ListBar"/>), the page menu's items follow after a separator (<see cref="PageMenuRows"/>).</summary>
        sealed class TableMoreButton(TableHost host) : Component
        {
            public override Element Render()
            {
                var h = host;
                InlineCommand overflow = UseProps<MoreProps>().Overflow;
                var overlay = UseContext(Overlay.Service);
                var anchor = UseRef<NodeHandle>(default);
                var handle = UseRef<OverlayHandle?>(null);
                // The filter card has its own handle: the menu's invoke runs BEFORE the menu closes, and the close must not take the card with it.
                var filterHandle = UseRef<OverlayHandle?>(null);
                var post = UsePost();
                // The count rides "…" only while the Filter button is not on the bar (the button wears it otherwise).
                bool filterInMore = (overflow & InlineCommand.Filter) != 0;
                int activeFilters = filterInMore ? h._filters.Value.ActiveCountFor(h._query.Value.Length > 0) : 0;
                // Next tick, so the menu is already gone and the card anchors to "…" alone.
                void OpenFilter() => post(() => h.ToggleFilterCard(overlay, anchor, filterHandle));

                List<MenuFlyoutItem> Items()
                {
                    var items = h.ListMenuItems(overflow, overlay, OpenFilter);
                    if (h.PageMenuNow() == global::Wavee.Theming.DetailPageMenu.ListBar) h.AppendPageMenu(items);
                    return items;
                }

                void Toggle() => ToggleOverlay(overlay, anchor, handle, () => MenuFlyout.Create(Items(), () => handle.Value?.Close(), size: OverlayFit.MenuSize), MenuPopup);
                Element more = h.Kit.IconButton(Icons.More, false, Toggle, n => anchor.Value = n);
                return ToolTip.Wrap(h.Kit.MoreSlot(more, activeFilters), Loc.Get(Strings.Common.More));
            }
        }

        /// <summary>The list options the bar's "…" holds (see <see cref="TableMoreButton"/>), for <paramref name="overflow"/>: the bar's own menu, and the
        /// hero's where the tier gives the page ONE "…" there (<see cref="HeroPageMenu"/>).</summary>
        List<MenuFlyoutItem> ListMenuItems(InlineCommand overflow, IOverlayService? overlay, Action openFilter)
        {
            var h = this;
            bool filterInMore = (overflow & InlineCommand.Filter) != 0;
            void OpenFilter() => openFilter();
            {
                {
                    var cfg = h.Cfg;
                    var items = new List<MenuFlyoutItem>(16);
                    if ((overflow & InlineCommand.Shuffle) != 0)
                        items.Add(new MenuFlyoutItem(Loc.Get(Strings.Detail.Shuffle), Icons.Shuffle, true, h.Shuffle));
                    if ((overflow & InlineCommand.Sort) != 0)
                        items.Add(MenuFlyoutItem.SubMenu(Loc.Get("detail.sort.menu"), h.SortItems(), Icons.Sort));   // key from batch-loc WP-4.5-U2a.json; a literal so the build does not wait on the merge
                    if (filterInMore)
                        items.Add(new MenuFlyoutItem(Loc.Get(Strings.Detail.Filter.MenuItem), Icons.Filter, true, OpenFilter));
                    items.Add(MenuFlyoutItem.SubMenu(Loc.Get(Strings.Detail.Density.RowSize), h.Kit.DensityItems(), Icons.List));
                    if (cfg.ShowTempo)
                    {
                        bool tempoOn = TableColumnsPref.TempoNow();
                        // The column toggles are the Settings dials themselves (one writer), recorded as written from a track list (design 5.4).
                        items.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Detail.TempoColumn), tempoOn,
                            () => SettingsSpec.Dial("appearance.tempoColumn").WriteToggle(!tempoOn, SettingsSurfaces.TrackListMenu)));
                    }
                    // The Notes line is offered by the list itself: only a list whose rows carry notes has the toggle.
                    if (h._latest.Source.HasNotes)
                    {
                        bool notesOn = TableColumnsPref.NotesNow();
                        items.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Detail.NotesLine), notesOn,
                            () => SettingsSpec.Dial("appearance.rowNotes").WriteToggle(!notesOn, SettingsSurfaces.TrackListMenu)));
                    }
                    if (cfg.PlaysColumnOptIn && !h._latest.Source.HasRowPlays)
                    {
                        bool playsOn = TableColumnsPref.PlaysNow();
                        items.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Detail.PlaysColumn), playsOn,
                            () => SettingsSpec.Dial("appearance.playsColumn").WriteToggle(!playsOn, SettingsSurfaces.TrackListMenu)));
                    }
                    if (cfg.Selection != ItemsSelectionMode.None && !h._inlineSelect)
                    {
                        bool selecting = h._multi.Peek();
                        items.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Detail.Select), selecting, () => h.SetMultiSelect(!selecting)));
                    }
                    items.Add(MenuFlyoutItem.Separator);

                    var src = h._latest.Source;
                    var tracks = new Track[src.Count];
                    for (int i = 0; i < tracks.Length; i++) tracks[i] = src.At(i);
                    var ctx = new ActionContext(ActionTarget.ForTracks(tracks), Actions.Services);
                    bool copy = cfg.Kind is DetailKind.Playlist or DetailKind.Liked;
                    items.Add(AddToPlaylistItem(in ctx, overlay) with
                    {
                        Label = Loc.Get(copy ? Strings.Detail.CopyToPlaylist : Strings.Detail.AddToPlaylist),
                    });
                    return items;
                }
            }
        }

        /// <summary>Where the page's "…" lives at the committed window tier (the structure's table record, <see cref="global::Wavee.Theming.DetailTableTier.PageMenu"/>),
        /// for a table that hosts the hero; two "…" (Both) anywhere else. Tracked.</summary>
        internal global::Wavee.Theming.DetailPageMenu PageMenuNow()
            => _args.Value is { Embedded: false } a && (a.Vertical is not null || a.Columns is not null)
                ? ShellPolicy.Tracked.DetailTiers.For(TiersNow()).Table.PageMenu
                : global::Wavee.Theming.DetailPageMenu.Both;

        /// <summary>The page menu's rows after the list options (the bar's ONE "…", Classic Compact): a separator, then the hero's page menu as it would open
        /// there (C-Album-Compact's "More list options" carries both groups).</summary>
        void AppendPageMenu(List<MenuFlyoutItem> items)
        {
            if (_latest.Vertical?.Actions.More?.Invoke() is not { } page || page.Rows.Count == 0) return;
            // The page's own "Add to playlist" says what the list's deposit says (an album's tracks): one row of it, the page's.
            DropSaidBy(items, page.Rows);
            items.Add(MenuFlyoutItem.Separator);
            items.AddRange(page.Rows);
        }

        /// <summary>Drops from <paramref name="list"/> each row whose words a row of <paramref name="page"/> already says (the merged "…" offers a verb once),
        /// and any separator left leading, trailing or doubled.</summary>
        static void DropSaidBy(List<MenuFlyoutItem> list, IReadOnlyList<MenuFlyoutItem> page)
        {
            list.RemoveAll(r => r.Kind != MenuItemKind.Separator && r.Label.Length > 0
                && page.Any(p => p.Kind != MenuItemKind.Separator && string.Equals(p.Label, r.Label, StringComparison.CurrentCultureIgnoreCase)));
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Kind == MenuItemKind.Separator && (i == 0 || i == list.Count - 1 || list[i - 1].Kind == MenuItemKind.Separator)) list.RemoveAt(i);
        }

        /// <summary>The hero's ONE "…" (Zune and WinUI Compact): the page menu's own items, then a separator and the list options the bar's "…" held (the
        /// commands its fit evicts included), so no option is lost when the bar draws none. Opened by the hero; the filter card anchors to the bar's search
        /// slot, the bar's "…" being gone.</summary>
        ContextMenuModel? HeroPageMenu() => MergePageMenu(_latest.Vertical?.Actions.More?.Invoke(), BridgeListItems());

        /// <summary>The list options as the page's ONE "…" lists them (the commands the bar's fit evicted included); published on the frame's bridge.</summary>
        List<MenuFlyoutItem> BridgeListItems() => ListMenuItems(_moreOverflow, _overlay, _openFilterFromHero ??= OpenFilterFromHero);
        Func<List<MenuFlyoutItem>>? _bridgeList;

        /// <summary>The page's ONE "…": its own items, then a separator and the list options (each said once: a list row whose words the page already says
        /// is dropped). Null where neither has anything.</summary>
        internal static ContextMenuModel? MergePageMenu(ContextMenuModel? page, List<MenuFlyoutItem>? list)
        {
            var rows = new List<MenuFlyoutItem>(24);
            if (page is { } p) rows.AddRange(p.Rows);
            if (list is { Count: > 0 })
            {
                DropSaidBy(list, rows);
                if (rows.Count > 0 && list.Count > 0) rows.Add(MenuFlyoutItem.Separator);
                rows.AddRange(list);
            }
            return rows.Count == 0 && page is null ? null : new ContextMenuModel(page?.Primary ?? [], rows, page?.Header);
        }

        /// <summary>The commands the bar's fit evicted at its last render (what the hero's ONE "…" lists as list options).</summary>
        InlineCommand _moreOverflow;
        Action? _openFilterFromHero;
        readonly Ref<NodeHandle> _filterAnchor = new(default);
        readonly Ref<OverlayHandle?> _heroFilterHandle = new(null);

        void OpenFilterFromHero()
        {
            if (_overlay is not { } overlay) return;
            // Next tick (the menu closes first), anchored to the bar's search slot: the bar's own "…" is not drawn at this tier.
            _post?.Invoke(() => ToggleFilterCard(overlay, _filterAnchor, _heroFilterHandle));
        }

        // ══ 6. THE FILTER ═══════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>Which facets this list can EARN (ch 04 §10 #67): a facet that would match nothing reads as a broken
        /// filter. Cached per (membership version, track publication) — the scan is not per render.</summary>
        internal readonly record struct FilterCaps(bool HasVideo, bool HasDateAdded, bool HasMixedOrigin, bool HasUnavailable,
                                                   bool HasLibrary, bool HasTempo);

        FilterCaps _caps;
        uint _capsVersion, _capsPublication;
        bool _capsSeeded;

        /// <summary>What the list shows against what it has, for the filter card's header: the live (filtered, searched) view's length and
        /// the membership total, whether a find or filter narrows it, and whether it lists episodes. Reading it subscribes the caller to the snapshot.</summary>
        (int Shown, int Total, bool Filtered, bool Episodes) VisibleCounts()
        {
            var snap = _snapshot!.Value;
            var src = _latest.Source;
            return (ViewOf(in snap).Length, Math.Max(src.Total, src.Count), snap.Query.Length > 0 || snap.Filters.ActiveCountFor(snap.Query.Length > 0) > 0,
                    Cfg.Content == DetailContent.Episodes);
        }

        FilterCaps CapsNow()
        {
            _ = _args.Value;   // new args can bring a new source: a caller's memo re-runs on them
            var src = _latest.Source;
            src.Subscribe();
            uint version = src.Version, publication = Entities.Current.Tracks.Changed.Value;
            if (_capsSeeded && version == _capsVersion && publication == _capsPublication) return _caps;
            bool local = false, streamed = false, unavailable = false, tempo = false;
            for (int i = 0, n = src.Count; i < n; i++)
            {
                var t = src.At(i);
                if (t.IsLocal) local = true; else streamed = true;
                // Deliberately broader than the filter it gates (no verdict counts): over-offering is inert.
                if (!t.IsPlayable || !t.Knows(TrackFields.Availability)) unavailable = true;
                if (t.Tempo > 0) tempo = true;
                if (local && streamed && unavailable && tempo) break;
            }
            _caps = new FilterCaps(src.HasVideo, src.HasDateAdded, local && streamed, unavailable, User.Me.IsValid, tempo);
            _capsSeeded = true; _capsVersion = version; _capsPublication = publication;
            return _caps;
        }

        // ══ 6a. THE UNAVAILABLE-SONGS BAR (boards C-Unavailable / C-Unavailable-Compact, contract 1.22) ════════════════════════════════

        /// <summary>Does this table carry the bar's slot? A detail page's track list (the hero arm, or the two-column arm with its list bar) under a
        /// structure that draws one; never a library pane's embedded table nor an episode list.</summary>
        bool HasUnavailableBar => _listStyle?.Chrome.UnavailableBar is not null && !_latest.Embedded && Cfg.Content == DetailContent.Tracks
                                  && (VerticalArm || _latest.ShowToolbar);

        /// <summary>The band the bar takes in the hero arm's pinned chrome while it is on (0 while off): the rows' clip inset adds it. Reading it
        /// subscribes the caller to the bar's on / off edge and to the structure's tier read, never to the tally.</summary>
        float UnavailableBarExtent()
        {
            if (!HasUnavailableBar || !_unavailableShown.Value) return 0f;
            var chrome = _listStyle!.Chrome;
            var extent = _unavailableSecondary.Value ? chrome.UnavailableBarExtentWithSecondary ?? chrome.UnavailableBarExtent : chrome.UnavailableBarExtent;
            return MathF.Max(0f, extent?.Invoke(TiersNow()) ?? 0f);
        }

        /// <summary>The rows <see cref="FilterFlags.PlayableOnly"/> would hide, by why (<see cref="FilterModel.HiddenByPlayable"/>: the filter's own
        /// rule), over the whole membership. Cached per (membership version, track publication) like <see cref="CapsNow"/>; reading it subscribes
        /// the caller to both and to the args (the bar reads it through a memo).</summary>
        UnavailableTally UnavailableNow()
        {
            var src = _latest.Source;
            src.Subscribe();
            uint version = src.Version, publication = Entities.Current.Tracks.Changed.Value;
            if (_tallySeeded && version == _tallyVersion && publication == _tallyPublication) return _tally;
            long now = Store.ToUnix(Entities.Now);
            var tally = default(UnavailableTally);
            for (int i = 0, n = src.Count; i < n; i++)
            {
                var t = src.At(i);
                if (!t.IsValid) continue;
                bool unplayable = t.Unplayable(), notYetOut = t.NotYetOut(now);
                if (!FilterModel.HiddenByPlayable(notYetOut, unplayable)) continue;
                // An indexed local file says its own reason (missing, a format, its drive away): one index probe per such row, per publication.
                var cause = unplayable && t.IsLocal ? LocalFilesList.CauseOf(t) : LocalFilesList.Cause.None;
                tally = cause != LocalFilesList.Cause.None ? tally.WithLocal(cause) : tally.With(notYetOut, unplayable, t.IsLocalItem,
                        unplayable ? t.UnplayableReason() : UnavailableWhy.None);
            }
            _tally = tally with { Members = src.Count };
            _tallySeeded = true; _tallyVersion = version; _tallyPublication = publication;
            return _tally;
        }

        /// <summary>The bar's sentence with its reasons: "2 songs here can’t be played: one isn’t available in your country, one isn’t out yet." (board
        /// C-Unavailable), or one shared reason ("…: they aren’t out yet.").</summary>
        static string UnavailableExplained(in UnavailableTally tally)
        {
            // One reason: its "all" form ("…: they’re local files."); several: each counted, in this order. Indexed local files (the Local Files list)
            // say their own reasons: every one missing is the missing songs' sentence (#240 S6), else "can’t be played here: one is missing, …".
            if (LocalFilesList.BarWords(in tally) is { } local) return local.Explained;
            int localKinds = (tally.Missing > 0 ? 1 : 0) + (tally.Format > 0 ? 1 : 0) + (tally.Offline > 0 ? 1 : 0);
            int kinds = (tally.NotAvailable > 0 ? 1 : 0) + (tally.NotYetOut > 0 ? 1 : 0) + (tally.LocalFiles > 0 ? 1 : 0) + (tally.Premium > 0 ? 1 : 0)
                + (tally.Gone > 0 ? 1 : 0) + localKinds;
            string reasons;
            if (localKinds > 0)
            {
                var parts = new List<string>(6);
                if (tally.NotAvailable > 0) parts.Add(Strings.Detail.Filter.Unavailable.Region(count: tally.NotAvailable));
                if (tally.Premium > 0) parts.Add(Strings.Detail.Filter.Unavailable.Premium(count: tally.Premium));
                if (tally.Gone > 0) parts.Add(Strings.Detail.Filter.Unavailable.Gone(count: tally.Gone));
                if (tally.NotYetOut > 0) parts.Add(Strings.Detail.Filter.Unavailable.Upcoming(count: tally.NotYetOut));
                if (tally.LocalFiles > 0) parts.Add(Strings.Detail.Filter.Unavailable.Local(count: tally.LocalFiles));
                parts.Add(LocalFilesList.Reasons(in tally));
                reasons = string.Join(", ", parts);
            }
            else if (kinds <= 1)
                reasons = tally.NotAvailable > 0 ? Strings.Detail.Filter.Unavailable.AllRegion(count: tally.NotAvailable)
                        : tally.Premium > 0 ? Strings.Detail.Filter.Unavailable.AllPremium(count: tally.Premium)
                        : tally.Gone > 0 ? Strings.Detail.Filter.Unavailable.AllGone(count: tally.Gone)
                        : tally.LocalFiles > 0 ? Strings.Detail.Filter.Unavailable.AllLocal(count: tally.LocalFiles)
                        : Strings.Detail.Filter.Unavailable.AllUpcoming(count: tally.NotYetOut);
            else
            {
                var parts = new List<string>(5);
                if (tally.NotAvailable > 0) parts.Add(Strings.Detail.Filter.Unavailable.Region(count: tally.NotAvailable));
                if (tally.Premium > 0) parts.Add(Strings.Detail.Filter.Unavailable.Premium(count: tally.Premium));
                if (tally.Gone > 0) parts.Add(Strings.Detail.Filter.Unavailable.Gone(count: tally.Gone));
                if (tally.NotYetOut > 0) parts.Add(Strings.Detail.Filter.Unavailable.Upcoming(count: tally.NotYetOut));
                if (tally.LocalFiles > 0) parts.Add(Strings.Detail.Filter.Unavailable.Local(count: tally.LocalFiles));
                reasons = string.Join(", ", parts);
            }
            return Strings.Detail.Filter.Unavailable.Explained(count: tally.Total, reasons: reasons);
        }

        /// <summary>The bar's slot: the core decides whether it is on (<see cref="FilterModel.OffersHide"/>: rows the filter would hide, the filter
        /// off) and words it; the structure's template draws it and eases its band. Its own component, so a track publication re-renders the
        /// bar only (the tally is read here, never in the host), and the host hears the on / off edge alone (<c>_unavailableShown</c>).</summary>
        /// <summary>What the Tune strip's slot is handed (re-pushed with the chrome, so a tier crossing re-pads it): the host and the rows' gutter.</summary>
        sealed record TuneSlotProps(TableHost Host, float PadX);

        Element TuneSlot(float padX) => Embed.Comp(new TuneSlotProps(this, padX), static () => new TableTuneSlot()) with { Key = "chrome:tune" };

        /// <summary>The two-column arm's cap on the slot (its chrome stands above the list's own viewport): the column less the bar, the header and two
        /// rows, so a strip taller than that (Mix's editor) scrolls in its own viewport while the rows stay in sight. Tracked (the column's height).</summary>
        float TuneSlotCap()
        {
            var shape = _shape!.Peek();
            float rest = Detail.VerticalLayout.ToolbarRowHeight + Detail.VerticalLayout.ChromeExtent(0f, TableRules.HeaderHeightFor(shape.Set)) + 2f * shape.RowH;
            return MathF.Max(3f * shape.RowH, _colH.Value - rest);
        }

        /// <summary>Show <paramref name="node"/> (a part of the slot's strip) when the page has scrolled past it: its top above the hero list's pin line
        /// (the slot opened from a seam further down). A glide that lands its top on that line; nothing otherwise (below the fold the user scrolls on,
        /// and a glide toward a place the growing slot has not made yet would land at once). The hero arm's slot
        /// scrolls with the page; the two-column arm's scrolls in its own viewport (the nearest scroller either way).</summary>
        internal void RevealInSlot(NodeHandle node)
        {
            if (Context.Scene is not { } scene || node.IsNull || !scene.IsLive(node)) return;
            var vp = scene.Parent(node);
            while (!vp.IsNull && !scene.HasScroll(vp)) vp = scene.Parent(vp);
            if (vp.IsNull || scene.ScrollHandleFor(vp) is not { } handle) return;
            ref var sc = ref scene.ScrollRef(vp);
            if (sc.ContentNode.IsNull || !scene.IsLive(sc.ContentNode)) return;
            double top = sc.WindowOrigin + scene.AbsoluteLayoutRect(node).Y - scene.AbsoluteLayoutRect(sc.ContentNode).Y;
            double band = VerticalArm ? Reactive.Untrack<float>(StickLine) : 0f;
            double offset = handle.Offset.Peek();
            if (top >= offset + band) return;
            scene.BringIntoView(vp, node, 0f, ScrollMove.Glide, band);
        }

        /// <summary>The Tune strip's slot (contract 1.120): the structure's strip while Tune is open, nothing while it is shut, its height revealing as THE
        /// disclosure mode (<see cref="SlotReveal"/>: layout lands once, the presented height reveals in lockstep with the rows under it, so a strip that
        /// reveals inside it, Mix's editor, composes with it instead of fighting a Reflow tween), so the strip opening or shutting slides the rows. The strip keeps the rows' gutter,
        /// with the bar's air over it and the header's under it. Its own component: the strip's reads (open, applying, the mix's tuning) re-render this slot,
        /// never the chrome.
        /// <para>#48: a strip can be far taller than the bar (Mix's transition editor). The hero list's slot scrolls with the page under the pinned header
        /// (ChromeItem), the two-column arm's pins with its bar up to <see cref="TuneSlotCap"/> and scrolls inside. Opening while the page is scrolled
        /// past its place glides it in (<see cref="RevealInSlot"/>: the part a strip names in <see cref="BarSlot"/>, else the slot's top).</para></summary>
        sealed class TableTuneSlot : Component
        {
            readonly BarSlot _slot = new();
            NodeHandle _node;
            Action<NodeHandle>? _capture;
            bool _wasOpen;

            public override Element Render()
            {
                var p = UseProps<TuneSlotProps>();
                var host = p.Host;
                _slot.Reveal ??= host.RevealInSlot;
                _capture ??= n => _node = n;
                Element? strip = host.P.TuneStrip?.Invoke();
                bool open = strip is not null;
                UseEffect(() =>
                {
                    // The open edge: show the part the strip named (Mix's editor), else the slot's top.
                    if (open && !_wasOpen) host.RevealInSlot(_slot.Focus.IsNull ? _node : _slot.Focus);
                    _wasOpen = open;
                    _slot.Focus = default;
                }, FluentGpu.Hooks.DepKey.From(open ? 1 : 0));
                if (strip is not null) strip = Ctx.Provide(SlotContext, _slot, strip);
                if (strip is not null && !host.VerticalArm)
                    strip = new ScrollEl { ContentSized = true, MaxHeight = host.TuneSlotCap(), AutoEdgeFade = true, Content = strip };
                return new BoxEl
                {
                    Key = "chrome:tune-slot", Direction = 1, MinWidth = 0f, ClipToBounds = true, Layout = host.SlotReveal, OnRealized = _capture,
                    // The air rides inside what reveals (padding cannot ease: on the slot itself it landed with the first frame).
                    Children = strip is null ? []
                        : [new BoxEl { Direction = 1, MinWidth = 0f, Padding = new Edges4(p.PadX, Spacing.XS, p.PadX, Spacing.S), Children = [strip] }],
                };
            }
        }

        sealed class TableUnavailableBar(TableHost host) : Component
        {
            Func<UnavailableTally>? _tally;
            IOverlayService? _overlay;
            Action? _review;

            public override Element Render()
            {
                var h = host;
                _overlay = UseContext(Overlay.Service);
                // Through a memo: the tally reads every track publication, and a render that read it directly re-ran (and re-worded the bar)
                // on each one; the memo re-renders it only when the tally itself moves.
                var tally = UseComputed(_tally ??= h.UnavailableNow).Value;
                var filters = h._filters.Value;
                var template = h._listStyle?.Chrome.UnavailableBar;
                // Closed with its ✕ on this list: gone until the app restarts (Track.UnavailableBar.cs). The read subscribes the closes.
                bool dismissed = UnavailableBarDismissals.Has(h._contextText);
                bool shown = template is not null && !dismissed && FilterModel.OffersHide(in tally, in filters);
                UseLayoutEffect(() => h._unavailableShown.Value = shown, DepKey.From(shown));
                // The second verb: a playlist's local files that are not in the music folders open Settings at the folders (#240 D5); an indexed
                // list's missing songs open their review. A list has one or the other: playlist items are never indexed files. Any other list
                // offers "Show them" while it would narrow the rows (some song plays): the rows narrow to the songs the bar counts (the filter's
                // UnplayableOnly), and the same button, then "Show all songs", puts every row back.
                bool addFolder = tally.LocalFiles > 0, review = !addFolder && tally.Missing > 0;
                bool showing = filters.UnplayableOnly, show = showing || (!addFolder && !review && tally.Total < tally.Members);
                bool secondary = addFolder || review || show;
                UseLayoutEffect(() => h._unavailableSecondary.Value = secondary, DepKey.From(secondary));
                if (template is null) return new BoxEl();
                bool vertical = h.HeroFormLive;
                float insetX = vertical ? RowMetrics.PadXFor(h.ShapeValue.Set.Tier) : RowMetrics.RowInset;
                int count = Math.Max(1, tally.Total);
                // Indexed local files word their own short form ("3 songs are missing", "2 songs can’t be played here."), and while any is missing the
                // bar is the missing songs' banner too: Review beside Hide them (#240 S6, one home for the message).
                var local = LocalFilesList.BarWords(in tally);
                return template(new TrackUnavailableBarArgs
                {
                    Shown = shown,
                    Summary = local?.Summary ?? Strings.Detail.Filter.Unavailable.Summary(count: count),
                    Explained = tally.Total > 0 ? UnavailableExplained(in tally) : Strings.Detail.Filter.Unavailable.Summary(count: count),
                    ActionLabel = Strings.Detail.Filter.Unavailable.Hide(count: count),
                    Hide = h._hideUnavailable,
                    SecondaryLabel = showing ? Loc.Get(Strings.Detail.Filter.Unavailable.ShowAll)
                        : addFolder ? Loc.Get(Strings.Detail.Filter.Unavailable.AddMusicFolder) : review ? LocalFilesList.ReviewLabel
                        : show ? Strings.Detail.Filter.Unavailable.Show(count: count) : "",
                    Secondary = showing ? h._showUnavailable
                        : addFolder ? LibraryActivity.OpenSettings : review ? _review ??= () => LocalFilesList.OpenReview(_overlay)
                        : show ? h._showUnavailable : null,
                    // The list's context at CLICK time (the host is reused across pages). Closing the bar while it shows only those songs puts
                    // every row back first: the bar is the way back.
                    Dismiss = h._contextText.Length > 0 ? h._dismissUnavailable ??= () =>
                    {
                        if (h._filters.Peek().UnplayableOnly) h.SetFilters(h._filters.Peek().WithPlayable(FilterFlags.None));
                        UnavailableBarDismissals.Add(h._contextText);
                    } : null,
                    DismissLabel = Loc.Get(Strings.Detail.Filter.Unavailable.Dismiss),
                    InsetX = insetX,
                    Tiers = h.TiersNow(),
                });
            }
        }

        static PopupOptions FilterPopup => new(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup)
        { ConstrainToRootBounds = true };

        /// <summary>The Filter command's props: <paramref name="Labelled"/> = the button wears its word (else the funnel alone).</summary>
        sealed record FilterCommandProps(bool Labelled);

        /// <summary>The Filter affordance: on the command bar (<paramref name="command"/>) the labelled-or-icon Filter command (the kit's <c>FilterCommand</c>);
        /// otherwise the funnel (32×32, accent plate + corner count badge while any facet is on), or — in the context band —
        /// the plateless word whose accent ink stands in for plate and badge. Same flyout every way.</summary>
        sealed class TableFilterButton(TableHost host, bool textMode, bool command = false) : Component
        {
            public override Element Render()
            {
                var h = host;
                var overlay = UseContext(Overlay.Service);
                var anchor = UseRef<NodeHandle>(default);
                var handle = UseRef<OverlayHandle?>(null);
                var props = UsePropsOrDefault<FilterCommandProps>();
                int activeCount = h._filters.Value.ActiveCountFor(h._query.Value.Length > 0);
                bool active = activeCount > 0;
                void Toggle() => h.ToggleFilterCard(overlay, anchor, handle);

                if (command)
                {
                    bool labelled = props?.Labelled ?? true;
                    Element button = h.Kit.FilterCommand(activeCount, labelled, Loc.Get(Strings.Detail.Filter.Short), Toggle, n => anchor.Value = n);
                    return ToolTip.Wrap(button, Loc.Get(Strings.Detail.Filter.Title));
                }

                if (textMode)
                    return ToolTip.Wrap(Controls.TextAction(Loc.Get(Strings.Detail.Filter.Short), Toggle, toggledOn: active)
                        with { OnRealized = n => anchor.Value = n }, Loc.Get(Strings.Detail.Filter.Title));

                return ToolTip.Wrap(h.Kit.FilterFunnel(activeCount, Toggle, n => anchor.Value = n), Loc.Get(Strings.Detail.Filter.Title));
            }
        }

        /// <summary>The immediate-apply filter card ("Flyout B"): the core decides WHICH facets and switches this list can earn, their
        /// values and what each commit writes; the structure's <c>FilterCard</c> template draws the card (a header with what the list
        /// shows against what it has and "Reset", one row per facet with a combo, the status switches).</summary>
        sealed class TableFilterFlyout : Component
        {
            readonly TableHost _h;
            readonly Signal<int> _scope, _explicit, _video, _duration, _added, _tempo, _origin;
            readonly Signal<bool> _liked, _playable;

            public TableFilterFlyout(TableHost host)
            {
                _h = host;
                var f = host._filters.Peek();
                _scope = new((int)f.SearchScope);
                _explicit = new((int)f.ExplicitMode);
                _video = new((int)f.VideoMode);
                _liked = new(f.LikedOnly);
                _playable = new(f.PlayableOnly);
                _duration = new((int)f.Duration);
                _added = new(AddedIndex(f));
                _tempo = new((int)f.Tempo);
                _origin = new((int)f.Origin);
            }

            /// <summary>The Date added combo's index: the preset, or -1 (the "Custom range" placeholder) while the rail's explicit window is set.</summary>
            static int AddedIndex(FilterState f) => f.AddedAfterMs != 0L || f.AddedBeforeMs != 0L ? -1 : (int)f.Added;

            /// <summary>Write every local signal from <paramref name="f"/>. A signal write fires no onChange (ComboBox and ToggleSwitch call it
            /// only on a user commit), so syncing from an external filter write (a view load, the rail) cannot loop back into the filters.</summary>
            void Sync(FilterState f)
            {
                _scope.Value = (int)f.SearchScope; _explicit.Value = (int)f.ExplicitMode; _video.Value = (int)f.VideoMode;
                _liked.Value = f.LikedOnly; _playable.Value = f.PlayableOnly; _duration.Value = (int)f.Duration;
                _added.Value = AddedIndex(f); _tempo.Value = (int)f.Tempo; _origin.Value = (int)f.Origin;
            }

            /// <summary>What the card cannot show a row for, named in the header so the badge's number can be explained.</summary>
            static string? HiddenFacets(FilterState f)
            {
                var names = new List<string>(5);
                if (!string.IsNullOrEmpty(f.Tag)) names.Add(Loc.Get(Strings.Detail.Filter.FacetGenre));
                if (f.ArtistSlot != 0) names.Add(Loc.Get(Strings.Detail.Filter.FacetArtist));
                if (f.Camelot != 0) names.Add(Loc.Get(Strings.Detail.Filter.FacetKey));
                if (f.ReleaseYearMin != 0 || f.ReleaseYearMax != 0) names.Add(Loc.Get(Strings.Detail.Filter.FacetYear));
                if (f.AddedAfterMs != 0L || f.AddedBeforeMs != 0L) names.Add(Loc.Get(Strings.Detail.Filter.FacetDates));
                return names.Count == 0 ? null : string.Join(", ", names);
            }

            void Set(FilterState next) => _h.SetFilters(next);
            FilterState Current => _h._filters.Peek();

            public override Element Render()
            {
                var current = _h._filters.Value;
                var caps = _h.CapsNow();
                var (shown, total, filtered, episodes) = _h.VisibleCounts();
                // External writes (a view load, the rail) while the card is open: the local signals follow the filters, never the reverse.
                UseEffect(() => Sync(_h._filters.Value));
                string status = total <= 0 ? ""
                    : !filtered
                        ? (episodes ? Strings.Detail.Filter.AllEpisodes(total) : Strings.Detail.Filter.AllSongs(total))
                        : (episodes ? Strings.Detail.EpisodeCountOf(shown.ToString("N0", CultureInfo.CurrentCulture), total)
                                    : Strings.Detail.SongCountOf(shown.ToString("N0", CultureInfo.CurrentCulture), total));
                if (HiddenFacets(current) is { } hidden && total > 0) status = Strings.Detail.MetaLine(status, hidden);

                void ClearAll()
                {
                    _scope.Value = 0; _explicit.Value = 0; _video.Value = 0; _liked.Value = false; _playable.Value = false;
                    _duration.Value = 0; _added.Value = 0; _tempo.Value = 0; _origin.Value = 0;
                    Set(FilterState.Default);
                }

                // One facet: the signal, its words and what a commit writes; `On` (off its default) is read here so this component
                // subscribes to the signal exactly as the inline rows did.
                TrackFilterFacet Pick(string key, string label, Signal<int> signal, string[] options, Action<int> changed, string placeholder = "", bool? tinted = null)
                    => new(key, label, signal, options, changed, placeholder, tinted ?? signal.Value != 0);

                TrackFilterToggle Switch(string key, string label, Signal<bool> signal, FilterFlags flag)
                    => new(key, label, signal, on =>
                    {
                        var f = Current;
                        // The playable switch takes the bar's "Show them" lens down with it: both on would hide every row.
                        Set(flag == FilterFlags.PlayableOnly ? f.WithPlayable(on ? flag : FilterFlags.None)
                            : f with { Flags = on ? f.Flags | flag : f.Flags & ~flag });
                    }, signal.Value);

                var rows = new List<TrackFilterFacet>(7);
                if (caps.HasDateAdded || current.Added != AddedRange.Any || current.AddedAfterMs != 0L || current.AddedBeforeMs != 0L)
                    rows.Add(Pick("filter:added", Loc.Get(Strings.Detail.Filter.DateAdded), _added,
                        [Loc.Get(Strings.Detail.Filter.AnyTime), Loc.Get(Strings.Detail.Filter.LastSevenDays), Loc.Get(Strings.Detail.Filter.LastThirtyDays),
                         Loc.Get(Strings.Detail.Filter.LastSixMonths), Loc.Get(Strings.Detail.Filter.LastYear)],
                        // WithAddedRange, never a bare `with`: a preset must retire the rail's explicit window.
                        v => Set(Current.WithAddedRange((AddedRange)v)),
                        // The rail's explicit window seeds the combo with -1: no preset names it, and "Any time" (index 0) then differs from the
                        // selection, so choosing it commits and clears the window (ComboBox.Commit ignores the same index).
                        placeholder: Loc.Get(Strings.Detail.Filter.CustomRange)));
                rows.Add(Pick("filter:length", Loc.Get(Strings.Detail.Filter.Length), _duration,
                    [Loc.Get(Strings.Detail.Filter.AnyDuration), Loc.Get(Strings.Detail.Filter.UnderThree),
                     Loc.Get(Strings.Detail.Filter.ThreeToFive), Loc.Get(Strings.Detail.Filter.OverFive)],
                    v => Set(Current with { Duration = (DurationRange)v })));
                if (caps.HasTempo || current.Tempo != TempoBand.Any)
                    rows.Add(Pick("filter:tempo", Loc.Get(Strings.Detail.Filter.Tempo), _tempo,
                        [Loc.Get(Strings.Detail.Filter.AnyTempo), Loc.Get(Strings.Detail.Filter.TempoSlow), Loc.Get(Strings.Detail.Filter.TempoMid),
                         Loc.Get(Strings.Detail.Filter.TempoFast), Loc.Get(Strings.Detail.Filter.TempoVeryFast)],
                        v => Set(Current with { Tempo = (TempoBand)v })));
                rows.Add(Pick("filter:explicit", Loc.Get(Strings.Detail.Filter.Explicit), _explicit,
                    [Loc.Get(Strings.Detail.Filter.Show), Loc.Get(Strings.Detail.Filter.Hide), Loc.Get(Strings.Detail.Filter.OnlyExplicit)],
                    v => Set(Current with { ExplicitMode = (TraitMode)v })));
                rows.Add(Pick("filter:video", Loc.Get(Strings.Detail.Filter.Video), _video,
                    [Loc.Get(Strings.Detail.Filter.Show), Loc.Get(Strings.Detail.Filter.Hide), Loc.Get(Strings.Detail.Filter.OnlyVideo)],
                    v => Set(Current with { VideoMode = (TraitMode)v })));
                if (caps.HasMixedOrigin || current.Origin != OriginFilter.Any)
                    rows.Add(Pick("filter:source", Loc.Get(Strings.Detail.Filter.Source), _origin,
                        [Loc.Get(Strings.Detail.Filter.AnySource), Loc.Get(Strings.Detail.Filter.Streamed), Loc.Get(Strings.Detail.Filter.Local)],
                        v => Set(Current with { Origin = (OriginFilter)v })));
                // Search in is the query's scope, not a list facet, but it stays a row so the capability is not lost.
                rows.Add(Pick("filter:scope", Loc.Get(Strings.Detail.Filter.SearchIn), _scope,
                    [Loc.Get(Strings.Detail.Filter.Everything), Loc.Get(Strings.Detail.Filter.TitleOnly),
                     Loc.Get(Strings.Detail.Filter.ArtistOnly), Loc.Get(Strings.Detail.Filter.AlbumOnly)],
                    v => Set(Current with { SearchScope = (SearchScope)v }),
                    tinted: _scope.Value != 0 && _h._query.Value.Length > 0));

                var toggles = new List<TrackFilterToggle>(2);
                if (caps.HasLibrary || current.LikedOnly)
                    toggles.Add(Switch("filter:liked", Loc.Get(Strings.Detail.Filter.OnlyLiked), _liked, FilterFlags.LikedOnly));
                if (caps.HasUnavailable || current.PlayableOnly)
                    toggles.Add(Switch("filter:playable", Loc.Get(Strings.Detail.Filter.HideUnplayable), _playable, FilterFlags.PlayableOnly));

                var template = _h._listStyle?.Chrome.FilterCard;
                if (template is null) return new BoxEl();
                return template(new TrackFilterCardArgs
                {
                    Title = Loc.Get(Strings.Detail.Filter.Short), Status = status,
                    ResetLabel = Loc.Get(Strings.Detail.Filter.Reset), CanReset = !current.IsDefault, Reset = ClearAll,
                    Facets = rows, Toggles = toggles,
                });
            }
        }


        // ══ 7. THE SELECTION BAR ════════════════════════════════════════════════════════════════════════════════════

        /// <summary>The selection mode of the command lane. Count 0 + minCount 0: the bar's props never change, and its
        /// commands read the live selection themselves — so "1 selected" can never sit beside "Play 4 next".</summary>
        Element SelectionSurface(string mode)
            => Kit.Surface(mode, Controls.SelectionBar(0, _selectionCommands, minCount: 0));

        /// <summary>The table's host for the shared lane (<see cref="Track.SelectionLane"/>): the live selection picks the
        /// variant (an episode-capable source may select episode rows, track rows, or both), plus the table's exit and
        /// select-all. An all-track selection (every OTHER table, always) is the plain track lane.</summary>
        Element SelectionCommands(int fit)
        {
            _ = _selection.Version.Value;
            int count = _selectedCount?.Value ?? 0;
            if (count <= 0) { _selectionPrevCount = 0; return new BoxEl(); }
            bool wasVisible = _selectionPrevCount > 0;
            _selectionPrevCount = count;
            var args = LaneArgs(count, wasVisible);
            return Track.SelectionLane(fit, in args);
        }

        SelectionLaneArgs LaneArgs(int count, bool wasVisible)
        {
            var kind = SelectionLaneKind.Tracks;
            if (_latest.Source.HasEpisodes)
            {
                var (anyTrack, anyEpisode) = SelectedKindMix();
                if (anyEpisode && !anyTrack) kind = SelectionLaneKind.Episodes;
                else if (anyEpisode) kind = SelectionLaneKind.Mixed;
            }
            return new SelectionLaneArgs(kind, count, _laneTracks, _laneEpisodes, _laneHost, _exitSelection, _selectAllTracks, wasVisible);
        }

        /// <summary>Publish (or withdraw) the docked bar's model: an auto-tracked effect over the selection, so the verbs name it as it stands.</summary>
        void PublishSelectionDock()
        {
            var host = _dockHost;
            if (host is null) return;
            _ = _selection.Version.Value;
            int count = _selectedCount?.Value ?? 0;
            bool show = _selectionVisible?.Value == true && count > 0;
            if (!show)
            {
                WithdrawSelectionDock();
                return;
            }
            var props = Track.SelectionDock(LaneArgs(count, wasVisible: _dockPublished is not null), _rowItems?.Count.Value ?? 0);
            _dockPublished = props;
            host.Model.Value = props;
        }

        /// <summary>Take this table's model off the host (only if it is still the one showing: another page's table may have published since).</summary>
        void WithdrawSelectionDock()
        {
            if (_dockPublished is null) return;
            if (_dockHost is { } host && ReferenceEquals(host.Model.Peek(), _dockPublished)) host.Model.Value = null;
            _dockPublished = null;
        }

        /// <summary>The kit of a host mounted where no registry provides <c>StyleKeys.TrackTable</c>: every command draws an empty box.</summary>
        sealed class NoChromeKit : ITrackCommandKit
        {
            public static readonly NoChromeKit Instance = new();

            public Element Surface(string mode, Element content) => content;
            public float CommandEdge => 32f;
            public Element Command(string key, Element command, Action<float> onWidth) => new BoxEl { Key = key };
            public Element Bar(Element[] left, Element[] view, Element search, Element[] tail, Element? middle) => new BoxEl();
            public Element PageLead(EntityUri subject, Func<ColorF> accent, Action play, string shuffleLabel, Action shuffle) => new BoxEl();
            public Element PlayNext(string label, Action onPlay, IReadOnlyList<MenuFlyoutItem> items) => new BoxEl();
            public Element Labeled(string glyph, string label, bool active, Action onClick, Action<NodeHandle>? onRealized, Element? trailing) => new BoxEl();
            public Element IconButton(string glyph, bool active, Action onClick, Action<NodeHandle>? onRealized) => new BoxEl();
            public Element Chevron() => new BoxEl();
            public Element FilterCommand(int count, bool labelled, string label, Action onClick, Action<NodeHandle> onRealized) => new BoxEl();
            public Element FilterFunnel(int count, Action onClick, Action<NodeHandle> onRealized) => new BoxEl();
            public Element MoreSlot(Element more, int filterCount) => more;
            public IReadOnlyList<MenuFlyoutItem> DensityItems() => [];
        }

        void SelectAllTracks()
        {
            int n = _rowItems?.Count.Peek() ?? 0;
            if (n <= 0) return;
            int start = TrackStart;
            _selection.DeselectAll();
            _selection.SelectRange(start, start + n - 1);
        }

    }

    // ══ 6. THE EMBEDDED ARM: THE LANE SET (library rework §5.5, wave L1) ════════════════════════════════════════════
    //
    // What a pane that has no table YET shimmers with: the lane set the embedded album table converges to and its width tracks. The real header is a
    // component on TableHost (it reads the live sort, the check lane and the measured tier), so a surface with no host cannot mount it — hence the
    // pane's own header shim (Classic's `ClassicLibraryAlbumPane.TableHeaderShim`, T10c1), built from the same GridEl over the same TrackSize[] with
    // the same gap, header height and hairline, so the crossing from the shim to the real header is a cross-fade and never a reflow.
    //
    // WHY NO MEASURED SHAPE: the live shape is a memo over the MEASURED tier, the relief ladder and the appearance prefs (TableHost.ComputeShape) —
    // none of which exists before the table mounts. At `ShowPlays = false` the album arm's lanes are the SAME at every tier 0-3: Album / By / Date /
    // Plays / Tempo / Expand are all off for an album source (Detail.Config.Album carries ShowArtThumb false, so Thumb is off too, and a profile with
    // no Drawer seam has no Expand lane), Heart folds only at tier ≥ 5 — a pane under 300 DIP, which the library's master-detail never gives the album
    // column — and a compilation's Classic Artist lane only at tier 4. What DOES vary is the ROW STYLE (tuned Classic X2): a Classic row is its own
    // skin with its own lane identity (a compilation's Artist lane), so the set is a function of the style and the album's per-track artist, derived
    // from the same rule the table applies (`TableRules.IdentityColumns`) rather than spelled out lane by lane.

    /// <summary>The tier the embedded pane converges to: the 720-859 rung the ~784-DIP album column lands on (W1). Tiers
    /// 0-3 share <see cref="RowMetrics.PadXFor"/> and <see cref="RowMetrics.ColGapFor"/>, so the shim's geometry is
    /// identical across all of them; the number only has to be one of them.</summary>
    public const int EmbeddedTier = 1;

    /// <summary>The embedded album table's lanes at <c>ShowPlays = false</c> for a row style: <c># · ♥ · Title* · ⏱ · …</c>, plus the Artist
    /// lane a Classic row gives an album whose tracks name their artists (a compilation). The ONE set the pane's shimmer, its header shim and
    /// its width tracks all read (library rework §5.5); the host hands the pane the set its table will lay out.
    /// <para>A video is the film glyph after the title, never a lane (<c>TableRules.TrailingColumns</c>), so the shim
    /// needs nothing the rows will carry and the real header lands on exactly the shim's geometry.</para></summary>
    public static ColumnSet EmbeddedColumns(bool classic, bool showTrackArtist) => EmbeddedColumns(classic, showTrackArtist, EmbeddedForm());

    /// <summary><see cref="EmbeddedColumns(bool, bool)"/> for the embedded table's <paramref name="form"/> (<see cref="EmbeddedForm"/>): the lanes
    /// <c>TableHost.SetFor</c> lays out for an album at <see cref="EmbeddedTier"/>, so the shim and the rows agree. A Modern row under a
    /// structure whose rows stand the heart and the "…" in the time lane (<see cref="Theming.DetailTableTier.HoverActions"/>) has neither lane.</summary>
    public static ColumnSet EmbeddedColumns(bool classic, bool showTrackArtist, global::Wavee.Theming.DetailTableTier form)
    {
        bool hover = form.HoverActions && !classic;
        return new(
            Album: false, By: false, Date: false, Plays: false, Heart: !hover, Thumb: false,
            Actions: !hover, Tier: EmbeddedTier,
            Artist: TableRules.IdentityColumns(classic, showArtThumb: false, artworkHidden: false, showTrackArtist, EmbeddedTier).Artist,
            Classic: classic, HoverActions: hover, DurationWidth: form.DurationWidth);
    }

    /// <summary>The embedded table's form (a library pane): every lane and the density's rows (the core's Standard record), with the structure's own
    /// time lane where its Standard rows stand the heart and the "…" in it on hover (Zune, Z-Library-Albums: # · title · time, the time at the pane's
    /// right edge; the pane laid a heart lane and an empty "…" lane out after the time, which ended 64 short, audit B8). A tracked read of the policy.</summary>
    public static global::Wavee.Theming.DetailTableTier EmbeddedForm()
    {
        var own = ShellPolicy.Tracked.DetailTiers.Standard.Table;
        return own.HoverActions
            ? global::Wavee.Theming.DetailTableTier.Standard with { HoverActions = true, DurationWidth = own.DurationWidth }
            : global::Wavee.Theming.DetailTableTier.Standard;
    }

    /// <summary>The width tracks for an <see cref="EmbeddedColumns"/> set — the SAME cached instance the real rows would get
    /// (<see cref="TracksFor"/>), so the shimmer rows and the header shim share the array the table itself hands out. Art is irrelevant
    /// (the set carries no Thumb lane) but it is part of the cache key, so this passes the ladder's own default rung.</summary>
    public static TrackSize[] EmbeddedTracks(in ColumnSet set) => TracksFor(in set, RowMetrics.ThumbSize);
}
