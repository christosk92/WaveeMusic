// ── Platform/Prefs.Stage.cs ────────────────────────────────────────────────────────────────────────────────────────
// Prefs.Stage — the full-screen player's stored choices (the picture, the panel, the visualizer and its settings, the artist photo's, the
// controls that stay) behind ONE epoch
//
// Role: CORE
//
// Every reader is the Prefs.cs:12-22 two-liner (`_ = Epoch.Value; return Platform.Settings.Get(key)`), every writer
// clamps through the CORE rule owner and bumps once. INSIDE `Prefs`, bare `Stage` binds to THIS class, so the CORE owners
// are spelled `global::Wavee.Stage` / `global::Wavee.Visualizer` (the Lyrics.cs:1097 idiom in reverse).
//
// BEFORE THE FIRST CHOICE the picture, the panels and the spectrum read what the five tabs before them (Lyrics, Visualizer, Up next, Artist, Video)
// and the visualizer's four layouts were left at, so an update opens on what was on screen. Nothing is migrated: the version before keeps its
// own keys and a downgrade finds them as it left them.

using FluentGpu.Signals;

using PaneKind = Wavee.Stage.PaneKind;
using PictureGroup = Wavee.Stage.PictureGroup;
using PictureKind = Wavee.Stage.PictureKind;
using SpectrumStyle = Wavee.Stage.SpectrumStyle;
using StageRules = Wavee.Stage;

namespace Wavee;

public static partial class Prefs
{
    /// <summary>The full-screen player's epoch: every choice below. One bump per write. Read ONLY from render/effect code (never a tick, a bind
    /// thunk or a band loop — O8).</summary>
    public static class Stage
    {
        /// <inheritdoc cref="Stage"/>
        public static readonly Signal<int> Epoch = new(0);
        /// <inheritdoc cref="Appearance.Bump"/>
        public static void Bump() => Epoch.Value = Epoch.Peek() + 1;

        // ── the picture ──
        public static PictureKind Picture() { _ = Epoch.Value; int v = Platform.Settings.Get(Platform.Keys.StagePicture); return v < 0 ? TabsPicture() : StageRules.PictureRules.Coerce(v); }
        /// <summary>The picture the word Cover returns to.</summary>
        public static PictureKind CoverPicture() { _ = Epoch.Value; int v = Platform.Settings.Get(Platform.Keys.StageCoverPicture); return StageRules.PictureRules.CoerceCover(v < 0 ? (int)TabsPicture() : v); }
        /// <summary>Choose a picture; one of the Cover group's is also what the word Cover returns to from now on.</summary>
        public static void SetPicture(PictureKind picture)
        {
            var p = StageRules.PictureRules.Coerce((int)picture);
            Platform.Settings.Set(Platform.Keys.StagePicture, (int)p);
            if (StageRules.PictureRules.GroupOf(p) == PictureGroup.Cover) Platform.Settings.Set(Platform.Keys.StageCoverPicture, (int)p);
            Bump();
        }
        public static SpectrumStyle Spectrum() { _ = Epoch.Value; int v = Platform.Settings.Get(Platform.Keys.StagePictureSpectrum); return v < 0 ? TabsSpectrum() : StageRules.SpectrumRules.Coerce(v); }
        public static void SetSpectrum(int style) { Platform.Settings.Set(Platform.Keys.StagePictureSpectrum, (int)StageRules.SpectrumRules.Coerce(style)); Bump(); }

        // ── the panel ──
        public static PaneKind Panel() { _ = Epoch.Value; int v = Platform.Settings.Get(Platform.Keys.StagePanel); return v < 0 ? TabsPanel() : StageRules.PaneRules.Coerce(v); }
        /// <summary>The panel beside a music video, a choice of its own: a video fills the screen until a panel is opened beside it.</summary>
        public static PaneKind VideoPanel() { _ = Epoch.Value; int v = Platform.Settings.Get(Platform.Keys.StageVideoPanel); return v < 0 ? TabsVideoPanel() : StageRules.PaneRules.Coerce(v); }
        public static void SetPanel(PaneKind pane, bool video) { Platform.Settings.Set(video ? Platform.Keys.StageVideoPanel : Platform.Keys.StagePanel, (int)StageRules.PaneRules.Coerce((int)pane)); Bump(); }
        public static int LyricsSize() { _ = Epoch.Value; return StageRules.LyricsSizes.Coerce(Platform.Settings.Get(Platform.Keys.StageLyricsSize)); }
        public static void SetLyricsSize(int size) { Platform.Settings.Set(Platform.Keys.StageLyricsSize, StageRules.LyricsSizes.Coerce(size)); Bump(); }

        // ── the controls ──
        public static bool KeepControls() { _ = Epoch.Value; return Platform.Settings.Get(Platform.Keys.StageKeepControls); }
        public static void SetKeepControls(bool on) { Platform.Settings.Set(Platform.Keys.StageKeepControls, on); Bump(); }

        // ── the visualizer ──
        public static int Visualizer() { _ = Epoch.Value; return global::Wavee.Visualizer.Catalog.Coerce(Platform.Settings.Get(Platform.Keys.StageVisualizer)); }
        public static void SetVisualizer(int kind) { Platform.Settings.Set(Platform.Keys.StageVisualizer, global::Wavee.Visualizer.Catalog.Coerce(kind)); Bump(); }
        public static float Sensitivity() { _ = Epoch.Value; return global::Wavee.Visualizer.Bands.ClampSensitivity(Platform.Settings.Get(Platform.Keys.StageSensitivity)); }
        public static void SetSensitivity(float v) { Platform.Settings.Set(Platform.Keys.StageSensitivity, global::Wavee.Visualizer.Bands.ClampSensitivity(v)); Bump(); }
        public static bool LyricsOverlay() { _ = Epoch.Value; return Platform.Settings.Get(Platform.Keys.StageLyricsOverlay); }
        public static void SetLyricsOverlay(bool on) { Platform.Settings.Set(Platform.Keys.StageLyricsOverlay, on); Bump(); }
        public static int SyncOffsetMs() { _ = Epoch.Value; return System.Math.Clamp(Platform.Settings.Get(Platform.Keys.StageSyncOffsetMs), -500, 500); }
        public static void SetSyncOffsetMs(int ms) { Platform.Settings.Set(Platform.Keys.StageSyncOffsetMs, System.Math.Clamp(ms, -500, 500)); Bump(); }
        public static bool Calm() { _ = Epoch.Value; return Platform.Settings.Get(Platform.Keys.StageCalm); }
        public static void SetCalm(bool on) { Platform.Settings.Set(Platform.Keys.StageCalm, on); Bump(); }
        public static bool Moments() { _ = Epoch.Value; return Platform.Settings.Get(Platform.Keys.StageMoments); }
        public static void SetMoments(bool on) { Platform.Settings.Set(Platform.Keys.StageMoments, on); Bump(); }

        // ── the artist's photo ──
        public static bool HeroMotion() { _ = Epoch.Value; return Platform.Settings.Get(Platform.Keys.StageHeroMotion); }
        public static void SetHeroMotion(bool on) { Platform.Settings.Set(Platform.Keys.StageHeroMotion, on); Bump(); }
        public static int HeroDim() { _ = Epoch.Value; return StageRules.HeroRules.ClampDim(Platform.Settings.Get(Platform.Keys.StageHeroDim)); }
        public static void SetHeroDim(int dim) { Platform.Settings.Set(Platform.Keys.StageHeroDim, StageRules.HeroRules.ClampDim(dim)); Bump(); }

        public static bool TipSeen() { _ = Epoch.Value; return Platform.Settings.Get(Platform.Keys.StageTipSeen); }
        public static void SetTipSeen() { Platform.Settings.Set(Platform.Keys.StageTipSeen, true); Bump(); }

        // ── before the first choice: the five tabs ──
        // stage.mode 0 Lyrics · 1 Visualizer · 2 Up next · 3 Artist; stage.layout (Visualizer's) 0 the face · 1 a large cover with the lyrics ·
        // 2 a centred cover · 3 the artist's photo

        static int Tab => Platform.Settings.Get(Platform.Keys.StageMode);
        static int TabLayout => Platform.Settings.Get(Platform.Keys.StageLayout);

        /// <summary>The Canvas stood behind the lyrics while it was the now-playing panel's picture too.</summary>
        static PictureKind TabsPicture()
            => Tab == 1 ? TabLayout switch { 1 or 2 => PictureKind.Cover, 3 => PictureKind.Artist, _ => PictureKind.Visualizer }
             : Rail.PlayerPrefs.Style() == Rail.PlayerCatalog.Canvas ? PictureKind.Canvas : PictureKind.Cover;

        static PaneKind TabsPanel() => Tab switch
        {
            1 => TabLayout == 1 || TabLayout == 3 && Platform.Settings.Get(Platform.Keys.StageHeroLyrics) ? PaneKind.Lyrics : PaneKind.None,
            2 => PaneKind.Queue,
            3 => PaneKind.Artist,
            _ => PaneKind.Lyrics,
        };

        /// <summary>A video filled the stage, or stood beside the lyrics or up next.</summary>
        static PaneKind TabsVideoPanel()
            => !Platform.Settings.Get(Platform.Keys.StageTheatre) ? PaneKind.None
             : Platform.Settings.Get(Platform.Keys.StageTheatrePane) == 1 ? PaneKind.Lyrics : PaneKind.Queue;

        /// <summary>Only the visualizer's covers and photo drew a spectrum.</summary>
        static SpectrumStyle TabsSpectrum()
            => Tab == 1 && TabLayout is >= 1 and <= 3 ? StageRules.SpectrumRules.Coerce(Platform.Settings.Get(Platform.Keys.StageSpectrum)) : SpectrumStyle.Off;
    }
}
