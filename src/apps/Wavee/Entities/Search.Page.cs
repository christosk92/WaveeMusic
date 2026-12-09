// ── Entities/Search.Page.cs ────────────────────────────────────────────────────────────────────────────────────────
// the search results page's CORE HOST: the route, the page component (the query, the facet strip, the slide, the readiness
// of each facet), the ONE demand, and the facet dispatch into the body MODEL the theme draws (T10a2: `Pages.Search`)
//
// Role: UI (core host)
// Owner: P (stream P3)
// Wave: 5
// Budget: 550 lines
// Spec: ch 13 §0, §1.1, §1.5, §5 (the facet slide), §6.1, §7 (data & readiness), §9 (traps, gaps 1-3, 9)
//
// ── ONE PAGE PER QUERY ───────────────────────────────────────────────────────────────────────────────────────────────
//
// The query is `route.Arg`, frozen per mount (a new query is a new keep-alive slot, keyed "search-page:<q>"); a blank
// query never reaches here (`Shell.Parse` rewrites it to Browse, §0.1). The page binds the query's All row
// (`Entities.Search(q)`) and, for a dedicated facet, that facet's own row; nothing below the page takes either as a
// constructor argument (§1.5).
//
// ── THE DEMAND (§7) ──────────────────────────────────────────────────────────────────────────────────────────────────
//
// One effect per (row, scope): `Entities.Ensure(all, SearchFields.All)` — chips, the ranked hits, the genre tiles and the
// related queries in one planner call, where 0.2.9 issued three requests from three components — plus
// `Entities.Ensure(row, Results)` for a dedicated facet. A tracked effect then asks every hit's entity row
// (<Kind>Fields.Row / Identity, one batch per kind) and pages a dedicated grid facet's edge while it is Partial, up to
// `Search.FacetHitCeiling` — the page never fetches a visible window.
//
// ── READINESS ────────────────────────────────────────────────────────────────────────────────────────────────────────
//
// The store's total state of the group (`Table.Observe`, `GroupState`): Known → content; Failed (a terminal transport
// failure, a route that did not answer) → the error vacancy WITH Retry (§9 gap 9); Absent (the answer concluded without
// it) → the facet's empty; not asked yet or in flight → pending. The read is tracked, and every move of the state
// publishes the searches table, so the page re-reads it on the publication that changed it: no deadline, no latch.
//
// ── THE SLIDE (§0.5) ─────────────────────────────────────────────────────────────────────────────────────────────────
//
// The host decides WHETHER the body slides and which way (`Search.Slides`, `SearchSlide`): only on a REAL chip change,
// mounting never slides. The picture (the facet body keyed "facet-body:<facet>" carrying `MotionRecipes.PageSlideForward` /
// `PageSlideBack`, the region's `smoothResize: false` — a shimmer and a complete result set differ by thousands of DIP,
// §9 must-not-simplify 2) is Classic's (`Views\Pages\ClassicSearchPage.cs`).
//
// ── WHAT THE VIEW GETS ───────────────────────────────────────────────────────────────────────────────────────────────
//
// The page's own state as `SearchPageProps`, and the BODY as a `SearchBodyModel` the host builds each time the skeleton
// region asks for its content (`Body`): the hits as `HitItem`s over the live handles, the fallback interleave, the rail,
// the genre tiles and the related queries. The view draws them; nothing here builds an element.
//
// ── ROW 2 (P5 Z5, contract 1.26) ─────────────────────────────────────────────────────────────────────────────────────────
//
// A band-style structure (Zune) draws the facet strip as its band's row 2, so the host also publishes it through the page's
// `PageChromeSink`: one `PageView` per tab, the selected one current, `Go` the tab's own cached selector, `Count` the count the tab
// wears (none for All and for 0). While the strip is skeletal the row is the lone All tab, so the band keeps its two rows from the
// page's first frame; a vacant query withdraws it. The row is rebuilt (and published, from an effect) only when a tab, a count or the
// selection changed. Classic draws its own strip and reads none of it.
//
// ── OFFLINE (offline-app-behaviour 6.4, package O14) ─────────────────────────────────────────────────────────────────────────
//
// While the shell's state is not online (`LocalSearch.ActiveNow`, read tracked) the page binds the query's LOCAL rows
// (`wavee:search-local:…`, Search.Local.cs) in place of the network ones: the same readiness, tabs, body and views, filled from what
// this PC holds. A state change re-binds the other set, which is the page's normal loading path (the query is kept; the chip row and
// the body answer again). The fixed line above the results and the local no-match sentence are the views' (`Search.LocalLineShown`,
// `Search.LocalLineText`, `Search.NoMatchSubtitle`).

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

public readonly partial struct Search
{
    /// <summary><see cref="Shell.RouteKind.Search"/>: the results for <c>route.Arg</c>.</summary>
    // MOUNT POINT (contract §4)
    public static Element PageFor(in Shell.Route route)
    {
        string query = (Shell.ArgOf(route) ?? "").Trim();
        return Embed.Comp(new PageProps(query), static () => new PageHost()) with { Key = "search-page:" + query };
    }

    sealed record PageProps(string Query);

    /// <summary>Hit entity groups a page asks for, one batch per kind (contract §8: &lt;Kind&gt;Fields.Row where the kind has
    /// one, Identity otherwise).</summary>
    static readonly (EntityKind Kind, uint Wanted)[] s_hitGroups =
    [
        (EntityKind.Track, (uint)TrackFields.Row), (EntityKind.Album, (uint)AlbumFields.Identity),
        (EntityKind.Artist, (uint)ArtistFields.Identity), (EntityKind.Playlist, (uint)PlaylistFields.Row),
        (EntityKind.Show, (uint)ShowFields.Identity), (EntityKind.Episode, (uint)EpisodeFields.Row),
        (EntityKind.User, (uint)UserFields.Identity),
    ];


    enum Readiness : byte { Pending, Ready, Concluded, Failed }

    [CoreHost]
    sealed class PageHost : Component
    {
        readonly Signal<int> _chip = new(0);
        readonly SearchFacet[] _facets = new SearchFacet[SearchTable.FacetCount];
        readonly Action[] _selectors = new Action[SearchTable.FacetCount];
        int _facetCount = 1;

        Scope? _scope;
        string _query = "", _echo = "";
        Search _all, _row;
        SearchFacet _facet;
        Shell.NavOrigin? _origin;
        HitContext _ctx;
        int _prevChip, _cols = 2;
        bool _slideArmed, _hadChips, _bodyAnswered, _colsInit, _local;
        int[] _hitScratch = new int[64];

        readonly Func<float, int> _colsFor;
        readonly Func<bool> _pending, _failed;
        readonly Func<SearchBodyModel> _body;
        readonly Action _demand, _demandTracked, _retry, _retryAll, _clampChip, _selectPlaylists, _selectArtists;

        // ── row 2 (P5 Z5): the row last built, its signature, and the version the publishing effect is keyed on ──
        readonly Action _publishChrome;
        PageChromeSink _sink = PageChromeSink.None;
        PageChromeRow? _chromeRow;
        long _chromeSig = long.MinValue;
        int _chromeVersion;

        public PageHost()
        {
            _publishChrome = () => _sink.Publish(_chromeRow);
            for (int i = 0; i < _selectors.Length; i++)
            {
                int index = i;
                _selectors[i] = () => _chip.Value = index;
            }
            _facets[0] = SearchFacet.All;
            _colsFor = ColsNow;
            _pending = () => BodyReadiness() == Readiness.Pending;
            _failed = () => BodyReadiness() == Readiness.Failed;
            _body = Body;
            _demand = Demand;
            _demandTracked = DemandTracked;
            _retry = Retry;
            _retryAll = RetryAll;
            _clampChip = () => { if (_chip.Peek() >= _facetCount) _chip.Value = 0; };
            _selectPlaylists = () => SelectFacet(SearchFacet.Playlists);
            _selectArtists = () => SelectFacet(SearchFacet.Artists);
        }

        public override Element Render()
        {
            var p = UseProps<PageProps>();
            uint scopeEpoch = Entities.ScopeEpoch.Value;          // FIRST: a scope switch re-points every table below
            var scope = Entities.Current;
            Subscribe(scope);
            var overlay = UseContext(Overlay.Service);
            string scrollScope = UseContext(Shell.PageScrollScope);
            _sink = UseContext(PageChromeSink.Context);
            bool local = LocalSearch.ActiveNow;                    // tracked: a connectivity change re-binds the other set of rows

            if (!ReferenceEquals(_scope, scope) || !string.Equals(_query, p.Query, StringComparison.Ordinal) || local != _local)
            {
                _scope = scope;
                _query = p.Query;
                _local = local;
                _echo = p.Query.ToLowerInvariant();
                _all = p.Query.Length == 0 ? default : Entities.Search(p.Query.AsSpan(), SearchFacet.All, local);
                _origin = p.Query.Length == 0 ? null : new Shell.NavOrigin(p.Query, Shell.Parse("search".AsSpan(), p.Query.AsSpan()));
                _hadChips = false;
                _bodyAnswered = false;
            }
            _ctx = new HitContext(_query, _origin, overlay);

            // The facet list: the All row's chip strip once it has ever landed; before that, the lone All tab (behind the
            // eleven-pill skeleton while the first answer is pending).
            bool chips = _all.IsValid && _all.Knows(SearchFields.Chips);
            _hadChips |= chips;
            if (chips) _facetCount = Math.Max(1, _all.FacetsFrom(_facets));
            else if (!_hadChips) { _facets[0] = SearchFacet.All; _facetCount = 1; }

            int chip = _chip.Value;
            UseEffect(_clampChip, _facetCount);
            _facet = (uint)chip < (uint)_facetCount ? _facets[chip] : SearchFacet.All;
            _row = _facet is SearchFacet.All or SearchFacet.Genres || _query.Length == 0 ? _all : Entities.Search(_query.AsSpan(), _facet, _local);

            UseEffect(_demand, DepKey.From(_row.Slot, (int)scopeEpoch));
            UseEffect(_demandTracked);

            bool slide = Slides(_slideArmed, _prevChip, chip);
            bool forward = chip > _prevChip;
            _prevChip = chip;
            _slideArmed = true;

            string scrollKey = scrollScope + "search:" + ((int)_facet).ToString(CultureInfo.InvariantCulture);
            bool vacant = !_all.IsValid;
            bool skeletal = true;
            SearchTab[] tabs = Array.Empty<SearchTab>();
            int selected = 0;
            if (!vacant)
            {
                var allReady = ReadinessOf(_all, SearchFields.Chips);
                // The tabs arrive WITH the first result, not a beat before it: the chip row stays skeletal until the body has
                // answered once for this query (Search.ChipRowSkeletal). The view keys both rows so the swap is a mount, not an
                // in-place patch.
                _bodyAnswered |= BodyReadiness() != Readiness.Pending;
                skeletal = ChipRowSkeletal(_hadChips, allReady == Readiness.Pending, _bodyAnswered);
                tabs = skeletal ? Array.Empty<SearchTab>() : TabsOf(_all, _facets.AsSpan(0, _facetCount));
                selected = Math.Min(chip, _facetCount - 1);
            }

            // Row 2 (P5 Z5): rebuilt when a tab, a count or the selection changed; published from the effect keyed on its version.
            UpdateChrome(vacant, tabs, selected);
            UseEffect(_publishChrome, DepKey.From(_chromeVersion));

            if (vacant)
                return Slots.View(ViewKeys.SearchPage, PropsOf(vacant: true, echo: "", chipsSkeletal: true, tabs: Array.Empty<SearchTab>(),
                                                              selected: 0, SearchSlide.None, scrollKey));

            return Slots.View(ViewKeys.SearchPage, PropsOf(vacant: false, _echo, skeletal, tabs, selected,
                                                          slide ? (forward ? SearchSlide.Forward : SearchSlide.Back) : SearchSlide.None, scrollKey));
        }

        /// <summary>The row-2 views' id of a facet (a node key, never the label).</summary>
        public static string ChromeIdOf(SearchFacet facet) => facet.ToString().ToLowerInvariant();

        /// <summary>Rebuild row 2 when what it shows changed: the lone All tab while the strip is skeletal, one view per tab otherwise (its count
        /// beside it when it wears one), none for a vacant query.</summary>
        void UpdateChrome(bool vacant, SearchTab[] tabs, int selected)
        {
            long sig = vacant ? -1L : 17L + selected;
            for (int i = 0; i < tabs.Length; i++) sig = sig * 31L + ((long)tabs[i].Facet << 32) + tabs[i].Count;
            if (sig == _chromeSig && (_chromeRow is not null || vacant)) return;
            _chromeSig = sig;
            _chromeVersion++;
            if (vacant) { _chromeRow = null; return; }
            PageView[] views;
            if (tabs.Length == 0)
                views = [new PageView(ChromeIdOf(SearchFacet.All), Loc.Get(FacetNameKey(SearchFacet.All)), Current: true, _selectors[0])];
            else
            {
                views = new PageView[tabs.Length];
                for (int i = 0; i < views.Length; i++)
                {
                    var tab = tabs[i];
                    views[i] = new PageView(ChromeIdOf(tab.Facet), Loc.Get(FacetNameKey(tab.Facet)), Current: i == selected, _selectors[i],
                                            tab.Count > 0 ? tab.Count : null);
                }
            }
            _chromeRow = new PageChromeRow(views, []);
        }

        SearchPageProps PropsOf(bool vacant, string echo, bool chipsSkeletal, IReadOnlyList<SearchTab> tabs, int selected, SearchSlide slide, string scrollKey)
            => new()
            {
                Vacant = vacant, Echo = echo, ChipsSkeletal = chipsSkeletal, Tabs = tabs, Selected = selected, Selectors = _selectors,
                Facet = _facet, Slide = slide, ScrollKey = scrollKey,
                Pending = _pending, Failed = _failed, Body = _body,
                Retry = _retry, RetryAll = _retryAll, SelectPlaylists = _selectPlaylists, ColsFor = _colsFor, SelectArtists = _selectArtists,
            };

        /// <summary>The facet strip over the All row's chip strip: server rank first, All always first, counts omitted for
        /// All and for 0 (W3).</summary>
        static SearchTab[] TabsOf(Search all, ReadOnlySpan<SearchFacet> facets)
        {
            var tabs = new SearchTab[facets.Length];
            for (int i = 0; i < facets.Length; i++)
            {
                var f = facets[i];
                int count = f == SearchFacet.All ? 0 : FacetCount(all.RawTotalOf(f), LocalCountOf(all, f));
                tabs[i] = new SearchTab(f, count);
            }
            return tabs;
        }

        /// <summary>Every table the page paints from: a hydrating hit row, a landed page, a genre tile.</summary>
        static void Subscribe(Scope scope)
        {
            _ = scope.Searches.Changed.Value;
            var e = scope.Edges;
            _ = e.SearchResult.Changed.Value;
            _ = e.SearchGenres.Changed.Value;
            _ = e.SearchRelated.Changed.Value;
            _ = e.SearchHits.Changed.Value;
            _ = scope.Tracks.Changed.Value;
            _ = scope.Albums.Changed.Value;
            _ = scope.Artists.Changed.Value;
            _ = scope.Playlists.Changed.Value;
            _ = scope.Shows.Changed.Value;
            _ = scope.Episodes.Changed.Value;
            _ = scope.Users.Changed.Value;
            _ = scope.Browses.Changed.Value;
        }

        // ── readiness ───────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The four answers a group of a search row can give (file header): the store's total state, tracked.</summary>
        static Readiness ReadinessOf(Search s, SearchFields group)
        {
            if (!s.IsValid) return Readiness.Pending;
            return Entities.Current.Searches.Observe(s.Slot, (uint)group) switch
            {
                GroupState.Known => Readiness.Ready,
                GroupState.Failed => Readiness.Failed,
                GroupState.Absent => Readiness.Concluded,
                _ => Readiness.Pending,
            };
        }

        Readiness BodyReadiness()
        {
            _ = Entities.ScopeEpoch.Value;
            Subscribe(Entities.Current);
            return _facet == SearchFacet.Genres
                ? ReadinessOf(_all, SearchFields.Genres)
                : ReadinessOf(_row, SearchFields.Results);
        }

        // ── the facet dispatch (§1.1 ResultsFor) ────────────────────────────────────────────────────────────────────

        SearchBodyModel Body()
        {
            var r = BodyReadiness();
            var ctx = _ctx;
            var row = _row;
            SearchBodyModel Of(SearchBodyKind kind) => new() { Kind = kind, Facet = _facet, Hits = ctx };
            if (r == Readiness.Pending) return Of(SearchBodyKind.Pending);
            if (r == Readiness.Concluded && _facet != SearchFacet.All) return Of(SearchBodyKind.Empty);
            switch (_facet)
            {
                case SearchFacet.All:
                    return AllBody(in ctx);
                case SearchFacet.Genres:
                    return Of(SearchBodyKind.Genres) with { Genres = GenreTiles(_all, _origin) };
                case SearchFacet.Tracks:
                    return row.ResultCount == 0 ? Of(SearchBodyKind.Empty) : Of(SearchBodyKind.Songs) with { Rows = HitsOf(row) };
                case SearchFacet.Albums or SearchFacet.Playlists:
                    return row.ResultCount == 0 ? Of(SearchBodyKind.Empty) : Of(SearchBodyKind.FacetGrid) with { Row = row };
                case SearchFacet.Artists or SearchFacet.Podcasts or SearchFacet.Episodes or SearchFacet.Profiles:
                    return Of(SearchBodyKind.Rows) with { Rows = HitsOf(row) };
                // Audiobook and author hits have no table in 0.3 (reported): the facet is its own empty sentence.
                default:
                    return Of(SearchBodyKind.Empty);
            }
        }

        /// <summary>A row's hits in server order, holes dropped, each with its chrome flags.</summary>
        static List<HitItem> HitsOf(Search row)
        {
            int n = row.ResultCount;
            var items = new List<HitItem>(n);
            for (int i = 0; i < n; i++)
            {
                var hit = row.ResultRef(i);
                if (!hit.IsNone) items.Add(new HitItem(hit, VersionOf(hit), row.FlagsOf(hit)));
            }
            return items;
        }

        /// <summary>The All tab (W1): the Top Result and Best matches off the ranked list — or, for an answer that carried
        /// none, the fallback interleave — then the playlist rail, the genre links and the related queries.</summary>
        SearchBodyModel AllBody(in HitContext ctx)
        {
            var all = _all;
            int n = all.ResultCount;
            EntityRef hero = default;
            HitItem? top = null;
            List<HitItem>? best = null;
            IReadOnlyList<FallbackHit>? fallback = null;
            bool collected = (all.RowFlags & SearchRowFlags.Collected) != 0;
            if (n > 0 && !collected)
            {
                hero = all.ResultRef(0);
                top = new HitItem(hero, VersionOf(hero), all.FlagsOf(hero));
                if (n > 1)
                {
                    best = new List<HitItem>(n - 1);
                    for (int i = 1; i < n; i++)
                    {
                        var h = all.ResultRef(i);
                        if (!h.IsNone) best.Add(new HitItem(h, VersionOf(h), all.FlagsOf(h)));
                    }
                }
            }
            else if (n > 0) fallback = FallbackList(all);

            var genreState = SectionOf(ReadinessOf(_all, SearchFields.Genres));
            var relatedState = SectionOf(ReadinessOf(_all, SearchFields.Related));
            return new SearchBodyModel
            {
                Kind = SearchBodyKind.All, Facet = SearchFacet.All, Hits = ctx,
                Hero = top, Best = best, Fallback = fallback,
                Rail = RailItems(all, hero),
                ArtistRail = ArtistRailItems(all, hero),
                GenreState = genreState,
                Genres = genreState == SearchSection.Ready ? GenreTiles(_all, _origin) : Array.Empty<BrowseTileModel>(),
                RelatedState = relatedState,
                Related = relatedState == SearchSection.Ready ? RelatedOf(_all, _query) : Array.Empty<string>(),
            };
        }

        /// <summary>A readiness as the All tab's section state: a section not asked yet, or still out, is Pending.</summary>
        static SearchSection SectionOf(Readiness r) => r switch
        {
            Readiness.Ready => SearchSection.Ready,
            Readiness.Failed => SearchSection.Failed,
            Readiness.Concluded => SearchSection.Concluded,
            _ => SearchSection.Pending,
        };

        /// <summary>0.2.9's no-top-hits list: the pure interleave (<see cref="FallbackRows"/>) over the collected hits.</summary>
        static List<FallbackHit> FallbackList(Search all)
        {
            int n = all.ResultCount;
            var tracks = new List<EntityRef>(n);
            var artists = new List<EntityRef>(n);
            var albums = new List<EntityRef>(n);
            var playlists = new List<EntityRef>(n);
            for (int i = 0; i < n; i++)
            {
                var h = all.ResultRef(i);
                switch (h.Kind)
                {
                    case EntityKind.Track: tracks.Add(h); break;
                    case EntityKind.Artist: artists.Add(h); break;
                    case EntityKind.Album: albums.Add(h); break;
                    case EntityKind.Playlist or EntityKind.Collection: playlists.Add(h); break;
                }
            }
            Span<FallbackRow> plan = stackalloc FallbackRow[FallbackMaxRows];
            int m = FallbackRows(tracks.Count, artists.Count, albums.Count, playlists.Count, plan);
            var rows = new List<FallbackHit>(m);
            for (int i = 0; i < m; i++)
            {
                var list = plan[i].Facet switch
                {
                    SearchFacet.Tracks => tracks,
                    SearchFacet.Artists => artists,
                    SearchFacet.Albums => albums,
                    _ => playlists,
                };
                var hit = list[plan[i].Index];
                rows.Add(new FallbackHit(new HitItem(hit, VersionOf(hit), all.FlagsOf(hit)), plan[i].Large));
            }
            return rows;
        }

        /// <summary>The rail: the ranked hits' playlists, then the Playlists facet's own list when it has landed.</summary>
        List<HitItem> RailItems(Search all, EntityRef hero)
        {
            int n = all.ResultCount;
            var hits = new EntityRef[n];
            for (int i = 0; i < n; i++) hits[i] = all.ResultRef(i);
            var facetRow = Entities.Search(_query.AsSpan(), SearchFacet.Playlists, _local);
            ReadOnlySpan<int> own = facetRow.Knows(SearchFields.Results) ? facetRow.ResultSlots : default;
            var slots = new int[n + own.Length];
            int m = PlaylistShelfItems(hits, own, hero, slots);
            var playlists = Entities.Current.Playlists;
            var items = new List<HitItem>(m);
            for (int i = 0; i < m; i++)
                items.Add(new HitItem(new EntityRef(EntityKind.Playlist, slots[i]), playlists.Version[slots[i]], SearchHitFlags.None));
            return items;
        }

        /// <summary>The artist rail: the ranked hits' artists, then the Artists facet's own list when it has landed (the playlist rail's rule).</summary>
        List<HitItem> ArtistRailItems(Search all, EntityRef hero)
        {
            int n = all.ResultCount;
            var hits = new EntityRef[n];
            for (int i = 0; i < n; i++) hits[i] = all.ResultRef(i);
            var facetRow = Entities.Search(_query.AsSpan(), SearchFacet.Artists, _local);
            ReadOnlySpan<int> own = facetRow.Knows(SearchFields.Results) ? facetRow.ResultSlots : default;
            var slots = new int[n + own.Length];
            int m = ArtistShelfItems(hits, own, hero, slots);
            var artists = Entities.Current.Artists;
            var items = new List<HitItem>(m);
            for (int i = 0; i < m; i++)
                items.Add(new HitItem(new EntityRef(EntityKind.Artist, slots[i]), artists.Version[slots[i]], SearchHitFlags.None));
            return items;
        }

        static uint VersionOf(EntityRef hit) => hit.Table is { } t && (uint)hit.Slot < (uint)t.Count ? t.Version[hit.Slot] : 0u;

        /// <summary>The genre tiles as browse-category tile models: each opens its browse page (or a re-committed search on its name)
        /// carrying the search LOOKUP origin (<see cref="OpenGenre"/>). An empty list draws nothing (parity 38).</summary>
        static BrowseTileModel[] GenreTiles(Search all, Shell.NavOrigin? origin)
        {
            var slots = all.GenreSlots;
            var models = new BrowseTileModel[slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                var node = new Browse(slots[i]);
                string uri = node.Id.Text;
                string name = Entities.Strings.Resolve(node.TitleId);
                models[i] = new BrowseTileModel(name, uri, null, null, () => OpenGenre(uri, name, origin));
            }
            return models;
        }

        /// <summary>The related queries (server order) with the typed query dropped (parity 27-28).</summary>
        static List<string> RelatedOf(Search all, string typed)
        {
            var related = all.Related;
            var queries = new List<string>(related.Length);
            for (int i = 0; i < related.Length; i++)
            {
                string q = Entities.Strings.Resolve(related[i].Query);
                if (KeepsRelated(q, typed)) queries.Add(q);
            }
            return queries;
        }

        // ── columns, facet selection ────────────────────────────────────────────────────────────────────────────────

        int ColsNow(float w)
        {
            int cols = ColsFor(w, _cols, _colsInit);
            _cols = cols;
            _colsInit = true;
            return cols;
        }

        void SelectFacet(SearchFacet facet)
        {
            for (int i = 0; i < _facetCount; i++)
                if (_facets[i] == facet) { _chip.Value = i; return; }
        }

        // ── demand ──────────────────────────────────────────────────────────────────────────────────────────────────

        void Demand()
        {
            if (!_all.IsValid) return;
            Entities.Ensure(_all, SearchFields.All);
            if (_facet is not (SearchFacet.All or SearchFacet.Genres) && _row.IsValid) Entities.Ensure(_row, SearchFields.Results);
        }

        void DemandTracked()
        {
            _ = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            _ = scope.Searches.Changed.Value;
            _ = scope.Edges.SearchResult.Changed.Value;
            if (!_all.IsValid) return;
            EnsureHits(_all);
            if (_row != _all && _row.IsValid)
            {
                EnsureHits(_row);
                if (IsGridFacet(_facet) && KeepsPaging(_row.ResultState, _row.ResultCount))
                    Entities.EnsureEdge(FetchEdge.SearchResults, _row.Slot, _row.ResultCount);
            }
        }

        /// <summary>One batched ensure per kind for a row's hits.</summary>
        void EnsureHits(Search row)
        {
            var slots = row.ResultSlots;
            var kinds = row.ResultKinds;
            int n = Math.Min(slots.Length, kinds.Length);
            if (n == 0) return;
            if (_hitScratch.Length < n) _hitScratch = new int[Math.Max(n, _hitScratch.Length * 2)];
            foreach (var (kind, wanted) in s_hitGroups)
            {
                int m = 0;
                for (int i = 0; i < n; i++)
                    if (kinds[i].Kind == kind && slots[i] > Table.None) _hitScratch[m++] = slots[i];
                if (m > 0 && Entities.TableFor(kind) is { } table) Entities.Ensure(table, _hitScratch.AsSpan(0, m), wanted);
            }
        }

        /// <summary>Retry the facet body: re-ask what a terminal failure un-asked (the re-ask clears the failure and publishes,
        /// so the vacancy gives way to the shimmer on the next frame).</summary>
        void Retry()
        {
            if (_facet is SearchFacet.All or SearchFacet.Genres) { RetryAll(); return; }
            if (!_row.IsValid) return;
            Entities.Ensure(_row, SearchFields.Results);
        }

        void RetryAll()
        {
            if (!_all.IsValid) return;
            Entities.Ensure(_all, SearchFields.All);
        }
    }
}
