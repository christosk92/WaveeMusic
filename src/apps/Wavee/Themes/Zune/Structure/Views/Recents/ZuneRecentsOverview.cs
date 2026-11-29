// ── Themes/Zune/Structure/Views/Recents/ZuneRecentsOverview.cs — Zune's Recents overview and calendar (themes plan 6.3; P5 Z7) ─────────────────
//
// Board Z-Recents (the 300 column), -Small (220), -Huge (420), -Compact (the month on its own). The model (`RecentsCalendar`: the months, the density
// levels, the top items, where the play history starts), the readout and tooltip phrases and the jump verbs are the host's.
//
//   THE OVERVIEW beside the list (Small and up): the heading, then the newest months as grids of seven equal columns (the cell height is the tier's),
//   each under its "october · 212 plays so far" line, the heat key, "jump to today" and the busiest day. A day jumps the list beside it to that day
//   (`IRecentsHost.JumpIn`: nothing is zoomed out). While the calendar is zoomed out beside it, the aside SUMS UP the month under the pointer (its
//   plays, the days with music, the busiest day, the most played) instead of repeating the calendar, its key and "jump to today"; the two bodies
//   cross-fade.
//   THE CALENDAR is the zoomed-out view of the semantic zoom, reached by the band's "overview" word or a day heading at every tier: the readout of the
//   day under the pointer, the heat key, and every month as a card: its name in the display voice over its line, the weekday initials, and the weeks
//   as seven columns of SQUARE cells (the column's width / 7, capped per tier), the day's number small in the corner. A month with no plays is its name
//   and line alone ("nothing played", or "play history starts 15 nov" before the account's history).
//
// The heat is the style's accent over the surface wash (the board's accent at 35 / 65 / 100 %), bound, so a theme change repaints it without a render.
// Today is ONE cue: a 2-DIP ring. A day before the play history is a hairline outline (unknown, not quiet). A lead or trail day is a blank spacer;
// only a day the list has rows for is a button.
//
// Every cell stands in a SLOT that owns the geometry (Grow 1 on a 0 basis, so the seven share the row equally whatever the numerals measure; square
// by its aspect) and the cell (wrapped by its tooltip) fills the slot: a tooltip wrapper is a flex row that hugs its target, so a stretchy cell
// placed straight in the week row collapsed to nothing (the month's numerals piled at its left edge).

using System.Globalization;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using Z = Wavee.Themes.Zune.ZuneRecentsRules;

namespace Wavee.Themes.Zune;

/// <summary>The overview column beside the list: the board's months while the list shows, the month's sum while the calendar is zoomed out.</summary>
internal sealed class ZuneRecentsOverview(IRecentsHost host) : Component
{
    /// <summary>The aside's two bodies cross-fade (opacity only: the aside's width and the page never move).</summary>
    static LayoutTransition Swap => new(TransitionChannels.Opacity, TransitionDynamics.Tween(Z.AsideSwapMs, Easing.SmoothOut),
        Enter: new EnterExit(Opacity: 0f, Active: true), Exit: new EnterExit(Opacity: 0f, Active: true),
        ExitDynamics: TransitionDynamics.Tween(Z.AsideSwapMs, Easing.SmoothOut));

    public override Element Render()
    {
        int epoch = host.ShapeEpoch.Value;
        _ = host.Epoch.Value;
        bool zoomedOut = host.IsZoomedOut.Value;
        var facts = UseContext(ThemeFactsContext.Signal);
        var layout = ZuneRecentsTiers.Of(facts is null ? TierFacts.Unknown : facts.Value.Tiers);

        TextEl head = layout.AsideHead switch
        {
            ZuneRecentsHead.Large => R.Type.PageHero(Loc.Get(Strings.Recents.Overview)),
            ZuneRecentsHead.Standard => R.Type.Heading(Loc.Get(Strings.Recents.Overview)),
            _ => R.Type.QuickplayHead(Loc.Get(Strings.Recents.Overview)),
        };
        // The body is keyed by what it shows, under an unkeyed ZStack: the swap remounts it (the leaving body fades out over the arriving one).
        BoxEl body = zoomedOut
            ? new BoxEl { Key = "zune-recents-overview-sum", Direction = 1, MinWidth = 0f, Children = [Embed.Comp(() => new ZuneRecentsMonthSum(host))] }
            : new BoxEl { Key = "zune-recents-overview-months", Direction = 1, Gap = Z.AsideGap, MinWidth = 0f, Children = Months(host, layout) };
        if (!Design.Reduced) body = body with { Layout = Swap };
        return ScrollViewOf(host.ScrollScope + "recents-overview:" + FormatCache.Int(epoch),
            new BoxEl
            {
                Direction = 1, Gap = Z.AsideGap, MinWidth = 0f, OnPointerExit = host.ResetCalendarDayAction,
                Padding = new Edges4(0f, Z.AsideTop, 0f, Z.PageBottom),
                Children =
                [
                    head with { Case = R.Case.For(LabelKind.Heading), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                    new BoxEl { Direction = 1, ZStack = true, MinWidth = 0f, Children = [body] },
                ],
            });
    }

    /// <summary>The board's body: the newest months (a month with no plays is its line alone: no blank grid reserves the room), the heat key with
    /// "jump to today", and the busiest day.</summary>
    static Element[] Months(IRecentsHost host, ZuneRecentsLayout layout)
    {
        var shape = host.ShapeNow;
        var calendar = shape.Calendar;
        var kids = new List<Element>(6);
        int shown = Math.Min(layout.AsideMonths, calendar.Months.Length);
        for (int i = 0; i < shown; i++)
        {
            var month = calendar.Months[i];
            kids.Add(new BoxEl
            {
                Key = Z.MonthPrefix + FormatCache.Int(month.Year) + ":" + FormatCache.Int(month.Month),
                Direction = 1, Gap = Spacing.S, MinWidth = 0f,
                Children = month.TotalPlays > 0
                    ? [
                        ZuneRecentsCalendarParts.MonthLine(calendar, month, host.Culture),
                        ZuneRecentsCalendarParts.MonthGrid(host, shape, i, layout.CellH, layout.GridGap, square: false),
                    ]
                    : [ZuneRecentsCalendarParts.MonthLine(calendar, month, host.Culture)],
            });
        }
        if (calendar.Months.Length > 0)
        {
            kids.Add(new BoxEl
            {
                // Wraps where the key and the word do not share the aside's width (Small's 220): "jump to today" drops under the key whole.
                Direction = 0, Wrap = true, AlignItems = FlexAlign.Center, Gap = Spacing.M, MinWidth = 0f,
                Children = [ZuneRecentsCalendarParts.Legend(), new BoxEl { Grow = 1f, MinWidth = 0f }, ZuneRecentsCalendarParts.JumpToday(host)],
            });
            if (ZuneRecentsCalendarParts.Busiest(calendar.Months[0], host.Culture) is { } busiest)
                kids.Add(busiest);
        }
        return kids.ToArray();
    }

    static Element ScrollViewOf(string scrollKey, Element content)
        => Ui.ScrollView(content) with { Grow = 1f, Basis = 0f, MinHeight = 0f, MinWidth = 0f, ScrollKey = scrollKey, AutoEdgeFade = true };
}

/// <summary>The zoomed-out aside: the month under the pointer (today's month at rest) summed up. Every line stands in a slot of its own height, so
/// moving from a busy month to an empty one changes words, never positions.</summary>
internal sealed class ZuneRecentsMonthSum(IRecentsHost host) : Component
{
    public override Element Render()
    {
        DateOnly day = host.CalendarDay.Value;
        _ = host.Epoch.Value;
        var shape = host.ShapeNow;
        var calendar = shape.Calendar;
        int index = Math.Max(0, RecentsLayout.MonthFor(calendar, day));
        var culture = host.Culture;
        var facts = UseContext(ThemeFactsContext.Signal);
        var layout = ZuneRecentsTiers.Of(facts is null ? TierFacts.Unknown : facts.Value.Tiers);
        if (calendar.Months.Length == 0) return new BoxEl { MinWidth = 0f };
        var month = calendar.Months[index];
        bool played = month.TotalPlays > 0;

        string? top = null;
        if (month.TopItem is { } item)
        {
            // Subscribe to the top row's target: its title lands after the list does.
            host.SubscribeRow(shape, item.OriginalRowIndex);
            top = host.TopTitle(shape, item);
        }
        string busiest = month.BusiestDay is { } b && month.BusiestDayPlays > 0
            ? Loc.Get(Strings.Theme.Zune.Collection.Recents.BusiestDay) + " · " + b.ToString("MMM d", culture) + " · " + Strings.Recents.PlayCount(month.BusiestDayPlays)
            : "";
        string mostLabel = top is { Length: > 0 } ? Loc.Get(Strings.Theme.Zune.Collection.Recents.MostPlayed) + " · " : "";
        string days = played ? Strings.Theme.Zune.Collection.Recents.DaysPlayed(month.DaysPlayed) : "";

        // The figure: the month's plays in the display voice, or its line ("nothing played", "play history starts 15 nov") in the same slot.
        TextEl figure = played
            ? (layout.AsideHead == ZuneRecentsHead.Small ? R.Type.Heading(Strings.Recents.PlayCount(month.TotalPlays)) : R.Type.PageHero(Strings.Recents.PlayCount(month.TotalPlays)))
                with { Color = Tok.TextPrimary }
            : R.Type.DenseMeta(RecentsView.MonthMeta(calendar, month, culture)) with { Color = Tok.TextSecondary };
        string sub = played && month.IsCurrentMonth ? Loc.Get(Strings.Recents.SoFar) : "";
        float figureSlot = layout.AsideHead == ZuneRecentsHead.Small ? Z.SummaryFigureSmall : Z.SummaryFigure;

        return new BoxEl
        {
            Key = "zune-recents-sum", Direction = 1, MinWidth = 0f, Gap = Spacing.XXS,
            Children =
            [
                Slot(R.Type.QuickplayHead(ZuneRecentsCalendarParts.MonthName(month, host.Today, culture)) with { Color = Tok.TextSecondary }, Z.SummaryMonth, LabelKind.Heading),
                Slot(figure, figureSlot, LabelKind.Label, end: true),
                Slot(R.Type.DenseMeta(sub.Length > 0 && days.Length > 0 ? sub + " · " + days : sub + days) with { Color = Tok.TextSecondary }, Z.SummaryLine, LabelKind.Label),
                new BoxEl { Height = Z.SummaryBreak, Shrink = 0f },
                Slot(R.Type.DenseMeta(busiest) with { Color = Tok.TextTertiary }, Z.SummaryLine, LabelKind.Label),
                // "most played · " takes the label role, the title after it keeps its own case.
                new BoxEl
                {
                    Direction = 0, Height = Z.SummaryLine, Shrink = 0f, MinWidth = 0f, AlignItems = FlexAlign.Center,
                    Children =
                    [
                        R.Type.DenseMeta(mostLabel) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
                        R.Type.DenseMeta(top ?? "") with
                        { Color = Tok.TextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                    ],
                },
            ],
        };

        // One line in a slot of fixed height, in the case role of its kind.
        static Element Slot(TextEl text, float height, LabelKind kind, bool end = false) => new BoxEl
        {
            Height = height, Shrink = 0f, MinWidth = 0f, Direction = 1, Justify = end ? FlexJustify.End : FlexJustify.Center,
            Children =
            [
                text with
                {
                    Case = R.Case.For(kind), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                },
            ],
        };
    }
}

/// <summary>The zoomed-out view of the semantic zoom: the readout and the heat key over a grid of month cards. Its scroll key carries the shape epoch:
/// a re-cut forgets.</summary>
internal sealed class ZuneRecentsCalendar : Component
{
    readonly IRecentsHost _host;
    readonly int _shapeEpoch;
    readonly Func<int, Element> _monthCard;
    readonly Func<int, string> _monthKey;

    public ZuneRecentsCalendar(IRecentsHost host, int shapeEpoch)
    {
        _host = host;
        _shapeEpoch = shapeEpoch;
        _monthKey = MonthKey;
        _monthCard = i => Embed.Comp(() => new ZuneRecentsMonthCard(host, i)) with { Key = MonthKey(i) };
    }

    string MonthKey(int i)
    {
        var months = _host.ShapeNow.Calendar.Months;
        return (uint)i < (uint)months.Length
            ? Z.MonthPrefix + FormatCache.Int(months[i].Year) + ":" + FormatCache.Int(months[i].Month)
            : Z.MonthPrefix + "none";
    }

    public override Element Render()
    {
        var host = _host;
        var calendar = host.ShapeNow.Calendar;
        var facts = UseContext(ThemeFactsContext.Signal);
        var layout = ZuneRecentsTiers.Of(facts is null ? TierFacts.Unknown : facts.Value.Tiers);
        float cardH = ZuneRecentsCalendarParts.CardHeight(layout, RecentsView.MaxWeeks(calendar));
        Element grid = ItemsView.Create(calendar.Months.Length, _monthCard,
            RepeatLayout.GridFit(layout.MonthMinW, layout.CalendarGap, cardH),
            new ListOptions
            {
                SelectionMode = ItemsSelectionMode.None, Selector = SelectorVisual.None,
                Controller = host.CalendarController, Grow = 1f, KeyOf = _monthKey,
                Scroll = new ScrollOptions { ScrollKey = host.ScrollScope + "recents-calendar:" + FormatCache.Int(_shapeEpoch), AutoEdgeFade = true },
            });
        return new BoxEl
        {
            Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f, Gap = Z.CalendarBandGap,
            OnPointerExit = host.ResetCalendarDayAction,
            Children = [Embed.Comp(() => new ZuneRecentsCalendarBand(host)), grid],
        };
    }
}

/// <summary>The hovered day over its readout, the heat key and "jump to today" beside them; where the three do not share the width (Compact), the
/// key and the word wrap under the readout whole.</summary>
internal sealed class ZuneRecentsCalendarBand(IRecentsHost host) : Component
{
    public override Element Render()
    {
        DateOnly selected = host.CalendarDay.Value;
        _ = host.Epoch.Value;
        var shape = host.ShapeNow;
        return new BoxEl
        {
            Direction = 0, Wrap = true, Shrink = 0f, MinWidth = 0f, AlignItems = FlexAlign.Center, Gap = Spacing.L,
            Children =
            [
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Basis = Z.ReadoutBasis, MinWidth = 0f, Gap = Spacing.XXS,
                    Children =
                    [
                        R.Type.TrackTitle(selected.ToString("dddd d MMMM", host.Culture)) with
                        { Color = Tok.TextPrimary, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                        R.Type.DenseMeta(host.CalendarReadout(shape, selected)) with
                        { Color = Tok.TextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                    ],
                },
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.L, Shrink = 0f,
                    Children = [ZuneRecentsCalendarParts.Legend(), ZuneRecentsCalendarParts.JumpToday(host)],
                },
            ],
        };
    }
}

/// <summary>One month card of the zoomed-out calendar: its name over its line, then (a month with plays) the initials and the weeks. It fills its
/// grid column up to seven cells at the tier's cap.</summary>
internal sealed class ZuneRecentsMonthCard(IRecentsHost host, int monthIndex) : Component
{
    public override Element Render()
    {
        var shape = host.ShapeNow;
        var calendar = shape.Calendar;
        var months = calendar.Months;
        var facts = UseContext(ThemeFactsContext.Signal);
        var layout = ZuneRecentsTiers.Of(facts is null ? TierFacts.Unknown : facts.Value.Tiers);
        if ((uint)monthIndex >= (uint)months.Length) return new BoxEl { Grow = 1f, MinWidth = 0f };
        var month = months[monthIndex];
        string name = ZuneRecentsCalendarParts.MonthName(month, host.Today, host.Culture);
        TextEl title = layout.MonthHead == ZuneRecentsHead.Large ? R.Type.PageHero(name) : R.Type.Heading(name);
        var head = new BoxEl
        {
            Direction = 1, Gap = Z.MonthLineGap, MinWidth = 0f,
            Children =
            [
                title with
                {
                    // The month being lived in wears the page's accent.
                    Color = month.IsCurrentMonth ? host.AccentInkProp : (Prop<ColorF>)Tok.TextPrimary,
                    Case = R.Case.For(LabelKind.Heading), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                },
                // The name stands above: its line is the plays (or why there are none) alone.
                R.Type.DenseMeta(RecentsView.MonthMeta(calendar, month, host.Culture)) with
                {
                    Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                },
            ],
        };
        return new BoxEl
        {
            Direction = 1, Grow = 1f, MinWidth = 0f, MaxWidth = layout.MonthMaxW, Gap = Z.MonthTitleGap, OnPointerExit = host.ResetCalendarDayAction,
            Children = month.TotalPlays > 0
                ? [head, ZuneRecentsCalendarParts.MonthGrid(host, shape, monthIndex, 0f, layout.CalendarCellGap, square: true)]
                : [head],
        };
    }
}

/// <summary>The calendar's cell, grid, lines and key.</summary>
internal static class ZuneRecentsCalendarParts
{
    static Prop<ColorF>[]? s_heat, s_ink;

    /// <summary>A heated cell's numeral, bound: black or white, whichever reads further on the level's fill as the page shows it (the accent at the
    /// level's alpha over the page's ground), so every level clears 4.5 : 1 whatever the accent.</summary>
    static Prop<ColorF> NumeralInk(int level)
    {
        var ink = s_ink;
        if (ink is null)
        {
            ink = new Prop<ColorF>[Z.HeatLevels];
            for (int l = 0; l < ink.Length; l++)
            {
                int level0 = l;
                ink[l] = Prop.Of(() => ColorContrast.PickContrast(
                    ColorContrast.Flatten(RecentsLayout.DensityFill(level0, R.Ink.AccentAction, Z.HeatFloor), Tok.FillSolidBase), Z.InkDark, Z.InkLight));
            }
            s_ink = ink;
        }
        return ink[Math.Clamp(level, 0, ink.Length - 1)];
    }

    /// <summary>The heat's paint for a level 0..5, bound: the quiet wash at 0, the style's accent at the level's alpha above it.</summary>
    static Prop<ColorF> Heat(int level)
    {
        var heat = s_heat;
        if (heat is null)
        {
            heat = new Prop<ColorF>[Z.HeatLevels];
            for (int l = 0; l < heat.Length; l++)
            {
                int level0 = l;
                heat[l] = level0 == 0
                    ? Prop.Of(static () => (ColorF)Tok.FillSubtleSecondary)
                    : Prop.Of(() => RecentsLayout.DensityFill(level0, R.Ink.AccentAction, Z.HeatFloor));
            }
            s_heat = heat;
        }
        return heat[Math.Clamp(level, 0, heat.Length - 1)];
    }

    /// <summary>A month card's estimated height (the grid's row seed; the rows measure): its name, its line, the initials and <paramref name="weeks"/>
    /// rows of cells at the tier's cap.</summary>
    internal static float CardHeight(ZuneRecentsLayout layout, int weeks)
        => Z.MonthNameH + Z.MonthLineGap + Z.MonthLineH + Z.MonthTitleGap + Z.WeekdayBand + layout.CalendarCellGap
           + weeks * (layout.CalendarCellMax + layout.CalendarCellGap) - layout.CalendarCellGap;

    /// <summary>The month's name ("november"; "december 2025" outside this year).</summary>
    internal static string MonthName(RecentsCalendarMonth month, DateOnly today, CultureInfo culture)
        => new DateOnly(month.Year, month.Month, 1).ToString(month.Year == today.Year ? "MMMM" : "MMMM yyyy", culture);

    /// <summary>"october · 212 plays so far" beside the board's grids (<see cref="RecentsView.MonthMeta"/>: plays, "nothing played", or where the play
    /// history starts). The line is words and a month name, so the label case role lowers it (the board writes it lowercase).</summary>
    internal static Element MonthLine(RecentsCalendar calendar, RecentsCalendarMonth month, CultureInfo culture)
        => R.Type.DenseMeta(new DateOnly(month.Year, month.Month, 1).ToString("MMMM", culture) + " · " + RecentsView.MonthMeta(calendar, month, culture)) with
        {
            Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        };

    /// <summary>The busiest day of a month ("busiest day · oct 6 · 31 plays"), or null for a month with none.</summary>
    internal static Element? Busiest(RecentsCalendarMonth month, CultureInfo culture)
    {
        if (month.BusiestDay is not { } day || month.BusiestDayPlays <= 0) return null;
        return R.Type.MicroMeta(Loc.Get(Strings.Theme.Zune.Collection.Recents.BusiestDay) + " · " + day.ToString("MMM d", culture) + " · "
                                + Strings.Recents.PlayCount(month.BusiestDayPlays)) with
        {
            Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        };
    }

    /// <summary>"jump to today": a link word that brings the list (or the zoomed-out calendar) to today.</summary>
    internal static Element JumpToday(IRecentsHost host) => new BoxEl
    {
        Key = "zune-recents-today", Direction = 0, Shrink = 1f, MinWidth = 0f, AlignItems = FlexAlign.Center, MinHeight = Controls.IconButtonSize,
        Cursor = CursorId.Hand, Role = AutomationRole.Hyperlink, Focusable = true, AllowFocusOnInteraction = false,
        OnClick = () => host.JumpIn(host.Today, 0),
        Children =
        [
            R.Type.DenseMeta(Loc.Get(Strings.Theme.Zune.Collection.Recents.JumpToToday)) with
            {
                Color = Tok.TextSecondary, HoverColor = Tok.TextPrimary, Case = R.Case.For(LabelKind.Command), MaxLines = 1, Wrap = TextWrap.NoWrap,
                Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
            },
        ],
    };

    /// <summary>"quieter ▢▢▢▢ busier": the key's swatches are painted by the SAME fill function the cells use.</summary>
    internal static Element Legend()
    {
        var swatches = new Element[Z.KeyLevels.Length];
        for (int i = 0; i < swatches.Length; i++)
            swatches[i] = new BoxEl { Width = Z.SwatchEdge, Height = Z.SwatchEdge, Shrink = 0f, Fill = Heat(Z.KeyLevels[i]) };
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Shrink = 0f,
            Children =
            [
                R.Type.MicroMeta(Loc.Get(Strings.Recents.Legend.Quieter)) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Shrink = 0f },
                new BoxEl { Direction = 0, Gap = Z.SwatchGap, Shrink = 0f, Children = swatches },
                R.Type.MicroMeta(Loc.Get(Strings.Recents.Legend.Busier)) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Shrink = 0f },
            ],
        };
    }

    /// <summary>One month as seven equal columns <paramref name="gap"/> apart. <paramref name="square"/> (the zoomed-out card): the culture-rotated
    /// weekday initials over square cells with their numbers; else (the aside's board grid) heat-only cells <paramref name="cellH"/> tall.</summary>
    internal static Element MonthGrid(IRecentsHost host, RecentsShape shape, int monthIndex, float cellH, float gap, bool square)
    {
        var month = shape.Calendar.Months[monthIndex];
        var culture = host.Culture;
        DateOnly today = host.Today;
        var rows = new List<Element>(8);
        if (square)
        {
            var names = new Element[Z.Week];
            var firstDay = culture.DateTimeFormat.FirstDayOfWeek;
            for (int i = 0; i < Z.Week; i++)
            {
                string day = culture.DateTimeFormat.ShortestDayNames[((int)firstDay + i) % Z.Week];
                string initial = day.Length > 0 ? StringInfo.GetNextTextElement(day) : day;
                names[i] = new BoxEl
                {
                    Grow = 1f, Basis = 0f, MinWidth = 0f, Height = Z.WeekdayBand, AlignItems = FlexAlign.End, Padding = new Edges4(Spacing.XS, 0f, 0f, 0f),
                    Children =
                    [
                        R.Type.MicroMeta(initial) with
                        { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, MinWidth = 0f },
                    ],
                };
            }
            rows.Add(new BoxEl { Direction = 0, Gap = gap, MinWidth = 0f, Children = names });
        }
        DateOnly first = new(month.Year, month.Month, 1);
        DateOnly gridFirst = first.AddDays(-month.FirstDayOffset);
        for (int week = 0; week < month.WeekCount; week++)
        {
            var cells = new Element[Z.Week];
            for (int column = 0; column < Z.Week; column++)
                cells[column] = Slot(host, shape, gridFirst.AddDays(week * Z.Week + column), month, today, monthIndex, cellH, gap, square);
            rows.Add(new BoxEl { Direction = 0, Gap = gap, MinWidth = 0f, Children = cells });
        }
        return new BoxEl { Direction = 1, Gap = gap, MinWidth = 0f, Children = rows.ToArray() };
    }

    /// <summary>A day's slot: one seventh of the row (Grow on a 0 basis), square or <paramref name="cellH"/> tall; empty for a lead or trail day, else
    /// the cell filling it.</summary>
    static Element Slot(IRecentsHost host, RecentsShape shape, DateOnly date, RecentsCalendarMonth month, DateOnly today, int monthIndex, float cellH, float gap,
        bool square)
    {
        bool inMonth = date.Year == month.Year && date.Month == month.Month;
        return new BoxEl
        {
            Direction = 0, Grow = 1f, Basis = 0f, MinWidth = 0f,
            Height = square ? float.NaN : cellH, AspectRatio = square ? Z.CellAspect : float.NaN,
            Children = inMonth ? [Cell(host, shape, date, today, monthIndex, square, gap)] : [],
        };
    }

    /// <summary>One cell: a flat plate whose fill is the day's heat; today wears a ring; only a day the list has rows for is a button (it jumps the
    /// list, or zooms in). The square cell carries the day's number small and quiet in its corner; a short (board) cell's hit reaches into the gaps.</summary>
    static Element Cell(IRecentsHost host, RecentsShape shape, DateOnly date, DateOnly today, int monthIndex, bool numerals, float gap)
    {
        var day = RecentsLayout.CalendarDay(shape.Calendar, date);
        bool isToday = date == today;
        bool hasRows = RecentsLayout.HeaderFlatFor(shape.Sections, date) >= 0;
        int level = day?.DensityLevel ?? 0;
        // A day before the account's play history is unknown, not quiet: an outline where the quiet wash would be.
        bool unknown = level == 0 && RecentsView.BeforeHistory(shape.Calendar, date);
        Prop<ColorF> ink = level > 0 ? NumeralInk(level) : isToday ? Tok.TextPrimary : Tok.TextSecondary;
        var cell = new BoxEl
        {
            Grow = 1f, MinWidth = 0f,
            Corners = R.Shape.All(ShapeRole.Tile), Fill = unknown ? ColorF.Transparent : Heat(level),
            BorderWidth = isToday ? Z.TodayRing : unknown ? Z.UnknownRing : 0f, BorderColor = isToday ? Tok.TextPrimary : Tok.StrokeDividerDefault,
            Direction = 1, Justify = FlexJustify.Start, AlignItems = FlexAlign.Start,
            Padding = numerals ? new Edges4(Spacing.XS, Spacing.XXS, 0f, 0f) : default,
            Role = hasRows ? AutomationRole.Button : AutomationRole.None,
            Focusable = hasRows, TabStop = hasRows, Cursor = hasRows ? CursorId.Hand : CursorId.Arrow,
            // The board's short heat cells reach half the gap up and down (never into a neighbour's), so a day is easier to press.
            HitSlop = numerals ? default : new Edges4(0f, gap / 2f, 0f, gap / 2f),
            OnHoverMove = _ => host.HoverDay(date),
            OnClick = hasRows ? () => host.JumpIn(date, monthIndex) : null,
            OnFocusChanged = hasRows ? focused => host.FocusDay(focused, date) : null,
            Children = numerals ? [R.Type.MicroMeta(FormatCache.Int(date.Day)) with { Color = ink, MaxLines = 1, Wrap = TextWrap.NoWrap }] : [],
        };
        return ToolTip.Wrap(cell, host.CalendarTooltip(shape, date), grow: 1f);
    }
}
