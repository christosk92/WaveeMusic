using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;

namespace Wavee.Theming;

/// <summary>The one way a view paints its own veil (a scrim, a dim, a smoke) under a plate, and the plate over it: the highlight viewer, the
/// context sheets, the drawers' dim, Zune's playlist jump layer. Two engine rules made each hand-built copy go wrong the same way:
/// <para><b>A clickable fill tints.</b> A box with <c>OnClick</c> and no <c>HoverFill</c> / <c>PressedFill</c> is drawn as a button: lightened
/// 8 % under the pointer and darkened 12 % while pressed (<c>SceneRecorder.AutoTints</c>). A full-bleed veil that closes on a press is such a box,
/// so the whole window greyed whenever the pointer crossed it and flashed on a press (the jump layer, 2026-11-29). <see cref="Of"/> pins both
/// states to the resting fill: a veil never reads as a button.</para>
/// <para><b>A handler-less plate takes no press.</b> The engine's hit walk is interaction-gated (<c>InputDispatcher.Hit</c>): a box with no
/// handler is no target, so a press on a plate's text, poster, padding or gaps fell through to the veil painted beneath it, and the veil closed
/// the view: a click INSIDE closed it (the highlight viewer's poster, the jump layer's names and grid gaps). <see cref="OwnsPresses"/> makes the
/// plate the target of every press its own parts leave, with a pointer handler (never tinted: a pointer surface is no button) that moves no
/// focus, exactly what the engine's popup surfaces do for their own scrim (<c>OverlayHost</c>'s <c>OwnPresses</c>).</para></summary>
public static class Veil
{
    static readonly Action<Point2> s_takePress = static _ => { };

    /// <summary>A full-bleed veil (it fills its ZStack). With <paramref name="dismiss"/> a press on it (outside every plate over it) runs that; it is
    /// never a tab stop and never tints. Without one it is paint only: it takes no hits, so a press on it reaches what holds the view (an overlay
    /// that keeps its own presses) and closes nothing.</summary>
    public static BoxEl Of(Prop<ColorF> fill, Action? dismiss = null) => new()
    {
        AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Grow = 1f,
        Fill = fill, HoverFill = fill, PressedFill = fill,
        OnClick = dismiss, TabStop = false, HitTestVisible = dismiss is not null,
    };

    /// <summary>The plate over a veil takes every press its own parts leave (its text, its picture, its padding, the gaps between its rows), so
    /// a press inside it never reaches the veil. It moves no focus and draws no hover or press state of its own.</summary>
    public static BoxEl OwnsPresses(this BoxEl plate) => plate with { OnPointerDown = s_takePress, AllowFocusOnInteraction = false };
}
