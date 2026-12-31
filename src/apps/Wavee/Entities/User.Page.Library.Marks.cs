// ── Entities/User.Page.Library.Marks.cs ────────────────────────────────────────────────────────────
// What the library's list says of a show or a book before anyone opens it: a followed podcast with a new episode (a dot), and how far a book is ("43%", "Finished"). A structure that
// draws them says so (`LibraryTierPolicy.NewEpisodeMarks`, `BookProgressMarks`); for one that does not (Classic) nothing here asks for anything.
//
// The login reads the last six months of listening in one call: the place in each episode and when it was played, but not whose episode it is, its date or its length. The rest is asked
// for while the list is on screen: what the disk kept at once, and of the server one thing at a time, when the app asks it for nothing else (`Fetch.WhenQuiet`), so that a page which is
// still loading goes first.
//
//   a podcast's newest date          one request for all of them (`ShowFields.Latest`), again when the list comes back after more than an hour
//   the played episodes' own facts   one request per 300, `MostPlayed` at most, once: the disk keeps them
//   a started book's chapters        one request for each book's list, and one per 300 chapters of all of them for the lengths, once: the disk keeps both. It is read for every
//                                    book, so one that was heard here longer ago than the login's six months still says how far it is
//
// A mark says nothing rather than something it cannot know: no dot for a show nobody played in that time, no percentage while a book's list or one of its lengths is on its way.

using System.Runtime.InteropServices;
using FluentGpu.Signals;

namespace Wavee;

/// <summary>How far a book is, as the library's list says it: finished, or the percentage of one that was started, 99 at most while there is something left. The default says nothing: nobody
/// started it, or it is not known.</summary>
internal readonly record struct BookMark(bool Started, bool Finished, int Percent);

/// <summary>The marks of the library's list (the file header). The reads are reactive and allocate nothing at rest; the asks are the page's (<c>LibraryPage.DemandMarks</c>). UI thread.</summary>
internal static class LibraryMarks
{
    /// <summary>The played episodes looked up in one scope, the last played first, in whole requests: four.</summary>
    const int MostPlayed = 4 * Fetch.MaxUrisPerRequest;
    /// <summary>How long a podcast's newest date is good for (<see cref="ListStamps.NowMs"/>'s clock).</summary>
    const int LatestMs = 3_600_000;

    // ══ 1. THE LISTENING HISTORY, SHOW BY SHOW ═════════════════════════════════════════════════════════

    /// <summary>What the episodes at hand say of their show (unix seconds, 0 = nothing): its last play, the date of the newest one somebody started or finished, and of the newest one
    /// nobody did.</summary>
    struct Heard
    {
        public int PlayedAt, TouchedAt, UntouchedAt;
        /// <summary>Somebody heard some of one, or finished it (not its trailer: a book's sample is no chapter).</summary>
        public bool Started;
    }

    static Heard[] s_heard = [];
    static (uint Scope, uint Episodes) s_heardAt;

    /// <summary>One pass over the episodes for each publication that touched them, however many rows read it.</summary>
    static ref readonly Heard HeardOf(int show)
    {
        var at = (Entities.ScopeEpoch.Value, Entities.Current.Episodes.Changed.Value);
        if (at != s_heardAt || show >= s_heard.Length)
        {
            ReadHistory(Entities.Current);
            s_heardAt = at;
        }
        return ref s_heard[show];
    }

    static void ReadHistory(Scope scope)
    {
        int shows = scope.Shows.Count;
        if (s_heard.Length < shows) s_heard = new Heard[Math.Max(shows, 2 * s_heard.Length)];
        else Array.Clear(s_heard);
        var t = scope.Episodes;
        for (int slot = Table.None + 1; slot < t.Count; slot++)
        {
            if (!t.Knows(slot, (uint)(EpisodeFields.Show | EpisodeFields.Published))) continue;
            int show = t.Show[slot];
            if (show <= Table.None || show >= shows) continue;
            var e = new Episode(slot);
            ref var h = ref s_heard[show];
            if (e.Knows(EpisodeFields.Progress)) h.PlayedAt = Math.Max(h.PlayedAt, e.PlayedAt);
            bool trailer = e.Kind == EpisodeKind.Trailer;
            if (Touched(e)) h.TouchedAt = Math.Max(h.TouchedAt, e.PublishedAt);
            else if (!trailer) h.UntouchedAt = Math.Max(h.UntouchedAt, e.PublishedAt);
            h.Started |= !trailer && (e.Completed || e.Knows(EpisodeFields.Progress) && e.ProgressMs > 0);
        }
    }

    /// <summary>Somebody started the episode, past the hundredth that counts as nothing, or finished it.</summary>
    static bool Touched(Episode e)
        => Episode.Rules.HasRule(Episode.Rules.PctOf(e)) || e.DurationMs <= 0 && e.Knows(EpisodeFields.Progress) && e.ProgressMs > 0;

    static bool IsBook(int show) => LibraryAudiobookFilter.IsAudiobookRow(new Show(show).Flags);

    // ══ 2. THE MARKS ════════════════════════════════════════════════════════════════════════════

    /// <summary>The followed podcast has a new episode: it came out after the show's last play and nobody has touched it (<see cref="ShowLedger.HasNew"/>). Never a book. Reactive.</summary>
    public static bool HasNew(int show)
    {
        var shows = Entities.Current.Shows;
        if (show <= Table.None || show >= shows.Count) return false;
        ref readonly var h = ref HeardOf(show);
        _ = shows.Changed.Value;
        var s = new Show(show);
        return !IsBook(show) && ShowLedger.HasNew(h.PlayedAt, h.UntouchedAt, h.TouchedAt, s.Knows(ShowFields.Latest) ? s.LatestAt : 0);
    }

    /// <summary>How far a book is, by the count of its own page: the minutes heard over the minutes of its chapters, the chapter on the deck by the player's clock. Reactive.</summary>
    public static BookMark BookOf(int book)
    {
        var scope = Entities.Current;
        if (book <= Table.None || book >= scope.Shows.Count) return default;
        var b = ChaptersOf(scope, book);
        if (b.Finished) return new BookMark(true, true, 100);
        if (b.TotalMs <= 0) return default;
        bool started = b.Started;
        long heard = b.HeardMs;
        var deck = Playback.CurrentId.Value;
        if (!deck.IsEmpty && scope.Episodes.TryGetSlot(deck, out int slot) && scope.Episodes.Show[slot] == book && IsChapter(slot, b.Sample))
        {
            var chapter = new Episode(slot);
            var place = PodcastPages.ChapterPlaceOf(chapter, b.AnswerOf(deck));
            var live = Episode.PlaybackProgressOf(chapter);
            heard += (live.Completed ? place.DurationMs : Math.Clamp(live.PositionMs, 0, place.DurationMs)) - HeardIn(place);
            started = true;
        }
        return started ? new BookMark(true, false, Math.Clamp((int)MathF.Round(heard / (float)b.TotalMs * 100f), 0, 99)) : default;
    }

    /// <summary>A book's chapters added up, kept until something they were read from changes.</summary>
    sealed class Book
    {
        public (uint Scope, uint Episodes, uint Shows, uint Lists, int Answers) At;
        public EntityId Id;
        public string Uri = "";
        /// <summary>The sample's slot, which the list carries and which is no chapter.</summary>
        public int Sample;
        /// <summary>0 while the list or a length is on its way: a share of half the lengths would be wrong, and would jump.</summary>
        public long TotalMs;
        public long HeardMs;
        public bool Started, Finished;

        Spotify.Books.BookChapters? _answer;
        readonly Dictionary<EntityId, Spotify.Books.ChapterState> _places = [];

        /// <summary>The book's own GraphQL answer (its page asks for it): the places it knows, by chapter.</summary>
        public void Answer(Spotify.Books.BookChapters? answer)
        {
            if (ReferenceEquals(answer, _answer)) return;
            _answer = answer;
            _places.Clear();
            if (answer is not { Ok: true }) return;
            foreach (var c in answer.Items)
                if (EntityId.TryParseGid(c.Uri, out var id)) _places[id] = c;
        }

        public Spotify.Books.ChapterState? AnswerOf(EntityId chapter) => _places.GetValueOrDefault(chapter);
    }

    static readonly Dictionary<int, Book> s_books = [];

    static Book ChaptersOf(Scope scope, int slot)
    {
        var lists = scope.Edges.ShowEpisodes;
        var at = (Entities.ScopeEpoch.Value, scope.Episodes.Changed.Value, scope.Shows.Changed.Value, lists.Changed.Value, Spotify.Books.Changed.Value);
        ref Book? b = ref CollectionsMarshal.GetValueRefOrAddDefault(s_books, slot, out bool read);
        if (read && b!.At == at) return b;
        b ??= new Book();
        b.At = at;
        b.TotalMs = b.HeardMs = 0;
        b.Started = b.Finished = false;
        var show = new Show(slot);
        if (!IsBook(slot) || lists.State(slot) != EdgeState.Complete) return b;
        if (b.Id != show.Id) (b.Id, b.Uri) = (show.Id, show.Id.Text);
        b.Answer(Spotify.Books.ChaptersOf(b.Uri));
        b.Sample = scope.Episodes.TryGetSlot(PodcastPages.SampleUriOf(show).AsSpan(), out int sample) ? sample : Table.None;

        int chapters = 0, played = 0;
        long total = 0;
        bool whole = true;
        foreach (int member in lists.Targets(slot))
        {
            if (!IsChapter(member, b.Sample)) continue;
            var e = new Episode(member);
            var place = PodcastPages.ChapterPlaceOf(e, b.AnswerOf(e.Id));
            chapters++;
            if (place.State == PlayState.Played) played++;
            b.Started |= place.State != PlayState.Unplayed || place.ProgressMs > 0;
            total += place.DurationMs;
            b.HeardMs += HeardIn(place);
            if (place.DurationMs <= 0 && scope.Episodes.StateOf(member, (uint)EpisodeFields.Duration) is GroupState.Unasked or GroupState.Inflight) whole = false;
        }
        b.Finished = chapters > 0 && played == chapters;
        if (whole) b.TotalMs = total;
        return b;
    }

    static bool IsChapter(int episode, int sample) => new Episode(episode) is { IsValid: true } e && episode != sample && e.Kind != EpisodeKind.Trailer;

    static int HeardIn(in PodcastPages.ChapterPlace c) => Math.Clamp(c.ProgressMs, 0, c.DurationMs);

    // ══ 3. THE ASKS ═════════════════════════════════════════════════════════════════════════════

    static readonly List<int> s_ask = [], s_placed = [];
    static uint s_askedIn = uint.MaxValue;
    static int s_playedRead, s_latestAt;
    static bool s_latestOld, s_arrived, s_free;
    /// <summary>The episodes the disk was asked for.</summary>
    static readonly HashSet<int> s_read = [];
    /// <summary>What had failed when the list came on screen and nobody has asked for again since: a show's date, a book's list, an episode's facts.</summary>
    static readonly HashSet<(Publishable Of, int Slot)> s_again = [];
    /// <summary>The app asks for nothing else, so the marks may ask for one more thing.</summary>
    static readonly Signal<int> s_turn = new(0);
    static readonly Action s_give = static () => { s_free = true; s_turn.Value++; };

    /// <summary>The list came on screen: newest dates older than an hour are asked for again, and so is, once, what has failed by now (as on every page, the next visit tries again; what
    /// fails from here on waits for the one after).</summary>
    public static void Arrive()
    {
        Fetch.PageArrives();
        s_arrived = true;
        s_free = false;
        s_latestOld |= s_latestAt != 0 && unchecked(ListStamps.NowMs() - s_latestAt) > LatestMs;
    }

    /// <summary>A list that marks the podcasts with a new episode is on screen. Call it from an effect: it reads what it waits for, and asks for nothing twice.</summary>
    /// <param name="saved">The saved shows, books among them.</param>
    public static void DemandNew(ReadOnlySpan<int> saved)
    {
        var scope = Asking(saved);
        ReadPlayed(scope);
        ReadShows(scope, saved);
        bool free = TakeTurn();
        if (AskDates(scope, saved, free) || AskPlayed(scope, free)) Fetch.WhenQuiet(s_give);
    }

    /// <summary>A list that says how far the books are is on screen (<see cref="DemandNew"/>'s twin).</summary>
    /// <inheritdoc cref="DemandNew"/>
    public static void DemandProgress(ReadOnlySpan<int> saved)
    {
        var scope = Asking(saved);
        ReadPlayed(scope);
        ReadBooks(scope, saved);
        bool free = TakeTurn();
        if (AskPlayed(scope, free) || AskList(scope, saved, free) || AskChapters(scope, saved, free)) Fetch.WhenQuiet(s_give);
    }

    static Scope Asking(ReadOnlySpan<int> saved)
    {
        uint epoch = Entities.ScopeEpoch.Value;
        var scope = Entities.Current;
        _ = scope.Shows.Changed.Value;
        _ = scope.Episodes.Changed.Value;
        _ = scope.Edges.ShowEpisodes.Changed.Value;
        if (epoch != s_askedIn)
        {
            (s_askedIn, s_playedRead, s_latestAt, s_latestOld) = (epoch, 0, 0, false);
            s_read.Clear();
        }
        if (!s_arrived) return scope;
        s_arrived = false;
        s_again.Clear();
        foreach (int show in saved)
        {
            if (Failed(scope.Shows, show, (uint)ShowFields.Latest)) s_again.Add((scope.Shows, show));
            if (scope.Edges.ShowEpisodes.IsFailed(show)) s_again.Add((scope.Edges.ShowEpisodes, show));
        }
        for (int slot = Table.None + 1; slot < scope.Episodes.Count; slot++)
        {
            if (!Failed(scope.Episodes, slot, (uint)EpisodeFields.Identity)) continue;
            s_again.Add((scope.Episodes, slot));
            s_read.Add(slot);                                      // whoever asked for it offered it to the disk first
        }
        return scope;
    }

    static bool Failed(Table t, int slot, uint groups) => t.StateOf(slot, groups) == GroupState.Failed || t.IsStale(slot, groups);   // stale: asked again, and the old answer still stands

    static bool Wants(Table t, int slot, uint groups) => t.StateOf(slot, groups) == GroupState.Unasked || Failed(t, slot, groups) && s_again.Contains((t, slot));

    // ── what the disk kept, at once ──────────────────────────────────────────────────────────────────

    /// <summary>The episodes somebody played or finished and of which nothing else is known: whose they are, their dates, their lengths. Once the whole history is in: the finished set can
    /// be years long, and must not take the room of what was played lately.</summary>
    static void ReadPlayed(Scope scope)
    {
        var t = scope.Episodes;
        int room = MostPlayed - s_playedRead;
        if (!Spotify.Telemetry.ProgressSettled.Value || room <= 0) return;
        s_ask.Clear();
        for (int slot = Table.None + 1; slot < t.Count; slot++)
            if (WhenTouched(t, slot) > 0 && t.StateOf(slot, (uint)EpisodeFields.Identity) == GroupState.Unasked && !s_read.Contains(slot)) s_ask.Add(slot);
        if (s_ask.Count == 0) return;
        KeepLatest(t, room);
        s_playedRead += (s_ask.Count + Fetch.MaxUrisPerRequest - 1) / Fetch.MaxUrisPerRequest * Fetch.MaxUrisPerRequest;   // a few are a request too
        foreach (int slot in s_ask) s_read.Add(slot);
        Fetch.ReadKept(scope, t, CollectionsMarshal.AsSpan(s_ask), (uint)EpisodeFields.Identity);
    }

    /// <summary>The shows of which only what the list draws is known: it came with the list, and their own rows were not read. An ask for something the disk does not keep reads them first,
    /// and those that were read meanwhile (an episode names its show) would leave without them: two requests for the dates.</summary>
    static void ReadShows(Scope scope, ReadOnlySpan<int> saved)
    {
        var shows = scope.Shows;
        s_ask.Clear();
        foreach (int show in saved)
            if (shows.FetchedAt[show] == 0 && shows.Inflight[show] == 0 && shows.Knows(show, (uint)ShowFields.Identity)) s_ask.Add(show);
        Fetch.ReadKept(scope, shows, CollectionsMarshal.AsSpan(s_ask), uint.MaxValue);
    }

    /// <summary>The books' chapter lists, and the chapters those name. Of a book nobody is known to have started too: the places in its chapters are on the disk or nowhere.</summary>
    static void ReadBooks(Scope scope, ReadOnlySpan<int> saved)
    {
        const EpisodeFields facts = EpisodeFields.Identity | EpisodeFields.Progress;
        var (t, lists) = (scope.Episodes, scope.Edges.ShowEpisodes);
        s_ask.Clear();
        s_placed.Clear();
        foreach (int book in saved)
        {
            if (!IsBook(book)) continue;
            if (lists.State(book) == EdgeState.Unknown && !lists.WasDiskAsked(book)) Fetch.ReadKeptEpisodes(scope, book);
            foreach (int chapter in lists.Targets(book))
                if (t.StateOf(chapter, (uint)facts) == GroupState.Unasked && s_read.Add(chapter))
                    (t.Knows(chapter, (uint)EpisodeFields.Progress) ? s_placed : s_ask).Add(chapter);
        }
        Fetch.ReadKept(scope, t, CollectionsMarshal.AsSpan(s_ask), (uint)facts);
        Fetch.ReadKept(scope, t, CollectionsMarshal.AsSpan(s_placed), (uint)EpisodeFields.Identity);   // their place is this session's: the disk's may be older
    }

    // ── what only the server has, one thing at a time ────────────────────────────────────────────────
    // Each says whether something is wanted, and asks for it when it is the marks' turn.

    static bool TakeTurn()
    {
        _ = s_turn.Value;
        bool free = s_free && Fetch.IsQuiet;
        s_free = false;
        return free;
    }

    /// <summary>The newest date of every podcast. Which of the shows are books is known with their own facts: one request, once every one of them has answered.</summary>
    static bool AskDates(Scope scope, ReadOnlySpan<int> saved, bool free)
    {
        var shows = scope.Shows;
        s_ask.Clear();
        foreach (int show in saved)
        {
            var facts = shows.StateOf(show, (uint)ShowFields.Identity);
            if (facts is GroupState.Unasked or GroupState.Inflight) return false;
            if (facts == GroupState.Known && !IsBook(show) && (s_latestOld || Wants(shows, show, (uint)ShowFields.Latest))) s_ask.Add(show);
        }
        if (s_ask.Count == 0 || !free) return s_ask.Count > 0;
        if (s_latestOld || s_latestAt == 0) s_latestAt = ListStamps.NowMs();
        Ask(shows, (uint)ShowFields.Latest, renew: s_latestOld);
        s_latestOld = false;
        return true;
    }

    /// <summary>What the disk did not have of the played episodes (<see cref="ReadPlayed"/>).</summary>
    static bool AskPlayed(Scope scope, bool free)
    {
        var t = scope.Episodes;
        s_ask.Clear();
        foreach (int slot in s_read)
            if (WhenTouched(t, slot) > 0 && Wants(t, slot, (uint)EpisodeFields.Identity)) s_ask.Add(slot);
        if (s_ask.Count == 0 || !free) return s_ask.Count > 0;
        KeepLatest(t, Fetch.MaxUrisPerRequest);
        Ask(t, (uint)EpisodeFields.Identity);
        return true;
    }

    /// <summary>The chapter list of one book somebody started, or the next page of a long one. A book's chapters do not change: a list the disk kept is the answer (its own page checks it,
    /// <see cref="PodcastPages.Open(Show, bool)"/>).</summary>
    static bool AskList(Scope scope, ReadOnlySpan<int> saved, bool free)
    {
        var lists = scope.Edges.ShowEpisodes;
        foreach (int book in saved)
        {
            if (!IsBook(book) || lists.State(book) == EdgeState.Complete) continue;
            int from = lists.Count(book);
            if (lists.WasAsked(book, from)) { s_again.Remove((lists, book)); continue; }
            if (lists.IsFailed(book) && !s_again.Contains((lists, book)) || !IsStarted(scope, book)) continue;
            if (!free) return true;
            s_again.Remove((lists, book));
            if (from == 0) Entities.RefreshEdge(FetchEdge.ShowEpisodes, book, FetchPriority.Idle);
            else Entities.EnsureEdge(FetchEdge.ShowEpisodes, book, from, FetchPriority.Idle);
            return true;
        }
        return false;
    }

    /// <summary>The lengths of the started books' chapters, once every list is in: the short books share a request.</summary>
    static bool AskChapters(Scope scope, ReadOnlySpan<int> saved, bool free)
    {
        var t = scope.Episodes;
        s_ask.Clear();
        foreach (int book in saved)
        {
            if (!IsBook(book) || !IsStarted(scope, book)) continue;
            foreach (int chapter in scope.Edges.ShowEpisodes.Targets(book))
                if (s_ask.Count < Fetch.MaxUrisPerRequest && Wants(t, chapter, (uint)EpisodeFields.Identity)) s_ask.Add(chapter);
        }
        if (s_ask.Count == 0 || !free) return s_ask.Count > 0;
        Ask(t, (uint)EpisodeFields.Identity);
        return true;
    }

    /// <summary>One request for the rows gathered: for the groups they do not have, or with <paramref name="renew"/> also for the ones they have, which stay until the answer.</summary>
    static void Ask(Table t, uint groups, bool renew = false)
    {
        var rows = CollectionsMarshal.AsSpan(s_ask);
        foreach (int slot in rows) s_again.Remove((t, slot));
        if (renew) Entities.Invalidate(t, rows, groups, FetchPriority.Idle);
        else Entities.Refresh(t, rows, groups, FetchPriority.Idle);
    }

    /// <summary>Somebody heard some of the book: the episodes at hand say so, or its own list does, for chapters of which nothing but a place is known.</summary>
    static bool IsStarted(Scope scope, int book) => HeardOf(book).Started || ChaptersOf(scope, book).Started;

    /// <summary>Of the episodes gathered, the ones touched last.</summary>
    static void KeepLatest(EpisodeTable t, int count)
    {
        if (s_ask.Count <= count) return;
        s_ask.Sort((a, b) => WhenTouched(t, b).CompareTo(WhenTouched(t, a)));
        s_ask.RemoveRange(count, s_ask.Count - count);
    }

    /// <summary>When the episode was last played or marked finished (unix seconds; 1 where nobody says when), 0 for one nobody touched.</summary>
    static int WhenTouched(EpisodeTable t, int slot)
    {
        int played = t.Knows(slot, (uint)EpisodeFields.Progress) && (t.PlayedAt[slot] > 0 || t.ProgressMs[slot] > 0) ? Math.Max(1, t.PlayedAt[slot]) : 0;
        int finished = t.Knows(slot, (uint)EpisodeFields.Completion) && t.ExplicitCompleted[slot] ? Math.Max(1, (int)(t.CompletionAtMs[slot] / 1000)) : 0;
        return Math.Max(played, finished);
    }
}

public readonly partial struct User
{
    sealed partial class LibraryPage
    {
        /// <summary>False while the page is parked behind another one, or the window is minimized.</summary>
        IReadSignal<bool>? _onScreen;
        bool _marksOn;

        /// <summary>The list's marks ask for what they are made of (<see cref="LibraryMarks"/>), only while a list that draws them is on screen. Auto-tracked: the relation, its rows' facts
        /// and the listening history each land on their own.</summary>
        void DemandMarks()
        {
            if (_onScreen is not { Value: true }) { _marksOn = false; return; }
            if (!DrawsMarks()) return;
            _ = Entities.ScopeEpoch.Value;
            var relation = Relation(_relation);
            _ = relation.Changed.Value;
            int me = Entities.Current.MeSlot;
            if (me <= Table.None) return;
            if (!_marksOn) { _marksOn = true; LibraryMarks.Arrive(); }
            if (IsAudiobooks) LibraryMarks.DemandProgress(relation.Targets(me));
            else LibraryMarks.DemandNew(relation.Targets(me));
        }

        /// <summary>The structure marks this kind's rows, and their list is what the page shows: no grid, and not Your Episodes in its place (beside it, where the structure pins it).</summary>
        bool DrawsMarks()
        {
            if (!IsShowEntity || IsGridView(View.Value)) return false;
            var tiers = ShellPolicy.Tracked.LibraryTiers;
            if (IsAudiobooks) return tiers.BookProgressMarks;
            return tiers.NewEpisodeMarks && (EpisodesFirst || PodcastsMode.Value == 0);
        }
    }
}
