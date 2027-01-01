// ── Themes/Classic/Structure/Rules/Tiers.Motion.cs — how a part moves when the window crosses a tier (themes plan 3.3) ────────────────
//
// A tier crossing commits on the first frame that is not resized and animates there (plan 3.3 rule 3). A part that SURVIVES the crossing keeps its
// node (its scroll offset, its selection, its focus) and FLIPs into its new box; a part the new tier genuinely draws differently swaps under a
// cross-fade; a part that appears or disappears enters or leaves. The recipes below are the ones Classic's parts declare for that. They are the
// production recipes the plan names (the detail hero's 280 ms SmoothOut for a reflow, the row shove for a pushed sibling, the shared ~160 ms
// cross-fade of a tier swap), gathered so a view never spells its own.
//
// Where the content card itself moves on the crossing (the nav pane changes at 528 and 1008), the card is the one projection root
// (`ClassicFrameRules.ContentCardAnim` suppresses its descendants' transitions for that commit) and the page reflows inside its glide; the
// recipes below run on the crossings the card does not move for (a content-ladder edge, the Huge edge).
//
// Public, so `Wavee.Tests` pins them (the assembly has no InternalsVisibleTo).

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using Wavee.Theming;

namespace Wavee.Themes.Classic;

/// <summary>The motion of a part across a tier crossing.</summary>
public static class ClassicTierMotion
{
    /// <summary>The reflow's duration (the detail hero's crossing recipe).</summary>
    public const float ReflowMs = 280f;

    /// <summary>A surviving part that moves AND resizes (a zone, a band, a grid): position and size tween, the size revealed (a clip), never
    /// scaled, so the content inside is laid out at its final size from the first frame.</summary>
    public static readonly LayoutTransition Reflow = new(
        TransitionChannels.Position | TransitionChannels.Size, TransitionDynamics.Tween(ReflowMs, Easing.SmoothOut), SizeMode.Reveal);

    /// <summary>A surviving part whose HEIGHT alone changes (the artist chart taking four rows past the Huge 4K rung, five below it): the
    /// layout lands once at the final height, the presented extent tweens from the old one and everything below rides the difference, so
    /// nothing under the part jumps and nothing re-lays out per frame (the engine's flow reveal, vertical only).</summary>
    public static readonly LayoutTransition Resize = new(
        TransitionChannels.Size, TransitionDynamics.Tween(ReflowMs, Easing.SmoothOut), Size: SizeMode.FlowReveal);

    /// <summary>A surviving part whose size changes with its form and that draws its own fill (the daylist card between the tuned card, the banner
    /// and the hero beside the recents): its size eases through real layout, so the fill shrinks or grows with it and everything after it rides the
    /// re-solve frame by frame. A presented-size reveal laid the card out at its new height at once and left an empty band under it while the next
    /// zone slid up; a card that narrowed at once (the band turning from a column into a row) stepped its edge in by the recents' width.</summary>
    public static readonly LayoutTransition SizeReflow = new(TransitionChannels.Size, TransitionDynamics.Tween(ReflowMs, Easing.SmoothOut),
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Width | SizeAxes.Height);

    /// <summary><see cref="SizeReflow"/> for a box whose children hang outside it on purpose (the detail page's columns form, audit B9: the rail hangs below
    /// the 52 list head beside the rows): the box eases its size without clipping them away while it does.</summary>
    public static readonly LayoutTransition HangingReflow = SizeReflow with { ReflowUnclipped = true };

    /// <summary>A surviving part whose HEIGHT changes with the tier while the parts beside it must yield frame by frame (the player bar between
    /// the mini bar's 56 and the 72 at the 528 crossing, and the frame's reservations of it): the height eases through real layout, so the page
    /// above shrinks or grows with it every frame instead of stepping by the difference.</summary>
    public static readonly LayoutTransition HeightReflow = new(TransitionChannels.Size, TransitionDynamics.Tween(ReflowMs, Easing.SmoothOut),
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height);

    /// <summary>A part whose WIDTH steps with the tier (the page's gutter, 16 / 32 / 36): it eases through real layout, so what stands beside it
    /// rides it instead of stepping by the difference.</summary>
    public static readonly LayoutTransition WidthReflow = new(TransitionChannels.Size, TransitionDynamics.Tween(ReflowMs, Easing.SmoothOut),
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Width);

    /// <summary>A Home body whose rows the width decides (a grid that gains or loses a row as its columns change, a shelf whose cards step a size):
    /// its height eases through real layout and keeps easing while the window is dragged, so each step glides and the rows under it ride it. A
    /// critically damped spring on the reflow's clock, not the tween: a drag re-aims it every frame, and a spring carries its speed into each new
    /// target where a re-started ease-out would leap at its steep start every time.</summary>
    public static readonly LayoutTransition RowsReflow = HeightReflow with
    {
        Dynamics = TransitionDynamics.Spring(ReflowMs / 1000f, RowsDamping), AnimateDuringResize = true,
    };

    /// <summary><see cref="RowsReflow"/>'s damping: critical, so the height never overshoots its rows.</summary>
    const float RowsDamping = 1f;

    /// <summary><see cref="HeightReflow"/> for a part whose content lands answer by answer (a podcast's rows): the height can change again while it still eases, and a
    /// tween re-aims over the time it has left, a step where that is short. <see cref="RowsReflow"/>'s spring carries its speed into the new height; the window's drag
    /// it leaves alone.</summary>
    public static readonly LayoutTransition AnswerReflow = HeightReflow with { Dynamics = RowsReflow.Dynamics };

    /// <summary><see cref="Resize"/> for a part whose height can change again on its way (its words break anew as its width eases), on the same spring for the same
    /// reason.</summary>
    public static readonly LayoutTransition AnswerResize = Resize with { Dynamics = RowsReflow.Dynamics };

    /// <summary>A move the layout cannot tell (a list whose scroll takes it up), for a seeded track: in step with what eases its height on <see cref="AnswerReflow"/> in it.</summary>
    public static readonly MotionTokenDef AnswerShift = MotionTokenDef.SpringOf(SpringParams.FromResponse(ReflowMs / 1000f, RowsDamping));

    /// <summary><see cref="HeightReflow"/> that keeps easing while the window is dragged (same curve and time): a block whose height a TIER steps (the
    /// unavailable bar's 50 to 58 at Compact) and whose slot follows it, so a crossing glides it instead of landing it in the resize's frame.</summary>
    public static readonly LayoutTransition HeightReflowLive = HeightReflow with { AnimateDuringResize = true };

    /// <summary>A part a tier ADDS to a column or drops from it (the narrow drawer's account row, which the Compact tier moves out of the title
    /// bar): it opens or closes its height through real layout as it fades, so what follows it slides instead of stepping by its height.</summary>
    public static readonly LayoutTransition MakeRoom = new(TransitionChannels.Size | TransitionChannels.Opacity,
        TransitionDynamics.Tween(ReflowMs, Easing.SmoothOut), Size: SizeMode.Reflow, Axes: SizeAxes.Height,
        Enter: new EnterExit(Opacity: 0f, Active: true), Exit: new EnterExit(Opacity: 0f, Active: true));

    /// <summary>A surviving cell that only moves (a grid cell whose column changed, a card pushed along): the position-only FLIP.</summary>
    public static readonly LayoutTransition Shove = new(TransitionChannels.Position, TransitionDynamics.Tween(ReflowMs, Easing.SmoothOut));

    /// <summary>A grid cell that keeps its item while the grid re-fits its column count (the Recently played tiles when a docking panel's slide moves
    /// the count): it glides into its new cell on the house re-fit's clock (<see cref="MotionRecipes.CardRefit"/>) while its width runs through layout
    /// (a re-fit beside a docking panel's reflow re-aims at the live cell every tick; the house re-fit's GPU scale cannot, and landed the width at
    /// once), and a cell the new count drops fades as it leaves.</summary>
    public static readonly LayoutTransition Refit = new(TransitionChannels.Position | TransitionChannels.Size, MotionRecipes.CardRefit.Dynamics,
        SizeMode.Relayout, Exit: new EnterExit(Opacity: 0f, Active: true), Axes: SizeAxes.Width);

    /// <summary>The Enter of a cell a re-fit adds: it fades in at its final cell while the others glide.</summary>
    public static readonly EnterExit RefitEnter = new(Opacity: 0f, Active: true);

    /// <summary>A part the new tier draws as a different tree enters and leaves on its opacity alone (the shared tier cross-fade).</summary>
    public static readonly EnterExit SwapFade = SwapFamilies.Declare("Classic.SwapFade", new(Opacity: 0f, Active: true));

    /// <summary>The cross-fade's timing (the plan's ~160 ms).</summary>
    public static MotionTokenDef SwapFadeMotion => MotionTok.ControlFast;

    /// <summary>A swap host's Enter (audit B9): <see cref="SwapFade"/> once its view has rendered before (a crossing mounts the other form's piece, which
    /// fades in over the leaving one), none on the view's first render (a part that arrives with its page arrives with the page's own entrance). Its Exit
    /// is always <see cref="SwapFade"/>. <paramref name="rendered"/> is <see cref="Rendered"/>'s answer.</summary>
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

/// <summary>How Classic moves one page to the next. Every swap keeps the core's fade-through (Classic declares no recipe or cascade); a section's
/// "See all" page grows out of the link it was opened from instead (owner, 2026-11-18, on "See all": "A LOT more smooth and less out of body
/// experience, something with connected or expanding ... now it feels too heavy and like we are leaving the page"): 0.96 to 1 about the link on the
/// flights' short spring while Home only fades, one block (the page is the section the user was looking at, grown), Back shrinking toward the same
/// place. WinUI's grow, on the same spring.</summary>
public static class ClassicPageMotion
{
    /// <summary>The section page's scale as it starts to grow, and where it shrinks to on Back.</summary>
    public const float SectionGrowEnterScale = 0.96f, SectionGrowBackScale = 0.97f;

    /// <summary>The grow's spring response (s), and the Back leg's share of it.</summary>
    public const float SectionGrowResponse = 0.24f, SectionGrowBackResponseScale = 0.85f;

    /// <summary>The policy Classic publishes (<c>ThemePolicies.PageMotion</c>).</summary>
    public static PageMotionPolicy Policy { get; } = PageMotionPolicy.Default with
    {
        GrowIntoSection = new GrowNav(SectionGrowEnterScale, SectionGrowBackScale, EnterOpacity: 0f, SectionGrowResponse, SectionGrowBackResponseScale, MinVisible: 0f),
    };
}
