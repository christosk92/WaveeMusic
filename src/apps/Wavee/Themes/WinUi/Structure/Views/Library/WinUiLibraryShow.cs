// ── Themes/WinUi/Structure/Views/Library/WinUiLibraryShow.cs — Library > Podcasts, a show picked (owner, 2026-12-30: "album head") ────────────────
//
// `ViewKeys.LibraryShowEpisodes` in WinUI: the show's episodes as a simple list, headed as a library album is (the column itself is `WinUiLibraryPane.cs`).
// Classic and Zune keep the bare list (`Themes/Common/CommonShowEpisodes.cs`).
//
//   ├─ [0] the head: the cover, the name, the publisher, "19 episodes · 7 to go"; Resume and what it plays; "..." and "Open show ↗"
//   ├─ [1..] a row: the disc · the title over "New · #98 · 14 Nov · 1 hr 17 min" · "..."
//   │         a wide column instead: the title over its line of description · the date · the length · "..."
//   └─ the foot (the next page's ring), or the quiet line of a show with no episodes
//
// STATE AT REST: the disc carries it (a ring, a check, the accent while it plays), the words say it again ("2 hr 22 min left", "Played", "New").
// A serial reads from its first part once all of it is here; every other show newest first, as the host hands the episodes over.
// A row's words are binds: a recycled slot that binds to another episode writes them, and re-renders only when the row's SHAPE changes
// (`WinUiLibraryRows.cs`, the row Your Episodes draws too).

using System.Collections.Immutable;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using K = Wavee.Themes.WinUi.WinUiLibraryPaneKit;
using P = Wavee.Themes.WinUi.WinUiLibraryPaneRules;
using Row = Wavee.Themes.WinUi.WinUiLibraryRow;
using Words = Wavee.Themes.WinUi.WinUiLibraryRowWords;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's library column for a podcast.</summary>
internal static class WinUiLibraryShow
{
    public static Element Template(LibraryShowEpisodesProps p, in ViewContext ctx) => Embed.Comp(p, static () => new PaneHost());

    /// <summary>What a list item is. The values are its recycle pools: a row never rebinds as the head.</summary>
    enum SlotKind : byte { Head, Row, Empty, Foot }

    /// <summary>One list item: the kind, and a row's episode.</summary>
    sealed record Slot(SlotKind Kind, PodcastEpisodeVm? Vm)
    {
        public static readonly Slot None = new(SlotKind.Foot, null), Head = new(SlotKind.Head, null), Empty = new(SlotKind.Empty, null);
    }

    // ── the words ──

    static WinUiLibraryPaneHead HeadWords(PodcastShowView v)
    {
        var h = v.Head;
        // The episodes not started yet (what the show's page counts as Unplayed), once every one is known: a page of them alone would count short.
        var l = v.Ledger;
        int toGo = l.ToGo + l.New;
        string todo = v.Load != PodcastLoad.Ready || v.HasMore ? "" : toGo > 0 ? Strings.Theme.Winui.Library.ToGo(toGo)
            : l.Played > 0 && l.InProgress == 0 ? Loc.Get(Strings.Theme.Winui.Library.AllPlayed) : "";
        return new WinUiLibraryPaneHead(h.Uri, h.ArtUrl, Words.Join(h.Kind, h.Cadence), h.Title, h.Publisher, Words.Join(h.Count, todo));
    }

    /// <summary>What the play button plays. A serial's next part is "Up next" as an episode in progress is (its button already names the part); the newest
    /// episode says what it is ("New", "Latest"). Caught up, the day the next one is likely stands alone: the page's sentence about it would be cut before it.</summary>
    static WinUiLibraryPaneUp? UpWords(PodcastSmart? s)
    {
        if (s is null) return null;
        string sub = s.Kind != PodcastSmartKind.CaughtUp ? s.Sub : s.NextOn.Length > 0 ? Strings.Theme.Winui.Library.NextAround(s.NextOn) : "";
        return new WinUiLibraryPaneUp(s.Label, s.Accent, s.Kind == PodcastSmartKind.PlayPart ? Loc.Get(Strings.Podcast.Pages.UpNext) : s.Why, s.EpisodeTitle, sub, s.Progress);
    }

    // ── the loading state ──

    static readonly WinUiLibraryPaneHead s_seedHead = new("", null, "Podcast", "Podcast title", "Publisher", "19 episodes");   // loc-allow: skeleton shimmer seed — the words only size the bars
    static readonly WinUiLibraryPaneUp s_seedUp = new("Resume", true, "Up next", "Episode title", "2 hr 22 min", -1f);   // loc-allow: skeleton shimmer seed
    static readonly PodcastShowView s_seed = Seed();

    static PodcastShowView Seed()
    {
        var rows = ImmutableArray.CreateBuilder<PodcastEpisodeVm>(P.SeedRows);
        for (int i = 0; i < P.SeedRows; i++)
            rows.Add(new PodcastEpisodeVm("seed:" + i, "Episode title for a placeholder row", "One line of what the episode is about", 0, false, "12 Nov", 0, "1 hr 10 min",   // loc-allow: skeleton shimmer seed
                "", 0f, PodcastRowState.Unplayed, false, false, false, true, 0, false, null));
        return PodcastShowView.Empty with { Episodes = rows.MoveToImmutable() };
    }

    /// <summary>One list over one view: the live one, or the loading state's (never scrolled, never wired to the column's scroll handle).</summary>
    sealed class PaneList
    {
        public readonly PaneHost Host;
        public readonly IReadSignal<PodcastShowView> View;
        public readonly bool Live;
        readonly BoundItemsSource<Slot> _items;
        readonly RepeatLayout _layout;
        readonly Func<BoundItemScope<Slot>, Element> _template;
        ListOptions<Slot>? _options;
        int _askedAt = -1;

        public PaneList(PaneHost host, IReadSignal<PodcastShowView> view, bool live)
        {
            Host = host;
            View = view;
            Live = live;
            _items = BoundItems.Project(view, CountOf, SlotAt, Slot.None);
            _layout = RepeatLayout.Extents(ExtentOf, P.RowPitch);
            _template = TemplateOf;
        }

        /// <summary>The head, then the rows (or the empty line), then the foot.</summary>
        static int CountOf(PodcastShowView v) => 2 + Math.Max(1, v.Episodes.Length);

        static Slot SlotAt(PodcastShowView v, int i)
        {
            if (i == 0) return Slot.Head;
            int n = v.Episodes.Length, k = i - 1;
            if (n == 0) return k == 0 ? Slot.Empty : Slot.None;
            // Read from the first part only once every part is here: earlier ones would otherwise land above the reader.
            if ((uint)k < (uint)n) return new Slot(SlotKind.Row, v.Episodes[v.Head.Serial && !v.HasMore ? n - 1 - k : k]);
            return Slot.None;
        }

        SlotKind KindAt(int i)
        {
            int n = View.Peek().Episodes.Length;
            return i == 0 ? SlotKind.Head : n == 0 ? i == 1 ? SlotKind.Empty : SlotKind.Foot : i <= n ? SlotKind.Row : SlotKind.Foot;
        }

        /// <summary>Every item's height, exact: the head's is its form's, the rows are one pitch.</summary>
        float ExtentOf(int i) => KindAt(i) switch
        {
            SlotKind.Head => Host.Lay.Peek().HeadH, SlotKind.Row => P.RowPitch, SlotKind.Empty => P.EmptyH, _ => P.FootH,
        };

        Element TemplateOf(BoundItemScope<Slot> scope)
        {
            var list = this;
            return scope.Item.Peek().Kind switch
            {
                SlotKind.Head => Host.HeadItem(Live),
                SlotKind.Row => RowOf(scope),
                SlotKind.Empty => new BoxEl
                {
                    Key = "lib-empty", Direction = 1, Grow = 1f, Basis = 0f, Height = P.EmptyH,
                    Children = Live ? [Controls.Vacancy(Controls.VacancyVoice.Empty, Controls.VacancyScale.Compact)] : [],
                },
                _ => Embed.Comp(() => new FootSlot(list)),
            };
        }

        Element RowOf(BoundItemScope<Slot> scope)
        {
            var item = scope.Item;
            var p = Host.Props;
            var input = new WinUiLibraryRowInput(() => item.Peek().Vm?.Id ?? "", p.Open, p.Play, p.RowMenu, p.RowDrag);
            return input.Root(scope.Row, Embed.Comp(() => new RowSlot(this, item, input)), Reached);
        }

        /// <summary>The first row brings the head with it; above any other stands the bar, and under it the air of the list's last.</summary>
        void Reached(int i)
        {
            float top = Host.Lay.Peek().HeadH + (i - 1) * P.RowPitch;
            Host.Reach.Show(i == 1 ? 0f : top - P.BarH, top + P.RowPitch + P.FootH);
        }

        public Element Create()
        {
            _options ??= new ListOptions<Slot>
            {
                SelectionMode = ItemsSelectionMode.None, Selector = SelectorVisual.None, Grow = 1f, ContentType = i => (int)KindAt(i), PersistentPrefixCount = 1,
                IsItemEnabledTyped = static (_, slot) => slot.Kind == SlotKind.Row,   // the arrow keys go from row to row, past the head and the foot
                OnVisibleRange = Live ? OnRange : null, OnEdgeNavigate = Live ? Host.Reach.End : null,
                Scroll = K.Scroll(Live ? Host.Key + ":" + Host.Props.RouteKey : null, Live ? Host.ScrollTo : null),
            };
            Element list = ItemsView.CreateBound(_items, _template, _layout, _options);
            return Live ? list with { Key = Host.Key + ":list" } : list;
        }

        /// <summary>The next page of the membership as the list's end comes into view: once per length (the ask lands as a longer list).</summary>
        void OnRange(int first, int last)
        {
            var v = View.Peek();
            int n = v.Episodes.Length;
            if (!v.HasMore || n == 0 || last < n - P.LoadAhead || _askedAt == n) return;
            _askedAt = n;
            Host.Props.LoadMore();
        }
    }

    sealed class PaneHost() : WinUiLibraryPaneHost("lib-eps")
    {
        LibraryShowEpisodesProps _p = null!;
        readonly Signal<PodcastShowView> _seedView = new(s_seed);
        PaneList? _live, _shim;

        public LibraryShowEpisodesProps Props => _p;

        public override Element Render()
        {
            _p = UseProps<LibraryShowEpisodesProps>();
            return Column();
        }

        protected override bool Pending => _p.View.Value.Load == PodcastLoad.Pending;
        protected override bool Failed => _p.View.Value.Load == PodcastLoad.Failed;
        protected override WinUiLibraryPaneHead HeadWords() => WinUiLibraryShow.HeadWords(_p.View.Value);
        protected override WinUiLibraryPaneUp? UpWords() => WinUiLibraryShow.UpWords(_p.View.Value.Smart);
        protected override Element List(bool live)
            => (live ? _live ??= new PaneList(this, _p.View, live: true) : _shim ??= new PaneList(this, _seedView, live: false)).Create();
        protected override Action? Retry => _p.Retry;
        public override WinUiLibraryPaneHead SeedHead => s_seedHead;
        public override WinUiLibraryPaneUp SeedUp => s_seedUp;

        protected override WinUiLibraryPaneVerbs VerbsOf(Action open) => new()
        {
            Play = () => _p.PlaySmart?.Invoke(),
            Pausing = () => _p.Playing.Value is { Length: > 0 } id && id == _p.View.Value.Smart?.EpisodeId,
            Open = open, OpenLabel = static () => Loc.Get(Strings.Library.OpenShow),
            Menu = () => _p.ShowMenu?.Invoke(), Drag = _p.CoverDrag,
        };
    }

    /// <summary>The list's foot.</summary>
    sealed class FootSlot(PaneList list) : Component
    {
        Func<bool>? _more;

        public override Element Render()
        {
            _more ??= () => list.Live && list.View.Value is { HasMore: true, Episodes.Length: > 0 };
            return K.Foot(UseComputed(_more).Value);
        }
    }

    // ══ A ROW ═══════════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What a row's TREE depends on; its words are bound, never in here.</summary>
    readonly record struct RowShape(PodcastRowState State, float Progress, bool Playing, bool Off, bool Sub, bool Explicit);

    sealed class RowSlot : Component
    {
        readonly PaneList _list;
        readonly IReadSignal<Slot> _item;
        readonly WinUiLibraryRowInput _input;
        readonly Func<RowShape> _shapeOf;
        readonly Func<string> _title, _fresh, _between, _left, _sub, _when, _howLong;

        public RowSlot(PaneList list, IReadSignal<Slot> item, WinUiLibraryRowInput input)
        {
            _list = list;
            _item = item;
            _input = input;
            _shapeOf = ShapeOf;
            _title = Say(static vm => vm.ShortTitle);
            _fresh = Say(Words.Fresh);
            _between = Say(Words.Between);
            _left = Say(Words.AndLeft);
            _sub = Say(SubOf);
            _when = Say(Words.When);
            _howLong = Say(Words.HowLong);
        }

        Func<string> Say(Func<PodcastEpisodeVm, string> words) => () => _item.Value.Vm is { } vm ? words(vm) : "";

        /// <summary>The wide row's line: what sets the episode apart, then what it is about.</summary>
        static string SubOf(PodcastEpisodeVm vm) => Words.Join(Words.Marks(vm), vm.Blurb);

        RowShape ShapeOf()
        {
            if (_item.Value.Vm is not { } vm) return default;
            return new RowShape(vm.State, vm.State == PodcastRowState.InProgress ? vm.Progress : 0f,
                _list.Live && _list.Host.Props.Playing.Value is { Length: > 0 } id && id == vm.Id, !vm.Playable, SubOf(vm).Length > 0, vm.Explicit);
        }

        public override Element Render()
        {
            var host = _list.Host;
            var lay = host.Lay.Value;
            float lead = host.Lead.Value, trail = host.Trail.Value;
            var s = UseComputed(_shapeOf).Value;
            bool live = _list.Live;

            var words = new List<Element>(2) { Row.Title(_title, s.State == PodcastRowState.Played && !s.Playing, s.Playing) };
            if (!live) words.Add(Row.Line(Caption("")) with { Key = "lib-ep:under", Text = Prop.Of(lay.Wide ? _sub : _between) });
            else if (!lay.Wide) words.Add(Row.Under(s.Explicit, transcript: false, Row.Meta(_fresh, _between, _left)));
            else if (s.Sub || s.Explicit) words.Add(Row.Under(s.Explicit, transcript: false, Row.Line(Caption("")) with { Text = Prop.Of(_sub), Color = Tok.TextSecondary, Shrink = 1f }));

            Element disc = K.Disc("lib-ep:play", s.State, s.Progress, s.Playing, s.Off, lay.Disc, lay.DiscSlop, _input.Hover.Value, _input.Play);
            Element more = K.More("lib-ep:more", _input.Menu, lay);
            if (!live)
            {
                disc = disc.Skel(K.Plate(lay.Disc, lay.Disc, CornerRadius4.All(lay.Disc / 2f)));
                more = more.Skeletonized(false);
            }
            var cells = new List<Element>(5) { disc, new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = words.ToArray() } };
            if (lay.Wide)
            {
                cells.Add(Row.Column("lib-ep:when", _when, P.DateW, s.State == PodcastRowState.New));
                cells.Add(Row.Column("lib-ep:length", _howLong, P.LengthW, s.State == PodcastRowState.InProgress));
            }
            cells.Add(more);
            return _input.Plate("lib-ep", lead, trail, UseContext(Overlay.Service), cells.ToArray());
        }
    }
}
