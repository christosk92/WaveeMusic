// ── Themes/Classic/Structure/Views/Pages/ClassicArtistPage.cs — Classic's `Pages.Artist` (themes plan 6.1, T10b1) ──────────────────
//
// From `Entities\Artist.Page.cs` (`PageHost.Render`, `Compose`, `Magazine`, `PageShimmer`, `MagazineShimmer`): the render half of the artist page.
//
//   Pages.Artist
//   └─ Ctx.Provide(Design.AccentCtx = the page accent) ▸ Ctx.Provide(LazyScroll = the scroll offset)
//      └─ Column  Key=artist-page:<route>  OnBoundsChanged = the host's measure
//         ├─ the shell-tint claim (a zero-size leaf the host built)
//         └─ ScrollView  Key=artist-scroll:<route>  (EdgeCues None: the band itself is the occlusion cue)
//            └─ keyed child artist-body:<scope epoch>
//               └─ SkelRegionEl (Reveal.Soft, Group null: the chart's inner region must not join this one)
//                  ├─ Content  ZStack [ the blend wash,
//                  │                    Column [ the head (`ClassicArtistHead`: pinned, its hero travels into the band; at Huge over the 56 section row) ·
//                  │                             magazine clipped at the band [ divider · the capped column ] ] ]
//                  └─ Shimmer  the SAME hero over a placeholder, the divider, the magazine's skeleton
//
// THE CLIP IS THE CONTRACT: the band paints nothing, so no CONTENT may render into its 56 DIP — the magazine is cut at the line, and its cut is feathered exactly while
// its clip is engaged (`EdgeFadeSpec.WhileStuck`; nothing is softened at rest). The wash is not content: it fills the page from its top, under the photograph too, which
// fades as it leaves, and scrolls away under the band.
//
// What the view does NOT own: the demands, the readiness, the section plan and the pivot's membership, the hero metrics' hysteresis, the accent, the scroll
// spy and its anchors (the host hands each pivot destination's `OnRealized`), the tint claim, and the Play / Shuffle / Radio decisions. One
// `ArtistHeroMetrics` per render feeds the hero, the band's gutter, the magazine's gutter and the wash (ch 08 §9 inconsistency #1), and ONE column inset
// (`ClassicArtistLayout.ColumnInset`: the gutter plus half of what the page's measure leaves) aligns the hero's copy, the band, the section row and the
// magazine, so at 4K the copy stands on the same edge as Top tracks.

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Effects;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's artist page.</summary>
internal static class ClassicArtistPage
{
    static readonly string[] s_secKeys = SectionKeys("sec:");
    static readonly string[] s_anchorKeys = SectionKeys("anchor:");

    static string[] SectionKeys(string prefix)
    {
        var keys = new string[ArtistSections.Count];
        for (int i = 0; i < keys.Length; i++) keys[i] = prefix + ArtistSections.Key((ArtistSection)i);
        return keys;
    }

    /// <summary>The registered template of <see cref="ViewKeys.ArtistPage"/>.</summary>
    public static Element Template(ArtistPageProps p, in ViewContext ctx)
    {
        // The tier records (TC6): the page's (the magazine's measure, the chart's columns and share, the shelves' fit) and the hero's form for the metrics the
        // core latched (they already carry the one page gutter, tuned Classic F3: the hero, the band and the magazine inset by it).
        var facts = ctx.Tier();
        var layout = ClassicArtistTiers.Of(in facts);
        var form = ClassicArtistTiers.FormOf(p.Metrics, in facts, p.Width);
        // The latched layout decisions outlive a render (they were the host's fields); the styles resolve once per mount, as the host cached them.
        var latchCell = ctx.Hooks.UseRef<ClassicArtistLatch?>(null);
        var latch = latchCell.Value ??= new ClassicArtistLatch();
        var registry = ctx.Hooks.UseContext(ViewRegistry.Context);
        var surface = latch.Surface ??= ListStyleLookup.Of(registry, StyleKeys.Surface);
        var chart = latch.Chart ??= ListStyleLookup.Of(registry, StyleKeys.ArtistChart);

        // ONE visual swap: overview + measured width + chart settled. Snap, not FadeOnly: waiting for the bitmap then fading the whole tree from 0 hid the
        // photo again (stillwrong.mp4).
        Element? body = p.BodyReady ? Compose(p, latch, surface, layout, form) : null;

        // ONE region, and the shimmer is DERIVED — `Shimmer` is a ShimmerSource (a representative tree at the loaded page's geometry), never a tree to mount.
        // Rendering it directly painted its own placeholder copy as if it were data: "Artist name", "A first sentence of the biography stands in this line.",
        // "10,000,000 Monthly listeners", "Top track title" (evenworsenow.mp4).
        //
        // Reveal.Soft - the page-level reveal the rest of the app uses (`ClassicConcertCells.Region`): the whole tree blur-rises in as ONE (Opacity + TranslateY + Blur
        // -> rest) over the shimmer dissolving out beneath it. Not None, which means "the content animates its own entrance" - and this content has none, so the
        // swap landed as a hard cut with nothing moving at all (shitttt.mp4).
        //
        // The reveal is safe to animate because `BodyReady` has already waited for the measured width and a settled chart, so the tree that rises is complete.
        // Group null, not routeKey: the chart's inner region must NOT join this one, or top tracks plays a second wave after the page has already revealed.
        Element region = new SkelRegionEl(
            Pending: p.Pending, Failed: p.Failed, Content: () => body ?? new BoxEl(), ShimmerSource: () => Shimmer(p, chart, layout, form),
            OnFailed: () => Controls.Vacancy(Controls.VacancyVoice.Error, onAction: p.Retry),
            Reveal: SkelReveal.Soft, Style: SkeletonStyle.Default,
            Group: null, SmoothResize: false);

        Element scroll = ScrollView(new BoxEl
        {
            Direction = 1,
            // Keyed CHILD (a key on a single content root is inert): a scope switch remounts the sections, whose
            // anchors re-register after the host's render-time reset.
            Children = [new BoxEl { Key = "artist-body:" + p.ScopeKey, Direction = 1, Children = [region] }],
        }) with
        {
            Key = "artist-scroll:" + p.RouteKey, Grow = 1f, ScrollKey = p.ScrollKey,
            // The spy resolves against, and a pivot click scrolls, THIS viewport — never a nested scroller.
            OnRealized = p.CaptureViewport,
            // The band itself is the occlusion cue; the default colour cue resolved the wrong surface.
            EdgeCues = ScrollEdgeCues.None,
            Handle = p.Scroll,
        };

        // The page PROVIDES its accent (Design.AccentCtx): the heart and every other ambient consumer read it.
        return Ctx.Provide(Design.AccentCtx.Slot, p.PageAccent,
            Ctx.Provide(LazyScroll.Slot, (IReadSignal<float>?)p.ScrollY, new BoxEl
            {
                Key = "artist-page:" + p.RouteKey, Grow = 1f, Direction = 1, OnBoundsChanged = p.Measure,
                Children = [p.Tint, scroll],
            }));
    }

    // ── the loaded page ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The magazine (ArtistPage.cs:188-352): [wash] under [head · magazine
    /// clipped at the band]. The host built the section plan, the anchors and the pivot in ONE pass, so the pivot and the
    /// sections can never disagree about what the page renders. <see cref="ArtistPageProps.HeroUrl"/> is the page's LATCHED
    /// hero-art identity (ch 08 BUG E) — never re-read from the row here, so the same latch that keeps the derived shimmer's
    /// caller from unmounting the photo also decides what it paints.</summary>
    static Element Compose(ArtistPageProps p, ClassicArtistLatch latch, SurfaceStyle? surface, ClassicArtistLayout layout, ClassicArtistHeroForm form)
    {
        Artist a = p.Artist;
        var m = p.Metrics;

        // EVERY section keyed: sections appear mid-stream as data lands, and keyless siblings would pair against
        // their neighbours' old subtrees (ArtistPage.cs:213-221).
        var plan = p.Sections;
        var sections = new Element[plan.Count];
        for (int i = 0; i < sections.Length; i++)
        {
            var slot = plan[i];
            Element sectionBody = ClassicArtistSections.Body(slot.Section, p, latch, surface, layout);
            // A layout-neutral holder (no size, no padding, no flex of its own) that glides when a section above it changes height on a tier crossing
            // (the discography's strip / grid swap, the 4K pick column): the sections ride the crossing instead of jumping. A destination's holder is
            // also its anchor.
            var holder = new BoxEl
            {
                Key = slot.Anchor is null ? s_secKeys[(int)slot.Section] : s_anchorKeys[(int)slot.Section], Direction = 1, MinWidth = 0f,
                Animate = ClassicArtistTiers.FollowMotion,
                OnRealized = slot.Anchor,
                Children = [slot.Anchor is null ? sectionBody : sectionBody with { Key = s_secKeys[(int)slot.Section] }],
            };
            // What scrolls under the band dissolves at its line; a PINNED HEADER IS NEVER FEATHERED. A discography facet pins its header on that
            // line and feathers its grid under it (ClassicDiscography), so it takes no feather here; every other section feathers itself, armed
            // while its cut is engaged. One feather over the whole magazine softened the top of the facet header parked on the line, a second
            // fade over the one its own grid makes under it (owner, 2026-11-18).
            bool pins = slot.Section is ArtistSection.Albums or ArtistSection.Singles or ArtistSection.Compilations or ArtistSection.AppearsOn;
            sections[i] = pins ? holder
                : (holder with { EdgeFade = new EdgeFadeSpec(EdgeMask.Top, Detail.BandLayout.ClipFadeBand) { WhileStuck = true } })
                    .StickyClip(Detail.BandLayout.ClipInset);
        }

        // The blend wash, from the RESOLVED metrics (ch 08 §9 inconsistency #1); a cover-keyed leaf, so a grading
        // re-renders only the wash. Surfaces Off ⇒ the leaf renders nothing and the veil turns hue-less (it
        // still darkens the photo); the Play colour follows the separate "Accent from artwork" option (CT9).
        Element wash = Palette.ArtistBlendWash(p.PaletteUrl, ArtistHeroLayout.BlendBackdropHeightFor(in m),
            ArtistHeroLayout.BlendBoundaryFor(in m), key: "artist-wash:" + a.Uri.Text,
            payloadAccent: a.HeaderAccent);

        // THE CLIP IS THE CONTRACT: the band paints nothing, so no content may render into its 56 DIP — the magazine is
        // cut at the line. The feather of that cut is each section's own (see where the sections are built): the
        // facet headers parked on the line are not softened. No gate
        // of its own (ch 08 BUG F, restored to 0.2.10's model): the page-level `region` above already keeps the
        // whole body — this magazine included — unmounted until the overview lands, so a second, nested
        // SkelRegionEl here pending on the SAME predicate would never once see Pending() true and would only add a
        // dead group member.
        Element magazine = new BoxEl
        {
            Key = "artist-under-band", Direction = 1, Animate = ClassicArtistTiers.FollowMotion,
            Children =
            [
                // The line under the hero. At Huge the section row stands there, with lines of its own (ClassicArtistHead).
                new BoxEl { Height = layout.SectionRow ? 0f : 1f, Fill = Tok.StrokeDividerDefault, HitTestVisible = false },
                Magazine(sections, m.Gutter, layout),
            ],
        }.StickyClip(Detail.BandLayout.ClipInset);

        return new BoxEl
        {
            ZStack = true,
            Children =
            [
                new BoxEl { Key = "artist-wash", Direction = 1, HitTestVisible = false, Children = [wash] },
                new BoxEl { Direction = 1, Children = [ClassicArtistHead.Of(p, latch, layout, form), magazine] },
            ],
        };
    }

    /// <summary>The magazine column: the page's width, inset either side by the column inset (<see cref="ClassicArtistLayout.ColumnInset"/>: the gutter plus
    /// half of what the tier's measure, 1600 or Huge's 2400, leaves), so it is the capped, centred column the hero's copy and the band align with; a 32 section
    /// gap, the player dock's reserve under the last section (ArtistPage.cs:271-285). It glides when the hero's section row above it comes or goes on a crossing.</summary>
    static Element Magazine(Element[] sections, float gutter, ClassicArtistLayout layout) => Centred(new BoxEl
    {
        Key = "artist-magazine", Direction = 1, Gap = R.Space.SectionGap, MinWidth = 0f, Animate = ClassicArtistTiers.FollowMotion,
        Padding = new Edges4(gutter, Spacing.M, gutter, R.Space.DockReserve + ClassicArtistRules.MagazineDockExtra),
        Children = sections,
    }, layout);

    /// <summary><paramref name="column"/> as the page's column by LAYOUT: grown to the page's width up to the tier's measure and centred, so its
    /// padding's gutter lands on <see cref="ClassicArtistLayout.ColumnInset"/> at every width, and a docking panel's slide moves it frame by frame
    /// with no render.</summary>
    static Element Centred(BoxEl column, ClassicArtistLayout layout) => new BoxEl
    {
        Direction = 0, Justify = FlexJustify.Center, MinWidth = 0f,
        Children = [column with { Grow = 1f, Basis = 0f, MaxWidth = layout.PageMaxWidth }],
    };

    // ── the skeleton ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The derived shimmer's SOURCE (W5): the same hero composition over a representative shape at the
    /// tier's real heights (no action row, no band — both are never skeleton content), the divider, a title-width
    /// header bar over the chart's two 5-row columns at the live pitch, a facet header bar and a row of square grid
    /// placeholders. Every geometry is the loaded page's, so nothing shifts when the content lands (parity 74).</summary>
    static Element Shimmer(ArtistPageProps p, ArtistChartStyle? chart, ClassicArtistLayout layout, ClassicArtistHeroForm form)
    {
        var m = p.Metrics;
        Element hero = ClassicArtistHero.AtRest(new ClassicArtistHero.Page(Artist.HeroText.Placeholder, "", null, null, 0u, p.Width, m, form, p.AccentPeek(),
            layout.PageMaxWidth, default));
        return new BoxEl
        {
            Direction = 1,
            Children =
            [
                hero,
                new BoxEl { Height = 1f, Fill = Tok.StrokeDividerDefault },
                // The section row's height at Huge (a blank: never skeleton content), so nothing moves when the page lands. Kept blank on the derived
                // arm too: derived, a childless box is a page-wide bar (audit B7, V42).
                new BoxEl { Height = layout.SectionRow ? ClassicArtistTiers.SectionRowHeight - Detail.BandLayout.HairlineHeight : 0f }.Skeletonized(false),
                MagazineShimmer(p, chart, layout, m),
            ],
        };
    }

    /// <summary>The magazine's own derived-shimmer shape (chart skeleton + one facet skeleton) — <see cref="Shimmer"/>'s
    /// bottom half, factored out so the doc above stays readable. There is no second consumer any more (ch 08 BUG F,
    /// restored to 0.2.10's model): the whole page — hero included — is one derived shimmer while the overview is
    /// unknown, never a hero-then-magazine two-step. The facet's cells are the grid's own card — the shared surface's
    /// SEED face at <c>Shape.Grid</c> (the discography grid's gap), so a cell is the height of the real card it stands in
    /// for (<c>cell width + 50</c>) and nothing moves when the grid lands. The face IS already the bone description, so
    /// each cell hands it to the deriver as-is (<c>Skel</c>): derived, its aspect-only cover declares no extent and
    /// would collapse to nothing.</summary>
    static Element MagazineShimmer(ArtistPageProps p, ArtistChartStyle? chart, ClassicArtistLayout layout, ArtistHeroMetrics m)
    {
        var cells = new Element[ClassicArtistRules.ShimmerCells];
        for (int i = 0; i < cells.Length; i++)
        {
            Element cell = new BoxEl
            {
                Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                Children = [SurfaceParts.Seed(Shape.Grid, float.NaN)],
            };
            cells[i] = cell.Skel(cell);
        }
        Element facet = new BoxEl
        {
            Direction = 1, Gap = Spacing.M,
            Children =
            [
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center,
                    Children = [Controls.AccentHeader(Loc.Get(Strings.Artist.Albums), p.AccentPeek())],
                },
                new BoxEl { Direction = 0, Gap = layout.DiscoGap, Children = cells },
            ],
        };
        // The chart's skeleton at the tier's columns and rows (the chart's own, so the shimmer keeps its columns per tier).
        Element chartShape = chart is null ? new BoxEl()
            : chart.Skeleton(ArtistChartSkeletonArgs.For(0, ClassicOptions.ClassicRows(), !ClassicOptions.HideTrackArt(), layout.ChartColumns, layout.ChartRows));
        return Magazine([chartShape, facet], m.Gutter, layout);
    }
}
