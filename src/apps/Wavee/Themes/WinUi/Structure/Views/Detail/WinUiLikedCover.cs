// ── Themes/WinUi/Structure/Views/Detail/WinUiLikedCover.cs — WinUI's Liked Songs cover with its "Cover style" button (`Liked.CoverPicker`) ───────────────────
//
// The cover itself is the shared one. Hovering or focusing it shows the button, on the ladder's on-media plate, and that opens the flyout of cover styles. It stands in the
// cover's foot, at its end; where the cover bleeds into the page (`WinUiCoverBleed`: `Detail.CoverSeen`) its foot has melted away and the words stand
// there: the button stands at the page's top, at its end, and the flyout opens from that edge.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's Liked Songs cover on its own page.</summary>
internal static class WinUiLikedCover
{
    /// <summary>The registered template of <see cref="ViewKeys.LikedCoverPicker"/>.</summary>
    public static Element PickerTemplate(LikedCoverPickerProps p, in ViewContext ctx) => Embed.Comp(p, static () => new Picker());

    /// <summary>The button is always there; its reveal is a bound opacity, so hovering the cover renders nothing.</summary>
    sealed class Picker : Component
    {
        readonly Signal<bool> _hovered = new(false), _focused = new(false), _open = new(false);
        readonly Action<NodeHandle> _anchorSink;
        readonly Action _toggle, _exit;
        readonly Action<Point2> _hover;
        readonly Action<KeyEventArgs> _key;
        readonly Action<bool> _focus;
        readonly Prop<float> _shown;
        NodeHandle _anchor;
        OverlayHandle? _handle;
        IOverlayService? _overlay;
        LikedCoverPickerProps? _props;
        bool _bleeds;

        public Picker()
        {
            _anchorSink = h => _anchor = h;
            _hover = _ => _hovered.Value = true;
            _exit = () => _hovered.Value = false;
            _focus = f => _focused.Value = f;
            // It stays while the flyout is open: the pointer travels into that.
            _shown = Prop.Of(() => _hovered.Value || _focused.Value || _open.Value ? 1f : 0f);
            _toggle = Toggle;
            // Down and F4 open an anchored surface, as everywhere in the app (Space and Enter are the button's click).
            _key = e => { if (e.KeyCode is Keys.Down or Keys.F4) { Toggle(); e.Handled = true; } };
        }

        void Toggle()
        {
            if (_overlay is not { } overlay || Controls.IsNullOverlay(overlay) || _props is not { } p) return;
            if (_handle is { IsOpen: true } open) { open.Close(); return; }
            _handle = overlay.Open(() => _anchor, p.Flyout, _bleeds ? FlyoutPlacement.BottomEdgeAlignedRight : FlyoutPlacement.BottomEdgeAlignedLeft,
                new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Flyout) { ConstrainToRootBounds = true });
            _open.Value = true;
            _handle.ClosedAction = () => { _handle = null; _open.Value = false; };
        }

        public override Element Render()
        {
            var p = _props = UseProps<LikedCoverPickerProps>();
            var seen = UseContext(Detail.CoverSeen);
            _bleeds = seen.Cuts;
            _overlay = UseContext(Overlay.Service);
            const float air = WinUiDetailRules.CoverButtonAir;
            return new BoxEl
            {
                // Hover is the whole cover's: the button must show before the pointer can reach it.
                ZStack = true, Width = p.Size, Height = p.Size, Shrink = 0f, OnHoverMove = _hover, OnPointerExit = _exit,
                Children =
                [
                    p.Art,
                    new BoxEl
                    {
                        Direction = 1, AlignItems = FlexAlign.End, Justify = _bleeds ? FlexJustify.Start : FlexJustify.End, HitTestPassThrough = true,
                        Padding = new Edges4(air, seen.Top + air, air, air),
                        Children =
                        [
                            Button.Create(Loc.Get(Strings.Detail.LikedCover.Pill), _toggle, glyph: Icons.Brush,
                                style: Button.DefaultStyle(ButtonAppearance.Standard, palette: Controls.OnMediaPalette) with { MinHeight = Controls.ButtonHeight }) with
                            {
                                Shrink = 0f, OnKeyDown = _key, OnRealized = _anchorSink, OnFocusChanged = _focus, Opacity = _shown, Transition = MotionTok.ControlNormal,
                            },
                        ],
                    },
                ],
            };
        }
    }
}
