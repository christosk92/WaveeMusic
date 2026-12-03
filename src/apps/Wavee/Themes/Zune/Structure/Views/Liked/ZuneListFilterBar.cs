// ── Themes/Zune/Structure/Views/Liked/ZuneListFilterBar.cs — Zune's list filter bar (`List.FilterBar`) ──────────────────────────────
//
// A playlist's own views as Zune's pivots: lower-case words, the selected one in the primary ink over a 2 accent underline, the rest in the
// secondary ink; "notes on" first in the accent (a quote mark before it), "notes off" in the secondary ink, a hairline between it and the
// views. While a view is on, its caption runs under them in the light body ("live versions of your top songs · 6 songs").

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Themes.Common;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Z = Wavee.Themes.Zune.ZunePlaylistRules;

namespace Wavee.Themes.Zune;

internal static class ZuneListFilterBar
{
    /// <summary>The registered template of <see cref="ViewKeys.ListFilterBar"/>.</summary>
    public static Element Template(ListFilterBarProps p, in ViewContext ctx)
    {
        if (p.Titles.Length == 0) return new BoxEl { Key = "list-filters:off", HitTestVisible = false };
        float target = ZunePlaylistTiers.Of(ctx.Tier()).Target;
        Element? notes = p.NotesOn is bool on
            ? Word("notes", "“ " + Loc.Get(on ? Strings.Detail.NotesOn : Strings.Detail.NotesOff), on ? Tok.AccentTextPrimary : Tok.TextSecondary, false,
                   p.ToggleNotes, null, target)
            : null;
        var chips = CommonListFilterBar.Chips(p, (key, label, sel, click, tip) => Word(key, label, sel ? Tok.TextPrimary : Tok.TextSecondary, sel, click, tip, target),
                                              Loc.Get(Strings.Detail.Filter.AllChip));
        var divider = new BoxEl { Width = 1f, Height = ZuneListRules.FilterDividerHeight, Shrink = 0f, Fill = Tok.StrokeDividerDefault, Margin = new Edges4(Spacing.XS, 0f, Spacing.XS, 0f) };
        return CommonListFilterBar.Compose(p, notes, divider, chips, Caption, Z.InlineChipFade);
    }

    /// <summary>One pivot word: <paramref name="target"/> tall and at least as wide (a hit target, so a short word such as "all" keeps the Compact floor),
    /// the word centred in it with the 2 underline under the word alone when <paramref name="underline"/>.</summary>
    static Element Word(string key, string label, ColorF ink, bool underline, Action? click, string? tip, float target)
        => CommonListFilterBar.Button(key, new BoxEl
        {
            Direction = 0, Height = target, MinWidth = target, Justify = FlexJustify.Center, AlignItems = FlexAlign.Center,
            Padding = new Edges4(Spacing.XS, 0f, Spacing.XS, 0f), PressScale = R.Motion.ScaleEmphatic.Press,
            Children =
            [
                new BoxEl
                {
                    Direction = 1, AlignItems = FlexAlign.Stretch, Gap = ZuneListRules.FilterUnderlineGap,
                    Children =
                    [
                        new TextEl(label)
                        {
                            Size = ZuneListRules.FilterWordSize, LineHeight = ZuneListRules.FilterWordLine, Color = ink, Case = TextCase.Lower,
                            Wrap = TextWrap.NoWrap, MaxLines = 1,
                        },
                        new BoxEl { Height = ZuneListRules.FilterUnderline, Shrink = 0f, Fill = R.Ink.AccentDecor, Opacity = underline ? 1f : 0f },
                    ],
                },
            ],
        }, click, tip);

    static Element Caption(string text) => new TextEl(text)
    {
        Size = ZuneListRules.FilterWordSize, LineHeight = ZuneListRules.FilterWordLine, Weight = ZuneListRules.NoteWeight, Color = Tok.TextSecondary,
        Case = TextCase.Lower, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
    };
}
