// ── Themes/Zune/Structure/Rules/ZuneMotion.cs — how Zune's parts move, on a tier crossing and in a pivot (themes plan 3.3, 6.3; P5 Z0) ──
//
// The board's "how it moves" (Z-Sizes-Breakpoints), as recipes the Zune views declare so none spells its own:
//
//   · pivots slide, never jump: the pivot row and its panes move with the 250 ms pivot slide (crossing 640 the rotating pivot reorders
//     with it; crossing back it settles in place).
//   · titles scale: a panorama title 64 ↔ 120 ↔ 150 scales from its left edge over 200 ms; the line height of the LARGER size is
//     reserved, so nothing under the title moves.
//   · columns fade, then give way: a track-row column that drops fades out over 120 ms BEFORE its width collapses; one that is added
//     reserves its width first, then fades in.
//   · grids reflow by fading: a column-count change cross-fades the grid; cards never slide across the window.
//   · the play bar keeps its height: the page reserves 72 (`ZuneTiers.BarReserveH`) and the mini 64 ↔ 72 cross-fades.
//
// A crossing commits on the first frame that is not resized and animates there (plan 3.3 rule 3); a surviving part keeps its node.
// Production motion is deliberate: a lane never "fixes" an entrance choreography by changing a recipe here.
//
// Public, so `Wavee.Tests` pins them (the assembly has no InternalsVisibleTo).

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming;

namespace Wavee.Themes.Zune;

/// <summary>Zune's motion recipes.</summary>
public static class ZuneMotion
{
    /// <summary>The pivot slide's duration.</summary>
    public const float PivotSlideMs = 250f;

    /// <summary>A pivot word or pane that survives a reorder (the rotating pivot at Compact, a pane change): the position-only slide.</summary>
    public static readonly LayoutTransition PivotSlide = new(TransitionChannels.Position, TransitionDynamics.Tween(PivotSlideMs, Easing.SmoothOut));

    /// <summary>A quickplay group whose tiles a crossing resizes or re-breaks (the page narrowing beside a docking panel): it slides to its new place
    /// on the pivot slide's clock and its box follows its tiles (<see cref="TileResize"/>).</summary>
    public static readonly LayoutTransition GroupResize = new(TransitionChannels.Position | TransitionChannels.Size,
        TransitionDynamics.Tween(PivotSlideMs, Easing.SmoothOut), SizeMode.Reveal);

    /// <summary>A quickplay tile whose edge a crossing changes (the pins' 180 ↔ 132 when a docking panel narrows the content tier): it scales from its
    /// old box to its new one from its top-left corner and slides to its new place on the pivot slide's clock, so the tiles after it never jump.</summary>
    public static readonly LayoutTransition TileResize = new(TransitionChannels.Position | TransitionChannels.Size,
        TransitionDynamics.Tween(PivotSlideMs, Easing.SmoothOut), SizeMode.ScaleCorrect);

    /// <summary>The panorama title's scale duration.</summary>
    public const float TitleScaleMs = 200f;

    /// <summary>A panorama title whose size step changes (64 ↔ 120 ↔ 150): it scales from its left edge; its box reserves the larger
    /// size's line height, so the scale never moves a sibling.</summary>
    public static readonly LayoutTransition TitleScale = new(
        TransitionChannels.Size, TransitionDynamics.Tween(TitleScaleMs, Easing.SmoothOut), SizeMode.ScaleCorrect);

    /// <summary>A dropping column's fade, run before its width collapses.</summary>
    public const float ColumnFadeMs = 120f;

    /// <summary>The width collapse that follows a column's fade (and the reservation that precedes an added column's fade-in).</summary>
    public const float ColumnCollapseMs = 200f;

    /// <summary>A track-row column that leaves or enters: its opacity alone.</summary>
    public static readonly EnterExit ColumnFade = new(Opacity: 0f, Active: true);

    /// <summary>The column's width giving way once it has faded (position and size, revealed: the cells inside lay out at their final
    /// size from the first frame). Delayed by <see cref="ColumnFadeMs"/> where it follows a fade.</summary>
    public static readonly LayoutTransition ColumnCollapse = new(
        TransitionChannels.Position | TransitionChannels.Size, TransitionDynamics.Tween(ColumnCollapseMs, Easing.SmoothOut), SizeMode.Reveal);

    /// <summary>A block whose HEIGHT a crossing (or a docked panel that narrows the content tier) changes while the content below it must not jump:
    /// a hero, the air above or below its copy, the body's top. The height eases through real layout (a size channel: the engine's reflow-shove
    /// rule snaps a position slide that commits beside a live reflow, and the panel's dock IS one), so the copy parked by a spring rides the
    /// block's foot and everything after it rides the re-solve. Padding cannot ease, so such air is a spacer carrying this.</summary>
    public static readonly LayoutTransition HeightResize = new(TransitionChannels.Size,
        TransitionDynamics.Tween(ColumnCollapseMs, Easing.SmoothOut), Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height);

    /// <summary>A Home band whose rows the width decides (a grid that gains or loses a row as its columns change, a shelf whose tiles step a size,
    /// the shortcuts' page): <see cref="HeightResize"/> that keeps easing while the window is dragged, so each step glides and the bands under it
    /// ride it. A critically damped spring on the resize's clock, not the tween: a drag re-aims it every frame, and a spring carries its speed into
    /// each new target where a re-started ease-out would leap at its steep start every time.</summary>
    public static readonly LayoutTransition RowsResize = HeightResize with
    {
        Dynamics = TransitionDynamics.Spring(ColumnCollapseMs / 1000f, RowsDamping), AnimateDuringResize = true,
    };

    /// <summary><see cref="RowsResize"/>'s damping: critical, so the height never overshoots its rows.</summary>
    const float RowsDamping = 1f;

    /// <summary><see cref="HeightResize"/> for a block whose content lands answer by answer (the audiobook's place in the book, its buttons, its price): the
    /// height can change again while it still eases, and a tween re-aims over the time it has left, a step where that is short. <see cref="RowsResize"/>'s
    /// spring carries its speed into the new height; the window's drag it leaves alone.</summary>
    public static readonly LayoutTransition AnswerResize = HeightResize with { Dynamics = RowsResize.Dynamics };

    /// <summary>A part whose words change when an answer lands (a podcast's play button, "play newest" and then "resume"): its width eases through real layout on
    /// <see cref="AnswerResize"/>'s spring, and what stands beside it in the row rides along. Not in a row that wraps: the line would break in the middle of it.</summary>
    public static readonly LayoutTransition AnswerWidth = AnswerResize with { Axes = SizeAxes.Width };

    /// <summary><see cref="HeightResize"/> that keeps easing while the window is dragged (same curve and time): a block whose height a TIER steps (the
    /// unavailable bar's 40 to 44 at Compact) and whose slot follows it, so a crossing glides it instead of landing it in the resize's frame.</summary>
    public static readonly LayoutTransition HeightResizeLive = HeightResize with { AnimateDuringResize = true };

    /// <summary>The side panel's docked-card slot (B10: one node at every pivot): it glides to its place when a pivot change reorders it and the head (the
    /// pivot slide's clock), and its height eases between the card's and none when the video docks or leaves, so the head and the body ride it.</summary>
    public static readonly LayoutTransition CardSlot = new(TransitionChannels.Position | TransitionChannels.Size,
        TransitionDynamics.Tween(PivotSlideMs, Easing.SmoothOut), Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height);

    /// <summary>The slot of a panorama title whose size step changes inside a <see cref="HeightResize"/> block: its height eases with the content
    /// riding its FOOT (the trailing anchor), so the title's baseline never leaves the copy under it while the glyphs scale (<see cref="TitleScale"/>
    /// on the hugging title inside, from its bottom-left: <see cref="TitleOriginX"/>, <see cref="TitleOriginY"/>).</summary>
    public static readonly LayoutTransition TitleSlot = new(TransitionChannels.Size,
        TransitionDynamics.Tween(ColumnCollapseMs, Easing.SmoothOut), Size: SizeMode.Reflow, Anchor: SizeAnchor.Trailing, Axes: SizeAxes.Height);

    /// <summary>The panorama title's scale origin inside its <see cref="TitleSlot"/>: its left edge and its foot.</summary>
    public const float TitleOriginX = 0f, TitleOriginY = 1f;

    /// <summary>The grid cross-fade's duration (the shared tier swap's ~160 ms).</summary>
    public const float GridCrossFadeMs = 160f;

    /// <summary>A grid whose column count changes: the old arrangement fades out and the new one in, under one key per arrangement
    /// inside an unkeyed box (so the two sit in a children list); cards never slide.</summary>
    public static readonly EnterExit GridCrossFade = new(Opacity: 0f, Active: true);

    /// <summary>A part the new tier draws as a different tree (the mini bar ↔ the desktop bar, a panel's sheet ↔ overlay): the same
    /// opacity cross-fade as the grid's.</summary>
    public static readonly EnterExit SwapFade = SwapFamilies.Declare("Zune.SwapFade", new(Opacity: 0f, Active: true));

    /// <summary>A FADE-THROUGH enter: it waits out a <see cref="SwapFade"/> exit's leg, then fades in. The words of a part whose two forms lay them out in
    /// different places (the daylist strip ↔ its bled form): the forms cross-fade (<see cref="SwapFade"/>, so the zone is never blank) while the new
    /// form's words wait for the old ones to fade, so the two titles never show over each other (owner 2026-11-13; a whole-form fade-through left the
    /// zone empty mid-slide). Also a form's own enter on its view's first render. A declared swap family.</summary>
    public static readonly EnterExit SwapThrough = SwapFamilies.Declare("Zune.SwapThrough", new(Opacity: 0f, Active: true, DelayMs: GridCrossFadeMs));

    /// <summary>Each leg of <see cref="SwapThrough"/>: the grid cross-fade's 160 ms, its fade kept under reduced motion.</summary>
    public static MotionTokenDef SwapThroughMotion => MotionTokenDef.Eased(GridCrossFadeMs, Easing.SmoothOut, ReducedMotionPolicy.KeepFade);

    /// <summary>A run of vertical air whose height a tier step changes (the gap between a page's zones, the air above or below a block): a spacer
    /// that eases its height (<see cref="HeightResize"/>), since padding, margins and a box's Gap cannot ease. Empty space on a skeleton, never a bar.</summary>
    public static Element Air(string key, float height)
        => new BoxEl { Key = key, Height = height, MinHeight = 0f, Shrink = 0f, HitTestVisible = false, Layout = HeightResize }.Skeletonized(false);

    /// <summary>A swap host's Enter: <see cref="SwapFade"/> once its view has rendered before (a crossing mounts the other tree, which fades in over
    /// the leaving one), none on the view's first render (a part that arrives with its page arrives with the page's own entrance, as before). Its
    /// Exit is always <see cref="SwapFade"/>. <paramref name="rendered"/> is <see cref="Rendered"/>'s answer.</summary>
    public static EnterExit? SwapEnter(bool rendered) => rendered ? SwapFade : null;

    /// <summary>Has this view rendered before (false on its first render, true after)? Call it once per template, unconditionally, before any branch.</summary>
    public static bool Rendered(FluentGpu.Hooks.RenderContext hooks)
    {
        var seen = hooks.UseRef(false);
        bool was = seen.Value;
        seen.Value = true;
        return was;
    }
}

/// <summary>How Zune moves one page to the next. Every swap keeps the core's fade-through (Zune declares no recipe or cascade); a section's
/// "See all" page grows out of the link it was opened from instead (owner, 2026-11-18, on "See all": "A LOT more smooth and less out of body
/// experience, something with connected or expanding ... now it feels too heavy and like we are leaving the page"): 0.96 to 1 about the link on the
/// flights' short spring while Home only fades, one block (the page is the section the user was looking at, grown), Back shrinking toward the same
/// place. WinUI's grow, on the same spring.</summary>
public static class ZunePageMotion
{
    /// <summary>The section page's scale as it starts to grow, and where it shrinks to on Back.</summary>
    public const float SectionGrowEnterScale = 0.96f, SectionGrowBackScale = 0.97f;

    /// <summary>The grow's spring response (s), and the Back leg's share of it.</summary>
    public const float SectionGrowResponse = 0.24f, SectionGrowBackResponseScale = 0.85f;

    /// <summary>The policy Zune publishes (<c>ThemePolicies.PageMotion</c>).</summary>
    public static PageMotionPolicy Policy { get; } = PageMotionPolicy.Default with
    {
        GrowIntoSection = new GrowNav(SectionGrowEnterScale, SectionGrowBackScale, EnterOpacity: 0f, SectionGrowResponse, SectionGrowBackResponseScale, MinVisible: 0f),
    };
}
