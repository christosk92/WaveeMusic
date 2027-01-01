// ── Shell/Stage.Context.cs ─────────────────────────────────────────────────────────────────────────────────────────
// Stage.StageCtx: everything the open full-screen player knows, as signals; Stage.StageContext, the context its views read it from
//
// Role: CORE
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// TWO PLAYERS, ONE KIND OF BAG. The full screen and the mini player each own one: the pictures both can show (the visualizers and their clock, the
// records) read it and never ask whose it is.
//
// TWO TREES, ONE BAG. The stage is drawn in two layers of the window: its BACK (the ground and the pictures that run under everything) in the
// frame's own stage layer, its FRONT (the words, the cover, the title, the panel, the controls) in the video layer, after the one video presenter,
// so nothing of it is ever erased by the video's hole. Both read this one object, so they can never disagree about what is on screen.
//
// WHO WRITES. The stored choices are mirrored from `Prefs.Stage` once per change; what is DRAWN (`PictureNow`, `Pane`, `Layout`) is derived from
// the choices and from what the song has, by memos the surface binds on its first render: whoever reads two of them in one render reads two
// that belong together. A view writes nothing here; it calls the verbs.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;

using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class Stage
{
    /// <summary>What every view of the stage reads: ONE instance for the stage's life, holding SIGNALS, so a view re-renders on the ones it reads and
    /// never on the surface's own renders. The verbs are set once in the surface's constructor.</summary>
    public sealed partial class StageCtx
    {
        /// <param name="up">The player is on screen: what moves in it moves only then.</param>
        /// <param name="video">It opens on the playing music video.</param>
        /// <param name="mini">It is the mini player's.</param>
        internal StageCtx(IReadSignal<bool> up, bool video = false, bool mini = false) => (Up, WantVideo, IsMini) = (up, new Signal<bool>(video), mini);

        /// <summary>The player is on screen.</summary>
        public IReadSignal<bool> Up { get; }
        /// <summary>The mini player's: only the full screen is written to the stage's log lines.</summary>
        public bool IsMini { get; }

        // ── chosen (Prefs.Stage) ────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The chosen picture, and the one the word Cover returns to.</summary>
        public readonly Signal<PictureKind> Picked = new(PictureKind.Cover), CoverPicked = new(PictureKind.Cover);
        /// <summary>The chosen panel, and the one chosen beside a music video.</summary>
        public readonly Signal<PaneKind> PanelPicked = new(PaneKind.Lyrics), VideoPanelPicked = new(PaneKind.None);
        /// <summary>The chosen visualizer.</summary>
        public readonly Signal<Visualizer.Kind> Kind = new(Visualizer.Catalog.Default);
        /// <summary>The spectrum drawn with the cover or the artist's photo.</summary>
        public readonly Signal<SpectrumStyle> SpectrumPref = new(SpectrumStyle.Off);
        /// <summary>The line being sung over a visualizer that has the screen; the visualizers' calm motion and their change with the music; the
        /// photo's slow pan and zoom; the controls never go away.</summary>
        public readonly Signal<bool> LyricsOverlay = new(true), Calm = new(false), Moments = new(true), HeroMotion = new(true), KeepControls = new(false);
        /// <summary>The photo's dimming (0 to 100); the lyrics' size (<see cref="LyricsSizes"/>).</summary>
        public readonly Signal<int> HeroDim = new(HeroRules.DefaultDim), LyricsSize = new(LyricsSizes.Medium);
        public readonly FloatSignal Sensitivity = new(1f), SyncOffsetMs = new(0f);

        // ── for this opening only ───────────────────────────────────────────────────────────────────────────────────

        /// <summary>The music video is wanted as the picture: the stage opened on it, or the word Video was pressed. A song without one shows the
        /// cover meanwhile; the next one with a video brings it back.</summary>
        public readonly Signal<bool> WantVideo;
        /// <summary>The list of all pictures stands in the panel's place.</summary>
        public readonly Signal<bool> PicturesOpen = new(false);

        // ── what plays, and what it has ───────────────────────────────────────────────────────────────────────────────

        /// <summary>(slot ≪ 32) | the row's Version for the playing TRACK; 0 = nothing playing, or not a track.</summary>
        public readonly Signal<long> TrackKey = new(0L);
        /// <summary>The playing track's row from the key: <c>Value</c> subscribes the caller to the KEY (one write per slot or version change).</summary>
        public Track RowValue() { int slot = (int)(TrackKey.Value >> 32); return slot > 0 ? new Track(slot) : default; }
        /// <summary>A song plays, not an episode and not nothing (subscribes to the key).</summary>
        public bool SongPlays() => TrackKey.Value != 0L;
        /// <summary>What the player states (<c>Shell.FaceRow</c>): a song or an episode, still the last one while the next one's name is not known; and its cover
        /// ("" = none).</summary>
        public readonly Signal<EntityRef> Shown = new(default);
        public readonly Signal<string> Art = new("");
        /// <summary>Its music video is on, in this window: the stage can show it now.</summary>
        public readonly Signal<bool> VideoOffered = new(false);
        /// <summary>It has a music video, on or not: the word Video is there.</summary>
        public readonly Signal<bool> HasVideo = new(false);
        /// <summary>Songs with a video play as their video now (the placement is sticky across tracks): the Up next panel shows their stills.</summary>
        public readonly Signal<bool> VideosPlay = new(false);
        /// <summary>It has a Canvas, or the answer is still on its way.</summary>
        public readonly Signal<bool> HasCanvas = new(false);
        /// <summary>What is known of its lyrics.</summary>
        public readonly Signal<LyricState> Words = new(LyricState.Pending);
        /// <summary>What is known of its artist's photo, and whose photo it is (the artist's slot, 0 = none); the next song's, decoded ahead of its
        /// change ("" = none).</summary>
        public readonly Signal<HeroState> HeroFact = new(HeroState.Pending);
        public readonly Signal<int> HeroArtist = new(0);
        public readonly Signal<string> NextHeroUrl = new("");

        // ── drawn ───────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The picture on screen, the panel on screen, and where everything stands.</summary>
        public IReadSignal<PictureKind> PictureNow { get; private set; } = new Signal<PictureKind>(PictureKind.Cover);
        public IReadSignal<PaneKind> Pane { get; private set; } = new Signal<PaneKind>(PaneKind.None);
        public IReadSignal<Layout> Layout { get; private set; } = new Signal<Layout>(Stage.Layout.Seed(1920f, 1080f));

        /// <summary>The surface's derivations (its first render, before any view reads them).</summary>
        internal void Bind(IReadSignal<PictureKind> picture, IReadSignal<PaneKind> pane, IReadSignal<Layout> layout) => (PictureNow, Pane, Layout) = (picture, pane, layout);

        /// <summary>The controls are on screen (the idle machine's output). The progress line stays when they go.</summary>
        public readonly Signal<bool> Chrome = new(true);
        /// <summary>The line being sung stands over the visualizer.</summary>
        public readonly Signal<bool> CaptionOn = new(false);

        // ── the colours ─────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The song's colours: one set for everything of the stage (<see cref="PlayerPalette"/>).</summary>
        public readonly Signal<PlayerColours> Colours = new(default);
        /// <summary>The set's accent as the controls take it.</summary>
        public readonly Signal<AccentSet> Accent = new(default);
        /// <summary>The visualizers' palette for the song: what the clock fades to.</summary>
        public readonly Signal<Visualizer.Palette> BasePalette = new(default);
        /// <summary>The LIVE palette a visualizer builds with: the base, rotated by the moments; the clock republishes it when a fade LANDS (a face
        /// re-renders once per change, never per tick: solid fills bind the slab instead).</summary>
        public readonly Signal<Visualizer.Palette> Palette = new(default);
        public readonly Visualizer.Slab Slab = new();
        /// <summary>The still tiles' slab: they bind it, nothing ticks it (the clock recolours it on a landing).</summary>
        public readonly Visualizer.Slab PosterSlab = Visualizer.Slab.CreatePoster();
        /// <summary>The palette has its first value (<see cref="Stage.PublishColours"/>).</summary>
        internal bool PaletteSeeded;

        // ── the end card (Playback.EndHold.cs): a music video ended and the next track waits for the countdown ──────

        /// <summary>The card is up, the whole seconds left (5..1, ticking once a second) and the frame-clock stamp the countdown started at
        /// (<see cref="EndRemainingMs"/> reads what is left now, for a progress line that starts where the countdown stands).</summary>
        public readonly Signal<bool> EndCard = new(false);
        public readonly Signal<int> EndSeconds = new(0);
        public readonly Signal<long> EndAtMs = new(0L);
        /// <summary>What is left of the countdown now, in ms (0 when none); peeked, for the card's render.</summary>
        public Func<int> EndRemainingMs = static () => 0;
        /// <summary>The countdown's whole length in ms (the card's progress line spans it).</summary>
        public int EndTotalMs => Playback.EndHoldMs;
        /// <summary>The card's "Play now" (the next track now) and "Cancel" (no advance: playback rests at the video's end).</summary>
        public Action EndPlayNow = static () => { }, EndCancel = static () => { };

        // ── the verbs ───────────────────────────────────────────────────────────────────────────────────────────────

        public Action<PictureKind> SetPicture = static _ => { };
        public Action<PictureGroup> SetGroup = static _ => { };
        public Action<PaneKind> TogglePanel = static _ => { };
        public Action TogglePictures = static () => { }, Exit = static () => { }, Activity = static () => { };
        /// <summary>Leave for the mini player.</summary>
        public Action OpenMini = static () => { };
        /// <summary>The video's "Switch to audio": it goes off (the placement menu's "Turn off video", one verb) and the cover takes its place.</summary>
        public Action SwitchToAudio = static () => { };
        /// <summary>The lyrics' second line (none, translation, romanization): the cycle, whether the song has one and whether one shows (both read
        /// signals); and back to the line being sung after scrolling away.</summary>
        public Action ToggleSecondLine = static () => { }, ResyncLyrics = static () => { };
        public Func<bool> HasSecondLine = static () => false, SecondLineOn = static () => false;
        /// <summary>The idle machine's holds: the pointer over a control, a menu, tip or flyout open (counted), a scrub.</summary>
        public Action<bool> OverControls = static _ => { }, MenuOpen = static _ => { }, Scrubbing = static _ => { };
        /// <summary>The keys go to the stage's root again: a part that goes had the focus.</summary>
        public Action FocusRoot = static () => { };
        /// <summary>The All pictures button's node: what the first-time tip points at.</summary>
        public readonly Signal<NodeHandle> PicturesButton = new(default);
    }

    public static readonly Context<StageCtx?> StageContext = new(null);
}
