// ── Shell/MiniPlayer.cs ──────────────────────────────────────────────────────────────────
// the mini player (#197): an always-on-top window in four shapes over the player bar's core
//
// Role: SHELL
//
// HOSTING. A second top-level window in this process: the engine's detached child AppHost (the video pop-out's), sharing the device,
// fonts and image cache, ticked by the main loop and presented by the one render thread. While it is open the main window is HIDDEN
// (FluentApp.SetWindowVisible(false)): its loop parks (no reconcile, layout, record or present) and its memory machine releases
// unpinned images after 2 s and parks the rest after <see cref="Rules.DeepAfterMs"/>, keeping what the mini window shows. The window's own life
// (its open, its return, its hot key) is `MiniPlayer.Owner.cs`.
//
// THE SHAPE IS THE WINDOW. No layout setting: the content reads its own size as Strip / Wide / Square / Tall (each form by what it
// needs, <see cref="Rules.Live"/>) and reflows live, at every step of an edge drag (the window opts in to the engine's live resize, between
// <see cref="Rules.MinW"/> x MinH and MaxW x MaxH). The window is the user's: a move or a resize leaves it exactly where and how big the
// user left it (only the rect is saved). Two things resize it: a shape picked in the options, which glides it to that shape's size, and the
// drawer of a low shape (`MiniPlayer.Frame.cs`). Never the main window's tier: the shape is this window's own.
//
// THE PICTURE is the mini player's own choice (default the cover) out of the list both players offer (`PlayerPictures`). Its state is a full
// screen's (`Stage.StageCtx`: the song, its colours, the visualizers' clock), gated on THIS window, so what moves in it runs while the main
// window is hidden and stops with the mini player.
//
// THE DRAWER holds the lyrics or Up next, both the full screen's own (`Lyrics.MiniView`, `Queue.StagePane`).
//
// ENTRY POINTS: `Toggle` from the player bar's mini player button, Ctrl+Alt+M (a global hot key, quiet when taken), the palette and the
// taskbar jump list (`wavee://mini`). Leaving never stops the music: Esc or the button with the arrows brings the full window back.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Pal;
using FluentGpu.Pal.Windows;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class MiniPlayer
{
    const string LogCategory = "mini";

    // ══ 1. THE RULES (pure) ══════════════════════════════════════════════════════════════════════════════════════════

    public static partial class Rules
    {
        /// <summary>A shape's size (DIP): what picking it glides the window to.</summary>
        public static Size2 SizeOf(MiniShape s) => s switch
        {
            MiniShape.Strip => new(460f, 64f), MiniShape.Wide => new(420f, 164f), MiniShape.Square => new(300f, 300f), _ => new(300f, 480f),
        };
        /// <summary>The shape the window has the first time it opens.</summary>
        public const MiniShape Default = MiniShape.Wide;
        /// <summary>The smallest client the window allows: a tall column's width, and a strip's height, which holds the tallest theme's two lines
        /// (Zune's 29 DIP name over its artists) with air above and below.</summary>
        public const float MinW = 232f, MinH = 56f;
        /// <summary>The largest client the window allows: past it a mini player is a second main window (the forms are laid out and
        /// swept up to here).</summary>
        public const float MaxW = 720f, MaxH = 900f;
        /// <summary>The form floors. Wide: its three rows, and the six buttons beside the smallest picture. Square: its foot under a picture that is still
        /// one. Tall: its four rows under a useful picture.</summary>
        public const float WideWidthFloor = 348f, WideHeightFloor = 132f, SquareHeightFloor = 170f, TallHeightFloor = 340f;
        /// <summary>Clearly landscape (Wide) is at least this wide for its height; clearly portrait (Tall) at most this.</summary>
        public const float WideAspect = 4f / 3f, TallAspect = 0.75f;
        /// <summary>A form is entered this far (DIP) past its boundary and kept until its boundary itself (its floors) or this far back
        /// across it (its aspect): a live drag held on a boundary never flips the form back and forth.</summary>
        public const float Hysteresis = 8f;

        // ── The open and the return: ONE gesture across the two windows, on the compositor (WindowPresentationMotion) ──
        /// <summary>The departing window's fade and settle (the main window on the open, the mini window on the return).</summary>
        public const float SwapOutMs = 240f;
        /// <summary>The arriving window's fade and its growth (the mini window on the open, the main window on the return).</summary>
        public const float SwapFadeInMs = 260f, SwapGrowMs = 420f;
        /// <summary>How far the main window settles toward its player bar's art as it leaves (and grows back from as it returns), and the
        /// mini window's size as it grows out of the art's side (and shrinks back toward it).</summary>
        public const float MainSettleScale = 0.96f, MiniGrowFrom = 0.86f;
        /// <summary>Reduced motion: the same swap as a short cross-fade with no scale.</summary>
        public const float ReducedFadeMs = 140f;
        /// <summary>A swap's next step (hiding the main window, closing the mini window, dropping the effect) waits this long past the
        /// motion's landing: two frames at 60 Hz, so the compositor has shown the landed pose before the window changes under it.</summary>
        public const int SwapLandMs = 34;

        static float Scale(float scale, bool reduced) => reduced ? 1f : scale;
        static float Fade(float ms, bool reduced) => reduced ? ReducedFadeMs : ms;

        /// <summary>Where the main window's player bar art sits, as a fraction of the window: the bar's leading bottom corner in every
        /// theme (the art is the bar's first part).</summary>
        public const float ArtX = 0f, ArtY = 1f;

        /// <summary>The main window leaving: it fades and settles toward its bar's art.</summary>
        public static WindowPresentationMotion MainOut(bool reduced) => new(
            1f, 0f, Fade(SwapOutMs, reduced), PresentationEase.Smooth,
            1f, Scale(MainSettleScale, reduced), SwapOutMs, PresentationEase.Smooth, ArtX, ArtY);

        /// <summary>The main window returning: it fades in and grows back from its bar's art.</summary>
        public static WindowPresentationMotion MainIn(bool reduced) => new(
            0f, 1f, Fade(SwapFadeInMs, reduced), PresentationEase.Smooth,
            Scale(MainSettleScale, reduced), 1f, SwapGrowMs, PresentationEase.Decelerate, ArtX, ArtY);

        /// <summary>The main window's starting hold before it is shown again (the pose <see cref="MainIn"/> starts from).</summary>
        public static WindowPresentationMotion MainHold(bool reduced) => WindowPresentationMotion.Hold(0f, Scale(MainSettleScale, reduced), ArtX, ArtY);

        /// <summary>The mini window arriving: it fades in and grows out of the side that faces the main window's bar art.</summary>
        public static WindowPresentationMotion MiniIn(bool reduced, Point2 origin) => new(
            0f, 1f, Fade(SwapFadeInMs, reduced), PresentationEase.Smooth,
            Scale(MiniGrowFrom, reduced), 1f, SwapGrowMs, PresentationEase.Decelerate, origin.X, origin.Y);

        /// <summary>The mini window's starting hold before its first frame is shown (the pose <see cref="MiniIn"/> starts from).</summary>
        public static WindowPresentationMotion MiniHold(bool reduced, Point2 origin) => WindowPresentationMotion.Hold(0f, Scale(MiniGrowFrom, reduced), origin.X, origin.Y);

        /// <summary>The mini window leaving: it fades and shrinks back toward the art's side.</summary>
        public static WindowPresentationMotion MiniOut(bool reduced, Point2 origin) => new(
            1f, 0f, Fade(SwapOutMs, reduced), PresentationEase.Smooth,
            1f, Scale(MiniGrowFrom, reduced), SwapOutMs, PresentationEase.Smooth, origin.X, origin.Y);

        /// <summary>The point of the mini window (outer rect, px) nearest the main window's bar art, as a fraction of the mini window:
        /// the side it grows out of. The art is the main window's <see cref="ArtX"/>/<see cref="ArtY"/> corner.</summary>
        public static Point2 TowardArt(RectF mini, RectF main)
        {
            if (mini.W <= 0f || mini.H <= 0f || main.W <= 0f || main.H <= 0f) return new Point2(ArtX, ArtY);
            float ax = main.X + main.W * ArtX, ay = main.Y + main.H * ArtY;
            return new Point2(Math.Clamp((ax - mini.X) / mini.W, 0f, 1f), Math.Clamp((ay - mini.Y) / mini.H, 0f, 1f));
        }
        /// <summary>The main window's deep memory park while the mini player is the only surface (300 s otherwise).</summary>
        public const long DeepAfterMs = 20_000;
        /// <summary>The global hot key: Ctrl+Alt+M.</summary>
        public const int HotKeyId = 0x4D50;
        public const uint HotKeyMods = 0x0002 | 0x0001, HotKeyVk = 0x4D;

        /// <summary>A wheel notch over the player moves the volume this much (the prototype's ±4 %).</summary>
        public const float WheelStep = 0.04f;

        /// <summary>The form the content draws at a live size, given the form it draws now. Each form is defined by what it needs, never
        /// by a nearest ratio: Wide is clearly landscape with room for its rows and its buttons; Tall is clearly portrait and tall
        /// enough for its rows and a picture; Square (the filling form) is everything else at its height floor; Strip is everything shorter.
        /// The form drawn now is kept on its own floors and with <see cref="Hysteresis"/> of slack on its aspect; any other must clear its
        /// floors and aspect by the hysteresis to take over.</summary>
        public static MiniShape Live(float w, float h, MiniShape current)
        {
            if (w <= 0f || h <= 0f) return current;
            if (Holds(MiniShape.Wide, w, h, current)) return MiniShape.Wide;
            if (Holds(MiniShape.Tall, w, h, current)) return MiniShape.Tall;
            if (Holds(MiniShape.Square, w, h, current)) return MiniShape.Square;
            return MiniShape.Strip;
        }

        static bool Holds(MiniShape form, float w, float h, MiniShape current)
        {
            bool kept = form == current;
            float floor = kept ? 0f : Hysteresis, aspect = kept ? -Hysteresis : Hysteresis;
            return form switch
            {
                MiniShape.Wide => h >= WideHeightFloor + floor && w >= WideWidthFloor + floor && w >= h * WideAspect + aspect,
                MiniShape.Tall => h >= TallHeightFloor + floor && w <= h * TallAspect - aspect,
                MiniShape.Square => h >= SquareHeightFloor + floor,
                _ => true,
            };
        }

        /// <summary>Place a window of <paramref name="size"/> (outer px) where <paramref name="from"/> was, keeping the corner of it that is
        /// nearest the work area's matching corner fixed, and keep it inside the work area.</summary>
        public static RectF Place(RectF from, Size2 size, RectF work)
        {
            if (work.IsInfinite || work.W <= 0f) return new RectF(from.X, from.Y, size.Width, size.Height);
            float cx = from.X + from.W * 0.5f, cy = from.Y + from.H * 0.5f;
            bool right = cx > work.X + work.W * 0.5f, bottom = cy > work.Y + work.H * 0.5f;
            float x = right ? from.X + from.W - size.Width : from.X;
            float y = bottom ? from.Y + from.H - size.Height : from.Y;
            x = Math.Clamp(x, work.X, MathF.Max(work.X, work.X + work.W - size.Width));
            y = Math.Clamp(y, work.Y, MathF.Max(work.Y, work.Y + work.H - size.Height));
            return new RectF(MathF.Round(x), MathF.Round(y), size.Width, size.Height);
        }
    }

    // ══ 2. THE PICTURE ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The playing cover in a box, decoded for the pixels it covers.</summary>
    internal static Element Cover(string? url, float width, float height, float corner) => Embed.Comp(new CoverProps(url, width, height, corner), static () => new MiniCover());

    sealed record CoverProps(string? Url, float Width, float Height, float Corner);

    /// <summary>The cover in a box, decoded for the device pixels it covers. <see cref="Controls.Artwork"/> left to itself decodes at the
    /// box's DIP size (its hint is taken as device pixels), so on a 150 % display a 310-DIP square drew a 312-px decode over 465 px:
    /// soft and blocky. The edge is rounded UP to a <see cref="CoverDecodeStepPx"/> rung, so a window resized live asks for a new decode
    /// only when it crosses a rung (four or five over the whole size range), and the engine holds the old picture until the new one is in.</summary>
    sealed class MiniCover : Component
    {
        public override Element Render()
        {
            var p = UseProps<CoverProps>();
            float scale = UseContext(Viewport.Scale);
            return Controls.Artwork(p.Url, p.Width, p.Height, p.Corner, decodePx: CoverDecodePx(MathF.Max(p.Width, p.Height), scale),
                keepWhileHidden: true);
        }
    }

    /// <summary>The cover's decode edge (device px) for a box edge (DIP): rounded up to the rung, at most the shared decode ceiling.</summary>
    static int CoverDecodePx(float edgeDip, float scale)
    {
        if (!(scale > 0f) || !float.IsFinite(scale)) scale = 1f;
        int px = (int)MathF.Ceiling(MathF.Max(1f, edgeDip) * scale / CoverDecodeStepPx) * CoverDecodeStepPx;
        return Math.Min(px, Design.ImageDecodeScale.Ceiling);
    }

    /// <summary>The cover's decode rung (device px): coarse enough that a live drag crosses few, fine enough that a rung's overshoot
    /// (at most this much) costs little memory.</summary>
    const int CoverDecodeStepPx = 128;

    // ══ 3. STATE AND VERBS ═══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The playing item's cover url, read live (the options panel's pictures and accent).</summary>
    static string? NowArtUrl()
    {
        var r = Playback.Current.Value;
        if (r.IsNone) return null;
        _ = Entities.ScopeEpoch.Value;   // FIRST (G-179): a scope switch re-points the table read below
        switch (r.Kind)
        {
            case EntityKind.Track:
            {
                _ = Entities.Current.Tracks.Changed.Value;
                var t = new Track(r.Slot);
                if (!t.IsValid) return null;
                return Modules.RadioSongFor(t.Uri.Text)?.ArtworkUrl
                    ?? (t.Knows(TrackFields.Image) ? Controls.ArtUrl(t.ImageId) : null);
            }
            case EntityKind.Episode:
            {
                _ = Entities.Current.Episodes.Changed.Value;
                var e = new Episode(r.Slot);
                return e.IsValid && e.Knows(EpisodeFields.Image) ? Controls.ArtUrl(e.ImageId) : null;
            }
            default:
                return null;
        }
    }

    /// <summary>The mini player is open (the main window is hidden while it is).</summary>
    public static readonly Signal<bool> IsOpen = new(false);
    /// <summary>The mini window is up (open, or leaving on the return's fade): what moves in it gates on it, so a picture keeps playing
    /// while the window fades out instead of stopping at the start of the return.</summary>
    static readonly Signal<bool> s_windowUp = new(false);
    /// <summary>Its picture is in sight, or its options are open (their tiles move): what the pictures' clock gates on.</summary>
    static readonly Signal<bool> s_moves = new(false);
    /// <summary>The options window is open.</summary>
    static readonly Signal<bool> s_options = new(false);
    static readonly Signal<PlayerPicture> s_picture = new(new PlayerPicture(Stage.PictureKind.Cover));
    /// <summary>The per-theme "Colour from the cover" choices (<see cref="Platform.Keys.MiniPlayerArtColour"/>).</summary>
    static readonly Signal<int> s_artColour = new(-1);
    /// <summary>Bumps on every wheel step (the template's volume mark).</summary>
    static readonly Signal<int> s_volumeHud = new(0);
    static readonly Signal<bool> s_onTop = new(true);
    static readonly Signal<(WindowMaterial Material, bool Dark)> s_material = new((WindowMaterial.None, true));
    static IDetachedVideoWindow? s_live;   // the open mini window (its work area caps an escaping menu)
    static bool s_prefsRead;

    static void EnsurePrefs()
    {
        if (s_prefsRead) return;
        s_prefsRead = true;
        int picture = Platform.Settings.Get(Platform.Keys.MiniPlayerFace), drawer = Platform.Settings.Get(Platform.Keys.MiniPlayerDrawer);
        s_picture.Value = PlayerPictures.FromStored(picture);
        s_drawer.Value = drawer < 0 ? (PlayerPictures.WasLyrics(picture) ? MiniDrawer.Lyrics : MiniDrawer.None) : drawer <= (int)MiniDrawer.Queue ? (MiniDrawer)drawer : MiniDrawer.None;
        s_drawn.Value = s_drawer.Peek();
        s_onTop.Value = Platform.Settings.Get(Platform.Keys.MiniPlayerOnTop);
        s_artColour.Value = Platform.Settings.Get(Platform.Keys.MiniPlayerArtColour);
    }

    /// <summary>"Colour from the cover" in <paramref name="mask"/> for a theme slot: its explicit choice, else the theme's default.</summary>
    static bool ArtColourOf(int mask, int slot, bool fallback)
    {
        if (mask < 0 || (uint)slot > 7u) return fallback;
        return (mask & (1 << slot)) != 0 || ((mask & (1 << (slot + 8))) == 0 && fallback);
    }

    /// <summary>The ACTIVE theme's slot and default (its registered <see cref="MiniPlayerStyle"/>), or false before a theme registers one.</summary>
    static bool ActiveArtSlot(out int slot, out bool fallback)
    {
        bool known = Theming.ThemeHost.Registry.TryGetStyle(StyleKeys.MiniPlayer, out var style);
        (slot, fallback) = known ? (style!.ArtColourSlot, style.ArtColourDefault) : (-1, false);
        return known;
    }

    /// <summary>"Colour from the cover" for the ACTIVE theme, read from the stored <paramref name="mask"/>: the Settings dial's value.</summary>
    public static bool ArtColourForActiveTheme(int mask) => ActiveArtSlot(out int slot, out bool fallback) && ArtColourOf(mask, slot, fallback);

    /// <summary>"Colour from the cover" for the active theme, as it stands: one switch for both players. Subscribes to it.</summary>
    public static bool ColourFromCover()
    {
        EnsurePrefs();
        return ArtColourForActiveTheme(s_artColour.Value);
    }

    /// <summary>Set "Colour from the cover" for the ACTIVE theme's slot (after the prefs are loaded, so the
    /// other themes' choices survive); nothing before a theme registers its style.</summary>
    public static void SetArtColourForActiveTheme(bool on)
    {
        EnsurePrefs();
        if (ActiveArtSlot(out int slot, out _)) SetArtColour(slot, on);
    }

    static void SetArtColour(int slot, bool on)
    {
        if ((uint)slot > 7u) return;
        int mask = Math.Max(0, s_artColour.Peek());
        mask &= ~((1 << slot) | (1 << (slot + 8)));
        mask |= on ? 1 << slot : 1 << (slot + 8);
        s_artColour.Value = mask;
        Platform.Settings.Set(Platform.Keys.MiniPlayerArtColour, mask);
    }

    /// <summary>A wheel over the player: volume, <see cref="Rules.WheelStep"/> per notch (unmuting), with the HUD. The engine's steps are
    /// signed toward the content's end (a notch DOWN is positive), so a notch up is louder.</summary>
    static void WheelVolume(float steps)
    {
        if (steps == 0f) return;
        if (Playback.Muted.Peek()) Playback.ToggleMute();
        float v = Math.Clamp(Playback.Volume.Peek() - steps * Rules.WheelStep, 0f, 1f);
        Playback.SetVolume(MathF.Round(v * 100f) / 100f);
        s_volumeHud.Value = s_volumeHud.Peek() + 1;
    }

    /// <summary>Open or close the mini player (the button, the hot key, the jump list, the palette).</summary>
    public static void Toggle(string cause)
    {
        Log.Info(LogCategory, "toggle cause=" + cause + " open=" + !IsOpen.Peek());
        EnsurePrefs();
        IsOpen.Value = !IsOpen.Peek();
    }

    /// <summary>The capture verb (<c>wavee://diag?cmd=mini&amp;open=1&amp;face=2</c>, StoreShot.cs): the picture's stored number (−1 = leave), then open
    /// (1), close (0) or leave (−1). Developer mode only, as every diag verb.</summary>
    internal static void ApplyDiag(int open, int face)
    {
        EnsurePrefs();
        if (face >= 0) ChoosePicture(PlayerPictures.FromStored(face));
        if (open == 1 && !IsOpen.Peek()) Toggle("diag");
        else if (open == 0) Close("diag");
    }

    /// <summary>Back to the full window: the mini player closes, the music plays on.</summary>
    public static void Close(string cause)
    {
        if (!IsOpen.Peek()) return;
        Log.Info(LogCategory, "close cause=" + cause);
        IsOpen.Value = false;
    }

    /// <summary>Pick the picture (the Settings dial's writer), after the prefs are loaded so keep on top and the colours survive.</summary>
    public static void ChoosePicture(PlayerPicture picture)
    {
        EnsurePrefs();
        if (s_picture.Peek() == picture) return;
        s_picture.Value = picture;
        Platform.Settings.Set(Platform.Keys.MiniPlayerFace, PlayerPictures.ToStored(picture));
    }

    /// <summary>Keep on top (the Options panel's writer): persisted and published, so an open window follows at once.</summary>
    public static void SetOnTop(bool on)
    {
        EnsurePrefs();
        if (s_onTop.Peek() == on) return;
        s_onTop.Value = on;
        Platform.Settings.Set(Platform.Keys.MiniPlayerOnTop, on);
    }

    internal static string ArtistText()
    {
        var c = Shell.PlayerBarHost.Props.Credits();
        if (c.Show is { } show) return show.Text;
        var a = c.Artists;
        if (a.Length == 0) return "";
        if (a.Length == 1) return a[0].Text;
        var sb = new System.Text.StringBuilder(a[0].Text);
        for (int i = 1; i < a.Length; i++) sb.Append(", ").Append(a[i].Text);
        return sb.ToString();
    }

    /// <summary>The height a menu of the window can have (DIP, 0 = not known): over or under the window, whichever is more, or beside it (the screen's).</summary>
    static float MenuRoom(bool over)
    {
        if (s_frame is not { } frame) return 0f;
        var (work, bounds) = (frame.Work, frame.Bounds);
        if (work.IsInfinite || work.H <= 0f) return 0f;
        return MathF.Max(0f, over ? MathF.Max(bounds.Y - work.Y, work.Y + work.H - bounds.Y - bounds.H) : work.H) / frame.Scale;
    }

    /// <summary>Something that can be saved plays: a song, an episode, or a radio song that is in the catalogue.</summary>
    static bool CanSave()
    {
        if (Playback.Current.Value is not { IsNone: false, Kind: EntityKind.Track or EntityKind.Episode } current)
            return false;
        string? uri = Shell.NowPlayingFace.UriOf(current);
        return !Modules.IsRadioPlayable(uri) || Modules.RadioSongFor(uri)?.MatchedTrack is { IsValid: true };
    }

    /// <summary>What the window's views are given; <paramref name="body"/> owns the state and the root box.</summary>
    static MiniPlayerProps PropsFor(Body body) => new()
    {
        Stage = body.Stage,
        OnRealized = body.Realized,
        OnKeyDown = body.OnKey,
        OnFocusChanged = body.OnFocus,
        Place = s_place,
        SetShape = PickShape,
        BackToWavee = static () => Close("back"),
        WheelVolume = WheelVolume,
        VolumeHud = s_volumeHud,
        UseMaterial = static (m, dark) => s_material.Value = (m, dark),
        MenuRoom = MenuRoom,
        Bar = Shell.PlayerBarHost.Props,
        // the full screen's controls over this window: its line is the bar's own (nothing here waits for a scrub), its times run while the window is up
        Transport = Wavee.Stage.TransportProps(body.Stage) with
        {
            SeekBar = static (_, draw) => Shell.SeekBarDrawn(draw),
            TimeText = static (remaining, draw) => Shell.StageTimeText(remaining, s_windowUp, draw),
        },
        ArtistText = ArtistText,
        SpokenText = static () => Playback.Dj.CaptionNow(),
        CanSave = CanSave,
        ToggleDevicePicker = static (overlay, anchor, handle) => Shell.EscapedToggleDevicePicker(overlay, anchor, handle, MenuRoom(over: false)),
        Drawer = s_drawer,
        Drawn = s_drawn,
        ToggleDrawer = ToggleDrawer,
        LyricsView = static v => Lyrics.MiniView(v.Colours, v.TypeScale, v.Band, v.Gutter, s_lyricsSeen),
        QueueView = static () => Queue.StagePane(),
        Picture = s_picture,
        // The options' rows are the Settings dials themselves (one writer each), recorded as written from the mini player.
        SetPicture = static p => { if (PlayerPictures.IndexOf(p) is >= 0 and int at) SettingsSpec.Dial("lyrics.mini.face").WriteChoice(at, SettingsSurfaces.MiniPlayerOptions); },
        ArtUrl = NowArtUrl,
        OnTop = s_onTop,
        SetOnTop = static on => SettingsSpec.Dial("lyrics.mini.onTop").WriteToggle(on, SettingsSurfaces.MiniPlayerOptions),
        CoverColour = ColourFromCover,
        SetCoverColour = static on => SettingsSpec.Dial("lyrics.mini.artColour").WriteToggle(on, SettingsSurfaces.MiniPlayerOptions),
        OptionsOpen = static open => s_options.SetIfChanged(open),
    };

    // ══ 4. THE WINDOW'S CONTENT ═════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The mini window's root: its own overlay host (flyouts, the device picker) inside the theme providers, which re-render it
    /// on a theme switch. A detached window builds its own AppHost, so nothing of the main window's tree reaches it.</summary>
    [CoreHost]
    internal sealed class Root : Component
    {
        public override Element Render() => Theming.ThemeRoot.Wrap(static () =>
            OverlayHost.Create(Embed.Comp(static () => new Body()), isPrimaryToastHost: false));
    }

    /// <summary>The window's content: the state every view of it reads (a full screen's: the song, its colours, what the pictures need), the glides' clock
    /// and the keys, then `Player.Mini`.</summary>
    internal sealed class Body : Component
    {
        readonly Stage.StageCtx _ctx = new(s_moves, mini: true);
        readonly MiniPlayerProps _props;
        readonly Action _publish;
        InputHooks? _hooks;
        NodeHandle _root;
        bool _stepping;
        int _moved;

        public Body()
        {
            _props = PropsFor(this);
            _publish = () => Wavee.Stage.PublishColours(_ctx, NowArtUrl() ?? "", dark: !Theming.Roles.R.IsLight);
            _moved = s_move.Peek();
        }

        internal Stage.StageCtx Stage => _ctx;
        internal void Realized(NodeHandle h) => _root = h;

        /// <summary>The keys go to the root box, as in the full screen: focus is never nowhere while the window is up.</summary>
        internal void OnFocus(bool got)
        {
            if (got || _root.IsNull) return;
            if ((_hooks?.GetFocus?.Invoke() ?? default).IsNull) _hooks?.FocusNode?.Invoke(_root, false);
        }

        /// <summary>The full screen's keys where they mean something here: L and Q open the drawer's pages, N is next, S saves, Esc goes back to Wavee; the
        /// rest is the player bar's own map (Space, the arrows).</summary>
        internal void OnKey(KeyEventArgs e)
        {
            if (e.Handled) return;
            if (e.Mods == KeyModifiers.None)
            {
                if (e.KeyCode == Keys.Escape) { e.Handled = true; Close("escape"); return; }
                if (!e.IsRepeat && Letter(e.KeyCode)) { e.Handled = true; return; }
            }
            Shell.RunPlayerKey(e, true, "mini.space");
        }

        static bool Letter(int key)
        {
            switch (key)
            {
                case Keys.L: ToggleDrawer(MiniDrawer.Lyrics); return true;
                case Keys.Q: ToggleDrawer(MiniDrawer.Queue); return true;
                case Keys.N: PlayerVerbs.Default.Next(); return true;
                case Keys.S: PlayerVerbs.Default.ToggleLike(); return true;
                default: return false;
            }
        }

        public override Element Render()
        {
            var ctx = _ctx;
            var hooks = _hooks = UseContext(InputHooks.Current);
            var vp = UseContextSignal(Viewport.Size);
            float scale = UseContext(Viewport.Scale);
            int epoch = Tok.Epoch;
            UseSignalEffect(() => Track(vp.Value, scale));
            UseEffect(Arrange, DepKey.From(epoch, 0, 0, 0));   // another theme's card has other measures

            // The glides' clock: THIS window's frames (the owner sits in the main window's tree, which is hidden while the mini player shows, and a
            // hidden tree's clocks pause). One step per frame while it glides, as the house FrameTicker does it: the frame subscription exists only
            // while gliding, and the subscribing run never steps (the step that began the glide already ran in that flush).
            UseSignalEffect(() =>
            {
                int move = s_move.Value;
                if (move == _moved) return;
                _moved = move;
                Reactive.Untrack(s_beginGlide);
            });
            var frame = UseContextSignal(FluentGpu.Hooks.FrameClock.Tick);
            UseSignalEffect(() =>
            {
                if (!s_gliding.Value) { _stepping = false; return; }
                _ = frame.Value;
                if (!_stepping) { _stepping = true; return; }
                Reactive.Untrack(s_stepGlide);
            });

            // the song and what the pictures read of it; under an open drawer that covers it the picture stands still
            Wavee.Stage.UseMotionPrefs(Context, ctx);
            Wavee.Stage.UseSong(Context, ctx);
            UseSignalEffect(() => { if (s_picture.Value is { IsFace: true } p) ctx.Kind.SetIfChanged(p.Face); });
            UseSignalEffect(static () => s_moves.SetIfChanged(s_windowUp.Value && (s_options.Value || s_drawer.Value == MiniDrawer.None || s_place.Value.Split)));
            var picture = UseComputed<Stage.PictureKind>(() => Wavee.Stage.PictureRules.Shown(s_picture.Value.Kind, false, false, ctx.HasCanvas.Value, ctx.HeroFact.Value));
            var pane = UseComputed<Stage.PaneKind>(static () => s_options.Value ? Wavee.Stage.PaneKind.Pictures
                : s_drawer.Value switch { MiniDrawer.Lyrics => Wavee.Stage.PaneKind.Lyrics, MiniDrawer.Queue => Wavee.Stage.PaneKind.Queue, _ => Wavee.Stage.PaneKind.None });
            var layout = UseComputed<Stage.Layout>(static () => s_place.Value is var p ? Wavee.Stage.Layout.Mini(p.Card.W, p.Card.H, p.Picture, p.Drawer, Rules.PlaySize(p.Shape)) : default);
            ctx.Bind(picture, pane, layout);
            UseSignalEffect(_publish);
            UseEffect(_publish, DepKey.From(epoch, 0, 0, 0));

            UseLayoutEffect(() => { if (!_root.IsNull) hooks.FocusNode?.Invoke(_root, false); }, DepKey.Empty);
            return Ctx.Provide(Wavee.Stage.StageContext, ctx, new BoxEl
            {
                Grow = 1f, AlignSelf = FlexAlign.Stretch, ZStack = true,
                Children = [ViewSlots.View(ViewKeys.MiniPlayer, _props), Wavee.Stage.PictureMachinery(static () => s_picture.Value.Kind == Wavee.Stage.PictureKind.Artist)],
            });
        }
    }

    // ══ 5. THE INSPECTOR'S WINDOW ════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The inspector's `mount mini=1`: the window's content alone, filling the inspector's window (its overlay host; the headless root adds the
    /// theme providers), with the mini player reading as open so its pictures run. Nothing can move that window: a shape or a drawer is asked for by the
    /// mount's own size (`w= h=`, `drawer=`, `card=`).</summary>
    internal static readonly Func<Element> InspectContent = static () => Inspected(Embed.Comp(static () => new Body()));

    /// <summary>The inspector's `mount mini=1 deskW= deskH=`: the window's content at <paramref name="window"/> in the bottom-right corner of a
    /// stand-in screen, under ONE overlay host spanning the screen, so a menu that escapes the real window draws where it would open. That window
    /// glides, as the real one does.</summary>
    internal static Func<Element> InspectDesk(Size2 window) => () => Inspected(Embed.Comp(new DeskProps(window), static () => new Desk()));

    /// <summary>The content under its overlay host, with the one part of the main window it depends on: what the playing song has for a Canvas.</summary>
    static Element Inspected(Element content) => OverlayHost.Create(new BoxEl
    {
        Grow = 1f, AlignSelf = FlexAlign.Stretch, ZStack = true, Children = [content, Embed.Comp(static () => new CanvasVideo.Observer())],
    }, isPrimaryToastHost: false);

    sealed record DeskProps(Size2 Window);

    sealed class Desk : Component, IFrame
    {
        static readonly ColorF Screen = new(0.5f, 0.5f, 0.52f, 1f);
        /// <summary>The window's inset from the stand-in screen's corner.</summary>
        const float Inset = 12f;

        readonly Signal<RectF?> _moved = new(null);
        readonly Signal<bool> _up = new(false);
        Size2 _desk, _window;

        public Desk() => ResetFrame(this, fresh: true);

        public float Scale => 1f;
        public RectF Bounds => _moved.Peek() ?? Resting;
        public RectF Work => new(0f, 0f, _desk.Width, _desk.Height);
        public void Move(RectF outer) => _moved.Value = outer;
        public void Rest(RectF card) { }

        RectF Resting => new(_desk.Width - _window.Width - Inset, _desk.Height - _window.Height - Inset, _window.Width, _window.Height);

        public override Element Render()
        {
            _window = UseProps<DeskProps>().Window;
            _desk = UseContext(Viewport.Size);
            _ = _up.Value;   // a drawer that was left open moves the window while it is still being mounted: that is seen by the render after it
            UseEffect(() => _up.SetIfChanged(true), DepKey.Empty);
            var r = _moved.Value ?? Resting;
            return new BoxEl
            {
                Grow = 1f, AlignSelf = FlexAlign.Stretch, ZStack = true, Fill = Screen,
                Children =
                [
                    new BoxEl
                    {
                        Width = r.W, Height = r.H, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start, Direction = 1, ClipToBounds = true,
                        Margin = new Edges4(r.X, r.Y, 0f, 0f),
                        Children = [Ctx.Provide(Viewport.Size, new Size2(r.W, r.H), Embed.Comp(static () => new Body()))],
                    },
                ],
            };
        }
    }

    /// <summary>The state an inspector mount asks for: the picture's stored number (−1 = as stored), the page of the drawer (0 = closed), and in a window that
    /// nothing can move the height of its card (0 = the window is the card).</summary>
    internal static void InspectMount(bool mini, int face, int drawer, float card)
    {
        EnsurePrefs();
        if (IsOpen.Peek() != mini) IsOpen.Value = mini;
        if (s_windowUp.Peek() != mini) s_windowUp.Value = mini;
        ResetFrame(null, fresh: false);
        if (!mini) return;
        if (face >= 0) s_picture.Value = PlayerPictures.FromStored(face);
        s_drawer.Value = (MiniDrawer)drawer;
        if (drawer > 0) s_drawn.Value = s_drawer.Peek();
        s_card = card;
    }
}
