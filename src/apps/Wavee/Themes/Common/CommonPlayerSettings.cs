// ── Themes/Common/CommonPlayerSettings.cs — rows of settings in a player's colours ───────────────────────────────
//
// The full screen's panel settings, the settings under its list of pictures and the mini player's options are the same rows: a name, and at the end of
// the row what changes it. A row reads its own value, so a change draws that row alone; a press anywhere on a switch's row turns the switch.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

using N = Wavee.Themes.Common.CommonPlayerSettingsRules;

namespace Wavee.Themes.Common;

/// <summary>How a set of rows stands: the player's colours, its type, a row's least height, its air at both ends and its corner, and the theme's
/// sliders.</summary>
internal sealed record PlayerSettingsFace(IReadSignal<PlayerColours> Colours, float Text, float Row, float Pad, float Corner, Func<PlayerColours, PlayerSliderLook> Sliders);

internal static class CommonPlayerSettings
{
    /// <summary>On or off.</summary>
    public static Element Switch(PlayerSettingsFace face, string key, string label, Func<bool> on, Action<bool> set, bool enabled = true, string? note = null)
        => Embed.Comp(new SwitchProps(face, label, on, set, enabled, note), static () => new SwitchRow()) with { Key = key };

    /// <summary>A number on a line.</summary>
    public static Element Slide(PlayerSettingsFace face, string key, string label, Func<float> value, Action<float> set, Slider.SliderOptions range, float length)
        => Embed.Comp(new SlideProps(face, label, value, set, range, length), static () => new SlideRow()) with { Key = key };

    /// <summary>One of a few, by name.</summary>
    public static Element Choice(PlayerSettingsFace face, string key, string label, string[] names, Func<int> chosen, Action<int> choose)
        => Embed.Comp(new ChoiceProps(face, label, names, chosen, choose), static () => new ChoiceRow()) with { Key = key };

    /// <summary>A value moved a step at a time.</summary>
    public static Element Step(PlayerSettingsFace face, string key, string label, Func<string> value, string less, string more, Action<int> step)
        => Embed.Comp(new StepProps(face, label, value, less, more, step), static () => new StepRow()) with { Key = key };

    /// <summary>Something to do, or somewhere to go; <paramref name="value"/> stands at the end of the row.</summary>
    public static Element Command(PlayerSettingsFace face, string key, string label, Action run, string? value = null)
        => Embed.Comp(new CommandProps(face, label, run, value), static () => new CommandRow()) with { Key = key };

    // ── what a row is made of ────────────────────────────────────────────────────────────

    static TextEl Words(PlayerSettingsFace f, string text, ColorF ink, float scale = 1f) => new(text)
    {
        Size = f.Text * scale, LineHeight = f.Text * scale * N.Leading, Color = ink,
    };

    static BoxEl Row(PlayerSettingsFace f, in PlayerColours c, string label, Element control, bool enabled = true, string? note = null, Action? press = null)
    {
        ColorF ink = enabled ? c.Ink : c.Ink with { A = N.DisabledAlpha };
        var name = Words(f, label, ink) with { Wrap = TextWrap.Wrap, MinWidth = 0f };
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween, Gap = N.Between, MinHeight = f.Row, Shrink = 0f,
            Padding = new Edges4(f.Pad, N.RowAir, f.Pad, N.RowAir), Corners = CornerRadius4.All(f.Corner),
            Fill = ColorF.Transparent, HoverFill = press is null ? ColorF.Transparent : c.Wash, PressedFill = press is null ? ColorF.Transparent : c.Press,
            OnClick = press, Focusable = false, AllowFocusOnInteraction = false, Cursor = press is null ? null : CursorId.Hand,
            Children =
            [
                new BoxEl
                {
                    Direction = 1, Shrink = 1f, MinWidth = 0f, HitTestVisible = false,
                    Children = note is { Length: > 0 } ? [name, Words(f, note, c.Soft, N.NoteSize) with { Wrap = TextWrap.Wrap, MinWidth = 0f }] : [name],
                },
                control,
            ],
        };
    }

    static BoxEl Button(PlayerSettingsFace f, in PlayerColours c, Action press) => new()
    {
        MinWidth = N.Button, Height = N.Button, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Padding = new Edges4(N.ButtonPad, 0f, N.ButtonPad, 0f),
        Corners = CornerRadius4.All(f.Corner), Fill = ColorF.Transparent, HoverFill = c.Wash, PressedFill = c.Press,
        Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = press,
    };

    // ── the rows ──────────────────────────────────────────────────────────────────

    sealed record SwitchProps(PlayerSettingsFace Face, string Label, Func<bool> On, Action<bool> Set, bool Enabled, string? Note);

    sealed class SwitchRow : Component
    {
        readonly Signal<bool> _on = new(false);
        readonly Action _press;
        SwitchProps? _p;

        public SwitchRow() => _press = () => _p!.Set(!_on.Peek());

        public override Element Render()
        {
            var p = _p = UseProps<SwitchProps>();
            var c = p.Face.Colours.Value;
            UseSignalEffect(() => _on.SetIfChanged(_p!.On()));
            return Row(p.Face, in c, p.Label, ToggleSwitch.Create(_on, on => _p!.Set(on), isEnabled: p.Enabled, style: CommonPlayerControls.Switch(in c)), p.Enabled, p.Note, p.Enabled ? _press : null);
        }
    }

    sealed record SlideProps(PlayerSettingsFace Face, string Label, Func<float> Value, Action<float> Set, Slider.SliderOptions Range, float Length);

    sealed class SlideRow : Component
    {
        readonly FloatSignal _value = new(0f);
        SlideProps? _p;

        public override Element Render()
        {
            var p = _p = UseProps<SlideProps>();
            var c = p.Face.Colours.Value;
            UseSignalEffect(() => _value.SetIfChanged(_p!.Value()));
            var look = p.Face.Sliders(c);
            return Row(p.Face, in c, p.Label, Slider.Create(_value, v => _p!.Set(v), p.Range, length: p.Length, thickness: N.SliderBand, style: look.Style, parts: look.Parts));
        }
    }

    sealed record ChoiceProps(PlayerSettingsFace Face, string Label, string[] Names, Func<int> Chosen, Action<int> Choose);

    sealed class ChoiceRow : Component
    {
        public override Element Render()
        {
            var p = UseProps<ChoiceProps>();
            var c = p.Face.Colours.Value;
            int chosen = p.Chosen();
            var buttons = new Element[p.Names.Length];
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                bool on = i == chosen;
                buttons[i] = Button(p.Face, in c, () => p.Choose(index)) with
                {
                    Key = "choice:" + i, Role = AutomationRole.RadioButton, ZStack = true,
                    Children =
                    [
                        Words(p.Face, p.Names[i], on ? c.Ink : c.Soft) with { Wrap = TextWrap.NoWrap, HoverColor = c.Ink, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center },
                        new BoxEl
                        {
                            Height = N.Foot, AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Stretch, Corners = CornerRadius4.All(N.FootCorner), Fill = on ? c.Accent : ColorF.Transparent, HitTestVisible = false,
                        },
                    ],
                };
            }
            return Row(p.Face, in c, p.Label, new BoxEl { Direction = 0, Shrink = 0f, Gap = N.ButtonGap, Children = buttons });
        }
    }

    sealed record StepProps(PlayerSettingsFace Face, string Label, Func<string> Value, string Less, string More, Action<int> Step);

    sealed class StepRow : Component
    {
        public override Element Render()
        {
            var p = UseProps<StepProps>();
            var c = p.Face.Colours.Value;
            Element Sign(string glyph, string tip, int step) => ToolTip.Wrap(Button(p.Face, in c, () => p.Step(step)) with
            {
                Key = "step:" + step, Children = [new TextEl(glyph) { Size = p.Face.Text, LineHeight = p.Face.Text, FontFamily = Tok.Definition.Fonts.Icon, Color = c.Ink }],
            }, tip);
            return Row(p.Face, in c, p.Label, new BoxEl
            {
                Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center,
                Children =
                [
                    Sign(Icons.Remove, p.Less, -1),
                    Words(p.Face, p.Value(), c.Ink) with { Width = N.StepValue * p.Face.Text, TextAlign = TextAlign.Center, Wrap = TextWrap.NoWrap, FontFeatures = FontFeatures.TabularFigures },
                    Sign(Icons.Add, p.More, 1),
                ],
            });
        }
    }

    sealed record CommandProps(PlayerSettingsFace Face, string Label, Action Run, string? Value);

    sealed class CommandRow : Component
    {
        public override Element Render()
        {
            var p = UseProps<CommandProps>();
            var c = p.Face.Colours.Value;
            Element end = p.Value is { Length: > 0 } value ? Words(p.Face, value, c.Soft) with { Wrap = TextWrap.NoWrap } : new BoxEl { HitTestVisible = false };
            return Row(p.Face, in c, p.Label, end, press: p.Run) with { Role = AutomationRole.Button, Focusable = true };
        }
    }
}
