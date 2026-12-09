// ── Entities/Search.Local.cs: search with no connection (offline-app-behaviour 6.4, 10.7; package O14) ───────────────────
//
// Role: CORE (UI thread; the disk leg runs on the store thread and posts back). The same route, page, tabs and row parts as a
// network search; a second SOURCE fills them. While the shell's state is not online (no network, a portal, the service down,
// Offline mode) the search page binds LOCAL subject rows instead of the network ones:
//
//        wavee:search:NN:<q>         the network answer (the planner, Spotify.Decode.Browse)
//        wavee:search-local:NN:<q>   this file's answer (never reaches the planner: `Entities.Ensure(Search)` routes it here)
//
// Two sets of rows, not one row written by two sources, so coming back online is the page's NORMAL loading path: the page re-binds
// the network rows (their own readiness, their own shimmer) and the local answer stays where it was for the next time.
//
// THE CORPUS, in rank order (6.4): what is downloaded, the library (liked songs, saved albums, followed artists, saved shows, the
// rootlist's playlists and their songs), local files, then any other row this PC holds. Two legs:
//   · memory: the rows the tables hold now, walked library-first (a capped scan never hides a saved row behind cached ones);
//   · disk: `Store.FindTitles`, one statement per kind over the title index, for rows this session never loaded.
// No in-memory copy of the catalogue is made: the scan reads the live columns.
//
// MATCHING: the house fold (`LocalMatch.Exact`: compatibility decomposition, upper case; here also the marks removed and every
// non-letter a word break, apostrophes ignored). Every query word must start a word of the title, the artist line or the album
// title. Inside a corpus tier: exact title, title prefix, word prefix in the title, a match through the artist or album; then
// playable first; then the most recently played (play-recency.json).

using FluentGpu.Foundation;
using FluentGpu.Localization;

namespace Wavee;

/// <summary>One local answer: the ranked hits of each facet, and the mixed list of the All facet.</summary>
internal sealed class LocalHits
{
    public LocalHits(string query, SearchFacet facet, EntityRef[] ranked, EntityRef[]?[] byFacet)
    {
        Query = query;
        Facet = facet;
        Ranked = ranked;
        ByFacet = byFacet;
    }

    /// <summary>The query as typed (trimmed).</summary>
    public string Query { get; }

    /// <summary>The facet asked for.</summary>
    public SearchFacet Facet { get; }

    /// <summary>The hits of the asked facet, best first (the All facet: every kind mixed, the first is the Top result).</summary>
    public EntityRef[] Ranked { get; }

    /// <summary>Per <see cref="SearchFacet"/>: that kind's hits, best first; null for a facet with no kind or not asked.</summary>
    public EntityRef[]?[] ByFacet { get; }
}

/// <summary>Search over what this PC holds (file header).</summary>
internal static class LocalSearch
{
    /// <summary>The local subject rows' uri prefix (the network rows use <see cref="Search.Prefix"/>).</summary>
    public const string Prefix = "wavee:search-local:";

    /// <summary>Hits per kind the page asks for, and the All facet's mixed list.</summary>
    public const int PageLimit = 50, MixedLimit = 24;

    /// <summary>The omnibar's cap on local rows (6.4: "capped at 5").</summary>
    public const int SuggestLimit = 5;

    /// <summary>A kind's scan stops after this many matches (the library is walked first, so the cap only drops cached rows).</summary>
    const int ScanCap = 2000;

    /// <summary>A local answer older than this is asked again when the page binds the row (a download may have landed).</summary>
    const int FreshSeconds = 30;

    /// <summary>The strings (offline plan 10.13, <c>net.search.*</c>).</summary>
    internal const string OfflineLineKey = "net.search.offlineLine", ServiceLineKey = "net.search.serviceLine", NoLocalMatchKey = "net.search.noLocalMatch";

    static readonly (SearchFacet Facet, EntityKind Kind)[] s_kinds =
    [
        (SearchFacet.Tracks, EntityKind.Track), (SearchFacet.Artists, EntityKind.Artist), (SearchFacet.Albums, EntityKind.Album),
        (SearchFacet.Playlists, EntityKind.Playlist), (SearchFacet.Podcasts, EntityKind.Show), (SearchFacet.Episodes, EntityKind.Episode),
    ];

    // ── the state ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Does a state search locally? Every state that is not online, bar the launch grace (Connecting asks the network,
    /// which waits). PURE.</summary>
    public static bool Active(NetState net) => net is NetState.NoNetwork or NetState.Portal or NetState.ServiceDown or NetState.OfflineMode;

    /// <summary><see cref="Active(NetState)"/> on the published state, TRACKED (a render that reads it re-runs on a change).</summary>
    public static bool ActiveNow => Active(Connectivity.State.Value);

    /// <summary>The line above local results (6.4): the service's own sentence while it is down, the offline one otherwise. Tracked.</summary>
    public static string LineNow()
        => Connectivity.State.Value == NetState.ServiceDown
            ? Loc.Format(ServiceLineKey, ("provider", Connectivity.ProviderName))
            : Loc.Get(OfflineLineKey);

    // ── the rows ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The local subject row of (query, facet), allocated if unseen (the network row's twin, <c>Entities.Search</c>).</summary>
    public static Search Row(ReadOnlySpan<char> query, SearchFacet facet) => Entities.Search(query, facet, local: true);

    /// <summary>Is this one of the local rows (its uri carries <see cref="Prefix"/>)?</summary>
    public static bool IsLocal(Search row) => row.IsValid && row.Id.Text.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The page's demand on a local row: answer the query once (and again when the answer is older than
    /// <see cref="FreshSeconds"/>), landing every facet's row in one go so a tab switch never waits. An answer already shown stays
    /// shown while the next one runs.</summary>
    public static void Ensure(Search row)
    {
        if (!row.IsValid) return;
        string query = Entities.Strings.Resolve(row.QueryId);
        var all = Row(query.AsSpan(), SearchFacet.All);
        var t = Entities.Current.Searches;
        int slot = all.Slot;
        if (t.Outstanding[slot] != 0) return;                         // an answer is on its way
        bool answered = all.Knows(SearchFields.Results);
        if (answered && Entities.Now - t.FetchedAt[slot] < FreshSeconds) return;
        var scope = Entities.Current;
        // Asked and seated: a first answer reads Inflight (the page shimmers); a re-answer keeps Known (the shown hits stay).
        t.Asked[slot] |= (uint)SearchFields.All;
        t.Seat(slot, SeatStamp);
        t.MarkDirty();
        Query(query, SearchFacet.All, PageLimit, hits =>
        {
            if (!ReferenceEquals(scope, Entities.Current)) return;
            Land(hits);
            t.Unseat(slot);
        });
    }

    /// <summary>The in-flight stamp a local answer seats its row under (any non-zero value: no planner request carries it).</summary>
    const uint SeatStamp = 0x0E14u;

    /// <summary>Write one answer into the local rows: the All row's chip strip and mixed list, each kind facet's own list. The
    /// genre tiles and the related queries are concluded empty (nothing local has them), so their sections draw nothing.</summary>
    static void Land(LocalHits hits)
    {
        var t = Entities.Current.Searches;
        var all = Row(hits.Query.AsSpan(), SearchFacet.All);
        Span<SearchFacet> facets = stackalloc SearchFacet[s_kinds.Length];
        Span<int> totals = stackalloc int[s_kinds.Length];
        int chips = 0;
        foreach (var (facet, kind) in s_kinds)
        {
            var list = hits.ByFacet[(int)facet] ?? Array.Empty<EntityRef>();
            var row = Row(hits.Query.AsSpan(), facet);
            int n = list.Length;
            int[] slots = new int[n];
            for (int i = 0; i < n; i++) slots[i] = list[i].Slot;
            row.ApplyResults(0, slots, kind, n);
            Settle(t, row.Slot, SearchFields.Results);
            if (n > 0) { facets[chips] = facet; totals[chips] = n; chips++; }
        }
        all.SetChips(facets[..chips], totals[..chips]);
        all.ApplyResults(0, hits.Ranked, hits.Ranked.Length);
        t.RowFlags[all.Slot] = (byte)SearchRowFlags.None;
        Settle(t, all.Slot, SearchFields.Chips | SearchFields.Results);
    }

    /// <summary>Mark a local row's groups answered (Known), and the rest asked and concluded (Absent): a local answer is final.</summary>
    static void Settle(SearchTable t, int slot, SearchFields known)
    {
        t.Asked[slot] |= (uint)SearchFields.All;
        t.FetchedAt[slot] = Entities.Now;
        t.Bump(slot, (uint)known);
    }

    // ── the query ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Folded-prefix and word matches over what this PC holds, at most <paramref name="limit"/> per kind (the All facet:
    /// every kind, plus the mixed list). UI thread; <paramref name="done"/> runs on the UI thread once, at once when the disk has
    /// nothing to add (no store, <c>--fake</c>), else when the store thread answers.</summary>
    public static void Query(string text, SearchFacet facet, int limit, Action<LocalHits> done)
    {
        string query = (text ?? "").Trim();
        var words = WordsOf(query);
        if (words.Length == 0) { done(new LocalHits(query, facet, Array.Empty<EntityRef>(), new EntityRef[SearchTable.FacetCount][])); return; }

        var scope = Entities.Current;
        var ctx = new Ctx(scope, words, Join(words));
        Span<EntityKind> kinds = stackalloc EntityKind[s_kinds.Length];
        int k = 0;
        foreach (var (f, kind) in s_kinds)
            if (facet == SearchFacet.All || facet == f) { kinds[k++] = kind; ctx.Scan(kind); }

        if (!Store.FindTitles(words[0], kinds[..k], limit, found =>
            {
                if (!ReferenceEquals(scope, Entities.Current)) return;
                ctx.AddDisk(found);
                done(ctx.Answer(query, facet, limit));
            }))
            done(ctx.Answer(query, facet, limit));
    }

    // ── the omnibar (6.4: history matches, then local hits capped at 5; no failure row while not online) ─────────────

    /// <summary>The omnibar's answer while not online: <paramref name="history"/> (the navigation log's matches) with this PC's
    /// best hits after its own rows, at most <see cref="SuggestLimit"/> of them, none twice. <paramref name="done"/> as
    /// <see cref="Query"/>.</summary>
    public static void Suggest(string text, Shell.Omnibar.Suggestions history, Action<Shell.Omnibar.Suggestions> done)
        => Query(text, SearchFacet.All, SuggestLimit, hits => done(Merge(history, hits.Ranked)));

    static Shell.Omnibar.Suggestions Merge(Shell.Omnibar.Suggestions history, EntityRef[] hits)
    {
        if (hits.Length == 0) return history;
        var items = new List<Shell.Omnibar.Item>(history.Items.Count + SuggestLimit);
        var seen = new HashSet<EntityId>();
        foreach (var item in history.Items) { items.Add(item); seen.Add(item.Uri.Id); }
        int added = 0;
        for (int i = 0; i < hits.Length && added < SuggestLimit && items.Count < Shell.Omnibar.MaxRichRows; i++)
        {
            if (ItemOf(hits[i]) is not { } item || !seen.Add(item.Uri.Id)) continue;
            items.Add(item);
            added++;
        }
        return new Shell.Omnibar.Suggestions(history.Queries, items);
    }

    /// <summary>A hit as an omnibar row (the detail line is the row's artist, owner, publisher or show), or null with no title yet.</summary>
    static Shell.Omnibar.Item? ItemOf(EntityRef hit)
    {
        Shell.Omnibar.ItemKind? kind = hit.Kind switch
        {
            EntityKind.Track => Shell.Omnibar.ItemKind.Track,
            EntityKind.Album => Shell.Omnibar.ItemKind.Album,
            EntityKind.Artist => Shell.Omnibar.ItemKind.Artist,
            EntityKind.Playlist => Shell.Omnibar.ItemKind.Playlist,
            EntityKind.Show => Shell.Omnibar.ItemKind.Podcast,
            EntityKind.Episode => Shell.Omnibar.ItemKind.Episode,
            _ => null,
        };
        var card = new HomeCard(hit);
        if (kind is not { } k || card.Id.IsEmpty) return null;
        string title = card.Title;
        if (title.Length == 0) return null;
        string? detail = hit.Kind switch
        {
            EntityKind.Artist => null,
            EntityKind.Playlist => card.OwnerName,
            _ => card.Subtitle,
        };
        return new Shell.Omnibar.Item(k, new EntityUri(card.Id), title, detail, card.ImageUrl);
    }

    // ── one query's working set ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A matched row and its sort keys (lower sorts first).</summary>
    struct Cand
    {
        public EntityRef Ref;
        public byte Corpus, Match;
        public bool Unplayable;
        public long Played;
    }

    /// <summary>Corpus tiers (6.4).</summary>
    const byte Downloaded = 0, Library = 1, LocalFile = 2, Cached = 3;

    /// <summary>Match tiers inside a corpus tier.</summary>
    const byte ExactTitle = 0, TitlePrefix = 1, TitleWords = 2, OtherField = 3, NoMatch = 255;

    sealed class Ctx(Scope scope, string[] words, string joined)
    {
        readonly List<Cand>[] _byKind = new List<Cand>[16];
        readonly HashSet<long> _seen = [];
        HashSet<long>? _library;
        readonly bool _pinsKnown = Store.DiskPinGeneration >= 1;
        readonly IReadOnlyDictionary<string, long> _recency = Shell.PlayLog.Recency;

        List<Cand> ListOf(EntityKind kind) => _byKind[(int)kind] ??= new List<Cand>();

        static long KeyOf(EntityKind kind, int slot) => ((long)kind << 32) | (uint)slot;

        /// <summary>The library's rows of every kind, once per query (parent = the signed-in user).</summary>
        HashSet<long> LibrarySet()
        {
            if (_library is { } set) return set;
            set = [];
            int me = scope.MeSlot;
            if (me > Table.None)
            {
                var e = scope.Edges;
                foreach (int s in e.Liked.Targets(me)) set.Add(KeyOf(EntityKind.Track, s));
                foreach (int s in e.SavedAlbums.Targets(me)) set.Add(KeyOf(EntityKind.Album, s));
                foreach (int s in e.FollowedArtists.Targets(me)) set.Add(KeyOf(EntityKind.Artist, s));
                foreach (int s in e.SavedShows.Targets(me)) set.Add(KeyOf(EntityKind.Show, s));
                foreach (int p in e.Rootlist.Targets(me))
                {
                    if (p <= Table.None) continue;
                    set.Add(KeyOf(EntityKind.Playlist, p));
                    foreach (int s in e.PlaylistTracks.Targets(p)) set.Add(KeyOf(EntityKind.Track, s));
                }
            }
            return _library = set;
        }

        /// <summary>The memory leg for one kind: the library's rows first, then every other row the table holds, to the cap.</summary>
        public void Scan(EntityKind kind)
        {
            if (Entities.TableFor(kind) is not { } table) return;
            var lib = LibrarySet();
            var list = ListOf(kind);
            foreach (long key in lib)
            {
                if ((EntityKind)(key >> 32) != kind) continue;
                int slot = (int)(uint)key;
                if (slot > Table.None && slot < table.Count) Consider(kind, slot, Library, list);
            }
            for (int slot = Table.None + 1; slot < table.Count && list.Count < ScanCap; slot++)
                if (!lib.Contains(KeyOf(kind, slot))) Consider(kind, slot, Cached, list);
        }

        void Consider(EntityKind kind, int slot, byte corpus, List<Cand> list)
        {
            var table = Entities.TableFor(kind)!;
            if (!table.Id[slot].IsValid || !_seen.Add(KeyOf(kind, slot))) return;
            byte match = MatchOf(kind, slot, null);
            if (match == NoMatch) return;
            list.Add(Finish(new EntityRef(kind, slot), corpus, match));
        }

        /// <summary>The disk leg's titles: rows already matched in memory keep their place; the rest join with the title the file
        /// stored (their other columns arrive when the page asks for the row).</summary>
        public void AddDisk(List<Store.TitleHit> found)
        {
            foreach (var hit in found)
            {
                if (!EntityId.TryParse(hit.Uri.AsSpan(), out var id) || !id.IsValid) continue;
                var r = Entities.Ref(id);
                if (r.IsNone || r.Kind != hit.Kind || !_seen.Add(KeyOf(r.Kind, r.Slot))) continue;
                byte match = MatchOf(r.Kind, r.Slot, hit.Title);
                if (match == NoMatch) continue;
                ListOf(r.Kind).Add(Finish(r, hit.Library ? Library : Cached, match));
            }
        }

        Cand Finish(EntityRef r, byte corpus, byte match)
        {
            var id = Entities.TableFor(r.Kind)!.Id[r.Slot];
            if (r.Kind == EntityKind.Track && corpus > LocalFile && new Track(r.Slot).IsLocal) corpus = LocalFile;
            if (_pinsKnown && corpus > Downloaded && Store.IsDiskPinned(id.Text)) corpus = Downloaded;
            bool unplayable = r.Kind is EntityKind.Track or EntityKind.Episode && Playback.Playability.Of(r) != Playable.Yes;
            return new Cand { Ref = r, Corpus = corpus, Match = match, Unplayable = unplayable, Played = LibraryRows.PlayedOf(_recency, id) };
        }

        /// <summary>The match tier of a row against the query, or <see cref="NoMatch"/>. <paramref name="storedTitle"/> stands in for
        /// a title column the row has not loaded yet (the disk leg).</summary>
        byte MatchOf(EntityKind kind, int slot, string? storedTitle)
        {
            var s = scope;
            var str = Entities.Strings;
            string title = storedTitle ?? "";
            StringId a = default, b = default;
            switch (kind)
            {
                case EntityKind.Track:
                    if (title.Length == 0) title = str.Resolve(s.Tracks.Title[slot]);
                    a = s.Tracks.ArtistLine[slot];
                    int album = s.Tracks.Album[slot];
                    if (album > Table.None && album < s.Albums.Count) b = s.Albums.Title[album];
                    break;
                case EntityKind.Album:
                    if (title.Length == 0) title = str.Resolve(s.Albums.Title[slot]);
                    var artists = s.Edges.AlbumArtists.Targets(slot);
                    if (artists.Length > 0 && artists[0] > Table.None && artists[0] < s.Artists.Count) a = s.Artists.Name[artists[0]];
                    break;
                case EntityKind.Artist:
                    if (title.Length == 0) title = str.Resolve(s.Artists.Name[slot]);
                    break;
                case EntityKind.Playlist:
                    if (title.Length == 0) title = str.Resolve(s.Playlists.Title[slot]);
                    break;
                case EntityKind.Show:
                    if (title.Length == 0) title = str.Resolve(s.Shows.Title[slot]);
                    a = s.Shows.Publisher[slot];
                    break;
                case EntityKind.Episode:
                    if (title.Length == 0) title = str.Resolve(s.Episodes.Title[slot]);
                    int show = s.Episodes.Show[slot];
                    if (show > Table.None && show < s.Shows.Count) a = s.Shows.Title[show];
                    break;
            }
            if (title.Length == 0) return NoMatch;
            return Rank(title, a.IsEmpty ? "" : str.Resolve(a), b.IsEmpty ? "" : str.Resolve(b));
        }

        byte Rank(string title, string other1, string other2)
        {
            bool allInTitle = true;
            foreach (var w in words)
            {
                if (StartsAWord(title, w)) continue;
                allInTitle = false;
                if (!StartsAWord(other1, w) && !StartsAWord(other2, w)) return NoMatch;
            }
            if (!allInTitle) return OtherField;
            return PrefixOf(title, joined, out bool whole) ? (whole ? ExactTitle : TitlePrefix) : TitleWords;
        }

        /// <summary>The answer: each kind's candidates sorted and cut to the limit, and the All facet's mixed list.</summary>
        public LocalHits Answer(string query, SearchFacet facet, int limit)
        {
            var byFacet = new EntityRef[SearchTable.FacetCount][];
            var mixed = new List<Cand>();
            foreach (var (f, kind) in s_kinds)
            {
                if (facet != SearchFacet.All && facet != f) continue;
                var list = ListOf(kind);
                list.Sort(s_order);
                int n = Math.Min(limit, list.Count);
                var refs = new EntityRef[n];
                for (int i = 0; i < n; i++) refs[i] = list[i].Ref;
                byFacet[(int)f] = refs;
                for (int i = 0; i < n; i++) mixed.Add(list[i]);
            }
            EntityRef[] ranked;
            if (facet == SearchFacet.All)
            {
                mixed.Sort(s_order);
                int n = Math.Min(MixedLimit, mixed.Count);
                ranked = new EntityRef[n];
                for (int i = 0; i < n; i++) ranked[i] = mixed[i].Ref;
            }
            else ranked = byFacet[(int)facet] ?? Array.Empty<EntityRef>();
            return new LocalHits(query, facet, ranked, byFacet);
        }
    }

    /// <summary>Corpus tier, then match tier, then playable first, then the most recently played.</summary>
    static readonly Comparison<Cand> s_order = static (x, y) =>
    {
        int c = x.Corpus.CompareTo(y.Corpus);
        if (c != 0) return c;
        c = x.Match.CompareTo(y.Match);
        if (c != 0) return c;
        c = x.Unplayable.CompareTo(y.Unplayable);
        if (c != 0) return c;
        return y.Played.CompareTo(x.Played);
    };

    // ── the fold (LocalMatch's keys, plus: marks removed, a non-letter a word break, apostrophes ignored) ─────────────

    /// <summary>Ignored inside a word (a combining mark, an apostrophe): the neighbours stay one word.</summary>
    const char Skip = '\0';

    /// <summary>A word break.</summary>
    const char Break = ' ';

    static char[]? s_fold;

    /// <summary>One folded UTF-16 unit per code unit, built once on the first local search: a letter or digit folded to its base
    /// (LocalMatch's decomposition, upper case, the marks dropped), <see cref="Skip"/> or <see cref="Break"/>.</summary>
    static char[] Fold => s_fold ??= BuildFold();

    static char[] BuildFold()
    {
        var map = new char[65536];
        for (int c = 0; c < map.Length; c++)
        {
            char ch = (char)c;
            if (char.IsSurrogate(ch)) { map[c] = ch; continue; }       // an astral letter or emoji: part of its word, as is
            if (ch is '\'' or '’' or 'ʼ') { map[c] = Skip; continue; }
            var cat = char.GetUnicodeCategory(ch);
            if (cat is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark
                    or System.Globalization.UnicodeCategory.SpacingCombiningMark) { map[c] = Skip; continue; }
            if (c < 0x80) { map[c] = char.IsLetterOrDigit(ch) ? char.ToUpperInvariant(ch) : Break; continue; }
            if (InFoldedRange(c))
            {
                string e = LocalMatch.Exact(ch.ToString());
                char f = Break;
                for (int i = 0; i < e.Length; i++)
                {
                    var ec = char.GetUnicodeCategory(e[i]);
                    if (ec is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark) continue;
                    if (char.IsLetterOrDigit(e[i])) f = e[i];
                    break;
                }
                map[c] = f;
                continue;
            }
            map[c] = char.IsLetterOrDigit(ch) ? char.ToUpperInvariant(ch) : Break;
        }
        return map;
    }

    /// <summary>The blocks LocalMatch's table decomposes (its generated header lists them).</summary>
    static bool InFoldedRange(int c) => c is (>= 0x00A0 and <= 0x024F) or (>= 0x0370 and <= 0x04FF) or (>= 0x1E00 and <= 0x1FFF)
        or (>= 0x2000 and <= 0x218F) or (>= 0x2460 and <= 0x24FF) or (>= 0x3000 and <= 0x30FF) or (>= 0xFB00 and <= 0xFB4F)
        or (>= 0xFE30 and <= 0xFE6F) or (>= 0xFF00 and <= 0xFFEF);

    /// <summary>The query's folded words, in order.</summary>
    internal static string[] WordsOf(string text)
    {
        var map = Fold;
        var words = new List<string>(4);
        Span<char> buf = stackalloc char[Math.Min(256, text.Length)];
        int n = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            char f = i < text.Length ? map[text[i]] : Break;
            if (f == Skip) continue;
            if (f == Break)
            {
                if (n > 0) words.Add(new string(buf[..n]));
                n = 0;
                continue;
            }
            if (n < buf.Length) buf[n++] = f;
        }
        return words.ToArray();
    }

    static string Join(string[] words) => string.Join(Break, words);

    /// <summary>Does a word of <paramref name="text"/> start with the folded <paramref name="word"/>? No allocation.</summary>
    internal static bool StartsAWord(string text, string word)
    {
        if (word.Length == 0 || text.Length == 0) return false;
        var map = Fold;
        bool atStart = true;
        for (int i = 0; i < text.Length; i++)
        {
            char f = map[text[i]];
            if (f == Skip) continue;
            if (f == Break) { atStart = true; continue; }
            if (atStart && f == word[0] && WordAt(text, i, word, map)) return true;
            atStart = false;
        }
        return false;
    }

    static bool WordAt(string text, int at, string word, char[] map)
    {
        int j = 0;
        for (int i = at; i < text.Length && j < word.Length; i++)
        {
            char f = map[text[i]];
            if (f == Skip) continue;
            if (f != word[j]) return false;
            j++;
        }
        return j == word.Length;
    }

    /// <summary>Does the folded title start with the joined query words (breaks collapsed)? <paramref name="whole"/>: nothing but
    /// breaks follows, so the title IS the query.</summary>
    internal static bool PrefixOf(string title, string joined, out bool whole)
    {
        whole = false;
        var map = Fold;
        int j = 0;
        bool pendingBreak = false, started = false;
        int i = 0;
        for (; i < title.Length && j < joined.Length; i++)
        {
            char f = map[title[i]];
            if (f == Skip) continue;
            if (f == Break) { pendingBreak = started; continue; }
            if (pendingBreak)
            {
                if (joined[j] != Break) return false;
                j++;
                pendingBreak = false;
                if (j >= joined.Length) break;
            }
            started = true;
            if (f != joined[j]) return false;
            j++;
        }
        if (j < joined.Length) return false;
        for (; i < title.Length; i++)
        {
            char f = map[title[i]];
            if (f != Skip && f != Break) return true;
        }
        whole = true;
        return true;
    }
}

public readonly partial struct Search
{
    // ── what a view reads (6.4; the views' edits are requests/O14.md) ───────────────────────────────────────────────────

    /// <summary>The search page shows local results now, so it reserves its one fixed line above them. TRACKED (bind it:
    /// <c>Prop.Of(() =&gt; Search.LocalLineShown)</c>).</summary>
    public static bool LocalLineShown => LocalSearch.ActiveNow;

    /// <summary>The line above local results: "Offline results from your library and this PC", or, while the service is down,
    /// "Couldn't reach {provider}. Showing results from this PC." ("" while online). TRACKED.</summary>
    public static string LocalLineText() => LocalSearch.ActiveNow ? LocalSearch.LineNow() : "";

    /// <summary>The no-match vacancy's sentence for <paramref name="query"/>: the local one ("Nothing saved on this PC matches
    /// “{query}”.") while local results show, the network one otherwise.</summary>
    public static string NoMatchSubtitle(string query)
        => LocalSearch.ActiveNow ? Loc.Format(LocalSearch.NoLocalMatchKey, ("query", query)) : Strings.Search.NoResultsSub(query);
}
