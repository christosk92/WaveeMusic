// ── Themes/WinUi/Structure/Views/Library/WinUiLibraryMarks.cs — the marks of the library's list (owner, 2026-12-30: "album head") ──────────
//
//   a podcast   [art]  Title                        ●      an episode came out after its last play
//                      Publisher
//   a book      [art]  Title, the whole width
//                      Author                     43%      "Finished" in the author's ink; nothing for a book nobody started
//
// Both end where the plate's own padding does, as far in from its right edge as the art is from its left.
//
// The list is the borrowed page's (`LibraryNavMetrics.NewMark`, `BookMark`); what a mark says is the core's (`LibraryMarks`).
// A MARK THAT ARRIVES LATE MOVES NOTHING: the dot's column stands without it, and the author's line is as high either way (a long name only ends sooner).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using static FluentGpu.Dsl.Ui;
using P = Wavee.Themes.WinUi.WinUiLibraryPaneRules;
using PP = Wavee.Strings.Podcast.Pages;

namespace Wavee.Themes.WinUi;

/// <summary>The dot of a podcast with a new episode, and how far a book is.</summary>
internal static class WinUiLibraryMarks
{
    static readonly FormatCache<int> s_percent = new();
    static readonly Func<int, string> s_percentFormat = static p => PP.Percent(p);

    /// <summary>The dot, in a cell of its own size that is there without it.</summary>
    public static Element New(BoundItemScope<LibraryNavItem> scope) => new BoxEl
    {
        Width = P.NewDot, Height = P.NewDot, Shrink = 0f, HitTestVisible = false,
        Children =
        [
            new BoxEl
            {
                Width = P.NewDot, Height = P.NewDot, Corners = Radii.Circle(P.NewDot), Fill = Tok.AccentDefault,
                AutomationName = Loc.Get(Strings.Library.NewEpisode), Visible = Prop.Of(() => LibraryMarks.HasNew(scope.Item.Value.Slot)),
            },
        ],
    };

    /// <summary>The share of the book that was heard, or "Finished".</summary>
    public static Element Book(BoundItemScope<LibraryNavItem> scope)
    {
        BookMark Mark() => LibraryMarks.BookOf(scope.Item.Value.Slot);
        return new BoxEl
        {
            Shrink = 0f, Margin = new Edges4(P.BookMarkGap, 0f, 0f, 0f), Visible = Prop.Of(() => Mark().Started),
            Children =
            [
                WinUiLibraryRow.Line(Caption("")) with
                {
                    Text = Prop.Of(() => Mark() is { Finished: false, Percent: var p } ? s_percent.Get(p, s_percentFormat) : Loc.Get(PP.Finished)),
                    Color = Prop.Of(() => Mark().Finished ? Tok.TextSecondary : Tok.AccentTextPrimary), FontFeatures = FontFeatures.TabularFigures,
                },
            ],
        };
    }
}
