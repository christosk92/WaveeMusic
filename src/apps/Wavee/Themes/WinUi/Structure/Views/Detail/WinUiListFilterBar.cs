// ── Themes/WinUi/Structure/Views/Detail/WinUiListFilterBar.cs — WinUI's list filter bar (`List.FilterBar`) ──────────────────────────
//
// A playlist's own views as WinUI pills: 32 tall on a full corner, the control fill and stroke at rest, the selected one filled in the accent
// with the on-accent ink at 600; the Notes toggle first as a control-corner button ("“ Notes on" in the accent text), a hairline between it
// and the views. While a view is on, its caption stands under them on the accent wash. Every part keeps its 32 plate; at Compact it is a 40 target
// through its hit slop (40-tall plates under the pinned band were too big, the owner 2026-12-15), and the line's air is centred.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Themes.Common;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

internal static class WinUiListFilterBar
{
    /// <summary>The registered template of <see cref="ViewKeys.ListFilterBar"/>.</summary>
    public static Element Template(ListFilterBarProps p, in ViewContext ctx)
    {
        if (p.Titles.Length == 0) return new BoxEl { Key = "list-filters:off", HitTestVisible = false };
        float h = Controls.ChipHeight;
        Edges4 slop = WinUiDetailTiers.ColumnOf(ctx.Tier()) == WidthTier.Compact ? WinUiDetailRules.CompactChipSlop : default;
        Element? notes = p.NotesOn is bool on ? NotesButton(on, p.ToggleNotes, h, slop) : null;
        var chips = CommonListFilterBar.Chips(p, (key, label, sel, click, tip) => Pill(key, label, sel, click, tip, h, slop), Loc.Get(Strings.Detail.Filter.AllChip));
        var divider = new BoxEl { Width = 1f, Height = WinUiDetailRules.FilterDividerHeight, Shrink = 0f, Fill = Tok.StrokeDividerDefault, Margin = new Edges4(Spacing.XS, 0f, Spacing.XS, 0f) };
        return CommonListFilterBar.Compose(p, notes, divider, chips, Caption, WinUiDetailRules.ChipRailFade, WinUiDetailRules.ChipRailAir);
    }

    static Element Pill(string key, string label, bool on, Action? click, string? tip, float h, Edges4 slop)
        => CommonListFilterBar.Button(key, new BoxEl
        {
            Direction = 0, Height = h, MinWidth = h + slop.Top + slop.Bottom, HitSlop = slop, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Padding = new Edges4(WinUiDetailRules.FilterPillPadX, 0f, WinUiDetailRules.FilterPillPadX, 0f), Corners = CornerRadius4.All(h / 2f),
            Fill = on ? Tok.AccentDefault : Tok.FillControlDefault, HoverFill = on ? Tok.AccentSecondary : Tok.FillControlSecondary,
            PressedFill = on ? Tok.AccentTertiary : Tok.FillControlTertiary,
            BorderColor = on ? Tok.AccentDefault : Tok.StrokeControlDefault, BorderWidth = 1f,
            Children =
            [
                new TextEl(label)
                {
                    Size = R.Type.DenseTitle("").Size, LineHeight = R.Type.DenseTitle("").LineHeight, Weight = (ushort)(on ? 600 : 400),
                    Color = on ? Tok.TextOnAccentPrimary : Tok.TextPrimary, Wrap = TextWrap.NoWrap, MaxLines = 1,
                },
            ],
        }, click, tip);

    static Element NotesButton(bool on, Action? click, float h, Edges4 slop)
        => CommonListFilterBar.Button("notes", new BoxEl
        {
            Direction = 0, Height = h, HitSlop = slop, AlignItems = FlexAlign.Center, Gap = Spacing.S, Padding = new Edges4(Spacing.M, 0f, Spacing.M, 0f),
            Corners = CornerRadius4.All(Radii.Control), BorderColor = Tok.StrokeControlDefault, BorderWidth = 1f,
            Fill = on ? Tok.FillControlSecondary : Tok.FillSubtleTransparent, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
            Children =
            [
                new TextEl("“")
                {
                    Size = WinUiDetailRules.FilterMarkSize, LineHeight = R.Type.DenseTitle("").LineHeight, Weight = 700,
                    Color = on ? Tok.AccentTextPrimary : Tok.TextSecondary, MaxLines = 1, Shrink = 0f,
                },
                new TextEl(Loc.Get(on ? Strings.Detail.NotesOn : Strings.Detail.NotesOff))
                {
                    Size = R.Type.DenseTitle("").Size, LineHeight = R.Type.DenseTitle("").LineHeight, Color = on ? Tok.AccentTextPrimary : Tok.TextPrimary,
                    Wrap = TextWrap.NoWrap, MaxLines = 1,
                },
            ],
        }, click);

    static Element Caption(string text) => new BoxEl
    {
        Direction = 0, Height = ListFilterBarProps.CaptionLine, AlignItems = FlexAlign.Center, MinWidth = 0f, Shrink = 1f, ClipToBounds = true,
        Padding = new Edges4(Spacing.M, 0f, Spacing.M, 0f), Corners = CornerRadius4.All(Radii.Control), Fill = Tok.AccentSubtle,
        Children =
        [
            new TextEl(text)
            {
                Size = R.Type.TrackMeta("").Size, LineHeight = R.Type.TrackMeta("").LineHeight, Color = Tok.TextPrimary,
                Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
            },
        ],
    };
}
