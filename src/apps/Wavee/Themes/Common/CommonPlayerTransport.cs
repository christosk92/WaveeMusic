// ── Themes/Common/CommonPlayerTransport.cs — the controls the full-screen and the mini player have in common ───────────────
//
// The heart, the play button, "Let DJ pick", the speaker and its line, the two times and the progress line: one drawing of each, in the song's colours and at
// the sizes the player's own layout gives (`Stage.Layout`: a button's box, the play button's, the line's row, the unit). Where they stand is each player's:
// `CommonStageDock` and `CommonMini`.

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

internal static class CommonPlayerTransport
{
    static readonly FormatCache<int> s_percent = FormatCache.Create<int>();

    /// <summary>A share of the volume in words.</summary>
    public static string Percent(float v) => s_percent.Get(Math.Clamp((int)MathF.Round(v * 100f), 0, 100), static p => p + "%");

    // ══ THE LINE AND ITS TIMES ═══════════════════════════════════════════════════════════════════════════════════════════

    // one delegate each for the hosts' life (`StageTransportProps.SeekBar`, `TimeText`): what they draw reads the player's own state

    /// <summary>The progress line across the full screen, between the mini player's times, and along the foot of its window.</summary>
    public static readonly Func<SeekRailProps, Element>
        StageLine = static r => Embed.Comp(new LineProps(r, PlayerSeekForm.Stage), static () => new Line()),
        RowLine = static r => Embed.Comp(new LineProps(r, PlayerSeekForm.Row), static () => new Line()),
        EdgeLine = static r => Embed.Comp(new LineProps(r, PlayerSeekForm.Edge), static () => new Line());

    /// <summary>A time beside the line.</summary>
    public static readonly Func<TimeLabelProps, Element> TimeLabel = static t => Embed.Comp(new TimeProps(t), static () => new Time());

    sealed record LineProps(SeekRailProps Rail, PlayerSeekForm Form);

    sealed class Line : Component
    {
        public override Element Render()
        {
            var p = UseProps<LineProps>();
            var st = UseContext(Stage.StageContext)!;
            return StageStyle.Active.SeekRail(new PlayerSeekRequest(p.Rail, st.Colours.Value, p.Form));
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
                ZStack = true, Shrink = 0f, Height = k.L.LineH, HitSlop = right ? new Edges4(S.TimeReach, slop + k.L.TimeLift, S.TimeReach, slop - k.L.TimeLift) : default,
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

    // ══ THE BUTTONS ══════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What the heart says under the pointer.</summary>
    public static string HeartTip(bool saved) => Loc.Get(saved ? Strings.Menu.Saved : Strings.Menu.SaveToLiked);

    /// <summary>A song's heart; an episode is kept with a plus and a tick, as everywhere.</summary>
    public static string HeartGlyph(bool episode, bool saved) => ActionIcons.Resolve(episode ? ActionIcons.Save : ActionIcons.Heart, saved).Glyph ?? Icons.Heart;

    /// <summary>The heart: filled in the accent once the song is saved.</summary>
    public static Element Heart(in StageLook k, bool episode, bool saved, Action? like)
        => ToolTip.Wrap(P.Plain(in k, HeartGlyph(episode, saved), like, new StageButton { Key = "dock:heart", On = saved, Enabled = like is not null, Glyph = S.ClusterGlyph })
            with { BlocksDragArm = true }, HeartTip(saved));

    /// <summary>The play button: a disc in the accent, or in a theme that draws no plates a ring that fills under the pointer.</summary>
    public static BoxEl Play(in StageLook k, string key, in StageSize glyph, bool playing, bool enabled, Action press)
    {
        var c = k.C;
        bool ring = k.Style.PlayRing;
        float box = k.L.PlaySize;
        ColorF off = c.Ink with { A = S.DisabledAlpha };
        ColorF rest = ring ? ColorF.Transparent : enabled ? c.Accent : c.Line, ink = !enabled ? off : ring ? c.Ink : c.OnAccent;
        return new BoxEl
        {
            Key = key, Width = box, Height = box, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Corners = Radii.Circle(box),
            Fill = rest, HoverFill = enabled ? c.Accent : rest, PressedFill = enabled ? c.Accent : rest, BrushTransitionMs = S.AnswerMs,
            BorderWidth = ring ? S.PlayRingW : 0f, BorderColor = enabled ? c.Accent : off,
            HoverScale = enabled ? S.PlayHover : 1f, PressScale = enabled ? S.PlayPress : 1f,
            Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, IsEnabled = enabled, Cursor = enabled ? CursorId.Hand : null,
            OnClick = press,
            Children = [P.GlyphOf(playing ? SegoeGlyphs.PauseSolid : SegoeGlyphs.PlaySolid, glyph.At(k.U), ink) with { HoverColor = enabled ? c.OnAccent : off }],
        };
    }

    /// <summary>"Let DJ pick": there while the AI DJ plays, in the DJ's own colour.</summary>
    public static Element DjPick(in StageLook k, DjChrome dj)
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

    // ══ THE SOUND ════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The speaker: mute and back.</summary>
    public static Element Mute(StageTransportProps t) => Embed.Comp(new SoundProps(t, 0f), static () => new MuteButton()) with { Key = "dock:mute" };

    /// <summary>The volume's line, <paramref name="length"/> long (DIP).</summary>
    public static Element Volume(StageTransportProps t, float length) => Embed.Comp(new SoundProps(t, length), static () => new VolumeLine()) with { Key = "dock:volume" };

    sealed record SoundProps(StageTransportProps T, float Length);

    sealed class MuteButton : Component
    {
        public override Element Render()
        {
            var t = UseProps<SoundProps>().T;
            var k = StageLook.Of(t.Stage);
            bool muted = t.Muted();
            return P.Button(in k, muted ? Icons.Mute : Icons.Volume, VolumeSlider.MuteTip(muted), t.ToggleMute, new StageButton { Enabled = VolumeSlider.Settable });
        }
    }

    sealed class VolumeLine : Component
    {
        static readonly Slider.SliderOptions s_options = new() { ThumbToolTipValueConverter = Percent };
        readonly FloatSignal _level = new(0f);

        public override Element Render()
        {
            var p = UseProps<SoundProps>();
            var t = p.T;
            var k = StageLook.Of(t.Stage);
            UseSignalEffect(() => _level.SetIfChanged(t.Volume()));
            var look = k.Style.Sliders(k.C);
            return VolumeSlider.Create(_level, t.SetVolume, s_options, length: p.Length, thickness: k.L.B, style: look.Style, parts: look.Parts);
        }
    }
}
