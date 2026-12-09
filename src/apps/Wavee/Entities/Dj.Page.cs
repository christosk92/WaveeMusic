// ── Entities/Dj.Page.cs ──────────────────────────────────────────────────────────────────────────────────────────────────
// The AI DJ's own page (ViewKeys.DjPage): the DJ list's route draws it instead of a playlist page (Playlist.PageFor, and the playlist page
// itself once a cold row turns out to be the DJ). The DJ list has no rows of its own (the service lists none); the page is the station.
//
//   the host (DjScreen.View, a [CoreHost]) folds, on an edge (the deck, the queue, the narration, a set heard, a grading), never per frame:
//     the phase    Idle · Loading · Talking · Playing · Switching · Unavailable · Offline (DjProps.cs says what each is)
//     the station  the set playing (its label, the song now and its place, the rest of the set, the next set's label), the DJ's words
//                  as runs with the artists it names as links and the length they are paced over, the sets heard earlier today, the
//                  set's colours (Wavee's grading of its covers, else the DJ's own)
//   and hands the template the reads a frame needs: the output level (the engine polls it, allocation-free; the level tap is leased only
//   while the page is shown and the DJ plays here), the song's progress and time.
//
// Switching is the page's one big moment: it starts when "Let DJ pick" moved the deck (wherever it was pressed: Playback.Dj.JumpCount) and
// lasts SwitchMs, while the sweep crosses and the set's parts dissolve and resolve; the jump clip then talks.
//
// Role: UI (a core host: hooks, effects, verbs; no element of its own)

using System.Collections.Immutable;
using System.Globalization;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Contracts = Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class Platform
{
    public static partial class Keys
    {
        /// <summary>The DJ lists an answer has named, space-separated uris (DjScreen.Known): the DJ's route opens its page at once.</summary>
        public static readonly SettingKey<string> DjLists = new("dj.knownLists", "");
    }
}

/// <summary>The DJ's page (see the file header).</summary>
public static class DjScreen
{
    /// <summary>How long the page's switch lasts after a pick (the concept's sweep is 1.6 s; the parts resolve by 2.1 s).</summary>
    public const int SwitchMs = 2100;

    /// <summary>How long a start may stay unresolved before the page gives up waiting for it (the resolve's own budget is shorter): a
    /// start with no answer by then shows as failed (Unavailable, "Try again"), never as a silent return to Idle.</summary>
    const int StartBudgetMs = 15_000;

    /// <summary>A narration's words per second, when its clip's length is not known yet (a streamed clip): the DJ's measured pace.</summary>
    const float WordsPerSecond = 2.6f;

    /// <summary>How many song rows the DJ page asked the catalog to name (the inspector's `dj do=names` evidence).</summary>
    internal static int NamesAsked;

    /// <summary>`--inspect dj do=page phase=…`: the phase the page shows instead of its own ("" = its own). A developer's probe.</summary>
    internal static readonly Signal<string> InspectPhase = new("");

    /// <summary>Is <paramref name="subject"/> a DJ list? Decided at NAVIGATION, before any answer about the list lands, so the route's first
    /// frame is the DJ page and never a playlist page that swaps: the row's attributes when it holds them (<c>lexicon_set_type=your_dj</c>),
    /// else the lists an earlier answer named the DJ (<see cref="Known"/>, kept across runs), else the official client's own DJ list.</summary>
    public static bool Is(EntityUri subject)
    {
        if (!subject.IsValid || subject.Kind != EntityKind.Playlist) return false;
        if (Entities.Current is { } scope && scope.Playlists.TryGetSlot(subject.Text.AsSpan(), out int slot) && new Playlist(slot).IsDj) return true;
        return Known.Contains(subject.Text);
    }

    /// <summary>The DJ lists any answer has named (the row's attributes said so), remembered in the settings so that the next run, whose
    /// rows come back later than its first navigation, still opens the DJ's page at once; seeded with the list the official client knows as
    /// the DJ (it accepts that one by its uri too, plan-dj §1.1).</summary>
    public static class Known
    {
        const string Official = "spotify:playlist:37i9dQZF1EYkqdzj48dyYq";
        static HashSet<string>? s_lists;

        static HashSet<string> Lists()
        {
            if (s_lists is not null) return s_lists;
            s_lists = new HashSet<string>(StringComparer.Ordinal) { Official };
            foreach (string uri in Platform.Settings.Get(Platform.Keys.DjLists).Split(' ', StringSplitOptions.RemoveEmptyEntries)) s_lists.Add(uri);
            return s_lists;
        }

        /// <summary>Is <paramref name="uri"/> a list known to be the DJ?</summary>
        public static bool Contains(string uri) => Lists().Contains(uri);

        /// <summary>An answer spoke about <paramref name="uri"/>'s DJ attribute: remember it (or forget it) when that changes what is known.</summary>
        public static void Note(string uri, bool dj)
        {
            if (uri.Length == 0 || uri == Official) return;
            HashSet<string> lists = Lists();
            if (!(dj ? lists.Add(uri) : lists.Remove(uri))) return;
            var kept = new List<string>(lists.Count);
            foreach (string l in lists) if (l != Official) kept.Add(l);
            Platform.Settings.Set(Platform.Keys.DjLists, string.Join(' ', kept));
        }
    }

    /// <summary>The page of the DJ list <paramref name="list"/>.</summary>
    public static Element PageFor(EntityUri list, string routeKey)
        => Embed.Comp(new Props(list, routeKey), static () => new View()) with { Key = "dj-page:" + routeKey };

    sealed record Props(EntityUri List, string RouteKey);

    [CoreHost]
    sealed class View : Component, IDjPageHost
    {
        readonly Signal<DjPhase> _phase = new(DjPhase.Idle);
        readonly Signal<DjStation> _station = new(DjStation.Empty);
        readonly Signal<bool> _moving = new(true), _canPick = new(false), _switching = new(false), _budgetOver = new(false);
        /// <summary>How many times this page's Start was pressed (0: never): the start budget restarts on each press.</summary>
        readonly Signal<int> _starts = new(0);
        readonly Action _fold, _decide, _endSwitch, _endStart, _publishChrome, _noView;
        readonly Func<Action?> _lease;
        readonly Func<float> _levelRead, _progress;
        readonly Func<string> _time;
        readonly Func<int> _elapsed;
        readonly Func<bool> _saved;
        readonly Action _toggleSave, _pick, _start, _goLocal;
        readonly Func<FluentGpu.Controls.ContextMenuModel?> _menu;
        readonly FormatCache<long> _timeText = new();
        EntityUri _list;
        Playlist _playlist;
        IReadSignal<bool>? _active;
        Contracts.PageChromeSink _sink = Contracts.PageChromeSink.None;
        int _seenJumps = -1;
        // The last press of Start: the session answers counted at the press (only a later one is its answer), whether the DJ has played
        // here since (the start is over: a later context's play is no "getting ready"), and whether it failed (Decide's verdict).
        int _startAnswers;
        bool _startReached, _startFailed;
        // The songs the station names (now, up next), each with its name's loadable (kept per row, so its lines reveal in place when the
        // name lands), and the tracks whose names this fold found missing: asked for after it (a DJ row arrives as a uri only).
        readonly Dictionary<string, Loadable<bool>> _names = new(StringComparer.Ordinal);
        readonly HashSet<string> _namesSeen = new(StringComparer.Ordinal);
        readonly List<Track> _unnamed = new(8);
        float _level;
        long _levelAt;
        string _nowUri = "", _nowTitle = "";
        string _name = "", _pickLabel = "", _cardWords = "";
        ImmutableArray<ColorF> _colors = ImmutableArray<ColorF>.Empty;

        public View()
        {
            _fold = Fold;
            _decide = Decide;
            _endSwitch = () => _switching.Value = false;
            _endStart = () => _budgetOver.Value = true;
            _publishChrome = PublishChrome;
            _noView = static () => { };
            _lease = Lease;
            _levelRead = ReadLevel;
            _progress = ReadProgress;
            _time = ReadTime;
            _elapsed = () => Playback.ClipCurrent.Peek() ? Playback.PositionMs.Peek() : 0;
            _saved = ReadSaved;
            _toggleSave = () => { if (_nowUri.Length > 0 && Controls.Library is { } lib) lib.ToggleSaved(_nowUri, _nowTitle); };
            _pick = () => Playback.DjJump("dj.page");
            _start = StartDj;
            _goLocal = static () => Shell.GoTo(new Shell.Route(Shell.RouteKind.Local));
            _menu = MenuOf;
        }

        // ── IDjPageHost ──
        public IReadSignal<DjPhase> Phase => _phase;
        public IReadSignal<DjStation> Station => _station;
        public IReadSignal<bool> Moving => _moving;
        public Func<float> Level => _levelRead;
        public Func<float> Progress => _progress;
        public Func<string> Time => _time;
        public Func<int> CaptionElapsedMs => _elapsed;
        public Func<bool> Saved => _saved;
        public Action ToggleSave => _toggleSave;
        public IReadSignal<bool> CanPick => _canPick;
        public Action Pick => _pick;
        public Action Start => _start;
        public Action GoDownloads => _goLocal;
        public bool StartFailed => _startFailed;
        public string Name => _name;
        public string PickLabel => _pickLabel;
        public string CardWords => _cardWords;
        public ImmutableArray<ColorF> Colors => _colors;
        public Func<FluentGpu.Controls.ContextMenuModel?>? Menu => _playlist.IsValid ? _menu : null;

        public override Element Render()
        {
            var p = UseProps<Props>();
            _ = Entities.ScopeEpoch.Value;
            if (!_list.Equals(p.List) || !_playlist.IsValid)
            {
                _list = p.List;
                _playlist = Entities.Current is { } scope && scope.Playlists.TryGetSlot(p.List.Text.AsSpan(), out int slot) ? new Playlist(slot) : default;
            }
            _active = UseIsActive();
            Playback.Dj.Facts dj = Playback.DjNow.Peek();
            _name = dj.Name is { Length: > 0 } name ? name : Loc.Get(Strings.Player.DjName);
            _pickLabel = dj.Pick is { Length: > 0 } pick ? pick : Loc.Get(Strings.Player.DjPick);
            _cardWords = CardWordsOf(_playlist);
            _colors = ColorsOf(_playlist);

            UseEffect(_fold);       // auto-tracked: the deck, the queue, the narration, the sets, the gradings
            UseEffect(_decide);     // auto-tracked: the phase's inputs
            UseEffect(_lease);      // auto-tracked: the level tap, only while it can move anything
            int jumps = Playback.Dj.JumpCount.Value;
            UseEffect(() =>
            {
                if (_seenJumps >= 0 && jumps != _seenJumps) _switching.Value = true;
                _seenJumps = jumps;
            }, DepKey.From(jumps));
            UseTimeout(_endSwitch, SwitchMs, DepKey.From(jumps));
            UseTimeout(_endStart, StartBudgetMs, DepKey.From(_starts.Value));
            _sink = UseContext(Contracts.PageChromeSink.Context);
            UseEffect(_publishChrome, DepKey.From(_name.GetHashCode()));
            UseEffect(() => () => _sink.Publish(null), DepKey.Empty);
            return Slots.View(ViewKeys.DjPage, new DjPageProps { Host = this, RouteKey = p.RouteKey });
        }

        // ── the phase ──────────────────────────────────────────────────────────────────────────────────────────

        void Decide()
        {
            string forced = InspectPhase.Value;
            bool moving = _active?.Value ?? true;
            if (_moving.Peek() != moving) _moving.Value = moving;
            bool offline = Shell.FrameRules.ShowsStripNow();   // the DJ needs a connection: its own offline page while the shell's strip is up (offline plan 10.7)
            Playback.Dj.Facts dj = Playback.DjNow.Value;
            bool here = dj.Active && Playback.ContextUri.Value.Equals(_list.Id);
            bool canPick = here && dj.CanJump;
            if (_canPick.Peek() != canPick) _canPick.Value = canPick;
            // The last start: pending until the DJ plays here, its answer fails, or its budget runs out with no answer at all.
            bool pressed = _starts.Value > 0, over = _budgetOver.Value;
            bool answered = Playback.Dj.Answers.Value != _startAnswers, failedAnswer = Playback.Dj.Failed.Value;
            if (pressed && here) _startReached = true;
            _startFailed = pressed && !_startReached && !here && !Playback.Dj.Refused.Value && ((answered && failedAnswer) || (over && !answered));
            bool starting = pressed && !_startReached && !here && !over && !_startFailed;
            DjPhase phase = forced switch
            {
                "loading" => DjPhase.Loading,
                "unavailable" => DjPhase.Unavailable,
                "offline" => DjPhase.Offline,
                "idle" => DjPhase.Idle,
                _ => offline ? DjPhase.Offline
                   : _switching.Value && here ? DjPhase.Switching
                   : here && Playback.Dj.VoiceCurrent() ? DjPhase.Talking
                   : here ? DjPhase.Playing
                   : Playback.Dj.Refused.Value || _startFailed ? DjPhase.Unavailable
                   : starting ? DjPhase.Loading
                   : DjPhase.Idle,
            };
            if (_phase.Peek() != phase) _phase.Value = phase;
        }

        /// <summary>Start: the DJ playing here pauses or resumes; anything else (another context, or this list on the deck with no lexicon
        /// session: a restored deck's old row) starts a FRESH session, never a resume of the row on the deck.</summary>
        void StartDj()
        {
            Playback.Dj.Facts dj = Playback.DjNow.Peek();
            EntityId context = Playback.ContextUri.Peek();
            if (dj.Active && context.Equals(_list.Id) && Playback.Error.Peek() == Playback.Fault.None)
            {
                Playback.TogglePlay("dj.page");
                return;
            }
            _startAnswers = Playback.Dj.Answers.Peek();
            _startReached = false;
            _startFailed = false;
            _budgetOver.Value = false;
            _starts.Value++;
            Log.Info("dj", "page start: " + (context.Equals(_list.Id) ? "the deck is this list with no DJ session" : "the DJ is not what plays")
                + " -> a fresh lexicon session for " + _list.Id.Text);
            Playback.PlayContext(_list.Id);
        }

        // ── the station ────────────────────────────────────────────────────────────────────────────────────────

        void Fold()
        {
            Playback.Dj.Facts dj = Playback.DjNow.Value;
            _ = Entities.Current.Edges.Queue.Changed.Value;
            _ = Entities.Current.Tracks.Changed.Value;
            _ = Playback.Current.Value;
            _ = Playback.ClipCurrent.Value;
            _ = Playback.Dj.Caption.Value;
            _ = Playback.Dj.SetsChanged.Value;
            _ = Palette.Changed.Value;
            bool here = dj.Active && Playback.ContextUri.Value.Equals(_list.Id);
            var next = Reactive.Untrack(() =>
            {
                _unnamed.Clear();
                _namesSeen.Clear();
                DjStation station = StationOf(here);
                // The rows the station shows but the catalog has not named yet: nothing else asks for them (the queue panel only for the
                // rows it shows), so the up-next tiles drew covers with no title and no artist. Their answer moves Tracks.Changed: a refold.
                NamesAsked += _unnamed.Count;
                if (_unnamed.Count > 0) Entities.Ensure(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_unnamed), TrackFields.Identity, FetchPriority.Visible);
                if (_names.Count > _namesSeen.Count)
                {
                    var gone = new List<string>();
                    foreach (string key in _names.Keys) if (!_namesSeen.Contains(key)) gone.Add(key);
                    foreach (string key in gone) _names.Remove(key);
                }
                return station;
            });
            if (!Same(_station.Peek(), next)) _station.Value = next;
        }

        DjStation StationOf(bool here)
        {
            ImmutableArray<DjEarlier> earlier = EarlierOf(here);
            ReadOnlySpan<QueueEdge> rows = Queue.Rows;
            int cursor = Playback.Snap().Cursor.Index;
            if (!here || (uint)cursor >= (uint)rows.Length)
            {
                _nowUri = "";
                return DjStation.Empty with { Earlier = earlier, SetColors = _colors };
            }
            ulong deckItem = rows[cursor].ItemId;
            Playback.Dj.Spoken? voice = Playback.Dj.NarrationOf(deckItem);
            Playback.Dj.Row? segRow = Playback.Dj.SegmentRowOf(deckItem);
            string segment = segRow?.Segment ?? "", label = segRow?.Subtitle ?? "";
            // The song now: the deck's, or (the DJ talks) the first song after its voice, the one it leads into.
            int nowAt = -1;
            if (voice is null) nowAt = cursor;
            else
                for (int i = cursor + 1; i < rows.Length && nowAt < 0; i++)
                    if (!Playback.Dj.IsNarration(rows[i].ItemId) && Queue.RefAt(i).Kind == EntityKind.Track) nowAt = i;
            if (nowAt >= 0 && Playback.Dj.RowOf(rows[nowAt].ItemId) is { } nowRow && segment.Length == 0) { segment = nowRow.Segment; label = nowRow.Subtitle; }
            DjSong? now = nowAt >= 0 ? SongAt(rows, nowAt) : null;
            int nowIndex = nowAt >= 0 && Playback.Dj.RowOf(rows[nowAt].ItemId) is { } r0 ? r0.Track + 1 : 0;
            var upNext = ImmutableArray.CreateBuilder<DjSong>(4);
            string nextSegment = "";
            int setSize = 0;
            for (int i = 0; i < rows.Length; i++)
                if (Playback.Dj.RowOf(rows[i].ItemId) is { } r && r.Segment == segment) setSize++;
            for (int i = Math.Max(nowAt, cursor) + 1; i < rows.Length; i++)
            {
                if (Playback.Dj.IsNarration(rows[i].ItemId)) continue;
                if (Playback.Dj.RowOf(rows[i].ItemId) is not { } r) continue;
                if (r.Segment != segment) { nextSegment = r.Subtitle; break; }
                if (upNext.Count < 4 && SongAt(rows, i) is { } song) upNext.Add(song);
            }
            // The words: the voice's own, or the ones that led into this set (the sets heard, else the set's intro).
            string ssml = voice?.Ssml ?? "";
            int ms = voice is { DurationMs: > 0 } ? (int)Math.Min(voice.DurationMs, int.MaxValue) : 0;
            if (voice is null)
            {
                var sets = Playback.Dj.Sets;
                ssml = sets.Count > 0 && sets[^1].Segment == segment ? sets[^1].Ssml : "";
                if (ssml.Length == 0) ssml = segRow?.Intro?.Ssml ?? "";
            }
            ImmutableArray<DjWord> words = WordsOf(ssml);
            if (ms <= 0) ms = (int)(words.Length / WordsPerSecond * 1000f);
            _nowUri = now is null ? "" : Queue.RefAt(nowAt) is { Kind: EntityKind.Track } nr ? new Track(nr.Slot).Uri.Text : "";
            _nowTitle = now?.Title ?? "";
            return new DjStation
            {
                Segment = label, NextSegment = nextSegment, SetKey = segment, Now = now, NowIndex = nowIndex, SetSize = Math.Max(setSize, nowIndex),
                TalkingOver = voice is not null && now is not null, Next = upNext.ToImmutable(), Earlier = earlier, Words = words,
                CaptionKey = ssml.Length == 0 ? "" : segment + ":" + ssml.Length.ToString(CultureInfo.InvariantCulture) + ":"
                    + ((uint)ssml.GetHashCode()).ToString("x8", CultureInfo.InvariantCulture),
                CaptionMs = ms, SetColors = SetColorsOf(now, upNext),
            };
        }

        /// <summary>The song at queue row <paramref name="at"/> (a track row), with its artist's page and a play of it.</summary>
        DjSong? SongAt(ReadOnlySpan<QueueEdge> rows, int at)
        {
            EntityRef r = Queue.RefAt(at);
            if (r.Kind != EntityKind.Track || r.Slot <= Table.None) return null;
            var track = new Track(r.Slot);
            bool named = track.Knows(TrackFields.Identity);
            if (!named) _unnamed.Add(track);
            var t = track.ForDisplay;
            Playback.Dj.Row? row = Playback.Dj.RowOf(rows[at].ItemId);
            string art = Controls.ArtUrl(t.ImageId) ?? row?.ImageSmall ?? "";
            Action? artist = null;
            ReadOnlySpan<int> artists = t.ArtistSlots;
            if (artists.Length > 0 && new Artist(artists[0]).Uri is { IsValid: true } au)
                artist = () => Shell.GoTo(new Shell.Route(Shell.RouteKind.Artist, au));
            int index = at;
            EntityUri list = _list;
            Action play = () =>
            {
                if (!Queue.SkipTo(index, Playback.Snap().Cursor, out QueueCursor cursor)) return;
                Entities.Publish();
                Playback.PlayNow(Queue.RefAt(cursor), list.Id, cursor);
            };
            string key = "s" + rows[at].ItemId.ToString(CultureInfo.InvariantCulture);
            _namesSeen.Add(key);
            if (!_names.TryGetValue(key, out Loadable<bool>? name)) _names[key] = name = named ? Loadable<bool>.Ready(true) : Loadable<bool>.Pending(false);
            else if (named && name.IsLoading) name.SetReady(true);
            else if (!named && name.IsReady) name.SetPending(false);   // a row the catalog forgot (a scope switch): its lines load again
            return new DjSong(key, t.Title, t.CreditLine, art, artist, play) { Name = name };
        }

        static ImmutableArray<DjWord> WordsOf(string ssml)
        {
            if (ssml.Length == 0) return ImmutableArray<DjWord>.Empty;
            List<Playback.Dj.CaptionRun> runs = Playback.Dj.CaptionRuns(ssml);
            var words = ImmutableArray.CreateBuilder<DjWord>(runs.Count);
            foreach (Playback.Dj.CaptionRun run in runs)
            {
                Action? open = null;
                if (run.Entity && run.ArtistId.Length > 0 && EntityId.TryParse(("spotify:artist:" + run.ArtistId).AsSpan(), out EntityId artist))
                {
                    var uri = new EntityUri(artist);
                    open = () => Shell.GoTo(new Shell.Route(Shell.RouteKind.Artist, uri));
                }
                words.Add(new DjWord(run.Text, open));
            }
            return words.ToImmutable();
        }

        /// <summary>The sets heard today before the one playing (all of them when the DJ is not playing here), newest three, oldest first.</summary>
        static ImmutableArray<DjEarlier> EarlierOf(bool here)
        {
            var sets = Playback.Dj.Sets;
            int end = here && sets.Count > 0 ? sets.Count - 1 : sets.Count;
            int start = Math.Max(0, end - 3);
            if (end <= start) return ImmutableArray<DjEarlier>.Empty;
            var b = ImmutableArray.CreateBuilder<DjEarlier>(end - start);
            for (int i = start; i < end; i++)
            {
                var s = sets[i];
                string quote = Playback.Dj.FirstSentence(s.Ssml);
                b.Add(new DjEarlier("e" + i.ToString(CultureInfo.InvariantCulture) + ":" + s.Segment,
                    s.At.ToString("t", CultureInfo.CurrentCulture), s.Label, quote.Length > 0 ? "“" + quote + "”" : "",
                    ImmutableArray.Create(s.Arts)));
            }
            return b.ToImmutable();
        }

        /// <summary>The set's three colours: the accents of its covers as Wavee graded them, the DJ's own where a cover is not graded (yet).</summary>
        ImmutableArray<ColorF> SetColorsOf(DjSong? now, ImmutableArray<DjSong>.Builder next)
        {
            var b = ImmutableArray.CreateBuilder<ColorF>(3);
            for (int k = 0; k < 3; k++)
            {
                string art = k == 0 ? now?.Art ?? "" : k - 1 < next.Count ? next[k - 1].Art : "";
                ColorF fallback = k < _colors.Length ? _colors[k] : default;
                b.Add(art.Length > 0 && Palette.TryScheme(art.AsSpan(), false, out Scheme scheme) && !scheme.IsEmpty
                    ? ColorScience.Vivid(ColorScience.Accent(in scheme)) : fallback);
            }
            return b.ToImmutable();
        }

        static string CardWordsOf(Playlist pl)
        {
            if (!pl.IsValid) return Loc.Get(Strings.Player.DjNotStarted);
            string words = pl.DjTranscriptId.IsEmpty ? "" : Entities.Strings.Resolve(pl.DjTranscriptId);
            return words.Length > 0 ? words : Loc.Get(Strings.Player.DjNotStarted);
        }

        /// <summary>The DJ's own colours (its card's jellyfish, top to bottom), else the DJ's published green, teal and blue.</summary>
        static ImmutableArray<ColorF> ColorsOf(Playlist pl)
        {
            DjCardColors c = pl.IsValid ? pl.DjColors : default;
            uint top = c.Top != 0 ? c.Top : 0xFF19E68Cu, mid = c.Mid != 0 ? c.Mid | 0xFF000000u : 0xFF1ED7BCu, bottom = c.Bottom != 0 ? c.Bottom | 0xFF000000u : 0xFF1E95D7u;
            return [ColorScience.ToColor(top | 0xFF000000u), ColorScience.ToColor(mid), ColorScience.ToColor(bottom)];
        }

        static bool Same(DjStation a, DjStation b)
            => a.Segment == b.Segment && a.NextSegment == b.NextSegment && a.SetKey == b.SetKey && a.NowIndex == b.NowIndex && a.SetSize == b.SetSize
               && a.TalkingOver == b.TalkingOver && a.CaptionKey == b.CaptionKey && a.CaptionMs == b.CaptionMs
               && SongSame(a.Now, b.Now) && a.Next.Length == b.Next.Length && SongsSame(a.Next, b.Next) && EarlierSame(a.Earlier, b.Earlier)
               && a.SetColors.AsSpan().SequenceEqual(b.SetColors.AsSpan());

        static bool SongSame(DjSong? a, DjSong? b)
            => a is null ? b is null : b is not null && a.Key == b.Key && a.Title == b.Title && a.Artist == b.Artist && a.Art == b.Art && ReferenceEquals(a.Name, b.Name);

        static bool SongsSame(ImmutableArray<DjSong> a, ImmutableArray<DjSong> b)
        {
            for (int i = 0; i < a.Length; i++) if (!SongSame(a[i], b[i])) return false;
            return true;
        }

        static bool EarlierSame(ImmutableArray<DjEarlier> a, ImmutableArray<DjEarlier> b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i].Key != b[i].Key || a[i].Quote != b[i].Quote || a[i].Arts.Length != b[i].Arts.Length) return false;
            return true;
        }

        // ── the frame's reads ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>The level tap, leased while the page is shown and the DJ plays here (auto-tracked).</summary>
        Action? Lease()
        {
            bool shown = _active?.Value ?? true;
            DjPhase phase = _phase.Value;
            if (!shown || phase is not (DjPhase.Talking or DjPhase.Playing or DjPhase.Switching) || !Playback.Audio.Supported.Value
                || Playback.OwnerSignal.Value != Playback.Owner.Us) return null;
            return Playback.Audio.AcquireLevels().Dispose;
        }

        /// <summary>The output level, smoothed: attack 250 ms, release 600 ms (one-pole, on the frame clock). Allocation-free.</summary>
        float ReadLevel()
        {
            long now = FrameTime.NowMs;
            float dt = _levelAt == 0 ? 16f : Math.Clamp(now - _levelAt, 0f, 250f);
            _levelAt = now;
            float rms = Playback.Audio.Levels.Peek().Rms;
            float target = float.IsFinite(rms) ? Math.Clamp(rms * Visualizer.Bands.RmsGain, 0f, 1f) : 0f;
            float tau = target > _level ? 250f : 600f;
            _level += (target - _level) * (1f - MathF.Exp(-dt / tau));
            return _level;
        }

        static float ReadProgress()
        {
            if (Playback.Dj.VoiceCurrent()) return 0f;
            int duration = Playback.DurationMs.Value;
            return duration <= 0 ? 0f : Math.Clamp(Playback.PositionMs.Value / (float)duration, 0f, 1f);
        }

        string ReadTime()
        {
            if (Playback.Dj.VoiceCurrent()) return "";
            long position = Playback.PositionMs.Value / 1000L, duration = Playback.DurationMs.Value / 1000L;
            if (duration <= 0) return "";
            return _timeText.Get(position * 100_000L + duration, static k => Playback.TimeFormat.Clock(k / 100_000L * 1000L) + " / "
                + Playback.TimeFormat.Clock(k % 100_000L * 1000L));
        }

        bool ReadSaved()
        {
            _ = _station.Value;
            return _nowUri.Length > 0 && Controls.Library is { } lib && lib.IsSaved(_nowUri);
        }

        /// <summary>The DJ list's container menu on its own page (the playlist hero's ⋯ without the rows it does not have).</summary>
        FluentGpu.Controls.ContextMenuModel? MenuOf()
        {
            var pl = _playlist;
            if (!pl.IsValid) return null;
            string title = pl.Knows(PlaylistFields.Identity) ? Entities.Strings.Resolve(pl.TitleId) : _name;
            var target = ActionTarget.ForPlaylist(pl.Uri, title, new PlaylistHost(pl.Uri, pl.Caps, Array.Empty<int>()));
            return Menus.Container(in target, Controls.ArtUrl(pl.ImageId), null, new ContainerExtras { OnPage = true });
        }

        // ── row 2 (a band-style structure draws the page's title and views there) ──

        void PublishChrome()
        {
            var views = new List<Contracts.PageView>(1) { new("on-air", Loc.Get(Strings.Player.DjPage.OnAir), true, _noView) };
            _sink.Publish(new Contracts.PageChromeRow(views, new List<Contracts.PageAction>(0), new Contracts.PageBackdrop(Bleed: null, TallWash: false), Loc.Get(Strings.Player.DjPage.YourDj)));
        }
    }
}
