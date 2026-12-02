// ── Themes/Classic/Structure/Views/Liked/ClassicListFilterBar.cs — Classic's list filter bar (`List.FilterBar`) ──────────────────────
//
// A playlist's own views as Classic's flat text buttons: 32 tall on the control corner, no plate at rest (a subtle one on hover), the selected
// one on the accent wash in the accent text at 600; the Notes toggle first ("“ Notes on" on the same wash), a hairline between it and the
// views. While a view is on, its caption runs under them in the secondary ink.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Themes.Common;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Classic;

internal static class ClassicListFilterBar
{
    /// <summary>The registered template of <see cref="ViewKeys.ListFilterBar"/>.</summary>
    public static Element Template(ListFilterBarProps p, in ViewContext ctx)
    {
        if (p.Titles.Length == 0) return new BoxEl { Key = "list-filters:off", HitTestVisible = false };
        Element? notes = p.NotesOn is bool on
            ? Flat("notes", "“  " + Loc.Get(on ? Strings.Detail.NotesOn : Strings.Detail.NotesOff), on, p.ToggleNotes, null)
            : null;
        var chips = CommonListFilterBar.Chips(p, static (key, label, sel, click, tip) => Flat(key, label, sel, click, tip), Loc.Get(Strings.Detail.Filter.AllChip));
        var divider = new BoxEl { Width = 1f, Height = ClassicLikedRules.FilterDividerHeight, Shrink = 0f, Fill = Tok.StrokeDividerDefault, Margin = new Edges4(Spacing.XS, 0f, Spacing.XS, 0f) };
        return CommonListFilterBar.Compose(p, notes, divider, chips, Caption, ClassicLikedRules.InlineChipFade);
    }

    static Element Flat(string key, string label, bool on, Action? click, string? tip)
        => CommonListFilterBar.Button(key, new BoxEl
        {
            Direction = 0, Height = Controls.ChipHeight, AlignItems = FlexAlign.Center, Padding = new Edges4(Spacing.M, 0f, Spacing.M, 0f),
            Corners = CornerRadius4.All(Radii.Control),
            Fill = on ? Tok.AccentSubtle : Tok.FillSubtleTransparent, HoverFill = on ? Tok.AccentSubtle : Tok.FillSubtleSecondary,
            PressedFill = Tok.FillSubtleTertiary,
            Children =
            [
                new TextEl(label)
                {
                    Size = ClassicTrackRowLayout.BodySize, LineHeight = ClassicTrackRowLayout.BodyLine, Weight = (ushort)(on ? 600 : 400),
                    Color = on ? Tok.AccentTextPrimary : Tok.TextPrimary, Wrap = TextWrap.NoWrap, MaxLines = 1,
                },
            ],
        }, click, tip);

    static Element Caption(string text) => new TextEl(text)
    {
        Size = ClassicTrackRowLayout.CaptionSize + 1f, LineHeight = ClassicTrackRowLayout.CaptionLine + 2f, Color = Tok.TextSecondary,
        Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
    };
}
