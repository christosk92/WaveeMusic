// ── Themes/Common/CommonPlayerPictures.cs — the tiles of the list of pictures ─────────────────────────────────────────
//
// Both players offer the same list (`PlayerPictures`) and draw it with these tiles: the full screen in its panel, the mini player in its options. A list
// says where it reads and what a press does (`Source`); how many tiles stand in a row and how large they are is the place's.
//
// The visualizers' tiles move while they are looked at (the chosen one, its neighbours, the one under the pointer or the keys: `Catalog.LodFor`); every
// other tile is a still. The tiles are one stop for Tab: the arrows move among them, Enter and Space pick.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonPlayerPictures
{
    /// <summary>A record's, a disc's or a tape's tile: its printed label is part of the picture, not words to read (the lint's shell policies name the key).</summary>
    const string DeckKey = "deco:deck:";

    /// <summary>How far the chosen tile's outline reaches past its picture: every tile keeps the room for it.</summary>
    public const float Ring = S.TileOutline + S.TileOutlineGap;

    /// <summary>One player's list: the picture that is chosen, whether or not this song has it; what a press does; the playing cover ("" = none).</summary>
    public sealed record Source(Func<PlayerPicture> Chosen, Action<PlayerPicture> Pick, Func<string> Cover);

    /// <summary>The list's tiles in rows, scrolled.</summary>
    /// <param name="Covers">How many of <paramref name="Items"/> stand before the visualizers.</param>
    /// <param name="W">A tile's width with its outline's room, and <paramref name="H"/> its picture's height with it.</param>
    /// <param name="Gap">Between two tiles; <paramref name="RowGap"/> is the air under a row's names, more than the names keep to their own pictures.</param>
    /// <param name="Side">The air beside the tiles.</param>
    /// <param name="U">The unit its words are set in.</param>
    /// <param name="Open">The list is in sight: it comes with the chosen tile in view.</param>
    /// <param name="End">What stands after the last tile.</param>
    public sealed record GridProps(Stage.StageCtx Stage, Source Source, PlayerPicture[] Items, int Covers, int Cols, float W, float H, float Gap, float RowGap, float Side, float U, string ScrollKey, bool Open, Element? End);

    /// <summary>A row of tiles with its name line and the air under it.</summary>
    public static float RowOf(float tileH, float rowGap, float u, StageStyle style) => tileH + style.Label.LineAt(u) + rowGap;

    /// <summary>What the tiles share: which one the pointer rests on, the one Tab stops at (the arrows move it), and the one that has the focus.</summary>
    sealed class Cells
    {
        public readonly Signal<int> Hovered = new(-1), Cursor = new(-1), Focused = new(-1);
        /// <summary><see cref="Hovered"/> once the pointer has rested (the grid installs it before a tile reads it).</summary>
        public IReadSignal<int> Resting;
        public readonly NodeHandle[] Nodes = new NodeHandle[PlayerPictures.Most];

        public Cells() => Resting = Hovered;

        /// <summary>The tile that is looked at besides the chosen one.</summary>
        public int Looked() => Resting.Value is >= 0 and int hovered ? hovered : Focused.Value;
    }

    public sealed class Grid : Component
    {
        readonly Cells _cells = new();
        InputHooks? _hooks;
        bool _open;   // the list was in sight already

        public override Element Render()
        {
            var p = UseProps<GridProps>();
            var c = p.Stage.Colours.Value;
            var style = StageStyle.Active;
            var cells = _cells;
            _hooks = UseContext(InputHooks.Current);
            cells.Resting = UseDebouncedValue((IReadSignal<int>)cells.Hovered, S.TileRestMs);
            var items = p.Items;
            float u = p.U, gap = p.Gap, rowGap = p.RowGap;

            // what stands for the cover, then the visualizers
            int[] sizes = [p.Covers, items.Length - p.Covers];
            var sections = new List<Element>(items.Length);
            for (int g = 0, start = 0; g < sizes.Length; start += sizes[g++])
            {
                if (g > 0)
                    sections.Add(style.Heading.One(Loc.Get(Strings.Stage.Mode.Visualizer), u, c.Ink, S.GroupHead) with
                    {
                        Key = "group:" + g, Margin = new Edges4(Ring, S.HeadingGap * u, 0f, 0f),
                    });
                for (int first = 0; first < sizes[g]; first += p.Cols)
                {
                    var tiles = new Element[Math.Min(p.Cols, sizes[g] - first)];
                    for (int i = 0; i < tiles.Length; i++)
                    {
                        int index = start + first + i;
                        tiles[i] = Embed.Comp(new Tile.Props(p.Stage, p.Source, cells, items[index], index, index - p.Covers, p.W, p.H, u), static () => new Tile()) with { Key = items[index].Key };
                    }
                    sections.Add(new BoxEl { Key = "row:" + g + ":" + first, Direction = 0, Gap = gap, Shrink = 0f, Children = tiles });
                }
            }

            // the list opens on the chosen tile, and keeps a tile that is picked in sight: its settings may take the room under it
            int chosen = Array.IndexOf(items, p.Source.Chosen());
            bool open = p.Open;
            UseLayoutEffect(() =>
            {
                if (open && chosen >= 0) Show(chosen, _open && !Design.Reduced ? ScrollMove.Glide : ScrollMove.Immediate);
                _open = open;
            }, DepKey.From(chosen, open ? 1 : 0, 0, 0));
            // and that tile is where Tab comes in, until the arrows have moved on from it
            UseLayoutEffect(() => { if (cells.Focused.Peek() < 0) cells.Cursor.SetIfChanged(Math.Max(0, chosen)); }, DepKey.From(chosen, open ? 1 : 0, 0, 0));

            return new BoxEl
            {
                Grow = 1f, MinHeight = 0f, Direction = 1,
                Children =
                [
                    new ScrollEl
                    {
                        Key = "pictures:list", Grow = 1f, MinHeight = 0f, AutoEdgeFade = true, SuppressScrollBar = false, ScrollKey = p.ScrollKey, Margin = new Edges4(0f, 0f, -S.BarLane, 0f),
                        Content = new BoxEl
                        {
                            Direction = 1, Gap = rowGap, Padding = new Edges4(p.Side, 0f, p.Side + S.BarLane, rowGap),
                            Children =
                            [
                                new BoxEl
                                {
                                    Key = "pictures:tiles", Direction = 1, Gap = rowGap, OnKeyDown = e => OnKey(e, p, sizes),
                                    Children = sections.ToArray(),
                                },
                                p.End ?? new BoxEl { Visible = false },
                            ],
                        },
                    },
                ],
            };
        }

        void Show(int index, ScrollMove move)
        {
            if ((uint)index < (uint)_cells.Nodes.Length && _cells.Nodes[index] is { IsNull: false } node && Context.Scene is { } scene)
                scene.BringIntoView(node, float.NaN, move, S.TileInView);
        }

        /// <summary>The arrows move the focus among the tiles and do not reach the player's own keys from here; Enter and Space press the tile.</summary>
        void OnKey(KeyEventArgs e, GridProps p, int[] sizes)
        {
            if (e.Handled || e.Ctrl || e.Alt) return;
            int next = Stage.TileNav.Move(Math.Clamp(_cells.Cursor.Peek(), 0, p.Items.Length - 1), e.KeyCode, p.Cols, sizes);
            if (next < 0) return;
            e.Handled = true;
            _cells.Cursor.SetIfChanged(next);
            if (_cells.Nodes[next] is { IsNull: false } tile) _hooks?.FocusNode?.Invoke(tile, true);
            Show(next, Design.Reduced ? ScrollMove.Immediate : ScrollMove.Glide);
        }
    }

    /// <summary>One picture: its likeness, its name, and around the chosen one a line in the accent.</summary>
    sealed class Tile : Component
    {
        public sealed record Props(Stage.StageCtx Stage, Source Source, Cells Cells, PlayerPicture Item, int Index, int FaceIndex, float W, float H, float U);

        readonly Signal<bool> _moves = new(false);
        readonly Action<NodeHandle> _realized;
        Props? _p;

        public Tile() => _realized = h => { if (_p is { } p) p.Cells.Nodes[p.Index] = h; };

        public override Element Render()
        {
            var p = _p = UseProps<Props>();
            var st = p.Stage;
            var cells = p.Cells;
            var item = p.Item;
            int index = p.Index;
            var c = st.Colours.Value;
            var style = StageStyle.Active;
            bool chosen = p.Source.Chosen() == item, here = UseIsActive().Value;
            UseSignalEffect(() =>
            {
                var now = _p!;
                var picked = now.Source.Chosen();
                int looked = cells.Looked() - now.Index + now.FaceIndex;
                _moves.SetIfChanged(item.IsFace && Visualizer.Catalog.LodFor(now.FaceIndex, picked.IsFace ? Visualizer.Catalog.IndexOf(picked.Face) : -1, looked) == Visualizer.Lod.Preview);
            });
            bool moves = _moves.Value && here, stop = UseComputed(() => _p!.Cells.Cursor.Value == _p.Index).Value;
            Visualizer.UseScopeReader(Context, st.Slab, moves && Visualizer.Catalog.UsesScope(item.Face));

            float w = p.W - 2f * Ring, h = p.H - 2f * Ring, corner = S.TileCorner * style.PictureCorner;
            var tile = new BoxEl
            {
                Width = p.W, Shrink = 0f, Direction = 1, OnRealized = _realized,
                Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Role = AutomationRole.RadioButton, Focusable = true, TabStop = stop, AllowFocusOnInteraction = false, FocusVisualMargin = Edges4.All(-S.TileOutline), Cursor = CursorId.Hand,
                OnClick = () => { cells.Cursor.SetIfChanged(index); p.Source.Pick(item); },
                OnFocusChanged = got =>
                {
                    if (got) (cells.Cursor.Value, cells.Focused.Value) = (index, index);
                    else if (cells.Focused.Peek() == index) cells.Focused.Value = -1;
                },
                OnHoverMove = _ => cells.Hovered.SetIfChanged(index),
                OnPointerExit = () => { if (cells.Hovered.Peek() == index) cells.Hovered.Value = -1; },
                Children =
                [
                    new BoxEl
                    {
                        Width = p.W, Height = p.H, ZStack = true, Corners = CornerRadius4.All(corner > 0f ? corner + Ring : 0f), HitTestVisible = false, FocusRingHost = true,
                        BorderWidth = S.TileOutline, BorderColor = chosen ? c.Accent : ColorF.Transparent,
                        Children =
                        [
                            new BoxEl
                            {
                                Width = w, Height = h, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, ZStack = true, ClipToBounds = true, Corners = CornerRadius4.All(corner), Fill = c.Lit,
                                Children = [Likeness(st, in item, p.Source.Cover(), w, h, moves, c)],
                            },
                        ],
                    },
                    style.Label.One(Loc.Get(item.NameKey), p.U, chosen ? c.Ink : c.Soft) with { HoverColor = c.Ink, Weight = chosen ? (ushort)600 : style.Label.Weight, Margin = new Edges4(Ring, 0f, Ring, 0f) },
                ],
            };
            return item.IsFace ? ToolTip.Wrap(tile, Loc.Get(Visualizer.TipKey(item.Face))) : tile;
        }
    }

    /// <summary>What a tile shows of its picture.</summary>
    static Element Likeness(Stage.StageCtx st, in PlayerPicture item, string cover, float w, float h, bool moves, in PlayerColours c)
    {
        if (item.IsFace)
        {
            // another key, another visualizer: a still must not keep a moving one's state
            var palette = st.Palette.Value;
            return new BoxEl
            {
                Key = moves ? "live" : "still", Width = w, Height = h,
                Children = [Visualizer.Face(item.Face, moves ? st.Slab : st.PosterSlab, in palette, new Visualizer.FaceSpec(w, h, Preview: true, CoverUrl: null, Poster: !moves))],
            };
        }
        float side = MathF.Floor(S.TileStill * h);
        switch (item.Kind)
        {
            case Stage.PictureKind.Vinyl or Stage.PictureKind.Cd or Stage.PictureKind.Cassette or Stage.PictureKind.Reel:
                return Middle(new BoxEl { Key = DeckKey + item.Kind, HitTestVisible = false, Children = [Stage.DeckPicture(st, item.Kind, side, still: true)] });
            case Stage.PictureKind.Canvas:
            {
                string still = CanvasVideo.Current.Value is { Shows: true, Poster: { Length: > 0 } poster } ? poster : cover;
                return Middle(Art(still, MathF.Floor(side * S.TileCanvas), side, Radii.Control));
            }
            case Stage.PictureKind.Artist:
                return Stage.ArtistPhoto(st.RowValue()) is { Length: > 0 } photo ? Art(photo, w, h, 0f) : Middle(P.GlyphOf(Icons.Contact, S.TileSign * h, c.Soft));
            case Stage.PictureKind.Video:
                return new BoxEl
                {
                    Width = w, Height = h, ZStack = true,
                    Children =
                    [
                        Art(cover, w, h, 0f),
                        Stage.Layer with { Fill = S.ShadowInk with { A = S.ShadowDark } },
                        Middle(P.GlyphOf(Icons.Movie, S.TileSign * h, Tok.MediaLetterbox.A > 0f ? ColorContrast.PickContrast(Tok.MediaLetterbox) : c.Ink)),
                    ],
                };
            default:
                return Middle(Art(cover, side, side, Radii.Control));
        }
    }

    static Element Art(string url, float w, float h, float corner) => Controls.Artwork(url, w, h, corner);

    static Element Middle(Element part) => new BoxEl { AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, Children = [part] };
}
