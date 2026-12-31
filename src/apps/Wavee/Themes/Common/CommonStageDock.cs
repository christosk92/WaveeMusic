// ── Themes/Common/CommonStageDock.cs — the full-screen player's controls ─────────────────────────────────────
//
// The progress line between its two times, and under it one row: what is done with the song at the left, the transport in the middle, the sound at the
// right. The row is the same in every picture and beside every panel, so the play button never leaves its place (`Stage.Layout.Dock`). A narrow stage
// keeps the heart, previous, play, next and the dots; the rest is behind the dots.
//
// While music plays the row and the times fade after a moment; the line stays, and nothing moves (`CommonStageParts.WithControls`).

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

namespace Wavee.Themes.Common;

internal static class CommonStageDock
{
    public const string Key = "stage:dock";

    static readonly FormatCache<int> s_percent = FormatCache.Create<int>();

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
                    P.WithControls(st, new BoxEl { Key = "dock:elapsed", Shrink = 0f, Direction = 0, Children = [p.Transport.TimeText(false, s_time)] }),
                    // the line stays when the controls go, except under a video that has the screen
                    P.Fades(() => !P.Bare(st), new BoxEl
                    {
                        Key = "dock:seek", Grow = 1f, Shrink = 1f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center,
                        OnPointerMoveWithin = _ => st.OverControls(true), OnPointerExit = () => st.OverControls(false),
                        Children = [p.Transport.SeekBar(st.Scrubbing, s_line)],
                    }),
                    P.WithControls(st, new BoxEl { Key = "dock:remaining", Shrink = 0f, Direction = 0, Children = [p.Transport.TimeText(true, s_time)] }),
                ],
            };
        }
    }

    // one delegate each for the hosts' life: what they draw reads the stage's own state
    static readonly Func<SeekRailProps, Element> s_line = static r => Embed.Comp(new LineProps(r), static () => new Line());
    static readonly Func<TimeLabelProps, Element> s_time = static t => Embed.Comp(new TimeProps(t), static () => new Time());

    sealed record LineProps(SeekRailProps Rail);

    sealed class Line : Component
    {
        public override Element Render()
        {
            var rail = UseProps<LineProps>().Rail;
            var st = UseContext(Stage.StageContext)!;
            return StageStyle.Active.SeekRail(new PlayerSeekRequest(rail, st.Colours.Value, PlayerSeekForm.Stage));
        }
    }

    sealed record TimeProps(TimeLabelProps Time);

    /// <summary>A time. Its place is as wide as the widest it can read for this song (an invisible copy), so the line never moves; a press on the right one
    /// turns what is left into the whole length and back. A live stream has a mark there, or the way back to the live edge.</summary>
    sealed class Time : Component
    {
        public override Element Render()
        {
            var t = UseProps<TimeProps>().Time;
            var k = StageLook.Of(UseContext(Stage.StageContext)!);
            float size = Stage.Layout.TimeType.At(k.U);
            var digits = k.Style.RowMeta.Face("") with
            {
                Size = size, Color = k.C.Soft, FontFeatures = FontFeatures.TabularFigures, Wrap = TextWrap.NoWrap, MaxLines = 1, MinSize = 0f, AlignSelf = FlexAlign.Center,
            };
            if (t.LiveSlot) return Live(t, in k, digits);
            bool right = t.Remaining;
            float slop = MathF.Max(0f, 0.5f * (S.Reach - k.L.LineH));
            return new BoxEl
            {
                ZStack = true, Shrink = 0f, Height = k.L.LineH, HitSlop = right ? new Edges4(S.TimeReach, slop, S.TimeReach, slop) : default,
                Role = right ? AutomationRole.Button : AutomationRole.None, Focusable = right, AllowFocusOnInteraction = false,
                OnClick = right ? t.ToggleRemaining : null, Cursor = right ? CursorId.Hand : null,
                Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Children =
                [
                    digits with { Text = Prop.Of(t.Widest ?? s_widest), Color = ColorF.Transparent },
                    digits with { Text = Prop.Of(t.Label), JustifySelf = right ? FlexAlign.End : FlexAlign.Start, HoverColor = right ? k.C.Ink : k.C.Soft },
                ],
            };
        }

        static readonly Func<string> s_widest = static () => "-0:00";

        Element Live(TimeLabelProps t, in StageLook k, TextEl digits)
        {
            if (UseComputed(t.OffersGoLive).Value)
                return new BoxEl
                {
                    Height = k.L.LineH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false,
                    Cursor = CursorId.Hand, OnClick = t.GoLive, Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                    Children = [digits with { Text = Prop.Of(t.GoLiveText), Color = k.C.Accent, HoverColor = k.C.Ink }],
                };
            return new BoxEl
            {
                Height = k.L.LineH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Gap = S.LiveGap, HitTestVisible = false,
                Children =
                [
                    new BoxEl { Width = S.LiveDot, Height = S.LiveDot, Shrink = 0f, Corners = Radii.Circle(S.LiveDot), Fill = Tok.SystemFillCritical },
                    digits with { Text = Loc.Get(Strings.Play.Live), Color = k.C.Ink },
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

            var heart = Heart(in k, f.Saved, f.Like);
            var more = CommonStageSheet.More(p, in k);
            var previous = P.Button(in k, SegoeGlyphs.PreviousSolid, Loc.Get(Strings.Player.Previous), v.Previous, cluster with { Key = "dock:previous", Enabled = f.PrevEnabled });
            var play = Play(in k, f.Playing, f.PrimaryEnabled, v);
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
            if (f.Dj is { } dj) right.Add(DjPick(in k, dj));
            if (narrow) right.Add(more);
            else
            {
                right.Add(new BoxEl { Key = "dock:device", Direction = 0, Shrink = 1f, MinWidth = k.L.B, Children = [Embed.Comp(new Props(p), static () => new Device())] });
                right.Add(Embed.Comp(new Props(p), static () => new Mute()) with { Key = "dock:mute" });
                right.Add(Embed.Comp(new Props(p), static () => new Volume()) with { Key = "dock:volume" });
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

    /// <summary>The heart: filled in the accent once the song is saved.</summary>
    static Element Heart(in StageLook k, bool saved, Action? like)
        => ToolTip.Wrap(P.Plain(in k, saved ? Icons.HeartFill : Icons.Heart, like, new StageButton { Key = "dock:heart", On = saved, Enabled = like is not null, Glyph = S.ClusterGlyph })
            with { BlocksDragArm = true }, Loc.Get(saved ? Strings.Menu.Saved : Strings.Menu.SaveToLiked));

    /// <summary>The play button: a disc in the accent, or in a theme that draws no plates a ring that fills under the pointer.</summary>
    static Element Play(in StageLook k, bool playing, bool enabled, IPlayerVerbs verbs)
    {
        var c = k.C;
        bool ring = k.Style.PlayRing;
        float box = k.L.PlaySize;
        ColorF off = c.Ink with { A = S.DisabledAlpha };
        ColorF rest = ring ? ColorF.Transparent : enabled ? c.Accent : c.Line, ink = !enabled ? off : ring ? c.Ink : c.OnAccent;
        return new BoxEl
        {
            Key = "dock:play", Width = box, Height = box, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Corners = Radii.Circle(box),
            Fill = rest, HoverFill = enabled ? c.Accent : rest, PressedFill = enabled ? c.Accent : rest, BrushTransitionMs = S.AnswerMs,
            BorderWidth = ring ? S.PlayRingW : 0f, BorderColor = enabled ? c.Accent : off,
            HoverScale = enabled ? S.PlayHover : 1f, PressScale = enabled ? S.PlayPress : 1f,
            Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, IsEnabled = enabled, Cursor = enabled ? CursorId.Hand : null,
            OnClick = () => verbs.TogglePlay("stage.button"),
            Children = [P.GlyphOf(playing ? SegoeGlyphs.PauseSolid : SegoeGlyphs.PlaySolid, S.PlayGlyph.At(k.U), ink) with { HoverColor = enabled ? c.OnAccent : off }],
        };
    }

    /// <summary>"Let DJ pick": there while the AI DJ plays, in the DJ's own colour.</summary>
    static Element DjPick(in StageLook k, DjChrome dj)
    {
        bool plated = dj.CanPick && dj.PickFill != 0;
        ColorF fill = plated ? ColorScience.ToColor(dj.PickFill) : ColorF.Transparent;
        ColorF ink = !dj.CanPick ? k.C.Ink with { A = S.DisabledAlpha } : dj.PickInk != 0 ? ColorScience.ToColor(dj.PickInk) : plated ? ColorContrast.PickContrast(fill) : k.C.Accent;
        return ToolTip.Wrap(P.Plain(in k, Icons.RefineSparkle, dj.Jump, new StageButton { Key = "dock:dj", Enabled = dj.CanPick }) with
        {
            Fill = fill, HoverFill = plated ? ColorF.Lerp(fill, ink, S.PlayHover - 1f) : k.C.Wash, Enter = P.Faded, Exit = P.Faded, Transition = S.Swap,
            Children = [P.GlyphOf(Icons.RefineSparkle, S.Glyph.At(k.U), ink)],
        }, dj.Pick);
    }

    sealed class Mute : Component
    {
        public override Element Render()
        {
            var t = UseProps<Props>().P.Transport;
            var k = StageLook.Of(t.Stage);
            bool muted = t.Muted();
            return P.Button(in k, muted ? Icons.Mute : Icons.Volume, VolumeSlider.MuteTip(muted), t.ToggleMute, new StageButton { Enabled = VolumeSlider.Settable });
        }
    }

    sealed class Volume : Component
    {
        static readonly Slider.SliderOptions s_options = new()
        {
            ThumbToolTipValueConverter = static v => s_percent.Get(Math.Clamp((int)MathF.Round(v * 100f), 0, 100), static p => p + "%"),
        };
        readonly FloatSignal _level = new(0f);

        public override Element Render()
        {
            var t = UseProps<Props>().P.Transport;
            var k = StageLook.Of(t.Stage);
            UseSignalEffect(() => _level.SetIfChanged(t.Volume()));
            return VolumeSlider.Create(_level, t.SetVolume, s_options, length: S.VolumeW.At(k.U), thickness: k.L.B, style: k.Style.Sliders(k.C));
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
            opened.ClosedAction = () => { _open = null; t.Stage.MenuOpen(false); };
            _open = opened;
        }
    }
}
