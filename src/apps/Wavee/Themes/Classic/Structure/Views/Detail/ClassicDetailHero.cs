// ── Themes/Classic/Structure/Views/Detail/ClassicDetailHero.cs — Classic's vertical hero and its loading band (themes plan 6.1, T9a) ──────────────
//
// From `Entities\Detail.UI.Hero.cs`: THE VERTICAL HERO SYSTEM (ch 03 §0.3, §0.6-§0.8, §0.14-§0.18; W6-W9, W12-W14, W27-W28) — the expanded
// presentation and the 56-DIP context band with its scroll binds and input handoff (`HeroHost`), the hero's actions and attribution, and
// `HeroIdentitySkeleton`, the identity's own loading state (the hero shimmers in place; the list has no loading band, audit B7 r2).
//
// THE TRAVEL (`ShyStage`, Themes/Common). The hero form's own pieces go into the band as the page scrolls: the cover shrinks into the band's cover, the title becomes its
// first line, an album's meta its second, and Play comes along and turns into the band's word. The rest leaves; Find, Filter and Insights come in over the last DIPs.
//
// WHO CALLS WHAT. The TABLE (`Track.Table.cs`) owns the vertical list: it calls `Detail.Hero(spec, parts)` for item 0 (a plain box that the table
// pins with `Sticky(0)` and collapses with `Collapse`, around the `Detail.Hero` slot this file's `HeroTemplate` draws) and reads the hero's style
// from `StyleKeys.DetailHero` (`HeroStyle`: the list insets beside the rail and their motion; no loading band, the identity shimmers in place). This file never scrolls anything: the pieces follow the NEAREST scroller. Where
// nothing travels (reduced motion, a header not read yet, an open search) the expanded presentation slides away whole, the band reveals over the last 44 DIP of the collapse,
// and the chrome's engaged edge the table publishes (`CompactInteractive`) moves hit-testing between the two.
//
// THE THREE NUMBERS THAT MUST AGREE (D49). The skeleton's reserved band, the pre-measure collapse height and the loaded hero are all derived from
// ONE bucketed width (`BucketW`, once, at the top), ONE presence-flag set (`Detail.FlagsOf`) and ONE title plan (`VerticalLayout.TitleTypeFor` over
// the identity's title — pure, so all three agree whenever the title is known): the rules and the arithmetic stay core, this picture draws them.
//
// The band's own pieces (`BandTitle` / `BandByline` / `BandHairline` / `Pivot`) are `ClassicDetailBand`, its row is `ClassicShyBar`: the artist, profile and podcast
// pages have the same band.
//
// NAME NOTE: `Text`, `Skeleton` and `Config` are nested `Detail` classes; the aliases keep their short names here.

using System.Globalization;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Effects;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using BandLayout = Wavee.Detail.BandLayout;
using Config = Wavee.Detail.Config;
using FrameActions = Wavee.Detail.FrameActions;
using FrameSlots = Wavee.Detail.FrameSlots;
using HeroParts = Wavee.Detail.HeroParts;
using Identity = Wavee.Detail.Identity;
using RailArtistLine = Wavee.Detail.RailArtistLine;
using RailLayout = Wavee.Detail.RailLayout;
using Skeleton = Wavee.Detail.Skeleton;
using Text = Wavee.Detail.Text;
using VerticalLayout = Wavee.Detail.VerticalLayout;
using VerticalSpec = Wavee.Detail.VerticalSpec;

namespace Wavee.Themes.Classic;

internal static partial class ClassicDetailFrame
{
    // ══ 1. THE HERO ═══════════════════════════════════════════════════════════════════════════════════════════════════════

    static readonly LayoutTransition HeroGeometryMotion = new(
        TransitionChannels.Bounds, TransitionDynamics.Tween(280f, Easing.SmoothOut), SizeMode.ScaleCorrect);

    static readonly LayoutTransition HeroReflowMotion = new(
        TransitionChannels.Position | TransitionChannels.Size, TransitionDynamics.Tween(280f, Easing.SmoothOut),
        SizeMode.Reveal);

    /// <summary>The hero's loading band, the list's inset beside the columns form's rail and its ease, as the style the table reads
    /// (<see cref="StyleKeys.DetailHero"/>).</summary>
    public static readonly DetailHeroStyle HeroStyle = new() { ListInsets = ListInsets, InsetMotion = ClassicTierMotion.SizeReflow };

    /// <summary>The registered template of <see cref="ViewKeys.DetailHero"/>: the table's item 0 at every width (audit B9), ONE tree for both of the page's
    /// forms. The HERO form (the narrow page): the expanded presentation (artwork · eyebrow · title · rule · attribution · meta · pulse · chart · actions ·
    /// description, then the toolbar) and the 56-DIP context band, scroll-bound. The COLUMNS form: the rail (the same cover, eyebrow, title, meta and actions
    /// over the rail's own rows, in its own scroller) hanging below the list bar beside the rows, or the collapsed strip in its place; a page with no rail
    /// (Liked Songs) shows its head over the bar. The hero owns its flow hysteresis, so it is a small component; the props gate it on data (the spec) and on
    /// the reference of the table's pieces.</summary>
    public static Element HeroTemplate(DetailHeroProps p, in ViewContext ctx)
        => Embed.Comp(p, static () => new HeroHost());

    // ══ 1a. THE LIST'S INSET (the columns form's rail) ═════════════════════════════════════════════════════════════════════

    /// <summary>What the columns form's rail takes beside the rows: the expanded rail, or the collapsed strip and its grip's slot; a page with no rail keeps
    /// its list the head's inset inside the page gutter on both sides (its plates start 8 before the head's words, tuned Classic D16). The hero form has
    /// none. The aside is the frame's (beside the table), so the list's trail is the frame's too.</summary>
    static DetailListInsets ListInsets(DetailInsetQuery q)
    {
        if (q.Form != DetailForm.Columns) return default;
        float trail = AsideTrail(q);
        if (q.Columns?.TwoColumn is { } tc) return new DetailListInsets(RailLead(tc), trail);
        if (q.Columns?.Head is not null)
        {
            float inset = ClassicDetailLayout.HeadListInset(ClassicTiers.PageOf(q.Tiers).Gutter);
            return new DetailListInsets(inset, inset + trail);
        }
        return new DetailListInsets(0f, trail);
    }

    /// <summary>The rows' air before a docked aside, laid inside the list's scroller (the frame's list column runs to the hairline, so the scrollbar stands on
    /// the pane's edge): <see cref="ClassicDetailAside.ListTrail"/> while the aside is open; an aside that holds the insights alone follows their toggle
    /// (the frame's <c>AsideSlot</c>), and folded shut it leaves the rows <see cref="ClassicDetailAside.ListInset"/> at the page's edge.</summary>
    static float AsideTrail(DetailInsetQuery q)
    {
        if (q.Columns is not { Aside: { } aside } cols || ClassicDetailTiers.Of(q.Tiers).Aside is not { } g) return 0f;
        if (aside.Body is null && cols.Sheet is { Facts: not null } only && !only.Toggle.Open.Value) return g.ListInset;
        return g.ListTrail;
    }

    /// <summary>The rail's whole slot beside the rows: the expanded rail's live width, or the collapsed strip with its grip's slot.</summary>
    internal static float RailLead(DetailTwoColumnProps tc) => tc.Collapsed ? tc.CompactWidth + tc.CollapsedGripWidth : tc.RailWidth;

    /// <summary>The head's nominal height on a page with no rail (24 + 52 + 4 + 16 + 4): where the frame's insights sheet starts under it.</summary>
    internal static float HeadHeight => ClassicTiers.HeadTop + ClassicDetailLayout.HeadTitleLine + ClassicTiers.HeadMetaGap + ClassicDetailLayout.HeadMetaLine
                                       + ClassicDetailLayout.HeadPadBottom;

    // ══ 1b. THE HERO ═══════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The hero host: the one tree of both forms, and the hero form's stuck band.</summary>
    sealed class HeroHost : Component, IPropsHost
    {
        DetailHeroProps? _latest;
        readonly Signal<DetailHeroProps?> _props = new(null);
        readonly Action<RectF> _measure;
        readonly Action<RectF> _measureHead;

        // hysteresis state — plain fields, written in render (not signals: nothing re-renders off them). The TITLE keeps
        // none: its plan is a pure function of (bucketed width, flow, title), so it cannot disagree with its own lines.
        bool _rowFlow, _flowInit, _boundsSeen;
        float _lastMeasuredH;
        Detail.HeldLines _held;
        // The travel into the band: the pieces' boxes and their ways. The table pins and collapses the hero itself.
        readonly ShyStage _stage = new();

        public HeroHost()
        {
            _measure = Measure;
            _measureHead = MeasureHead;
        }

        public void ApplyProps(object props)
        {
            _latest = (DetailHeroProps)props;
            _props.Value = _latest;
        }

        /// <summary>The hero form's measure: its whole height (the table's collapse height).</summary>
        void Measure(RectF r)
        {
            if (r.H <= 1f) return;
            _boundsSeen = true;
            if (_latest?.Parts.Form == DetailForm.Columns) return;
            _stage.Grows(r.H);
            Report(r.H);
        }

        /// <summary>The columns form's measure: the list head's foot in the body, the PINNED head the chrome stands under (the rail hangs below it). It lands
        /// at its final place at once, while the body around it eases, so the chrome and the rows never wait on the ease.</summary>
        void MeasureHead(RectF r)
        {
            if (_latest?.Parts.Form != DetailForm.Columns) return;
            Report(r.Y + r.H);
        }

        void Report(float h)
        {
            if (h <= 1f) return;
            // Reported again whenever the table's own value disagrees (it keeps one per form), not only on a change here.
            if (MathF.Abs(h - _lastMeasuredH) <= 1f && MathF.Abs(h - (_latest?.Parts.HeroHeight ?? 0f)) <= 1f) return;
            _lastMeasuredH = h;
            _latest?.Parts.OnHeroMeasured?.Invoke(h);             // the table republishes its collapse height (hero form) or its pinned line (columns form)
        }

        public override Element Render()
        {
            _ = _props.Value;
            // The tiers this hero is drawn in (its root's facts, the signal its table reads), never the process's last window.
            var tiers = global::Wavee.Theming.TierContext.DrawnIn(UseContext(global::Wavee.Theming.ThemeFactsContext.Signal)).Value.Tiers;
            // A docked aside holds About this release (C-Album-Huge, contract 1.21): the rail leaves its release row out.
            bool asideDocked = UseContext(Detail.AsideDocked);
            var seen = UseRef(false);                              // a swap piece fades in only on a re-arrangement, never with the page's own entrance
            var swapIn = ClassicTierMotion.SwapEnter(seen.Value);
            seen.Value = true;
            var p = _latest!;
            var spec = p.Spec;
            var parts = p.Parts;
            var id = spec.Identity;
            _held.Note(id);
            bool columns = parts.Form == DetailForm.Columns;
            var tc = parts.Columns?.TwoColumn;
            bool railForm = columns && tc is not null;
            bool head = columns && tc is null;

            bool compactCanHit = parts.CompactInteractive.Value && !columns;   // subscribe: the stuck edge moves input ownership (the hero form's)

            // ── the hero form's flow off the raw width (hysteretic) ──
            float availW = parts.ColumnWidth > 0f ? parts.ColumnWidth : VerticalLayout.FallbackW;
            _rowFlow = VerticalLayout.RowFlow(availW, _rowFlow, _flowInit);
            if (parts.ColumnWidth > 0f) _flowInit = true;

            // ── THE TRAVEL: the pieces' ways into the band from where they are laid out now. The columns form has no band to go to, so nothing travels there and nothing
            //    of it ever counts as gone (the rail keeps its input however far the rows have scrolled) ──
            float heroH = parts.HeroHeight > 1f ? parts.HeroHeight : Detail.HeroBandHeight(spec, availW);
            float cd = VerticalLayout.CollapseDistance(heroH);
            string? byline = Text.Byline(id.OwnerName, id.Meta, id.Eyebrow);
            bool searching = !columns && parts.SearchField is not null && parts.SearchExpanded.Value;
            bool selecting = !columns && parts.SelectionBar is not null && parts.SelectionVisible.Value;
            ShyBar bar = ClassicShyBar.Geometry(availW, parts.CompactLeft, BandHoldsCover(parts, spec, availW), pivot: false);
            _stage.Drive(this, UseContext(ScrollCtx.Nearest), null, in bar, columns ? float.MaxValue : cd,
                columns || searching || id.HeaderPending ? null : stage => Brings(stage, spec, byline, VerticalLayout.BucketW(availW), selecting));
            bool travels = _stage.Travel is not null;

            // ── the body: [the identity slot | the list head], a row at the columns form (the rail hangs beside the bar), stacked otherwise ──
            float gutter = ClassicTiers.PageOf(tiers).Gutter;
            Element identity = Identity(p, tiers, columns, asideDocked, swapIn, _rowFlow, _boundsSeen, gutter, _stage, _held);
            Element listHead = new BoxEl
            {
                // Laid out at its final place and size from the commit (the slot beside it lands at once), so the list bar inside fits once; its picture
                // slides and reveals there.
                Key = "hero:list-head", Direction = 1, Grow = railForm ? 1f : 0f, Shrink = 0f, Basis = railForm ? 0f : float.NaN, MinWidth = 0f,
                Layout = ClassicTierMotion.Reflow, OnBoundsChanged = _measureHead,
                Children = [_stage.Leaves("hero:toolbar:way", ToolbarBlock(parts, columns, railForm, head, gutter))],
            };
            // Its height eases through real layout (the list head moves beside the rail or under the identity; a late row, a re-flow): the rows under the
            // hero ride it instead of jumping. Clipped while it eases in the hero form (the identity is revealed as it grows); the columns form's rail
            // hangs outside it on purpose and keeps painting.
            Element expanded = new BoxEl
            {
                Key = "hero:body", Direction = (byte)(railForm ? 0 : 1), AlignItems = railForm ? FlexAlign.Start : FlexAlign.Stretch, MinWidth = 0f,
                Animate = railForm ? ClassicTierMotion.HangingReflow : ClassicTierMotion.SizeReflow, OnBoundsChanged = _measure,
                Children = [identity, listHead],
            };

            // ── the STUCK BAND (the hero form's): typography and the small cover, NO fill (the offset model — the rows are clipped under it), and no hairline of its
            //    own: the list's chrome under it draws the one line ──
            float barFrom = VerticalLayout.CompactRevealStart(cd), barRise = Design.Reduced ? 0f : Spacing.XS;
            Element normalBand = ClassicShyBar.Row(_stage, in bar, BandOf(parts, spec, byline, _stage));

            // The selection arm swaps the band's CONTENT at the same 56 — the same band in another mode, not a plate.
            Element bandContent = normalBand;
            if (parts.SelectionBar is { } selectionBar)
            {
                var selectionVisible = parts.SelectionVisible;
                BoxEl selectionBand = new()
                {
                    Direction = 1, Width = availW, Height = BandLayout.Height,
                    Padding = new Edges4(parts.CompactLeft, 4f, parts.CompactLeft, 4f),
                    Justify = FlexJustify.Center, HitTestVisible = compactCanHit,
                    Children = [selectionBar],
                };
                // Over a head that travels the band's own pieces come one by one; the selection's commands come in whole.
                if (travels) selectionBand = selectionBand.Reveal(barFrom, cd - barFrom, barRise);
                bandContent = new BoxEl
                {
                    ZStack = true, Width = availW, Height = BandLayout.Height,
                    Children =
                    [
                        Flow.Show(() => !selectionVisible.Value, normalBand),
                        Flow.Show(() => selectionVisible.Value, selectionBand),
                    ],
                };
            }

            // Input ownership crosses WITH the band: it takes hits only once stuck, or piece by piece as the hero's own pieces hand over to it (ShyStage), and passes the
            // rest through. It lies UNDER the hero: what has come down to it is the hero's until the band's own takes over.
            // ── INSIGHTS SHEET (additive) ── the sheet has TWO entry points, the hero's own toolbar toggle and the band's word (`parts.BandVerbs`), and they are never both
            //    live: the toolbar has left, with its input, before the band's words come in.
            // The band exists in both forms (one tree) and is drawn only by the hero form's collapse: hidden, inert and unbound at the columns form.
            BoxEl compact = new()
            {
                Key = "hero:stuck-band", ZStack = true, Width = availW, Height = BandLayout.Height,
                HitTestVisible = travels || compactCanHit, HitTestPassThrough = true, Visible = !columns,
                Children = [bandContent],
            };
            BoxEl presentation = ZStack(expanded) with { Key = "hero:page", Direction = 1, HitTestVisible = travels || !compactCanHit };
            if (!columns && !travels)
            {
                // The hero slides away whole: it rides the scroll back out of the pinned hero (0 → −cd over the collapse), fades over the tail of it and stops eating
                // clicks at the band's edge.
                compact = compact.Reveal(barFrom, cd - barFrom, barRise);
                presentation = presentation.Parallax(0.0, cd, 0f, -cd).Fade(VerticalLayout.ExpandedFadeStart(cd), cd, 1f, 0f);
            }
            // The band hangs from a 0-tall slot: it never floors the item's height (the columns form's head is the 52 list bar; a crossing to the hero form
            // eases the item from there instead of stepping to the band's 56 first).
            return ZStack(new BoxEl { Key = "hero:band-slot", Direction = 1, Height = 0f, MinWidth = 0f, Children = [compact] }, presentation)
                with { Direction = 1, OnRealized = _stage.At!.Head };
        }

        /// <summary>What the hero form brings to the band: its cover and title, its meta line where that is all the band's byline says (an album; a list's says its owner
        /// first, so its lines leave and the byline comes in under the title), and Play, which turns into the band's word.</summary>
        ShyHead Brings(ShyStage stage, VerticalSpec spec, string? byline, float bw, bool selecting)
        {
            var id = spec.Identity;
            var plan = TitlePlan(FlagsOf(spec, _held), id.Title, bw, _rowFlow);
            bool docks = byline is not null && string.Equals(byline, id.Meta, StringComparison.Ordinal) && !id.MetaLoading && !id.MetaSettling && spec.Slots.Status is null;
            return new ShyHead(stage.WeighTitle(id.Title, TitleRun(id.Title, plan.Size), ClassicDetailBand.BandTitle(id.Title)), plan.LineHeight,
                byline is null ? default : !docks ? ShyRun.BarOnly
                    // The band's line is quieter, and a narrowed list's line counts what is found: the two are not one picture.
                    : stage.WeighFacts(byline, R.Type.TrackMeta(byline), ClassicDetailBand.BandByline(byline)) with { OtherFace = true })
            {
                HasFacts = docks, HasExtra = true, OwnButtons = true, ButtonsRide = true, Selecting = selecting, CoverFirst = !_rowFlow,
            };
        }

        /// <summary>Has the band room for the cover? Beside it the title keeps <see cref="ClassicShyBarRules.TitleRoom"/>. The words at its end are measured where they are
        /// laid out (they are the reader's language's), and estimated before that.</summary>
        bool BandHoldsCover(HeroParts parts, VerticalSpec spec, float width)
        {
            float ends = _stage.RestOf(ShyPiece.Extra) is { } verbs && _stage.RestOf(ShyPiece.BarPlay) is { } play ? play.Right - verbs.X
                : Detail.BandActionsClaim(Loc.Get(Strings.Detail.Filter.Find), Loc.Get(Strings.Detail.Filter.Short), Loc.Get(Strings.Detail.Play), spec.Insights is not null);
            return width - 2f * parts.CompactLeft - ends - BandLayout.ClusterGap - ClassicShyBarRules.Cover - ClassicShyBarRules.CoverGap >= ClassicShyBarRules.TitleRoom;
        }

        /// <summary>What the page puts in Classic's band (<see cref="ClassicShyBar"/>): the small cover, the title over the byline (the open search field in their place),
        /// Find, Filter and Insights, and Play as a word.</summary>
        static ClassicShyBar.Content BandOf(HeroParts parts, VerticalSpec spec, string? byline, ShyStage stage)
        {
            var id = spec.Identity;
            const float Edge = ClassicShyBarRules.Cover, Radius = ClassicShyBarRules.CoverRadius;
            return new ClassicShyBar.Content(id.Title, stage.ToTop)
            {
                Byline = byline, Radius = Radius,
                // The page's own small cover first: a generated one (Liked Songs' heart, a list's mosaic) has no image url.
                Cover = stage.Bar.Cover > 0f
                    ? spec.Slots.CompactCover?.Invoke(Edge) ?? Controls.ArtworkHandOver(id.CoverUrl, Edge, Edge, Radius, decodePx: ClassicShyBarRules.CoverDecode)
                    : null,
                Verbs = parts.BandVerbs, Search = parts.SearchField, Searching = parts.SearchExpanded,
                Play = ClassicShyBar.PlayWord(id.Subject, PlayOf(spec, parts)),
            };
        }

        /// <summary>The list bar's block: the hero form's (the rows' gutter either side, 8 over and 4 under the bar), the rail form's (8 over the bar, the
        /// rows' plate inset at its end: the two-column list bar's) or a head page's (the head's list inset either side). Spacers, so the bar glides
        /// between them.</summary>
        static Element ToolbarBlock(Detail.HeroParts parts, bool columns, bool railForm, bool head, float gutter)
        {
            float headInset = ClassicDetailLayout.HeadListInset(gutter);
            float lead = railForm ? 0f : head ? headInset : parts.CompactLeft;
            float trail = railForm ? Track.RowMetrics.RowInset : head ? headInset + Track.RowMetrics.RowInset : parts.CompactLeft;
            return new BoxEl
            {
                Key = "hero:toolbar", Direction = 1, MinWidth = 0f,
                Children =
                [
                    Air("hero:toolbar-top", VerticalLayout.ExpandedToolbarTopPad),
                    new BoxEl
                    {
                        Direction = 0, MinWidth = 0f,
                        Children =
                        [
                            Gutter("hero:toolbar-lead", lead),
                            // The table's list bar. On a facts page it carries the insights toggle itself (tuned Classic I1) — the PRE-STUCK half of the
                            // control: once the hero collapses the pinned band's word (§7) is the reachable one.
                            new BoxEl
                            {
                                Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
                                Children = [parts.Toolbar ?? new BoxEl { Height = VerticalLayout.ToolbarRowHeight }],
                            },
                            Gutter("hero:toolbar-trail", trail),
                        ],
                    },
                    Air("hero:toolbar-bottom", columns ? 0f : VerticalLayout.ExpandedToolbarBottomPad),
                ],
            };
        }
    }

    /// <summary>A run of vertical air whose height a crossing changes: a spacer that eases its height (a padding cannot ease). Empty space on a skeleton.</summary>
    static Element Air(string key, float height)
        => new BoxEl { Key = key, Height = height, MinHeight = 0f, Shrink = 0f, HitTestVisible = false, Layout = ClassicTierMotion.SizeReflow }.Skeletonized(false);

    /// <summary>A run of horizontal air whose width a crossing changes: a spacer that eases its width.</summary>
    static Element Gutter(string key, float width)
        => new BoxEl { Key = key, Width = width, MinWidth = 0f, Shrink = 0f, HitTestVisible = false, Layout = ClassicTierMotion.SizeReflow }.Skeletonized(false);

    // ══ 1c. THE IDENTITY (one tree: the hero form's artwork and rows, the rail, a head) ═══════════════════════════════════════

    /// <summary>The identity's slot in the hero: at the hero form the full-width padded block (the artwork beside or over the rows, the description under
    /// them); at the columns form the rail, laid out 0 tall at the rail's live width so it hangs below the list bar beside the rows (the table insets them
    /// by exactly that, <see cref="ListInsets"/>), in a box as tall as the list's viewport with its own scroller, or the collapsed strip in its place; on a
    /// page with no rail the head (the title and the meta line). ONE tree: the cover, the eyebrow, the title, the meta, the actions and the description are
    /// the same keyed nodes in every form, re-arranged (the cover's bounds tween, every row glides); what one form draws and the other does not (the rule
    /// and the hero's artist run; the rail's owner, artists, courtesy rows and release) enters and leaves on the declared swap fade. Each piece stands in its box of
    /// the <paramref name="stage"/> in both forms (<see cref="ShyStage"/>): they move at the hero form alone.</summary>
    static Element Identity(DetailHeroProps p, global::Wavee.Theming.TierFacts tiers, bool columns, bool asideDocked, EnterExit? swapIn, bool rowFlow,
        bool boundsSeen, float gutter, ShyStage stage, Detail.HeldLines held)
    {
        var spec = p.Spec;
        var parts = p.Parts;
        var id = spec.Identity;
        var cfg = spec.Config;
        var acts = spec.Actions;
        var slots = spec.Slots;
        var tc = parts.Columns?.TwoColumn;
        var rail = tc?.Rail;
        bool railForm = columns && tc is not null;
        bool collapsed = railForm && tc!.Collapsed;
        bool head = columns && tc is null;
        var detailTier = ClassicDetailTiers.Of(tiers);
        var railRec = detailTier.Rail;
        ColorF accent = spec.Accent();
        var f = FlagsOf(spec, held);

        // ── the hero form's geometry, off ONE bucketed width (D49: the skeleton and the collapse height read the same) ──
        float availW = parts.ColumnWidth > 0f ? parts.ColumnWidth : VerticalLayout.FallbackW;
        float bw = VerticalLayout.BucketW(availW);
        float pad = VerticalLayout.HeroPadFor(bw, rowFlow);
        float gap = VerticalLayout.HeroGapFor(bw, rowFlow);
        float art = VerticalLayout.ArtworkFor(bw, rowFlow);
        float contentW = VerticalLayout.ContentWidthFor(bw, rowFlow);
        var plan = TitlePlan(f, id.Title, bw, rowFlow);
        float identityGap = VerticalLayout.IdentityGapFor(bw, rowFlow, plan,
            f.Eyebrow, f.Attribution, f.Meta, pulse: f.Pulse, chart: f.Chart);
        LayoutTransition? glide = stage.Pinned ? null : HeroReflowMotion;

        // ── the rail's (the columns form): its live width, its cover (the column less the tier's side padding), the rung's title cap and clamp ──
        float railW = tc?.RailWidth ?? 0f;
        float railCover = RailCoverEdge(railW, railRec);
        float titleCap = rail?.TitleSize ?? 0f;
        int railDescLines = rail?.DescriptionLines ?? 0;
        var presence = PresenceOf(slots);
        bool blurb = (id.EditableMetadata && slots.Description is not null) || id.DescriptionHtml is { Length: > 0 };
        bool heart = cfg.Heart != HeartMode.None;
        var rr = RailLayout.RowsFor(cfg.Badges, id.Eyebrow.Length > 0 || held.Eyebrow, id.OwnerName is { Length: > 0 },
            id.Artists is { Count: > 0 } || held.Artists, id.Meta is { Length: > 0 } || id.MetaLoading, ClassicDetailKit.FixedActionCount(id, heart, acts), blurb, railDescLines,
            presence);

        var rows = new List<Element>(16);

        // ── the lead: the eyebrow (the rail shows it for TypeYear only, W27; the hero wherever the page has one) ──
        if (railForm ? rr.Eyebrow : !head && f.Eyebrow)
            rows.Add(Late("hero-eyebrow", stage.Lead("hero-eyebrow:way", ClassicDetailKit.RowWords(held.Eyebrow, VerticalLayout.EyebrowRowHeight, id.Eyebrow.Length == 0 ? null
                : ClassicDetailKit.EyebrowRun(id.Eyebrow) with { Width = railForm ? railCover : float.NaN })), swapIn, stage));
        // The rail's owner row, before the title. A page's own attribution builder is the hero's attribution too: one node that moves (after the rule at
        // the hero form); the default owner block is the rail's alone (the hero's default is the owner run).
        bool pageAttribution = slots.Attribution is not null && id.Kind != DetailKind.Album;
        if (railForm && rr.Owner)
        {
            if (pageAttribution) rows.Add(Late("hero-attribution", stage.Words("hero-attribution:way", slots.Attribution!(railCover)), swapIn, stage));
            else rows.Add(Late("rail:owner", OwnerBlock(id, railCover), swapIn, stage));
        }

        // ── the title: ONE node. The hero's plan (one size per bucketed width), the rail's (the rung is its cap), or the head's display face in its fixed
        //    52 line box; drawn exactly, wrapping freely, ellipsised only past the pathological cap ──
        Element title;
        TextEl titleRun;
        if (head) title = titleRun = R.Type.SurfaceDisplay(id.Title) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };
        else
        {
            var titlePlan = railForm ? VerticalLayout.RailTitleTypeFor(railCover, titleCap, id.Title) : plan;
            float titleW = railForm ? railCover : plan.WrapWidth;
            titleRun = TitleRun(id.Title, titlePlan.Size);
            title = slots.Title is { } edit ? stage.Edits(edit(titlePlan.Size, float.NaN)) : titleRun with { Width = titleW, MaxWidth = titleW };
        }
        rows.Add(Block("hero-title", stage.Title("hero-title:way", titleRun, new BoxEl
        {
            Direction = 1, MinWidth = 0f, Height = head ? ClassicDetailLayout.HeadTitleLine : float.NaN, Children = [title],
        }), stage));

        // ── the hero form's rule and artist run (the rail's artists are its own line, after the title) ──
        if (!columns)
        {
            rows.Add(Swap("hero-rule", stage.Words("hero-rule:way", Controls.AccentRule(accent)), swapIn, stage));
            if (f.Attribution)
                rows.Add(Late("hero-attribution", stage.Words("hero-attribution:way", ClassicDetailKit.RowWords(held.Artists, ClassicDetailLayout.AttributionLine,
                    held.Artists && id.Artists is not { Count: > 0 } ? null : HeroAttribution(id, slots, contentW, accent))), swapIn, stage));
        }
        if (railForm && rr.Artists)
            rows.Add(Late("rail:artists", ClassicDetailKit.RowWords(held.Artists, RailArtistLine.ReservedHeight(railCover), id.Artists is { Count: > 0 } billed
                ? slots.Attribution?.Invoke(railCover) ?? BilledArtists(billed, railCover) : null), swapIn, stage));

        // ── the meta: ONE node in every form. While a find or a filter narrows the list it reads "3 of 48 songs · 11 min (filtered)" (tuned Classic D4) —
        //    its own component, so a keystroke re-renders one line ──
        if (railForm ? rr.Meta : head || f.Meta)
        {
            float metaW = railForm ? railCover : float.NaN;
            float metaMax = railForm || head ? float.NaN : contentW;
            int metaLines = head ? 1 : 2;
            var shown = rail?.Shown ?? parts.Columns?.Head?.Shown;
            rows.Add(Late("hero-meta", stage.Facts("hero-meta:way", new BoxEl
            {
                Direction = 1, MinWidth = 0f, Height = head ? ClassicDetailLayout.HeadMetaLine : float.NaN,
                Children =
                [
                    shown is { } count
                        ? Embed.Comp(new RailMetaProps(id, metaW, metaMax, metaLines), () => new RailMetaLine(count))
                        : MetaLine(id, metaW, metaMax, metaLines),
                    // The page's status under the meta while it has one (Local Files' first scan, #240 S4): inside the meta's row, so the column's gap
                    // never comes and goes with it (a gap cannot ease).
                    .. !head && slots.Status is { } status ? new[] { StatusRow("hero-status", status(railForm ? railCover : contentW, false)) } : [],
                ],
            }, passed: true), swapIn, stage));
        }

        // ── the status rows: the daylist's pulse, the chart's news (one node each in both forms) ──
        if ((railForm ? id.DaylistExpiresAtMs > 0 : !head && f.Pulse) && slots.Pulse is { } pulse)
            rows.Add(Late("hero-pulse", stage.Words("hero-pulse:way", pulse(), passed: true), swapIn, stage));
        if (railForm ? id.ChartNewEntries > 0 : !head && f.Chart) rows.Add(Late("hero-chart", stage.Words("hero-chart:way", ChartCaption(id, slots), passed: true), swapIn, stage));

        // ── the actions: ONE row in both forms (the Play split, then Shuffle · the heart · Share · More in one wrap, the window tier's targets); the rail
        //    breaks after the split where its tier says (C-Album-Small) ──
        if (!head)
        {
            float target = detailTier.Target;
            Element primary = stage.Play("vhero-play:way", ClassicDetailKit.PlaySplit(id.Subject, spec.Accent, PlayOf(spec, parts), target));
            float topMargin = railForm ? RailLayout.CtaTopMargin : Spacing.XS;
            BoxEl actions = ClassicDetailKit.ActionRow("vhero-actions", primary,
                ClassicDetailKit.FixedActions("vhero-", id, heart, acts, spec.Accent, MathF.Max(RailLayout.FabSize, target)),
                topMargin, railForm && railRec.BreakAfterPrimary ? railCover : 0f, group => stage.Other("vhero-actions:way", group));
            rows.Add(Block("hero-actions", stage.Holds(stage.Pinned ? actions with { Layout = null } : actions), stage));
        }

        // ── the rail's courtesy rows: the countdown, About this release (the band under the rows holds them at the hero form) ──
        if (railForm)
        {
            if (id.UpcomingAtUnixSeconds > 0 && slots.PreRelease is { } pre) rows.Add(Late("rail:prerelease", pre(), swapIn, stage));
            // Release facts arrive after the frame: the late panel keeps out of the rows' shove (ClassicDetailKit.ReleaseRow).
            if (!asideDocked && cfg.Badges == BadgeStyle.TypeYear && slots.ReleasePanel is { } release)
                rows.Add(ClassicDetailKit.ReleaseRow("rail:release", release(false)) with
                {
                    Enter = swapIn, Exit = ClassicTierMotion.SwapFade, Transition = ClassicTierMotion.SwapFadeMotion,
                });
        }

        // ── the description: one node, under the artwork row (the hero form: 13 at the hero's clamp; the rail: 12 at the rung's) ──
        Element? description = null;
        if (railForm ? railDescLines > 0 : !head)
        {
            float descW = railForm ? railCover : VerticalLayout.DescriptionWidthFor(bw, rowFlow);
            int descLines = railForm ? railDescLines : VerticalLayout.DescriptionMaxLines(rowFlow);
            float descSize = railForm ? RailDescriptionSize : HeroDescriptionSize;
            if (id.EditableMetadata && slots.Description is { } editDescription)
                description = stage.Edits(editDescription(descW));
            else if (id.DescriptionHtml is { Length: > 0 } html)
                // Clamped with the inline "… More" the engine shows only when the body overflows, and the whole text on hover while collapsed (fullTextTip).
                description = Controls.ExpandableRichText(html, descSize, Tok.TextSecondary, accent, descW, descLines,
                                                          id.Subject.Text, DetailVerbs.NavigateKey, fullTextTip: true);
        }

        // ── the artwork row: the cover BESIDE the rows (the hero's row flow) or OVER them (the stacked hero, the rail); a head has no cover. The page's
        //    ANCHOR: no entrance, no morph — its bounds tween from the top-left, so its corner stays pinned to the title's top across a re-arrangement ──
        float coverEdge = railForm ? railCover : art;
        int decodePx = railForm ? RailCoverDecodePx : VerticalLayout.ArtworkDecodePx(art, boundsSeen);
        var rowKids = new List<Element>(2);
        if (!head)
            // Its place glides and fades with the form; the cover in it eases its own size, and goes its way into the band (three boxes: one motion each).
            rowKids.Add(stage.Holds(new BoxEl
            {
                Key = "hero:cover-place", Shrink = 0f, Layout = glide, Enter = swapIn, Exit = ClassicTierMotion.SwapFade,
                Children =
                [
                    stage.Cover("hero:cover:way", ClickableCover(new BoxEl
                    {
                        Key = "hero:cover",
                        Width = coverEdge, Height = coverEdge, Shrink = 0f,
                        Corners = CornerRadius4.All(Radii.Card), Shadow = Elevation.Card, ClipToBounds = true,
                        Animate = HeroGeometryMotion, TransformOriginX = 0f, TransformOriginY = 0f,
                        Draggable = acts.CoverDrag is { } drag ? Drag.Source(drag) : null,
                        Children = [slots.Cover?.Invoke(coverEdge)
                            ?? Controls.Artwork(id.CoverUrl, coverEdge, coverEdge, Radii.Card, decodePx: decodePx, saturation: 1.18f)],
                    }, acts.CoverClick)),
                ],
            }));
        bool besideCover = !columns && rowFlow;
        // AlignItems Stretch (+ a definite width when stacked) is load-bearing: the action row WRAPS, and a wrap needs a definite width to wrap against.
        rowKids.Add(stage.Holds(new BoxEl
        {
            Key = "hero:rows", Direction = 1, AlignItems = FlexAlign.Stretch, MinWidth = 0f,
            Gap = railForm ? railRec.Gap : head ? ClassicTiers.HeadMetaGap : identityGap,
            Width = railForm ? railCover : head || besideCover ? float.NaN : contentW,
            Grow = besideCover ? 1f : 0f, Basis = besideCover ? 0f : float.NaN,
            MinHeight = columns ? 0f : VerticalLayout.IdentityMinHeightFor(bw, rowFlow),
            Layout = glide,
            Children = rows.ToArray(),
        }));
        // Stacked ↔ row ↔ the rail's column is the SAME children in the same order: the re-arrangement animates as one gesture.
        Element artRow = stage.Holds(new BoxEl
        {
            Key = "hero:art-row", Direction = (byte)(besideCover ? 0 : 1), Gap = railForm ? railRec.Gap : head ? 0f : gap,
            AlignItems = head ? FlexAlign.Stretch : FlexAlign.Start, MinWidth = 0f,
            Animate = glide,
            Children = rowKids.ToArray(),
        });

        Element column = stage.Holds(new BoxEl
        {
            Key = "hero:column", Direction = 1, MinWidth = 0f, Width = railForm ? railW : float.NaN, Shrink = railForm ? 0f : 1f,
            Padding = railForm ? railRec.Padding
                : head ? new Edges4(gutter, ClassicTiers.HeadTop, gutter, ClassicDetailLayout.HeadPadBottom)
                : new Edges4(pad, pad, pad, VerticalLayout.HeroBottomPad),
            Animate = glide,
            Children = description is null
                ? [artRow]
                : [artRow, Late("hero-description", stage.Words("hero-description:way", description.Value, passed: true), swapIn, stage) with
                    {
                        Margin = new Edges4(0f, railForm ? railRec.Gap : VerticalLayout.DescriptionGapFor(rowFlow), 0f, 0f),
                    }],
        });
        // The identity's loading state: the header shimmers it whole until it has answered, cross-dissolving once (the rail's rows at the columns form, the
        // hero's at the hero form). The hero list mounts at once (no loading band, audit B7 r2), so this is the head's one loading state, and the swap EASES
        // its height (SmoothResize): rows the data brings (a second title line, the description) open with the chrome and the rows riding them, never a
        // jump. One boundary in every form, so the column never re-parents.
        Func<bool> pending = rail?.Pending ?? s_false;
        Element region = new SkelRegionEl(
            Pending: pending, Failed: s_false,
            Content: () => column,
            ShimmerSource: railForm
                ? () => RailSkeletonColumn(id, cfg, acts, railW, railRec, titleCap, railDescLines)
                : () => HeroIdentitySkeleton(spec, availW, rowFlow, tiers),
            OnFailed: null, Reveal: SkelReveal.FadeOnly, Style: Design.Skeleton, Group: null, SmoothResize: true);

        // The rail's own scroller (the last resort once its text has given): as tall as the list's viewport at the columns form, so what the rail holds past
        // the fold stays reachable; at the hero form it is a plain column on the same nodes (Scrolls: the list carries the hero, its scroll moves the pieces, and nothing
        // clips one on its way). The collapsed strip stands in its place while the rail is collapsed (its fill is the frame's ground, as the rail's is).
        Element body;
        if (collapsed)
        {
            float stripCover = CompactCover(tc!.CompactWidth);
            Action expand = tc.CompactRail?.Expand ?? s_noop;
            body = CompactRailStrip(id.Title, tc.CompactWidth, expand, new SkelRegionEl(
                Pending: tc.CompactRail?.Pending ?? s_false, Failed: s_false,
                Content: () => CompactRailIdentity(id, slots, stripCover, expand),
                ShimmerSource: () => CompactRailSkeleton(id.CoverUrl, stripCover),
                OnFailed: null, Reveal: SkelReveal.FadeOnly, Style: Design.Skeleton, Group: null, SmoothResize: false), fill: false)
                with { Key = "hero:strip", Enter = swapIn, Exit = ClassicTierMotion.SwapFade };
        }
        else
            body = Ui.ScrollView(region) with
            {
                Key = "hero:identity-scroll", ContentSized = true, Shrink = 1f, MinHeight = 0f, Grow = railForm ? 1f : 0f, Scrolls = railForm,
                ScrollKey = "hero:identity:" + id.Subject.Text,
            };
        var viewportH = parts.ViewportHeight;
        Prop<float> frameH = railForm && viewportH is not null ? Prop.Of(() => (float)viewportH.Value) : float.NaN;
        return new BoxEl
        {
            // The slot's size lands at once (the list head beside it then lays out at its final width from the commit, so the list bar fits once); its rows
            // glide inside it.
            Key = "hero:rail", Direction = 0, Shrink = 0f, MinWidth = 0f, Layout = ClassicTierMotion.Shove,
            Width = railForm ? RailLead(tc!) : float.NaN, Height = railForm ? 0f : float.NaN,
            Children =
            [
                new BoxEl
                {
                    // CLIPS (bug B): the cover takes an explicit square of the rail's edge; while a split settles a width that has not caught up must not paint over
                    // the list's lanes, and at the hero form a rail's row on its way out must not paint over the rows (what travels goes up, inside the hero). The
                    // resist cue fades it (paint-bound: the cue never re-renders the rail).
                    Key = "hero:rail-frame", Direction = 1, MinWidth = 0f, MinHeight = 0f,
                    Width = railForm ? (collapsed ? tc!.CompactWidth : railW) : float.NaN,
                    Grow = railForm ? 0f : 1f, Shrink = railForm ? 0f : 1f, Basis = railForm ? float.NaN : 0f,
                    Height = frameH, ClipToBounds = true,
                    Opacity = railForm ? tc!.RailOpacity : 1f,
                    Children = [body],
                },
                // The collapsed grip's 20-DIP slot (the grip itself is the frame's seam layer, over the list, in both arms).
                new BoxEl { Key = "hero:grip-slot", Width = collapsed ? tc!.CollapsedGripWidth : 0f, Shrink = 0f, HitTestVisible = false },
            ],
        };
    }

    /// <summary>The description's size: the hero's 13, the rail's 12.</summary>
    const float HeroDescriptionSize = 13f, RailDescriptionSize = 12f;

    static readonly Action s_noop = static () => { };

    /// <summary>The rows the hero form draws: the identity's, and the lines <paramref name="held"/> for words still on their way.</summary>
    static Detail.HeroFlags FlagsOf(VerticalSpec spec, Detail.HeldLines held)
    {
        var f = Detail.FlagsOf(spec);
        return f with { Eyebrow = f.Eyebrow || held.Eyebrow, Attribution = f.Attribution || held.Artists };
    }

    /// <summary>The hero form's title at one bucketed width: the size it is drawn at, its line box, its lines.</summary>
    static VerticalLayout.TitleTypePlan TitlePlan(Detail.HeroFlags f, string title, float bw, bool rowFlow)
        => VerticalLayout.TitleTypeFor(bw, rowFlow, title, eyebrow: f.Eyebrow, attribution: f.Attribution, meta: f.Meta, pulse: f.Pulse, chart: f.Chart);

    /// <summary>The title's run at <paramref name="size"/>: what the hero and the rail draw (at their measure), and what the travel weighs against the band's.</summary>
    static TextEl TitleRun(string title, float size) => R.Type.DetailHero(title) with
    {
        Size = size, Weight = 600,
        // CLEARED: the natural line box of the size drawn (the plan's LineHeight is that same number).
        LineHeight = float.NaN,
        // WRAPS freely: the cap is the pathological-length guard, never the plan's line count.
        Wrap = TextWrap.WrapWholeWords, MaxLines = VerticalLayout.TitleLineCap,
        Trim = TextTrim.CharacterEllipsis, Color = Tok.TextPrimary,
    };

    /// <summary>The page's Play: the head's split and the band's word are one control.</summary>
    static Action PlayOf(VerticalSpec spec, HeroParts parts)
        => spec.PlayAll ?? parts.Columns?.TwoColumn?.Rail?.Play ?? DetailVerbs.PlayContext(spec.Identity.Subject);

    /// <summary>The page's status row (Local Files' first scan, #240 S4), the last part of the meta's row (its air above is a padding inside it: the column's
    /// gap never comes and goes with it). It fades up and leaves on the swap fade; the meta's row eases its height and the rows under it glide (GrowShove).</summary>
    static BoxEl StatusRow(string key, Element child) => new()
    {
        Key = key, Direction = 1, MinWidth = 0f, Padding = new Edges4(0f, RailLayout.Gap, 0f, 0f),
        Enter = ClassicDetailKit.FadeUp, Exit = ClassicTierMotion.SwapFade, Children = [child],
    };

    /// <summary>A keyed identity row present in both forms: the row shove, its height eased where the form re-measures it (not while the head's pieces stand in the
    /// band: a glide of the row they are laid out in would carry them out of it).</summary>
    static BoxEl Block(string key, Element child, ShyStage stage) => stage.Holds(new BoxEl
    {
        Key = key, Direction = 1, MinWidth = 0f, Layout = stage.Pinned ? null : ClassicDetailKit.GrowShove, Children = [child],
    });

    /// <summary>A keyed identity row that can arrive late (it fades up), and that one form may not draw (it leaves on the swap fade; a re-arrangement brings
    /// it in on the same fade).</summary>
    static BoxEl Late(string key, Element child, EnterExit? swapIn, ShyStage stage) => Block(key, child, stage) with
    {
        Enter = swapIn ?? ClassicDetailKit.FadeUp, Exit = ClassicTierMotion.SwapFade,
    };

    /// <summary>A keyed row of one form only that arrives with its page (the hero's rule): it enters and leaves on the declared swap fade, with no entrance
    /// of its own when the page first draws it.</summary>
    static BoxEl Swap(string key, Element child, EnterExit? swapIn, ShyStage stage) => Block(key, child, stage) with { Enter = swapIn, Exit = ClassicTierMotion.SwapFade };

    /// <summary>The hero attribution — THREE arms in precedence order after the page's own slot: the collaborator pile
    /// (width-keyed), the owner run, the billed-artist accent spans (NoWrap, one line, ", " joined).</summary>
    static Element HeroAttribution(Identity id, FrameSlots slots, float contentW, ColorF accent)
    {
        if (slots.Attribution is { } attribution && id.Kind != DetailKind.Album) return attribution(contentW);
        if (id.Collaborators is { Count: > 0 } collaborators && Text.ShowCollaborators(collaborators.Count, id.Collaborative))
            return new BoxEl
            {
                Key = "pl-collab:" + ((int)contentW).ToString(CultureInfo.InvariantCulture),
                Direction = 0, AlignItems = FlexAlign.Center, MaxWidth = contentW,
                Children = [Controls.FacePile(collaborators)],
            };
        if (id.OwnerName is { Length: > 0 } owner)
        {
            var ownerText = new TextEl(owner)
            {
                Size = ClassicDetailLayout.AttributionSize, LineHeight = ClassicDetailLayout.AttributionLine, Weight = 600, Color = Tok.TextSecondary,
                MaxWidth = contentW, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
            };
            // The owner opens their profile (#161) — a text link (accent on hover), inert when the owner has no uri.
            Action? openProfile = DetailVerbs.OpenOwner(id.Owner, owner);
            if (openProfile is null) return ownerText;
            return new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f, MaxWidth = contentW,
                Role = AutomationRole.Hyperlink, Focusable = true, Cursor = CursorId.Hand, OnClick = openProfile,
                Children = [ownerText with { HoverColor = Tok.AccentTextPrimary, BrushTransitionMs = Design.Motion.Faster }],
            };
        }
        var artists = id.Artists;
        // No names yet (a head still loading holds its kind's artists line, Detail.FlagsOf): the line's box, empty, so the names fade into it (audit B7).
        if (artists is not { Count: > 0 }) return new BoxEl { Height = ClassicDetailLayout.AttributionLine };
        var spans = new TextSpan[artists.Count * 2 - 1];
        int at = 0;
        for (int i = 0; i < artists.Count; i++)
        {
            if (i > 0) spans[at++] = new TextSpan(", ");
            var face = artists[i];
            spans[at++] = new TextSpan(face.Name, Weight: 600, Color: accent, OnClick: face.OnClick);
        }
        return new SpanTextEl(spans)
        {
            Size = ClassicDetailLayout.AttributionSize, LineHeight = ClassicDetailLayout.AttributionLine, Color = Tok.TextSecondary,
            MaxWidth = contentW, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
        };
    }

    // ══ 4. THE IDENTITY, LOADING ═══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The hero form's identity, loading: the padded [artwork | rows] block and the description's lines, the loaded identity's own boxes at its
    /// sizes (the hero's own pending region's shimmer source while the page's header has not answered).</summary>
    static Element HeroIdentitySkeleton(VerticalSpec spec, float w, bool rowFlow, global::Wavee.Theming.TierFacts tiers)
    {
        float bw = VerticalLayout.BucketW(w);
        var f = Detail.FlagsOf(spec);
        var id = spec.Identity;
        float pad = VerticalLayout.HeroPadFor(bw, rowFlow);
        float gap = VerticalLayout.HeroGapFor(bw, rowFlow);
        float art = VerticalLayout.ArtworkFor(bw, rowFlow);
        float contentW = VerticalLayout.ContentWidthFor(bw, rowFlow);
        float descW = VerticalLayout.DescriptionWidthFor(bw, rowFlow);
        var plan = VerticalLayout.TitleTypeFor(bw, rowFlow, id.Title,
            eyebrow: f.Eyebrow, attribution: f.Attribution, meta: f.Meta, pulse: f.Pulse, chart: f.Chart);
        float identityGap = VerticalLayout.IdentityGapFor(bw, rowFlow, plan,
            f.Eyebrow, f.Attribution, f.Meta, pulse: f.Pulse, chart: f.Chart);

        var blocks = new List<Element>(8);
        if (f.Eyebrow) blocks.Add(Bar(Skeleton.BarWidth(contentW, Skeleton.EyebrowFraction), VerticalLayout.EyebrowRowHeight));
        blocks.Add(Lines(plan.WrapWidth, plan.LineHeight, plan.Lines, Skeleton.TitleLastLineFraction));
        blocks.Add(new BoxEl
        {
            Width = Skeleton.RuleWidth, Height = Skeleton.RuleHeight, AlignSelf = FlexAlign.Start,
            Margin = new Edges4(0f, Skeleton.RuleGap, 0f, 0f), Corners = CornerRadius4.All(Skeleton.RuleRadius),
        });
        // A list's attribution is its owner block, reserved at the block's own height (the 24 portrait and the name in ClassicPlaylistLayout.OwnerRowHeight:
        // the 16-DIP text bar it shimmered as left the actions 16 high, audit B7 r2); any other kind's is the one text line.
        if (f.Attribution)
            blocks.Add(id.Kind == DetailKind.Playlist && spec.Slots.Attribution is not null
                ? new BoxEl
                {
                    Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, Height = ClassicPlaylistLayout.OwnerRowHeight,
                    Children =
                    [
                        new BoxEl { Width = ClassicPlaylistLayout.OwnerAvatar, Height = ClassicPlaylistLayout.OwnerAvatar, Shrink = 0f,
                                    Corners = CornerRadius4.All(ClassicPlaylistLayout.OwnerAvatar / 2f) },
                        Bar(Skeleton.BarWidth(contentW, Skeleton.AttributionFraction), VerticalLayout.AttributionRowHeight),
                    ],
                }
                : Bar(Skeleton.BarWidth(contentW, Skeleton.AttributionFraction), VerticalLayout.AttributionRowHeight));
        if (f.Meta) blocks.Add(Bar(Skeleton.BarWidth(contentW, Skeleton.MetaFraction), VerticalLayout.MetaRowHeight));
        if (f.Pulse) blocks.Add(Bar(Skeleton.BarWidth(contentW, Skeleton.PulseFraction), VerticalLayout.PulseRowHeight));
        if (f.Chart) blocks.Add(Bar(Skeleton.BarWidth(contentW, Skeleton.ChartFraction), VerticalLayout.ChartRowHeight));
        blocks.Add(SkeletonActionRow(spec, ClassicDetailTiers.Of(tiers).Target));

        Element identity = new BoxEl
        {
            Direction = 1, Gap = identityGap, AlignItems = FlexAlign.Stretch,
            Width = rowFlow ? float.NaN : contentW,
            Grow = rowFlow ? 1f : 0f, Basis = rowFlow ? 0f : float.NaN, MinWidth = 0f,
            MinHeight = VerticalLayout.IdentityMinHeightFor(bw, rowFlow),
            Children = blocks.ToArray(),
        };

        // The REAL preview cover when one is known (the same 256 bucket the unmeasured hero asks for), exempted from the
        // deriver with a self-override; else the plain reserved card — the page SUBJECT's own shape, the rail's
        // skeleton cover (Detail.UI.cs) at the hero's edge.
        Element hero = new BoxEl
        {
            Direction = rowFlow ? (byte)0 : (byte)1, Gap = gap, AlignItems = FlexAlign.Start,
            Children = [SkeletonCover(id.CoverUrl, art), identity],
        };
        return new BoxEl
        {
            Direction = 1, Padding = new Edges4(pad, pad, pad, VerticalLayout.HeroBottomPad),
            Children = f.Description
                ? [hero, Lines(descW, VerticalLayout.DescriptionLineHeight,
                      VerticalLayout.DescriptionMaxLines(rowFlow), Skeleton.DescriptionLastLineFraction) with
                      { Margin = new Edges4(0f, VerticalLayout.DescriptionGapFor(rowFlow), 0f, 0f) }]
                : [hero],
        };
    }

    static Element Bar(float width, float height) => new BoxEl
    {
        Width = width, Height = height, Corners = CornerRadius4.All(Skeleton.BarRadius),
    };

    /// <summary>N stacked runs at the measure, the last one short — zero gap (the run's own line height is the spacing).</summary>
    static BoxEl Lines(float measure, float lineHeight, int lines, float lastFraction)
    {
        int count = Skeleton.LineCount(lines);
        var kids = new Element[count];
        for (int i = 0; i < count; i++) kids[i] = Bar(Skeleton.LineWidth(measure, i, lines, lastFraction), lineHeight);
        return new BoxEl { Direction = 1, Gap = 0f, Children = kids };
    }

    /// <summary>The hero's action row while loading (tuned Classic X2): the loaded row's own shape, the Play split then exactly the buttons
    /// <see cref="ClassicDetailKit.FixedActions"/> will lay out for this page (<see cref="ClassicDetailKit.FixedActionCount"/>), in the same
    /// wrapping row. It used to reserve four squares on every page, one too many where the heart or Share is dropped.</summary>
    static Element SkeletonActionRow(VerticalSpec spec, float target)
    {
        float fab = MathF.Max(RailLayout.FabSize, target), h = MathF.Max(Controls.ButtonHeight, target);
        var fabs = new Element[ClassicDetailKit.FixedActionCount(spec.Identity, spec.Config.Heart != HeartMode.None, spec.Actions)];
        for (int i = 0; i < fabs.Length; i++)
            fabs[i] = new BoxEl { Width = fab, Height = fab, Shrink = 0f, Corners = Radii.ControlAll };
        Element split = new BoxEl
        {
            // The loaded split's own shape at the tier's height (both halves grow by what the height adds).
            Width = ClassicDetailTiers.PlaySplitWidthFor(h), Height = h, Shrink = 0f,
            Corners = Radii.ControlAll, Margin = new Edges4(0f, 0f, RailLayout.SplitTrail, 0f),
        };
        return ClassicDetailKit.ActionRow("vhero-skel-actions", split, fabs, Spacing.XS);
    }

}
