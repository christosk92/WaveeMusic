// ── Themes/Classic/Structure/Rules/Tiers.Podcast.cs — Classic's podcast pages v2 per window tier (the show, the episode, the audiobook) ─────────────
//
// The concept `winui-podcast-v2.html` (theme=classic): an album page. A cover column on the left that stays while the list scrolls (280 from 1008, 240
// below), stacked over the list at Compact (one scroller; a 120 cover, a 200 still) and on any page too narrow for both. The episode page keeps the
// chapters and the transcript side by side only at Standard and up; below, the transcript is a tab. A row click opens its episode at every width.
// Compact targets are 40 (owner rule), 32 elsewhere (Classic's control height).
//
// The WINDOW tier (`ctx.Tier().Window`): Compact < 528, Small 528-1007, Standard 1008-1919, Huge >= 1920 (Classic's ladder, `ClassicTiers`). It sizes the controls.
//
// THE ARRANGEMENT follows the page's own room, of which the window says too little (488 of a 536 window; 472 of an 1100 one with the queue open; 376 of a 680 one
// beside the library's list of books). Where the cover column would leave the list less than it needs it stands over it, as at Compact. A page picks that form from its own
// width (`ClassicPodcastKit.FormPage`) and never compares one (WVTH013): a book's and an episode's sections need `MainMinW` (`Form`: from 600 the cover column of a Small
// window stands beside them, from 640 the wider one), the rows of a show `RowsMinW` (`ShowForm`: 648 and 688). The library's column (`PodcastPagePlace.Embedded`) has the
// second edge of `Form` alone (`ColumnForm`), and the rung (`Beside`) is the same edge on its facts, for the page's first frame.

using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using P = Wavee.Themes.Classic.ClassicPodcastRules;

namespace Wavee.Themes.Classic;

/// <summary>What Classic's podcast pages are in one window tier.</summary>
public sealed record ClassicPodcastLayout
{
    public required WidthTier Tier { get; init; }
    /// <summary>The cover column stands over the list (Compact, and a page too narrow for both): one scroller, the column's parts in a narrower form, the first of them the
    /// page's pinned head.</summary>
    public required bool Stacked { get; init; }
    /// <summary>The band that head ends in: what the page's scroller has pinned at its top (0 beside the list).</summary>
    public float BandH => Stacked ? Detail.BandLayout.Height : 0f;
    /// <summary>The window is a phone's: a row writes its date and length under its name, the search is a button, the tabs are big. A larger window that stands the cover
    /// over the list keeps the forms it has beside it.</summary>
    public bool Compact => Tier == WidthTier.Compact;
    /// <summary>The cover column's width (0 when stacked).</summary>
    public required float ColumnW { get; init; }
    /// <summary>The cover (the show's, the book's) and the episode still's width.</summary>
    public required float Cover { get; init; }
    public required float StillW { get; init; }
    /// <summary>A control's height: 32, Compact's 40.</summary>
    public required float Target { get; init; }
    /// <summary>The list's side padding (24; 16 when stacked, the column's own).</summary>
    public required float MainPad { get; init; }
    /// <summary>A row shows its one line of description (not at Compact).</summary>
    public required bool RowDescription { get; init; }
    /// <summary>The episode page: the chapters card and the transcript side by side (Standard and up), else the transcript is a tab.</summary>
    public required bool TwoCards { get; init; }
    /// <summary>The episode page's cards' height.</summary>
    public required float CardsH { get; init; }
    /// <summary>The audiobook's About sits beside its facts (Standard and up), else under them.</summary>
    public required bool AboutBeside { get; init; }
    /// <summary>Following carries its check glyph (the 240 column has no room for it beside the bell, Share and ⋯; the word carries the state).</summary>
    public required bool FollowGlyph { get; init; }
    /// <summary>The filters are a 40 menu button (Compact) instead of the words rail.</summary>
    public required bool FilterMenu { get; init; }
    /// <summary>A row of the book's contents (36; Compact's 44).</summary>
    public required float TocRowH { get; init; }
    /// <summary>A chapter's segment of the whole book's line plays it (not at Compact: too small to touch).</summary>
    public required bool SegmentsPlay { get; init; }
}

/// <summary>Classic's podcast pages' tier records.</summary>
public static class ClassicPodcastTiers
{
    public static readonly ClassicPodcastLayout Standard = new()
    {
        Tier = WidthTier.Standard, Stacked = false, ColumnW = P.ColumnW, Cover = P.ColumnW - P.ColumnPadStart - P.ColumnPadEnd,
        StillW = P.ColumnW - P.ColumnPadStart - P.ColumnPadEnd, Target = P.Target, MainPad = P.MainPad, RowDescription = true,
        TwoCards = true, CardsH = P.CardsH, AboutBeside = true, FollowGlyph = true, FilterMenu = false, TocRowH = P.TocRowH, SegmentsPlay = true,
    };

    public static readonly ClassicPodcastLayout Huge = Standard with { Tier = WidthTier.Huge };

    public static readonly ClassicPodcastLayout Small = Standard with
    {
        Tier = WidthTier.Small, ColumnW = P.ColumnSmallW, Cover = P.ColumnSmallW - P.ColumnPadStart - P.ColumnPadEnd,
        StillW = P.ColumnSmallW - P.ColumnPadStart - P.ColumnPadEnd, TwoCards = false, AboutBeside = false, FollowGlyph = false,
    };

    public static readonly ClassicPodcastLayout Compact = Small with
    {
        Tier = WidthTier.Compact, Stacked = true, ColumnW = 0f, Cover = P.CoverStacked, StillW = P.StillStacked, Target = P.TargetCompact,
        MainPad = P.MainPadCompact, RowDescription = false, CardsH = P.CardsHCompact, FollowGlyph = true, FilterMenu = true, TocRowH = P.TocRowHCompact, SegmentsPlay = false,
    };

    /// <summary>From where a cover column of <paramref name="width"/> stands beside what needs <paramref name="list"/>: both, and the list's padding. A narrower page gives
    /// it up at once, a wider one takes it back with the detail page's hold.</summary>
    static TierEdge BesideFrom(float width, float list)
        => new(width + P.MainPad + P.MainPad + list, NarrowHold: 0f, WidenHold: ClassicDetailTiers.ModeHold);

    /// <summary>The rung from which the library's column holds a book's cover column beside its chapters (640). One rung for every window tier, though Small's cover column
    /// is 40 narrower: there the list of books grows by 100 at a content width of 880, so an edge of its own would trade the two forms four times within 150 DIP.</summary>
    public static NamedRung Beside { get; } = new("classic.podcast.beside", BesideFrom(P.ColumnW, P.MainMinW), RungAxis.Content);

    /// <summary>The ladder a book's and an episode's page picks its form from by its own width: 0 the cover over its sections, 1 beside them where the cover column is Small's
    /// (600), 2 beside them in every window (640).</summary>
    public static TierLadder Form { get; } = TierLadder.Of(BesideFrom(P.ColumnSmallW, P.MainMinW), Beside.Edge);

    /// <summary><see cref="Form"/> of a show's page, whose rows need more (648 and 688).</summary>
    public static TierLadder ShowForm { get; } = TierLadder.Of(BesideFrom(P.ColumnSmallW, P.RowsMinW), BesideFrom(P.ColumnW, P.RowsMinW));

    /// <summary><see cref="Form"/> in the library's column: <see cref="Beside"/>'s edge alone.</summary>
    public static TierLadder ColumnForm { get; } = TierLadder.Of(TierEdge.None, Beside.Edge);

    /// <summary>What the page picks its form from until it has a width: the width the frame leaves it in a <paramref name="window"/> this wide. In the library's
    /// <paramref name="column"/> one on the side of the edge the library measured its column on.</summary>
    public static float FormSeed(in TierFacts facts, float window, bool column)
        => !column ? Detail.Breakpoints.EstimatePageWidth(in facts, window)
            : facts.Policy is { } policy && policy.IndexOfRung(Beside.Id) >= 0 && facts.Rung(Beside.Id) ? Beside.Edge.At : 0f;

    /// <summary>The window tier's record; where the CONTENT region is narrower than Standard (an inline panel beside a Standard window: the queue), the
    /// side-by-side forms of the list column (the chapters beside the transcript, About beside the facts) give way, so nothing is squeezed.</summary>
    public static ClassicPodcastLayout Of(in TierFacts facts)
    {
        if (facts.Policy is null) return Standard;
        var l = For(facts.Window);
        return l.TwoCards && facts.Content < WidthTier.Standard ? l with { TwoCards = false, AboutBeside = false } : l;
    }

    /// <summary>The record of a page in one <paramref name="form"/> (<see cref="Form"/>, <see cref="ShowForm"/>): <see cref="Of"/>'s, with the cover over the list where the
    /// page is too narrow to hold both.</summary>
    public static ClassicPodcastLayout Page(in TierFacts facts, int form)
    {
        var l = Of(in facts);
        return l.Stacked || form >= (l.Tier == WidthTier.Small ? 1 : 2) ? l : l with
        {
            Stacked = true, ColumnW = 0f, Cover = P.CoverStacked, StillW = P.StillStacked, MainPad = P.MainPadCompact, TwoCards = false, AboutBeside = false,
            FollowGlyph = true,
        };
    }

    public static ClassicPodcastLayout For(WidthTier tier) => tier switch
    {
        WidthTier.Compact => Compact,
        WidthTier.Small => Small,
        WidthTier.Huge => Huge,
        _ => Standard,
    };
}
