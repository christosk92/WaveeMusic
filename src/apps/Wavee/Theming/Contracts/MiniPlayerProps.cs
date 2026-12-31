// ── Theming/Contracts/MiniPlayerProps.cs — the mini player's contract (#197) ─────────────────────────────────────────────
//
// The always-on-top mini player window draws `Player.Mini` (ViewKeys.Player.cs) over the player bar's own core (`Bar`: its facts,
// verbs, seek rail, time labels, device picker and volume cell) plus what only the mini player has: the shape the window is in,
// the face that fills its art and the window verbs. The window decides the shape from its own size (never the main window's
// tier), the core builds the face (cover, lyrics, Canvas, a player style), the theme draws the rest (`MiniPlayerStyle`).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Pal;
using FluentGpu.Signals;
using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

/// <summary>The window's four forms. The content reads its form from the live size (each by what it needs: <c>MiniPlayer.Rules.Live</c>)
/// and the window keeps whatever size the user gives it. Values are not persisted (the rect is).</summary>
public enum MiniShape : byte
{
    /// <summary>Shorter than the other forms: thumb, title or lyric, controls on hover.</summary>
    Strip,
    /// <summary>Clearly landscape, the default card: the art box at the height, every core control at rest beside it.</summary>
    Wide,
    /// <summary>The filling form (everything else): the face fills the window, controls on hover.</summary>
    Square,
    /// <summary>Clearly portrait: the face above (or behind) the full transport.</summary>
    Tall,
}

/// <summary>What kind of picture a face is: decides whether it sits in the art box or fills the window behind the controls.</summary>
public enum MiniFaceKind : byte
{
    /// <summary>The album art.</summary>
    Cover,
    /// <summary>Synced lyrics: a line pair in a strip, a scrolling column elsewhere.</summary>
    Lyrics,
    /// <summary>The track's looping 9:16 video (falls back to the cover).</summary>
    Canvas,
    /// <summary>The analyser face.</summary>
    Visualizer,
    /// <summary>A physical player style (vinyl, CD, cassette, reel): an object on a ground.</summary>
    Object,
}

/// <summary>Where a face is drawn: the strip's thumbnail, the art box, the whole window behind the controls, (lyrics only) the
/// strip's line pair in place of the title, or the options panel's picture tile (a still picture: a deck face held at rest, nothing
/// that asks for frames).</summary>
public enum MiniFaceUse : byte { Thumb, Box, Fill, Line, Tile }

/// <summary>One face request: which face, the box it fills (DIP), the playing cover, the box's corner radius and where it sits.
/// Built by the template, answered by the core (<see cref="MiniPlayerProps.FaceView"/>). <paramref name="Paint"/> draws the analyser face in
/// the theme's own way (the core feeds it the full player's bands); null keeps the full player's picture.</summary>
public readonly record struct MiniFaceRequest(int Face, float Width, float Height, string? ArtUrl, float Corner, MiniFaceUse Use,
    Func<MiniVisualizerFrame, Element>? Paint = null);

/// <summary>What a theme's visualizer draws from: its box and the full player's analyser bands (0..1, the deck clock writes them at a
/// perceptual quantum; silent audio leaves them at rest). <paramref name="Running"/> is true while the face may loop (playing, shown).</summary>
public sealed record MiniVisualizerFrame(float Width, float Height, FloatSignal[] Bands, FloatSignal[] Peaks, IReadSignal<bool> Running);

/// <summary>What the lyrics face can show.</summary>
public enum MiniLyricsState : byte
{
    /// <summary>Nothing playing, or the document is not here yet.</summary>
    None,
    /// <summary>The song has no words (an instrumental, or a document with no lines).</summary>
    Instrumental,
    /// <summary>Words without timing: the face cannot follow them.</summary>
    Unsynced,
    /// <summary>Synced lines: <see cref="MiniLyricsFrame.Active"/> follows the playhead.</summary>
    Lines,
}

/// <summary>One render of the lyrics face's core host: the lines and the active one (a signal the drawer reads where it re-renders; it moves
/// once per line, never per frame).</summary>
public sealed record MiniLyricsFrame(MiniLyricsState State, IReadOnlyList<string> Lines, IReadSignal<int> Active);

/// <summary>The mini player's props. The core host builds ONE instance per window (verbs and signals are stable), so the template
/// re-runs on the signals it reads, never on a fresh record.</summary>
public sealed record MiniPlayerProps
{
    /// <summary>The player bar's core: facts (<c>Bar.Host.Use</c>), verbs, seek rail, time labels, device picker, volume.</summary>
    public required PlayerBarProps Bar { get; init; }
    /// <summary>The shape the window is in now (from its own size).</summary>
    public required IReadSignal<MiniShape> Shape { get; init; }
    /// <summary>The face index (into <see cref="FaceCount"/>).</summary>
    public required IReadSignal<int> Face { get; init; }
    /// <summary>How many faces there are; the order is the core's.</summary>
    public required int FaceCount { get; init; }
    /// <summary>A face's kind (decides where it sits).</summary>
    public required Func<int, MiniFaceKind> FaceKind { get; init; }
    /// <summary>A face's display name (localised).</summary>
    public required Func<int, string> FaceName { get; init; }
    /// <summary>Builds a face for a box (the core's: deck faces, Canvas, lyrics, the cover).</summary>
    public required Func<MiniFaceRequest, Element> FaceView { get; init; }
    /// <summary>A time label's text bind (true: the right one, remaining or duration): the template draws it in the style's detail type,
    /// flush with its column's edges.</summary>
    public required Func<bool, Func<string>> TimeText { get; init; }
    /// <summary>Flip the right time between remaining and duration (a click on it).</summary>
    public required Action ToggleRemaining { get; init; }
    /// <summary>The artist line of the playing item.</summary>
    public required Func<string> ArtistText { get; init; }
    /// <summary>The third line (album · year, or "Playing on …" when another device plays).</summary>
    public required Func<string> DetailText { get; init; }
    /// <summary>AI DJ (plan-dj §2.8, "a caption line"): the DJ's words while it talks, "" otherwise. The title block's second line shows them
    /// in place of the artist line (the same slot, so nothing moves); a bleed of the artist's name keeps the name. Reactive. Appended
    /// (contract additive): a host that does not set it shows the artist line as before.</summary>
    public Func<string> SpokenText { get; init; } = static () => "";
    /// <summary>Pick a face (the options panel).</summary>
    public required Action<int> SetFace { get; init; }
    /// <summary>Back to the full window (the mini player closes; the music never stops).</summary>
    public required Action BackToWavee { get; init; }
    /// <summary>Keep on top (the switch in Options).</summary>
    public required IReadSignal<bool> OnTop { get; init; }
    /// <summary>Toggle keep on top.</summary>
    public required Action ToggleOnTop { get; init; }
    /// <summary>Resize the window to a shape (Options), keeping its nearest corner.</summary>
    public required Action<MiniShape> SetShape { get; init; }
    /// <summary>A wheel over the player: volume, in the engine's detents (positive toward the content's end: a notch down is quieter).</summary>
    public required Action<float> WheelVolume { get; init; }
    /// <summary>The template's choice of window material for the active theme and mode, applied by the window owner.</summary>
    public required Action<WindowMaterial, bool> UseMaterial { get; init; }

    /// <summary>"Colour from album art" for a theme (the style's <see cref="MiniPlayerStyle.ArtColourSlot"/>), given that theme's default.
    /// A tracked read.</summary>
    public required Func<int, bool, bool> ArtColour { get; init; }
    /// <summary>Set "Colour from album art" for a theme slot.</summary>
    public required Action<int, bool> SetArtColour { get; init; }
    /// <summary>The playing item's cover url (null for none). A tracked read: the options panel's pictures and accent follow a track change.</summary>
    public required Func<string?> ArtUrl { get; init; }
    /// <summary>The playing song's colours, the full screen's too (<see cref="StageStyle.Colours"/>). A tracked read: a new song, a late grading and the
    /// switch "Colour from the cover" re-run it.</summary>
    public required Func<PlayerColours> Colours { get; init; }
    /// <summary>A cover's accent, floored for text (null until its grading lands, or for no cover). A tracked read: a late grading re-runs it.</summary>
    public required Func<string?, ColorF?> AlbumAccent { get; init; }
    /// <summary>The seek rail's core host (the scrub, the pixel dwell, the commit) drawn by the template instead of the theme's player rail.</summary>
    public required Func<Func<SeekRailProps, Element>, Element> SeekRail { get; init; }
    /// <summary>The strip's lyric ticker's core host: it reads the one lyrics document, ticks the active line while the mini player shows, and
    /// draws through the template's callback.</summary>
    public required Func<Func<MiniLyricsFrame, Element>, Element> Lyrics { get; init; }
    /// <summary>The lyrics face's window (wide, square, tall): the app's own lyrics view (the side pane's rows, ink, wipe and follow, in the
    /// theme's style), ticking while the mini player shows.</summary>
    public required Func<MiniLyricsView, Element> LyricsView { get; init; }
    /// <summary>Open the player bar's own device picker over an anchor, or close it when it is open: the bar's toggle, escaping this small
    /// window into a popup over the screen.</summary>
    public required Action<IOverlayService, Ref<NodeHandle>, Ref<OverlayHandle?>> ToggleDevicePicker { get; init; }
    /// <summary>The save heart can act: something is playing that can be saved (the bar's own gate also folds in its tier's slot, which is the
    /// main window's, not this one's).</summary>
    public required Func<bool> CanSave { get; init; }
    /// <summary>Bumps on every wheel step over the player (the volume HUD shows for a moment).</summary>
    public required IReadSignal<int> VolumeHud { get; init; }
    /// <summary>The tall column has room for the volume row (a size rule of the window, decided by the core).</summary>
    public required IReadSignal<bool> Roomy { get; init; }
}

/// <summary>How a theme draws the save heart.</summary>
public enum MiniHeart : byte
{
    /// <summary>A plain glyph button; saved, the glyph fills in the accent.</summary>
    Plain,
    /// <summary>Zune: a ring around the glyph in the button's ink.</summary>
    Ring,
    /// <summary>Classic: an album-tinted plate under the accent glyph.</summary>
    Plate,
}

/// <summary>One seek rail for a theme to draw: the core host's binds (<see cref="SeekRailProps"/>), the accent, the ink (on-dark over
/// imagery), whether the music moves (Classic's line ripples only then), whether it is the window's edge line (a hairline at rest that
/// thickens into a seek bar while the controls show) and whether the controls show.</summary>
public readonly record struct MiniSeekRequest(SeekRailProps Rail, ColorF Accent, bool OnDark, bool Playing, bool Edge, bool Hot);

/// <summary>Which of the strip ticker's two lines is drawn: the current line or the next.</summary>
public enum MiniLyricUse : byte { TickerNow, TickerNext }

/// <summary>One mount of the players' lyrics in the mini window: in the song's colours, the type as a share of the full screen's, where the sung line
/// stands (its centre at <paramref name="Band"/> of the box) and the gutter.</summary>
public readonly record struct MiniLyricsView(PlayerColours Colours, float TypeScale, float Band, float Gutter);

/// <summary>One lyric line for a theme to draw.</summary>
public readonly record struct MiniLyricLine(string Text, bool Active, MiniLyricUse Use, MiniShape Shape, ColorF Accent, bool OnDark);

/// <summary>The theme's look for the mini player (<c>StyleKeys.MiniPlayer</c>): the numbers come from the theme's Rules, the text
/// from its roles, the distinctive parts (seek line, visualizer, lyric line) from the theme's own builders. Every theme registers one;
/// the layout of the four shapes is the Common template's.</summary>
public sealed record MiniPlayerStyle
{
    /// <summary>The window's own backdrop in light / dark (WinUI: acrylic; Zune and Classic: none, an opaque ground).</summary>
    public required WindowMaterial MaterialLight { get; init; }
    public required WindowMaterial MaterialDark { get; init; }
    /// <summary>The theme's slot for the per-theme "Colour from album art" switch, and its default (Classic on, as in the app).</summary>
    public required int ArtColourSlot { get; init; }
    public required bool ArtColourDefault { get; init; }
    /// <summary>The window's ground for an accent (translucent over a backdrop, opaque otherwise; Classic: the album wash).</summary>
    public required Func<ColorF, ColorF> Ground { get; init; }
    /// <summary>A glow of the accent from the window's top-right corner over the ground (Zune's dark card), or transparent for none.</summary>
    public required Func<ColorF, ColorF> Glow { get; init; }
    /// <summary>The same ground, opaque: under the hover overlays and fades, and the flyouts' plate.</summary>
    public required Func<ColorF, ColorF> Solid { get; init; }
    /// <summary>A soft accent plate (Classic: the heart's plate) and a stronger one (the active lyric line, the faces' glow).</summary>
    public required Func<ColorF, ColorF> Tint { get; init; }
    public required Func<ColorF, ColorF> Tint2 { get; init; }
    /// <summary>The flyouts' corner (WinUI 8, Zune 0, Classic 14).</summary>
    public required float Radius { get; init; }
    /// <summary>The art box's corner radius, and the strip thumb's.</summary>
    public required float ArtCorner { get; init; }
    public required float ThumbCorner { get; init; }
    /// <summary>A transport / save button's box (40 DIP or more) and its glyph.</summary>
    public required float ButtonBox { get; init; }
    public required float ButtonGlyph { get; init; }
    /// <summary>The play button's box and glyph, and the bigger one of the square and the tall column.</summary>
    public required float PlayBox { get; init; }
    public required float PlayBigBox { get; init; }
    public required float PlayGlyph { get; init; }
    /// <summary>A hover-only window button (options, back to Wavee): 32 DIP, like caption buttons.</summary>
    public required float ChromeBox { get; init; }
    public required float ChromeGlyph { get; init; }
    /// <summary>A button's plate corner, the play disc's, a window button's glass plate (round: half the box; square: 0) and the badge's.</summary>
    public required float ButtonCorner { get; init; }
    public required float PlayCorner { get; init; }
    public required float ChromeCorner { get; init; }
    public required float BadgeCorner { get; init; }
    /// <summary>The save heart's look.</summary>
    public required MiniHeart Heart { get; init; }
    /// <summary>Paddings and gaps per shape.</summary>
    public required float Pad { get; init; }
    public required float Gap { get; init; }
    public required float StripPadStart { get; init; }
    /// <summary>The strip thumb's side at the strip's least height (it grows with a taller strip).</summary>
    public required float StripThumb { get; init; }
    public required float StripGap { get; init; }
    /// <summary>The play-state badge's side.</summary>
    public required float Badge { get; init; }
    /// <summary>The title per shape: the theme's type. A bleeding title (Zune) is never shrunk or ellipsized: it runs past its column under a
    /// fade (<see cref="TitleFade"/> DIP) instead.</summary>
    public required Func<string, MiniShape, TextEl> Title { get; init; }
    public required bool TitleBleeds { get; init; }
    public required float TitleFade { get; init; }
    /// <summary>The artist line for an accent, on the theme's ground or on-dark over imagery (Zune and Classic: the accent; WinUI: the
    /// secondary ink).</summary>
    public required Func<string, ColorF, bool, TextEl> Artist { get; init; }
    /// <summary>The detail line and the times.</summary>
    public required Func<string, TextEl> Detail { get; init; }
    /// <summary>The artist written big across the square's cover at a window width (Zune), or null.</summary>
    public required Func<string, float, TextEl>? CoverBleed { get; init; }
    /// <summary>Classic's ground band: the square's cover stands on a band of the window's ground (a straight join, never a wave), and a
    /// tinted band closing on a slow swell stands behind the tall column's object faces.</summary>
    public required bool GroundBand { get; init; }
    /// <summary>A label (flyout rows, section heads).</summary>
    public required Func<string, TextEl> Label { get; init; }
    /// <summary>A small caption in the theme's voice (the flyouts' section heads and tile names: lowercase in Zune).</summary>
    public required Func<string, TextEl> Small { get; init; }
    /// <summary>The flyout's heading ("Mini player", "Play on").</summary>
    public required Func<string, TextEl> Heading { get; init; }
    /// <summary>The theme's seek rail and edge line.</summary>
    public required Func<MiniSeekRequest, Element> SeekRail { get; init; }
    /// <summary>The theme's visualizer over the full player's bands, in an accent.</summary>
    public required Func<MiniVisualizerFrame, ColorF, Element> Visualizer { get; init; }
    /// <summary>The strip ticker's start bar (WinUI 2, Classic 3, Zune none) and its two lines in the theme's type.</summary>
    public required float TickerBar { get; init; }
    public required Func<MiniLyricLine, Element> LyricLine { get; init; }
    /// <summary>The lyric windows' type for a shape and the window's width (DIP), as a share of the app's own lyrics view's (the view scales its
    /// rows by it). A theme whose lyric type is reading type follows the width, so a line holds four or five words at any size.</summary>
    public required Func<MiniShape, float, float> LyricScale { get; init; }
    /// <summary>The fade under the text over a filling face (its colour also deepens the foot under the hover controls).</summary>
    public required Func<ColorF> Shade { get; init; }
    /// <summary>The hover in / out timing (120 ms in, 600 ms out in the prototype).</summary>
    public required float HoverInMs { get; init; }
    /// <summary>The wide card's art-box height from which its column has room for the third line (album, or "Playing on") above the seek and
    /// transport rows: the theme's type decides (Zune's large title takes more).</summary>
    public required float WideDetailFrom { get; init; }
    public required float HoverOutDelayMs { get; init; }
}
