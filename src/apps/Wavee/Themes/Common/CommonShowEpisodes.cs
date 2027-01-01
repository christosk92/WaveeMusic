// ── Themes/Common/CommonShowEpisodes.cs — the library's plain episode list of a picked podcast (owner, 2026-11-29) ─────────────────────────────────
//
// `ViewKeys.LibraryShowEpisodes`: Library > Podcasts with a show picked. The owner: "can we literally just show a list of episodes as a list, literally
// that. nothing more ... its great for the detail page but here just a simple list". So the column is ONE virtualised list of the show's episodes,
// newest first, one compact row each, and nothing above it (the show's own page keeps the hero, the actions, About, the filters and the month groups).
//
//   SkelRegionEl (pending until the show's first page lands; the shimmer is this list over placeholder episodes, at the loaded row size)
//   └─ "lib-eps:list" ItemsView over PodcastShowView.Episodes (bound slots, a fixed extent: the library navigator's row extent)
//      └─ "lib-ep" a row: [play lane] [title / meta line / bar] […]
//            the play lane    the play button on hover, Pause (in the accent) on the episode playing; the lane keeps its width at rest, as the
//                             navigator's art does, so the titles stand on one line down the list
//            the title        one line, ellipsized; the accent while it plays, quiet once played
//            the meta line    "#98 · 14 Nov · 1 hr 17 min"; "45 min left" in place of the length while in progress, "Played" once played
//            the bar          a thin bar under it while in progress (always laid out, painted only then: no row changes height)
//            the "…"          on hover; it and a right-click open the episode's menu (the show page's)
//      A click opens the episode (the show page's rows' verb); Enter and the play button play it (or pause the one playing).
//
// The row's LOOK is the structure's (`ShowEpisodesLook`): its insets, its type ramp, its plate's corners and hover, its target size, each the same as its
// library navigator's rows. Nothing here reads a palette beyond the neutral text roles and the accent.

using System.Collections.Immutable;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using ER = Wavee.Themes.Common.CommonShowEpisodesRules;

namespace Wavee.Themes.Common;

/// <summary>How a structure draws the plain episode list's rows: the same insets, type and plate as its library navigator's rows.</summary>
internal sealed record ShowEpisodesLook
{
    /// <summary>The list's insets in the column (the row plates stand inside them). The side insets follow the tier (a borrowing structure's page
    /// trail), so they are air that eases (<see cref="Air"/>), never padding that snaps.</summary>
    public required Edges4 ListPad { get; init; }
    /// <summary>How the side air eases when a tier crossing moves it: the structure's width reflow.</summary>
    public required LayoutTransition Air { get; init; }
    /// <summary>The plate's padding before the play lane and after the "…".</summary>
    public required float PadStart { get; init; }
    public required float PadEnd { get; init; }
    /// <summary>The play lane's width (the navigator row's art) and the gap after it, between the cells.</summary>
    public required float Lane { get; init; }
    public required float Gap { get; init; }
    /// <summary>The play button's and the "…"'s edge (the tier's target size).</summary>
    public required float Act { get; init; }
    public required CornerRadius4 Corners { get; init; }
    public required ColorF Hover { get; init; }
    public required ColorF Pressed { get; init; }
    /// <summary>The navigator row's title and line types (a STATIC delegate each, so equal looks compare equal).</summary>
    public required Func<string, TextEl> Title { get; init; }
    public required Func<string, TextEl> Meta { get; init; }
}

/// <summary>The plain episode list (WinUI, Classic and Zune register it with their own <see cref="ShowEpisodesLook"/>).</summary>
internal static class CommonShowEpisodes
{
    public static Element View(LibraryShowEpisodesProps p, ShowEpisodesLook look)
        => Embed.Comp(new HostProps(p, look), static () => new ListHost());

    sealed record HostProps(LibraryShowEpisodesProps P, ShowEpisodesLook Look);

    static readonly PodcastEpisodeVm s_none = new("", "", "", 0, false, "", 0, "", "", 0f, PodcastRowState.Unplayed, false, false, false, false, 0, false, null);

    /// <summary>The loading state's episodes: the list's own rows over words of a row's usual length.</summary>
    static readonly PodcastShowView s_placeholder = Placeholder();

    static PodcastShowView Placeholder()
    {
        var rows = ImmutableArray.CreateBuilder<PodcastEpisodeVm>(ER.SeedRows);
        for (int i = 0; i < ER.SeedRows; i++)
            rows.Add(s_none with { Id = "seed:" + i, Title = "Episode title for a placeholder row", Date = "12 Nov", Length = "1 hr 10 min", Playable = true });   // loc-allow: skeleton shimmer seed — the words only size the bars
        return PodcastShowView.Empty with { Episodes = rows.MoveToImmutable() };
    }

    /// <summary>"#98 · 14 Nov · 1 hr 17 min": the number, the date, then where the listener is (the time left, Played) or else the length, and the
    /// lock tag of an episode that cannot be played. Formatted when a slot binds to another episode, never per frame.</summary>
    static string MetaOf(PodcastEpisodeVm vm)
    {
        string state = vm.State switch
        {
            PodcastRowState.InProgress when vm.Left.Length > 0 => vm.Left,
            PodcastRowState.Played => Loc.Get(Strings.Podcast.Pages.Played),
            _ => vm.Length,
        };
        string line = vm.Numeral.Length > 0 ? ER.NumberSign + vm.Numeral : "";
        line = Join(Join(line, vm.Date), state);
        return Join(line, vm.Lock);
    }

    static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + ER.Dot + b;

    sealed class ListHost : Component
    {
        LibraryShowEpisodesProps _p = null!;
        ShowEpisodesLook _look = null!;
        IOverlayService? _overlay;
        readonly Signal<PodcastShowView> _seed = new(s_placeholder);
        BoundItemsSource<PodcastEpisodeVm>? _items, _seedItems;
        ListOptions<PodcastEpisodeVm>? _options, _seedOptions;
        Func<BoundItemScope<PodcastEpisodeVm>, Element>? _row;
        Func<bool>? _pending, _failed, _emptyOf;
        Memo<bool>? _empty;
        Func<Element>? _content, _shimmer, _onFailed;
        Action<int, int>? _range;
        int _askedAt = -1;

        public override Element Render()
        {
            var hp = UseProps<HostProps>();
            _p = hp.P;
            _look = hp.Look;
            _overlay = UseContext(Overlay.Service);
            _pending ??= () => _p.View.Value.Load == PodcastLoad.Pending;
            _failed ??= () => _p.View.Value.Load == PodcastLoad.Failed;
            _emptyOf ??= () => _p.View.Value is { Load: PodcastLoad.Ready, Episodes.Length: 0 };
            _empty = UseComputed(_emptyOf);
            _row ??= Row;
            _range ??= OnRange;
            _content ??= Content;
            _shimmer ??= Shimmer;
            _onFailed ??= () => Controls.Vacancy(Controls.VacancyVoice.Error, Controls.VacancyScale.Compact, onAction: _p.Retry);
            var pad = _look.ListPad;
            return new BoxEl
            {
                Key = "lib-eps", Direction = 0, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true,
                Children =
                [
                    new BoxEl { Key = "lib-eps:lead", Width = pad.Left, Shrink = 0f, HitTestVisible = false, Animate = _look.Air },
                    new BoxEl
                    {
                        Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, Padding = new Edges4(0f, pad.Top, 0f, pad.Bottom),
                        Children =
                        [
                            new SkelRegionEl(_pending, _failed, _content, _shimmer, _onFailed, SkelReveal.FadeOnly,
                                SkeletonStyle.Default with { DeriveComponents = true }, Group: null, SmoothResize: false),
                        ],
                    },
                    new BoxEl { Key = "lib-eps:trail", Width = pad.Right, Shrink = 0f, HitTestVisible = false, Animate = _look.Air },
                ],
            };
        }

        /// <summary>The list, or the quiet empty line for a show with no episodes.</summary>
        Element Content()
        {
            if (_empty?.Value == true) return Controls.Vacancy(Controls.VacancyVoice.Empty, Controls.VacancyScale.Compact);
            _items ??= BoundItems.Project(_p.View, static v => v.Episodes.Length, static (v, i) => (uint)i < (uint)v.Episodes.Length ? v.Episodes[i] : s_none, s_none);
            _options ??= new ListOptions<PodcastEpisodeVm>
            {
                SelectionMode = ItemsSelectionMode.None, Selector = SelectorVisual.None, Grow = 1f, OnVisibleRange = _range,
                Scroll = new ScrollOptions { ScrollKey = "lib-eps:" + _p.RouteKey },
            };
            return ItemsView.CreateBound(_items, _row!, RepeatLayout.Stack(User.NavRowExtent), _options) with { Key = "lib-eps:list" };
        }

        /// <summary>The loading state: the same list over the placeholder episodes (no scroll key: it is never the list the reader scrolls).</summary>
        Element Shimmer()
        {
            _seedItems ??= BoundItems.Project(_seed, static v => v.Episodes.Length, static (v, i) => (uint)i < (uint)v.Episodes.Length ? v.Episodes[i] : s_none, s_none);
            _seedOptions ??= new ListOptions<PodcastEpisodeVm> { SelectionMode = ItemsSelectionMode.None, Selector = SelectorVisual.None, Grow = 1f };
            return ItemsView.CreateBound(_seedItems, _row!, RepeatLayout.Stack(User.NavRowExtent), _seedOptions);
        }

        /// <summary>The next page of the membership as the list's end comes into view: once per length (the ask lands as a longer list).</summary>
        void OnRange(int first, int last)
        {
            var v = _p.View.Peek();
            int n = v.Episodes.Length;
            if (!v.HasMore || n == 0 || last < n - ER.LoadAhead || _askedAt == n) return;
            _askedAt = n;
            _p.LoadMore();
        }

        /// <summary>One recycled slot: built once, its words and states bound to the episode the slot holds.</summary>
        Element Row(BoundItemScope<PodcastEpisodeVm> scope)
        {
            var item = scope.Item;
            var p = _p;
            var look = _look;
            var hover = new Signal<bool>(false);
            Func<bool> playing = () => p.Playing.Value is { } id && id.Length > 0 && id == item.Value.Id;
            Action play = () => { if (item.Peek().Id is { Length: > 0 } id) p.Play(id); };

            Element lane = new BoxEl
            {
                Key = "lib-ep:lane", Width = look.Lane, Height = look.Act, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Children =
                [
                    new BoxEl
                    {
                        Key = "lib-ep:play", Width = look.Act, Height = look.Act, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                        Corners = CornerRadius4.All(look.Act / 2f), Fill = ColorF.Transparent, HoverFill = Tok.FillSubtleSecondary, PressedFill = Tok.FillSubtleTertiary,
                        Cursor = CursorId.Hand, Role = AutomationRole.Button, BlocksDragArm = true, OnClick = play,
                        Opacity = Prop.Of(() => playing() || hover.Value && item.Value.Playable ? 1f : 0f),
                        Children =
                        [
                            Icon(Icons.Play, ER.PlayGlyph) with
                            {
                                Text = Prop.Of(() => playing() ? Icons.Pause : Icons.Play),
                                Color = Prop.Of(() => playing() ? Tok.AccentTextPrimary : Tok.TextPrimary),
                            },
                        ],
                    },
                ],
            };

            Element text = new BoxEl
            {
                Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Gap = ER.LineGap, Justify = FlexJustify.Center,
                Children =
                [
                    look.Title("") with
                    {
                        Key = "lib-ep:title", Text = scope.Text(static vm => vm.ShortTitle), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis,
                        MinWidth = 0f, Shrink = 1f,
                        Color = Prop.Of(() => playing() ? Tok.AccentTextPrimary : item.Value.State == PodcastRowState.Played ? Tok.TextSecondary : Tok.TextPrimary),
                    },
                    look.Meta("") with
                    {
                        Key = "lib-ep:meta", Text = scope.Text(static vm => MetaOf(vm)), MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis,
                        MinWidth = 0f, Shrink = 1f, Color = Tok.TextSecondary,
                    },
                    new BoxEl
                    {
                        Key = "lib-ep:bar", Direction = 0, Height = ER.BarH, MaxWidth = ER.BarMaxW, Shrink = 0f, Margin = new Edges4(0f, ER.BarTop, 0f, 0f),
                        Corners = CornerRadius4.All(ER.BarH / 2f), Fill = Tok.StrokeControlStrongDefault with { A = ER.TrackAlpha }, ClipToBounds = true,
                        HitTestVisible = false, Opacity = Prop.Of(() => item.Value.State == PodcastRowState.InProgress ? 1f : 0f),
                        Children =
                        [
                            new BoxEl
                            {
                                Grow = 1f, Fill = Tok.AccentDefault, TransformOriginX = 0f,
                                Transform = Prop.Of(() => Affine2D.Scale(MathF.Max(0.001f, Math.Clamp(item.Value.Progress, 0f, 1f)), 1f)),
                            },
                        ],
                    },
                ],
            };

            Element more = Controls.IconAction(Icons.More, null, requestsContext: true, size: look.Act) with
            {
                Key = "lib-ep:more", BlocksDragArm = true, Opacity = Prop.Of(() => hover.Value ? 1f : 0f),
            };

            DragSource? drag = p.RowDrag is { } rowDrag ? Wavee.Drag.Source(() => rowDrag(item.Peek().Id)) : null;
            BoxEl row = new()
            {
                Key = "lib-ep", Direction = 0, AlignItems = FlexAlign.Center, Gap = look.Gap, MinWidth = 0f, Height = User.NavRowPlate,
                Margin = new Edges4(0f, User.NavRowMarginY, 0f, User.NavRowMarginY), Padding = new Edges4(look.PadStart, 0f, look.PadEnd, 0f),
                Corners = look.Corners, Fill = ColorF.Transparent, HoverFill = look.Hover, PressedFill = look.Pressed, BrushTransitionMs = Design.Motion.Faster,
                Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true,
                OnClick = () => { if (item.Peek().Id is { Length: > 0 } id) p.Open(id); },
                OnKeyDown = e =>
                {
                    if (e.KeyCode != Keys.Enter) return;
                    play();
                    e.Handled = true;
                },
                OnHoverMove = _ => hover.SetIfChanged(true), OnPointerExit = () => hover.SetIfChanged(false), Draggable = drag,
                Children = [lane, text, more],
            };
            var overlay = _overlay;
            return overlay is null || Controls.IsNullOverlay(overlay) ? row : ContextSheets.Attach(row, overlay, () => p.RowMenu(item.Peek().Id));
        }
    }
}
