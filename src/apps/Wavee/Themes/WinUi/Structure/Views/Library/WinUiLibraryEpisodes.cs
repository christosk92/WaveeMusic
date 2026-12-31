// ── Themes/WinUi/Structure/Views/Library/WinUiLibraryEpisodes.cs — Library > Podcasts > Your Episodes (owner, 2026-12-30: "album head") ──────────────
//
// `ViewKeys.LibrarySavedEpisodes` in WinUI: the saved episodes of every show as the rows a picked show has (`WinUiLibraryRows.cs`), each with its cover
// and its show's name, where they were a track table. Classic keeps the table, Zune its feed.
//
//   SkelRegionEl (pending until the list is known and its first names have come; the shimmer is this list over placeholder rows)
//   └─ the filter ("All · 9 | Unplayed · 6 | In progress · 2") and the order, over ONE virtualised list:
//      ├─ a group's head: "Continue listening 2", "This week 2", "Earlier 5"
//      ├─ a row: the disc · the cover · the title over the show's name (a link) and what sets the episode apart · the date · the length · "..."
//      │        a narrow page instead: one line of all of it under the title
//      └─ the foot
//
// WHERE A ROW STANDS (`PageHost.PlaceOf`): Continue listening holds what is in progress, last listened first; the rest stand by date. The one episode that does
// not move is the one just started here: the row whose button was pressed stays under the pointer until the filter or the order changes or the page is
// opened again. Everything else (saved or removed elsewhere, finished, marked as played) moves at once, and is seen to: `EpisodeList.OnChanged`.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using Glide = Wavee.Design.Membership;
using K = Wavee.Themes.WinUi.WinUiLibraryPaneKit;
using P = Wavee.Themes.WinUi.WinUiLibraryPaneRules;
using Row = Wavee.Themes.WinUi.WinUiLibraryRow;
using When = Wavee.Track.MembershipWindow;
using Words = Wavee.Themes.WinUi.WinUiLibraryRowWords;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's Your Episodes.</summary>
internal static class WinUiLibraryEpisodes
{
    public static Element Template(LibrarySavedEpisodesProps p, in ViewContext ctx) => Embed.Comp(p, static () => new PageHost());

    // ══ 1. THE LIST AS DATA ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What a list item is. The values are its recycle pools.</summary>
    enum SlotKind : byte { Head, Row, NoMatch, Foot }

    enum Group : byte { Continue, Week, Earlier }

    /// <summary>One list item: a group's head with its count, or an episode. Equal while nothing of it changed, so an unchanged row never re-renders.</summary>
    sealed record Slot(SlotKind Kind, Group Group, int Count, LibraryEpisodeRow Row)
    {
        /// <summary>No episode: what an item that is not a row carries, and what a recycled row reads for a moment as the list gets shorter.</summary>
        static readonly LibraryEpisodeRow s_none = new("", "", "", "", "", "", 0, 0, false);

        public static readonly Slot NoMatch = new(SlotKind.NoMatch, Group.Earlier, 0, s_none), Foot = new(SlotKind.Foot, Group.Earlier, 0, s_none);
        public static Slot Head(Group group, int count) => new(SlotKind.Head, group, count, s_none);
        public static Slot Of(Group group, in LibraryEpisodeRow row) => new(SlotKind.Row, group, 0, row);

        static readonly string[] s_heads = ["head:continue", "head:week", "head:earlier"];

        /// <summary>Which item it is, across two lists.</summary>
        public string Key => Kind switch { SlotKind.Row => Row.Uri, SlotKind.Head => s_heads[(int)Group], SlotKind.NoMatch => "no-match", _ => "foot" };

        public float Height => Kind switch { SlotKind.Row => P.RowPitch, SlotKind.Head => P.GroupH, SlotKind.NoMatch => P.EmptyH, _ => P.FootH };
    }

    /// <summary>What the reader asked of the list: a change of the first two is a new cut of it, a new visit arranges it anew.</summary>
    readonly record struct Asked(PodcastFilter Filter, bool OldestFirst, int Visit);

    /// <summary>The items in order, and where each stands.</summary>
    sealed class Listing(Asked by, Slot[] slots)
    {
        readonly float[] _tops = TopsOf(slots);
        Dictionary<string, int>? _at;

        public Asked By => by;
        public Slot[] Slots => slots;
        public int Count => slots.Length;
        public float Height => _tops[^1];
        public float Top(int i) => _tops[i];

        public int IndexOf(string key)
        {
            if (_at is null)
            {
                _at = new Dictionary<string, int>(slots.Length);
                for (int i = 0; i < slots.Length; i++) _at.TryAdd(slots[i].Key, i);
            }
            return _at.GetValueOrDefault(key, -1);
        }

        static float[] TopsOf(Slot[] slots)
        {
            var tops = new float[slots.Length + 1];
            for (int i = 0; i < slots.Length; i++) tops[i + 1] = tops[i] + slots[i].Height;
            return tops;
        }
    }

    /// <summary>How many the filter's three words would show.</summary>
    readonly record struct Counts(int All, int Unplayed, int InProgress);

    static PodcastRowState StateOf(in LibraryEpisodeRow r)
        => r.Episode?.State ?? r.Status switch { 1 => PodcastRowState.InProgress, 2 => PodcastRowState.Played, _ => PodcastRowState.Unplayed };

    static bool Fits(PodcastFilter filter, PodcastRowState state) => filter switch
    {
        PodcastFilter.Unplayed => state is PodcastRowState.New or PodcastRowState.Unplayed,
        PodcastFilter.InProgress => state == PodcastRowState.InProgress,
        _ => true,
    };

    static Counts CountOf(LibraryEpisodesFeed feed)
    {
        int all = 0, unplayed = 0, going = 0;
        foreach (var row in feed.Rows)
        {
            if (row.Load == PodcastLoad.Pending) continue;
            var state = StateOf(in row);
            all++;
            if (Fits(PodcastFilter.Unplayed, state)) unplayed++;
            if (Fits(PodcastFilter.InProgress, state)) going++;
        }
        return new Counts(all, unplayed, going);
    }

    // ── the loading state ──

    static readonly Listing s_seed = Seed();

    static Listing Seed()
    {
        var slots = new Slot[P.SeedEpisodes + 1];
        slots[0] = Slot.Head(Group.Week, P.SeedEpisodes);
        for (int i = 0; i < P.SeedEpisodes; i++)
        {
            string id = "seed:" + i;
            slots[i + 1] = Slot.Of(Group.Week, new LibraryEpisodeRow(id, "", "Podcast title", "", "", "", 0, 1, false)   // loc-allow: skeleton shimmer seed — the words only size the bars
            {
                Episode = new PodcastEpisodeVm(id, "Episode title for a placeholder row", "", 0, false, "12 Nov", 0, "1 hr 10 min",   // loc-allow: skeleton shimmer seed
                    "", 0f, PodcastRowState.Unplayed, false, false, false, true, 0, false, null),
                Load = PodcastLoad.Ready,
            });
        }
        return new Listing(default, slots);
    }

    // ══ 2. THE PAGE ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    sealed class PageHost : Component
    {
        /// <summary>Where a row stands: its state and when it was last listened to, as the list last took them.</summary>
        readonly record struct Place(PodcastRowState State, int PlayedAt);

        LibrarySavedEpisodesProps _p = null!;
        readonly Signal<LibrarySavedEpisodesProps?> _props = new(null);   // what the memos read: a new record from the host runs them again
        readonly Signal<int> _filter = new(0), _visit = new(0);
        readonly Dictionary<string, Place> _places = new();
        readonly HashSet<string> _started = [];
        Memo<LibraryEpisodesFeed>? _feed;
        Memo<Listing>? _listing;
        Memo<Counts>? _counts;
        Memo<bool>? _none;
        Listing? _last;
        EpisodeList? _live, _shim;
        Func<LibraryEpisodesFeed>? _feedOf;
        Func<Listing>? _arrange;
        Func<Counts>? _countsOf;
        Func<bool>? _noneOf, _pending, _failed;
        Func<Element>? _content, _shimmer, _onFailed;
        Action? _returned;

        // What every slot reads beside its item: written by this render, so a crossing re-pads the slots in place.
        public readonly Signal<WinUiLibraryPaneLayout> Lay = new(WinUiLibraryPaneTiers.Of(default));
        public readonly Signal<float> Trail = new(0f);
        public readonly ScrollHandle Scroll = new();
        public readonly WinUiLibraryRowReach Reach;
        /// <summary>How wide the page is, and a narrow row's words (NaN until they stood once): what the filter and a row's line have room to say.</summary>
        public readonly Signal<float> PageW = new(float.NaN), WordsW = new(float.NaN);
        public readonly Action<RectF> WordsSized;
        readonly Action<RectF> _sized;

        public PageHost()
        {
            Reach = new WinUiLibraryRowReach(Scroll);
            _sized = r => PageW.SetIfChanged(MathF.Floor(r.W));
            WordsSized = r => WordsW.SetIfChanged(MathF.Floor(r.W));
        }

        public LibrarySavedEpisodesProps Props => _p;
        public Signal<int> Filter => _filter;
        public Signal<bool>? Order => _p.OldestFirst?.Invoke();
        public IReadSignal<Counts> Counts => _counts!;
        public IReadSignal<bool> None => _none!;

        public override Element Render()
        {
            _p = UseProps<LibrarySavedEpisodesProps>();
            _props.SetIfChanged(_p);
            var facts = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal)).Value.Tiers;
            Lay.SetIfChanged(WinUiLibraryPaneTiers.Of(in facts));
            Trail.SetIfChanged(WinUiTiers.InsetOf(in facts));
            (Reach.Scene, Reach.Input) = (Context.Scene, UseContext(InputHooks.Current));
            _returned ??= () => _visit.Value = _visit.Peek() + 1;
            UseActivation(onActivated: _returned);

            _feedOf ??= () => _props.Value?.Feed?.Invoke() ?? new LibraryEpisodesFeed([], 0) { Load = PodcastLoad.Pending };
            _feed = UseComputed(_feedOf);
            _arrange ??= Arrange;
            _listing = UseComputed(_arrange);
            _countsOf ??= () => CountOf(_feed!.Value);
            _counts = UseComputed(_countsOf);
            _noneOf ??= () => _feed!.Value.Rows.Count == 0;
            _none = UseComputed(_noneOf);

            _live ??= new EpisodeList(this, _listing, live: true);
            _shim ??= new EpisodeList(this, new Signal<Listing>(s_seed), live: false);
            // Once an episode has a name the list stands: one whose name is still on its way joins it when it has come.
            _pending ??= () => _props.Value is not { Pending: false } || _feed!.Value is var f && (f.Load == PodcastLoad.Pending || f.Rows.Count > 0 && _counts!.Value.All == 0);
            _failed ??= () => _props.Value is { Failed: true } || _feed!.Value.Load == PodcastLoad.Failed;
            _content ??= () => Embed.Comp(() => new Body(this));
            _shimmer ??= () => Page(_shim!);
            _onFailed ??= () => Controls.Vacancy(Controls.VacancyVoice.Error, Controls.VacancyScale.Compact, onAction: () => _p.Retry?.Invoke());
            return new BoxEl
            {
                Key = "lib-saved", Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true, OnBoundsChanged = _sized,
                Children =
                [
                    new SkelRegionEl(_pending, _failed, _content, _shimmer, _onFailed, SkelReveal.FadeOnly, SkeletonStyle.Default with { DeriveComponents = true },
                        Group: null, SmoothResize: false),
                ],
            };
        }

        /// <summary>The filter and the order over the list.</summary>
        public Element Page(EpisodeList list) => new BoxEl
        {
            Key = "lib-saved:page", Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f,
            Children = [Embed.Comp(() => new Tools(this, list.Live)) with { Key = "lib-saved:tools" }, list.Create()],
        };

        /// <summary>The page with its rows, or the line that says there are none.</summary>
        sealed class Body(PageHost host) : Component
        {
            public override Element Render() => new BoxEl
            {
                Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f,
                Children =
                [
                    !host.None.Value ? host.Page(host._live!) with { Exit = WinUiDiscoveryMotion.SwapFade, Transition = WinUiDiscoveryMotion.SwapFadeMotion }
                        : new BoxEl
                        {
                            Key = "lib-saved:none", Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f,
                            Enter = WinUiDiscoveryMotion.SwapFadeAfterExit, Transition = WinUiDiscoveryMotion.SwapFadeMotion,
                            Children =
                            [
                                Controls.Vacancy(Controls.VacancyVoice.Empty, Controls.VacancyScale.Compact, Loc.Get(Strings.Podcast.SavedEmpty),
                                    Loc.Get(Strings.Podcast.Reader.SavedEmpty)),
                            ],
                        },
                ],
            };
        }

        // ── where each row stands ──

        Listing Arrange()
        {
            var by = new Asked((PodcastFilter)_filter.Value, Order?.Value ?? false, _visit.Value);
            var feed = _feed!.Value;
            if (_last is null || _last.By != by) { _places.Clear(); _started.Clear(); }

            var going = new List<(int PlayedAt, LibraryEpisodeRow Row)>();
            List<LibraryEpisodeRow> week = [], earlier = [];
            foreach (var row in feed.Rows)   // newest first
            {
                if (row.Load == PodcastLoad.Pending) continue;
                var place = PlaceOf(in row);
                if (!Fits(by.Filter, place.State)) continue;
                if (place.State == PodcastRowState.InProgress) going.Add((place.PlayedAt, row));
                else (row.Bucket <= 1 ? week : earlier).Add(row);
            }
            if (by.OldestFirst) { week.Reverse(); earlier.Reverse(); }

            var slots = new List<Slot>(feed.Rows.Count + 4);
            Add(Group.Continue, [.. going.OrderByDescending(static x => x.PlayedAt).Select(static x => x.Row)]);   // stable: the newest first among those of an unknown time
            if (by.OldestFirst) { Add(Group.Earlier, earlier); Add(Group.Week, week); }
            else { Add(Group.Week, week); Add(Group.Earlier, earlier); }
            if (slots.Count == 0) slots.Add(Slot.NoMatch);
            slots.Add(Slot.Foot);

            // The same list again is the same object, so nothing under it hears of a change that is none.
            if (_last is not null && _last.By == by && _last.Slots.AsSpan().SequenceEqual([.. slots])) return _last;
            return _last = new Listing(by, [.. slots]);

            void Add(Group group, List<LibraryEpisodeRow> rows)
            {
                if (rows.Count == 0) return;
                slots.Add(Slot.Head(group, rows.Count));
                foreach (var row in rows) slots.Add(Slot.Of(group, in row));
            }
        }

        /// <summary>Where <paramref name="row"/> stands now. An episode started here keeps its place while it is in progress (the file's header).</summary>
        Place PlaceOf(in LibraryEpisodeRow row)
        {
            var now = new Place(StateOf(in row), row.PlayedAt);
            bool known = _places.TryGetValue(row.Uri, out var was);
            if (row.Playing) _started.Add(row.Uri);
            if (known && now.State == PodcastRowState.InProgress && _started.Contains(row.Uri)) return was;
            _places[row.Uri] = now;
            return now;
        }
    }

    // ══ 3. THE FILTER AND THE ORDER ═════════════════════════════════════════════════════════════════════════════════════════

    sealed class Tools(PageHost host, bool live) : Component
    {
        static readonly TemplateParts s_parts = Parts();

        /// <summary>A cell is as wide as its word (the stock strip shares its width out evenly, and cuts the longer words for it); where the window is too
        /// narrow for all three they give way inside their cells.</summary>
        static TemplateParts Parts()
        {
            var parts = new TemplateParts { [Segmented.PartItem] = static cell => cell with { Grow = 0f, Shrink = 1f } };
            parts.Set<TextEl>(Segmented.PartLabel, static label => Row.Line(label) with { Shrink = 1f });
            return parts;
        }

        Action? _turn;
        Func<Said>? _fit;

        /// <summary>What the filter has room to say: a narrow window, or a language of long words, costs it the counts first and then some of its air.</summary>
        readonly record struct Said(bool Counts, bool Tight);

        Said Fit()
        {
            var lay = host.Lay.Value;
            var style = FilterStyle(lay, tight: false);
            float room = host.PageW.Value - P.Hang - host.Trail.Value - P.ToolsGap - OrderW(lay);
            return StripW(Labels(live ? host.Counts.Value : default), style) > room ? new Said(false, StripW(Labels(default), style) > room) : new Said(true, false);
        }

        static string[] Labels(Counts n) =>
        [
            WinUiChoice.Counted(Loc.Get(Strings.Podcast.Filter.All), CountText(n.All)),
            WinUiChoice.Counted(Loc.Get(Strings.Podcast.Filter.Unplayed), CountText(n.Unplayed)),
            WinUiChoice.Counted(Loc.Get(Strings.Podcast.Filter.InProgress), CountText(n.InProgress)),
        ];

        static float StripW(string[] labels, Segmented.Style style)
        {
            float w = 2f * P.FilterPad;
            foreach (string label in labels) w += MathF.Max(style.ItemMinWidth, Controls.NaturalWidth(label, Body(label)) + style.ItemPadding.Left + style.ItemPadding.Right);
            return w;
        }

        public override Element Render()
        {
            var lay = host.Lay.Value;
            float trail = host.Trail.Value;
            var said = UseComputed(_fit ??= Fit).Value;
            string[] labels = Labels(live && said.Counts ? host.Counts.Value : default);
            Element filter = Segmented.Create([new SegmentedItem(labels[0]), new SegmentedItem(labels[1]), new SegmentedItem(labels[2])],
                live ? host.Filter : null, options: new Segmented.SegmentedOptions { Style = FilterStyle(lay, said.Tight), Parts = s_parts });

            var kids = new List<Element>(2)
            {
                // The filter takes the room it needs and gives way first; the order keeps its place at the row's end.
                new BoxEl
                {
                    Key = "lib-saved:filter", Direction = 1, Shrink = 1f, MinWidth = 0f, Children = [live ? filter : filter.Skel(K.Plate(P.SeedFilterW, FilterH(lay), Radii.ControlAll))],
                },
            };
            if (host.Order is { } order) kids.Add(OrderOf(order, lay));
            return K.Guttered("lib-saved:row", P.Hang, trail, new BoxEl
            {
                Direction = 0, Gap = P.ToolsGap, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween, MinWidth = 0f, Height = P.ToolsTop + FilterH(lay) + P.ToolsFoot,
                Padding = new Edges4(0f, P.ToolsTop, 0f, P.ToolsFoot), Layout = WinUiDiscoveryMotion.HeightReflow,
                Children = kids.ToArray(),
            }) with { WheelTarget = host.Scroll };
        }

        static string CountText(int n) => n > 0 ? FormatCache.Int(n) : "";

        /// <summary>The strip around cells as tall as a control.</summary>
        static float FilterH(WinUiLibraryPaneLayout lay) => lay.Target + 2f * P.FilterPad;

        static Segmented.Style FilterStyle(WinUiLibraryPaneLayout lay, bool tight)
        {
            float air = tight ? P.FilterPadTight : P.FilterPadX;
            return Segmented.FluentStyle() with { Height = FilterH(lay), Padding = Edges4.All(P.FilterPad), ItemPadding = new Edges4(air, 0f, air, 0f) };
        }

        /// <summary>The order's button is as wide as the longer of its two words from the start, so a press moves nothing; the icon alone in a narrow page.</summary>
        static float OrderW(WinUiLibraryPaneLayout lay)
        {
            if (!lay.Wide) return lay.Target;
            string newest = Loc.Get(Strings.Podcast.Pages.NewestFirst), oldest = Loc.Get(Strings.Podcast.Pages.OldestFirst);
            float word = MathF.Max(Controls.NaturalWidth(newest, Body(newest)), Controls.NaturalWidth(oldest, Body(oldest)));
            return float.IsFinite(word) ? MathF.Ceiling(word) + P.ButtonChrome : 0f;
        }

        /// <summary>"Newest first" and what a press turns it to; the icon alone, under the same words, where the page is narrow.</summary>
        Element OrderOf(Signal<bool> order, WinUiLibraryPaneLayout lay)
        {
            string word = Loc.Get(order.Value ? Strings.Podcast.Pages.OldestFirst : Strings.Podcast.Pages.NewestFirst);
            _turn ??= () => { if (host.Order is { } now) now.Value = !now.Peek(); };
            Element button = lay.Wide
                ? Button.Create(word, _turn, ButtonAppearance.Subtle, glyph: Icons.Sort) with { Shrink = 0f, MinHeight = lay.Target, MinWidth = OrderW(lay) }
                : Controls.Named(Controls.IconAction(Icons.Sort, _turn, size: lay.Target), word);
            if (!live) button = button.Skel(K.Plate(lay.Wide ? P.SeedOrderW : lay.Target, lay.Target, Radii.ControlAll));
            return new BoxEl
            {
                Key = lay.Wide ? "lib-saved:order" : "lib-saved:order-icon", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f,
                Enter = WinUiDiscoveryMotion.SwapFade, Exit = WinUiDiscoveryMotion.SwapFade, Transition = WinUiDiscoveryMotion.SwapFadeMotion, Children = [button],
            };
        }
    }

    // ══ 4. THE LIST ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>One list over one listing: the live one, or the loading state's (never scrolled, never wired to the page's scroll handle).</summary>
    sealed class EpisodeList
    {
        public readonly PageHost Host;
        public readonly bool Live;
        readonly IReadSignal<Listing> _view;
        readonly BoundItemsSource<Slot> _items;
        readonly MeasuredStackVirtualLayout _extents;
        readonly Func<BoundItemScope<Slot>, Element> _template;
        readonly ItemsViewController _controller = new();
        readonly Signal<int> _moved = new(0);
        ListOptions<Slot>? _options;

        public EpisodeList(PageHost host, IReadSignal<Listing> view, bool live)
        {
            Host = host;
            Live = live;
            _view = view;
            _items = BoundItems.Project(view, static v => v.Count, static (v, i) => (uint)i < (uint)v.Count ? v.Slots[i] : Slot.Foot, Slot.Foot);
            _extents = new MeasuredStackVirtualLayout(P.RowPitch, horizontal: false, i => At(i).Height);
            _template = TemplateOf;
        }

        Slot At(int i) => _view.Peek() is var v && (uint)i < (uint)v.Count ? v.Slots[i] : Slot.Foot;

        /// <summary>Every episode the list shows, top to bottom: what plays after the one that was pressed.</summary>
        string[] Order() => [.. _view.Peek().Slots.Where(static s => s.Kind == SlotKind.Row).Select(static s => s.Row.Uri)];

        Element TemplateOf(BoundItemScope<Slot> scope) => scope.Item.Peek().Kind switch
        {
            SlotKind.Head => HeadOf(scope.Item),
            SlotKind.Row => RowOf(scope),
            SlotKind.NoMatch => new BoxEl
            {
                Key = "lib-saved:no-match", Direction = 1, Grow = 1f, Basis = 0f, Height = P.EmptyH,
                Children = [Controls.Vacancy(Controls.VacancyVoice.NoMatch, Controls.VacancyScale.Compact, Loc.Get(Strings.Podcast.NoEpisodes))],
            },
            _ => K.Foot(more: false),
        };

        /// <summary>A list's first tab stop is its first item, here a head: the focus goes on to the first of the episodes under it.</summary>
        Element HeadOf(IReadSignal<Slot> item) => new BoxEl
        {
            Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = [Embed.Comp(() => new HeadSlot(this, item))],
            OnFocusChanged = got => { if (got && Host.Reach.ByKey) _controller.FocusItem(_view.Peek().IndexOf(item.Peek().Key) + 1); },
        };

        Element RowOf(BoundItemScope<Slot> scope)
        {
            var item = scope.Item;
            var host = Host;
            var input = new WinUiLibraryRowInput(() => item.Peek().Row.Uri,
                uri => host.Props.OpenEpisode?.Invoke(uri, item.Peek().Row.Title),
                uri => host.Props.PlayFrom?.Invoke(uri, Order()),
                uri => host.Props.EpisodeMenu?.Invoke(uri),
                uri => host.Props.EpisodeDrag?.Invoke(uri));
            return input.Root(scope.Row, Embed.Comp(() => new RowSlot(this, item, input)), Reached);
        }

        void Reached(int i)
        {
            if (_view.Peek() is var v && (uint)i < (uint)v.Count) Host.Reach.Show(v.Top(i) - P.EdgeBand, v.Top(i + 1) + P.EdgeBand);
        }

        public Element Create()
        {
            _options ??= new ListOptions<Slot>
            {
                SelectionMode = ItemsSelectionMode.None, Selector = SelectorVisual.None, Grow = 1f, ContentType = i => (int)At(i).Kind,
                IsItemEnabledTyped = static (_, slot) => slot.Kind == SlotKind.Row,   // the arrow keys go from row to row, past the heads and the foot
                Scroll = new ScrollOptions { ScrollKey = Live ? "lib-saved" : null, Handle = Live ? Host.Scroll : null },
                Controller = Live ? _controller : null, OnEdgeNavigate = Live ? Host.Reach.End : null,
                Membership = Live ? new MembershipOptions { Observe = OnChanged } : null,
                Removal = Live ? new RemovalOptions { Motion = MotionTokenId.ControlFast } : null,
                Entrance = Live ? new EntranceOptions { ItemFlipFrom = FlipFrom, ItemFadeFrom = FadeFrom, ItemDelayMs = DelayOf } : null,
                Reorder = Live ? new ReorderOptions { DisplacementVersion = _moved } : null,
            };
            Element list = ItemsView.CreateBound(_items, _template, RepeatLayout.Measured(_extents), _options);
            return Live ? list with { Key = "lib-saved:list" } : list;
        }

        // ── a list that changes under the reader ──
        //
        // An episode saved or removed, finished, or a new cut of the list: what leaves fades where it stands, what stays glides to its new place, what is new
        // fades into a place that is free. The rows on screen keep their place when the change is above them; a new cut starts at its top. The times are the
        // track table's (`Design.Membership`). Under reduced motion the list changes in place.

        Listing? _shown;
        readonly Dictionary<int, float> _flips = new(), _delays = new(), _fades = new(), _exits = new();

        (float, float)? FlipFrom(int i) => _flips.TryGetValue(i, out float dy) ? (0f, dy) : null;
        (float, float)? FadeFrom(int i) => _fades.TryGetValue(i, out float delay) ? (0f, delay) : null;
        float DelayOf(int i) => _delays.GetValueOrDefault(i);

        void OnChanged()
        {
            var now = _view.Value;
            var was = _shown;
            _shown = now;
            if (was is null || ReferenceEquals(was, now)) return;

            // The items that are the same at both ends keep their measured heights; what is between them is laid out anew.
            int head = 0, tail = 0, least = Math.Min(was.Count, now.Count);
            while (head < least && was.Slots[head].Key == now.Slots[head].Key) head++;
            if (head == was.Count && head == now.Count) return;   // the same rows in the same places: their words are binds
            while (tail < least - head && was.Slots[was.Count - 1 - tail].Key == now.Slots[now.Count - 1 - tail].Key) tail++;
            _extents.Splice(head, was.Count - head - tail, now.Count - head - tail);
            if (was.By.Visit != now.By.Visit) return;             // arranged while the page was away: nobody saw the rows move

            float port = (float)Host.Scroll.Viewport, from = _controller.ScrollOffset;
            bool cut = was.By != now.By;
            float to = Math.Clamp(cut || from <= P.AtTop ? 0f : from + ShiftOf(was, now, from, port), 0f, MathF.Max(0f, now.Height - port));
            if (to != from) _controller.ScrollBy(to - from);
            Tell(was, now, from, to, port);
        }

        /// <summary>How far the rows on screen move together (the first of them whose move at least half share): the offset moves with them, so a change
        /// above them moves nothing on screen. A row that went elsewhere on its own is not followed.</summary>
        static float ShiftOf(Listing was, Listing now, float from, float port)
        {
            var moves = new List<float>();
            for (int i = 0; i < was.Count && was.Top(i) < from + port; i++)
                if (was.Top(i + 1) > from && was.Slots[i].Kind == SlotKind.Row && now.IndexOf(was.Slots[i].Key) is >= 0 and var at) moves.Add(now.Top(at) - was.Top(i));
            foreach (float move in moves)
                if (moves.Count(other => MathF.Abs(other - move) < P.Still) * 2 >= moves.Count) return move;
            return 0f;
        }

        void Tell(Listing was, Listing now, float from, float to, float port)
        {
            bool still = Design.Reduced, turned = was.By.OldestFirst != now.By.OldestFirst;
            _flips.Clear(); _delays.Clear(); _fades.Clear(); _exits.Clear();

            var steady = Steady(was, now, from, to, port, turned);

            // What leaves, top to bottom: gone from the list, or not to be seen on its way to where it stands now.
            var places = new List<(float Top, float Bottom, float Free)>();   // a place on screen, and when nothing stands in it or passes it any more
            for (int o = 0; o < was.Count && was.Top(o) < from + port; o++)
            {
                if (was.Top(o + 1) <= from || was.Slots[o].Kind == SlotKind.Foot) continue;   // the foot is air: it neither moves nor stands in a row's way
                if (steady.Contains(o)) continue;
                float delay = still ? 0f : When.ExitDelay(_exits.Count, Glide.ExitStaggerMs, Glide.ExitStaggerCap);
                _exits.Add(o, delay);
                places.Add((was.Top(o) - from, was.Top(o + 1) - from, delay + Glide.ExitMs));
            }
            float gone = still ? 0f : When.ExitEnd(_exits.Count, Glide.ExitMs, Glide.ExitStaggerMs, Glide.ExitStaggerCap);
            float start = When.GlideDelay(gone, Glide.GlideLeadBackMs);

            // What stays and moves, coming from under an edge or going out under one too; then what is new to the screen.
            var arrivals = new List<int>();
            for (int n = 0; n < now.Count && now.Top(n) < to + port + P.GlideReach; n++)
            {
                if (now.Top(n + 1) <= to - P.GlideReach || now.Slots[n].Kind == SlotKind.Foot) continue;
                int o = was.IndexOf(now.Slots[n].Key);
                float top = now.Top(n) - to;
                bool seen = Seen(top, now.Top(n + 1) - to, port, 0f);
                if (!steady.Contains(o)) { if (seen) arrivals.Add(n); continue; }
                float dy = was.Top(o) - from - top;
                if (MathF.Abs(dy) <= P.Still || !seen && !Seen(was.Top(o) - from, was.Top(o + 1) - from, port, 0f)) continue;
                _flips[n] = dy;
                if (start > 0f) _delays[n] = start;
                places.Add((top + MathF.Min(dy, 0f), top + MathF.Max(dy, 0f) + now.Slots[n].Height, start + Glide.GlideClearMs));
            }
            for (int k = 0; k < arrivals.Count; k++)
            {
                int n = arrivals[k];
                float top = now.Top(n) - to, bottom = now.Top(n + 1) - to, free = 0f;
                foreach (var place in places)
                    if (place.Top < bottom && place.Bottom > top) free = MathF.Max(free, place.Free);
                _flips[n] = -Glide.EnterRise;
                _fades[n] = still ? 0f : When.ArriveDelay(k, free, Glide.EnterStaggerMs, Glide.EnterStaggerCap);
            }

            _controller.CommitMembership(o => (uint)o < (uint)was.Count ? now.IndexOf(was.Slots[o].Key) : -1, _exits.ContainsKey, to - from,
                o => _exits.GetValueOrDefault(o), animate: !still);
            if (_flips.Count > 0 || _fades.Count > 0) _moved.Value = _moved.Peek() + 1;
        }

        /// <summary>The items (by their old index) that keep their place or glide to the new one: the same at both ends, neither end out of reach, and passing no
        /// other on the way. Of those that would pass each other, the longest run that keeps its order glides; the rest fade out of the old place and into
        /// the new one, as every row does in a <paramref name="turned"/> order.</summary>
        static HashSet<int> Steady(Listing was, Listing now, float from, float to, float port, bool turned)
        {
            var kept = new List<(int Was, int Now, int Run, int Before)>();
            int last = -1;
            for (int o = 0; o < was.Count && was.Top(o) < from + port + P.GlideReach; o++)
            {
                if (now.IndexOf(was.Slots[o].Key) is not (>= 0 and var n)) continue;
                float before = was.Top(o) - from, after = now.Top(n) - to, tall = now.Slots[n].Height;
                bool reached = Seen(before, before + tall, port, P.GlideReach) && Seen(after, after + tall, port, P.GlideReach);
                if (!reached || turned && MathF.Abs(before - after) > P.Still) continue;
                int run = 1, link = -1;
                for (int k = 0; k < kept.Count; k++)
                    if (kept[k].Now < n && kept[k].Run >= run) (run, link) = (kept[k].Run + 1, k);
                kept.Add((o, n, run, link));
                if (last < 0 || run > kept[last].Run) last = kept.Count - 1;
            }
            var steady = new HashSet<int>();
            for (int k = last; k >= 0; k = kept[k].Before) steady.Add(kept[k].Was);
            return steady;
        }

        /// <summary>On screen, or less than <paramref name="reach"/> past its edge.</summary>
        static bool Seen(float top, float bottom, float port, float reach) => bottom > -reach && top < port + reach;
    }

    // ══ 5. THE SLOTS ════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A group's head: its name and how many it holds.</summary>
    sealed class HeadSlot(EpisodeList list, IReadSignal<Slot> item) : Component
    {
        public override Element Render()
        {
            var slot = item.Value;
            var (key, name) = slot.Group switch
            {
                Group.Continue => ("lib-group:continue", Strings.Library.ContinueListening),
                Group.Week => ("lib-group:week", Strings.Detail.DateGroup.ThisWeek),
                _ => ("lib-group:earlier", Strings.Detail.DateGroup.Earlier),
            };
            return K.Guttered(key, P.Hang, list.Host.Trail.Value, new BoxEl
            {
                Direction = 0, Gap = P.GroupGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Height = P.GroupH, Padding = new Edges4(0f, P.GroupTop, 0f, P.GroupFoot),
                Children =
                [
                    Row.Line(BodyStrong(Loc.Get(name))) with { Color = Tok.TextPrimary, Shrink = 1f },
                    Row.Line(Caption(FormatCache.Int(slot.Count))) with { Color = Tok.TextTertiary, Shrink = 0f },
                ],
            }) with { Grow = 1f, Basis = 0f };
        }
    }

    /// <summary>What a row's TREE depends on; its words are bound, never in here. <c>Named</c>: the show's name stands on the line.</summary>
    readonly record struct RowShape(PodcastRowState State, float Progress, bool Playing, bool Off, bool Failed, bool Named, bool Explicit, bool Transcript);

    sealed class RowSlot : Component
    {
        readonly EpisodeList _list;
        readonly IReadSignal<Slot> _item;
        readonly WinUiLibraryRowInput _input;
        readonly SpanBuffer _link = new();
        readonly Func<RowShape> _shapeOf;
        readonly Func<TextSpans> _show;
        readonly Func<string?> _cover;
        readonly Func<string> _title, _fresh, _name, _afterName, _withoutName, _left, _marks, _when, _howLong;
        readonly Action<int> _under;

        public RowSlot(EpisodeList list, IReadSignal<Slot> item, WinUiLibraryRowInput input)
        {
            _list = list;
            _item = item;
            _input = input;
            _shapeOf = ShapeOf;
            _cover = () => item.Value.Row.Cover is { Length: > 0 } url ? url : null;
            // An episode whose name did not come says so, with the way to ask again where its show would stand.
            _title = () => item.Value.Row.Episode is { } vm ? vm.ShortTitle : Loc.Get(Strings.Podcast.Pages.LockUnavailable);
            _fresh = Say(Words.Fresh);
            _name = () => item.Value.Row is { Episode: { } vm } row ? Words.NameOf(row.Show, vm) : "";
            _afterName = Say(Words.AfterName);
            _withoutName = Say(Words.WithoutName);
            _left = Say(Words.AndLeft);
            _marks = () => item.Value.Row is { Episode: { } vm } row && Words.Marks(vm) is { Length: > 0 } marks ? row.Show.Length > 0 ? P.Dot + marks : marks : "";
            _when = Say(Words.When);
            _howLong = Say(Words.HowLong);
            _show = () =>
            {
                var row = item.Value.Row;
                bool failed = row.Load == PodcastLoad.Failed;
                _link.Clear();
                _link.Add(new TextSpan(failed ? Loc.Get(Strings.Podcast.Reader.Retry) : row.Show, Color: failed ? Tok.AccentTextPrimary : Tok.TextSecondary,
                    IsLink: failed || row.ShowUri.Length > 0));
                return _link.Current;
            };
            _under = _ =>
            {
                var row = item.Peek().Row;
                if (row.Load == PodcastLoad.Failed) list.Host.Props.RetryEpisode?.Invoke(row.Uri);
                else if (row.ShowUri.Length > 0) list.Host.Props.OpenShow?.Invoke(row.ShowUri, row.Show);
            };
        }

        Func<string> Say(Func<PodcastEpisodeVm, string> words) => () => _item.Value.Row.Episode is { } vm ? words(vm) : "";

        RowShape ShapeOf()
        {
            var row = _item.Value.Row;
            if (row.Episode is not { } vm) return new RowShape(PodcastRowState.Unplayed, 0f, false, true, row.Load == PodcastLoad.Failed, false, false, false);
            return new RowShape(vm.State, vm.State == PodcastRowState.InProgress ? vm.Progress : 0f, _list.Live && row.Playing && Track.DeckPlaying.Value,
                !vm.Playable, false, row.Show.Length > 0 && (_list.Host.Lay.Value.Wide || NameFits(row.Show, vm)), vm.Explicit, vm.HasTranscript);
        }

        /// <summary>A narrow line keeps the date, the length and the time left whole; the show's name has a place on it where a few letters of it still fit.</summary>
        bool NameFits(string show, PodcastEpisodeVm vm)
        {
            var type = Caption("");
            float least = MathF.Min(Controls.NaturalWidth(show, type), P.NameLeast), beside = Controls.NaturalWidth(Words.BesideName(vm), type);
            if (vm.Explicit) beside += WinUiListRules.ExplicitBox + P.MarkGap;
            if (vm.HasTranscript) beside += P.MarkGap + P.MarkGlyph;
            return !(least + beside > _list.Host.WordsW.Value);   // NaN, not measured yet: it does
        }

        public override Element Render()
        {
            var host = _list.Host;
            var lay = host.Lay.Value;
            float trail = host.Trail.Value;
            var s = UseComputed(_shapeOf).Value;
            bool live = _list.Live;

            var words = new List<Element>(2) { Row.Title(_title, s.State == PodcastRowState.Played && !s.Playing, s.Playing) };
            if (!live) words.Add(Row.Line(Caption("")) with { Key = "lib-ep:under", Text = Prop.Of(lay.Wide ? _name : () => _name() + _afterName()) });
            else if (s.Failed) words.Add(Row.Under(false, false, Link()));
            else if (!lay.Wide) words.Add(s.Named ? Row.Under(s.Explicit, s.Transcript, Row.Meta(_fresh, _name, _afterName, _left)) : Row.Under(s.Explicit, false, Row.Meta(_fresh, _withoutName, _left)));
            else
            {
                // The show's name gives way; what sets the episode apart keeps its width.
                TextEl marks = Row.Line(Caption("")) with { Text = Prop.Of(_marks), Color = Tok.TextSecondary, Shrink = s.Named ? 0f : 1f };
                words.Add(s.Named ? Row.Under(s.Explicit, s.Transcript, Link(), marks) : Row.Under(s.Explicit, s.Transcript, marks));
            }

            Element disc = K.Disc("lib-ep:play", s.State, s.Progress, s.Playing, s.Off, lay.Disc, lay.DiscSlop, _input.Hover.Value, _input.Play);
            Element cover = new BoxEl
            {
                Key = "lib-ep:cover", Width = P.RowCover, Height = P.RowCover, Shrink = 0f,
                Children = [Controls.BoundArtwork(_cover, P.RowCover, CornerRadius4.All(P.RowCoverRadius), P.RowCoverDecode)],
            };
            Element more = K.More("lib-ep:more", _input.Menu, lay);
            if (!live)
            {
                disc = disc.Skel(K.Plate(lay.Disc, lay.Disc, CornerRadius4.All(lay.Disc / 2f)));
                cover = cover.Skel(K.Plate(P.RowCover, P.RowCover, CornerRadius4.All(P.RowCoverRadius)));
                more = more.Skeletonized(false);
            }
            var cells = new List<Element>(6)
            {
                disc, cover,
                new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, OnBoundsChanged = live && !lay.Wide ? host.WordsSized : null, Children = words.ToArray() },
            };
            if (lay.Wide)
            {
                cells.Add(Row.Column("lib-ep:when", _when, P.DateW, s.State == PodcastRowState.New));
                cells.Add(Row.Column("lib-ep:length", _howLong, P.LengthW, s.State == PodcastRowState.InProgress));
            }
            cells.Add(more);
            return _input.Plate("lib-ep", P.Hang, trail, UseContext(Overlay.Service), cells.ToArray());
        }

        /// <summary>The show's name, the way to its page (a hit on it owns the click); a failed row's "Try again".</summary>
        Element Link()
        {
            TextEl type = Caption("");
            return new SpanTextEl(Prop.Of(_show))
            {
                Size = type.Size, LineHeight = type.LineHeight, Color = Tok.TextSecondary, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MaxLines = 1,
                Shrink = 1f, MinWidth = 0f, OnSpanClick = _under,
            };
        }
    }
}
