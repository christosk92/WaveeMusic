// ── Themes/WinUi/Structure/Views/Artist/WinUiArtistPage.cs — WinUI's `Pages.Artist` (themes plan 6.2; P6 W6a) ──────────────────────────────────────────
//
// Board W-Artist (C / S / Std / H / 4K): the page is one scroll column on the tier's inset:
//
//   Pages.Artist
//   └─ Ctx.Provide(Design.AccentCtx = the page accent) ▸ Ctx.Provide(LazyScroll = the scroll offset)
//      └─ Column  Key=artist-page:<route>  OnBoundsChanged = the host's measure
//         ├─ the shell-tint claim (a zero-size leaf the host built)
//         └─ ScrollView  Key=artist-scroll:<route>
//            └─ keyed child artist-body:<scope epoch>
//               └─ SkelRegionEl (Reveal.None: the skeleton fades out under content that settles in part by part, `WinUiArtistMotion`)
//                  ├─ Content  Column [ the HEAD (sticky: the hero card, Compact's actions row) · the PIVOT (sticky) · the overview · the sections ]
//                  └─ Shimmer  the SAME card over placeholders, the pivot's tabs as words, the overview's arrangement (WinUiArtistOverview.Skeleton)
//
// THE HEAD (`WinUiArtistHead`): the hero pins to the page's top and its pieces travel into WinUI's 48 bar, the one the detail pages have (`WinUiShyBar`).
//
// THE PIVOT (`WinUiArtistPivot`): a SelectorBar of Overview · Albums · Singles & EPs · Compilations · Appears on · About, sticky under the bar (painting nothing: the content under it
// cuts itself at its foot) with a hairline, the lit tab the core's scroll spy's answer. The bar and the pivot, 48 + 41, are the tier policy's `BandClearance`: a pivot click parks the
// section's top exactly under them (`scene.BringIntoView(viewport, anchor, margin: clearance)`), and the spy's activation line is measured from the same edge. Overview scrolls home.
//
// What the view does NOT own: the demands, the readiness, the section plan and the pivot's membership, the metrics' hysteresis, the accent, the spy and its anchors (the host hands
// each destination's `OnRealized`), the tint claim, and the Play / Shuffle / Radio decisions.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Effects;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's artist page.</summary>
internal static class WinUiArtistPage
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
        var facts = ctx.Tier();
        var tier = WinUiArtistTiers.TierOf(in facts);
        var latchCell = ctx.Hooks.UseRef<WinUiArtistLatch?>(null);
        var latch = latchCell.Value ??= new WinUiArtistLatch();
        var registry = ctx.Hooks.UseContext(ViewRegistry.Context);
        latch.Surface ??= ListStyleLookup.Of(registry, StyleKeys.Surface);
        var chart = ListStyleLookup.Of(registry, StyleKeys.ArtistChart);
        var hooks = ctx.Hooks;
        string? photo = p.HeroUrl;
        hooks.UseEffect(() =>
        {
            if (photo is not { Length: > 0 }) return;
            hooks.PrefetchImage(photo, WinUiArtistRules.PhotoDecode);
            Palette.WarmTone(photo);
        }, DepKey.FromRef(photo));

        latch.BodyReady = p.BodyReady;
        hooks.UseEffect(latch.NoteShown, DepKey.From(p.BodyReady ? 1 : 0));
        // Opened again with its body at hand (the page the shell kept, or one whose answers are still here): its parts rise together under the page's fade. A body
        // that lands over the loading page has its own opening, and a page gone back to (its count stands) is found where it was left.
        var window = hooks.UseContextSignal(Viewport.Size);
        hooks.UseLayoutEffect(() => { if (p.BodyReady && !latch.Landing && p.Opening > 0) latch.RiseAgain(hooks, window.Peek().Height); },
            DepKey.From(p.Opening, p.BodyReady ? 1 : 0));
        Element? body = p.BodyReady ? Compose(p, latch, tier, in facts) : null;
        // ONE region, and the shimmer is DERIVED (a representative tree at the loaded page's geometry, never mounted directly). The content owns its entrance (the
        // parts settle in one after another, over the skeleton fading out under them), so the region plays none. A page that only waits for its first measure gets
        // its body before anything is painted: it draws no skeleton, whose exit would show a loading page nobody saw.
        var shimmerFacts = facts;
        Element region = new SkelRegionEl(
            Pending: p.Pending, Failed: p.Failed, Content: () => body ?? new BoxEl(),
            ShimmerSource: () => p.OnlyMeasuring ? new BoxEl() : Shimmer(p, chart, tier, in shimmerFacts),
            OnFailed: () => new BoxEl { Direction = 1, Layout = WinUiArtistMotion.OpenBody, Children = [Controls.Vacancy(Controls.VacancyVoice.Error, onAction: p.Retry)] },
            Reveal: SkelReveal.None, Style: SkeletonStyle.Default, Group: null, SmoothResize: false);

        Element scroll = ScrollView(new BoxEl
        {
            Direction = 1,
            // Keyed CHILD (a key on a single content root is inert): a scope switch remounts the sections, whose anchors re-register after the host's reset.
            Children = [new BoxEl { Key = "artist-body:" + p.ScopeKey, Direction = 1, Children = [region] }],
        }) with
        {
            Key = "artist-scroll:" + p.RouteKey, Grow = 1f, ScrollKey = p.ScrollKey,
            // The spy resolves against, and a pivot click scrolls, THIS viewport: never a nested scroller.
            OnRealized = p.CaptureViewport, EdgeCues = ScrollEdgeCues.None, Handle = p.Scroll,
        };

        return Ctx.Provide(Design.AccentCtx.Slot, p.PageAccent,
            Ctx.Provide(LazyScroll.Slot, (IReadSignal<float>?)p.ScrollY, new BoxEl
            {
                Key = "artist-page:" + p.RouteKey, Grow = 1f, Direction = 1, OnBoundsChanged = p.Measure,
                Children = [p.Tint, scroll],
            }));
    }

    // ── the loaded page ──────────────────────────────────────────────────────────────────────────────────────────────

    static Element Compose(ArtistPageProps p, WinUiArtistLatch latch, WidthTier tier, in TierFacts facts)
    {
        float inset = WinUiDetailRules.InsetOf(tier);
        var shelf = WinUiArtistTiers.ShelfOf(tier);

        // EVERY section keyed: sections appear mid-stream as data lands, and keyless siblings would pair against their neighbours' old subtrees. The overview takes
        // Popular, Upcoming and Latest release; the rest follow in the plan's order, a destination's holder being its anchor.
        var plan = p.Sections;
        var sections = new List<Element>(plan.Count);
        for (int i = 0; i < plan.Count; i++)
        {
            var slot = plan[i];
            if (slot.Section is ArtistSection.Popular or ArtistSection.Upcoming or ArtistSection.LatestRelease) continue;
            Element sectionBody = WinUiArtistSections.Body(slot.Section, p, shelf, tier);
            // A section's height steps on a crossing (a grid that re-fits its columns, a shelf that re-sizes its cards): it eases through real layout, so
            // the sections under it ride it instead of jumping the sum.
            sections.Add(new BoxEl
            {
                Key = slot.Anchor is null ? s_secKeys[(int)slot.Section] : s_anchorKeys[(int)slot.Section], Direction = 1, MinWidth = 0f,
                Layout = WinUiArtistMotion.SectionHeight, EntranceGroup = true,
                OnRealized = slot.Anchor,
                Children = [slot.Anchor is null ? sectionBody : sectionBody with { Key = s_secKeys[(int)slot.Section] }],
            });
        }
        Element magazine = Inset("artist-magazine", inset, new BoxEl
        {
            Key = "artist-magazine", Direction = 1, Gap = WinUiArtistRules.SectionGap, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, EntranceGroup = true,
            OnRealized = latch.OnPart[WinUiArtistLatch.Magazine],
            Padding = new Edges4(0f, WinUiArtistRules.OverviewTop, 0f, R.Space.DockReserve + WinUiArtistRules.DockExtra),
            Children = [WinUiArtistOverview.Block(p, latch, tier, inset, in facts), .. sections],
        }.StickyClip(WinUiArtistRules.PivotClearance),   // the pinned bar and pivot paint nothing: what scrolls under them cuts itself at the pivot's lower edge
            latch.Landing ? WinUiArtistMotion.OpenBody : null);
        // The entrance groups are a far tab's (ArtistPage's FadeSection): the head, the overview's parts, each section's header and body fade in where they stand. The
        // page's own opening is WinUiArtistMotion's.
        return new BoxEl { Direction = 1, EntranceGroup = true, Children = [WinUiArtistHead.Of(p, latch, tier, inset), WinUiArtistPivot.Bar(p, inset, latch), magazine] };
    }

    /// <summary><paramref name="body"/> between the page's side insets: spacers that ease their width (WinUiDiscoveryMotion.AirH), never padding.
    /// <paramref name="enter"/>: how the row comes in where it lands over the skeleton.</summary>
    internal static Element Inset(string key, float inset, Element body, LayoutTransition? enter = null) => new BoxEl
    {
        Key = key + ":inset", Direction = 0, MinWidth = 0f, AlignItems = FlexAlign.Stretch, Layout = enter,
        Children = [WinUiDiscoveryMotion.AirH(key + ":lead", inset), body, WinUiDiscoveryMotion.AirH(key + ":end", inset)],
    };

    // ── the skeleton ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The derived shimmer's SOURCE: the same card over placeholders at the tier's real height, the pivot's tabs as words in the pivot's height,
    /// and the overview in its loaded arrangement (Popular as the chart's own skeleton beside the side column's cards, <see cref="WinUiArtistOverview.Skeleton"/>),
    /// so the placeholders stand where the content lands, the right column included. A loading page fades in with the page's own swap and stands still.</summary>
    static Element Shimmer(ArtistPageProps p, ArtistChartStyle? chart, WidthTier tier, in TierFacts facts)
    {
        float inset = WinUiDetailRules.InsetOf(tier);
        float cardW = MathF.Max(1f, p.Width - 2f * inset);
        var acts = new WinUiArtistHero.Acts(null, null, null, null);
        Element hero = new BoxEl
        {
            Direction = 1, MinWidth = 0f,
            Padding = new Edges4(inset, WinUiDetailRules.InsetTopOf(tier), inset, WinUiArtistRules.HeroToPivot),
            Children = [WinUiArtistHero.Card(Artist.HeroText.Placeholder, "", null, cardW, tier, in acts, ShyStage.AtRest, null)],
        };
        return new BoxEl
        {
            Direction = 1,
            Children =
            [
                hero,
                PivotShimmer(inset),
                new BoxEl
                {
                    Direction = 1, Padding = new Edges4(inset, WinUiArtistRules.OverviewTop, inset, 0f),
                    Children = [WinUiArtistOverview.Skeleton(p.Artist, p.Width, inset, tier, in facts, chart)],
                },
            ],
        };
    }

    /// <summary>The pivot's shimmer: its tabs' words at the SelectorBar's item geometry (the item height, padding and gap; the word on the pill's lift),
    /// over the hairline, in the pivot's height.</summary>
    static Element PivotShimmer(float inset)
    {
        string[] labels =
        [
            Loc.Get(Strings.Theme.Winui.Detail.Overview), Loc.Get(Strings.Artist.Albums), Loc.Get(Strings.Artist.SinglesEps),
            Loc.Get(Strings.Artist.Compilations), Loc.Get(Strings.Theme.Winui.Detail.About),
        ];
        var items = new Element[labels.Length];
        for (int i = 0; i < labels.Length; i++)
            items[i] = new BoxEl
            {
                Direction = 1, Height = WinUiArtistRules.PivotItemHeight, Padding = WinUiArtistRules.PivotItemPadding with { Bottom = WinUiArtistRules.PivotPillLift },
                Justify = FlexJustify.End, Shrink = 0f,
                Children = [R.Type.PivotLabel(labels[i]) with { MaxLines = 1 }],
            };
        return new BoxEl
        {
            Direction = 1, Height = WinUiArtistRules.PivotHeight, Padding = new Edges4(inset, 0f, inset, 0f), MinWidth = 0f,
            Children =
            [
                new BoxEl { Direction = 0, Gap = WinUiArtistRules.PivotGap, Height = WinUiArtistRules.PivotItemHeight, MinWidth = 0f, ClipToBounds = true, Children = items },
                new BoxEl { Height = WinUiArtistRules.PivotHairline, Fill = Prop.Of(static () => Tok.StrokeDividerDefault) }.Skeletonized(false),
            ],
        };
    }
}
