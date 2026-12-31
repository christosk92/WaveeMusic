// ── Themes/Common/CommonStagePictures.cs — the list of all pictures ────────────────────────────────────────────
//
// Every picture the full screen can show, in the panel's place: the cover and what it can stand in, the Canvas, the artist's photo and the video, then the
// visualizers. A press picks one and it shows at once; the list stays open until G, its button or another panel's word closes it. The tiles are
// `CommonPlayerPictures`, the mini player's own.
//
// Under the list stand the settings of the chosen picture, always in view: the spectrum on a cover, a record's finish, the photo's motion and
// darkness, how the visualizers move, the video's options. On a stage too low for both they are the list's end.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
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
    public static Element Template(StageGalleryProps props, in ViewContext ctx) => Embed.Comp(props, static () => new List());

    /// <summary>The picture that is chosen, whether or not this song has it.</summary>
    static PlayerPicture Chosen(Stage.StageCtx st)
    {
        var kind = st.PictureNow.Value == Stage.PictureKind.Video ? Stage.PictureKind.Video : st.Picked.Value;
        return kind == Stage.PictureKind.Visualizer ? new PlayerPicture(kind, Visualizer.Catalog.Successor(st.Kind.Value)) : new PlayerPicture(kind);
    }

    sealed class List : Component
    {
        readonly CommonPlayerPictures.Source _source;
        StageGalleryProps _p = null!;
        Stage.Layout _l;

        public List() => _source = new CommonPlayerPictures.Source(() => Chosen(_p.Stage), item =>
        {
            if (item.IsFace) _p.Verbs.PickFace(item.Face);
            _p.Stage.SetPicture(item.Kind);
        }, () => _p.Stage.RowValue() is { IsValid: true } track ? Controls.ArtUrl(track.ImageId) ?? "" : "");

        public override Element Render()
        {
            var p = _p = UseProps<StageGalleryProps>();
            var st = p.Stage;
            var l = CommonStagePanel.Standing(st, ref _l);
            var style = StageStyle.Active;
            bool video = st.HasVideo.Value;

            // the outline of the chosen tile stands around its picture: every tile keeps the room for it, and the pictures keep the panel's edges
            const float ring = CommonPlayerPictures.Ring;
            float u = l.TextU, bleed = CommonStagePanel.Bleed(in l);
            float room = MathF.Max(1f, l.Panel.W) + 2f * ring, gap = MathF.Max(0f, S.TileGap * u - 2f * ring), rowGap = S.TileRowGap * u, least = S.TileW.At(u) + 2f * ring;
            int cols = Math.Max(2, (int)((room + gap) / (least + gap)));
            float w = MathF.Floor((room - gap * (cols - 1)) / cols), h = MathF.Floor((w - 2f * ring) / S.TileRatio) + 2f * ring;

            var foot = Embed.Comp(new Foot.Props(p, l.Panel.W, u, bleed), static () => new Foot());
            bool keeps = l.Panel.H - Foot.HeightOf(Chosen(st).Kind, l.Panel.W, u, style) >= S.SettingsKeep * CommonPlayerPictures.RowOf(h, rowGap, u, style);
            Element? end = keeps ? null : new BoxEl { Key = "pictures:end", Direction = 1, Margin = new Edges4(ring - bleed, 0f, ring - bleed, 0f), Children = [foot] };
            return new BoxEl
            {
                Grow = 1f, MinHeight = 0f, Direction = 1,
                OnPointerMoveWithin = _ => st.OverControls(true), OnPointerExit = () => st.OverControls(false),
                Children =
                [
                    Embed.Comp(new CommonPlayerPictures.GridProps(st, _source, PlayerPictures.List(video), PlayerPictures.Covers(video), cols, w, h, gap, rowGap, bleed - ring, u, ScrollKey, st.PicturesOpen.Value, end),
                        static () => new CommonPlayerPictures.Grid()) with { Key = "pictures:grid" },
                    keeps ? new BoxEl { Key = "pictures:foot", Direction = 1, Shrink = 0f, Children = [foot] } : new BoxEl { Visible = false },
                ],
            };
        }
    }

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
            var picture = Chosen(st);
            var kind = picture.Kind;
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
                    about = Visualizer.SubtitleOf(picture.Face, st.Slab.Source.Value);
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

            var rows = new List<Element>(5)
            {
                new BoxEl
                {
                    Key = "set:name", Direction = 0, AlignItems = FlexAlign.Center, Gap = S.NoteGap * S.GroupHead * style.Heading.Size.At(u), Padding = new Edges4(p.Bleed, 0f, p.Bleed, 0f), Shrink = 0f,
                    Children = about is null
                        ? [style.Heading.One(Loc.Get(picture.NameKey), u, c.Ink, S.GroupHead)]
                        : [style.Heading.One(Loc.Get(picture.NameKey), u, c.Ink, S.GroupHead) with { Shrink = 0f }, style.RowMeta.One(about, u, c.Soft)],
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
