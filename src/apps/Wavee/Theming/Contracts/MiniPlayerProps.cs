// ── Theming/Contracts/MiniPlayerProps.cs — the mini player's contract (#197) ────────────────────────────────────────────
//
// The always-on-top mini player draws `Player.Mini` (ViewKeys.Player.cs), ONE template for every theme (Themes\Common\CommonMini*.cs), over the player
// bar's core and the full screen's: `Stage` holds the song, its colours and its pictures, `Transport` the controls both players have. What only the mini
// player has is here: the window's four shapes, its drawer, its options. A theme states its look (`MiniPlayerStyle`, beside its `StageStyle`).
//
// WHERE THINGS STAND is one record (`MiniPlace`), worked out by the core from the window's own size (`MiniPlayer.Rules`), never from the main window's
// tier. The template puts the parts there.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Input;
using FluentGpu.Pal;
using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

/// <summary>The window's four shapes. The content reads its shape from the live size (each by what it needs: <c>MiniPlayer.Rules.Live</c>) and the window
/// keeps whatever size the user gives it. Values are not persisted (the rect is).</summary>
public enum MiniShape : byte
{
    /// <summary>One low row: the cover, the names, the buttons, and the progress along the window's foot.</summary>
    Strip,
    /// <summary>Clearly landscape, the first one: the picture at the left, the names, the progress and the buttons beside it.</summary>
    Wide,
    /// <summary>The picture, with the names and the transport on its foot (everything that is none of the others).</summary>
    Square,
    /// <summary>Clearly portrait: the picture over the names, the progress and every control.</summary>
    Tall,
}

/// <summary>What the drawer shows. Persisted by value: append only.</summary>
public enum MiniDrawer : byte { None = 0, Lyrics = 1, Queue = 2 }

/// <summary>Where everything of the window stands (DIP, from the window's corner).</summary>
public readonly record struct MiniPlace
{
    public MiniShape Shape { get; init; }

    /// <summary>The player: the whole window, or what is left of it beside a drawer with room of its own.</summary>
    public Stage.Box Card { get; init; }

    /// <summary>The picture, from the card's corner; empty where a narrow strip has no room for one.</summary>
    public Stage.Box Picture { get; init; }

    /// <summary>The drawer: as much of its own room as is open now (<see cref="Split"/>), or its place over the picture.</summary>
    public Stage.Box Drawer { get; init; }

    /// <summary>The height the drawer's page is laid out at. While the window grows for it the page is uncovered, never laid out again.</summary>
    public float Page { get; init; }

    /// <summary>A strip and a wide card share the window with their drawer; the square and the tall column draw theirs over the picture.</summary>
    public bool Split { get; init; }

    /// <summary>The drawer's own room is over the card (the screen ends under it), so the card stays where it is on the screen.</summary>
    public bool Above { get; init; }
}

/// <summary>One mount of the players' lyrics in the drawer: in the song's colours, the type as a share of the full screen's, where the sung line stands (its
/// centre at <paramref name="Band"/> of the page) and the air beside the lines.</summary>
public readonly record struct MiniLyricsView(PlayerColours Colours, float TypeScale, float Band, float Gutter);

/// <summary>The mini player's props. The core builds ONE instance per window (verbs and signals are stable), so a view re-runs on the signals it reads,
/// never on a fresh record.</summary>
public sealed record MiniPlayerProps
{
    // ── the window ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The song's state as the full screen has it: its row, its colours, its pictures and their clock, for THIS window.</summary>
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>The root box takes these: the core keeps the keyboard on it and reads the player's keys there.</summary>
    public required Action<NodeHandle> OnRealized { get; init; }
    public required Action<KeyEventArgs> OnKeyDown { get; init; }
    public required Action<bool> OnFocusChanged { get; init; }

    /// <summary>Where everything stands now.</summary>
    public required IReadSignal<MiniPlace> Place { get; init; }

    /// <summary>Glide the window to a shape's own size, keeping its corner nearest the screen's.</summary>
    public required Action<MiniShape> SetShape { get; init; }

    /// <summary>Back to the full window (the mini player closes; the music never stops).</summary>
    public required Action BackToWavee { get; init; }

    /// <summary>A wheel over the player: volume, in the engine's detents (positive toward the content's end: a notch down is quieter).</summary>
    public required Action<float> WheelVolume { get; init; }

    /// <summary>Bumps on every wheel step over the player (the volume shows for a moment).</summary>
    public required IReadSignal<int> VolumeHud { get; init; }

    /// <summary>The template's choice of window material for the active theme and mode, applied by the window's owner.</summary>
    public required Action<WindowMaterial, bool> UseMaterial { get; init; }

    /// <summary>The height of the screen the window stands on (DIP), what a menu that leaves the window can use; 0 = not known.</summary>
    public required Func<float> ScreenRoom { get; init; }

    // ── the song and its controls ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The player bar's core: its facts (<c>Bar.Host.Use</c>), verbs and words.</summary>
    public required PlayerBarProps Bar { get; init; }

    /// <summary>The controls both players have: the progress line, the times, the sound, the output device. Its facts are the full screen's; the bar's know
    /// episodes too, so the mini player draws from those.</summary>
    public required StageTransportProps Transport { get; init; }

    /// <summary>The artists' line of the playing item.</summary>
    public required Func<string> ArtistText { get; init; }

    /// <summary>AI DJ: its words while it talks, "" otherwise. They take the artists' line, so nothing moves.</summary>
    public required Func<string> SpokenText { get; init; }

    /// <summary>The heart can act: something plays that can be saved (the bar's own gate also folds in its tier's slot, which is the main window's).</summary>
    public required Func<bool> CanSave { get; init; }

    /// <summary>Open the player bar's own device picker over an anchor, or close it when it is open: the bar's toggle, leaving this small window for a popup
    /// over the screen.</summary>
    public required Action<IOverlayService, Ref<NodeHandle>, Ref<OverlayHandle?>> ToggleDevicePicker { get; init; }

    // ── the drawer ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The page that is open, and the page the drawer draws (kept while it closes).</summary>
    public required IReadSignal<MiniDrawer> Drawer { get; init; }
    public required IReadSignal<MiniDrawer> Drawn { get; init; }

    /// <summary>Open a page, or close it when it is the one that is open.</summary>
    public required Action<MiniDrawer> ToggleDrawer { get; init; }

    /// <summary>The lyrics (the full screen's rows), running while they are the open page; and what plays next (the full screen's panel).</summary>
    public required Func<MiniLyricsView, Element> LyricsView { get; init; }
    public required Func<Element> QueueView { get; init; }

    // ── the picture and the options ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>The chosen picture, whether or not this song has it (<c>Stage.PictureNow</c> is the one drawn); the options pick another.</summary>
    public required IReadSignal<PlayerPicture> Picture { get; init; }
    public required Action<PlayerPicture> SetPicture { get; init; }

    /// <summary>The playing item's cover url (null for none). A tracked read.</summary>
    public required Func<string?> ArtUrl { get; init; }

    public required IReadSignal<bool> OnTop { get; init; }
    public required Action<bool> SetOnTop { get; init; }

    /// <summary>"Colour from the cover", one switch per theme for both players. A tracked read.</summary>
    public required Func<bool> CoverColour { get; init; }
    public required Action<bool> SetCoverColour { get; init; }

    /// <summary>The options are open: their tiles move, so the visualizers' clock runs.</summary>
    public required Action<bool> OptionsOpen { get; init; }
}

/// <summary>A theme's look of the mini player, where it is not the full screen's (<see cref="StageStyle"/>: the colours, the corners of buttons and menus, the
/// progress line, the rows of a list).</summary>
public sealed record MiniPlayerStyle
{
    /// <summary>The active theme's.</summary>
    public static MiniPlayerStyle Active => ThemeHost.Registry.TryGetStyle(StyleKeys.MiniPlayer, out var style)
        ? style! : throw new InvalidOperationException("The active theme registers no MiniPlayerStyle (StyleKeys.MiniPlayer)");

    // ── the card ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What the card stands on, and how much of it covers the window's own backdrop. The square's foot and a page over the picture stand on the
    /// song's darker ground (<see cref="PlayerColours.Ground"/>).</summary>
    public Func<PlayerColours, ColorF> Ground { get; init; } = static colours => colours.Lit;
    public float GroundAlpha { get; init; } = 1f;

    /// <summary>The strip's and the wide card's picture stands on the card's edges, as tall as the card; else there is air around it and it has
    /// <see cref="PictureCorner"/>.</summary>
    public bool Flush { get; init; }
    public float PictureCorner { get; init; }

    /// <summary>What a visualizer stands on.</summary>
    public Func<PlayerColours, ColorF> PictureGround { get; init; } = static colours => colours.Lit;

    /// <summary>The square's foot: its height, and how much of the ground stands between its words and the picture behind it.</summary>
    public required float Foot { get; init; }
    public float FootAlpha { get; init; } = 1f;

    /// <summary>The corner of a button's plate over the picture.</summary>
    public float PlateCorner { get; init; }

    // ── type ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The song's name in each shape; the artists' line, and whether it is written in the accent.</summary>
    public required Func<MiniShape, StageText> Title { get; init; }
    public required StageText Artist { get; init; }
    public bool ArtistAccent { get; init; }

    /// <summary>The tall column's name is a poster: it runs off the window's edge, under the heart.</summary>
    public bool TitleBleeds { get; init; }

    /// <summary>The lyrics' type (DIP).</summary>
    public required float Lyrics { get; init; }

    // ── the window ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The window's own backdrop in light and dark (WinUI: acrylic; Zune and Classic: none, an opaque ground).</summary>
    public WindowMaterial MaterialLight { get; init; } = WindowMaterial.None;
    public WindowMaterial MaterialDark { get; init; } = WindowMaterial.None;

    /// <summary>The theme's slot in the stored "Colour from the cover" choices of both players, and its default.</summary>
    public required int ArtColourSlot { get; init; }
    public required bool ArtColourDefault { get; init; }
}
