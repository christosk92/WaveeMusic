// ── Themes/Common/CommonShyTravel.cs — one page head's plan: which piece goes where in the pinned bar, and which leave ────────────────
//
// The mechanism is `CommonShyHeader`; this is the plan every head that travels is given (WinUI's and Classic's). A head states what it has (`ShyHead`) and the bar it
// goes into (`ShyBar`); the plan reads where the pieces stand (`ShyLedger`) and answers the way of each:
//
//   · THE COVER becomes the bar's cover. A head that shows none (an artist's photograph) names the place its bar's portrait comes from.
//   · THE TITLE, on one line or two, becomes the bar's first line; THE FACTS under it become the byline.
//   · THE BUTTONS are the page's own: the whole row slides to the bar's end where the title keeps room beside it (buttons that stand apart from Play close up to it).
//     Where it does not, Play goes alone and the others leave; a Play with a menu half loses that half too: the bar's own Play lies under its first half all the way.
//     A button the bar has in another form: Classic's Play and Follow, plain words in its bar, go along with those words in them and turn into them once their plates
//     would touch; a Play as wide as the page has nowhere to go, so it goes where it stands and the bar's own is left in it, words on words, and sets off alone.
//   · THE REST LEAVES: the line over the title, the words under it and a list's bar fade where they stand, a photograph goes up with the page and fades.
//
// A page not read yet, and a page with reduced motion on, has no plan: its head slides away whole and the bar fades in over it.

using FluentGpu.Foundation;
using FluentGpu.Scene;
using FluentGpu.Scroll.Effects;
using Rules = Wavee.Themes.Common.CommonShyHeaderRules;

namespace Wavee.Themes.Common;

/// <summary>A travelling head's measured pieces (<see cref="ShyLedger"/>): the cover, the title, the facts line and the names in it, Play, the other buttons, and what the
/// bar has between its words and the buttons that the head does not show; Follow, and the bar's Play and Follow where they have a form of their own
/// (<see cref="ShyHead.OwnButtons"/>).</summary>
internal static class ShyPiece
{
    public const int Cover = 0, Title = 1, Facts = 2, Names = 3, Play = 4, Actions = 5, Extra = 6, BarPlay = 7, Follow = 8, BarFollow = 9, Count = 10;
}

/// <summary>The bar a head travels into: its size, the <paramref name="Inset"/> of its two ends, the edge of the <paramref name="Cover"/> at its start (0: none), the
/// <paramref name="Gap"/> between its parts and the heights of its two lines.</summary>
internal readonly record struct ShyBar(float Width, float Height, float Inset, float Cover, float Gap, float TitleLine, float BylineLine)
{
    /// <summary>The cover's width over its height (an episode's still: 16:9).</summary>
    public float CoverAspect { get; init; } = 1f;

    /// <summary>The gap between the cover and the words, where it is not the bar's own.</summary>
    public float CoverGap { get; init; } = Gap;

    /// <summary>The least that stands between the words and the buttons, beside the bar's own gap (a part there that gives way: its other gap).</summary>
    public float Between { get; init; }

    /// <summary>The widest the title gets, whatever room there is.</summary>
    public float TitleCap { get; init; } = float.PositiveInfinity;

    /// <summary>The bar is on show from the start: it stands at the foot of the open head, a row of the page, and rides up with it into its place. What the head brings
    /// comes down on the bar's own, which never leaves; a cover it does not show at rest comes in on the way, and its words make room for that.</summary>
    public bool Stands { get; init; }

    /// <summary>The cover's width.</summary>
    public float CoverWidth => Cover * CoverAspect;

    /// <summary>Where the bar's words start.</summary>
    public float TextX => Cover > 0f ? Inset + CoverWidth + CoverGap : Inset;

    /// <summary>The cover's top, centred in the bar.</summary>
    public float CoverTop => (Height - Cover) * 0.5f;

    /// <summary>The top of the bar's words: the title over the byline, or the title alone, centred in the bar.</summary>
    public float TitleTop(bool byline) => (Height - TitleLine - (byline ? BylineLine : 0f)) * 0.5f;
}

/// <summary>A line of the head that becomes a line of the bar: the bar's run over the head's (<paramref name="Shrink"/>; 0: the bar has no such line), how wide the bar's
/// run is uncut, and whether the head has already cut its own (<see cref="ShyShrink"/>).</summary>
internal readonly record struct ShyRun(float Shrink, float BarWidth, bool Cut = false)
{
    /// <summary>A line the bar has in its own words: none of the head's becomes it.</summary>
    public static readonly ShyRun BarOnly = new(1f, 0f);

    /// <summary>The head sets the line in another weight or face than the bar: the bar's run is not the picture of it.</summary>
    public bool OtherFace { get; init; }

    /// <summary>How the head draws a run that is fitted to its column: on this many lines, at this size. 0: as its style says.</summary>
    public int Lines { get; init; }

    /// <inheritdoc cref="Lines"/>
    public float Size { get; init; }
}

/// <summary>Where a button of the bar's own sets off, from its place in the bar. <paramref name="Late"/>: out of a button of another form. It lies on that one's words:
/// that one goes along with it and turns into it (<see cref="ShyTravel.Rides"/>), or goes where it stands, and only then this one sets off.</summary>
internal readonly record struct ShyOwn(float X, float Y, bool Late);

/// <summary>What a head has to bring: its title (its line height tells how many lines it takes) and its facts as the bar's lines.</summary>
internal readonly record struct ShyHead(ShyRun Title, float TitleLine, ShyRun Facts)
{
    /// <summary>There are buttons beside Play.</summary>
    public bool HasActions { get; init; }

    /// <summary>There is a facts line that docks on the byline, and <see cref="HasNames"/>: it starts with portraits, so it docks by the names after them.</summary>
    public bool HasFacts { get; init; }

    /// <inheritdoc cref="HasFacts"/>
    public bool HasNames { get; init; }

    /// <summary>The bar has a piece of its own between its words and the buttons (<see cref="ShyPiece.Extra"/>).</summary>
    public bool HasExtra { get; init; }

    /// <summary>How much of Play is its menu half (with the divider before it), which the bar's own Play does without. 0: Play is one button.</summary>
    public float PlayTail { get; init; }

    /// <summary>The bar has a Play (and a Follow) of another form than the head's, which is as wide as the page, says why nothing plays, or wears a plate where the bar
    /// has plain words: each sets off from the head's words, so the words are one while the head's button goes. The buttons beside them leave.</summary>
    public bool OwnButtons { get; init; }

    /// <summary>Those buttons say what the bar's say, on plates of about the words' width: they may go along with the bar's words in them.</summary>
    public bool ButtonsRide { get; init; }

    /// <summary>A selection has the bar.</summary>
    public bool Selecting { get; init; }

    /// <summary>The cover stands over the words, not beside them: it makes its place at the bar's start before they rise into the bar.</summary>
    public bool CoverFirst { get; init; }

    /// <summary>The title stands in the middle of its column (on one line): it docks by its words, not by its box's corner.</summary>
    public bool Centred { get; init; }

    /// <summary>A bar cover the head does not show at rest: where it comes from (it fades in on its way, <see cref="ShyTravel.Face"/>).</summary>
    public RectF? CoverFrom { get; init; }

    /// <summary>The words stand on a photograph that ends here (0: they stand on the page): they do not fall out of its foot before they have turned to the page's
    /// colours (<see cref="ShyTravel.InkTurn"/>).</summary>
    public float PhotoFoot { get; init; }
}

/// <summary>A head's plan at one size: its clock, each piece's way, the buttons' move and how much of the bar they take.</summary>
/// <param name="Whole">The whole button row travels; false: Play alone, the others leave.</param>
/// <param name="Half">Play alone goes on as the bar's own Play: without its menu half, or in the bar's own form (<see cref="ShyHead.OwnButtons"/>).</param>
/// <param name="ButtonsX">How far Play goes sideways (the others: <paramref name="OthersX"/>), and all of them up (<paramref name="ButtonsY"/>).</param>
/// <param name="ButtonsWidth">What the bar keeps free for them at its end.</param>
/// <param name="OneLine">A title on two lines: how long the one line it becomes on its way may be, at the head's own size (it ends inside the page from the moment it
/// stands alone; what the bar's end takes of it goes as the bar's own run takes over). 0: the title is on one line already.</param>
/// <param name="TitleCut">The bar's title is not the picture of the head's (either of them is cut, or they are of two faces), and the byline (<paramref name="FactsCut"/>).</param>
/// <param name="Selecting">The selection bar has the band: the buttons make room for it as it comes in.</param>
internal readonly record struct ShyTravel(ShyTimes Times, ShyPath Cover, ShyPath Title, ShyPath? Facts, bool Whole, bool Half, float ButtonsX, float OthersX, float ButtonsY,
    float ButtonsWidth, float OneLine, bool TitleCut, bool FactsCut, bool Selecting)
{
    /// <summary>The bar's buttons have a form of their own (<see cref="ShyHead.OwnButtons"/>): it keeps as much room as they take.</summary>
    public bool OwnButtons { get; init; }

    /// <summary>The bar's own Play (<see cref="Half"/>) and its own Follow, on their way from the head's; null: it has none.</summary>
    public ShyOwn? OwnPlay { get; init; }

    /// <inheritdoc cref="OwnPlay"/>
    public ShyOwn? OwnFollow { get; init; }

    /// <summary>The offset by which the head's Play and Follow have turned into the bar's words they went along with; 0: they do not go along.</summary>
    public double Turn { get; init; }

    /// <summary>The head's Play and Follow go along with the bar's words in them (<see cref="Turn"/>).</summary>
    public bool Rides => Turn > 0.0;

    /// <summary>The bar stands at the head's foot (<see cref="ShyBar.Stands"/>).</summary>
    public bool Stands { get; init; }

    double TurnFrom => Turn - Times.Of(Rules.TurnOver);

    /// <summary>From here the pointer is the bar's words', not the buttons' that carry them.</summary>
    public double TurnMid => (TurnFrom + Turn) * 0.5;

    /// <summary>The size the one line of a title on two lines is drawn at, where the head fits its title to the column; 0: the title's own.</summary>
    public float OneSize { get; init; }

    /// <summary>Play's way: across, then up; out over the last DIPs while a selection has the band, and early where the bar's own Play takes over.</summary>
    public ScrollEffect[] Buttons => OwnButtons ? Goes(OwnPlay) : Ride(ButtonsX, Half ? ScrollEffect.Fade(Times.Of(Rules.HalfIn), Times.Of(Rules.ExtrasGone), 1f, 0f) : Kept);

    /// <summary>A button the bar has in another form (<paramref name="own"/>): along with that one until it has turned into it, or gone where it stands, once the bar's own
    /// stands in it.</summary>
    public ScrollEffect[] Goes(ShyOwn? own) => Rides && own is { } way
        ? CommonShyHeader.Rows(CommonShyHeader.Across(0.0, Times.Slide, 0f, -way.X), ScrollEffect.Parallax(0.0, Times.Span, 0f, -way.Y), ScrollEffect.Fade(TurnFrom, Turn, 1f, 0f))
        : Ride(0f, ScrollEffect.Fade(Times.Of(Rules.HalfIn), Times.Of(Rules.WideGone), 1f, 0f));

    /// <summary>A button of the bar's own on its way from the head's: under it all the way, on its words until it turns, or out of it once that has gone
    /// (<see cref="ShyOwn.Late"/>).</summary>
    public ScrollEffect[] Own(in ShyOwn own) => CommonShyHeader.Rows(CommonShyHeader.Across(own.Late && !Rides ? Times.Of(Rules.WideGone) : 0.0, Times.Slide, own.X, 0f),
        ScrollEffect.Parallax(0.0, Times.Span, own.Y, 0f),
        own.Late && Rides ? ScrollEffect.Fade(TurnFrom, Turn, 0f, 1f) : ScrollEffect.Fade(0.0, Times.Of(Rules.HalfIn), 0f, 1f));

    /// <summary>The other buttons: beside Play into the bar, or, where it has no room for them, along with it and gone early.</summary>
    public ScrollEffect[] Extras => Whole ? Ride(OthersX, Kept) : Ride(ButtonsX, ScrollEffect.Fade(0.0, Times.Of(Rides ? Rules.PassedGone : Rules.ExtrasGone), 1f, 0f));

    /// <summary>What stands beside Play and is not a button (what it plays, how far): up with it, gone before Play passes.</summary>
    public ScrollEffect[] Beside => Ride(0f, ScrollEffect.Fade(0.0, Times.Of(Rules.BesideGone), 1f, 0f));

    ScrollEffect Kept => ScrollEffect.Fade(Times.BarFrom, Times.Span, 1f, Selecting ? 0f : 1f);

    ScrollEffect[] Ride(float x, ScrollEffect fade) => CommonShyHeader.Rows(CommonShyHeader.Across(0.0, Times.Slide, 0f, x), ScrollEffect.Parallax(0.0, Times.Span, 0f, ButtonsY), fade);

    /// <summary>The line over the title: it goes up ahead of it.</summary>
    public ScrollEffect[] Lead => CommonShyHeader.Leave(Times.Of(Rules.LeadGone), Title.RiseBy(Times.Of(Rules.LeadGone)));

    /// <summary>The words under the title that the bar does not carry: they keep the facts' pace, so nothing overtakes them while they go.</summary>
    public ScrollEffect[] Words => Leaves(Rules.WordsGone);

    /// <summary>Such words right over the buttons, which come up faster: gone before the buttons stand on them.</summary>
    public ScrollEffect[] Passed => Leaves(Rules.BesideGone);

    ScrollEffect[] Leaves(float by) => CommonShyHeader.Leave(Times.Of(by), (Facts ?? Title).RiseBy(Times.Of(by)));

    /// <summary>Anything else that only leaves (a list's bar under the head): up with the page, gone before the buttons pass.</summary>
    public ScrollEffect[] List => Page(ScrollEffect.Fade(Times.Of(Rules.ListFrom), Times.Of(Rules.ListGone), 1f, 0f));

    /// <summary>What lies behind the head (a photograph, a wash): up with the page, gone before the words have docked.</summary>
    public ScrollEffect[] Photo => Page(ScrollEffect.Fade(Times.Way(Rules.PhotoFrom), Times.Way(Rules.PhotoGone), 1f, 0f));

    /// <summary>The picture inside the photograph's frame, whose top stands <paramref name="top"/> under the page's: it falls behind the frame once that top has left.</summary>
    public ScrollEffect Drift(float top) => ScrollEffect.Parallax(top, Times.Span, 0f, (float)Math.Max(0.0, Times.Span - top) * Rules.PhotoDrift);

    /// <summary>The offset at which what stands on the photograph has to be read against the page instead.</summary>
    public double InkTurn => Times.Way(Rules.InkTurn);

    ScrollEffect[] Page(ScrollEffect fade) => [ScrollEffect.Parallax(0.0, Times.Span, 0f, (float)-Times.Span), fade];

    /// <summary>A travelling piece hands over to the bar's own: it goes once that one is there, or, where they are not one picture (<paramref name="cut"/>), while it
    /// comes: from half-way on, or along with it where their letters do not meet either (<see cref="Rules.OneFace"/>).</summary>
    public ScrollEffect Out(bool cut = false)
    {
        if (Stands) return ScrollEffect.Fade(Times.Of(Rules.MeetFrom), Docked, 1f, 0f);
        if (!cut) return ScrollEffect.Fade(LandTo, Docked, 1f, 0f);
        double late = Title.Scale < Rules.OneFace ? 0.0 : (LandTo - LandFrom) * Rules.CrossLate;
        return ScrollEffect.Fade(LandFrom + late, LandTo + late, 1f, 0f);
    }

    /// <inheritdoc cref="Out"/>
    public ScrollEffect In => ScrollEffect.Fade(LandFrom, LandTo, 0f, 1f);

    /// <summary>A byline in the bar's own words (none of the head's becomes it): it comes in under the title as that docks.</summary>
    public ScrollEffect[] Byline => Title.Follow(ScrollEffect.Fade(LandTo, Docked, 0f, 1f));

    double LandFrom => Land(Rules.LandInFrom, Rules.LandSizeFrom);
    double LandTo => Land(Rules.LandInTo, Rules.LandSizeTo);

    /// <summary>The offset at which the bar's own pieces have taken over.</summary>
    public double Docked => Stands ? Times.Of(Rules.MeetTo) : Land(Rules.LandOutTo, Rules.LandSizeOut);

    /// <summary>A share of the way; for a display-size title, where the bar's title is drawn at <paramref name="size"/> times its own size.</summary>
    double Land(float share, float size) => Times.Way(Title.Scale >= Rules.OneFace ? share : Math.Max(share, (1f - Title.Scale * size) / (1f - Title.Scale)));

    /// <summary>A bar cover the head does not show: it fades in on its way, once the line it starts from has left.</summary>
    public ScrollEffect Face => ScrollEffect.Fade(Times.Way(Rules.FaceInFrom), Times.Way(Rules.FaceInTo), 0f, 1f);

    /// <summary>What only the bar has comes in over the collapse's last DIPs.</summary>
    public ScrollEffect Bar => ScrollEffect.Fade(Times.BarFrom, Times.Span, 0f, 1f);

    /// <summary>The plan for the head as it is laid out now, over <paramref name="span"/> DIP of scroll; null before its pieces have been laid out once, or where the
    /// collapse is too short to travel. <paramref name="whole"/> is the button row's last answer: it comes back only past its hold.</summary>
    public static ShyTravel? Plan(ShyLedger at, SceneStore? scene, float span, in ShyBar bar, in ShyHead head, ref bool whole)
    {
        if (span < Rules.MinSpan || !at.Find(scene, ShyPiece.Title, out RectF title)) return null;
        // The first button that docks sets the row's clock: Play, or Follow on a page that plays nothing. A page may have neither.
        RectF follow = default;
        bool plays = at.Find(scene, ShyPiece.Play, out RectF play), follows = head.OwnButtons && at.Find(scene, ShyPiece.Follow, out follow), docks = plays || follows;
        RectF first = plays ? play : follow, cover = default;
        bool covers = bar.Cover > 0f && !bar.Stands;
        if (head.CoverFrom is { } hidden) cover = hidden;
        else if (covers && !at.Find(scene, ShyPiece.Cover, out cover)) return null;
        bool byline = head.Facts.Shrink > 0f;

        // THE BUTTONS. The row travels whole while the title keeps its room beside it (and only off one line: a row the column wrapped has no one place).
        RectF rest = default;
        bool row = head.HasActions && at.Find(scene, ShyPiece.Actions, out rest) && MathF.Abs(rest.Y + rest.H * 0.5f - play.Y - play.H * 0.5f) < 1f;
        float extra = head.HasExtra && at.Find(scene, ShyPiece.Extra, out RectF only) ? only.W + bar.Gap : 0f;
        float room = bar.Width - bar.Inset - bar.TextX - bar.Gap - bar.Between - extra, rowW = row ? play.W + MathF.Min(rest.X - play.Right, bar.Gap) + rest.W : play.W;
        whole = !head.OwnButtons && (!head.HasActions || row && room - rowW >= Rules.TitleRoom + (whole ? 0f : Rules.RoomHold));
        bool half = !whole && (head.OwnButtons || !head.Selecting && head.PlayTail > 0f);
        float end = bar.Width - bar.Inset, buttons = whole ? rowW : half ? play.W - head.PlayTail : play.W, buttonsX = end - buttons - play.X, buttonsY = (bar.Height - first.H) * 0.5f;
        ShyOwn? ownPlay = half ? new ShyOwn(-buttonsX, first.Y - buttonsY, false) : null, ownFollow = null;
        if (head.OwnButtons)
        {
            // The bar's own: each from the head's words. What stands first of them is where the bar's end begins (a word the head does not show takes its room too).
            float from = end;
            if (at.Find(scene, ShyPiece.BarPlay, out RectF barPlay)) from = MathF.Min(from, barPlay.X);
            if (at.Find(scene, ShyPiece.BarFollow, out RectF barFollow)) from = MathF.Min(from, barFollow.X);
            ownPlay = plays ? OutOf(at, scene, ShyPiece.Play, in play, ShyPiece.BarPlay, in barPlay) : null;
            ownFollow = follows ? OutOf(at, scene, ShyPiece.Follow, in follow, ShyPiece.BarFollow, in barFollow) : null;
            (buttons, buttonsX) = (end - from, 0f);
        }

        // THE CLOCK, off the bar's own lines.
        float titleTop = bar.TitleTop(byline), foot = titleTop + bar.TitleLine + (byline ? bar.BylineLine : 0f);
        var times = bar.Stands ? new ShyTimes(span, span, span * Rules.Slide) : docks ? ShyTimes.Of(span, first.Y, buttonsY, foot) : ShyTimes.Alone(span);
        if (head.PhotoFoot > 0f)
        {
            // The photograph goes up with the page, the words at their own pace: they fall behind it by the difference.
            float wordsFoot = byline && at.Find(scene, ShyPiece.Facts, out RectF facts) ? facts.Bottom : title.Bottom, rise = title.Y + title.H * 0.5f - titleTop - bar.TitleLine * 0.5f;
            double dock = Math.Clamp(rise + (head.PhotoFoot - wordsFoot) / Rules.InkTurn, span * Rules.DockMin, times.Dock);
            times = times with { Dock = dock, Slide = Math.Min(times.Slide, dock) };
        }
        // The head's buttons that go along take what stands between and after them with them. (Your own profile has neither Play nor Follow: its buttons leave.)
        double turn = head.OwnButtons && head.ButtonsRide && docks ? TurnOf(in times, bar.Width, in play, ownPlay, in follow, ownFollow) : 0.0;
        if (turn > 0.0 && (ownPlay ?? ownFollow) is { } goes) buttonsX = -goes.X;

        // Side by side the pieces travel together; a cover over the words makes its place at the bar's start before the words rise into the bar beside it.
        double early = head.CoverFirst ? times.Way(Rules.StackedCover) : times.Dock;

        ShyPath coverWay = covers
            ? new ShyPath(cover.X, cover.Y, 0f, cover.H * 0.5f, bar.Inset, bar.Height * 0.5f, bar.Cover / cover.H, early, early)
            : default;

        // The title's first line, at the height the run really stands at (a script whose line is taller than the ramp's keeps its own).
        int lines = head.Title.Lines > 0 ? head.Title.Lines : Math.Max(1, (int)MathF.Round(title.H / head.TitleLine));
        var titleWay = new ShyPath(title.X, title.Y, head.Centred ? at.WordsX(scene, ShyPiece.Title) : 0f, title.H / lines * 0.5f, bar.TextX, titleTop + bar.TitleLine * 0.5f, head.Title.Shrink, early, times.Dock);

        // The facts dock on the byline by the first NAME: the portraits before it leave.
        ShyPath? factsWay = null;
        if (head.HasFacts && byline && at.Find(scene, ShyPiece.Facts, out RectF line))
        {
            RectF from = head.HasNames && at.Find(scene, ShyPiece.Names, out RectF n) ? n : line;
            factsWay = new ShyPath(line.X, line.Y, from.X - line.X, from.Y - line.Y + from.H * 0.5f, bar.TextX, titleTop + bar.TitleLine + bar.BylineLine * 0.5f,
                head.Facts.Shrink, early, times.Dock);
        }
        float lane = MathF.Min(room - buttons, bar.TitleCap);
        return new ShyTravel(times, coverWay, titleWay, factsWay, whole, half, buttonsX, row ? end - rest.W - rest.X : buttonsX, docks ? buttonsY - first.Y : -span, buttons,
            lines > 1 ? titleWay.LineRoom(times.Way(Rules.LineInTo), end) : 0f, head.Title.Cut || head.Title.OtherFace || head.Title.BarWidth > lane || head.Title.Shrink < Rules.OneFace,
            head.Facts.Cut || head.Facts.OtherFace || head.Facts.BarWidth > lane, head.Selecting) { OwnButtons = head.OwnButtons, OwnPlay = ownPlay, OwnFollow = ownFollow, Turn = turn,
            OneSize = head.Title.Size, Stands = bar.Stands };
    }

    /// <summary>How far down the scroll Play and Follow may go along with the bar's words in them: while their plates stand in the page and apart (both go at a steady pace,
    /// so the gap between them closes at one too). 0: they do not set off.</summary>
    static double TurnOf(in ShyTimes times, float width, in RectF play, ShyOwn? ownPlay, in RectF follow, ShyOwn? ownFollow)
    {
        float way = 1f;
        if (ownPlay is { } p) way = Inside(in play, -p.X, width);
        if (ownFollow is { } f) way = MathF.Min(way, Inside(in follow, -f.X, width));
        if (ownPlay is { } first && ownFollow is { } second)
        {
            float gap = follow.X - play.Right, last = gap + first.X - second.X;
            if (gap < Rules.PlateAir || MathF.Abs(play.Y + play.H * 0.5f - follow.Y - follow.H * 0.5f) >= 1f) return 0.0;   // two rows of buttons
            if (last < Rules.PlateAir) way = MathF.Min(way, (gap - Rules.PlateAir) / (gap - last));
        }
        double turn = Math.Min(times.Of(Rules.TurnBy), times.Slide * way);
        return turn >= times.Of(Rules.TurnMin) ? turn : 0.0;
    }

    /// <summary>The share of a <paramref name="plate"/>'s way (<paramref name="dx"/>) for which it stands inside the page: its words dock near the page's edge, its plate would
    /// run past it.</summary>
    static float Inside(in RectF plate, float dx, float width)
        => dx > 0f ? Math.Clamp((width - plate.Right) / dx, 0f, 1f) : dx < 0f ? Math.Clamp(-plate.X / dx, 0f, 1f) : 1f;

    /// <summary>The way of the bar's own button (<paramref name="own"/>, at <paramref name="there"/>) out of the head's (<paramref name="piece"/>, at
    /// <paramref name="rest"/>): its words from the head's words, its middle from the head's. It stands still until it has been laid out once.</summary>
    static ShyOwn OutOf(ShyLedger at, SceneStore? scene, int piece, in RectF rest, int own, in RectF there) => there.W <= 0f ? new ShyOwn(0f, 0f, true)
        : new ShyOwn(rest.X + at.WordsX(scene, piece, own) - there.X - at.WordsX(scene, own), rest.Y - there.Y + (rest.H - there.H) * 0.5f, true);
}
