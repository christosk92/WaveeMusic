// ── Themes/WinUi/Structure/Views/Detail/WinUiDaylistStrip.cs — WinUI's daylist strip (`Playlist.Daylist`): how long this edition of the list still lasts ────
//
// In the hero's words, under the facts: the flip clock and "Next update at 18:00", or either alone (Settings, Appearance, Daylist clock). Once the edition has ended there are no
// digits to flip: a ring stands in for them beside "Updating your daylist…", a full still one beside "Your next daylist is running late". Its words wear the page's third ink; over
// a bleeding cover that is too faint, and they take the hero's quiet one.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's daylist strip.</summary>
internal static class WinUiDaylistStrip
{
    /// <summary>The registered template of <see cref="ViewKeys.PlaylistDaylist"/>. The row has the cells' height whatever stands in it, so nothing under it moves.</summary>
    public static Element Template(PlaylistDaylistProps p, in ViewContext ctx)
    {
        if (p.Phase == DaylistCountdown.Phase.Idle) return new BoxEl();
        WinUiHeroForm form = WinUiDetailTiers.HeroOf(ctx.Tier());
        ColorF ink = form.Bleeds ? WinUiDetailFrame.QuietInk(form) : Tok.TextTertiary;
        bool over = p.Phase == DaylistCountdown.Phase.Rolling;
        var kids = new List<Element>(2);
        if (over) kids.Add(p.Late ? ProgressRing.Determinate(1f, Controls.FlipCompactRowHeight, foreground: ink, track: Tok.StrokeControlStrongDefault) : ProgressRing.Indeterminate(Controls.FlipCompactRowHeight));
        else if (p.Cells) kids.Add(Clock(p, Design.Palette.TextInk(p.Accent())));
        if ((over ? Loc.Get(p.Late ? Strings.Home.Daylist.Late : Strings.Home.DaylistUpdating) : p.Caption) is { } words)
            kids.Add(Caption(words) with { Color = ink, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f });
        return new BoxEl
        {
            Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, Wrap = true, MinHeight = Controls.FlipCompactRowHeight, Children = kids.ToArray(),
        };
    }

    static Element Clock(PlaylistDaylistProps p, ColorF ink)
    {
        Element Digit(string key, int digit) => Controls.FlipDigit(digit, Controls.FlipCompactRowHeight, ink) with { Key = key };
        Element Colon(string key) => new BoxEl
        {
            Key = key, Width = WinUiDetailRules.ClockColonW, Height = Controls.FlipCompactRowHeight, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Children = [new TextEl(":") { Size = WinUiDetailRules.ClockColonSize, Weight = WinUiDetailRules.ClockColonWeight, Color = ink, FontFamily = WinUiDetailRules.ClockFont }],
        };
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f,
            Children =
            [
                Digit("h1", p.Hours / 10), Digit("h0", p.Hours % 10), Colon("c1"), Digit("m1", p.Minutes / 10), Digit("m0", p.Minutes % 10), Colon("c2"),
                Digit("s1", p.Seconds / 10), Digit("s0", p.Seconds % 10),
            ],
        };
    }
}
