// ── Theming/Contracts/PodcastPageProps.cs — the props of the podcast show, episode and audiobook pages (podcast pages v2) ──────────────────────
//
// One snapshot record per page (`PodcastShowView`, `PodcastEpisodeView`, `AudiobookView`) carried as an `IReadSignal`: the host rebuilds it when its
// inputs publish, never per frame, and a template binds it (or reads it in the region that needs it). Every text a theme shows is already worked out
// and localised by the host (labels, dates, lengths, "N min left"); a theme picks its casing with `R.Case` / `TextEl.Case` and never formats a number.
// The page's own cells (filter, search, sort, selection, expansion, tabs) are the host's signals, read through `IReadSignal`, written through verbs; the
// search text travels as `Func<Signal<string>>` (a writable cell, WVTH006). Live playback values (the position the transcript and the map follow) are
// separate signals, bound only in the leaves that move.

using System.Collections.Immutable;
using FluentGpu.Controls;
using FluentGpu.Foundation;
using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

/// <summary>Where a podcast page is drawn. <see cref="Embedded"/> is true inside another page's column (the library's, <c>PodcastPages.LibraryPane</c>: a
/// podcast there is <see cref="ViewKeys.LibraryShowEpisodes"/>, a book <see cref="ViewKeys.LibraryBookChapters"/>, which a structure may draw as the book's
/// whole page): what stands there is not the route's page, so its head is not the page's title (a structure that keys its head as the page title for the lint
/// guide keys it as itself there).</summary>
public static class PodcastPagePlace
{
    public static readonly FluentGpu.Hooks.Context<bool> Embedded = new(false);

    /// <summary>Where the page is embedded: opens the page on its own (its route). A structure makes the embedded page's head (cover and title) a way
    /// there and shows one plain link for it ("View details"), as the album column's "Open album" does (owner, 2026-11-18). Null on the page's own
    /// route: it is already there.</summary>
    public static readonly FluentGpu.Hooks.Context<Action?> OpenFull = new(null);
}

/// <summary>Whether a page's data is still on its way, landed, or failed.</summary>
public enum PodcastLoad : byte { Pending, Ready, Failed }

/// <summary>An episode's state at rest (concept note 3): New (an accent dot and the word), Unplayed (a semibold title), InProgress (a ring and the time
/// left), Played (a check, a quiet title and "Played").</summary>
public enum PodcastRowState : byte { Unplayed, New, InProgress, Played }

/// <summary>The SelectorBar's filters (concept note 4). Unplayed excludes episodes you have started.</summary>
public enum PodcastFilter : byte { All, Unplayed, InProgress, Saved }

/// <summary>What the one smart action plays ("The smart action, state by state").</summary>
public enum PodcastSmartKind : byte { Resume, PlayNewest, PlayPart, CaughtUp }

/// <summary>The details pane's / About's tabs on the show page.</summary>
public enum PodcastPaneTab : byte { Episode, About }

/// <summary>The episode page's sections (the transcript is a tab only where the window is too narrow to keep it beside the chapters).</summary>
public enum PodcastEpisodeTab : byte { Chapters, About, Transcript, Comments }

/// <summary>Where a listener is in an audiobook.</summary>
public enum AudiobookState : byte { NotStarted, InProgress, Finished }

/// <summary>One episode as every theme reads it. <see cref="Number"/> is the part number of a serial (by position) or the episode's own number, 0 = none.
/// <see cref="Progress"/> is 0..1 (a ring for <see cref="PodcastRowState.InProgress"/> only).</summary>
public sealed record PodcastEpisodeVm(
    string Id, string Title, string Description, int Number, bool Serial,
    string Date, int Year, string Length, string Left, float Progress,
    PodcastRowState State, bool Saved, bool Video, bool Trailer, bool Playable,
    int ChapterCount, bool HasTranscript, string? ArtUrl)
{
    /// <summary>The details pane's eyebrow ("Episode 103 · 12 Nov 2026", "Part 3 · 4 Mar 2025"); empty when nothing is known.</summary>
    public string Eyebrow { get; init; } = "";
    /// <summary>The date with its year ("12 Nov 2026"), for the pane's meta line.</summary>
    public string LongDate { get; init; } = "";
    /// <summary>The description as HTML when the provider sent it ("" = only <see cref="Description"/>); render it with the house rich text.</summary>
    public string DescriptionHtml { get; init; } = "";
    /// <summary>A video episode's own still (16:9), or null: where it is set a theme draws IT as the episode's picture, wide, and
    /// <see cref="ArtUrl"/> (often the show's square cover) only where there is none.</summary>
    public string? StillUrl { get; init; }
    /// <summary>The month it came out (1..12; 0 = not known): the list groups by it.</summary>
    public int Month { get; init; }
    /// <summary>The episode's own number as a row writes it beside the title ("97"; "" = the show does not number its episodes).</summary>
    public string Numeral { get; init; } = "";
    readonly string _shortTitle = "", _blurb = "";
    /// <summary>The title without what every episode of the show repeats in it (the show's name, "EP 97 -"): what a row writes beside
    /// <see cref="Numeral"/>. The whole <see cref="Title"/> where nothing repeats.</summary>
    public string ShortTitle { get => _shortTitle.Length > 0 ? _shortTitle : Title; init => _shortTitle = value; }
    /// <summary>The description without the opening line the show's episodes share ("Welcome back!"): a row's one line starts on what THIS
    /// episode is about. The whole <see cref="Description"/> where none is shared.</summary>
    public string Blurb { get => _blurb.Length > 0 ? _blurb : Description; init => _blurb = value; }
    /// <summary>The episode is for a show's subscribers (Spotify's paywall) / only its preview is available (the full episode is not playable).</summary>
    public bool Paywalled { get; init; }
    public bool PreviewOnly { get; init; }
    /// <summary>The lock tag of a restricted episode ("Subscribers only", "Preview only", "Unavailable"; "" = none): a row draws it with the lock glyph
    /// beside its meta, and a row that is not <see cref="Playable"/> draws its play button off.</summary>
    public string Lock { get; init; } = "";
    /// <summary>The episode is explicit (the house "E" in the row's meta) / a bonus episode (the Bonus tag; <see cref="Trailer"/> is the trailer's).</summary>
    public bool Explicit { get; init; }
    public bool Bonus { get; init; }
}

/// <summary>One item of the smart action's menu ("Other ways to play").</summary>
public sealed record PodcastMenuItem(string Label, string? Sub, string Glyph, bool Checked, Action Invoke);

/// <summary>The one smart action (concept note 1): the label names what it does, <see cref="EpisodeTitle"/> the episode, <see cref="Why"/> the prefix
/// ("Up next", "New"; empty when caught up), <see cref="Sub"/> the line under it (the time left and chapter, the date and length, the part count, the
/// caught-up line). <see cref="Accent"/> false = caught up: a standard button, no accent. <see cref="Progress"/> &lt; 0: no bar.</summary>
public sealed record PodcastSmart(
    PodcastSmartKind Kind, string EpisodeId, string Label, string Why, string EpisodeTitle, string Sub, float Progress, bool Accent,
    ImmutableArray<PodcastMenuItem> Menu)
{
    /// <summary>Caught up with a show that has a rhythm: the day its next episode is likely, alone ("Sep 3"), for a place with no room for the sentence
    /// <see cref="Sub"/> says it in. Else "".</summary>
    public string NextOn { get; init; } = "";
}

/// <summary>One group of the episode list: "New since your last visit" (<see cref="Fresh"/>, offers Mark all as played), a month ("October"), or a
/// serial's "In order". <see cref="Count"/> is how many of its rows show. <see cref="Rows"/> index <see cref="PodcastShowView.Episodes"/>.</summary>
public sealed record PodcastGroup(string Key, string Title, int Count, bool Fresh, ImmutableArray<int> Rows)
{
    /// <summary><see cref="Count"/> as the header shows it ("" = none).</summary>
    public string CountText { get; init; } = "";
    /// <summary>A month group's year (0: "new since your last visit", a serial's one group, an undated run): the jump list lands on a year's first
    /// group.</summary>
    public int Year { get; init; }
    /// <summary><see cref="Year"/> as a header writes it beside the month ("2026"; "" = none).</summary>
    public string YearText { get; init; } = "";
    /// <summary>The first group of its year in the list: its header says the year (the ones after it say the month alone; a pinned header always
    /// says both).</summary>
    public bool OpensYear { get; init; }
}

/// <summary>One cell of the jump list: a year and how many episodes it holds.</summary>
public sealed record PodcastYear(int Year, string Label, string Count)
{
    /// <summary>How many episodes the year holds (the group header's count).</summary>
    public int Episodes { get; init; }
}

/// <summary>A filter of the SelectorBar with its count (0 shows no count).</summary>
public sealed record PodcastFilterVm(PodcastFilter Filter, string Label, int Count)
{
    /// <summary><see cref="Count"/> as the SelectorBar shows it ("" = none).</summary>
    public string CountText { get; init; } = "";
}

/// <summary>How far through the show the listener is, over the episodes known so far (Classic's listened bar): played, in progress, still to go
/// (unplayed, not new) and new since the last visit. <see cref="Text"/> is "39 played · 2 in progress · 62 to go", <see cref="NewText"/> "1 new"
/// ("" when nothing is new).</summary>
public sealed record PodcastLedger(int Played, int InProgress, int ToGo, int New, string Text, string NewText)
{
    public static PodcastLedger None { get; } = new(0, 0, 0, 0, "", "");
}

/// <summary>A "More like this" card: a show or a book.</summary>
public sealed record PodcastCardVm(string Uri, string Title, string Subtitle, string? ArtUrl);

/// <summary>A fact of the About list ("Publisher · Halden Audio").</summary>
public sealed record PodcastFact(string Label, string Value)
{
    /// <summary>The value is the DATA's (a publisher, authors, topics, genres, an edition: names, never re-cased by a theme); false = the app's own
    /// words ("Weekly", "Newest first", a length, a date), which a theme cases with its case roles.</summary>
    public bool IsName { get; init; }
}

/// <summary>The rate control's state, ONE shape for the show page and the audiobook page (their hosts share one rate verb). <see cref="Mine"/> is the
/// listener's own stars (0 = not rated yet), shown at rest in <see cref="Line"/> ("12,431 ratings · yours 5★"; "" = no public rating and none of
/// yours). <see cref="Enabled"/>: the stars take a pick now (the account may rate this show or book, the session can write, no write is in flight);
/// <see cref="Busy"/>: a write is in flight. <see cref="Title"/> heads the picker ("Rate Halden"); <see cref="Note"/> says why the stars are off, that
/// the rating is being saved, or that the write failed (<see cref="Failed"/>: draw it as an error); "" = nothing to say.</summary>
public sealed record PodcastRateVm(int Mine, bool Enabled, bool Busy, bool Failed, string Title, string Line, string Note)
{
    public static PodcastRateVm None { get; } = new(0, false, false, false, "", "", "");

    /// <summary>The rated subject's name alone (inside <see cref="Title"/>): a picker draws it as written and the title's other words with the case
    /// roles.</summary>
    public string Name { get; init; } = "";
}

/// <summary>The show's identity and the About facts. <see cref="Tone"/> is the cover's dark colour (the wash), 0 = none. <see cref="RatingX100"/> 0 = no
/// public rating; <see cref="Rating"/> is its text ("4.8"), <see cref="RatingCount"/> the hero's "(12,431)" and <see cref="Ratings"/> the card's
/// "12,431 ratings". <see cref="CanRate"/>: the listener may rate the show (the card's Rate button).</summary>
public sealed record PodcastShowHead(
    string Uri, string Title, string? ArtUrl, uint Tone, string Kind, ImmutableArray<string> Topics, bool Video, bool Serial,
    string Publisher, int RatingX100, string Rating, string RatingCount, string Ratings, bool CanRate, string Cadence, string Count, string About,
    bool Following, string? TrailerId, string TrailerSub, ImmutableArray<PodcastFact> Facts)
{
    /// <summary>The About text as HTML when the provider sent it ("" = only <see cref="About"/>).</summary>
    public string AboutHtml { get; init; } = "";
    /// <summary>The listener's own rating, 0..5 (0 = not rated).</summary>
    public int MyRating { get; init; }
    /// <summary>The show is explicit (the house "E" beside its tags) / a Spotify exclusive (the Exclusive tag).</summary>
    public bool Explicit { get; init; }
    public bool Exclusive { get; init; }
}

/// <summary>The details pane's chapters of the selected episode: up to five around the current one (<see cref="Shown"/>), how many there are in all
/// (<see cref="Total"/>; 0 with <see cref="Pending"/> false = none), and whether they are still on their way.</summary>
public sealed record PodcastPaneChapters(int Total, ImmutableArray<PodcastChapterVm> Shown, bool Pending)
{
    public static PodcastPaneChapters None { get; } = new(0, [], false);
    public static PodcastPaneChapters Loading { get; } = new(0, [], true);
}

/// <summary>What one item of the show page's episode LIST is (podcast pages list model): a group's header, an episode row, the "Load more" foot or
/// the "No episodes match" line. A theme virtualises the list over <see cref="PodcastShowView.Items"/> (only the items on screen are mounted, so a
/// show of 500 episodes scrolls and filters at the cost of 14), and puts its own prefix items (the hero, the toolbar) before them.</summary>
public enum PodcastItemKind : byte { Group, Row, More, Empty }

/// <summary>One item of <see cref="PodcastShowView.Items"/>: its kind, its group (an index into <see cref="PodcastShowView.Groups"/>, -1 for the foot
/// and the empty line) and, for a row, its episode (an index into <see cref="PodcastShowView.Episodes"/>, else -1). <see cref="First"/>: the row opens
/// its group (no rule above it). <see cref="Lead"/>: the row leads its group, the first episode of its month (never on a serial, which reads in
/// order, nor in a search): a theme sets it as the month's card, with its cover and the weight of a headline.</summary>
public readonly record struct PodcastListItem(PodcastItemKind Kind, int Group, int Episode, bool First = false, bool Lead = false);

/// <summary>The show page's snapshot.</summary>
public sealed record PodcastShowView(
    PodcastLoad Load, PodcastShowHead Head, PodcastSmart? Smart,
    ImmutableArray<PodcastEpisodeVm> Episodes, ImmutableArray<PodcastGroup> Groups, ImmutableArray<PodcastFilterVm> Filters,
    ImmutableArray<PodcastYear> Years, bool HasMore, bool Filtered, ImmutableArray<PodcastCardVm> Similar)
{
    /// <summary>How many rows pass the filter and the search (0 = "No episodes match").</summary>
    public int ShownCount { get; init; }
    /// <summary>The episode list, flattened for a virtualised list: per group its header then its rows, then the foot ("Load more") or the empty line.
    /// <see cref="Episodes"/> and <see cref="Groups"/> hold only what passes the filter and the search.</summary>
    public ImmutableArray<PodcastListItem> Items { get; init; } = [];
    /// <summary>The listened ledger (whatever the filter: it counts every known episode). Reused while it holds, like the head.</summary>
    public PodcastLedger Ledger { get; init; } = PodcastLedger.None;
    /// <summary>The show numbers its episodes (most of them say their number, or it is a serial): a row keeps a lane for
    /// <see cref="PodcastEpisodeVm.Numeral"/>, so the titles stand on one line down the list.</summary>
    public bool Numbered { get; init; }

    /// <summary>The empty snapshot a page shows while nothing is known (the skeleton is derived from the loaded layout over it).</summary>
    public static PodcastShowView Empty { get; } = new(PodcastLoad.Pending,
        new PodcastShowHead("", "", null, 0u, "", [], false, false, "", 0, "", "", "", false, "", "", "", false, null, "", []),
        null, [], [], [], [], false, false, []);
}

/// <summary>The props of <see cref="ViewKeys.PodcastShowPage"/>.</summary>
public sealed record PodcastShowPageProps
{
    /// <summary>The page's route key (stable per show): key the scroller and the page's lint root under it.</summary>
    public required string RouteKey { get; init; }
    public required IReadSignal<PodcastShowView> View { get; init; }
    public required IReadSignal<PodcastFilter> Filter { get; init; }
    public required Action<PodcastFilter> SetFilter { get; init; }
    public required Func<Signal<string>> Query { get; init; }
    public required IReadSignal<bool> Oldest { get; init; }
    public required Action ToggleSort { get; init; }
    /// <summary>The selected episode (the details pane follows it); null shows the pane's hint / About.</summary>
    public required IReadSignal<string?> Selected { get; init; }
    public required Action<string?> Select { get; init; }
    public required IReadSignal<PodcastPaneTab> PaneTab { get; init; }
    public required Action<PodcastPaneTab> SetPaneTab { get; init; }
    /// <summary>The episode on the deck and playing (its button shows Pause), else null.</summary>
    public required IReadSignal<string?> Playing { get; init; }
    /// <summary>Play the episode (Resume where it stopped), or pause it when it is the one playing.</summary>
    public required Action<string> Play { get; init; }
    /// <summary>The smart action's own click (what <see cref="PodcastShowView.Smart"/> names: Resume, Play newest, Play part N, Play latest again from the
    /// start), or pause while that episode plays.</summary>
    public required Action PlaySmart { get; init; }
    /// <summary>The selected episode's chapters for the details pane.</summary>
    public required IReadSignal<PodcastPaneChapters> PaneChapters { get; init; }
    /// <summary>Rate the show 1..5 stars (null: this session cannot write a rating); <see cref="RateState"/> says whether the stars take a pick now.</summary>
    public required Action<int>? Rate { get; init; }
    /// <summary>The rate control's state (the listener's own stars at rest, busy, failed, why it is off), live.</summary>
    public required IReadSignal<PodcastRateVm> RateState { get; init; }
    public required Action<string> Open { get; init; }
    public required Action<string> ToggleSaved { get; init; }
    public required Action<string> PlayNext { get; init; }
    public required Action MarkFreshPlayed { get; init; }
    public required Action ClearFilter { get; init; }
    public required Action LoadMore { get; init; }
    public required Action ToggleFollow { get; init; }
    public required Action PlayTrailer { get; init; }
    public required Action<string> OpenUri { get; init; }
    public required Func<string, ContextMenuModel?> RowMenu { get; init; }
    public required Func<ContextMenuModel?> ShowMenu { get; init; }
    public required Action? Share { get; init; }
    /// <summary>The eyebrow's kind word ("Podcast"): its hub. Null: the word is plain text.</summary>
    public Action? OpenKind { get; init; }
    /// <summary>A topic of <see cref="PodcastShowHead.Topics"/>, by its words: Search for it. Null: the topics are plain text.</summary>
    public Action<string>? OpenTopic { get; init; }
    /// <summary>"More like this": a card's context menu and its play button (null: none).</summary>
    public Func<string, ContextMenuModel?>? CardMenu { get; init; }
    public Action<string>? PlayCard { get; init; }
    /// <summary>An episode row's drag payload, built when a drag promotes (a cold factory; wrap it in the house's <c>Drag.Source</c>): it drops onto a
    /// playlist and onto the queue as a track does. Null: the rows carry no drag.</summary>
    public Func<string, object?>? RowDrag { get; init; }
    /// <summary>The hero cover's drag source (ONE per page, made by the host: the show as the house's show payload, read when the drag promotes):
    /// it pins onto the sidebar and drops onto a playlist or the queue as a show card does. Null: the cover carries no drag.</summary>
    public DragSource? CoverDrag { get; init; }
    /// <summary>Asks again for a show whose facts or episodes did not come. Null: the failed state offers no way to.</summary>
    public Action? Retry { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.LibraryShowEpisodes"/>: the library's list of one show's episodes. <see cref="View"/> is the show page's
/// own snapshot with nothing filtered (every episode the membership has loaded, newest first, in <see cref="PodcastShowView.Episodes"/>): a list needs
/// its load state, its episodes and <see cref="PodcastShowView.HasMore"/>, and a structure that heads the list with the show reads its
/// <see cref="PodcastShowView.Head"/>, <see cref="PodcastShowView.Ledger"/> and <see cref="PodcastShowView.Smart"/> too. A row's verbs are the show
/// page's own: a click opens the episode (<see cref="Open"/>), the play button plays or pauses it (<see cref="Play"/>), the "…" and a right-click open
/// <see cref="RowMenu"/>. The way to the show's own page is <see cref="PodcastPagePlace.OpenFull"/>.</summary>
public sealed record LibraryShowEpisodesProps
{
    /// <summary>Stable per show: key the list and its scroller under it.</summary>
    public required string RouteKey { get; init; }
    public required IReadSignal<PodcastShowView> View { get; init; }
    /// <summary>The episode on the deck and playing (its row shows Pause), else null.</summary>
    public required IReadSignal<string?> Playing { get; init; }
    public required Action<string> Play { get; init; }
    public required Action<string> Open { get; init; }
    public required Func<string, ContextMenuModel?> RowMenu { get; init; }
    /// <summary>The next page of the membership: the list asks for it as its end comes into view while <see cref="PodcastShowView.HasMore"/>.</summary>
    public required Action LoadMore { get; init; }
    /// <summary>A row's drag payload, built when a drag promotes (as <see cref="PodcastShowPageProps.RowDrag"/>). Null: the rows carry no drag.</summary>
    public Func<string, object?>? RowDrag { get; init; }
    /// <summary>Plays <see cref="PodcastShowView.Smart"/>'s episode, or pauses it while it is the one playing (as
    /// <see cref="PodcastShowPageProps.PlaySmart"/>). Null: the list has no head to play from.</summary>
    public Action? PlaySmart { get; init; }
    /// <summary>The show's own menu, for a head's "…" (as <see cref="PodcastShowPageProps.ShowMenu"/>). Null: none.</summary>
    public Func<ContextMenuModel?>? ShowMenu { get; init; }
    /// <summary>A head cover's drag source: the show, as <see cref="PodcastShowPageProps.CoverDrag"/> carries it. Null: the cover carries no drag.</summary>
    public DragSource? CoverDrag { get; init; }
    /// <inheritdoc cref="PodcastShowPageProps.Retry"/>
    public Action? Retry { get; init; }
}

/// <summary>One chapter of an episode: where it starts, its length and how far the listener is through it (0..1).</summary>
public sealed record PodcastChapterVm(int Index, string Title, int StartMs, int EndMs, string Start, string Length, float Fill, bool Current, bool Played)
{
    /// <summary>"16:34 · 6 min" (start and length, joined by the host so a recycled row's rebind formats nothing).</summary>
    public string Span { get; init; } = "";
    /// <summary>The chapter's number as text ("7").</summary>
    public string Number { get; init; } = "";
}

/// <summary>One line of the transcript, with the chapter heading it opens (null when it opens none).</summary>
public sealed record PodcastLineVm(int StartMs, string Time, string Text, string? Heading);

/// <summary>The episode page's snapshot. <see cref="State"/> picks the button (Play, Resume, Play again); <see cref="Next"/> is the card a played episode
/// shows above the chapters ("Up next in this show"); <see cref="More"/> the rows of "Next in this show".</summary>
public sealed record PodcastEpisodeView(
    PodcastLoad Load, PodcastEpisodeVm Episode, string ShowUri, string ShowTitle, string? ShowArtUrl, uint Tone,
    string Crumb, ImmutableArray<string> Meta, string PrimaryLabel, bool PrimaryAccent, ImmutableArray<PodcastMenuItem> Menu,
    ImmutableArray<PodcastChapterVm> Chapters, string MapHead, string MapSub, string MapTime, int DurationMs,
    ImmutableArray<PodcastLineVm> Transcript, PodcastLoad TranscriptLoad, string TranscriptSub,
    string About, int CommentCount, PodcastEpisodeVm? Next, string MoreSub, ImmutableArray<PodcastEpisodeVm> More,
    ImmutableArray<PodcastCardVm> Similar)
{
    /// <summary>The map head's order: true draws <see cref="MapSub"/> (quiet) before <see cref="MapHead"/> (strong): "Chapter 7 of 12 · " then the
    /// chapter's name; false draws the head first ("Played" then " · finished 9 Nov", "12 chapters" then " · select one to start there").</summary>
    public bool MapQuietFirst { get; init; }
    /// <summary>The still's corner clock ("37:00").</summary>
    public string StillTime { get; init; } = "";
    /// <summary>The episode's show-level facts the hero shows beside the title: the show is a video show and this episode carries video.</summary>
    public string VideoLabel { get; init; } = "";
    /// <summary>The section tabs' words and the transcript's empty line.</summary>
    public string NoChapters { get; init; } = "";
    public string NoTranscript { get; init; } = "";
    /// <summary>The chapters / the comments have not answered yet: a tab keeps its count's room (no tab moves when the count lands).</summary>
    public bool ChaptersPending { get; init; }
    public bool CommentsPending { get; init; }
    /// <summary>Why the episode cannot be played ("Only a preview is available for this episode.", "This episode requires access through Spotify.";
    /// "" = it plays): the hero draws this quiet state, with the lock, in place of the play button.</summary>
    public string Blocked { get; init; } = "";

    public static PodcastEpisodeView Empty { get; } = new(PodcastLoad.Pending,
        new PodcastEpisodeVm("", "", "", 0, false, "", 0, "", "", 0f, PodcastRowState.Unplayed, false, false, false, false, 0, false, null),
        "", "", null, 0u, "", [], "", true, [], [], "", "", "", 0, [], PodcastLoad.Pending, "", "", 0, null, "", [], []);
}

/// <summary>The props of <see cref="ViewKeys.PodcastEpisodePage"/>.</summary>
public sealed record PodcastEpisodePageProps
{
    public required string RouteKey { get; init; }
    /// <summary>The page scroller's scroll key (the shell's per-tab scope composed with the route).</summary>
    public required string ScrollKey { get; init; }
    public required IReadSignal<PodcastEpisodeView> View { get; init; }
    /// <summary>The chapter the position is in while the episode is under way (-1: not started, played, or no chapters): the map's thumb, the list's
    /// current row. Changes only when the position crosses a chapter.</summary>
    public required IReadSignal<int> CurrentChapter { get; init; }
    /// <summary>The transcript line the position is in (index into <see cref="PodcastEpisodeView.Transcript"/>; -1 none). Changes only on a new line.</summary>
    public required IReadSignal<int> CurrentLine { get; init; }
    /// <summary>The episode's state (Unplayed, InProgress, Played), live: the chapter rows and the map derive played and current from it and
    /// <see cref="CurrentChapter"/>, so starting or finishing an episode moves two leaves instead of rebuilding the lists.</summary>
    public IReadSignal<PodcastRowState>? State { get; init; }
    /// <summary>The map's clock: "12:10 / 37:00" while under way, the length otherwise.</summary>
    public required IReadSignal<string> MapClock { get; init; }
    /// <summary>"21 min left" in the episode (empty unless under way).</summary>
    public required IReadSignal<string> Left { get; init; }
    /// <summary>" · 2 min left" in the current chapter (empty unless under way).</summary>
    public required IReadSignal<string> ChapterLeft { get; init; }
    public required IReadSignal<PodcastEpisodeTab> Tab { get; init; }
    public required Action<PodcastEpisodeTab> SetTab { get; init; }
    /// <summary>The playback position of THIS episode in ms (its resume point while it is not on the deck): the map, the chapters and the transcript bind it.</summary>
    public required IReadSignal<int> PositionMs { get; init; }
    public required IReadSignal<bool> Playing { get; init; }
    /// <summary>Whether the transcript keeps the current line in view; a scroll turns it off, "Back to current line" back on.</summary>
    public required IReadSignal<bool> Follow { get; init; }
    public required Action<bool> SetFollow { get; init; }
    public required Func<Signal<string>> Find { get; init; }
    public required Action Play { get; init; }
    public required Action<int> SeekTo { get; init; }
    public required Action ToggleSaved { get; init; }
    public required Action ToggleCompleted { get; init; }
    public required Action OpenShow { get; init; }
    public required Action<string> Open { get; init; }
    public required Action<string> PlayEpisode { get; init; }
    public required Action<string> PlayNext { get; init; }
    public required Action<string> OpenUri { get; init; }
    public required Func<ContextMenuModel?> Menu { get; init; }
    public required Action? Share { get; init; }
    /// <summary>The comments section, mounted by the host (null: none). The view places it.</summary>
    public required Func<FluentGpu.Dsl.Element>? Comments { get; init; }
    /// <summary>The episode on the deck and playing (any episode; the rows' Pause), else null.</summary>
    public required IReadSignal<string?> OnDeck { get; init; }
    /// <summary>Save or unsave another episode (a row's glyph) and that row's menu.</summary>
    public required Action<string> ToggleSavedEpisode { get; init; }
    public required Func<string, ContextMenuModel?> RowMenu { get; init; }
    /// <summary>A "More like this" card's menu and its play (the card's show, by uri).</summary>
    public required Func<string, ContextMenuModel?> CardMenu { get; init; }
    public required Action<string> PlayCard { get; init; }
    /// <summary>A row's drag payload ("Next in this show", "Up next in this show"), as <see cref="PodcastShowPageProps.RowDrag"/>.</summary>
    public Func<string, object?>? RowDrag { get; init; }
    /// <summary>Asks again for an episode that did not come. Null: the failed state offers no way to.</summary>
    public Action? Retry { get; init; }
}

/// <summary>One chapter of a book's contents. <see cref="Name"/> is "Chapter N" when the publisher's title is empty or generic ("Track 5", "01");
/// <see cref="Matter"/> marks front and back matter (credits, introduction, epilogue, acknowledgements), set quieter. <see cref="StartsAt"/> is where the
/// chapter starts in the book (the contents page's "page number"); <see cref="Done"/> the chapter is finished (at rest).</summary>
public sealed record AudiobookChapterVm(int Index, string Number, string Name, bool Matter, int StartMs, int LengthMs, string StartsAt, string Length,
    bool Done, string Label)
{
    readonly string _numbered = "";
    /// <summary>The name with the chapter's number before it ("9. A Frozen Survey"), for a list that keeps no column of numbers. <see cref="Name"/> as it is
    /// where that says a number itself ("Chapter 9", "9: A Frozen Survey") and for matter, which nobody counts.</summary>
    public string NumberedName { get => _numbered.Length > 0 ? _numbered : Name; init => _numbered = value; }
    /// <summary>False: the chapter cannot be played (a book this account has no access to): its play button is off.</summary>
    public bool Playable { get; init; } = true;
    /// <summary>How far into the chapter the listener got (0..1) and what is left of it ("18 min left"), at rest; 0 and "" while it is not started and once
    /// it is finished. The current chapter's are live: <see cref="AudiobookPlace.CurrentFill"/>, <see cref="AudiobookPlace.CurrentLeft"/>.</summary>
    public float Heard { get; init; }
    public string Left { get; init; } = "";
    /// <summary>The listener has been in the chapter, but its length is not known yet, so nobody can say how far: <see cref="Done"/>, <see cref="Heard"/> and
    /// <see cref="Left"/> say nothing until it is.</summary>
    public bool Reached { get; init; }
}

/// <summary>A credited person (an author, a narrator). <see cref="Uri"/> empty: no page to open (the name is drawn, not linked).</summary>
public sealed record AudiobookPersonVm(string Name, string Uri);

/// <summary>Where the listener is in the book, LIVE (it follows the playing chapter's clock). <see cref="Current"/> is the chapter the primary continues
/// (-1 when the book is not started or finished); <see cref="CurrentFill"/> how far into it (0..1); <see cref="Fraction"/> the whole book (0..1).
/// Texts: <see cref="BookLeft"/> "48% · 9 hr 2 min left", <see cref="BookLeftLong"/> the same "… left in the book", <see cref="InLeft"/>
/// "3 hr 35 min in · 9 hr left", <see cref="CurrentLeft"/> "12 min left" (the current chapter's own).</summary>
public readonly record struct AudiobookPlace(int PositionMs, float Fraction, int Current, float CurrentFill, string BookLeft, string BookLeftLong,
    string InLeft, string CurrentLeft)
{
    /// <summary>No place: the book is not started, or none of its chapters is here yet. Never `default`, whose texts are null and whose chapter is the first.</summary>
    public static AudiobookPlace None { get; } = new(0, 0f, -1, 0f, "", "", "", "");
    /// <summary>The whole book's percentage alone ("48%": Zune's big number) and the time left alone ("9 hr 2 min left").</summary>
    public string Percent { get; init; } = "";
    public string Left { get; init; } = "";
}

/// <summary>The audiobook page's snapshot. Credits are separate lists (authors, narrators) and the facts are labelled rows; a row the data cannot fill is
/// left off. <see cref="Included"/> false = the book is for sale: <see cref="Price"/> / <see cref="ListPrice"/> and <see cref="BuyLabel"/> replace the
/// Premium line. All three are empty for a book that is neither in the plan nor for sale: nothing stands there. The hero's label:
/// <see cref="UpTitle"/> (semibold, "Chapter 9 of 19 · " in the secondary ink when in progress) + <see cref="UpName"/> (empty while that chapter's title is
/// still to come, or when it has none), <see cref="UpSub"/> under it (the place binds over it while in progress). <see cref="NamesMissing"/>: the publisher
/// sent no chapter titles, said once none is still to come.</summary>
public sealed record AudiobookView(
    PodcastLoad Load, string Uri, string Title, string Subtitle, string? ArtUrl, uint Tone,
    string Kind, ImmutableArray<string> Genres, bool Included, string IncludedTag,
    ImmutableArray<AudiobookPersonVm> Authors, ImmutableArray<AudiobookPersonVm> Narrators, string ByLabel, string NarratedByLabel,
    string Rating, string RatingCount, ImmutableArray<string> Meta,
    AudiobookState State, string PrimaryLabel, bool PrimaryAccent, string UpTitle, string UpName, string UpSub, string BarTitle,
    string? SampleId, string SampleButton, string SampleTitle, string SampleSub,
    bool InLibrary, string LibraryLabel,
    string PremiumLine, string CheckHoursLabel, string TopUpLabel, string Price, string ListPrice, string BuyLabel,
    ImmutableArray<AudiobookChapterVm> Chapters, bool NamesMissing, string ContentsTitle, string ContentsSub, string StartsAtLabel,
    string LineTitle, string LineSub, string LineRight,
    string AboutTitle, ImmutableArray<PodcastFact> Facts,
    string RatingsLine, string RateLabel, string FinishedTitle, string FinishedSub,
    ImmutableArray<PodcastCardVm> Similar, string SimilarTitle, string SeeAllLabel)
{
    public static AudiobookView Empty { get; } = new(PodcastLoad.Pending, "", "", "", null, 0u, "", [], true, "", [], [], "", "", "", "", [],
        AudiobookState.NotStarted, "", true, "", "", "", "", null, "", "", "", false, "", "", "", "", "", "", "",
        [], false, "", "", "", "", "", "", "", [], "", "", "", "", [], "", "");

    /// <summary>The chapter the primary continues (in progress), else -1.</summary>
    public int Current { get; init; } = -1;
    /// <summary>The chapter the primary would play can be played. A book the account does not have yet has no such chapter: it can only be bought.</summary>
    public bool CanPlay => Math.Max(0, Current) is var at && at < Chapters.Length && Chapters[at].Playable;
    /// <summary>The chapters are still on their way (the book's membership has not answered whole; a book pages itself to the end). The page does
    /// not wait for them: a theme holds their place with the rows of <see cref="HeldChapters"/> as a placeholder, and the rows arrive in it.</summary>
    public bool ChaptersPending { get; init; }
    /// <summary>How many chapters the book has, as the wire states it before the chapters themselves arrive (0 = not said yet).</summary>
    public int ChapterCount { get; init; }
    /// <summary>The chapters are on their way and nothing has said how many: what stands under the contents has no place of its own yet. A theme
    /// holds it back (a placeholder) and draws it when the count is known, where it will stay: content a listener can read never moves.</summary>
    public bool ChaptersUnsized => ChaptersPending && ChapterCount == 0;
    /// <summary>Every chapter is here and no length is still to come: the line can be drawn to length (before that it would be re-cut as the lengths land).
    /// It leaves out a chapter that has none (<see cref="AudiobookChapterVm.LengthMs"/> 0): Spotify answered without one, or left the chapter out.</summary>
    public bool LineKnown { get; init; }
    /// <summary>The line will not come by itself: lengths are missing and none is on its way (Spotify refused them, its servers failed, or it has none at all).
    /// A theme leaves the line's place empty then and stops saying that it loads. False while <see cref="LineKnown"/>.</summary>
    public bool LineStopped { get; init; }

    /// <summary>How many placeholder rows stand for the chapters while nothing has said how many (the loading page's own count).</summary>
    public const int HeldRows = 12;

    /// <summary>The rows a theme derives the chapters' placeholder from while <see cref="ChaptersPending"/>: <see cref="ChapterCount"/> of them, or
    /// <see cref="HeldRows"/> while the count is not known. Their words are never shown.</summary>
    public ImmutableArray<AudiobookChapterVm> HeldChapters() => Held(ChapterCount > 0 ? ChapterCount : HeldRows);

    static ImmutableArray<AudiobookChapterVm> Held(int count)
        => [.. Enumerable.Range(0, count).Select(static i => new AudiobookChapterVm(i, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Chapter title", false, i * 1_800_000, 1_800_000, "0:00:00", "30 min", false, ""))];

    /// <summary>The route key the kind word ("Audiobook") opens (the Browse category of audiobooks), or null when Wavee routes none: the word is then
    /// drawn, not linked.</summary>
    public string? KindRoute { get; init; }

    /// <summary>About this book as the provider's HTML (paragraphs, bold, links), or plain text; rendered by the house rich-text renderer.</summary>
    public string AboutHtml { get; init; } = "";

    /// <summary>The day the listener finished the book, alone ("12 Nov"; "" = not finished, or the day is not known).</summary>
    public string FinishedOn { get; init; } = "";

    /// <summary>The listener's own rating, 0..5 (0 = not rated), and whether the account may rate this book.</summary>
    public int MyRating { get; init; }
    public bool CanRate { get; init; }

    /// <summary>A representative book the loading state is derived from (its words are never shown: the skeleton fills them).</summary>
    public static AudiobookView Placeholder { get; } = Empty with
    {
        Title = "Placeholder title", Subtitle = "A placeholder subtitle of a typical length", Kind = "Audiobook", Genres = ["Genre", "Genre"],
        Authors = [new("Author name", "")], Narrators = [new("Narrator name", "")], ByLabel = "By", NarratedByLabel = "Narrated by",
        Rating = "4.5", RatingCount = "(1,000)", Meta = ["8 hr 30 min", "19 chapters", "2024"], PrimaryLabel = "Start listening",
        UpTitle = "8 hr 30 min", UpSub = "19 chapters", LibraryLabel = "Add to Your Library", PremiumLine = "Included in Premium, 12 h a month",
        CheckHoursLabel = "Check hours left", TopUpLabel = "Top up hours", ContentsTitle = "Contents", ContentsSub = "19 chapters, 8 hr 30 min",
        StartsAtLabel = "starts at", LineTitle = "The whole book", LineSub = "select one to start there", LineRight = "8 hr 30 min",
        AboutTitle = "About this book", AboutHtml = "A placeholder paragraph about the book, long enough to wrap over three or four lines in the card beside the contents page.",
        Facts = [new("Author", "Author name"), new("Narrator", "Narrator name"), new("Released", "1 January 2024"), new("Length", "8 hr 30 min")],
        Chapters = Held(HeldRows), LineKnown = true,
    };
}

/// <summary>The props of <see cref="ViewKeys.AudiobookPage"/> and of <see cref="ViewKeys.LibraryBookChapters"/>.</summary>
public sealed record AudiobookPageProps
{
    public required string RouteKey { get; init; }
    public required IReadSignal<AudiobookView> View { get; init; }
    /// <summary>Where the listener is, live (the hero's bar and words, the line's thumb, the current row's time left).</summary>
    public required IReadSignal<AudiobookPlace> Place { get; init; }
    /// <summary>The book is on the deck and playing (the primary reads Pause).</summary>
    public required IReadSignal<bool> Playing { get; init; }
    /// <summary>Start, Continue or Listen again; pauses while the book plays.</summary>
    public required Action Play { get; init; }
    public required Action PlaySample { get; init; }
    /// <summary>Play chapter i (a contents row, a segment of the line) from where it stopped, or from its start when finished.</summary>
    public required Action<int> PlayChapter { get; init; }
    public required Action ToggleLibrary { get; init; }
    /// <summary>The speed button's word ("1×", "1.2×"), live.</summary>
    public required IReadSignal<string> SpeedLabel { get; init; }
    /// <summary>The speed menu's items (0.8×, 1×, 1.2×, 1.5×, 2×; the current one checked), built when it opens.</summary>
    public required Func<ImmutableArray<PodcastMenuItem>> SpeedMenu { get; init; }
    /// <summary>The sleep timer's word ("Sleep timer", "Sleep · 14 min", "Sleep · end of chapter"), live.</summary>
    public required IReadSignal<string> SleepLabel { get; init; }
    public required IReadSignal<bool> SleepOn { get; init; }
    /// <summary>The sleep timer's items (15, 30, 45, 60 min, end of chapter, off), built when it opens.</summary>
    public required Func<ImmutableArray<PodcastMenuItem>> SleepMenu { get; init; }
    /// <summary>Open the hours page / the top-up / the purchase in the browser.</summary>
    public required Action CheckHours { get; init; }
    public required Action TopUp { get; init; }
    public required Action? Buy { get; init; }
    public required Action? Download { get; init; }
    /// <summary>Open a uri (an author, a similar book).</summary>
    public required Action<string> OpenUri { get; init; }
    public required Func<ContextMenuModel?> Menu { get; init; }
    public required Action? Share { get; init; }
    /// <summary>Navigate to an in-app route key (the kind word's hub, a link inside About).</summary>
    public required Action<string> OpenRoute { get; init; }
    /// <summary>A similar book's context menu (the container menu of a show) and its play verb, for the house cards.</summary>
    public required Func<string, ContextMenuModel?> SimilarMenu { get; init; }
    public required Action<string> PlaySimilar { get; init; }
    /// <summary>Rate the book 1..5 stars (null: this session cannot write a rating); <see cref="RateState"/> says whether the stars take a pick now.</summary>
    public required Action<int>? Rate { get; init; }
    /// <summary>The rate control's state (the listener's own stars at rest, busy, failed, why it is off), live.</summary>
    public required IReadSignal<PodcastRateVm> RateState { get; init; }
    /// <summary>A genre of <see cref="AudiobookView.Genres"/>, by its words: Search for it. Null: the genres are plain text.</summary>
    public Action<string>? OpenGenre { get; init; }
    /// <summary>The hero cover's drag source (ONE per page, made by the host: the book as the house's show payload, as
    /// <see cref="PodcastShowPageProps.CoverDrag"/>). Null: the cover carries no drag.</summary>
    public DragSource? CoverDrag { get; init; }
    /// <summary>The chapter on the deck and playing, by its index, live (-1 = none): the row that shows Pause, also in a finished book that is listened to
    /// again (<see cref="Place"/> names no chapter there). Null: only <see cref="Playing"/> is known.</summary>
    public IReadSignal<int>? PlayingChapter { get; init; }
    /// <summary>A chapter's own menu, by its index: play next, play after, mark as played, share. Null: the rows have none.</summary>
    public Func<int, ContextMenuModel?>? ChapterMenu { get; init; }
    /// <summary>The book's menu where the page's other controls are not drawn (the library's column): <see cref="Menu"/>'s rows, and the speed, the sleep
    /// timer, the sample, the library, the hours or the purchase as rows of it. Null: none.</summary>
    public Func<ContextMenuModel?>? ColumnMenu { get; init; }
    /// <summary>Asks again for a book whose facts or chapters did not come. Null: the failed state offers no way to.</summary>
    public Action? Retry { get; init; }
}
