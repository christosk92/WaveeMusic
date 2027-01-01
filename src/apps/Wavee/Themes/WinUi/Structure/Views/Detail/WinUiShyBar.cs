// ── Themes/WinUi/Structure/Views/Detail/WinUiShyBar.cs — WinUI's pinned bar: the one every page head travels into ──────────────────────────
//
// 48 tall on the tier's inset (W-Shell-Short): a 32 cover (an artist's portrait is round), the title (Body Strong 14/20) over the byline (Caption 12/16), what else the
// page keeps there, and the page's buttons at its end, over a hairline. It paints no plate: the page clips what scrolls under it at the bar's line, so the window's
// material shows under the bar as it does under the page. Where a cover bled into the page its colour stays on here, thin (`Ground`).
//
//   · Under a head that travels (`ShyTravel`) its cover and its two lines ride the head's own to their places and take over there, the hairline rides the head's foot,
//     and the bar's end stays free: the buttons that come to stand there are the head's. A click on the cover glides the page back to its top.
//   · Else (the page is not read yet, or motion is reduced) it is drawn whole, with a Play of its own, and fades in over a head that slides away.
//
// The bar lies UNDER the head: what has come down to it is the head's.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Scroll.Effects;
using FluentGpu.Signals;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using Shy = Wavee.Themes.Common.CommonShyHeader;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's pinned bar.</summary>
internal static class WinUiShyBar
{
    /// <summary>The bar of a <paramref name="width"/>-wide page, as a head's plan reads it.</summary>
    public static ShyBar Geometry(float width, float inset) => new(width, WinUiDetailRules.BandHeight, inset, WinUiDetailRules.BandCover, WinUiDetailRules.BandGap,
        WinUiDetailRules.BandTitleLine, WinUiDetailRules.BandBylineLine);

    /// <summary>What a page puts in the bar.</summary>
    /// <param name="Title">The first line.</param>
    /// <param name="Byline">The second line; null: the title stands alone, centred.</param>
    /// <param name="Cover">The cover, the bar's size (<see cref="ShyBar.CoverWidth"/> by <see cref="ShyBar.Cover"/>), at the corner radius <paramref name="Radius"/>.</param>
    /// <param name="Play">The Play of a bar that is drawn whole.</param>
    public readonly record struct Content(string Title, string? Byline, Element Cover, float Radius, Func<Element> Play)
    {
        /// <summary>What the page keeps between the words and the buttons (the insights word).</summary>
        public Element? Extra { get; init; }

        /// <summary>The bar's own Play, for a head whose Play has a menu half and docks without it, or is no button for a bar (<see cref="ShyTravel.Half"/>).</summary>
        public Func<Element>? OwnPlay { get; init; }

        /// <summary>The button after it, for a head whose second one docks in a form of the bar's own too (<see cref="ShyStage.Follow"/>).</summary>
        public Func<Element>? OwnFollow { get; init; }

        /// <summary>The head shows no cover of its own: the bar's fades in on its way instead of taking over from one.</summary>
        public bool CoverHidden { get; init; }

        /// <summary>The hairline is another's: the page pins something under the bar that draws its own.</summary>
        public bool NoLine { get; init; }

        /// <summary>How the room of a byline that comes later opens, the title riding up with it (null: at once).</summary>
        public LayoutTransition? Opens { get; init; }
    }

    /// <summary>What lies under the bar of a page whose cover bled into it: a <paramref name="tint"/> (<see cref="Tint"/>) over the page's own ground. It comes in with what only
    /// the bar has.</summary>
    public static Element Ground(ShyStage stage, Element tint) => Shy.Mover("bar:ground", new BoxEl
    {
        ZStack = true, Width = stage.Bar.Width, Height = stage.Bar.Height, Children = [tint],
    }, stage.Travel is { } travel ? [travel.Bar] : null) with { HitTestVisible = false };

    /// <summary>The cover's <paramref name="colour"/>, thin; null: nothing.</summary>
    public static Element Tint(ColorF? colour) => new BoxEl
    {
        Grow = 1f, BrushTransitionMs = MotionTok.ControlNormal.DurationMs, Fill = colour is { } c ? c with { A = WinUiCoverBleed.BarAlpha } : ColorF.Transparent,
    };

    /// <summary>The bar.</summary>
    public static Element Of(ShyStage stage, in Content page)
    {
        ShyBar bar = stage.Bar;
        bool byline = page.Byline is not null;
        var words = new List<Element>(2) { stage.BarTitle(TitleRun(page.Title), byline) };
        Element? second = page.Byline is { } facts ? stage.BarByline(BylineRun(facts)) : null;
        if (page.Opens is { } opens)
            words.Add(stage.Holds(new BoxEl { Key = "bar:second", Direction = 1, MinWidth = 0f, Layout = opens, Children = second is null ? [] : [second] }));
        else if (second is not null) words.Add(second);
        var kids = new List<Element>(5);
        bool air = bar.Inset >= bar.Gap;
        if (air) kids.Add(WinUiDiscoveryMotion.AirH("bar:air", bar.Inset - bar.Gap));   // the inset steps with the tier: what follows glides
        kids.Add(stage.BarCover(page.Cover, page.Radius, page.CoverHidden));
        kids.Add(new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Justify = FlexJustify.Center, Children = words.ToArray() });
        if (page.Extra is { } extra) kids.Add(stage.BarOnly("bar:extra", extra, between: true));
        // The bar's end: room for the head's buttons, or for the bar's own.
        kids.Add(stage.Travel is { } travel
            ? stage.Holds(new BoxEl
            {
                Key = "bar:room", Direction = 1, Width = travel.OwnButtons ? float.NaN : travel.ButtonsWidth, Shrink = 0f,
                Children = !travel.Half ? [] : page.OwnFollow is { } follow ? [Pair(stage, page.OwnPlay, follow, bar.Gap)]
                    : page.OwnPlay is { } own ? [stage.BarPlay(own())] : [],
            })
            : page.Play());
        Element row = new BoxEl
        {
            Direction = 0, Width = bar.Width, Height = bar.Height, Padding = new Edges4(air ? 0f : bar.Inset, 0f, bar.Inset, 0f), Gap = bar.Gap, AlignItems = FlexAlign.Center,
            Children = kids.ToArray(),
        };
        return new BoxEl
        {
            Width = bar.Width, Height = bar.Height, ZStack = true, HitTestVisible = true,
            Children = page.NoLine ? [row] : [row, stage.BarLine(new BoxEl { Height = 1f, AlignSelf = FlexAlign.Stretch, Fill = Prop.Of(static () => Tok.StrokeDividerDefault) })],
        };
    }

    /// <summary>The bar's own two at its end; a page that plays nothing has the second alone.</summary>
    static BoxEl Pair(ShyStage stage, Func<Element>? play, Func<Element> follow, float gap) => stage.Holds(new BoxEl
    {
        Direction = 0, Gap = gap, AlignItems = FlexAlign.Center, Shrink = 0f,
        Children = play is null ? [stage.BarFollow(follow())] : [stage.BarPlay(play()), stage.BarFollow(follow())],
    });

    /// <summary>The bar's title line.</summary>
    public static TextEl TitleRun(string title) => BodyStrong(title) with
    {
        Color = Tok.TextPrimary, MinWidth = 0f, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis,
    };

    /// <summary>The bar's second line.</summary>
    public static TextEl BylineRun(string byline) => Caption(byline) with
    {
        Color = Tok.TextSecondary, MinWidth = 0f, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis,
    };
}
