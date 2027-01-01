// ── Themes/WinUi/Structure/Views/Library/WinUiLibraryBook.cs — Library > Audiobooks, a book picked (owner, 2026-12-30: "album head") ──────────────
//
// `ViewKeys.LibraryBookChapters` in WinUI: the book's chapters as a simple list under the podcast column's head (`WinUiLibraryPane.cs`). Everything else of
// the book is its page's, one press away ("Open book ↗"); what a listener reaches for beside the chapters is in the "...": the speed, the sleep timer, the
// sample, the library, the hours. Classic and Zune draw the whole page in the column.
//
//   ├─ [0] the head: the cover, the name, the author, "12 hr 30 min · 24 chapters · ★ 4.6 (3,208)"; Continue and the chapter it plays, how far the book is
//   ├─ [1] "Chapters 1 to 8 · Played ⌄": the played chapters the book starts with, one row that opens ("3 chapters" in a book that numbers its own)
//   ├─ [..] a chapter: the disc · "9. A Frozen Survey" over "18 min left" · "..."; in a wide column the time stands in a column of its own
//   └─ the foot
//
// THE FOLD stands for the played chapters up to the one the book continues with. It is decided once a visit, with the rows: a chapter that is finished while
// the list is on the screen turns played where it is, and folds away the next time the list comes to the screen. What lands after the rows moves none at once:
//
//   · A chapter's length lands late, and only it tells whether the place the listener has in the chapter is its end. Until then one they have been in counts as
//     played: listeners get to the next chapter from the end of the last. If a length says otherwise, the fold gives up the chapters from that one on, and they open.
//   · Where the listener is in the book can land late too. The chapters then close up behind the fold, which takes the first one's place.
//
// Once the listener has scrolled the list, is on a row of it, plays a chapter or has worked the fold, the list stays as it is until the next visit.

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
using PP = Wavee.Strings.Podcast.Pages;
using Row = Wavee.Themes.WinUi.WinUiLibraryRow;
using Words = Wavee.Themes.WinUi.WinUiLibraryRowWords;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's library column for an audiobook.</summary>
internal static class WinUiLibraryBook
{
    public static Element Template(AudiobookPageProps p, in ViewContext ctx) => Embed.Comp(p, static () => new PaneHost());

    /// <summary>What a list item is. The values are its recycle pools.</summary>
    enum SlotKind : byte { Head, Fold, Row, Foot }

    /// <summary>One list item: the kind, and a row's chapter.</summary>
    sealed record Slot(SlotKind Kind, AudiobookChapterVm? Chapter)
    {
        public static readonly Slot Head = new(SlotKind.Head, null), Fold = new(SlotKind.Fold, null), Foot = new(SlotKind.Foot, null);
    }

    /// <summary>What the list shows: the chapters, the first <paramref name="Folded"/> of them behind one row (0: no such row), and under it the rows of the last
    /// <paramref name="Listed"/> of those: every one while it is open, all but the first while they close up behind it.</summary>
    sealed record Contents(ImmutableArray<AudiobookChapterVm> Chapters, int Folded, int Listed)
    {
        /// <summary>Where the folded chapters' own rows start: after the head and the fold.</summary>
        public const int FoldedFrom = 2;

        int Folds => Folded > 0 ? 1 : 0;
        int Hidden => Folded - Listed;
        public int Count => 1 + Folds + Chapters.Length - Hidden + 1;

        public Slot At(int i)
        {
            if (i == 0) return Slot.Head;
            if (i == Folds) return Slot.Fold;
            int at = i - 1 - Folds + Hidden;
            return (uint)at < (uint)Chapters.Length ? new Slot(SlotKind.Row, Chapters[at]) : Slot.Foot;
        }
    }

    // ── the words ──

    /// <summary>The head's words. <paramref name="tight"/>: a column with no room for how many rated the book.</summary>
    static WinUiLibraryPaneHead HeadWords(AudiobookView v, bool tight)
    {
        string by = v.Authors.IsEmpty ? "" : v.ByLabel + " " + string.Join(", ", v.Authors.Select(static a => a.Name));
        string size = Words.Join(v.LineRight, v.ChapterCount > 0 ? PP.ChaptersCount(v.ChapterCount) : "");
        string rating = v.Rating.Length == 0 ? "" : P.Star + v.Rating + (tight || v.RatingCount.Length == 0 ? "" : " " + v.RatingCount);
        return new WinUiLibraryPaneHead(v.Uri, v.ArtUrl, v.Kind, v.Title, by, Words.Join(Words.Join(size, rating), v.CanPlay ? v.Price : ""));
    }

    /// <summary>The chapter the button plays, and how far the whole book is. Finished, the book says so and offers itself again; while it is listened to
    /// again, the words are the playing chapter's. A chapter's length lands after its name does: the line that tells it stands from the start. A book this
    /// account cannot play has the way to buy it in the button's place, and its price beside it.</summary>
    static WinUiLibraryPaneUp? UpWords(AudiobookView v, in AudiobookPlace place, int playing)
    {
        if (!v.CanPlay)
            return v.BuyLabel.Length == 0 ? null
                : new WinUiLibraryPaneUp(v.BuyLabel, false, "", v.Price, v.ListPrice.Length > 0 ? PP.ListPrice(v.ListPrice) : "", -1f) { Buys = true };
        bool finished = v.State == AudiobookState.Finished, started = v.State == AudiobookState.InProgress;
        int at = finished ? playing : Math.Max(0, v.Current);
        if (finished && at < 0)
            return new WinUiLibraryPaneUp(v.PrimaryLabel, v.PrimaryAccent, "", Loc.Get(PP.Finished), v.FinishedOn, -1f) { Again = true };
        if ((uint)at >= (uint)v.Chapters.Length) return null;
        var c = v.Chapters[at];
        bool numbered = c.NumberedName != c.Name;
        string howLong = started ? place.Left : c.Length;
        bool known = howLong.Length > 0;
        return new WinUiLibraryPaneUp(v.PrimaryLabel, v.PrimaryAccent, numbered ? PP.ChapterN(c.Number) : Loc.Get(PP.UpNext), c.Name,
            known ? howLong : P.HeldLine, started && known ? MathF.Round(place.Fraction, 2) : -1f) { LeadStands = numbered, Again = finished };
    }

    /// <summary>One list over one view: the live one, or the loading state's (never scrolled, never wired to the column's scroll handle).</summary>
    sealed class PaneList
    {
        public readonly PaneHost Host;
        public readonly IReadSignal<Contents> View;
        public readonly bool Live;
        readonly BoundItemsSource<Slot> _items;
        readonly RepeatLayout _layout;
        readonly Func<BoundItemScope<Slot>, Element> _template;
        readonly ItemsViewController _controller = new();
        ListOptions<Slot>? _options;

        public PaneList(PaneHost host, IReadSignal<Contents> view, bool live)
        {
            Host = host;
            View = view;
            Live = live;
            _items = BoundItems.Project(view, static v => v.Count, static (v, i) => v.At(i), Slot.Foot);
            _layout = RepeatLayout.Extents(ExtentOf, P.RowPitch);
            _template = TemplateOf;
        }

        SlotKind KindAt(int i) => View.Peek().At(i).Kind;

        /// <summary>Every item's height, exact: the head's is its form's, the rows are one pitch.</summary>
        float ExtentOf(int i) => KindAt(i) switch { SlotKind.Head => Host.Lay.Peek().HeadH, SlotKind.Foot => P.FootH, _ => P.RowPitch };

        Element TemplateOf(BoundItemScope<Slot> scope) => scope.Item.Peek().Kind switch
        {
            SlotKind.Head => Host.HeadItem(Live),
            SlotKind.Fold => FoldOf(scope),
            SlotKind.Row => RowOf(scope),
            _ => K.Foot(more: false),
        };

        Element FoldOf(BoundItemScope<Slot> scope)
        {
            var input = new WinUiLibraryRowInput(static () => "fold", _ => Toggle(), static _ => { }, static _ => null, drag: null);
            return InPlace(scope, input.Root(scope.Row, Embed.Comp(() => new FoldSlot(this, input)), Reached));
        }

        /// <summary>The first row, when it takes the place of another that somebody has seen there (the fold a chapter's, or the other way round), fades in there: the
        /// page's entrance, if it still runs, would bring it in from below.</summary>
        Element InPlace(BoundItemScope<Slot> scope, Element row) => Host.Moves && scope.Index.Peek() == 1
            ? row with { Enter = WinUiDiscoveryMotion.SwapFade, Transition = WinUiDiscoveryMotion.SwapFadeMotion } : row;

        /// <summary>A chapter has no page of its own: the row plays it, as its disc does and as the book's page does.</summary>
        Element RowOf(BoundItemScope<Slot> scope)
        {
            var item = scope.Item;
            var p = Host.Props;
            Action<string> play = _ => { if (item.Peek().Chapter is { Playable: true } c) p.PlayChapter(c.Index); };
            var input = new WinUiLibraryRowInput(() => item.Peek().Chapter?.Number ?? "", play, play,
                _ => item.Peek().Chapter is { } c ? p.ChapterMenu?.Invoke(c.Index) : null, drag: null);
            return InPlace(scope, input.Root(scope.Row, Embed.Comp(() => new RowSlot(this, item, input)), Reached));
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
                IsItemEnabledTyped = static (_, slot) => slot.Kind is SlotKind.Row or SlotKind.Fold,   // the arrow keys go from row to row, past the head and the foot
                OnEdgeNavigate = Live ? Host.Reach.End : null, Controller = Live ? _controller : null,
                Disclosure = Live ? new DisclosureOptions { ResolveRange = RangeOf } : null,
                Scroll = K.Scroll(Live ? Host.Key + ":" + Host.Props.RouteKey : null, Live ? Host.ScrollTo : null),
            };
            Element list = ItemsView.CreateBound(_items, _template, _layout, _options);
            return Live ? list with { Key = Host.Key + ":list" } : list;
        }

        // ── the fold opens and closes ──
        //
        // The rows are in the list from the press that opens it until the reveal that closes it has come to rest; a second press on the way turns it round.

        const string Folded = "folded", GivenUp = "given-up";
        int _givenUp;

        /// <summary>Where the rows of a reveal are now: the ones under the fold, or the ones it has given up, which follow them.</summary>
        ItemDisclosureRange? RangeOf(string key)
        {
            int listed = View.Peek().Listed;
            return key == GivenUp ? new ItemDisclosureRange(key, Contents.FoldedFrom + listed, _givenUp)
                : listed > 0 ? new ItemDisclosureRange(key, Contents.FoldedFrom, listed) : null;
        }

        /// <summary>The listener is on one of the rows, by a press or a key.</summary>
        public bool OnRow => _controller.CurrentItemIndex > 0;

        /// <summary>The rows under a fold that came late go behind it.</summary>
        public void CloseUp(Action gone)
        {
            if (RangeOf(Folded) is { } rows) _controller.BeginDisclosure(rows, ItemDisclosureDirection.Collapse, gone);
        }

        /// <summary>The rows the fold has just given up come out.</summary>
        public void OpenUp(int rows, Action open)
        {
            _givenUp = rows;
            _controller.BeginDisclosure(RangeOf(GivenUp)!.Value, ItemDisclosureDirection.Expand, settled: open);
        }

        void Toggle()
        {
            bool open = !Host.Open.Peek();
            Host.TakenOver();
            Host.Open.Value = open;
            if (open) Host.Listed.Value = true;
            if (RangeOf(Folded) is { } rows)
                _controller.BeginDisclosure(rows, open ? ItemDisclosureDirection.Expand : ItemDisclosureDirection.Collapse,
                    collapseCommit: open ? null : () => { if (!Host.Open.Peek()) Host.Listed.Value = false; });
        }
    }

    sealed class PaneHost() : WinUiLibraryPaneHost("lib-book")
    {
        AudiobookPageProps _p = null!;
        PaneList? _live, _shim;
        Memo<Contents>? _contents;
        Memo<int>? _current;
        Func<Contents>? _contentsOf;
        Func<int>? _currentOf;
        Action? _returned, _follow;
        readonly Signal<int> _visit = new(0), _moved = new(0);
        int _visitAt = -1, _folded;
        bool _landed, _decided, _presumed, _late, _closing, _opening;

        /// <summary>The fold is open; its chapters' rows are in the list (they stay in it until the reveal that closes it has come to rest).</summary>
        public readonly Signal<bool> Open = new(false), Listed = new(false);

        /// <summary>The fold came after the rows, and the chapters close up behind it; or it gave some up, and they open.</summary>
        public bool Moves => _late || _opening;

        public AudiobookPageProps Props => _p;

        public override Element Render()
        {
            _p = UseProps<AudiobookPageProps>();
            _returned ??= () => _visit.Value = _visit.Peek() + 1;
            UseActivation(onActivated: _returned);
            _contentsOf ??= ContentsOf;
            _contents = UseComputed(_contentsOf);
            UseSignalEffect(_follow ??= Follow);   // eager: the rows move in the frame that knows why
            _currentOf ??= () => _p.Place.Value.Current;
            _current = UseComputed(_currentOf);
            return Column();
        }

        Contents ContentsOf()
        {
            var v = _p.View.Value;
            _ = _moved.Value;
            int folded = FoldedOf(v, _visit.Value);
            return new Contents(v.Chapters, folded, _late ? folded - 1 : Listed.Value ? folded : 0);
        }

        /// <summary>Somebody has seen the rows: they had landed before, and the column shows. While the page comes in it does not, and what the disk kept lands then.</summary>
        bool Seen => _landed && ScrollTo.Viewport > 0d && Context.Scene is { } scene && scene.IsShown(Context.HostNode);

        /// <summary>The listener is at work in the list: no row moves away under them.</summary>
        bool InHand => ScrollTo.OffsetNow > 0d || _live!.OnRow || _p.PlayingChapter?.Peek() >= 0;

        /// <summary>How many chapters at the start stand behind the fold (its rule is this file's header). Until somebody has seen the rows it follows what is known;
        /// from then on the visit's decision stands once there is a fold, or nothing unplayed is left before the current chapter.</summary>
        int FoldedOf(AudiobookView v, int visit)
        {
            bool stand = _late || visit == _visitAt && Seen;
            (_visitAt, _landed) = (visit, !Pending);
            if (stand && _decided) return Math.Min(_folded, v.Chapters.Length);
            int to = Math.Min(v.Current, v.Chapters.Length), n = HeardOf(v.Chapters, to);   // -1 unless the book is in progress
            int fold = n >= P.FoldFrom ? n : 0;
            _decided = fold > 0 || n == to;
            if (stand && InHand) fold = 0;
            _late = stand && fold > 0;
            _presumed = v.Chapters.Take(fold).Any(static c => c.Reached);
            return _folded = fold;
        }

        /// <summary>How many chapters from the first on, <paramref name="to"/> at most, are played as far as anybody can say.</summary>
        static int HeardOf(ImmutableArray<AudiobookChapterVm> chapters, int to)
        {
            int n = 0;
            while (n < to && chapters[n] is { Done: true } or { Reached: true }) n++;
            return n;
        }

        /// <summary>What lands after the rows and changes what the fold stands for moves them.</summary>
        void Follow()
        {
            var c = _contents!.Value;
            if (_late)
            {
                if (_closing) return;
                _closing = true;
                Open.Value = Listed.Value = false;
                _live!.CloseUp(ClosedUp);
                return;
            }
            if (!_presumed) return;
            int heard = HeardOf(c.Chapters, c.Folded);
            _presumed = c.Chapters.Take(heard).Any(static x => x.Reached);
            if (heard == c.Folded) return;
            if (Open.Peek() || InHand) { _presumed = false; return; }
            _folded = heard >= P.FoldFrom ? heard : 0;
            _opening = true;
            _moved.Value++;
            _live!.OpenUp(c.Folded - Math.Max(1, _folded), () => _opening = false);
        }

        /// <summary>The rows behind a late fold are gone.</summary>
        void ClosedUp()
        {
            _late = _closing = false;
            _moved.Value++;
        }

        /// <summary>From a press on, the fold goes by the hand alone.</summary>
        public void TakenOver()
        {
            _presumed = false;
            if (_late) ClosedUp();
        }

        /// <summary>The place in the book while the listener is in the middle of this chapter, else null: only that chapter's row follows the clock.</summary>
        public AudiobookPlace? PlaceIn(AudiobookChapterVm c)
            => _current!.Value == c.Index && _p.Place.Value is { CurrentFill: > 0f and < 1f } place ? place : null;

        public bool IsPlaying(AudiobookChapterVm c) => _p.PlayingChapter?.Value == c.Index;

        protected override bool Pending => _p.View.Value is { Load: PodcastLoad.Pending } or { ChaptersPending: true };
        protected override bool Failed => !Pending && _p.View.Value.Chapters.IsEmpty;
        protected override WinUiLibraryPaneHead HeadWords() => WinUiLibraryBook.HeadWords(_p.View.Value, Lay.Value.Stacked);
        protected override WinUiLibraryPaneUp? UpWords() => WinUiLibraryBook.UpWords(_p.View.Value, _p.Place.Value, _p.PlayingChapter?.Value ?? -1);
        protected override Element List(bool live)
            => (live ? _live ??= new PaneList(this, _contents!, live: true)
                : _shim ??= new PaneList(this, new Signal<Contents>(new Contents(AudiobookView.Placeholder.Chapters, 0, 0)), live: false)).Create();
        protected override Action? Retry => _p.Retry;
        // The contract's representative book: its words only size the bars.
        public override WinUiLibraryPaneHead SeedHead => WinUiLibraryBook.HeadWords(AudiobookView.Placeholder, tight: false);
        public override WinUiLibraryPaneUp SeedUp => WinUiLibraryBook.UpWords(AudiobookView.Placeholder, AudiobookPlace.None, -1)!;

        protected override WinUiLibraryPaneVerbs VerbsOf(Action open) => new()
        {
            Play = () => { if (Up.Peek() is { Buys: true }) _p.Buy?.Invoke(); else _p.Play(); }, Pausing = () => _p.Playing.Value,
            Open = open, OpenLabel = static () => Loc.Get(Strings.Library.OpenBook),
            Menu = () => (_p.ColumnMenu ?? _p.Menu)(), Drag = _p.CoverDrag,
        };
    }

    // ══ THE FOLD ══════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>"Chapters 1 to 8" over "Played", with the house chevron where a chapter has its "...". A book that numbers its chapters itself counts them its
    /// own way ("Chapter 3" is the fourth, after the opening credits): there the row says how many it stands for.</summary>
    sealed class FoldSlot : Component
    {
        readonly PaneList _list;
        readonly WinUiLibraryRowInput _input;
        readonly Func<bool> _open, _playedOf;
        readonly Func<string> _title, _under;

        public FoldSlot(PaneList list, WinUiLibraryRowInput input)
        {
            _list = list;
            _input = input;
            _open = () => list.Host.Open.Value;
            _playedOf = () => list.View.Value is var v && v.Chapters.Take(v.Folded).All(static c => c.Done);
            _title = () => list.View.Value is not { Folded: > 0 } v ? ""
                : v.Chapters.Take(v.Folded).All(OursIsTheNumber) ? Strings.Theme.Winui.Library.ChaptersRange(v.Chapters[0].Number, v.Chapters[v.Folded - 1].Number)
                : PP.ChaptersCount(v.Folded);
            _under = () => _playedOf() ? Loc.Get(PP.Played) : "";
        }

        /// <summary>The number the chapter goes by is its place in the book: its row counts it ("9. A Frozen Survey", "Chapter 9"), or nobody does.</summary>
        static bool OursIsTheNumber(AudiobookChapterVm c) => c.Matter || c.NumberedName != c.Name || c.Name == PP.ChapterN(c.Number);

        public override Element Render()
        {
            var host = _list.Host;
            var lay = host.Lay.Value;
            float lead = host.Lead.Value, trail = host.Trail.Value;
            bool played = UseComputed(_playedOf).Value;
            return _input.Plate("lib-fold", lead, trail, UseContext(Overlay.Service),
            [
                K.Mark("lib-fold:mark", played, lay.Disc),
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                    Children =
                    [
                        Row.Title(_title, played: true, playing: false),
                        Row.Under(isExplicit: false, transcript: false, Row.Line(Caption("")) with { Text = Prop.Of(_under), Color = Tok.TextSecondary }),
                    ],
                },
                // The row's stop for the Tab key, as a chapter's disc and "..." are theirs; the row answers the pointer, all of it alike.
                Controls.Named(new BoxEl
                {
                    Key = "lib-fold:chevron", Direction = 0, Width = lay.Target, Height = lay.Target, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Corners = Radii.ControlAll, Layout = WinUiDiscoveryMotion.SizeReflow,
                    Fill = Tok.FillSubtleTransparent, HoverFill = Tok.FillSubtleTransparent, PressedFill = Tok.FillSubtleTransparent,
                    Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = _input.Open,
                    Children = [Sidebar.Chevron.Section(_open, P.FoldGlyph)],
                }, Loc.Get(_open() ? Strings.Theme.Winui.Library.Collapse : Strings.Theme.Winui.Library.Expand)),
            ]);
        }
    }

    // ══ A CHAPTER ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What a row's TREE depends on; its words are bound, never in here. <paramref name="Off"/>: the chapter cannot be played, and a press on its row
    /// plays it, so nothing answers one.</summary>
    readonly record struct RowShape(PodcastRowState State, float Progress, bool Playing, bool Off, bool Quiet);

    sealed class RowSlot : Component
    {
        readonly PaneList _list;
        readonly IReadSignal<Slot> _item;
        readonly WinUiLibraryRowInput _input;
        readonly Func<RowShape> _shapeOf;
        readonly Func<string> _title, _length, _left, _howLong;

        public RowSlot(PaneList list, IReadSignal<Slot> item, WinUiLibraryRowInput input)
        {
            _list = list;
            _item = item;
            _input = input;
            _shapeOf = ShapeOf;
            _title = () => _item.Value.Chapter?.NumberedName ?? "";
            _length = () => _item.Value.Chapter is { } c && PlaceIn(c).Heard <= 0f ? c.Done ? Loc.Get(PP.Played) : c.Length : "";
            _left = () => _item.Value.Chapter is { } c && PlaceIn(c) is { Heard: > 0f } place ? place.Left : "";
            _howLong = () => _left() is { Length: > 0 } left ? left : _length();
        }

        /// <summary>How far into the chapter the listener is and what is left of it: live in the current one, at rest in one left halfway.</summary>
        (float Heard, string Left) PlaceIn(AudiobookChapterVm c)
            => _list.Live && _list.Host.PlaceIn(c) is { } place ? (place.CurrentFill, place.CurrentLeft) : (c.Heard, c.Left);

        RowShape ShapeOf()
        {
            if (_item.Value.Chapter is not { } c) return default;
            float heard = PlaceIn(c).Heard;
            bool playing = _list.Live && _list.Host.IsPlaying(c);
            var state = heard > 0f ? PodcastRowState.InProgress : c.Done ? PodcastRowState.Played : PodcastRowState.Unplayed;
            // While it plays the disc is Pause and has no ring: the clock re-renders nothing.
            return new RowShape(state, playing ? 0f : MathF.Round(heard, 2), playing, !c.Playable, c.Matter);
        }

        public override Element Render()
        {
            var host = _list.Host;
            var lay = host.Lay.Value;
            float lead = host.Lead.Value, trail = host.Trail.Value;
            var s = UseComputed(_shapeOf).Value;

            var words = new List<Element>(2) { Row.Title(_title, played: s.Quiet || s.Off || s.State == PodcastRowState.Played && !s.Playing, s.Playing) };
            if (!lay.Wide)
                words.Add(_list.Live ? Row.Under(isExplicit: false, transcript: false, Row.Meta(_length, _left))
                    : Row.Line(Caption("")) with { Key = "lib-ep:under", Text = Prop.Of(_length) });

            Element disc = K.Disc("lib-ep:play", s.State, s.Progress, s.Playing, s.Off, lay.Disc, lay.DiscSlop, _input.Hover.Value, _input.Play);
            Element more = K.More("lib-ep:more", _input.Menu, lay);
            if (!_list.Live)
            {
                disc = disc.Skel(K.Plate(lay.Disc, lay.Disc, CornerRadius4.All(lay.Disc / 2f)));
                more = more.Skeletonized(false);
            }
            var cells = new List<Element>(4) { disc, new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = words.ToArray() } };
            if (lay.Wide) cells.Add(Row.Column("lib-ep:length", _howLong, P.LengthW, s.State == PodcastRowState.InProgress));
            cells.Add(more);
            return _input.Plate("lib-ep", lead, trail, UseContext(Overlay.Service), cells.ToArray(), inert: s.Off);
        }
    }
}
