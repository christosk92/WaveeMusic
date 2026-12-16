// ── Themes/Common/CommonListFilterBar.cs — the skeleton every structure's list filter bar shares (`List.FilterBar`) ─────────────────
//
// What does not differ between the looks: the order (the Notes toggle, a divider, "All", the list's chips), the one scrolling line with its edge
// fade (or the same line inside the page bar), the selected chip's caption line under it, a chip's description as its tooltip, and the
// button a word is (a toggle the keyboard reaches, the hand, a click that never takes focus). What a look draws (the words' ink and type, a
// plate or an underline, the divider) comes in as the face of each part.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

internal static class CommonListFilterBar
{
    /// <summary>The bar: <paramref name="notes"/> (null: the list writes no notes) and <paramref name="divider"/> before <paramref name="chips"/> on one
    /// scrolling line, and <paramref name="caption"/> (the look's line for <see cref="ListFilterBarProps.Caption"/>) under it while a chip is on. <paramref name="railAir"/>
    /// re-splits the rail's own air (its 8, all under it by default) where a look centres the line; the extent stays the rail's.</summary>
    public static Element Compose(ListFilterBarProps p, Element? notes, Element divider, Element[] chips, Func<string, Element> caption, float inlineFade,
                                  Edges4? railAir = null)
    {
        Element[] kids = notes is null ? chips : [notes, divider, .. chips];
        if (p.Inline)
            return Ui.ScrollView(new BoxEl
            {
                Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, MinWidth = 0f,
                Padding = new Edges4(Controls.ChipRailInsetX, 0f, Controls.ChipRailInsetX, 0f),
                Children = kids,
            }, horizontal: true) with
            {
                Key = "list-filters", Grow = 1f, MinWidth = 0f, AutoEdgeFade = true, AutoEdgeFadeBand = inlineFade,
                SuppressScrollBar = true, ScrollKey = p.ScrollKey,
            };

        var rail = Controls.ChipRail(kids, p.ScrollKey, railAir);
        // A chip that is on always has its line (its room is the host's arithmetic: ListFilterBarProps.CaptionLine), words or not yet.
        if (p.Caption is not { } text) return rail with { Key = "list-filters" };
        return new BoxEl
        {
            Key = "list-filters", Direction = 1, MinWidth = 0f,
            Children =
            [
                rail,
                new BoxEl
                {
                    // Under the rail's own bottom gap: the bar is the rail's extent and this line.
                    Key = "list-filters:caption", Height = ListFilterBarProps.CaptionLine, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center,
                    MinWidth = 0f, ClipToBounds = true, Padding = new Edges4(Controls.ChipRailInsetX, 0f, Controls.ChipRailInsetX, 0f),
                    Children = [caption(text)],
                },
            ],
        };
    }

    /// <summary>One word of the bar as a toggle button: <paramref name="face"/> is what the look draws (a plate, an underline, the label), the box
    /// around it is the same everywhere. <paramref name="tip"/> (a chip's description) becomes its tooltip.</summary>
    public static Element Button(string key, BoxEl face, Action? click, string? tip = null)
    {
        Element button = face with
        {
            Key = key, Shrink = 0f, Role = AutomationRole.ToggleButton, Focusable = true, AllowFocusOnInteraction = false,
            Cursor = CursorId.Hand, OnClick = click, BrushTransitionMs = Design.Motion.Faster,
        };
        return string.IsNullOrEmpty(tip) ? button : ToolTip.Wrap(button, Prop.Of<string?>(() => tip)) with { Key = key + ":tip" };
    }

    /// <summary>The chips after the toggle: "All" then the list's, each with its selection, its verb and its description.</summary>
    public static Element[] Chips(ListFilterBarProps p, Func<string, string, bool, Action, string?, Element> chip, string allLabel)
    {
        var select = p.Select;
        string? selected = p.Selected;
        var kids = new Element[p.Titles.Length + 1];
        kids[0] = chip("chip:all", allLabel, selected is null, p.SelectAll, null);
        for (int i = 0; i < p.Titles.Length; i++)
        {
            string title = p.Titles[i];
            bool on = string.Equals(title, selected, StringComparison.Ordinal);
            string? tip = i < p.Descriptions.Length && p.Descriptions[i].Length > 0 ? p.Descriptions[i] : null;
            kids[i + 1] = chip("chip:" + title, title, on, () => select(on ? null : title), tip);
        }
        return kids;
    }
}
