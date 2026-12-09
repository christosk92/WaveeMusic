// ── Themes/Common/CommonStatusLine.cs — a detail page's status line, one picture every theme dresses (offline-app-behaviour 10.4; O7) ──────
//
// The core builds every word (`Detail.PageStatus`, provided by the detail frame as `Detail.Status`); a theme's header view mounts this line
// under its meta line with its own caption type, inks and gaps (`Look`). The line is ALWAYS one line high, used or not, so a status that
// comes or goes, or changes its words, moves nothing above or below it.
//
//   [glyph] first segment [ · second segment ]   [action]
//
//   glyph    the first segment's mark (the sync mark), in its slot only while it has one
//   first    always drawn; one line, never wrapped (a too-narrow line trims it as the last resort)
//   second   " · Updated 3 days ago": drawn only while it FITS WHOLE after the first (`PageStatus.SecondText`); never cut, left out
//   action   the first segment's verb ("Review", "Try again"), only while the reading carries one
//
// Every text is bound: a new reading re-runs four thunks, never the header. The line's width is the view's; a view re-renders at a new width.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;
using Wavee.Theming;

namespace Wavee.Themes.Common;

/// <summary>The detail header's status line (see the file header).</summary>
internal static class CommonStatusLine
{
    /// <summary>A theme's dress for the line: its caption type (<see cref="Size"/>/<see cref="LineHeight"/>), the reserved row
    /// (<see cref="Height"/>), the gap after the glyph and before the action, the glyph's size, the inks (the first segment, the second, a
    /// failure, the action), the case (Zune's lowercase words), the action's hit height (40 DIP at Compact) and whether the words centre
    /// (a centred stack's).</summary>
    public readonly record struct Look(float Size, float LineHeight, float Height, float Gap, float GlyphSize,
        ColorF FirstInk, ColorF SecondInk, ColorF AttentionInk, ColorF ActionInk, bool Lower, float ActionTarget, bool Center = false);

    /// <summary>The line, keyed <paramref name="key"/>, <paramref name="width"/> wide (the words' measure). No page status (a surface outside a
    /// detail frame): the same reserved row, empty.</summary>
    public static Element Line(string key, Detail.PageStatus? status, float width, Look look)
    {
        if (status is null)
            return new BoxEl { Key = key, Height = look.Height, Width = width, Shrink = 0f, MinWidth = 0f };

        TextCase textCase = look.Lower ? TextCase.Lower : TextCase.AsWritten;
        var style = new TextEl("") { Size = look.Size, LineHeight = look.LineHeight, Case = textCase };
        ColorF firstInk = look.FirstInk, attention = look.AttentionInk;
        float gap = look.Gap, glyphSize = look.GlyphSize, slop = MathF.Max(0f, (look.ActionTarget - look.Height) * 0.5f);

        // The second segment's room: the line less the glyph's slot and the action, read when the reading changes.
        float Room()
        {
            float room = width;
            if (status.GlyphText().Length > 0) room -= glyphSize + gap;
            if (status.ActionText() is { Length: > 0 } label && Controls.NaturalWidth(label, style) is var w && !float.IsNaN(w)) room -= w + gap;
            return room;
        }

        return new BoxEl
        {
            Key = key, Direction = 0, Height = look.Height, Width = width, Shrink = 0f, MinWidth = 0f,
            AlignItems = FlexAlign.Center, Justify = look.Center ? FlexJustify.Center : FlexJustify.Start,
            Children =
            [
                new BoxEl
                {
                    Key = key + ":glyph", Width = glyphSize, Height = glyphSize, Shrink = 0f, Margin = new Edges4(0f, 0f, gap, 0f),
                    Visible = Prop.Of(() => status.GlyphText().Length > 0),
                    Children =
                    [
                        Ui.Icon("", glyphSize) with
                        {
                            Text = Prop.Of(status.GlyphText), Color = Prop.Of(() => status.Attention() ? attention : firstInk),
                        },
                    ],
                },
                new TextEl("")
                {
                    Key = key + ":first", Text = Prop.Of(status.FirstText), Size = look.Size, LineHeight = look.LineHeight, Case = textCase,
                    Color = Prop.Of(() => status.Attention() ? attention : firstInk),
                    Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
                },
                new TextEl("")
                {
                    Key = key + ":second", Text = Prop.Of(() => status.SecondText(Room(), style)), Size = look.Size, LineHeight = look.LineHeight,
                    Case = textCase, Color = look.SecondInk, Wrap = TextWrap.NoWrap, MaxLines = 1, Shrink = 0f,
                },
                new BoxEl
                {
                    // The action's hit reaches the theme's target height (40 DIP at Compact) through its slop; the line stays one line high.
                    Key = key + ":action", Shrink = 0f, Height = look.Height, AlignItems = FlexAlign.Center,
                    HitSlop = new Edges4(0f, slop, 0f, slop),
                    Margin = new Edges4(gap, 0f, 0f, 0f), OnClick = status.Act, Cursor = CursorId.Hand, Role = AutomationRole.Button,
                    Focusable = true, Visible = Prop.Of(status.HasAction),
                    Children =
                    [
                        new TextEl("")
                        {
                            Text = Prop.Of(status.ActionText), Size = look.Size, LineHeight = look.LineHeight, Case = textCase,
                            Color = look.ActionInk, Weight = 600, Wrap = TextWrap.NoWrap, MaxLines = 1,
                        },
                    ],
                },
            ],
        };
    }
}
