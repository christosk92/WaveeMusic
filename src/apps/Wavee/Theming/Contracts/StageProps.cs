// ── Theming/Contracts/StageProps.cs ────────────────────────────────────────────────────────────────────────────────
// the props of the full-screen player's views
//
// Role: CONTRACT
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// THE STAGE IS A CORE SURFACE AND A THEME PICTURE. `Stage.SurfaceCore` (Shell\Stage.UI.cs) keeps every hook, effect and state machine of the
// full-screen player: the window and the focus scope, the hiding of the controls and the cursor, the keys, the stored choices mirrored into
// `Stage.StageCtx`, what is drawn (the picture, the panel, where everything stands) and the colours. What it does NOT own is the picture:
//
//   `Stage.Root`        StageRootProps         the BACK: the ground, the pictures that fill the screen, the hollow place of a music video
//   `Stage.Foreground`  StageForegroundProps   the FRONT, painted after the video: words, cover, title, panel, controls
//   `Stage.Pane`        StagePaneProps         the panel's region; in it `Queue.StagePane`, `Stage.ArtistPane`, `Stage.Gallery` (all pictures)
//   `Stage.Caption`     StageCaptionProps      the line being sung over a visualizer (its own file)
//   `Stage.EndCard`     StageEndCardProps      "Up next in 5" when a music video ends
//
// How they LOOK in a theme is a style record (`StageStyle`, `StyleKeys.Stage`): the shipped themes share one set of templates and state only that.
//
// WHY THE ROOT IS MOUNTED THROUGH `Mount`. The surface is a component with hooks that must run in a fixed order whatever theme is active, and its
// tree is the structure's: so the frame mounts the key, the template calls `props.Mount(Draw)` and the core component hands `Draw` the view it
// decided on each render. `Draw` is a static method: the delegate is cached, so a re-run of the template with the same registry passes an equal
// argument and re-renders nothing; another structure's `Draw` re-renders the surface in place.
//
// The state is the ambient signal bag `Stage.StageCtx`: the views read its signals and call its verbs. What a theme may not name (`Entities`,
// `Playback`, `Shell`, `Prefs`) arrives as a fact it calls inside its render (a signal read there subscribes that view) or as a verb. Every
// record is built ONCE per stage context, so the props stay equal across the surface's renders.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Input;
using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

// ── the back and the front ──────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The props of <see cref="ViewKeys.StageRoot"/>.</summary>
public sealed record StageRootProps
{
    /// <summary>Mount the core surface drawing its back with the given static method (see the file header).</summary>
    public required Func<Func<StageRootView, Element>, Element> Mount { get; init; }
}

/// <summary>What the back is drawn from. The draw runs inside the surface's own render: read signals in the parts it mounts, not in it.</summary>
public sealed record StageRootView
{
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>The stage's size (the window's).</summary>
    public required float Width { get; init; }
    public required float Height { get; init; }

    /// <summary>Put this on the hollow box where the music video stands (<c>OnRealized</c>), at <c>Stage.Layout.Picture</c>, while the picture is
    /// <c>PictureKind.Video</c>: the one presenter follows its painted rect. Nothing of the back may be painted over that box (the video erases
    /// it), and no ancestor of it may carry an opacity, a scale or a layout transition.</summary>
    public required Action<NodeHandle> PictureRealized { get; init; }

    /// <summary>The artist's photo.</summary>
    public required StageHeroProps Photo { get; init; }
}

/// <summary>The artist's photo (<c>PictureKind.Artist</c>).</summary>
public sealed record StageHeroProps
{
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>The playhead is in the last seconds of the track: the next track's photo decodes hidden under this one (a playback read, made inside
    /// the render).</summary>
    public required Func<bool> PrefetchDue { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.StageForeground"/>: the front of the stage. Its root box carries the surface's pointer and key wiring;
/// the parts gate themselves on <c>StageCtx.In(beat)</c> (1 the title and the shades, 2 the controls and the panel, 3 the top row).</summary>
public sealed record StageForegroundProps
{
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>The root box: focusable, the key map's home. Hand its node back.</summary>
    public required Action<NodeHandle> OnRealized { get; init; }

    /// <summary>The pointer moved anywhere over the stage. Wire it as <c>OnPointerMoveWithin</c> (it hears a move over any part of the stage) rather
    /// than <c>OnHoverMove</c> (the hovered leaf alone, so a move over a child is lost).</summary>
    public required Action<Point2> OnHoverMove { get; init; }

    public required Action OnPointerExit { get; init; }

    public required Action<WheelEventArgs> OnPointerWheel { get; init; }

    public required Action<KeyEventArgs> OnKeyDown { get; init; }

    public required Action<bool> OnFocusChanged { get; init; }

    /// <summary>The panel's core host (it mounts <see cref="ViewKeys.StagePane"/>).</summary>
    public required Func<Element> Pane { get; init; }

    /// <summary>The core host of the line being sung (it mounts <see cref="ViewKeys.StageCaption"/>). Mount it while <c>StageCtx.CaptionOn</c>.</summary>
    public required Func<Element> Caption { get; init; }

    /// <summary>The core host of the end card (it mounts <see cref="ViewKeys.StageEndCard"/>). Mount it while <c>StageCtx.EndCard</c>.</summary>
    public required Func<Element> EndCard { get; init; }

    public required StageTitleProps Title { get; init; }

    public required StageTransportProps Transport { get; init; }

    /// <summary>What the panels' settings and the "…" menu write.</summary>
    public required IStageSettingsVerbs Settings { get; init; }

    /// <summary>The Up next panel's settings.</summary>
    public required StageQueueSettings Queue { get; init; }
}

// ── the title ───────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The song's name and its artists.</summary>
public sealed record StageTitleProps
{
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>The title shown (the playing track's, or the "Nothing playing" sentence).</summary>
    public required Func<string> Title { get; init; }

    /// <summary>The artists' line.</summary>
    public required Func<StageArtistsFacts> Artists { get; init; }

    /// <summary>The song's menu (asked when it opens; null = none): the controls' "…" button and a right-click on the title.</summary>
    public required Func<ContextMenuModel?> NowPlayingMenu { get; init; }

    /// <summary>Open the playing track's artist: closes the stage first, then navigates. The argument is the shared-element <c>Begin</c> from the
    /// template's context.</summary>
    public required Action<Action<string>?> OpenArtist { get; init; }

    /// <summary>The marquee preference (Settings > Appearance): a title that does not fit scrolls instead of ellipsising. Read in the render.</summary>
    public required Func<bool> Marquee { get; init; }
}

/// <summary>The artists' line and whether it links to an artist page.</summary>
/// <param name="Line">Every billed artist, "" when there is nothing to show.</param>
/// <param name="Enabled">The artist has a page to open.</param>
public readonly record struct StageArtistsFacts(string Line, bool Enabled);

// ── the controls ────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The controls: the progress line, the times and the button row. The facts are read inside the part's render that draws them.</summary>
public sealed record StageTransportProps
{
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>Everything the button row draws that is playback state; the call reads the signals.</summary>
    public required Func<StageTransportFacts> Facts { get; init; }

    /// <summary>TogglePlay, Previous, Next, ToggleShuffle, CycleRepeat.</summary>
    public required IPlayerVerbs Verbs { get; init; }

    /// <summary>The bar's own seek host drawing the line the theme gives it (chapters, a video's picture under the pointer and a song's sung line
    /// included: place <see cref="SeekRailProps.Chapters"/>). The first argument is the scrub edge that holds the controls
    /// (<c>StageCtx.Scrubbing</c>); the draw must be ONE delegate for the part's life. The line never rests: it stays when the controls go.</summary>
    public required Func<Action<bool>, Func<SeekRailProps, Element>, Element> SeekBar { get; init; }

    /// <summary>The bar's own elapsed (false) or remaining (true) time label, drawn as the theme gives it (its text is a bind: a tick re-renders
    /// nothing). It holds its last text while the controls are hidden. The draw must be ONE delegate for the part's life.</summary>
    public required Func<bool, Func<TimeLabelProps, Element>, Element> TimeText { get; init; }

    /// <summary>Is playback muted (read inside the mute button's own render).</summary>
    public required Func<bool> Muted { get; init; }

    public required Action ToggleMute { get; init; }

    /// <summary>The playback volume 0..1 (read inside the volume slider's own effect).</summary>
    public required Func<float> Volume { get; init; }

    public required Action<float> SetVolume { get; init; }

    /// <summary>The output device button's glyph and name (read inside the button's own render).</summary>
    public required Func<StageDeviceFacts> Device { get; init; }

    /// <summary>The device picker's rows, built when it opens.</summary>
    public required Func<List<MenuFlyoutItem>> DeviceItems { get; init; }

    /// <summary>The device picker was opened (a demand for the device list).</summary>
    public required Action OpenDevicePicker { get; init; }
}

/// <summary>What the button row draws that is playback state.</summary>
/// <param name="Playing">Playing (the disc shows pause).</param>
/// <param name="PrimaryEnabled">There is a track and it is not loading.</param>
/// <param name="CanTransport">Shuffle and repeat are armable.</param>
/// <param name="PrevEnabled">Previous is armed.</param>
/// <param name="NextEnabled">Next is armed.</param>
/// <param name="Shuffle">Shuffle is on.</param>
/// <param name="RepeatOn">Repeat is on (context or track).</param>
/// <param name="RepeatOne">Repeat is the single track.</param>
/// <param name="Saved">The playing track is saved.</param>
/// <param name="Like">The heart's verb (null: nothing to save).</param>
public readonly record struct StageTransportFacts(bool Playing, bool PrimaryEnabled, bool CanTransport, bool PrevEnabled, bool NextEnabled,
    bool Shuffle, bool RepeatOn, bool RepeatOne, bool Saved, Action? Like)
{
    /// <summary>Shuffle may not be toggled now, and why (the playing context forbids it: the DJ): the button draws disabled with this
    /// tooltip. Null while it may be pressed.</summary>
    public string? ShuffleLock { get; init; }
    /// <summary>The song could not be played: the play button tries it again (<c>IPlayerVerbs.Retry</c>).</summary>
    public bool Retry { get; init; }
    /// <summary>An episode plays: it is kept with a plus and a tick, as everywhere, not with a heart.</summary>
    public bool Episode { get; init; }
    /// <summary>The repeat button's twin of <see cref="ShuffleLock"/>.</summary>
    public string? RepeatLock { get; init; }
    /// <summary>AI DJ plays here: its line ("DJ · Vibes") and "Let DJ pick". Null otherwise.</summary>
    public DjChrome? Dj { get; init; }
}

/// <summary>The output device button's face.</summary>
public readonly record struct StageDeviceFacts(string Glyph, string Name)
{
    /// <summary>The name is the core's word ("System default"), not a device's own name: a theme may re-case it.</summary>
    public bool Word { get; init; }
}

// ── the panels ──────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The props of <see cref="ViewKeys.StagePane"/>: the panel's region. The template draws the region (its box is <c>Stage.Layout.Panel</c>, how
/// it comes and goes) and the frame each panel's body stands in; WHICH panel is shown and the KeepAlive that keeps each one's state are the core's
/// (<see cref="Panes"/>). Built once per stage context: the template re-renders on the context's signals it reads.</summary>
public sealed record StagePaneProps
{
    /// <summary>The ambient signal bag (the layout, the shown panel).</summary>
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>The core's KeepAlive over the shown panel, keyed <c>pane:&lt;kind&gt;</c>: it wraps each panel's body in <c>frame</c> (the theme's frame)
    /// and mounts <c>empty</c> before any panel was open. A panel that closes keeps its body: fade the region, do not unmount it. Call it from the
    /// template's render and place what comes back.</summary>
    public required Func<Func<Element, Element>, Func<Element>, Element> Panes { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.StageGallery"/>: the list of all pictures, and the settings of the one that shows.</summary>
public sealed record StageGalleryProps
{
    public required Stage.StageCtx Stage { get; init; }

    public required IStageSettingsVerbs Verbs { get; init; }

    /// <summary>The music video's settings (where it plays, aspect ratio, quality, playback speed, off), built when the menu opens.</summary>
    public required Func<IReadOnlyList<MenuFlyoutItem>> VideoMenu { get; init; }
}

/// <summary>The Up next panel's settings: what happens between songs and after the last one. The facts subscribe the render that calls them.</summary>
public sealed record StageQueueSettings
{
    /// <summary>Similar songs follow the last one.</summary>
    public required Func<bool> Autoplay { get; init; }
    public required Action<bool> SetAutoplay { get; init; }

    public required Func<bool> Crossfade { get; init; }
    public required Action<bool> SetCrossfade { get; init; }

    /// <summary>The crossfade's length in words ("6 s"), "" when it is off or a mix decides it.</summary>
    public required Func<string> CrossfadeLength { get; init; }

    /// <summary>Why the crossfade does not decide this playlist's joins ("Mix is on for this playlist"), "" when it does.</summary>
    public required Func<string> CrossfadeNote { get; init; }

    /// <summary>Opens Settings at the crossfade's length (it leaves the full screen first).</summary>
    public required Action OpenCrossfadeLength { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.StageEndCard"/>: the end-of-video card ("Up next in 5"). The track it names is the queue's first row
/// (<see cref="QueueProps.Rows"/>[0]: what the advance plays), its facts through <see cref="Lane"/> (<see cref="IQueueLane.TextOf"/>,
/// <see cref="IQueueLane.VideoOf"/>: the shelf's 16:9 thumbnail). The countdown and the two verbs are the stage's (<c>StageCtx.EndSeconds</c>,
/// <c>EndRemainingMs</c>, <c>EndPlayNow</c>, <c>EndCancel</c>), read from the stage's context.</summary>
public sealed record StageEndCardProps
{
    /// <summary>What the queue is (the first row is the card's track).</summary>
    public required QueueProps Queue { get; init; }

    /// <summary>The row facts.</summary>
    public required IQueueLane Lane { get; init; }

    /// <summary>The name of what the deck plays from (the card's "From ..." line); empty when there is none.</summary>
    public string From { get; init; } = "";
}

/// <summary>What the stage's menus and its list of pictures write: each is one stored choice, the visualizer's pick (with its diagnostics line) or
/// the audio seam. A theme calls these; it never names <c>Prefs</c>.</summary>
public interface IStageSettingsVerbs
{
    /// <summary>The spectrum with the cover or the photo (a <c>Stage.SpectrumStyle</c> value).</summary>
    void SetSpectrum(int style);

    /// <summary>The photo's slow pan and zoom, and its dimming (0..100).</summary>
    void SetHeroMotion(bool on);

    void SetHeroDim(int percent);

    void SetSensitivity(float value);

    /// <summary>The line being sung over a visualizer that has the screen.</summary>
    void SetLyricsOverlay(bool on);

    void SetCalm(bool on);

    void SetMoments(bool on);

    /// <summary>The sync offset in ms (the stored value and the audio graph's spectrum offset).</summary>
    void SetSyncOffsetMs(int ms);

    /// <summary>The lyrics' size (a <c>Stage.LyricsSizes</c> value).</summary>
    void SetLyricsSize(int size);

    /// <summary>The controls never go away.</summary>
    void SetKeepControls(bool on);

    /// <summary>"Colour from the cover", one switch per theme for both players; read it with <c>MiniPlayer.ColourFromCover()</c>.</summary>
    void SetCoverColour(bool on);

    /// <summary>Pick a visualizer (the stored one and the always-on pick line).</summary>
    void PickFace(Visualizer.Kind face);

    /// <summary>The lyrics' depth blur, 0 (off) ..100. Read the value with <c>Lyrics.Prefs.BlurStrength()</c>.</summary>
    void SetLyricsBlur(int strength);
}
