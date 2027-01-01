// ── Themes/Classic/Structure/Views/Podcast/ClassicPodcastShow.List.cs — the show page's list column as ONE virtualised list (Classic) ──────────────────
//
// The podcast pages list model (feat/podcast-pages "Podcast pages list:"): the list column is one ItemsView over the core's flattened `PodcastShowView.Items`,
// so only the items on screen mount (a show of 500 episodes scrolls and filters at the cost of what is visible). Classic's form of the WinUI plan:
//
//   ZStack (the list column)
//   ├─ ItemsView (the list column's scroller)   items = 2 prefix + Items + 1 foot
//   │  ├─ [0] the cover column where it stands over the list, in one box (`ClassicPodcastKit.Over`): the page's pinned head (the column down to the primary, and
//   │  │      the 56 band it travels into), and the rest of it, cut at that band; nothing while the column stands in its frame beside the list
//   │  ├─ [1] the list bar: a sticky band under the head's (filters, search, sort); it paints no plate
//   │  ├─ [2..] Items: a lowercase group label · an episode row (a click opens its episode) · Load more · the empty line
//   │  └─ [last] the foot: More like this and the page's foot room
//   └─ the pinned group label: an overlay under the list bar naming the group the list is in at that line (the list's own measured layout says which
//      item sits there). It paints no plate either: the rows cut themselves at the list bar's lower edge, and at the label's while one shows (the
//      list's live item clip), so what is behind the page shows through both
//
// Every slot reads the tier record from `_lay` (a signal the page writes on render), so a crossing re-pads the slots in place.
//
// WHEN THE TWO FORMS TRADE PLACES (`ClassicPodcastKit.FormPage`) the cover column closes and opens through layout, and the rows widen and narrow with it. Up and down:
//   · At the page's top the box over the list opens, and the list rides its foot.
//   · While any of it is in view it closes as far as what stands in view of it: the list bar glides to the top of the page and the rows with it. What is left of the box is
//     out of sight then, and goes in one step; the list holds its rows. So the rows you saw are the rows you see.
//   · In a list that is scrolled past it, it opens and closes out of sight, and the list keeps its rows under its bar. The bar stands a band lower or higher: the whole list
//     glides there.

using System.Collections.Immutable;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using P = Wavee.Themes.Classic.ClassicPodcastRules;

namespace Wavee.Themes.Classic;

internal static partial class ClassicPodcastShow
{
    /// <summary>One slot's item: a part of the page (0 what stands over the list, 1 the list bar, 2 the foot) or a list item resolved against the snapshot. Records compare by
    /// value, so a slot whose episode did not change does not re-render when the list around it does.</summary>
    sealed record ShowSlot(int Part, PodcastItemKind Kind, PodcastGroup? Group, PodcastEpisodeVm? Vm, bool First, bool Lead = false, bool Numbered = false)
    {
        public static readonly ShowSlot None = new(-1, PodcastItemKind.Empty, null, null, false);
    }

    sealed partial class PageHost
    {
        const int PrefixCount = 2, OverPart = 0, BarPart = 1, FootPart = 2;

        readonly Signal<ClassicPodcastLayout> _lay = new(ClassicPodcastTiers.Standard);
        readonly Signal<ColorF> _accent = new(ColorF.Transparent);
        /// <summary>How the box over the list trades places with the column beside it, and how tall it stays until that is over: what of it is scrolled out of view.</summary>
        readonly Signal<(ClassicPodcastKit.FormTrade Trade, LayoutTransition? Glide, float Kept)> _over = new(default);
        readonly Signal<int> _filterIx = new(0);
        readonly Signal<bool> _barStuck = new(false), _searchOpen = new(false);
        /// <summary>The page takes another form in this frame: until it is laid out, the scroll and the heights of the list do not belong together.</summary>
        readonly Signal<bool> _turns = new(false);
        BoundItemsSource<ShowSlot>? _items;
        ListOptions<ShowSlot>? _listOptions;
        RepeatLayout? _listLayout;
        MeasuredStackVirtualLayout? _measured;
        CommonRowsLanding? _landing;
        Func<BoundItemScope<ShowSlot>, Element>? _template;
        Func<int>? _pinnedOf;
        Memo<int>? _pinned;
        Func<float>? _clipInsetOf;
        Memo<float>? _clipInset;
        Action<RectF>? _measureOver, _starts;
        Action<NodeHandle>? _listRealized;
        Func<ShyStage, Element>? _openHead;
        Func<ClassicPodcastHead.Says>? _headSays;
        Controls.Words.Word[]? _words;
        ClassicRowVerbs? _verbs;
        IOverlayService? _overlay;
        OverlayHandle? _jump;
        Action? _sync, _follow, _turned;
        NodeHandle _list;
        float _band = float.NaN, _lowers, _rest, _stays, _stands, _overH, _kept;
        int _group = -1, _first, _places;
        bool _laid;

        /// <summary>The list's hooks and cells (called by the page's render, in a stable order).</summary>
        void UseList(ClassicPodcastLayout lay, ColorF accent)
        {
            _lay.SetIfChanged(lay);
            _accent.SetIfChanged(accent);
            if (Trade != ClassicPodcastKit.FormTrade.Seen) _kept = 0f;
            if (lay.BandH != _band) Trades(lay);
            _over.SetIfChanged((Trade, Glide, _kept));
            UseLayoutEffect(_follow ??= Follow, lay.BandH);
            UseEffect(_turned ??= () => _turns.Value = _laid = false, lay.BandH);
            _overlay = UseContext(Overlay.Service);
            _sync ??= () => _filterIx.SetIfChanged((int)_p.Filter.Value);
            UseEffect(_sync);
            _measureOver ??= r => { if (_lay.Peek().Stacked && r.H > 1f) _overH = r.H; };
            _starts ??= Starts;
            _openHead ??= OpenHead;
            _headSays ??= HeadSays;
            _verbs ??= new ClassicRowVerbs
            {
                Playing = _p.Playing, Play = _p.Play, Open = _p.Open, ToggleSaved = _p.ToggleSaved,
                Menu = _p.RowMenu, Drag = _p.RowDrag,
            };
            _pinnedOf ??= PinnedGroup;
            _pinned = UseComputed(_pinnedOf);
            // Where the rows are cut at the top of the list: under the list bar, and under the pinned group label (with its hairline) while one shows.
            _clipInsetOf ??= () => _lay.Value.BandH + P.ListBarH + ((_pinned?.Value ?? -1) >= 0 ? MathF.Max(P.GroupH, _lay.Value.Target) + P.PinnedRule : 0f);
            _clipInset = UseComputed(_clipInsetOf);
        }

        /// <summary>How far the rows have run under the pinned list bar.</summary>
        float UnderBar() => _measured is { } m && float.IsFinite(_band) ? MathF.Max(0f, (float)Scroll.OffsetNow - (m.OffsetOf(BarPart, 0f) - _band)) : 0f;

        /// <summary>A trade that is taken back before it is over goes back the way it came.</summary>
        protected override bool OutOfSight(bool opens)
            => Trade != ClassicPodcastKit.FormTrade.None ? Trade == ClassicPodcastKit.FormTrade.Unseen : opens ? Scroll.OffsetNow > 0.0 : UnderBar() > 0f;

        /// <summary>The page takes another form in this render. The box over the list gets another height, and the list, as it is laid out, holds the first row that is whole: so the scroll
        /// is put where that brings it to its place. (Put there afterwards, the rows would hop: a card that breaks into other lines counts by the row that is held.)</summary>
        void Trades(ClassicPodcastLayout lay)
        {
            (_lowers, _band) = (lay.BandH - _band, lay.BandH);
            if (Trade == ClassicPodcastKit.FormTrade.None) return;
            _turns.Value = true;
            float at = (float)Scroll.OffsetNow;
            bool seen = Trade == ClassicPodcastKit.FormTrade.Seen;
            _kept = seen && !lay.Stacked ? at : 0f;
            _stays = at;
            // In view the scroll stays. Out of sight the rows go with their bar. What the scroll has no room for yet at either end of the list follows when that is laid out.
            _rest = at <= _lowers ? -_lowers : MathF.Max(0f, at - _lowers - (float)Scroll.MaxOffset);
            // Where the first row under the bar stands when the glide starts.
            _places = _measured!.ItemCount;
            _first = _measured.IndexAt(at + lay.BandH - _lowers + P.ListBarH, 0f) + 1;
            _stands = _measured.OffsetOf(_first, 0f) - at + _lowers;
            if (seen) Scroll.ShiftFrame((lay.Stacked ? 0f : _measured.OffsetOf(BarPart, 0f)) - at);
            else Scroll.ShiftFrame(-_lowers - _rest);
        }

        /// <summary>The list is laid out in the new form. Out of sight the bar stands a band lower or higher than it did, and the rows with it: all of the list glides there. What stands
        /// over the page's top meanwhile is the band.</summary>
        void Follow()
        {
            if (Trade == ClassicPodcastKit.FormTrade.Seen) Scroll.ShiftFrame(_stays - Scroll.OffsetNow);
            if (Trade != ClassicPodcastKit.FormTrade.Unseen) return;
            Scroll.ShiftFrame(_rest);
            _laid = _measured!.ItemCount == _places;   // not where the episodes land in this very frame
            if (Context.Anim is { } anim && Context.Scene is { } scene && scene.IsLive(_list))
                anim.SeedValue(_list, AnimChannel.TranslateY, 0f, ClassicTierMotion.AnswerShift, from: scene.Paint(_list).LocalTransform.Dy - _lowers);
            // At the list's end they cannot: with its foot in view the list glides back to where it ends (without the room under the foot, and what it reaches below the page).
            int foot = PrefixCount + _p.View.Peek().Items.Length;
            double view = Scroll.Viewport - Math.Max(0f, _lowers), end = _measured.OffsetOf(foot + 1, 0f) - view - view;
            if (_measured.OffsetOf(foot, 0f) < Scroll.OffsetNow + view && Scroll.OffsetNow > end) Scroll.ScrollTo(Math.Max(0.0, end));
        }

        /// <summary>A card stands at the height it eases from: the list is laid out for that once more in this frame. A card that the top edge had cut by less than it loses was whole in
        /// the meantime, and the list held it instead of the rows under it, which would stand lower now by what it loses. So the first row under the bar is put where it stood.</summary>
        void Starts(RectF _)
        {
            if (_laid) Scroll.ShiftFrame(_measured!.OffsetOf(_first, 0f) - _stands - Scroll.OffsetNow);
        }

        /// <summary>The list column: the virtualised list and the pinned group label over it.</summary>
        Element ListColumn(ClassicPodcastLayout lay)
        {
            _items ??= BoundItems.Project(_p.View, static v => PrefixCount + v.Items.Length + 1, SlotAt, ShowSlot.None);
            _measured ??= new MeasuredStackVirtualLayout(P.RowEstimate, false, ExtentOf);
            _listLayout ??= RepeatLayout.Measured(_measured);
            _template ??= Template;
            _landing ??= new CommonRowsLanding(_p.View, _measured, Scroll, PrefixCount);
            _listOptions ??= _landing.On(new ListOptions<ShowSlot>
            {
                SelectionMode = ItemsSelectionMode.None,
                Selector = SelectorVisual.None,
                Grow = 1f,
                ContentType = ContentTypeOf,
                PersistentPrefixCount = PrefixCount,
                Scroll = new ScrollOptions
                {
                    ScrollKey = "cp-scroll:" + _p.RouteKey, Handle = Scroll, AutoEdgeFade = false, EdgeCues = ScrollEdgeCues.None,
                    // The rows cut themselves at the pinned list bar's lower edge, and at the pinned group label's while one shows: neither paints a
                    // plate, so what is behind the page shows through both.
                    ItemClipTopInsetSource = _clipInset,
                },
            });
            Element list = ItemsView.CreateBound<ShowSlot>(_items!, _template!, _listLayout!.Value, _listOptions) with { Key = "cp-list:" + _p.RouteKey };
            return new BoxEl
            {
                Key = "cp-list-z", ZStack = true, Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, OnRealized = _listRealized ??= h => _list = h,
                // While the list glides down from a band higher it reaches as far below the page, so its foot stays covered.
                Margin = new Edges4(0f, 0f, 0f, Trade == ClassicPodcastKit.FormTrade.Unseen ? -lay.BandH : 0f),
                Children =
                [
                    list,
                    new BoxEl
                    {
                        Key = "cp-pinned-layer", Direction = 1, HitTestPassThrough = true, MinWidth = 0f, IsolateLayout = true,
                        Padding = new Edges4(0f, lay.BandH + P.ListBarH, 0f, 0f),
                        Children = [Embed.Comp(new SlotProps(this), static () => new PinnedHead()) with { Key = "cp-pinned-head" }],
                    },
                ],
            };
        }

        static ShowSlot SlotAt(PodcastShowView v, int i)
        {
            if (i < PrefixCount) return new ShowSlot(i, PodcastItemKind.Empty, null, null, false);
            int k = i - PrefixCount;
            if (k == v.Items.Length) return new ShowSlot(FootPart, PodcastItemKind.Empty, null, null, false);
            if ((uint)k >= (uint)v.Items.Length) return ShowSlot.None;
            var it = v.Items[k];
            var g = (uint)it.Group < (uint)v.Groups.Length ? v.Groups[it.Group] : null;
            var vm = it.Kind == PodcastItemKind.Row && (uint)it.Episode < (uint)v.Episodes.Length ? v.Episodes[it.Episode] : null;
            return new ShowSlot(-1, it.Kind, it.Kind == PodcastItemKind.Group ? g : null, vm, it.First, it.Lead, v.Numbered);
        }

        /// <summary>-1: a page part (a prefix or the foot); else the list item's kind.</summary>
        int KindAt(int i)
        {
            if (i < PrefixCount) return -1;
            var v = _p.View.Peek();
            int k = i - PrefixCount;
            return (uint)k < (uint)v.Items.Length ? (int)v.Items[k].Kind : -1;
        }

        /// <summary>Recycle pools per kind: a row never rebinds as a label; each page part is its own.</summary>
        int ContentTypeOf(int i)
        {
            int kind = KindAt(i);
            if (kind >= 0) return kind;
            return i < PrefixCount ? P.PartType + i : P.PartType + FootPart;
        }

        /// <summary>An item's seeded extent (the measured one replaces it on realize).</summary>
        float ExtentOf(int i)
        {
            var lay = _lay.Peek();
            if (i == OverPart) return !lay.Stacked ? _kept : _overH > 0f ? _overH : P.OverEstimate;
            if (i == BarPart) return P.ListBarH;
            return KindAt(i) switch
            {
                (int)PodcastItemKind.Group => MathF.Max(P.GroupH, lay.Target),
                (int)PodcastItemKind.Row => RowExtent(i - PrefixCount, lay),
                (int)PodcastItemKind.More or (int)PodcastItemKind.Empty => P.FootEstimate,
                _ => P.SimilarEstimate,
            };
        }

        /// <summary>A row's seeded extent by its form: the lead, Compact's stacked row; else a played line, a row with its second line (the description or the bar), a
        /// one-line row.</summary>
        float RowExtent(int k, ClassicPodcastLayout lay)
        {
            var v = _p.View.Peek();
            if ((uint)k >= (uint)v.Items.Length) return P.RowEstimate;
            var it = v.Items[k];
            if ((uint)it.Episode >= (uint)v.Episodes.Length) return P.RowEstimate;
            var vm = v.Episodes[it.Episode];
            if (it.Lead && !vm.Trailer) return P.RowLeadEstimate;
            if (lay.Compact) return P.RowEstimate;
            if (vm.State == PodcastRowState.Played) return P.RowPlayedEstimate;
            if (vm.State == PodcastRowState.InProgress) return P.RowEstimateTall;
            return lay.RowDescription && (vm.Blurb.Length > 0 || vm.Title.Length == 0) ? P.RowEstimateTall : P.RowEstimate;
        }

        Element Template(BoundItemScope<ShowSlot> scope)
        {
            int i = scope.Row.Index.Peek();
            var host = this;
            switch (i)
            {
                case OverPart: return Embed.Comp(new SlotProps(host), static () => new OverSlot());
                case BarPart:
                    return new BoxEl { Key = "cp-listbar-place", Direction = 1, Height = P.ListBarH, MinWidth = 0f, Children = [Embed.Comp(new SlotProps(host), static () => new ListBarSlot())] };
            }
            var item = scope.Item;
            if (item.Peek().Kind == PodcastItemKind.Group && item.Peek().Part < 0) return Embed.Comp(() => new HeadSlot(host, item));
            return Embed.Comp(() => new BodySlot(host, scope));
        }

        /// <summary>A list item's gutters (the list column's side padding). They are narrower where the cover stands over the list. The one at the item's end is a box, whose width
        /// eases as the two forms trade places: a padding lands at once, and the buttons there would step by the difference.</summary>
        static Edges4 Gutter(ClassicPodcastLayout lay) => new(lay.MainPad, 0f, 0f, 0f);

        /// <inheritdoc cref="Gutter"/>
        static BoxEl EndGutter(ClassicPodcastLayout lay) => new() { Width = lay.MainPad, Shrink = 0f, HitTestVisible = false, Layout = ClassicTierMotion.WidthReflow };

        /// <summary>The group the list is in at the line under the pinned list bar (-1: the bar is not pinned, or the line is above the first label). A
        /// memo over the offset: the pinned label re-renders only when the group changes. It keeps what it says while the page takes another form: the rows stay under it.</summary>
        int PinnedGroup() => _turns.Value ? _group : _group = GroupUnderBar();

        int GroupUnderBar()
        {
            if (!_barStuck.Value || _measured is not { } m) return -1;
            double o = Scroll.Offset.Value;
            var v = _p.View.Value;
            int i = m.IndexAt((float)o + _lay.Value.BandH + P.ListBarH, 0f) - PrefixCount;
            if (i < 0 || v.Items.Length == 0) return -1;
            if (i >= v.Items.Length) i = v.Items.Length - 1;
            for (; i >= 0; i--) if (v.Items[i].Group >= 0) return v.Items[i].Group;
            return -1;
        }

        sealed record SlotProps(PageHost Host);

        /// <summary>The pinned group label over the list: the group the list is in under the list bar, with its hairline. No plate: the rows cut
        /// themselves at its lower edge (<c>_clipInset</c>).</summary>
        sealed class PinnedHead : Component
        {
            NodeHandle _chip;
            Action<NodeHandle>? _setChip;
            Func<NodeHandle>? _chipOf;

            public override Element Render()
            {
                var host = UseProps<SlotProps>().Host;
                int gi = host._pinned?.Value ?? -1;
                var v = host._p.View.Peek();
                if ((uint)gi >= (uint)v.Groups.Length) return new BoxEl { Height = 0f };
                var lay = host._lay.Value;
                return new BoxEl
                {
                    Key = "cp-pinned-head:" + v.Groups[gi].Key, Direction = 1, MinWidth = 0f,
                    Children =
                    [
                        new BoxEl { Direction = 0, MinWidth = 0f, Padding = Gutter(lay), Children =
                            [host.GroupHeadRow(v.Groups[gi], v.Years, lay, pinned: true, _setChip ??= h => _chip = h, _chipOf ??= () => _chip), EndGutter(lay)] },
                        new BoxEl { Height = P.PinnedRule, Fill = Prop.Of(static () => Tok.StrokeDividerDefault) },
                    ],
                };
            }
        }

        /// <summary>[0] what stands over the list: the cover column where it has no room beside it; else nothing.</summary>
        sealed class OverSlot : Component
        {
            public override Element Render()
            {
                var props = UseProps<SlotProps>();
                var host = props.Host;
                var lay = host._lay.Value;
                var (_, glide, kept) = host._over.Value;
                return ClassicPodcastKit.Over(lay, Embed.Comp(props, static () => new ShowHead()), lay.Stacked ? Embed.Comp(props, static () => new ColumnRest()) : null, kept, glide)
                    with { OnBoundsChanged = host._measureOver };
            }
        }

        /// <summary>The page's pinned head.</summary>
        sealed class ShowHead : Component
        {
            public override Element Render()
            {
                var host = UseProps<SlotProps>().Host;
                return ClassicPodcastHead.Of(host._lay.Value, host.Scroll, host._openHead!, host._headSays!);
            }
        }

        /// <summary>The rest of the cover column: it scrolls between the head and the list bar.</summary>
        /// <remarks>Its boundary eases from the skeleton's height to the column's. A title that lands meanwhile and takes a second line would move that glide's aim, and in its
        /// last frames the list would step by the line: what the primary plays keeps the room it waits with until the column has opened. From then on another episode's title
        /// can still take its place (the one the listener is in, which comes over the network while the others were on the disk), so the boundary eases as the label does.</remarks>
        sealed class ColumnRest : Component
        {
            readonly Signal<int> _over = new(0);
            Action? _opened;
            int _openings;
            bool _pending, _bare;

            public override Element Render()
            {
                var host = UseProps<SlotProps>().Host;
                var lay = host._lay.Value;
                ColorF accent = host._accent.Value;
                var hv = host._head!.Value;
                bool pending = hv.Load == PodcastLoad.Pending;
                if (_pending && !pending && hv.Bare) _openings++;
                _pending = pending;
                UseTimeout(_opened ??= () => _over.SetIfChanged(_openings), P.OpeningMs, DepKey.From(_openings));
                bool opening = _over.Value != _openings, lands = !opening && (hv.Bare || _bare);
                _bare = hv.Bare;
                return new BoxEl
                {
                    Direction = 1, MinWidth = 0f,
                    Children =
                    [
                        host.Loads(hv, (v, live) => ClassicPodcastKit.Column(v.Smart is { } s ? [UpLabel(s, accent, holds: opening), .. host.Rest(v, lay)] : [.. host.Rest(v, lay)]), says: false)
                            with { Layout = lands ? ClassicTierMotion.AnswerReflow : null },
                    ],
                };
            }
        }

        /// <summary>[1] the list bar, pinned under the head's band (at the page's top beside the column).</summary>
        sealed class ListBarSlot : Component
        {
            public override Element Render()
            {
                var host = UseProps<SlotProps>().Host;
                var lay = host._lay.Value;
                return ClassicPodcastKit.PinnedBar("cp-listbar",
                    new BoxEl { Direction = 0, Grow = 1f, Basis = 0f, MinWidth = 0f, Padding = Gutter(lay), Children = [host.ListBar(lay), EndGutter(lay)] },
                    P.ListBarH, lay.BandH, host._barStuck, ClassicPodcastKit.PageScope);
            }
        }

        /// <summary>A group label: the lowercase group name with its count, the jump list, Mark all as played.</summary>
        sealed class HeadSlot(PageHost host, IReadSignal<ShowSlot> item) : Component
        {
            NodeHandle _chip;
            Action<NodeHandle>? _setChip;
            Func<NodeHandle>? _chipOf;

            public override Element Render()
            {
                var slot = item.Value;
                var lay = host._lay.Value;
                if (slot.Group is not { } g) return new BoxEl { Height = MathF.Max(P.GroupH, lay.Target) };
                var years = host._p.View.Peek().Years;
                return new BoxEl { Direction = 0, Grow = 1f, Basis = 0f, MinWidth = 0f, Padding = Gutter(lay), Children =
                    [host.GroupHeadRow(g, years, lay, pinned: false, _setChip ??= h => _chip = h, _chipOf ??= () => _chip), EndGutter(lay)] };
            }
        }

        /// <summary>An episode row, the "Load more" foot, the empty line, or the page's foot (More like this), between its gutters. It re-renders only when
        /// its slot's SHAPE changes (the part, the kind, whether the row is its month's card): a recycled slot that rebinds to another episode re-renders the row
        /// alone (<see cref="RowItem"/>), so a fast scroll realising many rows a frame pays for each row's content only.</summary>
        sealed class BodySlot(PageHost host, BoundItemScope<ShowSlot> scope) : Component
        {
            Func<(int Part, PodcastItemKind Kind, bool Lead)>? _shapeOf;
            RowItemProps? _row;
            bool _lead, _eases;
            int _form;

            public override Element Render()
            {
                var item = scope.Item;
                _shapeOf ??= () => (item.Value.Part, item.Value.Kind, item.Value.Lead);
                var shape = UseComputed(_shapeOf).Value;
                // The row turns into its month's card (or back) as the words land: the two are a declared swap, and the slot eases to the new height.
                _eases = shape.Lead != _lead && host._landing!.Lands(scope.Index.Peek());
                if (_eases && host._landing!.Swaps(scope.Index.Peek())) _form++;
                _lead = shape.Lead;
                var lay = host._lay.Value;
                var p = host._p;
                if (shape.Part == FootPart)
                {
                    var hv = host._head!.Value;
                    // While the page takes its other form its content is shorter for a moment, and the scroll must not be cut by it.
                    float room = host._over.Value.Trade == ClassicPodcastKit.FormTrade.None ? 0f : (float)host.Scroll.Viewport;
                    var kids = new List<Element>(2);
                    if (!hv.Similar.IsDefaultOrEmpty)
                    {
                        kids.Add(ClassicPodcastKit.SectionHeader("cp-similar-head", Loc.Get(Strings.Podcast.Pages.MoreLikeThis)));
                        kids.Add(ClassicPodcastKit.MoreLikeThis(hv.Similar, p.OpenUri, lay.Compact, p.CardMenu, p.PlayCard));
                    }
                    return new BoxEl
                    {
                        Key = "cp-foot", Direction = 0, Grow = 1f, Basis = 0f, MinWidth = 0f, Padding = Gutter(lay) with { Bottom = P.MainFoot + R.Space.DockReserve + room },
                        Children = [new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = kids.ToArray() }, EndGutter(lay)],
                    };
                }
                Element body = shape.Kind switch
                {
                    PodcastItemKind.Row => Embed.Comp(_row ??= new RowItemProps(host, scope), static () => new RowItem()) with
                    {
                        Key = "ep-form:" + _form, Enter = _form > 0 ? ClassicTierMotion.SwapFade : null, Exit = ClassicTierMotion.SwapFade,
                    },
                    PodcastItemKind.More => new BoxEl
                    {
                        Key = "cp-more", Direction = 0, Justify = FlexJustify.Center, Padding = new Edges4(0f, P.SectionBottom, 0f, P.SectionBottom),
                        Children = [Button.Create(Loc.Get(Strings.Podcast.Pages.LoadMore), p.LoadMore) with { Key = "load-more" }],
                    },
                    PodcastItemKind.Empty => new BoxEl
                    {
                        Key = "cp-empty", Direction = 0, Gap = P.SectionGap, AlignItems = FlexAlign.Center, Wrap = true, Padding = new Edges4(0f, P.EmptyPad, 0f, P.EmptyPad),
                        Children = [Body(Loc.Get(Strings.Podcast.Pages.NoMatch)) with { Color = Tok.TextSecondary },
                            HyperlinkButton.Create(Loc.Get(Strings.Podcast.Pages.ClearFilter), p.ClearFilter)],
                    },
                    _ => new BoxEl(),
                };
                return new BoxEl
                {
                    Direction = 0, Grow = 1f, Basis = 0f, MinWidth = 0f, Padding = Gutter(lay), Layout = _eases ? ClassicTierMotion.AnswerReflow : null,
                    OnBoundsChanged = shape.Lead ? host._starts : null,
                    Children = [new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = [body] }, EndGutter(lay)],
                };
            }
        }

        sealed record RowItemProps(PageHost Host, BoundItemScope<ShowSlot> Scope);

        /// <summary>The episode row of a row slot: ONE row per slot (a constant key), so a recycled slot re-renders its row for the new episode instead of
        /// mounting a new one.</summary>
        sealed class RowItem : Component
        {
            public override Element Render()
            {
                var p = UseProps<RowItemProps>();
                var host = p.Host;
                var lay = host._lay.Value;
                var slot = p.Scope.Item.Value;
                return slot.Vm is { } vm
                    ? ClassicPodcastKit.EpisodeRow(vm, lay, lay.RowDescription, host._accent.Value, host._verbs!, slot.Lead, slot.Numbered,
                        lands: host._landing!.Lands(p.Scope.Index.Peek()), eases: slot.Lead && host._over.Value.Trade != ClassicPodcastKit.FormTrade.None) with { Key = "ep-slot" }
                    : new BoxEl();
            }
        }

        // ── the list bar ──

        Element ListBar(ClassicPodcastLayout lay)
        {
            var p = _p;
            if (_words is null)
            {
                var filters = s_placeholder.Filters;
                _words = new Controls.Words.Word[filters.Length];
                for (int i = 0; i < _words.Length; i++)
                {
                    int ix = i;
                    _words[i] = new Controls.Words.Word(
                        Prop.Of(() => _p.View.Value.Filters is { Length: > 0 } f && ix < f.Length ? f[ix].Label : s_placeholder.Filters[ix].Label),
                        Prop.Of(() => _p.View.Value.Filters is { Length: > 0 } f && ix < f.Length ? f[ix].CountText : ""));
                }
            }
            var accent = _accent;
            var kids = new List<Element>(4);
            bool searching = lay.Compact && _searchOpen.Value;
            if (searching)
                kids.Add(Swap("tb:search-field", true, SearchBox(lay, fill: true)));
            else if (lay.FilterMenu)
                kids.Add(Swap("tb:filter-menu", true, Embed.Comp(_p, static () => new FilterMenu()) with { Key = "tb:filter-menu:host" }));
            else
                kids.Add(Swap("tb:filters", true, Controls.Words.Rail(_words, _filterIx, () => accent.Value, onSelect: i => _p.SetFilter((PodcastFilter)i), fit: true,
                    shift: Design.Reveal.Shift)));
            if (lay.Compact)
                kids.Add(Controls.Named(Controls.IconAction(searching ? Icons.Cancel : Icons.Search, () => _searchOpen.Value = !_searchOpen.Peek(), size: lay.Target) with { Key = "tb:search" },
                    Loc.Get(Strings.Podcast.Pages.Search)));
            else kids.Add(Swap("tb:find-box", false, SearchBox(lay, fill: false)));
            string sortWord = Loc.Get(p.Oldest.Value ? Strings.Podcast.Pages.OldestFirst : Strings.Podcast.Pages.NewestFirst);
            kids.Add(Controls.Named(Controls.IconAction(Icons.Sort, p.ToggleSort, size: lay.Target) with { Key = "tb:sort" }, sortWord));
            return new BoxEl
            {
                Key = "cp-listbar:row", Direction = 0, Gap = P.ListBarGap, AlignItems = FlexAlign.Center, Height = P.ListBarH, Grow = 1f, Basis = 0f, MinWidth = 0f,
                Children = kids.ToArray(),
            };
        }

        static BoxEl Swap(string key, bool fill, Element body) => new()
        {
            Key = key, Direction = 0, AlignItems = FlexAlign.Center, Grow = fill ? 1f : 0f, Basis = fill ? 0f : float.NaN, Shrink = fill ? 1f : 0f, MinWidth = 0f,
            Enter = ClassicTierMotion.SwapFade, Exit = ClassicTierMotion.SwapFade, Children = [body],
        };

        Element SearchBox(ClassicPodcastLayout lay, bool fill) => new BoxEl
        {
            Key = "tb:find", Shrink = 0f, Grow = fill ? 1f : 0f, MinWidth = 0f,
            Children = [AutoSuggestBox.Create(s_noSuggest, Loc.Get(Strings.Podcast.Pages.Search),
                width: fill ? P.SearchWSmall : lay.Tier == WidthTier.Small ? P.SearchWSmall : P.SearchW, text: _p.Query(), queryIcon: Icons.Search, grow: fill ? 1f : 0f)],
        };

        static readonly string[] s_noSuggest = [];

        // ── a group label ──

        /// <remarks>A month's label says its year where the year opens in the list and wherever it is <paramref name="pinned"/> (the list scrolled
        /// away from the label that said it); the other groups say their count. <paramref name="realized"/> / <paramref name="chip"/>: the label's own
        /// node, kept by the slot that mounts it: the Jump to list opens under THIS label (a label keyed by its group stood twice, in the list and
        /// pinned, and the list opened on whichever mounted last, even after it had gone).</remarks>
        Element GroupHeadRow(PodcastGroup g, ImmutableArray<PodcastYear> years, ClassicPodcastLayout lay, bool pinned, Action<NodeHandle> realized,
            Func<NodeHandle> chip)
        {
            var p = _p;
            bool jumps = years.Length > 1;
            string key = g.Key;
            var labelKids = new List<Element>(3)
            {
                new TextEl(g.Title) { Size = P.GroupLabelSize, LineHeight = P.GroupLabelLine, Weight = P.Strong, Color = Tok.TextSecondary, Case = TextCase.Lower, Wrap = TextWrap.NoWrap },
            };
            string beside = g.YearText.Length > 0 ? (pinned || g.OpensYear ? g.YearText : "") : g.CountText;
            if (beside.Length > 0) labelKids.Add(new TextEl(beside) { Size = P.GroupLabelSize, LineHeight = P.GroupLabelLine, Color = Tok.TextTertiary });
            if (jumps) labelKids.Add(Icon(Icons.ChevronDown, P.SplitChevron, Tok.TextTertiary));
            var headKids = new List<Element>(3)
            {
                new BoxEl
                {
                    Key = "gh:jump:" + key, Direction = 0, Gap = P.GroupGap, AlignItems = FlexAlign.Center, Height = lay.Target, Shrink = 0f,
                    Padding = new Edges4(P.FilterPadX, 0f, P.FilterPadX, 0f), Margin = new Edges4(-P.FilterPadX, 0f, 0f, 0f), Corners = Radii.ControlAll,
                    Fill = Tok.FillSubtleTransparent, HoverFill = jumps ? Tok.FillSubtleSecondary : Tok.FillSubtleTransparent,
                    PressedFill = jumps ? Tok.FillSubtleTertiary : Tok.FillSubtleTransparent, Role = AutomationRole.Button, Focusable = jumps,
                    Cursor = jumps ? CursorId.Hand : CursorId.Arrow,
                    OnRealized = realized, OnClick = jumps ? () => OpenJump(years, chip) : null,
                    Children = labelKids.ToArray(),
                },
                new BoxEl { Grow = 1f },
            };
            if (g.Fresh) headKids.Add(HyperlinkButton.Create(Loc.Get(Strings.Podcast.Pages.MarkAllPlayed), p.MarkFreshPlayed) with { Key = "gh:mark" });
            return new BoxEl
            {
                Key = "gh", Direction = 0, Height = MathF.Max(P.GroupH, lay.Target), AlignItems = FlexAlign.Center, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = headKids.ToArray(),
            };
        }

        void OpenJump(ImmutableArray<PodcastYear> years, Func<NodeHandle> anchor)
        {
            if (_jump is { IsOpen: true } open) { open.Close(); return; }
            if (Controls.IsNullOverlay(_overlay) || anchor().IsNull) return;
            OverlayHandle? opened = null;
            opened = _overlay!.Open(anchor, () => JumpGrid(years, () => opened?.Close()), FlyoutPlacement.BottomEdgeAlignedLeft,
                new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss) { ConstrainToRootBounds = false });
            _jump = opened;
        }

        Element JumpGrid(ImmutableArray<PodcastYear> years, Action close)
        {
            var rows = new List<Element>();
            for (int i = 0; i < years.Length; i += P.JumpCols)
            {
                var cells = new Element[P.JumpCols];
                for (int c = 0; c < P.JumpCols; c++)
                {
                    if (i + c >= years.Length) { cells[c] = new BoxEl { Grow = 1f, Basis = 0f }; continue; }
                    var y = years[i + c];
                    cells[c] = new BoxEl
                    {
                        Key = "jump:" + y.Label, Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Height = P.JumpCellH, Justify = FlexJustify.Center,
                        Padding = new Edges4(P.JumpPad, 0f, P.JumpPad, 0f), Corners = Radii.ControlAll, Fill = Tok.FillControlDefault,
                        HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary, BorderWidth = 1f, BorderBrush = Tok.ControlElevationBorder,
                        Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand,
                        OnClick = () => { close(); JumpToYear(y.Year); },
                        Children = [Subtitle(y.Label), Caption(y.Count) with { Color = Tok.TextTertiary }],
                    };
                }
                rows.Add(new BoxEl { Direction = 0, Gap = P.JumpGap, Children = cells });
            }
            return new BoxEl
            {
                Key = "cp-jump", Direction = 1, Gap = P.JumpGap, Width = P.JumpW, Padding = Edges4.All(P.JumpPad),
                Children = [BodyStrong(Loc.Get(Strings.Podcast.Pages.JumpTo)), .. rows],
            };
        }

        /// <summary>Jump to a year: its label to the top of the list, under the pinned list bar.</summary>
        void JumpToYear(int year)
        {
            var v = _p.View.Peek();
            for (int k = 0; k < v.Items.Length; k++)
            {
                var it = v.Items[k];
                if (it.Kind != PodcastItemKind.Group || (uint)it.Group >= (uint)v.Groups.Length || v.Groups[it.Group].Year != year) continue;
                // The label's own place in the list's measured layout, parked where the pinned label stands.
                Scroll.ScrollTo(Math.Max(0.0, _measured!.OffsetOf(PrefixCount + k, 0f) - _lay.Peek().BandH - P.ListBarH), ScrollMove.Immediate);
                return;
            }
        }
    }
}
