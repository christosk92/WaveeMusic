// ── Shell/Shell.PlayerBar.UI.cs ────────────────────────────────────────────────────────────────────────────────────
// the player bar's CORE pieces: the now-playing reads the face is drawn from, what the credits line states, the core hosts of the
// shared seek rail (with its chapter decoration) and the time labels, the device picker's menu and rows, and the overflow's rows.
// The bar's PICTURE (the row, the clusters, the buttons, the slots, the "⋯" and volume faces, the remote-device line, the speed
// controls, the credits line) is the structure's since T6a: `Themes\Classic\Structure\Views\Player\ClassicPlayerBar*.cs`. The hooks
// and decisions that feed it are `Shell.PlayerBarHost` (`Shell.PlayerBar.Host.cs`, [CoreHost]). The seek rail's, the chapter ticks',
// the readout's and the time labels' pictures are the structure's too (leftovers P3: `Player.SeekRail`, `Player.SeekChapters`,
// `Player.ChapterTip`, `Player.SeekReadout`, `Player.TimeLabel`, drawn by `ClassicTransport.cs`); their hosts here are [CoreHost].
//
// Role: CORE (the hosts and facts the bar, the stage and the on-media strip share)
// Owner: I (stage B, I2)
// Wave: 4
// Budget: 2000 lines
// Spec: ch 20 §0-§6, §9 (1,900-2,100); the pure rules it renders from are `Shell.cs` §7 and `Shell.PlayerBar.cs`
//
// THE COST MODEL, ported as one design (ch 20 §9 "Traps"): the BAR is rich (marquees, links, menus, drag, drop) but
// re-renders only on LOW-frequency facts; everything HOT is either a compositor bind (the seek fill + thumb, the volume
// rail) or an isolated bound text channel (the two time labels); and the dock root is a LAYOUT FIREWALL
// (`IsolateLayout`), so a title change never re-solves the window.
//
// THE CLOCK. The playhead is extrapolated from the model's TIMESTAMPED sample — `State.Position(now)`, i.e.
// `PosMs + (now − PosQpc)` on `Playback.FrameNowMs`, the same frame clock the sample was stamped with — never from an
// `Environment.TickCount64` anchor of its own (0.2.9's `_tickWallMs`, deleted). The pixel-due interval that repaints it
// is armed only while the playhead ADVANCES (`SeekRail.Advances`); a paused, loading or refilling bar wakes no frames.
//
// PROPS FREEZE AT MOUNT — the places this surface meets it: the tier arrives as a SIGNAL; the marquee's text and ink arrive as
// `Prop.Of` thunks that read everything they depend on; `BarSeekRail`'s enablement is derived in its render; the volume button is
// remounted by a Key that encodes its form and the "⋯" by a Key over its command set (both in the structure's view; the "⋯"
// rows are built at OPEN time from live reads through `OverflowItem`, so checked states can never be stale).

using System.Collections.Generic;
using System.Threading.Tasks;

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Controls.Media;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;

using Wavee.Theming.Contracts;

using RepeatMode = Wavee.Spotify.Decode.RepeatMode;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class Shell
{
    // ══ 0. THE SHARED SURFACES ═══════════════════════════════════════════════════════════════════════════════════════

    // THE MOUNT POINT is the view key `Player.Bar` (`ShellFrameProps.PlayerBar`): the frame places it, the structure's template
    // draws it and `PlayerBarHost` (below) is the core half the template runs first. Until T6a this was `Shell.PlayerBarDock()`.

    // THE SHARED VERBS (play/pause, shuffle, repeat, retry, like, play-next drop…) and the transport fact set live in
    // `Playback/PlayerVerbs.cs` (`PlayerVerbs.Default`, `PlayerVerbs.TransportFacts`): one play button's worth of behaviour
    // in the app, called by the bar, the stage, the on-media transport, the palette and the queue pills.

    /// <summary>The transport's seek rail's core host as a reusable surface (it mounts <see cref="ViewKeys.SeekRail"/>). <paramref name="feed"/> is the on-media transport's <c>PlayerChromeFeed</c> (null for the player-bar
    /// instance, which has no idle machine to report to): a scrub is chrome activity, so the rail that drives it must be
    /// able to say so. It is STRUCTURAL: fixed at mount.
    /// <paramref name="reveal"/> (also structural) is the on-media transport's chrome-visible signal: while it reads
    /// <c>false</c> the strip is only faded out, not unmounted, so the rail parks its pixel stepper and its report
    /// effect instead of moving a transform nobody can see (each tick is a recorded and presented main-window frame);
    /// the reveal re-syncs the fraction before the fade-in. Null = always live (the bar).</summary>
    public static Element SeekBar(PlayerChromeFeed? feed = null, IReadSignal<bool>? reveal = null)
        => Embed.Comp(() => new BarSeekRail(feed, reveal: reveal));

    /// <summary>The full-screen player's seek rail: the bar's whole host (the chapters, a video's picture under the pointer, a song's sung line) drawn by
    /// the player's own <paramref name="draw"/>. A <c>PlayerChromeFeed</c> is inert without a <c>MediaPlayerElement</c> owner and the stage has none,
    /// so it reports a scrub through <paramref name="onScrubbing"/> instead (<c>true</c> on press, <c>false</c> on commit or cancel): its own idle
    /// machine's <c>SetScrubbing</c>, fixed at mount. Always live: the line stays on screen when the controls go.</summary>
    public static Element StageSeekBar(Action<bool> onScrubbing, Func<SeekRailProps, Element> draw)
        => Embed.Comp(new SeekRailDraw(draw), () => new StageSeekRail(onScrubbing));

    /// <summary>The full-screen player's rail under its own type name, so the render census tells it from the bar's and the strips' (the census names
    /// a component by its type).</summary>
    sealed class StageSeekRail(Action<bool> onScrubbing) : BarSeekRail(onScrubbing: onScrubbing, drawn: true);

    /// <summary>A progress hairline (TC2): the same rail host, drawn as a line with no thumb and no hit test (a Home tile's progress).</summary>
    public static Element ProgressLine() => Embed.Comp(static () => new BarSeekRail(hairline: true, reveal: PageShown));

    /// <summary>The mini player bar's progress hairline: the line that seeks (<see cref="SeekRailProps.Scrubs"/>): hover thickens it, a press or a
    /// drag on its band scrubs, as the full bar's rail does.</summary>
    public static Element ProgressScrub() => Embed.Comp(static () => new BarSeekRail(hairline: true, reveal: PageShown, scrubs: true));

    // ── THE PAGE UNDER THE STAGE ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The main window's page is on screen: no full-screen stage covers it (<see cref="Ui.ImmersiveLyrics"/> is down). A reveal signal
    /// like the on-media strip's chrome-visible one (<see cref="SeekBar"/>, <see cref="TimeText"/>): what the page shows under the stage holds
    /// its last state and does no work while the stage covers it (no seek-rail pixel steps, no 1 Hz time text, no Next up re-render, no lyrics
    /// peek tick), and the stage's close brings it current on its first frame, before the stage's exit shows it (no catch-up).</summary>
    public static readonly IReadSignal<bool> PageShown = new NotSignal(Ui.ImmersiveLyrics);

    /// <summary><paramref name="reveal"/> and <see cref="PageShown"/> both (a strip's own reveal on a page the stage can cover).</summary>
    public static IReadSignal<bool> PageShownAnd(IReadSignal<bool>? reveal) => reveal is null ? PageShown : new AndSignal(reveal, PageShown);

    /// <summary>A reveal computed by <paramref name="value"/> (its reads subscribe the reader) and peeked by <paramref name="peek"/>.</summary>
    public static IReadSignal<bool> Reveal(Func<bool> value, Func<bool> peek) => new FuncSignal(value, peek);

    sealed class FuncSignal(Func<bool> value, Func<bool> peek) : IReadSignal<bool>
    {
        public bool Value => value();
        public bool Peek() => peek();
    }

    /// <summary>A signal's negation, read through it (the read subscribes to the source).</summary>
    sealed class NotSignal(IReadSignal<bool> source) : IReadSignal<bool>
    {
        public bool Value => !source.Value;
        public bool Peek() => !source.Peek();
    }

    /// <summary>Two signals both true, read through them (both reads subscribe, in order, every time).</summary>
    sealed class AndSignal(IReadSignal<bool> a, IReadSignal<bool> b) : IReadSignal<bool>
    {
        public bool Value { get { bool x = a.Value; bool y = b.Value; return x && y; } }
        public bool Peek() => a.Peek() && b.Peek();
    }

    /// <summary>The same rail host drawn by its caller instead of the theme's `Player.SeekRail` (the mini player draws its own rail and edge
    /// line, #197). The drawing is RE-PUSHED (the caller's ink, accent and hover change it); the scrub machinery is the bar's.</summary>
    public static Element SeekBarDrawn(Func<SeekRailProps, Element> draw)
        => Embed.Comp(new SeekRailDraw(draw), static () => new BarSeekRail(drawn: true));

    /// <summary>The caller's drawing of a <see cref="SeekBarDrawn"/> rail.</summary>
    sealed record SeekRailDraw(Func<SeekRailProps, Element> Draw);

    /// <summary>A transport time label's core host (it mounts <see cref="ViewKeys.TimeLabel"/>). <paramref name="remaining"/> picks the right slot (−remaining ⇄ duration, or
    /// the live mark while live); <paramref name="ink"/> is the stage's theme-invariant on-media override (null = the
    /// bar's own caption ink). Both are STRUCTURAL and fixed for the label's life. <paramref name="reveal"/> is the
    /// <see cref="SeekBar"/> signal of the same name: a concealed label holds its last text and stops following the
    /// position, and the reveal brings it current. <paramref name="alone"/>: the elapsed label with no "/ total" beside it
    /// (<see cref="TimeLabelProps.Alone"/>).</summary>
    public static Element TimeText(bool remaining, ColorF? ink = null, IReadSignal<bool>? reveal = null, bool alone = false,
                                   TimeDoor door = TimeDoor.None, bool includeMix = true)
        => Embed.Comp(() => new BarTimeText(remaining, ink, reveal, alone, door, includeMix));

    /// <summary>The same label drawn by its caller instead of the theme's <see cref="ViewKeys.TimeLabel"/> (the full-screen player sets it in the
    /// stage's own type and ink). <paramref name="draw"/> is fixed for the label's life; <paramref name="includeMix"/>: the remaining time may say what a mixed playlist goes into.</summary>
    internal static Element StageTimeText(bool remaining, IReadSignal<bool> reveal, Func<TimeLabelProps, Element> draw, bool includeMix = true)
        => Embed.Comp(() => new BarTimeText(remaining, null, reveal, includeMix: includeMix, draw: draw));

    /// <summary>Which remaining-time label takes the Settings "Also in: Player bar" door: the bar's, else (none mounted) the now-playing panel's.</summary>
    public enum TimeDoor : byte { None, Bar, Panel }

    /// <summary>Asks the player bar's remaining-time label to take keyboard focus (the Settings "Also in: Player bar" door, design 5.4: the bar is
    /// always on screen, so the door shows where the dial lives by moving focus onto its control).</summary>
    public static readonly Signal<int> PlayerBarFocusRequest = new(0);

    // ── the now-playing reads (every one peeks or reads the model LIVE — never a render-time capture) ────────────────

    /// <summary>(kind, slot, row version): the ONE subscription the bar takes on the catalog. The memo's equality
    /// cut-off means a 300-row playlist landing elsewhere in the scope re-renders nothing here.</summary>
    static (EntityKind Kind, int Slot, uint Version) BarRowStamp()
    {
        var r = Playback.Current.Value;
        if (r.IsNone) return (EntityKind.Unknown, 0, 0u);
        var table = Entities.TableFor(r.Kind);
        if (table is null) return (r.Kind, r.Slot, 0u);
        _ = Entities.ScopeEpoch.Value;   // FIRST (G-179): a scope switch re-points the table read below
        _ = table.Changed.Value;
        return (r.Kind, r.Slot, (uint)r.Slot < (uint)table.Count ? table.Version[r.Slot] : 0u);
    }

    /// <summary>WHICH identity the now-playing face shows, and the arm that chose it. Every part of the face reads
    /// THIS — the render for the art, the heart and the routes, the bound title channel, the artists line — so the
    /// six things that used to change at once on a skip now change together or not at all. The hold itself is the core
    /// model <see cref="NowPlayingFace"/>; this is its reactive read.
    ///
    /// <para>Reactive: it reads <c>Playback.Current</c>, the row's own table (through <see cref="NowPlayingFace.TitleOf"/>)
    /// and <see cref="NowPlayingFace.Wake"/>, so a caller inside a bound channel re-runs when the face flips arm.</para></summary>
    static (FaceArm Arm, EntityRef Ref) BarFaceNow()
    {
        var current = Playback.Current.Value;
        var face = NowPlayingFace.Shared;
        _ = face.Wake.Value;                        // the hold deadline (nothing else wakes a reader for it)
        return face.Resolve(BarStateNow(), current, NowPlayingFace.TitleKnown, Playback.FrameNowMs());
    }

    /// <summary>What the bar's render reads of the face, as one value (<see cref="BarFaceFacts"/>).</summary>
    readonly record struct BarFace(FaceArm Arm, EntityRef Ref, bool TitleKnown, bool TitleNav, bool ArtNav, string? ArtUrl);

    static readonly Func<BarFace> s_barFace = BarFaceFacts;

    /// <summary>The face facts the bar's render reads (the arm and row, whether the deck row's title landed, the two routes, the art), read
    /// through ONE memo in the render (<c>UseComputed</c>): resolving them reads the whole track and episode tables, so the memo re-runs on every
    /// catalog write and the render only when one of these values moved.</summary>
    static BarFace BarFaceFacts()
    {
        _ = Playback.ContextUri.Value;   // the art route falls back to the context (peeked inside), so its change re-runs this
        var (arm, r) = BarFaceNow();
        return new BarFace(arm, r, NowPlayingFace.TitleKnown(Playback.Current.Value), !BarTitleRoute().IsNone, !BarArtRoute().IsNone, BarArtUrl(r));
    }

    static PlayerState BarStateNow()
        => PlayerBarRules.StateOf(!Playback.CurrentId.Value.IsEmpty, Playback.Error.Value, Playback.PhaseSignal.Value,
            Playback.Recovery.Value);

    /// <summary>The title line's text, read LIVE inside a bound channel (the marquee host freezes its ctor args).</summary>
    static string BarTitleText()
    {
        var (arm, r) = BarFaceNow();
        string title = Modules.RadioSongFor(NowPlayingFace.UriOf(r))?.Title ?? NowPlayingFace.TitleOf(r);
        // A HELD face states the outgoing title verbatim — never "Loading…", which is the placeholder's word and
        // was the loudest of the six things a 150 ms skip used to change.
        if (arm == FaceArm.Hold) return title;
        return PlayerBarRules.TextOf(BarStateNow(), title.Length > 0) switch
        {
            NowPlayingText.Title => title,
            NowPlayingText.NothingPlaying => Loc.Get(Strings.Player.NothingPlaying),
            NowPlayingText.Reconnecting => Loc.Get(Strings.Player.Reconnecting),
            // G-212: the reason on the model, not one fixed sentence for every fault — and for an Unavailable fault on a row the
            // catalog ruled with a NAMED reason, that reason ("This song isn’t available in your country"), the row's own words.
            NowPlayingText.CannotPlay => Loc.Get(PlayerBarRules.FaultTitleKey(Playback.Error.Value, NamedWithheld(r))),
            _ => Loc.Get(Strings.Player.Loading),
        };
    }

    /// <summary>The deck row's named catalog verdict (region-locked, Premium only), or <see cref="Track.UnavailableWhy.None"/>.</summary>
    static Track.UnavailableWhy NamedWithheld(EntityRef r)
        => r.Kind == EntityKind.Track && new Track(r.Slot) is { IsValid: true } t ? t.UnplayableReason() : Track.UnavailableWhy.None;

    static string? BarArtUrl(EntityRef r)
    {
        if (r.IsNone) return null;
        if (Modules.RadioSongFor(NowPlayingFace.UriOf(r)) is { } song) return song.ArtworkUrl;
        return r.Kind switch
        {
            EntityKind.Track when new Track(r.Slot) is { IsValid: true } t && t.Knows(TrackFields.Image) => Controls.ArtUrl(t.ImageId) ?? WantLocalCover(t),
            EntityKind.Episode when new Episode(r.Slot) is { IsValid: true } e && e.Knows(EpisodeFields.Image) => Controls.ArtUrl(e.ImageId),
            _ => null,
        };
    }

    /// <summary>The bar shows a local file with no cover: ask for it (<see cref="LocalArt.Want"/>); null meanwhile, so the slot draws the no-art tile.</summary>
    static string? WantLocalCover(Track t)
    {
        LocalArt.Want(t);
        return null;
    }

    /// <summary>Title → the album (a track) or the show (an episode). Resolved at INVOKE time, against the row the
    /// face is SHOWING: a click on a held title goes where the held title says, not where the row still loading
    /// behind it would.</summary>
    static Route BarTitleRoute()
    {
        var r = BarFaceNow().Ref;
        if (r.IsNone) return Route.None;
        if (r.Kind == EntityKind.Episode)
        {
            var e = new Episode(r.Slot);
            return e.IsValid && e.Show.IsValid ? For(e.Show.Uri, e.Show.Title) : Route.None;
        }
        var t = new Track(r.Slot);
        if (!t.IsValid) return Route.None;
        return Modules.RadioSongFor(t.Uri.Text) is { } song ? BarRadioAlbumRoute(song) : LinkFor(t, LinkSlot.Title);
    }

    /// <summary>Art → the playback CONTEXT (a playlist, Liked Songs, an album) — not derivable from the track, so the
    /// module slot answers first and the context uri is the fallback.</summary>
    static Route BarArtRoute()
    {
        var (arm, r) = BarFaceNow();
        var t = r.Kind == EntityKind.Track ? new Track(r.Slot) : default;
        if (t.IsValid && Modules.RadioSongFor(t.Uri.Text) is { } song) return BarRadioAlbumRoute(song);
        if (t.IsValid && LinkFor(t, LinkSlot.Art) is { IsNone: false } module) return module;
        // Held: the context the held row was RESOLVED under, not the one being loaded into.
        var context = arm == FaceArm.Hold ? NowPlayingFace.Shared.HeldContext : Playback.ContextUri.Peek();
        return context.IsEmpty ? Route.None : For(new EntityUri(context));
    }

    static Route BarRadioAlbumRoute(Modules.RadioSongFace song)
        => song.MatchedTrack is { IsValid: true } track ? LinkFor(track, LinkSlot.Title) : Route.None;

    static object? BarDragPayload()
    {
        var t = NowPlayingFace.TrackPeek();
        if (!t.IsValid) return null;
        if (Modules.IsRadioPlayable(t.Uri.Text))
        {
            t = Modules.RadioSongFor(t.Uri.Text)?.MatchedTrack ?? default;
            if (!t.IsValid) return null;
        }
        string uri = t.Uri.Text;
        return new DragPayload(DragKind.Track, uri, uri, t.Title, new EntityRef(EntityKind.Track, t.Slot),
            Tracks: [t], ArtUrl: Controls.ArtUrl(t.ImageId));
    }

    // ── the same face on the full screen and the mini player ──────────────────────────────────

    /// <summary>The song or episode every player states; still the last one while the next one's name is not known (<see cref="BarFaceNow"/>).</summary>
    internal static EntityRef FaceRow() => BarFaceNow().Ref;

    /// <summary>Its name, or the word for why there is none.</summary>
    internal static string FaceTitle() => BarTitleText();

    /// <summary>Its cover ("" = none): a radio's song has the song's.</summary>
    internal static string FaceArt() => BarArtUrl(BarFaceNow().Ref) ?? "";

    /// <summary>Who is under its name: a song's artists, an episode's show.</summary>
    internal static PlayerCredits FaceCredits() => BarCredits();

    /// <summary>The page behind that line: the first artist's, the show's.</summary>
    internal static Route FaceCreditRoute()
    {
        var r = BarFaceNow().Ref;
        if (r.Kind == EntityKind.Episode)
            return new Episode(r.Slot) is { IsValid: true, Show: { IsValid: true } show } ? For(show.Uri, show.Title) : Route.None;
        return r.Kind == EntityKind.Track && new Track(r.Slot) is { IsValid: true } t ? LinkFor(t, LinkSlot.Artist) : Route.None;
    }

    /// <summary>What a player's heart says: there is something to save (a song, an episode, a radio's song that is in the catalogue; not what the DJ says), it is
    /// saved, and it is an episode (a plus and a tick).</summary>
    internal static (bool Can, bool Saved, bool Episode) FaceSaving()
    {
        var r = BarFaceNow().Ref;
        if (r.Kind == EntityKind.Episode)
        {
            var e = new Episode(r.Slot);
            return (e.IsValid && Spotify.Podcasts.SavedReady && !Spotify.Podcasts.SavedBusy, Spotify.Podcasts.IsSaved(e), true);
        }
        string? uri = NowPlayingFace.UriOf(r);
        if (Modules.IsRadioPlayable(uri)) uri = Modules.RadioSongFor(uri)?.MatchedTrack is { IsValid: true } matched ? matched.Uri.Text : null;
        if (uri is not { Length: > 0 } || Playback.Dj.IsNarrationRow(r) || Controls.Library is not { } library) return default;
        return (true, library.IsSaved(uri), false);
    }

    // ══ 3. THE CREDITS LINE ══════════════════════════════════════════════════════════════════════════════════════════

    // The line's PICTURE (the links, their separators, the "+N" chip and where its menu opens) is the structure's (`ClassicPlayerBar.Credits.cs`,
    // under `Player.Bar`); what it STATES is decided here, from the FACE's row: per-name links (a track's credits) or ONE link (an episode's show).

    /// <summary>What the credits line states. A PARTIAL credit list states nothing: the line waits for the whole group, and a playable with
    /// no credits is the empty row. Reads the face (so a caller's render subscribes it), the row and the credited artists.</summary>
    static PlayerCredits BarCredits()
    {
        // The FACE's row: a held face keeps its credits, so the line never empties on a skip.
        var r = BarFaceNow().Ref;
        if (r.IsNone) return PlayerCredits.None;

        if (r.Kind == EntityKind.Episode)
        {
            var e = new Episode(r.Slot);
            if (!e.IsValid || !e.Show.IsValid) return PlayerCredits.None;
            return new PlayerCredits { Show = CreditLink(e.Show.Title, For(e.Show.Uri, e.Show.Title), "show:" + e.Show.Slot) };
        }

        var t = new Track(r.Slot);
        if (!t.IsValid) return PlayerCredits.None;
        if (Modules.IsRadioPlayable(t.Uri.Text))
        {
            if (Modules.RadioSongFor(t.Uri.Text) is not { } song) return PlayerCredits.None;
            if (song.MatchedTrack is { IsValid: true } matched && BarTrackCredits(matched) is { Artists.Length: > 0 } credits)
                return credits;
            string text = song.StationName;
            if (song.Artist is { Length: > 0 } artist)
                text = string.IsNullOrEmpty(text) || artist.Equals(text, StringComparison.OrdinalIgnoreCase)
                    ? artist : artist + " · " + text;
            if (text.Length == 0) return PlayerCredits.None;
            return new PlayerCredits { Show = CreditLink(text, Route.None, "radio:" + r.Slot) };
        }
        // An AI DJ narration credits the DJ's NAME (its `narration.<slot>.artist`, the row's credit line): one inert entry, no artist row.
        if (Playback.Dj.IsNarrationRow(r))
            return t.CreditLine is { Length: > 0 } dj ? new PlayerCredits { Artists = [CreditLink(dj, Route.None, "dj:" + r.Slot)] } : PlayerCredits.None;
        // A local row credits a NAME (its tag, its uri's, else "Unknown artist"): one inert entry, no artist page behind it. It has no
        // artist edge to wait for, so it is answered before the partial-list gate.
        if (t.IsLocalRow && t.ArtistSlots.Length == 0)
            return new PlayerCredits { Artists = [CreditLink(t.LocalCredit, Route.None, "local:" + r.Slot)] };
        return BarTrackCredits(t);
    }

    static PlayerCredits BarTrackCredits(Track track)
    {
        if (!track.Knows(TrackFields.Artists) || track.ArtistSlots.Length == 0) return PlayerCredits.None;
        var slots = track.ArtistSlots.ToArray();

        var links = new PlayerCreditLink[slots.Length];
        for (int i = 0; i < slots.Length; i++)
        {
            var a = new Artist(slots[i]);
            string name = a.Name;
            // A name with no route is INERT (a null verb), not styled-and-dead.
            links[i] = CreditLink(name, a.Uri.IsValid ? For(a.Uri, name) : Route.None, "artist:" + slots[i]);
        }
        return new PlayerCredits
        {
            Artists = links,
            OverflowKey = "npmore:" + slots[0] + ":" + slots.Length,
            OverflowRows = () => CreditOverflowRows(slots),
        };
    }

    static PlayerCreditLink CreditLink(string text, Route route, string key)
        => new(text, route.IsNone ? null : () => PlayerVerbs.Default.Navigate(route), key);

    /// <summary>The "+N" chip's menu: EVERY credited artist, resolved when the menu OPENS (the chip is keyed by its artist set, so the
    /// frozen slots are the right ones).</summary>
    static IReadOnlyList<MenuFlyoutItem> CreditOverflowRows(int[] slots)
    {
        var items = new MenuFlyoutItem[slots.Length];
        for (int i = 0; i < slots.Length; i++)
        {
            var a = new Artist(slots[i]);
            var route = a.Uri.IsValid ? For(a.Uri, a.Name) : Route.None;
            items[i] = new MenuFlyoutItem(a.Name, default, !route.IsNone, () => PlayerVerbs.Default.Navigate(route));
        }
        return items;
    }

    /// <summary>The track row's version folded with its credited artists' versions — the line re-renders only when THESE
    /// rows change.</summary>
    static long BarCreditsStamp()
    {
        var r = BarFaceNow().Ref;
        if (r.IsNone) return 0L;
        if (r.Kind == EntityKind.Episode)
        {
            _ = Entities.ScopeEpoch.Value;   // FIRST (G-179): a scope switch re-points the table read below
            _ = Entities.Current.Episodes.Changed.Value;
            _ = Entities.Current.Shows.Changed.Value;
            var e = new Episode(r.Slot);
            return e.IsValid ? ((long)r.Slot << 32) ^ e.Version ^ (e.Show.IsValid ? (long)e.Show.Version << 16 : 0L) : 0L;
        }
        _ = Entities.ScopeEpoch.Value;   // FIRST (G-179): a scope switch re-points the table read below
        _ = Entities.Current.Tracks.Changed.Value;
        _ = Entities.Current.Artists.Changed.Value;
        var t = new Track(r.Slot);
        if (!t.IsValid) return 0L;
        long h = ((long)r.Slot << 32) ^ t.Version;
        if (Modules.RadioSongFor(t.Uri.Text) is { } song)
        {
            h = h * 31 + HashCode.Combine(song.Artist, song.StationName);
            if (song.MatchedTrack is not { IsValid: true } matched) return h;
            t = matched;
            h = h * 31 + t.Slot + t.Version;
        }
        var slots = t.ArtistSlots;
        for (int i = 0; i < slots.Length; i++) h = h * 31 + new Artist(slots[i]).Version + slots[i];
        return h;
    }

    // ══ 4. THE "⋯" ROWS ═══════════════════════════════════════════════════════════════════════════════════════════════

    // The overflow's FACE (the button, the menu's placement) is the structure's; WHICH rows it carries is core
    // (`PlayerBarRules.Overflow`) and what a row says and does is built here, from live peeks at open time.

    /// <summary>One overflow row, from LIVE peeks at open time.</summary>
    static MenuFlyoutItem OverflowItem(OverflowCommand command, Action<string>? begin)
    {
        var facts = PlayerVerbs.TransportFacts(track: false);
        bool railOpen = Ui.RailOpen.Peek();
        var mode = Ui.Mode.Peek();
        switch (command)
        {
            case OverflowCommand.Previous:
                return new MenuFlyoutItem(Loc.Get(Strings.Player.Previous), Icons.Previous, facts.PrevEnabled, static () => PlayerVerbs.Default.Previous());
            case OverflowCommand.Next:
                return new MenuFlyoutItem(Loc.Get(Strings.Player.Next), Icons.Next, facts.NextEnabled, static () => PlayerVerbs.Default.Next());
            case OverflowCommand.Shuffle:
                return MenuFlyoutItem.Toggle(Loc.Get(Strings.Player.Shuffle), Playback.Shuffle.Peek(), static () => PlayerVerbs.Default.ToggleShuffle(),
                    Icons.Shuffle, facts.CanTransport && PlayerVerbs.ShuffleLock(track: false) is null);
            case OverflowCommand.Repeat:
            {
                var repeat = Playback.Repeat.Peek();
                return MenuFlyoutItem.Toggle(Loc.Get(Strings.Player.Repeat), repeat != RepeatMode.Off, static () => PlayerVerbs.Default.CycleRepeat(),
                    PlayerBarRules.RepeatGlyph(repeat), facts.CanTransport && PlayerVerbs.RepeatLock(track: false) is null);
            }
            case OverflowCommand.Lyrics:
                return MenuFlyoutItem.Toggle(Loc.Get(Playback.CurrentId.Peek().Kind == EntityKind.Episode ? "podcast.reader.transcript" : Strings.Player.Lyrics), railOpen && mode == RailMode.Lyrics,
                    static () => PlayerVerbs.Default.OpenPanel(RailMode.Lyrics), new IconRef { Glyph = WaveeIcons.Lyrics, Font = WaveeIcons.Font });
            case OverflowCommand.Queue:
                return new MenuFlyoutItem(Loc.Get(Strings.Player.Queue), SegoeGlyphs.Queue, true, static () => PlayerVerbs.Default.OpenPanel(RailMode.Queue));
            case OverflowCommand.NowPlaying:
                return new MenuFlyoutItem(Loc.Get(Strings.Player.NowPlaying), new IconRef { Glyph = WaveeIcons.NowPlaying, Font = WaveeIcons.Font }, true, static () => PlayerVerbs.Default.OpenPanel(RailMode.NowPlaying));
            case OverflowCommand.FullScreen:
                // The stage's door at the tiers without the Expand slot (PlayerBarRules.Overflow).
                return new MenuFlyoutItem(Loc.Get(Strings.Player.Fullscreen), Icons.FullScreen, true, () => PlayerVerbs.Default.OpenStage(begin, "bar-overflow"));
            case OverflowCommand.Mini:
                // The mini player's door at the tiers without the row's button (PlayerBarRules.Overflow, #197).
                return new MenuFlyoutItem(Loc.Get(Strings.Mini.Title), SegoeGlyphs.MiniPlayer, true, static () => MiniPlayer.Toggle("bar-overflow"));
            case OverflowCommand.Video:
            {
                bool live = Video.PlacementCore.IsActive(Video.State.Surface.Peek());
                // A cascading sub-menu over the SAME placement ladder the inline chevron opens.
                return MenuFlyoutItem.SubMenu(Loc.Get(live ? Strings.Player.SwitchToAudio : Strings.Player.SwitchToVideo),
                    Video.PlacementMenu(includeFullscreen: true), Icons.Movie);
            }
            default:
            {
                bool muted = Playback.Muted.Peek();
                // Locked, and saying why, while the owner keeps its volume (remote-play plan 2.2); built at open time, so one read is enough.
                bool settable = Theming.VolumeSlider.Settable;
                return new MenuFlyoutItem(Theming.VolumeSlider.MuteTip(muted),
                    muted ? Icons.Volume : Icons.Mute, settable, static () => Playback.ToggleMute());
            }
        }
    }

    // ══ 5. DEVICES ═══════════════════════════════════════════════════════════════════════════════════════════════════

    // The Devices button and the "Playing on" line are the structure's (they call `ToggleDevicePicker`); the picker's MENU is the
    // structure's too since T6b (`Player.DevicePicker`, `ClassicDevicePicker`), over the entries `RailWiring.ReadDevicePicker` decides.
    // The overlay (where it opens, how it dismisses, the picker-opened side effect) stays here with the bar's toggle.

    /// <summary>One picker, two anchors (the Devices button, the "Playing on" line): upward, right-aligned to the
    /// anchor, light-dismiss, focus trap. The menu caps its own scroll height at <see cref="DeviceRoster.PickerMaxHeight"/>
    /// (window height − 96 DIP, G-210) rather than trusting the engine's own fixed 468-DIP <c>MenuFlyout</c> cap, which
    /// closes 0.2.9's uncapped-roster trap (ch 20 §9, parity 81) even on a short/undocked window. The body re-renders WHILE OPEN
    /// (a transfer landing swaps the checks in place, parity 79).</summary>
    internal static void BarToggleDevicePicker(IOverlayService overlay, Ref<NodeHandle> anchor, Ref<OverlayHandle?> handle)
        => ToggleDevicePicker(overlay, anchor, handle, escapeRoomDip: 0f);

    /// <summary>The same picker from a window too small to hold it (the mini player, #197): it escapes into a popup window over the screen,
    /// its roster capped by <paramref name="screenRoomDip"/> (the work area's height at that window, DIP) instead of its own window's.</summary>
    internal static void EscapedToggleDevicePicker(IOverlayService overlay, Ref<NodeHandle> anchor, Ref<OverlayHandle?> handle, float screenRoomDip)
        => ToggleDevicePicker(overlay, anchor, handle, MathF.Max(1f, screenRoomDip));

    static void ToggleDevicePicker(IOverlayService overlay, Ref<NodeHandle> anchor, Ref<OverlayHandle?> handle, float escapeRoomDip)
    {
        if (handle.Value is { IsOpen: true } open) { open.Close(); return; }
        PlayerVerbs.Default.OpenDevicePicker();                                // the cluster hears it, as the official client's picker does
        var props = RailWiring.DevicePicker(() => handle.Value?.Close());      // built once per open: the content builder may run again
        bool escape = escapeRoomDip > 0f;
        if (escape) props = props with { MaxHeight = _ => DeviceRoster.PickerMaxHeight(escapeRoomDip) };
        handle.Value = overlay.Open(
            () => anchor.Value,
            () => ViewSlots.View(ViewKeys.DevicePicker, props),
            FlyoutPlacement.TopEdgeAlignedRight,
            // The roster already caps itself to the window (PickerMaxHeight = height - 96), so in the main window it never needs to
            // escape the root bounds -- and NOT escaping is what keeps it on the engine's in-window acrylic path
            // instead of leasing a popup window, whose flat plate the owner rejected. A window smaller than the roster escapes.
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss) { ConstrainToRootBounds = !escape });
        handle.Value.ClosedAction = () => handle.Value = null;
    }

    /// <summary>THE device picker as a menu, for the full screen's "Playing on" flyout: the flat answer (<see cref="DevicePickerView.Entries"/>)
    /// of the SAME <see cref="DevicePicker.Compose"/> the bar's picker draws, so the two surfaces cannot disagree about a row or what it does:
    /// a section's header as a disabled row, a this-PC output (or Match Windows) as a command whose second line rides the accelerator, a
    /// Connect device as a radio, "Sound settings" as a link.</summary>
    internal static List<MenuFlyoutItem> DevicePickerMenuItems(DevicePickerView view)
    {
        var entries = view.Entries;
        var items = new List<MenuFlyoutItem>(entries.Count);
        foreach (var e in entries)
        {
            items.Add(e.Kind switch
            {
                DevicePickerEntryKind.Separator => MenuFlyoutItem.Separator,
                DevicePickerEntryKind.Command => new MenuFlyoutItem(e.Label, e.Glyph, e.Enabled, e.Invoke) with { AcceleratorText = e.Accelerator ?? e.Detail },
                DevicePickerEntryKind.Radio => MenuFlyoutItem.RadioItem(e.Label, e.IsChecked, e.Invoke, e.Glyph),
                DevicePickerEntryKind.Link => new MenuFlyoutItem(e.Label, e.Glyph, true, e.Invoke) with { AcceleratorText = e.Accelerator },
                _ => new MenuFlyoutItem(e.Label, default, false),
            });
        }
        return items;
    }

    // ══ 7. THE SEEK BAR ══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The bespoke media rail's CORE HOST: the SCRUB GATE, the smooth extrapolated playhead and click-anywhere scrub
    /// committing ONE seek per gesture. The scrub itself (the gesture, the pixel dwell, the seek-generation hold, the keyboard
    /// ladder) is the core <see cref="ScrubController"/>; this host keeps every hook the rail runs (the report effect, the pixel-due
    /// stepper, the unmount abort), maps a pointer to a fraction, opens and closes the scrub readout, and mounts
    /// <see cref="ViewKeys.SeekRail"/> with what to draw. The fill and thumb are compositor binds on
    /// <see cref="ScrubController.Display"/> (built once here); the host re-renders only on enablement / mode / advancing edges.</summary>
    [CoreHost]
    class BarSeekRail : Component, ISeekRailHost
    {
        readonly PlayerChromeFeed? _chromeFeed;
        readonly Action<bool>? _onScrubbing;   // the fullscreen stage's scrub seam (its idle machine's SetScrubbing); null on the bar
        readonly IReadSignal<bool>? _reveal;   // the on-media strip's chrome-visible signal (null = always live); see SeekBar
        readonly ScrubController _scrub;       // the gesture, the dwell, the seek-generation hold: core
        readonly FloatSignal _chapterHover = new(0f);
        readonly Signal<bool> _chapterHovering = new(false);

        // The scrub READOUT (U-7, V-PA40): the time under the pointer, in a bubble over the thumb for the length of a pointer gesture. The thumb
        // ring is not hit-testable, so it cannot carry a tooltip of its own, and `ToolTip.Wrap` can neither follow a live value (it closes the
        // bubble on every text change) nor survive a press (it dismisses on one) — so the rail opens the Slider's own kind of bubble
        // (`Player.SeekReadout`), anchored to the thumb's NODE (a position source only), on the press and closes it on the release, the
        // cancel and the unmount.
        NodeHandle _thumbNode;
        OverlayHandle? _readout;
        IOverlayService? _overlay;
        readonly Action<NodeHandle> _onThumbRealized;
        readonly Func<NodeHandle> _readoutAnchor;
        readonly Func<Element> _readoutContent;

        // Wired ONCE: a bind thunk and the handlers are fields, so a re-render allocates none of them.
        readonly Prop<Affine2D> _fillBind;
        Prop<Affine2D> _thumbBind;
        float _thumbRing = float.NaN;
        readonly Action _recompute, _onReport, _onCommit, _onCancel;
        readonly Func<SeekRailMode> _modeNow;
        readonly Func<float> _dwellNow;
        readonly Action<Point2> _onDown, _onDrag, _onHover;
        readonly Action _onExit;
        readonly Action<RectF> _onBounds;

        readonly bool _hairline;   // a progress line (TC2): no thumb
        readonly bool _scrubs;     // the hairline seeks (the mini bar's edge, SeekRailProps.Scrubs); else it is a picture

        readonly bool _drawn;   // the caller draws (SeekBarDrawn): the props carry its drawing

        // The seek PREVIEW: the playing video's seek sheets put the picture under the pointer in the rail's tip (hover and scrub), where the
        // rail is wide enough for one. While it does, the plain time readout stays shut: one tip per rail.
        readonly Func<bool> _previewFitsNow;
        bool _previewRail;

        // The LYRIC tip: on a song's rail with no picture, the line sung at the time under the pointer (PlayerBarFacts.Seek.LyricRail). Its
        // facts come through one memo (the setting, the playing song, what the store holds for it, the video clock), so a lyrics publication
        // re-renders the rail only when the answer changes. While it applies the readout stays shut too.
        readonly Func<LyricTipFacts> _lyricFactsNow;
        readonly Func<bool> _pointerOnNow;   // the pointer hovers the rail or scrubs it: what holds an open lyric tip (see RenderLive)
        bool _lyricRail;
        string _lyricTrack = "";

        // PRECISE SEEKING (only where there is a picture to be precise about): pulling the pointer away from the rail during a scrub slows
        // it (SeekRail.PreciseStep). Until the pointer first leaves the near band the rail follows it ABSOLUTELY, exactly as a rail without
        // a preview does; from then on the gesture is relative (the travel since the last move, times the step's rate), so coming back to
        // the rail does not jump the playhead to the pointer.
        readonly Signal<int> _precise = new(0);   // 0 full, 1 half, 2 quarter: the tip names it
        float _railH, _dragLastX;
        bool _preciseUsed;

        /// <summary>Which surface this rail sits on, from how it was built: only the on-media strip has a chrome feed, only the stage hands a
        /// scrub seam; everything else is the player bar's rail.</summary>
        SeekRailSurface Surface => _chromeFeed is not null ? SeekRailSurface.OnMedia : _onScrubbing is not null ? SeekRailSurface.Stage : SeekRailSurface.Bar;

        public BarSeekRail(PlayerChromeFeed? chromeFeed = null, Action<bool>? onScrubbing = null, IReadSignal<bool>? reveal = null, bool hairline = false,
            bool drawn = false, bool scrubs = false)
        {
            _hairline = hairline;
            _scrubs = hairline && scrubs;
            _drawn = drawn;
            _chromeFeed = chromeFeed;
            _onScrubbing = onScrubbing;
            _reveal = reveal;
            _scrub = ScrubController.ForPlayback(OnGesture);
            _onThumbRealized = node => _thumbNode = node;
            _readoutAnchor = () => _thumbNode;
            var readout = new SeekReadoutProps { Text = ReadoutLabel };
            _readoutContent = () => ViewSlots.View(ViewKeys.SeekReadout, readout);
            _fillBind = Prop.Of(() => Affine2D.Scale(MathF.Max(Math.Clamp(_scrub.Display.Value, 0f, 1f), 1e-4f), 1f));
            _recompute = _scrub.Recompute;
            // the shape and dwell memos read the model only while the rail shows: concealed they answer what they read last and depend on the
            // reveal alone, so a duration or window change behind it recomputes nothing and re-renders no rail
            _modeNow = () => Concealed() ? _lastMode : _lastMode = _scrub.Mode();
            _dwellNow = () => Concealed() ? _lastDwell : _lastDwell = _scrub.DwellMs();
            _onReport = OnReport;
            _onCommit = OnCommit;
            _onCancel = OnCancel;
            _onDown = OnDown;
            _onDrag = OnDragMove;
            _onHover = local => { _chapterHovering.Value = true; _chapterHover.SetIfChanged(_scrub.FractionAt(local.X)); };
            _onExit = () => _chapterHovering.Value = false;
            _onBounds = b => { _railH = b.H; _scrub.SetRailWidth(b.W); };
            _previewFitsNow = () => SeekRail.PreviewFits(onMedia: Surface == SeekRailSurface.OnMedia, _scrub.RailPx.Value);
            _lyricFactsNow = ReadLyricFacts;
            _pointerOnNow = () => _chapterHovering.Value || _scrub.Scrubbing.Value;
        }

        /// <summary>The lyric tip's facts, read inside the memo: the switch, the playing song's lyrics-store id and what the store holds for it
        /// (<see cref="Lyrics.Store.Changed"/> beside the document read, the store's UI contract), and whether the video's clock is what plays.
        /// With the switch off it reads nothing else, so the store's publications cost an off rail nothing.</summary>
        static LyricTipFacts ReadLyricFacts()
        {
            if (!Prefs.Lyrics.SeekTip()) return default;
            string trackId = LyricsModel.PlayingTrackId();
            if (trackId.Length == 0) return new LyricTipFacts(true, "", LyricTipDoc.None, false);
            _ = Lyrics.Store.Changed.Value;
            var doc = PlayerBarFacts.Seek.LyricDoc(Lyrics.Store.Answered(trackId), Lyrics.Store.Doc(trackId));
            return new LyricTipFacts(true, trackId, doc, Lyrics.SyncGate.SyncSuppressed(Playback.VideoActive.Value));
        }

        /// <summary>The lyric tip's facts as one memo value.</summary>
        readonly record struct LyricTipFacts(bool Setting, string TrackId, LyricTipDoc Doc, bool SyncSuppressed);

        /// <summary>What the last render drew: what a CONCEALED rail answers (see <see cref="Render"/>).</summary>
        Element? _held;

        SeekRailMode _lastMode;
        float _lastDwell;

        /// <summary>The rail's reveal is down (subscribes the reader to it).</summary>
        bool Concealed() => _reveal is { } reveal && !reveal.Value;

        /// <summary>CONCEALED (its reveal down: the bar's page under the full-screen stage, an idled-out strip or stage chrome), the rail answers
        /// what it drew last and reads nothing but the reveal, so a track change, a load or a duration change behind it re-renders nothing (its
        /// gate, its shape and dwell memos, its report effect and steppers are already parked by the same reveal); the reveal's rise re-renders it
        /// on that frame, current at once (the hooks this skips keep their state: they are keyed by call site).</summary>
        public override Element Render()
        {
            if (_held is { } held && _reveal is { } concealedBy && !concealedBy.Value) return held;
            return _held = RenderLive();
        }

        Element RenderLive()
        {
            var draw = _drawn ? UseProps<SeekRailDraw>().Draw : null;
            var gate = _scrub.Gate();
            bool enabled = gate.Enabled;
            bool pending = gate.Pending;
            bool advances = gate.Advances;
            // The three-way SHAPE through a memo: a live window republishing several times a second re-renders nothing.
            var mode = UseComputed(_modeNow).Value;
            float dwell = UseComputed(_dwellNow).Value;

            // A report (position, duration, window, edge, phase) re-derives the RESTING fraction — an effect, not Render.
            UseSignalEffect(_onReport);
            // The pixel-due stepper: armed only while the playhead advances on its own (paused ⇒ disarmed ⇒ no frames), and
            // only while someone can see it (SeekRail.Ticks: the on-media strip revealed, the window not covered).
            // UseInterval also pauses under a parked / minimised window.
            bool concealed = _reveal is { } reveal && !reveal.Value;   // subscribe — the reveal re-renders and re-arms
            bool windowHidden = UseContext(InputHooks.Current).WindowOccluded?.Value ?? false;
            UseInterval(_recompute, dwell, enabled: SeekRail.Ticks(advances, mode, concealed, windowHidden));
            // The re-scale stepper: a duration change on the same row eases the fill for SeekRail.RescaleMs at frame pace, then
            // disarms (the controller's Rescaling edge re-renders this twice per change, never per frame).
            bool rescaling = _scrub.Rescaling.Value;
            UseInterval(_recompute, SeekRail.RescaleStepMs, enabled: rescaling && !concealed && !windowHidden);
            _overlay = UseContext(Overlay.Service);
            // V-PA24/X5: the rail can be unmounted mid-gesture (the stage closing, a tier remount, a theme swap): a live scrub must not leave
            // the pump holding the main voice behind a grain voice nobody will ever release. `ScrubCancel` is idempotent.
            UseEffect(() => () => { if (_scrub.AbortIfScrubbing()) CloseReadout(); }, DepKey.Empty);
            // The preview's two facts: the source's sheets (a source change re-renders) and whether the rail is wide enough (a memo: only the edge).
            var sheets = Playback.Video.Source.Value?.SeekPanels;
            bool previewFits = UseComputed(_previewFitsNow).Value;
            var lyricFacts = UseComputed(_lyricFactsNow).Value;
            var pointerOn = UseComputed(_pointerOnNow);

            // NOTHING TO REWIND: the rail stops pretending to be one (the view draws the live line). After every hook, so the hook
            // order never varies.
            // The mini player draws a bare rail; the full screen draws its own with everything the bar's has.
            if (draw is not null && Surface != SeekRailSurface.Stage)
                return draw(new SeekRailProps { Host = this, Enabled = enabled, Pending = pending, Line = mode == SeekRailMode.Line, Dvr = mode == SeekRailMode.Dvr });
            if (mode == SeekRailMode.Line)
                return Rail(draw, new SeekRailProps { Host = this, Enabled = enabled, Line = true });
            if (_hairline)
                return ViewSlots.View(ViewKeys.SeekRail, new SeekRailProps { Host = this, Enabled = enabled, Pending = pending, Hairline = true, Scrubs = _scrubs });

            var chapterId = Playback.CurrentId.Value;
            uint chapterEpoch = Entities.ScopeEpoch.Value;
            bool chapterRail = PlayerBarFacts.Seek.ChapterRail(chapterId.Kind, mode);
            bool previewRail = _previewRail = PlayerBarFacts.Seek.PreviewRail(sheets is not null, mode, previewFits);
            var preview = previewRail ? sheets : null;
            // A song whose first hover asked and whose answer has no timed lines HOLDS the open tip (the time alone) until the pointer leaves
            // the rail and the scrub ends: a scrub never loses its bubble mid-gesture. The pointer is read (subscribed) only in that case.
            bool holding = _lyricRail && lyricFacts.Doc == LyricTipDoc.None && lyricFacts.TrackId.Length > 0
                && string.Equals(_lyricTrack, lyricFacts.TrackId, StringComparison.Ordinal) && pointerOn.Value;
            bool lyricRail = _lyricRail = PlayerBarFacts.Seek.LyricRail(chapterId.Kind, mode, previewRail, lyricFacts.Setting, lyricFacts.SyncSuppressed,
                lyricFacts.Doc, holding) && lyricFacts.TrackId.Length > 0;
            string lyricTrack = _lyricTrack = lyricRail ? lyricFacts.TrackId : "";
            var chapterIdentity = new ChapterResources.Identity(chapterEpoch, Entities.Current.Key.Account, chapterId);
            // ONE tip host per rail: an episode's chapters, a video's seek preview (or both in one bubble), or a song's lyric line. Keyed on
            // everything it froze at mount (a lyric rail's document arriving keeps the key: the open tip gains its line in place).
            bool tip = chapterRail || previewRail || lyricRail;
            Element? chapters = tip
                ? Embed.Comp(() => new BarRailTip(chapterIdentity, chapterRail, preview, lyricTrack, _scrub, _chapterHover, _chapterHovering, Surface, _precise))
                    with { Key = "player-rail-tip:" + chapterEpoch + ":" + chapterId.Text + (chapterRail ? ":chapters" : "") + (preview is null ? "" : ":" + preview.Key)
                        + (lyricRail ? ":lyrics:" + lyricTrack : "") }
                : null;
            // #48 Mix: the planned overlap as the rail's brighter last stretch, a decoration in the same full-width slot (it takes no input).
            Element decoration = Embed.Comp(new MixRailProps(chapters), static () => new MixRailSegment()) with { Key = "player-rail-mix" };
            return Rail(draw, new SeekRailProps
            {
                Host = this, Enabled = enabled, Pending = pending, Dvr = mode == SeekRailMode.Dvr, HoverTip = tip, Chapters = decoration,
            });
        }

        /// <summary>The rail as its caller draws it, else as the theme draws the bar's.</summary>
        static Element Rail(Func<SeekRailProps, Element>? draw, SeekRailProps props) => draw is not null ? draw(props) : ViewSlots.View(ViewKeys.SeekRail, props);

        // ── what the view binds and calls (ISeekRailHost): one instance, every member built once ──

        Prop<Affine2D> ISeekRailHost.FillTransform => _fillBind;

        Prop<Affine2D> ISeekRailHost.ThumbTransform(float ringDiameter)
        {
            if (ringDiameter != _thumbRing)
            {
                _thumbRing = ringDiameter;
                _thumbBind = Prop.Of(() => Affine2D.Translation(SeekRail.ThumbX(_scrub.RailPx.Value, _scrub.Display.Value, ringDiameter), 0f));
            }
            return _thumbBind;
        }

        Action<Point2> ISeekRailHost.PointerDown => _onDown;
        Action<Point2> ISeekRailHost.DragMove => _onDrag;
        Action ISeekRailHost.Commit => _onCommit;
        Action ISeekRailHost.Cancel => _onCancel;
        Action<Point2> ISeekRailHost.HoverMove => _onHover;
        Action ISeekRailHost.PointerExit => _onExit;
        Action<RectF> ISeekRailHost.BoundsChanged => _onBounds;
        Action<NodeHandle> ISeekRailHost.ThumbRealized => _onThumbRealized;
        IReadSignal<bool> ISeekRailHost.Playing => Playback.IsPlaying;
        Func<bool> ISeekRailHost.PointerOn => _pointerOnNow;

        // The keyboard ladder's commit clock (zero-size; the rail never re-renders for it): mounted wherever a rail is, so the bar,
        // the fullscreen stage and the on-media transport all commit their Left/Right steps.
        Element ISeekRailHost.KeyLadderTick() => Embed.Comp(static () => new BarKeyLadderTick()) with { Key = "key-ladder-tick" };

        void OnReport()
        {
            // Concealed (the on-media strip faded out): nothing paints, so no report writes the transform. The read is the
            // effect's subscription to the reveal, so showing the strip re-runs this and re-syncs the fraction first.
            if (_reveal is { } reveal && !reveal.Value) { _concealedSinceReport = true; return; }
            // the first report after the reveal rose: the rail shows the current state at once (no rescale ease for what changed while hidden)
            bool revealed = _concealedSinceReport;
            _concealedSinceReport = false;
            _ = Playback.PositionMs.Value;
            _ = Playback.DurationMs.Value;
            _ = Playback.Live.Value;
            _ = Playback.IsBehindLive.Value;
            _ = Playback.PhaseSignal.Value;
            _ = Playback.LastSeekLandedGen.Value;    // a landing re-runs this even when no position moved with it
            _ = ScrubController.KeyPreviewMs.Value;  // the keyboard ladder's target moves the thumb too
            // The drop-point hold ends on a LANDING past the generation the commit saw (V-PA12), and re-derives the resting
            // fraction (`ScrubController.OnModelReport`): the same hold covers the bar, the flagship stage and the video
            // overlay (all host this rail). No landing (a foreign owner, a parked deck) -> SeekRail.CommitHoldMs ends it.
            _scrub.OnModelReport(revealed);
        }

        /// <summary>The reveal fell since the last report this rail drew (see <see cref="OnReport"/>).</summary>
        bool _concealedSinceReport;

        /// <summary>The gesture's edges, fanned out to the chrome-activity seams: <c>true</c> on press, <c>false</c> on commit or
        /// cancel (a scrub is chrome activity, so the rail that drives it must be able to say so).</summary>
        void OnGesture(bool active)
        {
            _chromeFeed?.SetScrubbing(active);
            _onScrubbing?.Invoke(active);
        }

        void OnDown(Point2 local)
        {
            float fraction = _scrub.FractionAt(local.X);
            if (!_scrub.Begin(fraction)) return;   // jump to the press point; the reducer decides grains or a visual-only scrub
            _chapterHover.SetIfChanged(fraction);    // the tip's hover point travels with the gesture (see OnDragMove)
            _dragLastX = local.X;
            _preciseUsed = false;
            _precise.SetIfChanged(0);
            OpenReadout();
        }

        /// <summary>The drag follows the pointer, and so does the tip's HOVER point: a release leaves the pointer where the drag ended with no
        /// hover move to say so, and a tip that fell back to the last hovered fraction jumped away from the pointer (and showed that other
        /// moment's picture) until the mouse next moved.</summary>
        void OnDragMove(Point2 local)
        {
            int step = _previewRail ? SeekRail.PreciseStep(local.Y - _railH * 0.5f) : 0;
            if (step > 0) _preciseUsed = true;
            float fraction = !_preciseUsed
                ? _scrub.FractionAt(local.X)
                : Math.Clamp(_scrub.Fraction.Peek() + (local.X - _dragLastX) / MathF.Max(1f, _scrub.RailPx.Peek()) * SeekRail.PreciseRate(step), 0f, 1f);
            _dragLastX = local.X;
            _precise.SetIfChanged(step);
            _scrub.Update(fraction);
            _chapterHover.SetIfChanged(fraction);
        }

        /// <summary>The drag-END edge. The controller always releases the gate (a commit that cannot happen cancels), so the
        /// readout closes either way.</summary>
        void OnCommit()
        {
            _scrub.Commit();
            _precise.SetIfChanged(0);
            CloseReadout();
        }

        void OnCancel()
        {
            _scrub.Cancel();
            _precise.SetIfChanged(0);
            CloseReadout();
        }

        // ── the scrub readout (U-7) ──

        /// <summary>Open the readout bubble where the controller wants one (<see cref="ScrubController.ReadoutWanted"/>: a plain
        /// track, not a DVR window or an episode's chapter rail) and no other tip rides the rail (a seek preview, a lyric tip).</summary>
        void OpenReadout()
        {
            if (_overlay is null || _readout is { IsOpen: true } || !_scrub.ReadoutWanted || _previewRail || _lyricRail) return;
            _readout = _overlay.Open(_readoutAnchor, _readoutContent, FlyoutPlacement.Top,
                new PopupOptions(FocusTrap: false, DismissBehavior: DismissBehavior.None, Chrome: PopupChrome.Raw));
        }

        void CloseReadout()
        {
            var open = _readout;
            _readout = null;
            if (open is { IsOpen: true }) open.Close();
        }

        /// <summary>The bubble's text: the rail's own scrub target, live from the pointer fraction — signal-bound, so the bubble itself never
        /// re-renders per move (the Slider's thumb tip does the same).</summary>
        string ReadoutLabel()
        {
            float fraction = _scrub.Fraction.Value;
            long ms = _scrub.TargetMsAt(fraction);
            return s_clockText.Get(ms / 1000L, static sec => Playback.TimeFormat.Clock(sec * 1000L));
        }
    }

    // ══ 8. THE TIME LABELS ═══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Formatted once per whole second and cached: the labels tick at 1 Hz forever.</summary>
    static readonly FormatCache<long> s_clockText = new();
    static readonly FormatCache<long> s_minusClockText = new();
    static readonly FormatCache<long> s_goLiveText = new();

    /// <summary>"GO LIVE −m:ss", read inside the live slot's bind.</summary>
    static readonly Func<string> s_goLiveLabel = static () => s_goLiveText.Get(Playback.Live.Value.BehindMs / 1000L,
        static sec => Loc.Get(Strings.Play.GoLive) + " " + Strings.Play.Behind(Playback.TimeFormat.Clock(sec * 1000L)));

    /// <summary>The live slot's DECIDED edge: behind a rewindable window it offers the way back.</summary>
    static readonly Func<bool> s_offersGoLive = static () => TimeLabel.OffersGoLive(Playback.Live.Value, Playback.IsBehindLive.Value);

    /// <summary>One time label's CORE HOST: it mounts <see cref="ViewKeys.TimeLabel"/>. The digits are a BOUND text channel —
    /// reading the position in a render would rebuild the whole label at tick rate (0.2.9's steady-churn census finding). The
    /// structural read (live or not) goes through a memo; the show-remaining preference is read INSIDE the bind.</summary>
    [CoreHost]
    sealed class BarTimeText : Component
    {
        readonly bool _remaining;
        readonly ColorF? _ink;
        readonly IReadSignal<bool>? _reveal;   // the on-media strip's chrome-visible signal (null = always live)
        string _shown = "";                    // the last text the bind produced: what a concealed label keeps holding
        readonly Func<string> _label;

        readonly bool _alone;

        readonly bool _includeMix;

        readonly Func<TimeLabelProps, Element>? _draw;   // null: the theme's own label view

        public BarTimeText(bool remaining, ColorF? ink, IReadSignal<bool>? reveal = null, bool alone = false,
                           TimeDoor door = TimeDoor.None, bool includeMix = true, Func<TimeLabelProps, Element>? draw = null)
        {
            _draw = draw;
            _remaining = remaining;
            _alone = alone && !remaining;
            _ink = ink;
            _reveal = reveal;
            _label = Label;
            _widest = Widest;
            _door = remaining ? door : TimeDoor.None;
            _includeMix = remaining && includeMix;
            _asked = PlayerBarFocusRequest.Peek();
            _focusOnAsk = FocusOnAsk;
            _mounted = Mounted;
        }

        readonly TimeDoor _door;
        readonly Func<Action?> _mounted;

        /// <summary>Says the label is there (the door is handed out only while one is), and that it is gone.</summary>
        Action? Mounted()
        {
            var kind = _door;
            InContextDoors.LabelMounted(kind, +1);
            return () => InContextDoors.LabelMounted(kind, -1);
        }
        readonly Action _focusOnAsk;
        int _asked;
        InputHooks? _hooks;
        Action<Action>? _post;
        Action? _focusNow;

        /// <summary>The door's ask: the flip's target takes keyboard focus, with its focus visual.</summary>
        void FocusOnAsk()
        {
            int n = PlayerBarFocusRequest.Value;
            if (n == _asked) return;
            _asked = n;
            if (_door == TimeDoor.Panel && InContextDoors.BarLabelsMounted) return;   // the bar's label takes it while there is one
            // The panel's label waits a frame: the door just showed the panel, and a sheet focuses into itself as it opens.
            if (_door == TimeDoor.Panel && _post is { } post) post(_focusNow ??= FocusNow);
            else FocusNow();
        }

        void FocusNow()
        {
            var host = Context.HostNode;
            if (host.IsNull || _hooks?.FirstFocusableIn?.Invoke(host) is not { IsNull: false } target) return;
            _hooks.FocusNode?.Invoke(target, true);
        }

        readonly Func<string> _widest;

        /// <summary>The widest this label can read for the playing track: the duration's clock with every digit a "0" (and the remaining slot's minus).</summary>
        string Widest()
        {
            long duration = DurationNow();
            if (Playback.Live.Value.IsLive || duration <= 0L) return _remaining ? "-0:00" : "0:00";
            // #48 Mix: while a join is planned the right slot may read "Mixing into …": its width is reserved from the plan on, so the
            // swap during the overlap moves nothing (Playback.Mix.cs).
            if (_includeMix && Playback.Mix.LabelWhilePlanned() is { } mixing)
            {
                string digits = (_remaining ? "-" : "") + ZeroClock(duration);
                return mixing.Length > digits.Length ? mixing : digits;
            }
            return (_remaining ? "-" : "") + ZeroClock(duration);
        }

        static string ZeroClock(long duration)
        {
            var clock = Playback.TimeFormat.Clock(duration).ToCharArray();
            for (int i = 0; i < clock.Length; i++) if (char.IsDigit(clock[i])) clock[i] = '0';
            return new string(clock);
        }

        /// <summary>The duration the labels count against: the pipeline's, or, while a load has not reported one yet (a skip resets it to 0
        /// until the stream opens), the deck row's stated duration, so a skip reads "0:00 · 2:49" at once instead of flashing "0:00 · 0:00".
        /// The subscription is the pipeline's: its report re-runs the bind.</summary>
        static long DurationNow()
        {
            long duration = Playback.DurationMs.Value;
            return duration > 0L ? duration : NowPlayingFace.StatedDurationMsPeek();
        }

        string Label()
        {
            // Concealed: hold the last text. Returning before the position read drops this bind's subscription to it, so a
            // hidden label wakes nothing at 1 Hz; the reveal (read first, so it stays subscribed) re-runs the bind.
            if (_reveal is { } reveal && !reveal.Value) return _shown;
            // An AI DJ narration's progress is suppressed (plan-dj §1.8): no digits while its clip is current, here or on the owner's deck;
            // the slot keeps its width.
            if (Playback.Dj.VoiceCurrent()) return _shown = "";
            long position = Playback.PositionMs.Value;
            long duration = DurationNow();
            bool isLive = Playback.Live.Value.IsLive;
            long tunedIn = Playback.TunedInAtMs.Value;
            // U-7: while the pointer drags (the reducer's scrub model) or the keyboard ladder is live, the label follows the TARGET — the
            // elapsed slot counts up to it and the remaining slot counts down from it. A live broadcast keeps its own clock (tune-in).
            long scrub = Playback.ScrubPositionMs.Value;
            long key = ScrubController.KeyPreviewMs.Value;
            if (!isLive) position = scrub >= 0L ? scrub : key >= 0L ? key : position;
            // #48 Mix: inside the planned overlap the right slot says what is coming instead of the digits (decision D14 (b)).
            if (_includeMix && !isLive && scrub < 0L && key < 0L && Playback.Mix.LabelAt(position) is { } mixing) return _shown = mixing;
            var (ms, minus) = TimeLabel.Of(_remaining, Prefs.PlayerBar.ShowRemaining(), position, duration, isLive, tunedIn,
                isLive ? Playback.UnixNowMs() : 0L);
            long seconds = ms / 1000L;
            return _shown = minus
                ? s_minusClockText.Get(seconds, static sec => "-" + Playback.TimeFormat.Clock(sec * 1000L))
                : s_clockText.Get(seconds, static sec => Playback.TimeFormat.Clock(sec * 1000L));
        }

        public override Element Render()
        {
            bool isLive = UseComputed(static () => Playback.Live.Value.IsLive).Value;
            if (_door != TimeDoor.None)
            {
                _hooks = UseContext(InputHooks.Current);
                _post = UsePost();
                UseSignalEffect(_focusOnAsk);
                UseEffect(_mounted, DepKey.Empty);
            }
            var props = new TimeLabelProps
            {
                Remaining = _remaining,
                Alone = _alone,
                Ink = _ink,
                IsLive = isLive,
                // The right slot while live is the LIVE word-mark or the GO LIVE action: there is no duration to count.
                LiveSlot = TimeLabel.RightSlotIsLive(_remaining, isLive),
                Label = _label,
                Widest = _widest,
                ToggleRemaining = static () => PlayerVerbs.Default.ToggleRemaining(),
                OffersGoLive = s_offersGoLive,
                GoLiveText = s_goLiveLabel,
                GoLive = static () => PlayerVerbs.Default.GoLive(),
            };
            return _draw is { } draw ? draw(props) : ViewSlots.View(ViewKeys.TimeLabel, props);
        }
    }
}
