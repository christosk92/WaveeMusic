// ── Entities/Artist.Page.cs ────────────────────────────────────────────────────────────────────────────────────────
// The artist PAGE's CORE HOST (0.2.9 Features/Detail/ArtistPage.cs, ArtistCompactBar.cs): owner N's one install method, the route's mount point, and the
// host component — demand on mount, readiness, the Retry state, the watched chrome accent, the section plan and the pivot's membership, the page-owned
// section-anchor registry and its scroll spy, the shell tint, and the Play / Shuffle / Radio decisions. The PICTURE is the structure's since T10b1: the host
// builds an `ArtistPageProps` and mounts `ViewKeys.ArtistPage`; Classic draws the scroll column and its skeleton region, the hero, the context band, the
// Top-tracks band, the shelves, the biography band, the banners and the pick card (`Themes\Classic\Structure\Views\Pages\ClassicArtist*.cs`).
//
// Role: CORE HOST
// Owner: N (stream N-A)
// Wave: 5
// Spec: ch 08 §1-§7, §9, §10
//
// ── HOW DATA REACHES THE PAGE (ch 08 §1.2, §7) ───────────────────────────────────────────────────────────────────────
//
// The shell mounts ONE PageHost per keep-alive slot, keyed by route, so there is no route signal inside the page. Render
// subscribes to the artist table, the two sparse side tables and every artist edge; a publish re-renders the page, and
// every child gates itself on DATA (the shelves compare their item records by value, the chart and the facets are
// components with their own gates), so a re-render rebuilds records, not cards. The page demands its whole model from
// effects: `Entities.Ensure(a, ArtistFields.All)`, the chart and concert edges while Unknown, the discography facets
// (N-B), and — re-run as each list lands — the rows those lists point at.
//
// ── THE TWO 0.2.9 INCONSISTENCIES (ch 08 §9) ─────────────────────────────────────────────────────────────────────────
//
//  1. ONE ArtistHeroMetrics per render feeds the hero, the band gutter, the magazine gutter and the wash.
//  2. The chrome accent is a WATCHED value: an auto-tracked effect reads `Palette.Watch(url)` and writes `_accent`; the
//     chart, the pivot, the pre-save buttons and the page read that signal, so a grading landing after the page settles
//     re-tints the Play capsule and the section rules at once instead of on the next unrelated render.
//
// ── THE BAND (ch 08 §9 #11) ──────────────────────────────────────────────────────────────────────────────────────────
//
// The band is `ClassicDetailBand` (`Band` / `BandTitle` / `BandHairline` / `Pivot`) + `Detail.BandLayout` — written once, by M, for both
// consumers; the artist ARM (title · pivot · Play + Follow words) is Classic's. What this file owns is the SECTION
// ANCHORS: a fixed array of node handles filled from `OnRealized` (the host hands each pivot destination's callback in
// its `ArtistSectionSlot`) and RESET FROM RENDER (never an effect: `OnRealized` fires during the reconcile of the view's
// render, an effect after present — ch 08 §9 #6). The spy is an auto-tracked effect over the page's scroll signals that
// resolves `Detail.BandLayout.ActiveSection` into the pivot's `active` signal, so a scroll step re-renders the pivot only
// when the answer changes.
//
// ── ROW 2 AND THE BLEED (P5 Z6a2, contract 1.26) ─────────────────────────────────────────────────────────────────────
//
// A band-style structure (Zune) draws the pivot, the page's actions and the artist's photograph as the FRAME's row 2 and backdrop, so the host
// also publishes them through the page's `PageChromeSink`: one `PageView` per pivot destination (the spy's answer current, `Go` the section click),
// play · shuffle · follow as the page's actions, and the hero image (the LATCHED art identity) as `Backdrop.Bleed`. Rebuilt only when the pivot, the
// lit tab, the follow state, the photograph or the name changed, and published from effects (a publication is a signal write). Classic draws its own
// band and reads none of it.
//
// The host reads no token and builds no element (WVTH008): the few token reads its decisions need (the accent ladder's
// default, the theme epoch, the decode scale, reduced motion) are the static helpers at the end of this file.

using System.Globalization;
using System.Runtime.InteropServices;
using FluentGpu.Scroll.Effects;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee;

public readonly partial struct Artist
{
    // ══ 1. THE INSTALL METHOD AND THE MOUNT POINT ═════════════════════════════════════════════════════════════════════

    /// <summary>Owner N's ONE install method (WP-5.N contract §7): the artist page, the discography page (N-B) and the
    /// three concert kinds (N-C). Called once by the composition root.</summary>
    public static void InstallPages()
    {
        Shell.SetPage(Shell.RouteKind.Artist, Page);
        Shell.SetPage(Shell.RouteKind.Discography, DiscographyPage);
        Concert.InstallPages();
    }

    /// <summary>The artist route's page, keyed by the route: artist → artist is a new slot and a fresh page.</summary>
    // MOUNT POINT (stage B contract)
    public static Element Page(in Shell.Route route)
    {
        string routeKey = Shell.NameOf(route);
        return Embed.Comp(new PageProps(route.Subject, routeKey, route.ArtistVisit), static () => new PageHost()) with { Key = "artist:" + routeKey };
    }

    sealed record PageProps(EntityUri Subject, string RouteKey, uint Visit);

    // ══ 1b. OFFLINE: A PAGE THAT IS ONLY PARTLY SAVED (offline plan §6.6) ═══════════════════════════════════════════

    /// <summary>Is the app offline, in the voice the vacancies speak (<see cref="Shell.FrameRules.VoiceNow"/>)? TRACKED: it
    /// reads the published connectivity state, so a render or memo that asks re-runs when the connection comes or goes.</summary>
    public static bool IsOffline()
        => Shell.FrameRules.VoiceNow(Controls.VacancyVoice.Error) == Controls.VacancyVoice.Offline;

    /// <summary>Does this section stand for a list this PC never saved, while offline? Then the section keeps its heading
    /// and its body is the one-line "Not saved on this PC" (<see cref="NotSavedLine"/>), at one row's height, so the page
    /// does not move when the network returns and the list replaces it. Only lists: the pick, the upcoming release, the
    /// tour and the chart line are absent offline as they are for an artist who has none. TRACKED (the relation's
    /// readiness and the connection).</summary>
    public static bool SectionNotSaved(Artist a, ArtistSection section)
    {
        if (!a.IsValid) return false;
        var e = Entities.Current.Edges;
        EdgeTableBase? edge = section switch
        {
            ArtistSection.Albums => e.ArtistAlbums,
            ArtistSection.Singles => e.ArtistSingles,
            ArtistSection.Compilations => e.ArtistCompilations,
            ArtistSection.AppearsOn => e.ArtistAppearsOn,
            ArtistSection.Related => e.ArtistRelated,
            _ => null,
        };
        if (edge is null) return false;
        return edge.Observe(a.Slot) == EdgeState.Failed && edge.Count(a.Slot) == 0 && IsOffline();
    }

    /// <summary>The heading a not-saved section keeps (<see cref="SectionNotSaved"/>): the words its loaded body's header uses.</summary>
    public static string NotSavedTitle(ArtistSection section) => section switch
    {
        ArtistSection.Albums => Loc.Get(Strings.Artist.Albums),
        ArtistSection.Singles => Loc.Get(Strings.Artist.SinglesEps),
        ArtistSection.Compilations => Loc.Get(Strings.Artist.Compilations),
        ArtistSection.AppearsOn => Loc.Get(Strings.Artist.AppearsOn),
        _ => Loc.Get(Strings.Detail.FansAlsoLike),
    };

    /// <summary>The one-line vacancy of a list that is not saved on this PC (offline plan §6.6): the theme's track-meta
    /// role (<c>R.Type.TrackMeta</c>), vertically centred in exactly <paramref name="rowHeight"/>, the height of the one row it stands for.</summary>
    public static Element NotSavedLine(float rowHeight = Design.Size.TrackRowH) => new BoxEl
    {
        Height = rowHeight, Shrink = 0f, MinWidth = 0f, AlignItems = FlexAlign.Center, Key = "not-saved",
        Children = [R.Type.TrackMeta(Loc.Get(Strings.Net.Vacancy.NotSaved)) with
            { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f }],
    };

    // ══ 2. THE PAGE ═══════════════════════════════════════════════════════════════════════════════════════════════════

    [CoreHost]
    sealed partial class PageHost : Component, IPropsHost
    {
        // ── identity ──
        PageProps? _latest;
        readonly Signal<PageProps?> _props = new(null);
        string _visitScrollKey = "";
        bool _accentSeeded;
        Scope? _scope;
        EntityUri _subject;
        Artist _artist;
        /// <summary>This page's identity as the shell material's owner; survives keep-alive park/reactivate.</summary>
        readonly object _tintOwner = new();

        // ── geometry: plain latched FIELDS (idempotent functions of the width — ch 08 §9 traps) ──
        // The page's STRUCTURE width (0 until the first measure: the hero ladder's seed answers until then; RenderContext.UseStructureWidth: the
        // width the page lands at while a docking panel's reflow resizes it, else its laid-out width) and the hero's sub-tier on the structure's
        // ladder (themes plan 3.6, TC6): a crossing found after mount commits on the first frame that is not resized. A slide therefore renders
        // this page once, on its first frame; what follows the slide frame by frame is the views' layout.
        IReadSignal<float>? _heroWidth;
        /// <summary>The structure width's write floor (a smaller one re-renders the page on every frame of a window resize).</summary>
        const float StructureQuantum = 0.5f;
        readonly Signal<int> _layoutEpoch = new(0);
        IReadSignal<int>? _heroTier;
        IReadSignal<Size2>? _viewportSize;
        /// <summary>The facts this page is drawn in (`TierContext.DrawnIn`, set in render): its root's, never the process's last window. The seeds
        /// read them before the first render through the process's.</summary>
        IReadSignal<Theming.ThemeFacts>? _facts;
        readonly Func<float> _heroSeed;
        ArtistHeroMetrics _metrics;
        float _width;
        bool _measured;
        /// <summary>How far under the viewport's top the band reaches (the structure's `ArtistTierPolicy.BandClearance`: Classic's sticky band 56, a
        /// band outside the viewport 0): the pivot click's margin and the spy's band edge. Latched each render, read by the click and the spy.</summary>
        float _bandClear = Detail.BandLayout.Height;

        // ── scroll, band, spy ──
        readonly Signal<float> _scrollY = new(0f);
        readonly Signal<float> _viewportH = new(0f);
        readonly Signal<bool> _atEnd = new(false);
        // The sentinel's sticky ENGAGED edge (`Sticky(56, engaged: _compact)` — written by the engine on the flip, before
        // the frame publishes): the band's input switch and the magazine feather's gate.
        readonly Signal<bool> _compact = new(false) { DebugName = "artist.compact" };
        /// <summary>The page viewport's scroll handle: the spy's coarse geometry is projected off it, and the band title
        /// scrolls it home.</summary>
        readonly ScrollHandle _scroll = new();
        long _scrollKey = long.MinValue;   // the last coarse geometry key the watch let through
        readonly Signal<int> _active = new(Detail.BandLayout.NoSection);   // nothing lit until the spy answers (RCA E)
        readonly Signal<int> _pivotEpoch = new(0);
        NodeHandle _viewport;
        readonly NodeHandle[] _anchors = new NodeHandle[ArtistSections.Count];
        readonly Action<NodeHandle>[] _anchorRealized = new Action<NodeHandle>[ArtistSections.Count];
        readonly Action[] _sectionClicks = new Action[ArtistSections.Count];
        readonly ArtistSection[] _plan = new ArtistSection[ArtistSections.Count];
        readonly ArtistSection[] _pivot = new ArtistSection[ArtistSections.Count];
        int _pivotCount, _pivotHash;
        /// <summary>A pivot click's destination (its pivot index, −1 none) and when the hold lapses: while the click's glide travels, the spy keeps the clicked
        /// tab lit instead of lighting every section the glide passes (About → Singles → Appears on → About, owner video 2026-10-25). The hold ends when the
        /// spy reaches the destination, or at the deadline (a wheel that takes over, a destination the glide cannot park under the band at the page's end).</summary>
        int _spyHold = -1;
        long _spyHoldUntil;

        // ── colour ──
        // Seeded from the last remembered page accent, so the first frame never paints the default over a held colour.
        readonly Signal<ColorF> _accent = new(HeldAccent());
        readonly Signal<Design.PageAccent> _pageAccent = new(InitialPageAccent());
        readonly Func<ColorF> _accentFn;
        int _accentEpoch = -1;   // the Tok.Epoch the accent was last published at (themes plan X44)

        // ── readiness ──
        bool _ready, _failed, _bodyReady, _heroGateOpened;
        int _heroDecodeW, _heroDecodeH;
        (string? Url, int Width, int Height) _prefetchedHero;
        IOverlayService? _overlay;

        // DemandRows' cached stamps (ch 08 render-cost fix — RowStamp is declared in Album.Page.cs, same namespace):
        // one per relation whose Ensure call walks a growing slot span, so an unrelated table drain that merely wakes
        // this effect (six of its seven subscriptions are table-wide) does not also re-walk every shelf's rows. This
        // PageHost can survive keep-alive across a DIFFERENT artist (route-keyed, not artist-keyed — ch 08 §1), so
        // RowStamp's own Slot field is what keeps a reactivated page from aliasing the previous artist's cache.
        RowStamp _popularStamp, _popularImageStamp, _appearsStamp, _playlistsStamp, _videosStamp, _fansStamp, _latestStamp;

        /// <summary>THE REVEAL GATE, as ONE tracked derivation (<see cref="ReadGate"/>): the overview's state and the chart's
        /// verdict, read through the store's total state (<see cref="Table.Observe"/>, <see cref="EdgeTableBase.Observe"/>), so
        /// the memo subscribes to exactly what it reads — the artist row, the popular relation, the charted rows — and a gate
        /// input landing in any of them re-reads it (the owner's Fly By Midnight artist, 2026-11-07: the charted rows were the
        /// last answer, and a hand-written subscription list had left them out). Equality-cut: the page re-renders only when
        /// the verdict moves.</summary>
        /// <para><c>SavedOnly</c> (offline plan §6.6): the overview stopped while OFFLINE, but the header is on this PC — the page shows what
        /// was saved (header, stats, bio, the saved lists) instead of the whole-page vacancy, which stays for an artist nothing is known of.</para>
        readonly record struct Gate(GroupState Overview, ArtistReadiness.ChartVerdict Chart, ArtistReadiness.ChartGateReason Reason, bool SavedOnly = false);
        readonly Func<Gate> _gateFn;
        /// <summary>The failure this page last logged (`page.failed`), so the line is said once per stop, not per render.</summary>
        GroupState _failedNoted = GroupState.Unasked;

        /// <summary>The hero photo's LATCHED art identity (ch 08 BUG E, <see cref="Detail.CoverLatch"/>): the incoming
        /// candidate (the avatar the card already carried, later the header once the overview lands) only replaces what
        /// is showing when it is genuinely different art — never on a same-artwork CDN-size swap. Reset to null on a
        /// subject change (below) so a new artist never inherits the previous one's photo.</summary>
        string? _heroUrl;

        // ── cached delegates (a node handler never captures a render's closure) ──
        readonly Func<bool> _pendingFn, _failedFn;
        readonly Func<ColorF> _accentPeekFn;
        readonly Func<Signal<bool>> _compactEdgeFn;
        readonly Action<string[], int> _openGallery;
        readonly Action _demand, _demandRows, _publishAccent, _republishAccent, _resolveSpy, _bumpPivot, _retry;
        readonly Action _play, _shuffle, _radio, _scrollToTop;
        readonly Action<NodeHandle> _captureViewport;
        readonly Action<RectF> _measure;
        readonly Action _watchScroll;
        readonly Func<long> _stampFn;

        // ── row 2 and the bleed (P5 Z6a2): the sink, what the last publication was built from, and the effects ──
        readonly Action _publishChromeNow, _trackChrome;
        PageChromeSink _sink = PageChromeSink.None;
        PageChromeRow? _chromeRow;
        long _chromeSig = long.MinValue;
        string? _chromeBleed;
        string _chromeUri = "", _chromeName = "";
        bool _chromeReady;

        public PageHost()
        {
            _publishChromeNow = PublishChrome;
            _trackChrome = PublishChrome;
            for (int i = 0; i < ArtistSections.Count; i++)
            {
                int index = i;
                _anchorRealized[i] = h => _anchors[index] = h;
                _sectionClicks[i] = () => GoToSection(index);
            }
            _accentFn = () => _accent.Value;
            _accentPeekFn = () => _accent.Peek();
            _compactEdgeFn = () => _compact;
            _openGallery = (urls, index) => GalleryOpen(_overlay, urls, index);
            _pendingFn = () => !_bodyReady && !_failed;
            _failedFn = () => _failed;
            _demand = Demand;
            _demandRows = DemandRows;
            _publishAccent = PublishAccent;
            _republishAccent = RepublishAccent;
            _resolveSpy = ResolveSpy;
            _bumpPivot = () => _pivotEpoch.Value = _pivotEpoch.Peek() + 1;
            _retry = RetryPage;
            _gateFn = ReadGate;
            _play = Play;
            _shuffle = Shuffle;
            _radio = Radio;
            _scrollToTop = ScrollToTop;
            _captureViewport = h => _viewport = h;
            // The first measure opens the reveal gate (the width itself is the structure-width hook's, read in render).
            _measure = r =>
            {
                if (r.W <= 0f || _measured) return;
                _measured = true;
                _layoutEpoch.Value++;
            };
            // A COARSE key off the page's scroll handle: the 24-DIP write floor, the viewport height in 4-DIP steps and
            // the at-end edge. The watch re-runs on every moved frame and writes only when the key changes.
            _watchScroll = () =>
            {
                float y = (float)_scroll.Offset.Value, vh = (float)_scroll.ViewportSignal.Value, ch = (float)_scroll.ExtentSignal.Value;
                bool atEnd = Detail.BandLayout.IsAtScrollEnd(y, vh, ch);
                long key = HashCode.Combine((int)(y / 24f), (int)MathF.Round(vh / Spacing.XS), atEnd);
                if (key == _scrollKey) return;
                _scrollKey = key;
                _scrollY.Value = y;                         // → the inline facet grids window against it (LazyScroll)
                _viewportH.SetIfChanged(vh);
                _atEnd.SetIfChanged(atEnd);
            };
            _stampFn = Stamp;
            _heroSeed = () => Detail.Breakpoints.EstimatePageWidth((_facts ?? Theming.ThemeHost.Facts).Peek().Tiers, _viewportSize?.Peek().Width ?? 0f);
        }
        public void ApplyProps(object props)
        {
            var next = (PageProps)props;
            if (_latest is not { } current || next.Visit != current.Visit || next.RouteKey != current.RouteKey)
            {
                _visitScrollKey = next.RouteKey + "/" + next.Visit.ToString(CultureInfo.InvariantCulture);
                _spyHold = -1;
                _active.SetIfChanged(Detail.BandLayout.NoSection);
            }
            _latest = next;
            if (!_accentSeeded)
            {
                // The first paint carries a cached grading's accent instead of one frame of the default.
                _accentSeeded = true;
                _accentEpoch = ThemeEpoch();
                if (_latest.Subject.IsValid) PublishAccent(Entities.Artist(_latest.Subject), _latest.RouteKey);
            }
            _props.Value = _latest;
        }
        public override Element Render()
        {
            var p = _props.Value ?? _latest!;
            uint scopeEpoch = Entities.ScopeEpoch.Value;          // FIRST: a scope switch re-points every table below
            var scope = Entities.Current;
            var e = scope.Edges;

            if (!ReferenceEquals(_scope, scope) || !_subject.Equals(p.Subject))
            {
                _scope = scope;
                _subject = p.Subject;
                // The factory allocates an empty row for an unseen uri: the page binds it at once and Ensure fills it.
                _artist = p.Subject.IsValid ? Entities.Artist(p.Subject) : default;
                // THE ANCHOR RESET, taken HERE: the body below is keyed by the scope epoch, so its sections realize again
                // in this reconcile and re-register AFTER the clear (ch 08 §9 #6).
                Array.Clear(_anchors);
                // The hero-photo latch resets too (ch 08 BUG E): a new artist must never inherit the previous one's
                // photo just because its own art has not resolved yet.
                _heroUrl = null;
                _heroGateOpened = false;
                _heroDecodeW = _heroDecodeH = 0;
                _prefetchedHero = default;
                // DemandRows' gates (ch 08 render-cost fix): forced back to default so the first pass for the NEW
                // artist always walks every relation once, even in the (astronomically unlikely) case a recycled slot
                // number and generation happened to match the previous artist's cached stamp.
                _popularStamp = default; _popularImageStamp = default; _appearsStamp = default; _playlistsStamp = default;
                _videosStamp = default; _fansStamp = default; _latestStamp = default;
            }

            _overlay = UseContext(Overlay.Service);
            _sink = UseContext(PageChromeSink.Context);
            var shellSlot = UseContext(ShellMaterial.Slot);
            float scale = UseContext(Viewport.Scale);
            var a = _artist;
            // THE RENDER-COST FOLD (ch 08 render-cost fix): one UseComputed<long> replacing the sixteen table-wide
            // Changed reads this Render used to make directly. Stamp() still reads every one of those Changed signals
            // (the WAKE — a publication anywhere in that table recomputes the fold), but folds only the slot-specific
            // Version/Readiness values Render, PlanSections and the view's Compose actually paint (the PUSH — Memo's push-pull equality
            // cut-off), so an unrelated artist's shelf landing elsewhere recomputes this cheaply without re-rendering
            // the whole page. See Stamp()'s doc for the exact dependency table.
            // The REVEAL GATE is its own tracked derivation (ReadGate), so the fold covers only what the page paints.
            _ = UseComputed(_stampFn).Value;
            Gate gate = UseComputed(_gateFn).Value;
            UseEffect(_demand, DepKey.From(a.Slot, (int)scopeEpoch));   // once per artist per scope
            UseEffect(_demandRows);                                       // re-runs as the lists land
            UseEffect(_publishAccent);                                    // the watched chrome accent
            UseEffect(_republishAccent, DepKey.From(ThemeEpoch()));          // a theme flip or a definition swap re-derives the accent (X44)
            UseEffect(_resolveSpy);                                       // the scroll spy

            // THE HERO'S SUB-TIER AND METRICS (TC6): the structure's ladder over the page's own width, seeded before the first measure from the content
            // region the frame resolved the window tiers on (synchronous), so the first frame is already in its final sub-tier; the metrics are the
            // structure's record for that sub-tier in the window tier on screen (tracked: a window or height crossing re-renders the page).
            _viewportSize = UseContextSignal(Viewport.Size);
            _facts = Theming.TierContext.DrawnIn(UseContext(Theming.ThemeFactsContext.Signal));
            _heroWidth = Context.UseStructureWidth(StructureQuantum);
            _heroTier = UseTier(Theming.ArtistLadders.Of(ShellPolicy.Now.Tiers, Theming.ArtistLadders.Hero), TierSource.Measured(_heroWidth, _heroSeed));
            var tierFacts = _facts.Value.Tiers;
            _ = _layoutEpoch.Value;
            float measuredW = _measured ? _heroWidth.Value : 0f;
            _width = MathF.Max(1f, measuredW > 0.5f ? measuredW : _heroSeed());
            _metrics = ShellPolicy.Tracked.ArtistTiers.Hero(Theming.ArtistLadders.HeroOf(_heroTier.Value), in tierFacts, _width);
            _bandClear = ShellPolicy.Tracked.ArtistTiers.BandClearance(in tierFacts);

            // The overview renders as a unit; a stopped overview (Absent: the answers settled without it; Failed: the ask
            // failed, the session unreachable) is the page's error vacancy with Retry. No timer decides it: the store's state does.
            _ready = gate.Overview == GroupState.Known || gate.SavedOnly;
            _failed = !a.IsValid || (PageReadiness.Stopped(gate.Overview) && !gate.SavedOnly);
            NoteFailed(p.RouteKey, gate.Overview);

            string routeKey = p.RouteKey;
            string? paletteUrl = a.IsValid ? Controls.ArtUrl(a.PaletteImageId) : null;
            // Latch the hero only once the overview is known so a launching card's avatar cannot paint, then swap to
            // the header. Do not clear a latched url after the first reveal — that unmounted HeroArt and flashed the
            // flat placeholder over already-visible copy.
            if (_ready)
            {
                string? heroCandidate = a.IsValid ? Controls.ArtUrl(a.HeroImageId) : null;
                _heroUrl = Detail.CoverLatch.PreferVisible(heroCandidate, _heroUrl);
            }
            else if (!_heroGateOpened)
            {
                _heroUrl = null;
            }

            // Decode at the MEASURED width, and only after the overview has chosen the final art. Decoding against
            // the default WideWidth during the skeleton made the page wait on a 1440-wide cache entry, then HeroArt
            // mounted at the real width and decoded again — a flat hero in between. UseContext(Viewport.Scale) is
            // unconditional: a hero url appearing used to add that hook mid-life and remount the whole page.
            string? heroUrl = _heroUrl;
            if (_measured && heroUrl is { Length: > 0 } && Context.Images is { } images)
            {
                float photoH = ArtistHeroLayout.PhotoHeightFor(_metrics);
                if (_heroDecodeW <= 0)
                {
                    _heroDecodeW = Math.Clamp((int)MathF.Round(_width), 320, 1920);
                    _heroDecodeH = Math.Max(1, (int)MathF.Round(_heroDecodeW * (photoH / _width)));
                }
                var request = (Url: heroUrl, Width: DecodePx(_heroDecodeW, scale), Height: Math.Max(1, DecodePx(_heroDecodeH, scale)));
                if (_prefetchedHero != request)
                {
                    _prefetchedHero = request;
                    images.Prefetch(request.Url, request.Width, request.Height);
                }
            }

            // A 0-size leaf: the watch, the tone and the claim live there, never in this render. Gated on the incoming
            // art being USABLE (ch 08 BUG D) — never on Knows(Overview): a claim whose cover is already graded (the
            // search/home card's avatar, warmed by an earlier batch) must land its colour on the first paint, and only
            // a genuinely ungraded cover claims the neutral ground until its grading lands (TintOwnership, D15).
            bool artUsable = Detail.CoverLatch.IsUsable(paletteUrl);
            Element tint = Palette.ShellTint(paletteUrl, ready: artUsable, apply: true,
                owner: _tintOwner, slot: shellSlot, key: "artist-tint:" + routeKey);

            // Reveal at the measured width when the overview and chart have settled. Artwork loads alongside the body.
            bool chartSettled = gate.Chart != ArtistReadiness.ChartVerdict.Pending;   // ready, or stopped (the chart shows its own Retry)
            _bodyReady = ArtistReadiness.BodyReady(_ready, _measured, _heroGateOpened, chartSettled);
            if (_bodyReady) _heroGateOpened = true;

            // THE PLAN: which sections the page renders, in order, and which of them are pivot destinations (one pass, so the pivot and the sections can never
            // disagree about what the page renders). Only a ready page has a body; a pending one keeps the last pivot.
            ArtistSectionSlot[] sections = [];
            ArtistPivotItem[] pivot = [];
            int[] fans = [];
            int relatedCount = 0;
            if (_bodyReady) PlanSections(a, out sections, out pivot, out fans, out relatedCount);
            UseEffect(_bumpPivot, DepKey.From(_pivotHash, (int)scopeEpoch));   // a new section set → re-resolve the spy
            UseSignalEffect(_watchScroll);

            // Row 2 and the bleed (P5 Z6a2): what the frame may draw of this page. The structural half publishes after a render that changed it; the
            // tracked half (the lit tab, the follow state) republishes without one.
            _chromeUri = a.IsValid ? a.Uri.Text : "";
            _chromeName = a.IsValid ? a.Name : "";
            _chromeBleed = _ready ? _heroUrl : null;
            _chromeReady = _bodyReady;
            UseEffect(_publishChromeNow, DepKey.From(_pivotHash, (int)scopeEpoch, HashCode.Combine(_chromeBleed, _chromeName), _bodyReady ? 1 : 0));
            UseSignalEffect(_trackChrome);

            // The accent and the band's engaged edge are read here, as the page always read them (only for a body that is composed): this render wakes on
            // the grading and on the sentinel's flip. The derived skeleton peeks at the accent instead (`AccentPeek`).
            ColorF accent = _bodyReady ? _accent.Value : _accent.Peek();
            bool compact = _bodyReady && _compact.Value;

            return global::FluentGpu.Theming.Slots.View(ViewKeys.ArtistPage, new ArtistPageProps
            {
                RouteKey = routeKey,
                ScopeKey = scopeEpoch.ToString(CultureInfo.InvariantCulture),
                Artist = a,
                ScrollKey = UseContext(Shell.PageScrollScope) + _visitScrollKey,
                Pending = _pendingFn,
                Failed = _failedFn,
                Retry = a.IsValid ? _retry : null,
                BodyReady = _bodyReady,
                Width = _width,
                Metrics = _metrics,
                Measure = _measure,
                Accent = accent,
                AccentFn = _accentFn,
                AccentPeek = _accentPeekFn,
                AccentSignal = _accent,
                PageAccent = _pageAccent,
                PaletteUrl = paletteUrl,
                HeroUrl = _heroUrl,
                Tint = tint,
                Compact = compact,
                CompactEdge = _compactEdgeFn,
                Pivot = pivot,
                Active = _active,
                Scroll = _scroll,
                CaptureViewport = _captureViewport,
                ScrollY = _scrollY,
                Sections = sections,
                Fans = fans,
                RelatedCount = relatedCount,
                Play = _play,
                Shuffle = _shuffle,
                Radio = _radio,
                ScrollToTop = _scrollToTop,
                OpenGallery = _openGallery,
                Overlay = _overlay,
            });
        }

        // ── 2.1 the section plan ─────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The magazine's plan (ArtistPage.cs:188-352): what is present (ch 08 §7's readiness column), the sections in their one fixed order, each
        /// pivot destination's anchor callback and the pivot's tabs, in ONE pass. Everything after Compilations collapses into ONE "Details" tab: only the first
        /// present member of <see cref="ArtistSections.IsDetailsGroup"/> becomes a destination (Biography is unconditional, so Details always shows), the rest
        /// still render in place but without their own pivot entry.</summary>
        void PlanSections(Artist a, out ArtistSectionSlot[] sections, out ArtistPivotItem[] pivot, out int[] fans, out int relatedCount)
        {
            var scope = Entities.Current;
            var e = scope.Edges;
            int slot = a.Slot;
            // Keep edge-backed section slots in the page plan while their first answer is pending. Without this,
            // every late edge answer inserts a new sibling into the magazine and shifts all following anchors/cards.
            bool related = a.RelatedSlots.Length > 0;
            bool relatedShell = ArtistReadiness.ShelfPresent(e.ArtistRelated.Readiness(slot), a.RelatedSlots.Length);
            Span<int> fanSlots = stackalloc int[ArtistSections.FansCap];
            int fanCount = relatedShell ? 0 : ArtistSections.Fans(e.FollowedArtists.Targets(scope.MeSlot), slot, fanSlots);
            var latest = a.Latest;
            var facts = new ArtistPageFacts(
                Popular: ArtistReadiness.ShelfPresent(e.ArtistPopular.Readiness(slot), a.PopularSlots.Length),
                Pick: a.HasPick,
                Upcoming: a.HasPreRelease && a.HasUpcoming,
                // DiscoCard, not Identity: the latest-release card paints title/cover/date/kind on the artist's OWN page and never
                // the billed-artist line, and the overview answer that stages it (`ArtistStageRelease`) carries no artists —
                // gating on the whole Identity group (which now includes `Artists`) would hold the section back for an
                // AlbumV4 round trip it does not need and make it pop in late (bug F's patchiness, by another door).
                LatestRelease: latest.IsValid && latest.Knows(AlbumFields.DiscoCard),
                Albums: FacetPresent(a, DiscoFacet.Albums),
                Singles: FacetPresent(a, DiscoFacet.Singles),
                Compilations: FacetPresent(a, DiscoFacet.Compilations),
                AppearsOn: ArtistReadiness.ShelfPresent(e.ArtistAppearsOn.Readiness(slot), a.AppearsOnSlots.Length),
                Tour: !a.TourHeadlineId.IsEmpty,
                MusicVideos: ArtistReadiness.ShelfPresent(e.ArtistVideos.Readiness(slot), a.VideoSlots.Length),
                Playlists: ArtistReadiness.ShelfPresent(e.ArtistPlaylists.Readiness(slot), a.PlaylistSlots.Length),
                Concerts: ArtistReadiness.ShelfPresent(e.ArtistConcerts.Readiness(slot), a.ConcertSlots.Length),
                Merch: ArtistReadiness.ShelfPresent(e.ArtistMerch.Readiness(slot), a.MerchSlots.Length),
                Gallery: ArtistReadiness.ShelfPresent(e.ArtistGallery.Readiness(slot), a.GallerySlots.Length),
                Related: relatedShell,
                Fans: fanCount > 0);
            int n = ArtistSections.Plan(in facts, _plan);
            fans = fanCount > 0 ? fanSlots[..fanCount].ToArray() : [];
            relatedCount = related ? a.RelatedSlots.Length : fanCount;

            sections = new ArtistSectionSlot[n];
            int pivots = 0, hash = 17;
            bool detailsAssigned = false;
            // The structure may give "Appears on" and the biography a tab each (WinUI): then no section of the group folds into "Details".
            bool split = ShellPolicy.Now.ArtistTiers.SplitDetailTabs((_facts ?? Theming.ThemeHost.Facts).Peek().Tiers);
            for (int i = 0; i < n; i++)
            {
                var s = _plan[i];
                bool isDest;
                if (split && ArtistSections.IsDetailsGroup(s))
                {
                    isDest = s is ArtistSection.AppearsOn or ArtistSection.Biography;
                }
                else if (ArtistSections.IsDetailsGroup(s))
                {
                    isDest = !detailsAssigned;
                    detailsAssigned = true;
                }
                else
                {
                    isDest = ArtistSections.IsDestination(s);
                }
                sections[i] = new ArtistSectionSlot(s, isDest ? _anchorRealized[(int)s] : null);
                if (!isDest) continue;
                _pivot[pivots++] = s;
                hash = unchecked(hash * 31 + (int)s + 1);
            }
            _pivotCount = pivots;
            _pivotHash = hash;
            pivot = new ArtistPivotItem[pivots];
            for (int i = 0; i < pivots; i++) pivot[i] = new ArtistPivotItem(PivotLabel(_pivot[i]), _sectionClicks[(int)_pivot[i]]);
        }

        static string PivotLabel(ArtistSection s) => s switch
        {
            ArtistSection.Albums => Loc.Get(Strings.Artist.Albums),
            ArtistSection.Singles => Loc.Get(Strings.Artist.SinglesEps),
            ArtistSection.Compilations => Loc.Get(Strings.Artist.Compilations),
            // Everything past Compilations shares one tab (ArtistSections.IsDetailsGroup): whichever member is
            // first present becomes the single "Details" destination, so the label is the same regardless of which.
            ArtistSection.AppearsOn or ArtistSection.MusicVideos or ArtistSection.Playlists or ArtistSection.Concerts
                or ArtistSection.Merch or ArtistSection.Biography or ArtistSection.Gallery or ArtistSection.Related
                or ArtistSection.Fans => Loc.Get(Strings.Artist.Details),
            ArtistSection.Upcoming => Loc.Get(Strings.Artist.Upcoming),
            ArtistSection.LatestRelease => Loc.Get(Strings.Artist.LatestRelease),
            _ => "",
        };

        /// <summary>A pivot click parks the section's top exactly under the band, animated unless reduced motion is on,
        /// through the engine's one bring-into-view seam against the page's OWN viewport (ContextBand.cs:347-362). A structure's
        /// <see cref="Theming.SectionJump"/> bounds the move (<see cref="SectionMove"/>).</summary>
        void GoToSection(int section)
        {
            var scene = Context.Scene;
            var node = _anchors[section];
            if (scene is null || node.IsNull || _viewport.IsNull || !scene.IsLive(node) || !scene.IsLive(_viewport)) return;
            int at = Array.IndexOf(_pivot, (ArtistSection)section, 0, _pivotCount);
            if (at >= 0)
            {
                _spyHold = at;
                _spyHoldUntil = Environment.TickCount64 + SpyHoldMs;
                _active.SetIfChanged(at);
            }
            // The distance as the spy reads it: the anchor's top in the viewport against the band's edge it parks under.
            RectF vp = scene.AbsoluteRect(_viewport);
            double distance = scene.AbsoluteRect(node).Y - vp.Y - _bandClear;
            var move = SectionMove(distance, vp.H);
            scene.BringIntoView(_viewport, node, align: 0f, move.Move, margin: _bandClear, maxTravel: move.MaxTravel);
            if (move.Fade) FadeSection();
        }

        /// <summary>The band title's click target: no "Overview" pivot tab, so the title itself is the way back to the
        /// hero. A raw offset, not <see cref="GoToSection"/> — the top of the page has no section anchor to bring in.</summary>
        void ScrollToTop()
        {
            var scene = Context.Scene;
            double height = scene is not null && !_viewport.IsNull && scene.IsLive(_viewport) ? scene.AbsoluteRect(_viewport).H : _viewportH.Peek();
            var move = SectionMove(-_scroll.Offset.Peek(), height);
            _scroll.ScrollTo(0.0, move.Move, move.MaxTravel);
            if (move.Fade) FadeSection();
        }

        /// <summary>A far tab's hand-over: what the page's viewport shows (its head, its sections; the pinned pivot is a sticky pose the cascade leaves
        /// alone) fades in from <see cref="Design.Nav.SameKindEnterFrom"/> over <see cref="Design.Nav.SameKindEnterMs"/>, all at once, on the click frame.
        /// A part that scrolls in during the arrival joins the fade where it stands.</summary>
        void FadeSection()
        {
            if (Context.EntranceCascade is { } cascade && !_viewport.IsNull) cascade(_viewport, s_sectionFade);
        }

        /// <summary>THE SPY: one AbsoluteRect per pivot section, only on a scroll step the 24-DIP projector let through,
        /// stopping at the first unrealized section; the pivot re-renders only when the answer changes.</summary>
        void ResolveSpy()
        {
            _ = _scrollY.Value;
            _ = _viewportH.Value;
            bool atEnd = _atEnd.Value;
            _ = _pivotEpoch.Value;
            var scene = Context.Scene;
            if (scene is null || _viewport.IsNull || !scene.IsLive(_viewport)) return;
            int n = _pivotCount;
            if (n == 0) return;
            RectF vp = scene.AbsoluteRect(_viewport);
            Span<float> tops = stackalloc float[ArtistSections.Count];
            for (int i = 0; i < n; i++)
            {
                var node = _anchors[(int)_pivot[i]];
                tops[i] = node.IsNull || !scene.IsLive(node) ? float.NaN : scene.AbsoluteRect(node).Y - vp.Y;
            }
            float viewportHeight = _viewportH.Peek();
            if (viewportHeight <= 0f) viewportHeight = vp.H;
            int at = Detail.BandLayout.ActiveSection(tops[..n], _bandClear, viewportHeight, atEnd);
            if (at != _spyLogged) LogSpy(at, tops[..n], viewportHeight, atEnd);
            if (_spyHold >= 0)
            {
                // A pivot click's glide is travelling: the clicked tab stays lit until the spy reaches it (or the hold lapses).
                if (at != _spyHold && Environment.TickCount64 < _spyHoldUntil) return;
                _spyHold = -1;
            }
            if (at != -1) _active.SetIfChanged(at);   // −1 = no answer: hold what we had (D40); NoSection lights nothing
        }

        // Evidence (2026-09-25): `ui.spy page=artist at= label= tops= line= vh= atEnd=` — one line each time the spy's
        // ANSWER changes (never per scroll step), so "the pivot lit Singles & EPs while Top tracks was on screen" is a
        // recorded fact with the section tops and the activation line that produced it. Allocates only on a change.
        int _spyLogged = int.MinValue;

        void LogSpy(int at, ReadOnlySpan<float> tops, float viewportHeight, bool atEnd)
        {
            _spyLogged = at;
            if (!Log.IsEnabled(WaveeLogLevel.Info)) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder(tops.Length * 8);
            for (int i = 0; i < tops.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(float.IsNaN(tops[i]) ? "NaN" : tops[i].ToString("0", inv));
            }
            string label = at >= 0 && at < _pivotCount ? PivotLabel(_pivot[at]) : at == -1 ? "(hold)" : "(none)";
            Log.Event(WaveeLogLevel.Info, "ui", "ui.spy", "", null, -1, null,
                WaveeLogField.Of("page", "artist"),
                WaveeLogField.Of("at", at),
                WaveeLogField.Of("label", label),
                WaveeLogField.Of("tops", sb.ToString()),
                WaveeLogField.Of("line", (double)Detail.BandLayout.SpyLine(_bandClear, viewportHeight)),
                WaveeLogField.Of("vh", (double)viewportHeight),
                WaveeLogField.Of("atEnd", atEnd));
        }

        // ── 2.3b row 2 and the bleed ─────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Build and publish this page's row 2 (the pivot, play · shuffle · follow) and its backdrop (the hero image), when what they are
        /// built from changed. Reads the spy's answer and the follow state, so the signal effect that runs it wakes on either.</summary>
        void PublishChrome()
        {
            if (_chromeUri.Length == 0) return;
            var lib = Controls.Library;
            bool following = lib is not null && lib.IsSaved(_chromeUri);
            int active = _active.Value;
            int count = _chromeReady ? _pivotCount : 0;
            long sig = HashCode.Combine(_chromeUri, _pivotHash, count, active, following, _chromeBleed, _chromeName)
                       + (_chromeReady ? 1L << 40 : 0L);
            if (sig == _chromeSig && _chromeRow is not null) return;
            _chromeSig = sig;

            var views = new PageView[count];
            for (int i = 0; i < count; i++)
            {
                var section = _pivot[i];
                views[i] = new PageView(ArtistSections.Key(section), PivotLabel(section), Current: i == active, _sectionClicks[(int)section]);
            }
            var actions = new List<PageAction>(3)
            {
                new(PlayActionId, Loc.Get(Strings.Artist.Play), _play, PageActionKind.Play, Enabled: _chromeReady),
                new(ShuffleActionId, Loc.Get(Strings.Detail.Shuffle), _shuffle, PageActionKind.Shuffle, Enabled: _chromeReady),
            };
            if (lib is not null)
            {
                string uri = _chromeUri, name = _chromeName;
                // The other word rides along (contract 1.59): a band sizes the pill to the wider of the two, so neither a toggle nor the saved state
                // landing with the page changes its width.
                actions.Add(new PageAction(FollowActionId, Loc.Get(following ? Strings.Artist.Following : Strings.Artist.Follow),
                    () => lib.ToggleSaved(uri, name), PageActionKind.Word, Enabled: _chromeReady,
                    Reserve: Loc.Get(following ? Strings.Artist.Follow : Strings.Artist.Following)));
            }
            // While the body loads the pivot is unknown but certain to come (every artist page has one): the row says so, and a band keeps row 2's
            // place, so the pivot landing with the page moves nothing under it (audit B7, V11: the Compact band grew 40 on load).
            _chromeRow = new PageChromeRow(views, actions, _chromeBleed is { Length: > 0 } bleed ? new PageBackdrop(Bleed: bleed) : null,
                Title: _chromeName.Length > 0 ? _chromeName : null, ViewsPending: !_chromeReady);
            _sink.Publish(_chromeRow);
        }

        /// <summary>The row-2 actions' ids (node keys, never the localized words).</summary>
        public const string PlayActionId = "play", ShuffleActionId = "shuffle", FollowActionId = "follow";

        // ── 2.4 demand, colour, verbs ───────────────────────────────────────────────────────────────────────────────

        /// <summary>The whole model on mount (ch 08 §7), through what exists: the overview + the chart bit, the chart and
        /// concert edges ONLY while nobody has answered, the three facets. The seed marks everything complete, so an
        /// offline page reaches no network. Also the Retry.</summary>
        /// <summary>The failed page's Retry: ask for EVERYTHING the reveal gate waits on again, past any seal — the artist's groups (the overview and
        /// the chart bit; <c>Refresh</c> clears the asks and the miss count, where a plain <see cref="Demand"/> would skip a sealed group and fail again
        /// at once), the popular list while it is not complete, and the charted rows' shape (the chart host's own Retry asks the same) — then demand as
        /// on mount. The re-ask moves the stopped groups back in flight and publishes, so the vacancy gives way to the skeleton on the next frame.</summary>
        void RetryPage()
        {
            var a = _artist;
            if (!a.IsValid) return;
            int slot = a.Slot;
            var scope = Entities.Current;
            Entities.Refresh(scope.Artists, new ReadOnlySpan<int>(in slot), (uint)ArtistFields.All);
            if (scope.Edges.ArtistPopular.State(slot) != EdgeState.Complete) Entities.RefreshEdge(FetchEdge.ArtistPopular, slot);
            var popular = scope.Edges.ArtistPopular.Targets(slot);
            if (popular.Length > 0) Entities.Refresh(scope.Tracks, popular, (uint)(TrackFields.Row | TrackFields.Video));
            Demand();
        }

        /// <summary>THE REVEAL GATE's compute (the <c>UseComputed</c> body; <see cref="Gate"/>): the overview's total state and the chart's verdict, every
        /// input read through its tracked accessor, so what this memo subscribes to IS what it depends on. The props and the scope generation are read
        /// first, so a re-pointed page re-derives against its new tables.</summary>
        Gate ReadGate()
        {
            _ = Entities.ScopeEpoch.Value;
            _ = _props.Value;
            var a = _artist;
            if (!a.IsValid) return new Gate(GroupState.Failed, ArtistReadiness.ChartVerdict.Pending, ArtistReadiness.ChartGateReason.ChartPending);
            var chart = ArtistReadiness.Explain(a);
            GroupState overview = ArtistReadiness.OverviewState(a);
            bool savedOnly = PageReadiness.Stopped(overview) && IsOffline() && a.Knows(ArtistFields.Identity | ArtistFields.Header);
            return new Gate(overview, chart.Verdict, chart.Reason, savedOnly);
        }

        /// <summary>`page.failed route= waiting= state=`: the page turned into its error vacancy, and why (the overview's state: Absent = the answers
        /// settled without it, Failed = the ask failed). Once per stop; a Retry that re-asks clears it.</summary>
        void NoteFailed(string route, GroupState overview)
        {
            GroupState stopped = PageReadiness.Stopped(overview) ? overview : GroupState.Unasked;
            if (stopped == _failedNoted) return;
            _failedNoted = stopped;
            if (stopped != GroupState.Unasked) PageReadiness.NoteFailed(route, "artist.overview", stopped);
        }

        void Demand()
        {
            var a = _artist;
            if (!a.IsValid) return;
            var e = Entities.Current.Edges;
            // Disk before network (offline plan §6.6): the artist's saved lists land while nothing has answered them, so
            // an offline page shows what was saved; the asks below revalidate online and fail fast offline.
            Store.OfferArtistLists(Entities.Current, a.Slot);
            Entities.Ensure(a, ArtistFields.All);
            if (e.ArtistPopular.State(a.Slot) == EdgeState.Unknown) Entities.EnsureEdge(FetchEdge.ArtistPopular, a.Slot);
            DemandDiscography(a);
            if (e.ArtistConcerts.State(a.Slot) == EdgeState.Unknown) Entities.EnsureEdge(FetchEdge.ArtistConcerts, a.Slot);
        }

        /// <summary>THE RENDER-COST FOLD (ch 08 render-cost fix, part 2): everything Render and PlanSections — and the view's Compose and section bodies, which
        /// run INLINE off this render's props, never a separately-gated child (<see cref="FacetSection"/>'s FacetHost and
        /// <see cref="Controls.FollowTextAction"/>/the upcoming card's clock subscribe themselves and are
        /// deliberately NOT folded here) — read from the entity tables, folded into one value the same shape as
        /// <see cref="RowStamp"/>/<see cref="RowFold"/> (Album.Page.cs) and Shell.PlayerBar.UI.cs's <c>ArtistLineStamp</c>:
        /// read the table's <c>Changed</c> for the WAKE (a publication anywhere in that table must recompute this, so a
        /// real answer for THIS row is never missed), then fold only the SLOT-SPECIFIC <c>Version</c>/count values Render
        /// actually paints for the PUSH (<see cref="Memo{T}"/>'s push-pull equality cut-off: recompute is cheap — a
        /// handful of array reads — and only a value that MOVED re-renders the page).
        ///
        /// <para><b>The dependency table</b> (every datum Render, PlanSections and the view's Compose read, and the term covering it):</para>
        /// <list type="bullet">
        /// <item>this artist's row (identity, header/hero images, header accent, bio, monthly/followers, the pick, the
        /// pre-release, the latest-release POINTER, the tour text) — <c>RowFold.Row(scope.Artists, slot)</c>. The pick
        /// and pre-release side-slab CONTENT (<see cref="ArtistPickTable"/>/<see cref="ArtistPreReleaseTable"/>) is
        /// written and <c>Applied</c> in the same commit as the row's own pointer (Artist.cs's overview decode), so the
        /// row's <c>Version</c> alone covers it — <c>scope.ArtistPicks</c>/<c>ArtistPreReleases</c>' own <c>Changed</c>
        /// is redundant and is no longer read.</item>
        /// <item>the latest release's OWN fields (<see cref="AlbumFields.DiscoCard"/>, read for <c>Facts.LatestRelease</c>
        /// and painted by Classic's latest-release banner) — a DIFFERENT table (Albums): <c>RowFold.Row(scope.Albums,
        /// a.Latest.Slot)</c>.</item>
        /// <item>the ten section-presence / facet edges whose ONLY page-level use is <c>ShelfPresent</c>/<c>FacetPresent</c>
        /// — Albums, Singles, Compilations, Gallery, Merch, Cities, Links — <c>Version(slot)</c> alone: <c>ShelfPresent</c>'s
        /// boolean cannot move on a Version-less Readiness flip (a <c>MarkFailed</c> without a structural write) because
        /// Unknown and Failed both read as "not Complete", the same branch either way; <c>FacetPresent</c> reads the
        /// edge's raw <c>State</c>, never <c>Readiness</c>, so it cannot see a failure mark at all.</item>
        /// <item>the four shelves whose CARDS are OTHER rows — AppearsOn (Albums), Playlists (Playlists), Videos
        /// (Tracks), Concerts (Concerts) — the edge's own <c>Version(slot)</c> (which/how many) AND every target row's
        /// <c>Version</c> (a title/cover hydrating after the edge landed, so <see cref="Items"/>'s value-record rebuilds
        /// exactly that shelf's cards next time the view's Compose runs).</item>
        /// <item>Related artists / the "fans also like" fallback — <c>e.ArtistRelated.Version(slot)</c> then every
        /// related artist's <c>Version</c>; when the related edge is genuinely empty (mirrors PlanSections' own
        /// <c>relatedShell</c> branch exactly), the me-row's <see cref="Edges.FollowedArtists"/> edge at
        /// <c>scope.MeSlot</c> — A DIFFERENT PARENT, so it is its own term, never conflated with this artist's slot —
        /// then every artist <see cref="ArtistSections.Fans"/> would actually pick.</item>
        /// <item>Gallery/Merch payload TEXT (pills, tiles) carries no separate target row — it lands whole with the
        /// edge's own <c>Replace</c>, so the edge's <c>Version(slot)</c> above is already the whole story.</item>
        /// </list>
        /// <para>The REVEAL GATE is not folded here: it is its own tracked derivation (<see cref="ReadGate"/>), which subscribes to exactly the
        /// rows and relations its verdict reads. Until 2026-11-07 the gate was folded into this hand-written list and the charted rows were left
        /// out, so when they were the last answer (the owner's Fly By Midnight) nothing re-read the chart gate and the skeleton stood.</para></summary>
        long Stamp()
        {
            _ = Entities.ScopeEpoch.Value;                      // FIRST (ch 08 §9 / G-179): re-point every table below
            var a = _artist;
            if (!a.IsValid) return 0L;
            var scope = Entities.Current;
            var e = scope.Edges;
            int slot = a.Slot;
            var artists = scope.Artists;
            var albums = scope.Albums;
            var playlists = scope.Playlists;
            var tracks = scope.Tracks;
            var concerts = scope.Concerts;

            // ── the wakes ──
            _ = artists.Changed.Value;
            _ = albums.Changed.Value;
            _ = playlists.Changed.Value;
            _ = tracks.Changed.Value;
            _ = concerts.Changed.Value;
            _ = e.ArtistAlbums.Changed.Value;
            _ = e.ArtistSingles.Changed.Value;
            _ = e.ArtistCompilations.Changed.Value;
            _ = e.ArtistAppearsOn.Changed.Value;
            _ = e.ArtistRelated.Changed.Value;
            _ = e.ArtistGallery.Changed.Value;
            _ = e.ArtistPlaylists.Changed.Value;
            _ = e.ArtistVideos.Changed.Value;
            _ = e.ArtistMerch.Changed.Value;
            _ = e.ArtistCities.Changed.Value;
            _ = e.ArtistLinks.Changed.Value;
            _ = e.ArtistConcerts.Changed.Value;
            _ = e.FollowedArtists.Changed.Value;
            _ = e.ArtistPopular.Changed.Value;

            // ── the fold ──
            ulong h = RowFold.Row(RowFold.Seed, artists, slot);
            h = RowFold.Row(h, albums, a.Latest.Slot);

            // The popular list's presence (PlanSections' Top-tracks slot reads its readiness and length).
            h = RowFold.Add(h, (int)e.ArtistPopular.Version(slot));
            h = RowFold.Add(h, (int)e.ArtistPopular.Readiness(slot));

            h = RowFold.Add(h, (int)e.ArtistAlbums.Version(slot));
            h = RowFold.Add(h, (int)e.ArtistSingles.Version(slot));
            h = RowFold.Add(h, (int)e.ArtistCompilations.Version(slot));
            h = RowFold.Add(h, (int)e.ArtistGallery.Version(slot));
            h = RowFold.Add(h, (int)e.ArtistMerch.Version(slot));
            h = RowFold.Add(h, (int)e.ArtistCities.Version(slot));
            h = RowFold.Add(h, (int)e.ArtistLinks.Version(slot));

            h = RowFold.Add(h, (int)e.ArtistAppearsOn.Version(slot));
            var appears = e.ArtistAppearsOn.Targets(slot);
            for (int i = 0; i < appears.Length; i++) h = RowFold.Row(h, albums, appears[i]);

            h = RowFold.Add(h, (int)e.ArtistPlaylists.Version(slot));
            var pls = e.ArtistPlaylists.Targets(slot);
            for (int i = 0; i < pls.Length; i++) h = RowFold.Row(h, playlists, pls[i]);

            h = RowFold.Add(h, (int)e.ArtistVideos.Version(slot));
            var videos = e.ArtistVideos.Targets(slot);
            for (int i = 0; i < videos.Length; i++) h = RowFold.Row(h, tracks, videos[i]);

            h = RowFold.Add(h, (int)e.ArtistConcerts.Version(slot));
            var shows = e.ArtistConcerts.Targets(slot);
            for (int i = 0; i < shows.Length; i++) h = RowFold.Row(h, concerts, shows[i]);

            h = RowFold.Add(h, (int)e.ArtistRelated.Version(slot));
            var related = e.ArtistRelated.Targets(slot);
            for (int i = 0; i < related.Length; i++) h = RowFold.Row(h, artists, related[i]);

            // Mirrors PlanSections' OWN `relatedShell` branch exactly (ArtistReadiness.ShelfPresent over the same edge):
            // the followed-artists fallback is only ever consulted — and only ever rendered — while it is true.
            bool relatedShell = ArtistReadiness.ShelfPresent(e.ArtistRelated.Readiness(slot), related.Length);
            if (!relatedShell)
            {
                h = RowFold.Add(h, (int)e.FollowedArtists.Version(scope.MeSlot));
                Span<int> fanSlots = stackalloc int[ArtistSections.FansCap];
                int fanCount = ArtistSections.Fans(e.FollowedArtists.Targets(scope.MeSlot), slot, fanSlots);
                for (int i = 0; i < fanCount; i++) h = RowFold.Row(h, artists, fanSlots[i]);
            }

            return unchecked((long)h);
        }

        /// <summary>Auto-tracked: as each list lands, ask for the rows it points at — the chart rows at their full row
        /// shape (Identity + PlayCount + Availability) plus the video bit (the film dot folds into the chart gate), the
        /// shelf cards at their card shapes. One batch per list, never per visible range. Six of the seven subscriptions
        /// below are table-wide (any artist's shelf landing anywhere wakes every artist page that reads it), so each
        /// Ensure call is gated behind a <see cref="RowStamp"/> for the ONE relation it walks (ch 08 render-cost fix) —
        /// re-running this whole effect stays cheap, re-walking six shelves' worth of slots on someone else's drain
        /// does not.</summary>
        void DemandRows()
        {
            _ = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            var e = scope.Edges;
            uint artistsPublished = scope.Artists.Changed.Value;
            uint tracksPublished = scope.Tracks.Changed.Value;
            uint popularPublished = e.ArtistPopular.Changed.Value;
            uint appearsPublished = e.ArtistAppearsOn.Changed.Value;
            uint relatedPublished = e.ArtistRelated.Changed.Value;
            uint playlistsPublished = e.ArtistPlaylists.Changed.Value;
            uint videosPublished = e.ArtistVideos.Changed.Value;
            uint followedPublished = e.FollowedArtists.Changed.Value;
            var a = _artist;
            if (!a.IsValid) return;
            int slot = a.Slot;

            var popularStamp = new RowStamp(slot, popularPublished, e.ArtistPopular.Version(slot));
            if (popularStamp.Moved(_popularStamp))
            {
                _popularStamp = popularStamp;
                var popular = a.PopularSlots;
                if (popular.Length > 0)
                    Entities.Ensure(MemoryMarshal.Cast<int, Track>(popular), TrackFields.Row | TrackFields.Video);
            }

            // The edge and its track rows can publish in different drains.  Repeat the bounded image prefetch when
            // either source changes, otherwise an edge-first answer would still make the chart wait for its reveal
            // before discovering the newly landed covers.
            var popularImageStamp = new RowStamp(slot, tracksPublished, e.ArtistPopular.Version(slot), Source: 5);
            if (popularImageStamp.Moved(_popularImageStamp))
            {
                _popularImageStamp = popularImageStamp;
                var popular = a.PopularSlots;
                int prefetchCount = Math.Min(popular.Length, 10);
                for (int i = 0; i < prefetchCount; i++)
                {
                    var track = new Track(popular[i]);
                    StringId art = track.ImageId.IsEmpty ? track.Album.ImageId : track.ImageId;
                    string? url = Controls.ArtUrl(art);
                    // The chart artwork is a 24-DIP cell. 96 px was a four-times oversize decode for this
                    // surface and made the first chart burst compete with the page's larger images. 64 px covers
                    // a 2x display with room for filtering while keeping the request/upload small.
                    if (!string.IsNullOrEmpty(url)) PrefetchImage(url, 64);
                }
            }

            var appearsStamp = new RowStamp(slot, appearsPublished, e.ArtistAppearsOn.Version(slot));
            if (appearsStamp.Moved(_appearsStamp))
            {
                _appearsStamp = appearsStamp;
                var appears = a.AppearsOnSlots;
                int appearsCount = Math.Min(appears.Length, ArtistSections.AppearsOnCap);
                if (appearsCount > 0) Entities.Ensure(MemoryMarshal.Cast<int, Album>(appears[..appearsCount]), AlbumFields.Card);
            }

            var playlistsStamp = new RowStamp(slot, playlistsPublished, e.ArtistPlaylists.Version(slot));
            if (playlistsStamp.Moved(_playlistsStamp))
            {
                _playlistsStamp = playlistsStamp;
                var playlists = a.PlaylistSlots;
                if (playlists.Length > 0) Entities.Ensure(MemoryMarshal.Cast<int, Playlist>(playlists), PlaylistFields.Identity);
            }

            var videosStamp = new RowStamp(slot, videosPublished, e.ArtistVideos.Version(slot));
            if (videosStamp.Moved(_videosStamp))
            {
                _videosStamp = videosStamp;
                var videos = a.VideoSlots;
                if (videos.Length > 0) Entities.Ensure(MemoryMarshal.Cast<int, Track>(videos), TrackFields.Identity);
            }

            // The fans source flips between this artist's OWN related edge and the me-row's followed-artists edge. The
            // SOURCE TAG is what makes that safe: those two parents live in DIFFERENT tables (an artist slot and the
            // account's user slot), and a slot is a per-table index — so without the tag a flip could match the other
            // source's cached generation/version by coincidence, read as "not moved", and skip the fetch.
            var related = a.RelatedSlots;
            var fansStamp = related.Length > 0
                ? new RowStamp(slot, relatedPublished, e.ArtistRelated.Version(slot), Source: 3)
                : new RowStamp(scope.MeSlot, followedPublished, e.FollowedArtists.Version(scope.MeSlot), Source: 4);
            if (fansStamp.Moved(_fansStamp))
            {
                _fansStamp = fansStamp;
                if (related.Length > 0)
                {
                    int relatedCount = Math.Min(related.Length, ArtistSections.FansCap);
                    Entities.Ensure(MemoryMarshal.Cast<int, Artist>(related[..relatedCount]), ArtistFields.Identity);
                }
                else
                {
                    Span<int> fans = stackalloc int[ArtistSections.FansCap];
                    int n = ArtistSections.Fans(e.FollowedArtists.Targets(scope.MeSlot), a.Slot, fans);
                    if (n > 0) Entities.Ensure(MemoryMarshal.Cast<int, Artist>(fans[..n]), ArtistFields.Identity);
                }
            }

            var latestStamp = new RowStamp(slot, artistsPublished, a.Version);
            if (latestStamp.Moved(_latestStamp))
            {
                _latestStamp = latestStamp;
                var latest = a.Latest;
                if (latest.IsValid)
                {
                    Span<Album> one = stackalloc Album[1];
                    one[0] = latest;
                    Entities.Ensure(one, AlbumFields.Card);
                }
            }
        }

        /// <summary>Auto-tracked: the header's grading and the artist row. A grading landing re-derives
        /// the accent — the page re-renders once, not on "the next unrelated render" (ch 08 §9 inconsistency #2).</summary>
        void PublishAccent()
        {
            _ = Entities.ScopeEpoch.Value;
            _ = Entities.Current.Artists.Changed.Value;
            PublishAccent(_artist, _latest?.RouteKey ?? "");
        }

        /// <summary>Themes plan X44: the accent follows <see cref="Tok.Epoch"/> (the light/dark kind AND the definition) instead of a
        /// <c>Signal&lt;ThemeKind&gt;</c> the page republished on every flip. The first publish (<see cref="ApplyProps"/>) already ran
        /// at the current epoch, so the effect's mount run does nothing.</summary>
        void RepublishAccent()
        {
            if (_accentEpoch == ThemeEpoch()) return;
            _accentEpoch = ThemeEpoch();
            PublishAccent(_artist, _latest?.RouteKey ?? "");
        }

        /// <summary>The accent and the page-scoped context pair are written together.</summary>
        void PublishAccent(Artist a, string routeKey)
        {
            var accent = AccentFor(a);
            _accent.SetIfChanged(accent);
            _pageAccent.SetIfChanged(PageAccentOf(accent, routeKey));
        }

        void Play()
        {
            if (_artist.IsValid) Playback.PlayOrToggleContext(_artist.Id);
        }

        /// <summary>Shuffle ON, then the artist context (Hero Shuffle, ch 08 §6).</summary>
        void Shuffle()
        {
            if (!_artist.IsValid) return;
            Playback.SetShuffle(true);
            Playback.PlayContext(_artist.Id);
        }

        /// <summary>A REAL radio off the artist (never a replay of the artist context — G-251): the seed resolves to its
        /// radio playlist, which plays now or parks behind the current track, and the OUTCOME raises the toast
        /// (<see cref="Queue.RadioToast"/>), never this click. 0.3 replaces 0.2.9's raw exception string with the
        /// friendly unavailable line (ch 08 §6).</summary>
        void Radio()
        {
            if (!_artist.IsValid) return;
            string name = _artist.Name;
            Playback.StartRadio(new EntityUri(_artist.Id), outcome => Queue.RadioToast(outcome with { Name = name }));
        }
    }

    // ── 2.3 the token reads the host's decisions need ────────────────────────────────────────────────────────────────
    //
    // The host builds no presentation and reads no token (WVTH008); these are the few reads its DECISIONS make — the accent ladder's held / default rungs,
    // the theme epoch the accent follows, the decode scale of the hero photo's warm-up and reduced motion's choice of a scroll move — kept out of the host type.

    /// <summary>The last remembered page accent, else the default: the first paint never shows the default over a held colour.</summary>
    static ColorF HeldAccent() => Detail.HeldAccent ?? Tok.AccentDefault;

    /// <summary>The page accent before the first publish (the held colour for both inks).</summary>
    static Design.PageAccent InitialPageAccent()
        => new(Detail.HeldAccent ?? Tok.AccentTextPrimary, Detail.HeldAccent ?? Tok.AccentDefault, "");

    /// <summary>The page accent the page provides to its subtree, for a route.</summary>
    static Design.PageAccent PageAccentOf(ColorF accent, string routeKey) => new(accent, accent, routeKey);

    /// <summary>The epoch of the theme definition and its light/dark kind (themes plan X44): the accent re-derives when it moves.</summary>
    static int ThemeEpoch() => Tok.Epoch;

    /// <summary>The decode size for a hero photo's base size at the viewport's zoom scale.</summary>
    static int DecodePx(int basePx, float scale) => Design.ImageDecodeScale.For(basePx, scale);

    /// <summary>How a tab moves the page <paramref name="distance"/> DIP (signed) in a <paramref name="viewport"/>-high page. Without the structure's
    /// <see cref="Theming.SectionJump"/> (Classic, Zune): the glide the whole way (a jump under reduced motion), no fade. With it: a near section
    /// glides; a far one arrives from the jump's lead (the move's <c>MaxTravel</c>) with what shows fading in; under reduced motion every tab jumps
    /// (a lead of 0) and keeps the fade.</summary>
    static (ScrollMove Move, double MaxTravel, bool Fade) SectionMove(double distance, double viewport)
    {
        bool reduced = Design.Reduced;
        ScrollMove move = reduced ? ScrollMove.Immediate : ScrollMove.Glide;
        if (Theming.ThemeHost.Facts.Peek().Policies.PageMotion.SectionJump is not { } jump) return (move, double.PositiveInfinity, false);
        bool far = jump.IsFar(distance, viewport);
        double lead = reduced ? 0.0 : far ? jump.LeadFor(viewport) : double.PositiveInfinity;
        return (move, lead, far || reduced);
    }

    /// <summary>A far tab's fade (<see cref="PageHost.FadeSection"/>).</summary>
    static readonly EntranceCascade s_sectionFade = new(new EnterExit(Opacity: Design.Nav.SameKindEnterFrom),
        TransitionDynamics.Tween(Design.Nav.SameKindEnterMs, Easing.FluentDecelerate));

    /// <summary>How long a pivot click's hold on the spy lasts at most (ms): longer than the glide takes to park a far section, short enough that a wheel which
    /// takes over the scroll gets the spy back almost at once.</summary>
    const long SpyHoldMs = 700;

    /// <summary>The header's chrome grading, else the avatar's, else the header payload colour, else the ladder's
    /// held/default rungs (<see cref="Detail.AccentFor"/>). Both urls are watched HERE, inside the tracked
    /// effect, so either grading landing re-derives the accent.</summary>
    static ColorF AccentFor(Artist a)
    {
        if (!a.IsValid) return Detail.HeldAccent ?? Tok.AccentDefault;
        string? url = Controls.ArtUrl(a.PaletteImageId);
        string? avatar = Controls.ArtUrl(a.ImageId);
        if (url is { Length: > 0 }) _ = Palette.Watch(url).Value;
        if (avatar is { Length: > 0 } && !string.Equals(avatar, url, StringComparison.Ordinal)) _ = Palette.Watch(avatar).Value;
        return Detail.AccentFor(url, a.HeaderAccent, fallbackUrl: avatar);
    }
}
