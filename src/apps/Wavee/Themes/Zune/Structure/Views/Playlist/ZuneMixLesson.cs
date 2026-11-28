// ── Themes/Zune/Structure/Views/Playlist/ZuneMixLesson.cs — Zune's Learn Mix dialog and its tempo and key sheet (#48 Mix) ──────────────
//
// Zune's own look for the lesson (Themes/Common/CommonMixLesson.cs, CommonMixTempoKey.cs): flat on the ground, square corners and dots, the
// planes a faint lift of the primary ink, the titles in Zune's heading voice (lowercase, large: never shrunk, they wrap), the commands
// lowercase words (the primary in the accent), the comparison and the sheet's tabs two words, the toggle the engine's ToggleSwitch.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using Wavee.Themes.Common;
using E = Wavee.Themes.Zune.ZuneMixEditorRules;
using Z = Wavee.Themes.Zune.ZuneMixLessonRules;

namespace Wavee.Themes.Zune;

internal static class ZuneMixLesson
{
    /// <summary>The registered template of <see cref="ViewKeys.MixLesson"/>.</summary>
    public static Element Template(MixLessonProps p, in ViewContext ctx) => CommonMixLesson.Dialog(p, Look(), in ctx);

    /// <summary>The registered template of <see cref="ViewKeys.MixTempoKeySheet"/>.</summary>
    public static Element Sheet(MixTempoKeyProps p, in ViewContext ctx) => CommonMixTempoKey.Sheet(p, Look(), in ctx);

    static MixLessonLook Look()
    {
        // The lesson's commands are the touch target at every tier (a crossing never resizes them).
        float target = E.CompactTarget;
        return new MixLessonLook
        {
            // The planes are solid (they stack and turn over each other); flat, square, a step off the card.
            Card = Tok.FillLayerAlt, Corner = 0f, Plane = Tok.FillSolidSecondary, PlaneFocus = Tok.FillSolidTertiary,
            PlaneStroke = Tok.TextPrimary with { A = Z.LineAlpha }, MixPlane = Tok.FillSolidBase, PlaneCorner = 0f,
            PanelCard = Tok.TextPrimary with { A = Z.CardAlpha }, Pill = Tok.TextPrimary with { A = Z.PillAlpha }, Well = Tok.TextPrimary with { A = Z.WellAlpha },
            Square = 0f, Accent = Tok.AccentDefault, Success = Tok.SystemFillSuccess, Critical = Tok.SystemFillCritical, Quiet = Tok.TextPrimary with { A = Z.QuietAlpha },
            Rule = Tok.TextPrimary with { A = Z.LineAlpha }, Track = Tok.TextPrimary with { A = Z.TrackAlpha }, HandlePlate = Tok.FillSolidBase,
            TipPlate = Tok.FillSolidSecondary, FootReserve = Z.FootReserve,
            Title = static s => R.Type.RailHeader(s) with { Case = R.Case.For(LabelKind.Heading) },
            Sub = static s => R.Type.DenseMeta(s) with { Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label) },
            Segment = static s => R.Type.MicroMeta(s) with { Case = R.Case.For(LabelKind.Label) },
            PlaneName = static s => R.Type.DenseTitle(s) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label) },
            Meta = static s => R.Type.DenseMeta(s) with { Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label) },
            Readout = static s => R.Type.DenseMeta(s) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label) },
            Small = static s => R.Type.MicroMeta(s) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label) },
            Ruler = static s => R.Type.MicroMeta(s) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label) },
            Eyebrow = static s => R.Type.MicroMeta(s) with { Case = R.Case.For(LabelKind.Label) },
            CopyTitle = static s => R.Type.ModuleHeader(s) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Heading) },
            Body = static s => Ui.Body(s),
            Strong = static s => R.Type.DenseTitle(s) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label) },
            Caption = static s => R.Type.DenseMeta(s) with { Color = Tok.TextSecondary },
            Big = static s => R.Type.RailHeader(s) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label) },
            Primary = (key, label, act) => ZuneMixEditor.Word(key, label, act, target, primary: true, glyph: Icons.Forward),
            Secondary = (key, label, glyph, act) => ZuneMixEditor.Word(key, label, act, target, glyph: glyph),
            Glyph = (key, glyph, act, name) => ToolTip.Wrap(Controls.IconAction(glyph, act, size: target) with { Key = key }, name),
            Segmented = (key, a, b, first, pick) => Pair(key, a, b, first ? 0 : 1, i => pick(i == 0), target),
            SquareButton = (key, glyph, act, name, enabled) => ToolTip.Wrap(Controls.IconAction(glyph, act, size: target, isEnabled: enabled) with { Key = key }, name),
            Chip = (key, label, on, pick) => ZuneMixEditor.Word(key, label, pick, target, lit: on),
            Command = (key, label, act) => ZuneMixEditor.Word(key, label, act, target),
            Toggle = static (key, on, set) => Embed.Comp(new ToggleProps(on, set), static () => new FluentLessonToggle()) with { Key = key },
            Tabs = (key, a, b, sel, pick) => Pair(key, a, b, sel, pick, target),
        };
    }

    /// <summary>Two choices as words: the selected one in the primary ink, the other receded.</summary>
    static Element Pair(string key, string a, string b, int sel, Action<int> pick, float target) => new BoxEl
    {
        Key = key, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f,
        Children = [Word(key + ":0", a, sel == 0, () => pick(0), target), Word(key + ":1", b, sel == 1, () => pick(1), target)],
    };

    static Element Word(string key, string label, bool on, Action click, float target) => new BoxEl
    {
        Key = key, Direction = 0, AlignItems = FlexAlign.Center, Height = target, Shrink = 0f, Padding = new Edges4(E.WordPadX, 0f, E.WordPadX, 0f),
        HoverFill = R.Layer.RowHover, PressedFill = R.Layer.RowPressed, Role = AutomationRole.RadioButton, Focusable = true, Cursor = CursorId.Hand, OnClick = click,
        Children = [R.Type.DenseTitle(label) with { Color = on ? Tok.TextPrimary : Tok.TextTertiary, Case = R.Case.For(LabelKind.Command), MaxLines = 1,
            Wrap = TextWrap.NoWrap, BrushTransitionMs = CommonMixLessonRules.BrushMs }],
    };
}
