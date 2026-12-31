// ── Shell/Stage.Frame.cs ───────────────────────────────────────────────────────────────────────────────────────────
// the core half of the full-screen player's front: the facts and verbs of its controls, its title and its photo
//
// Role: CORE
// Spec: docs/guide/theming.md section 2b (the stage)
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// What the structure's views may not name (`Playback`, `Shell`, `Entities`, `Prefs`) arrives here as facts and verbs. Every read a view's render
// needs is made INSIDE the fact it calls in its own render: a signal read there subscribes that view, and nothing above it. Each record is built
// ONCE per stage context, so the props stay equal across the surface's renders and re-render nothing.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

using RepeatMode = Wavee.Spotify.Decode.RepeatMode;

namespace Wavee;

public static partial class Stage
{
    // ══ the controls ════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The controls' props for one stage context: the facts, the verbs and the bar's own seek and time pieces.</summary>
    internal static StageTransportProps TransportProps(StageCtx ctx)
    {
        // while the controls are hidden the time labels hold their last state and drive no frames; their return brings them current first
        var reveal = Shell.Reveal(() => ctx.Chrome.Value, () => ctx.Chrome.Peek());
        return new StageTransportProps
        {
            Stage = ctx,
            Facts = () => TransportFacts(ctx),
            Verbs = PlayerVerbs.Default,
            // the bar's own seek; its scrub edge holds the controls through the onScrubbing seam (§4.12 — a PlayerChromeFeed is inert without a
            // MediaPlayerElement owner). It never rests: the line stays on screen when the controls go
            SeekBar = static (onScrubbing, draw) => Shell.StageSeekBar(onScrubbing, draw),
            TimeText = (remaining, draw) => Shell.StageTimeText(remaining, reveal, draw),
            Muted = static () => Playback.Muted.Value,
            ToggleMute = static () => Playback.ToggleMute(),
            Volume = static () => Playback.HeardVolume.Value,
            SetVolume = static v => Playback.SetVolume(v),
            Device = DeviceFacts,
            DeviceItems = DeviceItems,
            OpenDevicePicker = static () => PlayerVerbs.Default.OpenDevicePicker(),
        };
    }

    /// <summary>Everything the button row draws that is playback state.</summary>
    static StageTransportFacts TransportFacts(StageCtx ctx)
    {
        var track = ctx.RowValue();
        bool playing = Playback.IsPlaying.Value;
        bool loading = Playback.PhaseSignal.Value == Playback.Phase.Loading;
        var tf = PlayerVerbs.TransportFacts();
        bool primary = Transport.PrimaryEnabled(track.IsValid, loading);
        var lib = Controls.Library;
        // An AI DJ narration clip is nothing to save: no uri, so the heart draws unpressable in its place.
        string uri = track.IsValid && !Playback.Dj.IsNarrationRow(Playback.Current.Value) ? track.Uri.Text : "";
        string title = track.IsValid ? track.Title : "";
        bool saved = lib is not null && uri.Length > 0 && lib.IsSaved(uri);
        Action? like = lib is { } seam && uri.Length > 0 ? () => seam.ToggleSaved(uri, title) : null;
        var repeat = Playback.Repeat.Value;
        return new StageTransportFacts(playing, primary, tf.CanTransport, tf.PrevEnabled, tf.NextEnabled, Playback.Shuffle.Value,
            repeat != RepeatMode.Off, repeat == RepeatMode.Track, saved, like)
        { ShuffleLock = PlayerVerbs.ShuffleLock(), RepeatLock = PlayerVerbs.RepeatLock(), Dj = PlayerVerbs.Dj() };
    }

    /// <summary>The output device button's glyph and name: the Connect device while one plays, else the output this PC plays on
    /// (the chosen one while it opens, else the Windows default), named as the picker names it.</summary>
    static StageDeviceFacts DeviceFacts()
    {
        _ = Playback.Devices.Changed.Value;
        var rows = Playback.Devices.Rows;
        int slot = Shell.DeviceRoster.RemoteSlot(Playback.OwnerSignal.Value, Playback.ActiveDeviceSlot.Value, rows);
        if (slot >= 0) return new StageDeviceFacts(Icons.Devices, rows[slot].Name ?? "");
        var local = Playback.Audio.Devices.Value;
        int inUse = Shell.DevicePicker.InUse(local, Playback.Audio.SelectedOutputId.Value, Playback.Audio.Unresponsive.Value, out _, out _);
        return inUse >= 0
            ? new StageDeviceFacts(Shell.DeviceRoster.LookGlyph(local[inUse].Look), local[inUse].Name)
            : new StageDeviceFacts(Icons.Laptop, Loc.Get(Strings.Player.DevicePicker.ThisPc)) { Word = true };
    }

    /// <summary>The device picker as a menu over the SAME answer the player bar's picker draws (Shell.DevicePickerMenuItems), built when it opens.</summary>
    static List<MenuFlyoutItem> DeviceItems() => Shell.DevicePickerMenuItems(RailWiring.ReadDevicePicker());

    /// <summary>The music video's settings (where it plays, aspect ratio, quality, speed, off), built when the menu opens: the docked video's own rows
    /// (<c>OnMedia.MoreMenu</c> over <c>Video.PlacementMenu</c>, which knows the stage shows the video).</summary>
    static readonly Func<IReadOnlyList<MenuFlyoutItem>> s_videoMenu = static () => OnMedia.MoreMenu();

    // ══ the title ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The title's props: the song's name, its artists, the "…" menu and the artist link.</summary>
    static StageTitleProps TitleProps(StageCtx ctx) => new()
    {
        Stage = ctx,
        Title = () => ShownTitle(ctx),
        Artists = () => ShownArtists(ctx),
        NowPlayingMenu = static () => NowPlayingMenu?.Invoke(),
        OpenArtist = OpenPlayingArtist,
        Marquee = static () => Prefs.Appearance.Marquee(),
    };

    /// <summary>The title shown: the playing track's, or "Nothing playing" (reads the track key).</summary>
    static string ShownTitle(StageCtx ctx)
    {
        var track = ctx.RowValue();
        string uri = track.IsValid ? track.Uri.Text : "";
        string title = track.IsValid ? track.Title : "";
        return Transport.UsesTitle(title, uri) ? title : Loc.Get(Strings.Player.NothingPlaying);
    }

    /// <summary>The artists' line under the title: every billed artist, and whether there is a page to open. Subscribed to the track key and to the
    /// tables the names land in. With nothing playing it is empty, never null.</summary>
    static StageArtistsFacts ShownArtists(StageCtx ctx)
    {
        _ = Entities.ScopeEpoch.Value;                    // FIRST: a scope switch re-points the table reads below
        var track = ctx.RowValue();
        _ = Entities.Current.Artists.Changed.Value;       // the names land after the credits
        _ = Entities.Current.Edges.TrackArtists.Changed.Value;
        string line = track.IsValid ? ArtistNames(track) : "";
        return line.Length == 0 ? new StageArtistsFacts("", false)
            : new StageArtistsFacts(line, Shell.LinkFor(track, Shell.LinkSlot.Artist).Kind != Shell.RouteKind.NotFound);
    }

    /// <summary>The billed artists, ", " joined, from the track's credits (Edges.TrackArtists — the player bar's source,
    /// Track.UI.cs MetadataLine: never the flat line first); the flat <c>ArtistLineId</c> only when no credit has a name yet.</summary>
    static string ArtistNames(Track track)
    {
        var slots = track.ArtistSlots;
        string joined = "";
        for (int i = 0; i < slots.Length; i++)
        {
            string name = new Artist(slots[i]).Name;
            if (name.Length == 0) continue;
            joined = joined.Length == 0 ? name : joined + ", " + name;
        }
        return joined.Length > 0 ? joined : track.CreditLine;
    }

    /// <summary>The playing track's artist page: leave the stage BEFORE navigating (V-U29).</summary>
    static void OpenPlayingArtist(Action<string>? begin)
    {
        var r = Playback.Current.Peek();
        if (r.Kind != EntityKind.Track) return;
        var route = Shell.LinkFor(new Track(r.Slot), Shell.LinkSlot.Artist);
        if (route.Kind == Shell.RouteKind.NotFound) return;
        StageVerbs.NavigateClosingStage(begin, route);
    }

    // ══ the players a cover can stand in ═════════════════════════════════════════════════════

    static readonly Signal<bool> s_neverUp = new(false);

    /// <summary>A record, a disc or a tape as a picture, in the middle of a square: the now-playing panel's player of that name, drawn at
    /// <paramref name="side"/>. It moves while its player is on screen; <paramref name="still"/> is its resting picture (a tile in the list of pictures).</summary>
    internal static Element DeckPicture(StageCtx ctx, PictureKind kind, float side, bool still = false)
        => Ctx.Provide(Deck.SurfaceOpen, still ? s_neverUp : ctx.Up, new BoxEl
        {
            Width = side, Height = side, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
            Children = [Deck.Face(DeckStyle(kind), side)],
        });

    /// <summary>The player of the picture's name in the one catalogue of player styles.</summary>
    public static int DeckStyle(PictureKind kind) => kind switch
    {
        PictureKind.Cd => Rail.PlayerCatalog.Cd,
        PictureKind.Cassette => Rail.PlayerCatalog.Cassette,
        PictureKind.Reel => Rail.PlayerCatalog.Reel,
        _ => Rail.PlayerCatalog.Vinyl,
    };

    // ══ the artist's photo ══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The photo's props: the next song's is decoded hidden under it in the last seconds.</summary>
    static StageHeroProps HeroProps(StageCtx ctx) => new()
    {
        Stage = ctx,
        PrefetchDue = static () => HeroRules.PrefetchDue(Playback.PositionMs.Value, Playback.DurationMs.Value),
    };
}
