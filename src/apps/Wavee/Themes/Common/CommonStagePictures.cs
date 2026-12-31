// ── Themes/Common/CommonStagePictures.cs — the list of all pictures ────────────────────────────────────────────
//
// Every picture the full screen can show, in the panel's place: the cover and what it can stand in, the Canvas, the artist's photo and the video, then the
// visualizers in their groups. A press picks one and it shows at once; the list stays open until G, its button or another panel's word closes it.
//
// Under the list stand the settings of the chosen picture, always in view: the spectrum on a cover, a record's finish, the photo's motion and
// darkness, how the visualizers move, the video's options. On a stage too low for both they are the list's end.
//
// The visualizers' tiles move while they are looked at (the chosen one, its neighbours, the one under the pointer or the keys: `Catalog.LodFor`); every
// other tile is a still. The tiles are one stop for Tab: the arrows move among them.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using Ink = Wavee.Theming.Roles.StageInk;
using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStagePictures
{
    const string ScrollKey = "stagepictures";
    /// <summary>A record's, a disc's or a tape's tile: its printed label is part of the picture, not words to read (the lint's shell policies name the key).</summary>
    const string DeckKey = "deco:deck:";

    public static Element Template(StageGalleryProps props, in ViewContext ctx) => Embed.Comp(props, static () => new List());

    /// <summary>One picture of the list; a visualizer's tile names which.</summary>
    readonly record struct Item(Stage.PictureKind Picture, Visualizer.Kind Face)
    {
        public bool IsFace => Picture == Stage.PictureKind.Visualizer;
        public string NameKey => IsFace ? Visualizer.NameKey(Face) : Stage.PictureRules.NameKey(Picture);
        public string Key => IsFace ? "viz:" + (int)Face : "picture:" + (int)Picture;
    }

    /// <summary>What the tiles share: which one the pointer rests on, where the keys stand, and whether the keys are here.</summary>
    sealed class Cells
    {
        public readonly Signal<int> Hovered = new(-1), Cursor = new(-1);
        public readonly Signal<bool> Focused = new(false);
        /// <summary><see cref="Hovered"/> once the pointer has rested (the list installs it before a tile reads it).</summary>
        public IReadSignal<int> Resting;
        public readonly NodeHandle[] Nodes = new NodeHandle[s_covers.Length + 1 + Visualizer.Catalog.ShownCount];

        public Cells() => Resting = Hovered;

        /// <summary>The tile that is looked at besides the chosen one.</summary>
        public int Looked() => Resting.Value is >= 0 and int hovered ? hovered : Focused.Value ? Cursor.Value : -1;
    }

    static readonly Stage.PictureKind[] s_covers =
        [Stage.PictureKind.Cover, Stage.PictureKind.Vinyl, Stage.PictureKind.Cd, Stage.PictureKind.Cassette, Stage.PictureKind.Reel, Stage.PictureKind.Canvas, Stage.PictureKind.Artist];

    static Item[] Items(bool video)
    {
        var items = new List<Item>(s_covers.Length + 1 + Visualizer.Catalog.ShownCount);
        foreach (var kind in s_covers) items.Add(new Item(kind, default));
        if (video) items.Add(new Item(Stage.PictureKind.Video, default));
        foreach (var face in Visualizer.Catalog.Shown) items.Add(new Item(Stage.PictureKind.Visualizer, face));
        return items.ToArray();
    }

    /// <summary>The picture that is chosen, whether or not this song has it.</summary>
    static Stage.PictureKind Chosen(Stage.StageCtx st) => st.PictureNow.Value == Stage.PictureKind.Video ? Stage.PictureKind.Video : st.Picked.Value;

    static bool IsChosen(Stage.StageCtx st, in Item item) => Chosen(st) == item.Picture && (!item.IsFace || Visualizer.Catalog.Successor(st.Kind.Value) == item.Face);

    static void Pick(StageGalleryProps p, in Item item)
    {
        if (item.IsFace) p.Verbs.PickFace(item.Face);
        p.Stage.SetPicture(item.Picture);
    }

    sealed class List : Component
    {
        readonly Cells _cells = new();
        Stage.Layout _l;

        public override Element Render()
        {
            var p = UseProps<StageGalleryProps>();
            var st = p.Stage;
            var l = CommonStagePanel.Standing(st, ref _l);
            var c = st.Colours.Value;
            var style = StageStyle.Active;
            var cells = _cells;
            cells.Resting = UseDebouncedValue((IReadSignal<int>)cells.Hovered, S.TileRestMs);
            bool video = st.HasVideo.Value, open = st.PicturesOpen.Value;
            var items = Items(video);
            int covers = s_covers.Length + (video ? 1 : 0);

            // the outline of the chosen tile stands around its picture: every tile keeps the room for it, and the pictures keep the panel's edges
            float u = l.TextU, ring = S.TileOutline + S.TileOutlineGap, bleed = CommonStagePanel.Bleed(in l);
            float room = MathF.Max(1f, l.Panel.W) + 2f * ring, gap = MathF.Max(0f, S.TileGap * u - 2f * ring), least = S.TileW.At(u) + 2f * ring;
            int cols = Math.Max(2, (int)((room + gap) / (least + gap)));
            float w = MathF.Floor((room - gap * (cols - 1)) / cols), h = MathF.Floor((w - 2f * ring) / S.TileRatio) + 2f * ring;
            float row = h + style.Label.LineAt(u) + S.TileNameGap * style.Label.Size.At(u) + gap;

            // the two words of the top row: what stands for the cover, then the visualizers
            int[] sizes = [covers, items.Length - covers];
            var sections = new List<Element>(items.Length);
            for (int g = 0, start = 0; g < sizes.Length; start += sizes[g++])
            {
                if (g > 0)
                    sections.Add(style.Heading.One(Loc.Get(Strings.Stage.Mode.Visualizer), u, c.Ink, S.GroupHead) with
                    {
                        Key = "group:" + g, Margin = new Edges4(ring, S.HeadingGap * u, 0f, 0f),
                    });
                for (int first = 0; first < sizes[g]; first += cols)
                {
                    var tiles = new Element[Math.Min(cols, sizes[g] - first)];
                    for (int i = 0; i < tiles.Length; i++)
                    {
                        int index = start + first + i;
                        tiles[i] = Embed.Comp(new Tile.Props(p, cells, items[index], index, index - covers, w, h, u), static () => new Tile()) with { Key = items[index].Key };
                    }
                    sections.Add(new BoxEl { Key = "row:" + g + ":" + first, Direction = 0, Gap = gap, Shrink = 0f, Children = tiles });
                }
            }

            // the list opens on the chosen tile
            int chosen = Array.FindIndex(items, i => IsChosen(st, in i));
            UseLayoutEffect(() => { if (open && chosen >= 0) Show(chosen, ScrollMove.Immediate); }, DepKey.From(open));

            var foot = Embed.Comp(new Foot.Props(p, l.Panel.W, u, bleed), static () => new Foot());
            bool keeps = l.Panel.H - Foot.HeightOf(Chosen(st), l.Panel.W, u, style) >= S.SettingsKeep * row;
            var list = new ScrollEl
            {
                Key = "pictures:list", Grow = 1f, MinHeight = 0f, AutoEdgeFade = true, SuppressScrollBar = false, ScrollKey = ScrollKey,
                Content = new BoxEl
                {
                    Direction = 1, Gap = gap, Padding = new Edges4(bleed - ring, 0f, bleed - ring, gap),
                    Children =
                    [
                        new BoxEl
                        {
                            Key = "pictures:tiles", Direction = 1, Gap = gap, Focusable = true, FocusVisualMargin = Edges4.All(-S.TileOutline),
                            OnFocusChanged = got =>
                            {
                                if (got && cells.Cursor.Peek() < 0) cells.Cursor.Value = Math.Max(0, chosen);
                                cells.Focused.SetIfChanged(got);
                            },
                            OnKeyDown = e => OnKey(e, p, items, cols, sizes),
                            Children = sections.ToArray(),
                        },
                        keeps ? new BoxEl { Visible = false } : new BoxEl { Key = "pictures:end", Direction = 1, Margin = new Edges4(ring - bleed, 0f, ring - bleed, 0f), Children = [foot] },
                    ],
                },
            };
            return new BoxEl
            {
                Grow = 1f, MinHeight = 0f, Direction = 1,
                OnPointerMoveWithin = _ => st.OverControls(true), OnPointerExit = () => st.OverControls(false),
                Children = [list, keeps ? new BoxEl { Key = "pictures:foot", Direction = 1, Shrink = 0f, Children = [foot] } : new BoxEl { Visible = false }],
            };
        }

        void Show(int index, ScrollMove move)
        {
            if ((uint)index < (uint)_cells.Nodes.Length && _cells.Nodes[index] is { IsNull: false } node && Context.Scene is { } scene)
                scene.BringIntoView(node, float.NaN, move, S.TileInView);
        }

        /// <summary>The arrows move among the tiles, Enter and Space pick; none of them reaches the player's own keys from here.</summary>
        void OnKey(KeyEventArgs e, StageGalleryProps p, Item[] items, int cols, int[] sizes)
        {
            if (e.Handled || e.Ctrl || e.Alt) return;
            int at = Math.Clamp(_cells.Cursor.Peek(), 0, items.Length - 1);
            if (e.KeyCode is Keys.Enter or Keys.Space)
            {
                if (!e.IsRepeat) Pick(p, in items[at]);
                e.Handled = true;
                return;
            }
            int next = Stage.TileNav.Move(at, e.KeyCode, cols, sizes);
            if (next < 0) return;
            e.Handled = true;
            _cells.Cursor.SetIfChanged(next);
            Show(next, Design.Reduced ? ScrollMove.Immediate : ScrollMove.Glide);
        }
    }

    /// <summary>One picture: its likeness, its name, and around the chosen one a line in the accent.</summary>
    sealed class Tile : Component
    {
        public sealed record Props(StageGalleryProps List, Cells Cells, Item Item, int Index, int FaceIndex, float W, float H, float U);

        readonly Signal<bool> _moves = new(false);
        readonly Action<NodeHandle> _realized;
        Props? _p;

        public Tile() => _realized = h => { if (_p is { } p) p.Cells.Nodes[p.Index] = h; };

        public override Element Render()
        {
            var p = _p = UseProps<Props>();
            var st = p.List.Stage;
            var cells = p.Cells;
            var item = p.Item;
            int index = p.Index;
            var c = st.Colours.Value;
            var style = StageStyle.Active;
            bool chosen = IsChosen(st, in item), here = UseIsActive().Value;
            UseSignalEffect(() =>
            {
                var now = _p!;
                int chosenFace = Chosen(st) == Stage.PictureKind.Visualizer ? Visualizer.Catalog.IndexOf(Visualizer.Catalog.Successor(st.Kind.Value)) : -1;
                int looked = cells.Looked() - now.Index + now.FaceIndex;
                _moves.SetIfChanged(item.IsFace && Visualizer.Catalog.LodFor(now.FaceIndex, chosenFace, looked) == Visualizer.Lod.Preview);
            });
            bool moves = _moves.Value && here;
            Visualizer.UseScopeReader(Context, st.Slab, moves && Visualizer.Catalog.UsesScope(item.Face));

            float ring = S.TileOutline + S.TileOutlineGap, w = p.W - 2f * ring, h = p.H - 2f * ring, corner = S.TileCorner * style.PictureCorner;
            ColorF accent = c.Accent, keys = c.Ink;
            var tile = new BoxEl
            {
                Width = p.W, Shrink = 0f, Direction = 1, Gap = S.TileNameGap * style.Label.Size.At(p.U), OnRealized = _realized,
                Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Role = AutomationRole.RadioButton, Focusable = false, AllowFocusOnInteraction = false, Cursor = CursorId.Hand,
                OnClick = () => { cells.Cursor.SetIfChanged(index); Pick(p.List, in item); },
                OnHoverMove = _ => cells.Hovered.SetIfChanged(index),
                OnPointerExit = () => { if (cells.Hovered.Peek() == index) cells.Hovered.Value = -1; },
                Children =
                [
                    new BoxEl
                    {
                        Width = p.W, Height = p.H, ZStack = true, Corners = CornerRadius4.All(corner > 0f ? corner + ring : 0f), HitTestVisible = false, BorderWidth = S.TileOutline,
                        BorderColor = chosen ? accent : Prop.Of(() => cells.Focused.Value && cells.Cursor.Value == index ? keys : ColorF.Transparent),
                        Children =
                        [
                            new BoxEl
                            {
                                Width = w, Height = h, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, ZStack = true, ClipToBounds = true, Corners = CornerRadius4.All(corner), Fill = c.Lit,
                                Children = [Likeness(st, in item, w, h, moves, c)],
                            },
                        ],
                    },
                    style.Label.One(Loc.Get(item.NameKey), p.U, chosen ? c.Ink : c.Soft) with { HoverColor = c.Ink, Weight = chosen ? (ushort)600 : style.Label.Weight, Margin = new Edges4(ring, 0f, ring, 0f) },
                ],
            };
            return item.IsFace ? ToolTip.Wrap(tile, Loc.Get(Visualizer.TipKey(item.Face))) : tile;
        }
    }

    /// <summary>What a tile shows of its picture.</summary>
    static Element Likeness(Stage.StageCtx st, in Item item, float w, float h, bool moves, in PlayerColours c)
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
        var track = st.RowValue();
        string cover = track.IsValid ? Controls.ArtUrl(track.ImageId) ?? "" : "";
        float side = MathF.Floor(S.TileStill * h);
        switch (item.Picture)
        {
            case Stage.PictureKind.Vinyl or Stage.PictureKind.Cd or Stage.PictureKind.Cassette or Stage.PictureKind.Reel:
                return Middle(new BoxEl { Key = DeckKey + item.Picture, HitTestVisible = false, Children = [Stage.DeckPicture(item.Picture, side, still: true)] });
            case Stage.PictureKind.Canvas:
            {
                string still = CanvasVideo.Current.Value is { Shows: true, Poster: { Length: > 0 } poster } ? poster : cover;
                return Middle(Art(still, MathF.Floor(side * S.TileCanvas), side, Radii.Control));
            }
            case Stage.PictureKind.Artist:
            {
                var slots = track.IsValid ? track.ArtistSlots : default;
                string photo = slots.Length > 0 ? Controls.ArtUrl(new Artist(slots[0]).ImageId) ?? "" : "";
                return photo.Length > 0 ? Art(photo, w, h, 0f) : Middle(P.GlyphOf(Icons.Contact, S.TileSign * h, c.Soft));
            }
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

    /// <summary>The settings of the chosen picture: its name, what to know of it, and its rows, two beside each other where there is room.</summary>
    sealed class Foot : Component
    {
        public sealed record Props(StageGalleryProps List, float W, float U, float Bleed);

        static readonly Slider.SliderOptions s_sensitivity = new()
        {
            Min = Visualizer.Bands.MinSensitivity, Max = Visualizer.Bands.MaxSensitivity, Step = 0.05f, IsThumbToolTipEnabled = true,
            ThumbToolTipValueConverter = static v => ((int)MathF.Round(v * 100f)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%",
        };
        static readonly Slider.SliderOptions s_offset = new()
        {
            Min = -500f, Max = 500f, Step = OffsetStep, IsThumbToolTipEnabled = true,
            ThumbToolTipValueConverter = static v => ((int)MathF.Round(v)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms",
        };
        static readonly Slider.SliderOptions s_dim = new()
        {
            Min = 0f, Max = 100f, Step = 5f, IsThumbToolTipEnabled = true,
            ThumbToolTipValueConverter = static v => ((int)MathF.Round(v)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%",
        };
        const int OffsetStep = 10;

        /// <summary>How many rows stand full width, and how many share one.</summary>
        static (int Wide, int Half) RowsOf(Stage.PictureKind kind) => kind switch
        {
            Stage.PictureKind.Cover or Stage.PictureKind.Vinyl => (1, 0),
            Stage.PictureKind.Artist => (1, 2),
            Stage.PictureKind.Visualizer => (0, 5),
            Stage.PictureKind.Video => (0, 2),
            _ => (0, 0),
        };

        static int Columns(float w, float u) => Math.Clamp((int)((w + S.SettingsBetween * u) / (S.SettingsLeast + S.SettingsBetween * u)), 1, 2);

        /// <summary>What the foot takes under the list.</summary>
        public static float HeightOf(Stage.PictureKind kind, float w, float u, StageStyle style)
        {
            var (wide, half) = RowsOf(kind);
            int cols = Columns(w, u);
            return S.SettingsTop * u + style.Heading.LineAt(u, S.GroupHead) + (wide + (half + cols - 1) / cols) * S.SettingsRow;
        }

        public override Element Render()
        {
            var p = UseProps<Props>();
            var list = p.List;
            var st = list.Stage;
            var verbs = list.Verbs;
            var c = st.Colours.Value;
            var style = StageStyle.Active;
            var kind = Chosen(st);
            float u = p.U, line = S.SettingsLine.At(u);
            int cols = Columns(p.W, u);
            var face = new PlayerSettingsFace(st.Colours, S.SettingsText.At(u), S.SettingsRow, p.Bleed, style.RowCorner, style.Sliders);

            string? about = null;
            var wide = new List<Element>(1);
            var half = new List<Element>(5);
            switch (kind)
            {
                case Stage.PictureKind.Cover:
                    wide.Add(Spectrum(face, st, verbs, ring: true));
                    break;
                case Stage.PictureKind.Vinyl:
                    wide.Add(Finish(face));
                    break;
                case Stage.PictureKind.Canvas:
                    if (!st.HasCanvas.Value) about = Loc.Get(Strings.Stage.Pictures.NoneHere);
                    break;
                case Stage.PictureKind.Artist:
                    if (st.HeroFact.Value == Stage.HeroState.None) about = Loc.Get(Strings.Stage.Pictures.NoneHere);
                    wide.Add(Spectrum(face, st, verbs, ring: false));
                    half.Add(CommonPlayerSettings.Switch(face, "set:motion", Loc.Get(Strings.Stage.Options.HeroMotion), () => st.HeroMotion.Value, verbs.SetHeroMotion, enabled: !Design.Reduced,
                        note: Design.Reduced ? Loc.Get(Strings.Stage.Options.HeroMotionReduced) : null));
                    half.Add(CommonPlayerSettings.Slide(face, "set:dim", Loc.Get(Strings.Stage.Options.HeroDim), () => st.HeroDim.Value, v => verbs.SetHeroDim((int)MathF.Round(v)), s_dim, line));
                    break;
                case Stage.PictureKind.Visualizer:
                    about = Visualizer.SubtitleOf(Visualizer.Catalog.Successor(st.Kind.Value), st.Slab.Source.Value);
                    half.Add(CommonPlayerSettings.Slide(face, "set:sensitivity", Loc.Get(Strings.Stage.Sensitivity), () => st.Sensitivity.Value, verbs.SetSensitivity, s_sensitivity, line));
                    half.Add(CommonPlayerSettings.Slide(face, "set:offset", Loc.Get(Strings.Stage.SyncOffset), () => st.SyncOffsetMs.Value, v => verbs.SetSyncOffsetMs((int)MathF.Round(v / OffsetStep) * OffsetStep), s_offset, line));
                    half.Add(CommonPlayerSettings.Switch(face, "set:calm", Loc.Get(Strings.Stage.CalmMotion), () => st.Calm.Value, verbs.SetCalm));
                    half.Add(CommonPlayerSettings.Switch(face, "set:moments", Loc.Get(Strings.Stage.Moments), () => st.Moments.Value, verbs.SetMoments));
                    half.Add(CommonPlayerSettings.Switch(face, "set:line", Loc.Get(Strings.Stage.LyricsOverlay), () => st.LyricsOverlay.Value, verbs.SetLyricsOverlay));
                    break;
                case Stage.PictureKind.Video:
                    half.Add(Embed.Comp(new VideoOptions.Props(list, face), static () => new VideoOptions()) with { Key = "set:video" });
                    half.Add(CommonPlayerSettings.Command(face, "set:audio", Loc.Get(Strings.Player.SwitchToAudio), st.SwitchToAudio));
                    break;
            }

            string name = Loc.Get(kind == Stage.PictureKind.Visualizer ? Visualizer.NameKey(st.Kind.Value) : Stage.PictureRules.NameKey(kind));
            var rows = new List<Element>(5)
            {
                new BoxEl
                {
                    Key = "set:name", Direction = 0, AlignItems = FlexAlign.Center, Gap = S.NoteGap * S.GroupHead * style.Heading.Size.At(u), Padding = new Edges4(p.Bleed, 0f, p.Bleed, 0f), Shrink = 0f,
                    Children = about is null
                        ? [style.Heading.One(name, u, c.Ink, S.GroupHead)]
                        : [style.Heading.One(name, u, c.Ink, S.GroupHead) with { Shrink = 0f }, style.RowMeta.One(about, u, c.Soft)],
                },
            };
            foreach (var row in wide) rows.Add(row);
            for (int i = 0; i < half.Count; i += cols)
            {
                var pair = new Element[cols];
                for (int j = 0; j < cols; j++)
                    pair[j] = new BoxEl { Key = "half:" + j, Grow = 1f, Basis = 0f, MinWidth = 0f, Direction = 1, Children = i + j < half.Count ? [half[i + j]] : [] };
                rows.Add(new BoxEl { Key = "pair:" + i, Direction = 0, Gap = MathF.Max(0f, S.SettingsBetween * u - 2f * p.Bleed), Shrink = 0f, Children = pair });
            }
            return new BoxEl { Key = "pictures:settings", Direction = 1, Padding = new Edges4(0f, S.SettingsTop * u, 0f, 0f), Children = rows.ToArray() };
        }

        /// <summary>The music's spectrum with the cover or over the photo; a ring needs a cover in its middle.</summary>
        static Element Spectrum(PlayerSettingsFace face, Stage.StageCtx st, IStageSettingsVerbs verbs, bool ring)
        {
            Stage.SpectrumStyle[] styles = ring
                ? [Stage.SpectrumStyle.Off, Stage.SpectrumStyle.Bars, Stage.SpectrumStyle.Line, Stage.SpectrumStyle.Ring]
                : [Stage.SpectrumStyle.Off, Stage.SpectrumStyle.Bars, Stage.SpectrumStyle.Line];
            var names = Array.ConvertAll(styles, static s => Loc.Get(s switch
            {
                Stage.SpectrumStyle.Bars => Strings.Stage.Spectrum.Bars, Stage.SpectrumStyle.Line => Strings.Stage.Spectrum.Line,
                Stage.SpectrumStyle.Ring => Strings.Stage.Spectrum.Ring, _ => Strings.Stage.Spectrum.Off,
            }));
            return CommonPlayerSettings.Choice(face, "set:spectrum", Loc.Get(Strings.Stage.Pictures.Spectrum), names,
                () => Array.IndexOf(styles, ring ? st.SpectrumPref.Value : Stage.PictureRules.SpectrumOf(Stage.PictureKind.Artist, st.SpectrumPref.Value)), i => verbs.SetSpectrum((int)styles[i]));
        }

        /// <summary>The record's finish: the one the now-playing panel's record has.</summary>
        static Element Finish(PlayerSettingsFace face)
        {
            int vinyl = Stage.DeckStyle(Stage.PictureKind.Vinyl);
            var names = Array.ConvertAll(Rail.PlayerCatalog.ById(vinyl).Finishes, static f => Loc.Get(f.LabelKey));
            return CommonPlayerSettings.Choice(face, "set:finish", Loc.Get(Strings.Stage.Pictures.Finish), names, () => Rail.PlayerPrefs.Finish(vinyl),
                i => Rail.PlayerPrefs.SetFinish(vinyl, i, Rail.NpvDiagnostics.SourcePicker));
        }
    }

    /// <summary>The video's own menu: where it plays, its shape, quality and speed.</summary>
    sealed class VideoOptions : Component
    {
        public sealed record Props(StageGalleryProps List, PlayerSettingsFace Face);

        readonly Action<NodeHandle> _realized;
        readonly Action _toggle;
        NodeHandle _node;
        OverlayHandle? _open;
        IOverlayService? _overlay;
        Props? _p;

        public VideoOptions()
        {
            _realized = h => _node = h;
            _toggle = Toggle;
        }

        public override Element Render()
        {
            var p = _p = UseProps<Props>();
            _overlay = UseContext(Overlay.Service);
            return new BoxEl { Direction = 1, OnRealized = _realized, Children = [CommonPlayerSettings.Command(p.Face, "video:options", Loc.Get(Strings.Stage.Pictures.VideoOptions), _toggle)] };
        }

        void Toggle()
        {
            if (_open is { IsOpen: true } open) { open.Close(); return; }
            if (_overlay is not { } overlay || _p is not { } p) return;
            var opened = overlay.Open(() => _node, () => MenuFlyout.Create(p.List.VideoMenu(), () => _open?.Close(), size: OverlayFit.MenuSize),
                FlyoutPlacement.TopEdgeAlignedLeft, new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss) { ConstrainToRootBounds = true });
            p.List.Stage.MenuOpen(true);
            opened.ClosedAction = () => { _open = null; p.List.Stage.MenuOpen(false); };
            _open = opened;
        }
    }
}
