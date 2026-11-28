// ── Themes/Common/CommonMixLessonFluent.cs — the Fluent family's look for Learn Mix (WinUI and Classic, #48 Mix) ────────────────────
//
// WinUI and Classic are one family for the lesson (owner, 2026-11-26: "classic = winui"): stock Fluent controls on the window's material.
// The card is the dialog's plate (the solid base, the overlay corner and its stroke, as the house's own modal cards), the planes are
// cards on it, the commands are Button and AccentButton, the comparison and the sheet's tabs a SegmentedControl, the toggle a ToggleSwitch.
// Radii come from the theme's definition, so Classic keeps its own.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using L = Wavee.Themes.Common.CommonMixLessonRules;

namespace Wavee.Themes.Common;

public static class CommonMixLessonFluent
{
    /// <summary>The lesson in Fluent controls.</summary>
    public static MixLessonLook Look() => new()
    {
        Card = Tok.FillSolidBase, CardStroke = Tok.StrokeSurfaceDefault, Corner = Radii.Overlay,
        Plane = Tok.FillSolidSecondary, PlaneFocus = Tok.FillSolidTertiary, PlaneStroke = Tok.StrokeCardDefault, MixPlane = Tok.FillSolidBaseAlt,
        PlaneCorner = Radii.Overlay, PanelCard = Tok.FillSolidSecondary, PanelStroke = Tok.StrokeCardDefault, Pill = Tok.FillControlDefault,
        Well = Tok.FillSolidBaseAlt, Accent = Tok.AccentDefault, Success = Tok.SystemFillSuccess, Critical = Tok.SystemFillCritical, Quiet = Tok.TextTertiary,
        Rule = Tok.StrokeDividerDefault, Track = Tok.FillControlStrong, HandlePlate = Tok.FillControlSolid, TipPlate = Tok.FillSolidTertiary,
        FootReserve = FluentLessonRules.FootReserve,
        Title = static s => Ui.Subtitle(s),
        Sub = static s => Ui.Caption(s) with { Color = Tok.TextSecondary },
        Segment = static s => Ui.Caption(s),
        PlaneName = static s => Ui.BodyStrong(s),
        Meta = static s => Ui.Caption(s) with { Color = Tok.TextSecondary },
        Readout = static s => Ui.Body(s) with { Color = Tok.TextPrimary, Wrap = TextWrap.NoWrap },
        Small = static s => Ui.Caption(s) with { Color = Tok.TextPrimary },
        Ruler = static s => Ui.Caption(s) with { Color = Tok.TextTertiary },
        Eyebrow = static s => Ui.Caption(s) with { Weight = FluentLessonRules.Strong, Case = TextCase.Upper },
        CopyTitle = static s => Ui.Subtitle(s),
        Body = static s => Ui.Body(s),
        Strong = static s => Ui.BodyStrong(s),
        Caption = static s => Ui.Caption(s) with { Color = Tok.TextSecondary },
        Big = static s => Ui.Subtitle(s),
        Primary = static (key, label, act) => Button.Create(label, act, ButtonAppearance.Accent, ControlSize.Large, Icons.Forward) with { Key = key },
        Secondary = static (key, label, glyph, act) => Button.Create(label, act, ButtonAppearance.Standard, ControlSize.Large, glyph) with { Key = key },
        Glyph = static (key, glyph, act, name) => ToolTip.Wrap(IconButton.Create(glyph, act) with
            { Key = key, MinWidth = FluentLessonRules.Target, MinHeight = FluentLessonRules.Target }, name),
        Segmented = static (key, a, b, first, pick) => Choice(key, a, b, first ? 0 : 1, i => pick(i == 0)),
        SquareButton = static (key, glyph, act, name, enabled) => ToolTip.Wrap(Button.Create("", act, ButtonAppearance.Standard, ControlSize.Medium, glyph, isEnabled: enabled) with
            { Key = key, MinWidth = L.SquareSize, Width = L.SquareSize, Height = L.SquareSize, Padding = default }, name),
        Chip = static (key, label, on, pick) => Button.Create(label, pick, on ? ButtonAppearance.Accent : ButtonAppearance.Standard, ControlSize.Medium) with { Key = key },
        Command = static (key, label, act) => Button.Create(label, act, ButtonAppearance.Standard, ControlSize.Medium) with { Key = key },
        Toggle = static (key, on, set) => Embed.Comp(new ToggleProps(on, set), static () => new FluentLessonToggle()) with { Key = key },
        Tabs = static (key, a, b, sel, pick) => Choice(key, a, b, sel, pick),
    };

    /// <summary>Two choices as WinUI's SegmentedControl: a recessed plate, each choice a button, the selected one raised with the accent pill
    /// under its word.</summary>
    static Element Choice(string key, string a, string b, int sel, Action<int> pick)
    {
        Element Item(int i, string label)
        {
            bool on = sel == i;
            var kids = new List<Element>(2)
            {
                Ui.Body(label) with { Color = on ? Tok.TextPrimary : Tok.TextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap, JustifySelf = FlexAlign.Center,
                    AlignSelf = FlexAlign.Center, BrushTransitionMs = L.BrushMs },
            };
            kids.Add(new BoxEl
            {
                JustifySelf = FlexAlign.Center, AlignSelf = FlexAlign.End, Width = FluentLessonRules.PillW, Height = FluentLessonRules.PillH,
                Margin = new Edges4(0f, 0f, 0f, FluentLessonRules.PillBottom), Corners = CornerRadius4.All(FluentLessonRules.PillH / 2f),
                Fill = on ? Tok.AccentDefault : ColorF.Transparent, BrushTransitionMs = L.BrushMs, HitTestVisible = false,
            });
            ColorF rest = on ? Tok.FillControlDefault : ColorF.Transparent;
            return new BoxEl
            {
                Key = key + ":" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), ZStack = true, Shrink = 0f, AlignItems = FlexAlign.Center,
                Justify = FlexJustify.Center, Padding = new Edges4(FluentLessonRules.SegPadX, 0f, FluentLessonRules.SegPadX, 0f), MinHeight = FluentLessonRules.SegH,
                Corners = Radii.ControlAll, Fill = rest, HoverFill = on ? rest : Tok.FillSubtleSecondary, PressedFill = on ? rest : Tok.FillSubtleTertiary,
                BrushTransitionMs = L.BrushMs, Role = AutomationRole.RadioButton, Focusable = true, Cursor = CursorId.Hand, OnClick = () => pick(i), Children = kids.ToArray(),
            };
        }
        return new BoxEl
        {
            Key = key, Direction = 0, Gap = FluentLessonRules.SegGap, Shrink = 0f, Padding = Edges4.All(FluentLessonRules.SegGap), Corners = Radii.ControlAll,
            Fill = Tok.FillControlAltSecondary, BorderColor = Tok.StrokeControlDefault, BorderWidth = 1f,
            Children = [Item(0, a), Item(1, b)],
        };
    }
}

internal sealed record ToggleProps(bool On, Action<bool> Set);

/// <summary>A ToggleSwitch on the lesson's value: its signal follows the props (the core owns the value).</summary>
internal sealed class FluentLessonToggle : Component
{
    public override Element Render()
    {
        var p = UseProps<ToggleProps>();
        var on = UseSignal(p.On);
        bool want = p.On;
        UseEffect(() => { on.Value = want; }, DepKey.From(want));
        var set = p.Set;
        // The switch alone (no On / Off words, no WinUI 154 column): it sits at its row's right edge with the other rows' values.
        return ToggleSwitch.Create(on, v => { if (v != want) set(v); }, style: ToggleSwitch.DefaultStyle with { MinWidth = 0f });
    }
}

/// <summary>The Fluent look's own measures.</summary>
public static class FluentLessonRules
{
    /// <summary>The room the foot takes under the stage, a glyph button's target, a strong word's weight.</summary>
    public const float FootReserve = 236f, Target = 40f;
    public const ushort Strong = 600;
    /// <summary>The segmented control: a choice's height and side padding, the gap and plate padding, the selection pill under the word.</summary>
    public const float SegH = 32f, SegPadX = 14f, SegGap = 2f, PillW = 16f, PillH = 3f, PillBottom = 1f;
}
