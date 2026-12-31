// ── Themes/Common/CommonStageDock.cs — the full-screen player's controls ─────────────────────────────────────
//
// The progress line between its two times, and under it one row: what is done with the song at the left, the transport in the middle, the sound at the
// right. The row is the same in every picture and beside every panel, so the play button never leaves its place (`Stage.Layout.Dock`). A narrow stage
// keeps the heart, previous, play, next and the dots; the rest is behind the dots.
//
// While music plays the row and the times fade after a moment; the line stays, and nothing moves (`CommonStageParts.WithControls`). The controls themselves
// are the mini player's too (`CommonPlayerTransport`).

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Text;
using Wavee.Theming;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;
using T = Wavee.Themes.Common.CommonPlayerTransport;

namespace Wavee.Themes.Common;

internal static class CommonStageDock
{
    public const string Key = "stage:dock";

    public static Element Controls(StageForegroundProps p) => Embed.Comp(new Props(p), static () => new Dock());

    sealed record Props(StageForegroundProps P);

    sealed class Dock : Component
    {
        public override Element Render()
        {
            var p = UseProps<Props>().P;
            var k = StageLook.Of(p.Stage);
            return Stage.Layer with
            {
                Children =
                [
                    P.At(k.L.Dock) with
                    {
                        Key = Key, Direction = 1, Gap = k.L.LineGap,
                        Children = [Embed.Comp(new Props(p), static () => new LineRow()) with { Key = "dock:line" }, Embed.Comp(new Props(p), static () => new ButtonRow()) with { Key = "dock:buttons" }],
                    },
                ],
            };
        }
    }

    // ══ THE LINE AND ITS TIMES ═══════════════════════════════════════════════════════════�

    sealed class LineRow : Component
    {
        public override Element Render()
        {
            var p = UseProps<Props>().P;
            var st = p.Stage;
            var k = StageLook.Of(st);
            return new BoxEl
            {
                Height = k.L.LineH, Direction = 0, AlignItems = FlexAlign.Center, Gap = S.TimeGap * k.U,
                Children =
                [
                    P.WithControls(st, new BoxEl { Key = "dock:elapsed", Shrink = 0f, Direction = 0, Children = [p.Transport.TimeText(false, T.TimeLabel)] }),
                    // the line stays when the controls go, except under a video that has the screen: there it is taken away, so nothing of it runs behind the film
                    new BoxEl
                    {
                        Key = "dock:seek", Grow = 1f, Shrink = 1f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center,
                        OnPointerMoveWithin = _ => st.OverControls(true), OnPointerExit = () => st.OverControls(false),
                        Children =
                        [
                            Flow.Show(() => !P.Bare(st), new BoxEl
                            {
                                Key = "seek:line", Grow = 1f, Shrink = 1f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center, Enter = P.Faded, Exit = P.Faded, Transition = S.Fade,
                                Children = [p.Transport.SeekBar(st.Scrubbing, T.StageLine)],
                            }),
                        ],
                    },
                    P.WithControls(st, new BoxEl { Key = "dock:remaining", Shrink = 0f, Direction = 0, Children = [p.Transport.TimeText(true, T.TimeLabel)] }),
                ],
            };
        }
    }

    // ══ THE BUTTONS ════════════════════════════════════════════════════════════════�

    sealed class ButtonRow : Component
    {
        public override Element Render()
        {
            var p = UseProps<Props>().P;
            var st = p.Stage;
            var k = StageLook.Of(st);
            var t = p.Transport;
            var f = t.Facts();
            var v = t.Verbs;
            bool narrow = k.L.Narrow;
            float hang = -0.5f * (k.L.B - S.Glyph.At(k.U));   // the end buttons' pictures stand on the content's edges, not their boxes
            var cluster = new StageButton { Glyph = S.ClusterGlyph };

            var heart = T.Heart(in k, f.Episode, f.Saved, f.Like);
            var more = CommonStageSheet.More(p, in k) with { Enter = S.SideSwap, Exit = S.SideSwap, Transition = S.Swap };
            var previous = P.Button(in k, SegoeGlyphs.PreviousSolid, Loc.Get(Strings.Player.Previous), v.Previous, cluster with { Key = "dock:previous", Enabled = f.PrevEnabled });
            var play = T.Play(in k, "dock:play", in S.PlayGlyph, f.Playing, f.PrimaryEnabled, f.Retry ? v.Retry : () => v.TogglePlay("stage.button"));
            var next = P.Button(in k, SegoeGlyphs.NextSolid, Loc.Get(Strings.Player.Next), v.Next, cluster with { Key = "dock:next", Enabled = f.NextEnabled });

            Element[] left = narrow ? [heart] : [heart, more];
            Element[] middle = narrow ? [previous, play, next] :
            [
                P.Button(in k, Icons.Shuffle, f.ShuffleLock ?? Loc.Get(Strings.Player.Shuffle), v.ToggleShuffle,
                    cluster with { Key = "dock:shuffle", On = f.Shuffle, Enabled = f.CanTransport && f.ShuffleLock is null }),
                previous, play, next,
                P.Button(in k, f.RepeatOne ? Icons.RepeatOne : Icons.RepeatAll, f.RepeatLock ?? Loc.Get(Strings.Player.Repeat), v.CycleRepeat,
                    cluster with { Key = "dock:repeat", On = f.RepeatOn, Enabled = f.CanTransport && f.RepeatLock is null }),
            ];
            var right = new List<Element>(4);
            if (f.Dj is { } dj) right.Add(T.DjPick(in k, dj));
            if (narrow) right.Add(more);
            else
            {
                right.Add(new BoxEl { Key = "dock:device", Direction = 0, Shrink = 1f, MinWidth = k.L.B, Children = [Embed.Comp(new Props(p), static () => new Device())] });
                right.Add(T.Mute(t));
                if (S.VolumeRoom(k.L, right.Count) is >= S.VolumeLeast and var room) right.Add(T.Volume(t, MathF.Min(S.VolumeW.At(k.U), room)));
            }

            return P.WithControls(st, new BoxEl
            {
                Height = k.L.PlaySize, Direction = 0, AlignItems = FlexAlign.Center, HitTestPassThrough = true,
                Children =
                [
                    new BoxEl
                    {
                        Grow = 1f, Basis = 0f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center, HitTestPassThrough = true,
                        Children = [P.Held(st, 0f, left) with { Margin = new Edges4(hang, 0f, 0f, 0f) }],
                    },
                    P.Held(st, narrow ? S.NarrowGap : S.ClusterGap * k.U, middle),
                    new BoxEl
                    {
                        Grow = 1f, Basis = 0f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, HitTestPassThrough = true,
                        Children = [P.Held(st, narrow ? S.NarrowGap : S.EndGap * k.U, right.ToArray()) with { Shrink = 1f, MinWidth = 0f, Margin = new Edges4(0f, 0f, narrow ? hang : 0f, 0f) }],
                    },
                ],
            });
        }
    }

    /// <summary>Where the music comes out: the device's picture and its name, with the device list behind it.</summary>
    sealed class Device : Component
    {
        readonly Action<NodeHandle> _realized;
        readonly Action _toggle;
        NodeHandle _node;
        OverlayHandle? _open;
        IOverlayService? _overlay;
        StageTransportProps? _t;

        public Device()
        {
            _realized = h => _node = h;
            _toggle = Toggle;
        }

        public override Element Render()
        {
            var t = _t = UseProps<Props>().P.Transport;
            _overlay = UseContext(Overlay.Service);
            var k = StageLook.Of(t.Stage);
            var c = k.C;
            var device = t.Device();
            string tip = Strings.Player.PlayingOn(device.Name);
            if (k.L.DeviceIconOnly) return P.Button(in k, device.Glyph, tip, _toggle, new StageButton { Realized = _realized });
            float em = S.Device.At(k.U);
            return ToolTip.Wrap(new BoxEl
            {
                Height = k.L.B, MaxWidth = S.DeviceMax * k.U, Shrink = 1f, MinWidth = k.L.B, Direction = 0, AlignItems = FlexAlign.Center, Gap = S.DeviceGap * em,
                Padding = new Edges4(MathF.Round(S.DevicePad * em), 0f, MathF.Round(S.DevicePad * em), 0f), Corners = CornerRadius4.All(k.Style.ButtonCorner(k.L.B)),
                Fill = ColorF.Transparent, HoverFill = c.Wash, PressedFill = c.Press, BrushTransitionMs = S.AnswerMs,
                Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = _toggle, OnRealized = _realized,
                Children =
                [
                    P.GlyphOf(device.Glyph, S.Glyph.At(k.U), c.Soft) with { HoverColor = c.Ink },
                    k.Style.RowMeta.One(device.Name, k.U, c.Soft) with { Size = em, LineHeight = em * k.Style.RowMeta.Leading, HoverColor = c.Ink },
                ],
            }, tip);
        }

        void Toggle()
        {
            if (_open is { IsOpen: true } open) { open.Close(); return; }
            if (_overlay is not { } overlay || _t is not { } t) return;
            t.OpenDevicePicker();
            var opened = overlay.Open(() => _node, () => MenuFlyout.Create(t.DeviceItems(), () => _open?.Close(), size: OverlayFit.MenuSize),
                FlyoutPlacement.TopEdgeAlignedRight, new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss) { ConstrainToRootBounds = true });
            t.Stage.MenuOpen(true);
            opened.ClosedAction = () =>
            {
                if (ReferenceEquals(_open, opened)) _open = null;   // not the next one, opened while this was fading out
                t.Stage.MenuOpen(false);
            };
            _open = opened;
        }
    }
}
