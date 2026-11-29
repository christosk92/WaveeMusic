// ── Entities/Entities.Fake.cs ──────────────────────────────────────────────────────────────────────────────────────
// Entities.SeedFake() — SEED-CORE first cut (decision D17, gap G-015/G-181); ch 31 is its specification.
//
// Role: CORE
// Owner: Q (orchestrator first cut per D17 — "land the seed-core now, other probe arms stay S's")
// Wave: 5
// Budget: 1100 lines (this cut: SEED-CORE only — a rootlist with folders, the library's four sets, pins, 166 liked
//   tracks, 16 covers, everything the gap register's G-015 fix spec names verbatim). SEED-SURFACES (home, search,
//   browse, concerts, lyrics, video, the clock-anchored fixtures of ch 31 §7.3 W16 …) is later work and is not here.
// Spec: docs/plans/wavee/wavee-0.3-ui/31-fake-data.md — §0 non-negotiables, §7.2 determinism rule, §7.5 shape,
//   §8 pure rules, DATA GAPS 2/3/11 (already closed on disk: Authority.Seed, Table.AllocRun, EdgeTable.ReplaceRun,
//   Scope.PublishAll — see the "ALREADY LANDED" note below).
//
// THE ONE RULE (ch 31 §0.1): SeedFake writes staging columns and edges through the SAME commit path
// Spotify.Decode writes through, and then does nothing else. No `if (fake)` branch belongs in Entities/, Shell/ or a
// page — a surface never asks "am I fake". Every fixture is addressed by an ordinary `spotify:*` uri
// (`EntityUri.Parse` decides provider/kind exactly as it would for a live one; ch 31 §1.2 rule 2), and every
// generator here is a pure function of an index and `now0` — no `Random`, no `DateTime.Now`, no `string.GetHashCode`
// (ch 31 §7.2 rule A), and `Wrap` makes every index total for any `int` (rule B).
//
// ALREADY LANDED (so this file does not have to ask for them): `Authority.Seed` (Entities.cs, one rung below Wire),
// `Table.AllocRun` and `EdgeTable<T>.ReplaceRun`/`Replace` (both call out "the seed's … call" in their own doc
// comments), and `Scope.PublishAll()` ("ch 31 calls it at the end of the seed"). This file uses `ReplaceRun`/
// `Replace` directly for every relation below rather than the staged-edge `Relation` enum: `Relation.Pins` does not
// exist yet (`Edges.Staging.cs`, B1) and `User.Replace`/`User.ReplaceRootlist` are the sanctioned whole-relation
// write already used by the optimistic path — the same `EdgeTable.Replace` a live library-sync answer would call
// (D11). Rows (Tracks/Albums/Artists/Playlists/Shows/Users) still go through `Staging` + `Entities.Commit` exactly
// as a decoder would, so `SetText`'s ref-counting (defect 1) is never bypassed for row text.
//
// SCOPE OF THIS CUT (report: the rest is ch 31's SEED-SURFACES, deliberately not attempted here):
//   • Rootlist: 7 named playlists + a folder inside a folder (ch 31 §2 W13's shape).
//   • The library's four sets: SavedAlbums (13), FollowedArtists (12), SavedShows (8), Pins (5, playlists only —
//     `LibraryEdge` carries no kind bit yet, User.cs:227-234's own note; pinning only one kind sidesteps it).
//   • Liked: 166 tracks, AddedAt spread over ~332 days (ch 31 §2 W16's formula, so the week-spark/since/rediscover
//     surfaces have evidence once they exist).
//   • 16 bundled covers, interned once.
//   • AlbumTracks / PlaylistTracks memberships, so the album and playlist detail frames have rows to scroll.
//   • The default queue (owner Q, Wave 5): 1 now playing + 3 queued + 5 next up + 3 autoplay (`SeedQueue`).
// NOT in this cut (ch 31 §7.1's SEED-SURFACES rows: home, search, browse, concerts, recents, lyrics, video, the
// clock-anchored countdown/chart/tour fixtures of §7.3.
// `Clock.SeedEpoch` (Platform.cs) is still the one time input; nothing here reads a second clock.

using FluentGpu.Foundation;

namespace Wavee;

public static partial class Entities
{
    // ── fixture constants (ch 31 §3.1) ──────────────────────────────────────────────────────────────────────────────

    const int CoverCount = 16;
    const int TrackCount = 166;                 // ch 31 §8 assertion 5: 166 liked, pinned literal
    const int AlbumCount = 13;
    const int ArtistCount = 12;
    const int PlaylistCount = 7;                 // "7 named playlists" (§8 assertion 5)
    const int ShowCount = 8;

    static readonly string[] s_titles =
    [
        "Midnight Drive", "Iced Americano", "Dalkom Cafe", "Nostalgia 2000s Mix", "Strobe", "Weird Fishes",
        "Late Bloom", "Rewind", "Paper Planes (Wavee Mix)", "Slow Static", "Afterglow", "Windows Down",
        "Quiet Hours", "Neon Rain", "Better Days", "Halfway Home",
    ];

    static readonly string[] s_artistNames =
    [
        "Christos", "Alex Rivers", "Mia Solace", "The Wavee Collective", "Nova Kite", "Sable & Sun",
        "Half Moon Radio", "Kimmuseum", "Dry Season", "The Longtime", "Iris Overdrive and the Nightjars", "Coral Hours",
    ];

    static readonly string[] s_playlistNames =
    [
        "mellow pop wistful saturday", "My Playlist #6", "우울해", "Late Night", "Iced Americano",
        "Nostalgia 2000s Mix", "Henry Moodie Mix",
    ];

    static readonly string[] s_folderNames = ["Cafe & chill", "Late night"];

    static readonly string[] s_showNames =
    [
        "The Wavee Debrief", "Coffee & Code", "Half Moon Radio Hour", "Slow Static Sessions",
        "The Longtime Podcast", "Neon Rain Diaries", "Quiet Hours", "Afterglow Weekly",
    ];

    // Twelve Camelot-wheel accent colours, ARGB, value-for-value a plausible swatch ladder (ch 31 §8's
    // `CamelotColors`; this cut does not port 0.2.9's literal table, only its shape).
    static readonly uint[] s_camelotColors =
    [
        0xFFE05252, 0xFFE08A52, 0xFFE0C452, 0xFFC4E052, 0xFF8AE052, 0xFF52E06B,
        0xFF52E0B0, 0xFF52C4E0, 0xFF528AE0, 0xFF6B52E0, 0xFFB052E0, 0xFFE052C4,
    ];

    // The four seeded users' brand avatar colours, 0xFFRRGGBB (the profile hero's tone and the letter plate's ground).
    static readonly uint[] s_userColors = [0xFF509BF5u, 0xFFE8115Bu, 0xFF1E3264u, 0xFFAF2896u];

    /// <summary>Totality for any <c>int</c> (ch 31 §7.2 rule B): a uri-derived index can be huge or negative, and every
    /// table lookup below wraps through this rather than trusting its caller.</summary>
    public static int Wrap(int i, int n) => n <= 0 ? 0 : ((i % n) + n) % n;

    /// <summary>One of the 16 bundled covers, as an ABSOLUTE path next to the exe (the same convention
    /// <see cref="WaveeFonts"/>/<see cref="WaveeIcons"/> use) — so a caller never has to guess the process's working
    /// directory. Interning a path is not I/O (ch 31 §1.2's "no I/O except the bundled asset paths it interns").</summary>
    static string Cover(int i)
        => Path.Combine(AppContext.BaseDirectory, "assets", "covers", "cover" + Wrap(i, CoverCount).ToString("D2") + ".jpg");

    /// <summary>The bundled bright header photograph (a white sky over a pale ground), as an absolute path like <see cref="Cover"/>.</summary>
    static string BrightHeaderPhoto() => Path.Combine(AppContext.BaseDirectory, "assets", "covers", "header-bright.jpg");

    /// <summary>The bundled tall portrait (900 x 1600, a drawn figure: the face at the top, the feet at the foot), as an absolute path like <see cref="Cover"/>.</summary>
    static string TallPortraitPhoto() => Path.Combine(AppContext.BaseDirectory, "assets", "covers", "portrait-tall.jpg");

    // ── the seed ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The demo catalog, as columns. Called once, from the app's boot sequence, only when
    /// <c>Platform.Args.Fake</c> — see App.cs's exact call site in the batch report; this file does not call itself.
    /// Every value is a pure function of (its fixture index, <paramref name="now0"/>): the same input produces the
    /// same tables on every launch and every process (ch 31 §7.2).</summary>
    public static void SeedFake(long now0)
    {
        var staging = Staging.Rent();
        try
        {
            SeedRows(staging);
            Commit(staging);
        }
        finally
        {
            Staging.Return(staging);
        }

        // Resolve the account's own row and wire it as MeSlot BEFORE any library relation is written: every relation
        // below hangs off Users[me] (User.cs's "the library is edges", G6). `Entities.Current.MeSlot` is a plain
        // public field (Entities.cs) — no B1 hook is needed to set it from here.
        int meSlot = ResolveSeedSlot(EntityKind.User, FakeAccount);
        Current.MeSlot = meSlot;
        if (meSlot != Table.None)
        {
            var me = new User(meSlot);
            SeedLibrary(me, now0);
            SeedRootlist(me, now0);
        }

        SeedMemberships();
        SeedQueue();

        // SEED-SURFACES (ch 31 §7.1): each Wave 5 page owner seeds its own surfaces in its own named partial, through the
        // same Staging + Commit path, before the one publication below. A partial nobody has written compiles away.
        SeedAlbumSurfaces(now0);      // owner M: Entities.Fake.Album.cs (album, show, episode, prerelease)
        SeedArtistSurfaces(now0);     // owner N: Entities.Fake.Artist.cs (artist, discography, concerts)
        SeedLibrarySurfaces(now0);    // owner O: Entities.Fake.Library.cs (playlist, local, user, liked facts)
        SeedHomeSurfaces(now0);       // owner P: Entities.Fake.Home.cs (home, search, browse, recents)
        SeedProfileSurfaces(now0);    // profile pages: Entities.Fake.Profile.cs (the four users' social facts + shelves)
        SeedCanvasSurfaces(now0);     // Spotify Canvas: Entities.Fake.Canvas.cs (which tracks loop a canvas, which have none)
        SeedLocalLinkSurfaces(now0);  // "Your files and Spotify": Entities.Fake.LocalLink.cs (the Spotify songs a local "Savin' Me" matches)
        SeedFriendSurfaces(now0);     // friend activity: Entities.Fake.Friends.cs (the two friends no other surface names)

        // ONE publication (ch 31 §7.5 step 5 / §1.2): every table this seed touched bumps its Changed signal exactly
        // once, here — never per row and never per relation.
        Current.PublishAll();
    }

    /// <summary>Re-commit one seeded track's TITLE through the seed's own Staging + Commit path (the probe's
    /// <c>--play-demo-title</c>: a title long enough to overflow the player bar, so a measurement sees its marquee scroll).</summary>
    public static void FakeRetitle(string trackUri, string title)
    {
        var staging = Staging.Rent();
        try
        {
            ref var row = ref staging.Tracks.RowFor(staging.AddText(Utf8(trackUri)), Authority.Seed, (uint)TrackFields.Title);
            row.Title = staging.AddText(Utf8(title));
            Commit(staging);
        }
        finally
        {
            Staging.Return(staging);
        }
        Current.PublishAll();
    }

    /// <summary>THE fake account's raw identifier — deliberately NOT a <c>spotify:user:</c> uri. <c>Entities.cs</c>'s
    /// own <c>ResolveMe</c> resolves <c>Scope.MeSlot</c> from <c>scope.Key.Account</c> treated as literal row TEXT
    /// (<c>scope.Users.Slot(scope.Key.Account.AsSpan())</c>), so the account's own row must be staged under exactly
    /// this bare string for that lookup to ever find it — the same convention a real login's username takes.
    /// <c>Platform.cs</c>'s <c>--fake</c> arm must set <c>CatalogScope.Account</c> to this same literal (reported).</summary>
    public const string FakeAccount = "wavee-listener";

    /// <summary>The own account's PROFILE address. A real account's row is keyed `spotify:user:&lt;username&gt;` (<c>Entities.ResolveMe</c>), so
    /// <c>ProfileRoute.For(User.Me)</c> routes to it; the fake's "me" row is keyed by the bare <see cref="FakeAccount"/> (every library relation
    /// hangs off it, and the scope names the account so), which no route can address. The seed adds this row beside it, the same identity and
    /// profile facts with the CurrentUser flag, so `goto uri=spotify:user:wavee-listener` opens the own profile.</summary>
    public const string FakeProfileUri = "spotify:user:" + FakeAccount;

    static partial void SeedAlbumSurfaces(long now0);
    static partial void SeedArtistSurfaces(long now0);
    static partial void SeedLibrarySurfaces(long now0);
    static partial void SeedHomeSurfaces(long now0);
    static partial void SeedProfileSurfaces(long now0);
    static partial void SeedCanvasSurfaces(long now0);
    static partial void SeedLocalLinkSurfaces(long now0);
    static partial void SeedFriendSurfaces(long now0);

    static string UserUri(int i) => i switch
    {
        0 => FakeAccount,
        1 => "spotify:user:christos",
        2 => "spotify:user:alex-rivers",
        _ => "spotify:user:mia-solace",
    };

    static string TrackUri(int i) => "spotify:track:tr" + Wrap(i, TrackCount);

    /// <summary>The demo's "on this PC" spread (<c>Playback.OnThisPc.UseFake</c>): every third pool track, and none of the rest, by a stable
    /// hash of the uri text (FNV-1a: no <c>string.GetHashCode</c>, which is salted per process).</summary>
    internal static bool FakeOnThisPc(EntityId id)
    {
        if (id.Kind != EntityKind.Track) return false;
        uint h = 2166136261u;
        foreach (char c in id.Text) h = (h ^ c) * 16777619u;
        return h % 3u == 0u;
    }
    /// <summary>The inspector's <c>transport do=dead</c>: the catalog rules <paramref name="track"/> terminally unavailable (withdrawn,
    /// region-locked), as an extended-metadata envelope with no entity does (<c>Spotify.Decode.UnavailableTrack</c>): the
    /// Availability fields only, so the row keeps its title and greys. <c>Track.Unplayable</c> then answers true, with <paramref name="why"/> as
    /// its reason (<c>why=region|premium|gone</c>: the unavailable bar's wording).</summary>
    internal static void RuleUnplayable(EntityId track, global::Wavee.Track.UnavailableWhy why = global::Wavee.Track.UnavailableWhy.Gone)
    {
        if (track.Kind != EntityKind.Track || Current is null) return;
        var s = Staging.Rent();
        try
        {
            ref var row = ref s.Tracks.RowFor(new StagedId(s.AddText(Utf8(track.Text))), Authority.Full, (uint)TrackFields.Availability);
            row.Flags |= (uint)TrackFlags.Unavailable | why switch
            {
                global::Wavee.Track.UnavailableWhy.Region => (uint)TrackFlags.RegionLocked,
                global::Wavee.Track.UnavailableWhy.Premium => (uint)TrackFlags.PremiumOnly,
                _ => 0u,
            };
            row.AvailableAt = 0;
            s.Tracks.Settle();
            Commit(s);
        }
        finally { Staging.Return(s); }
    }

    /// <summary>The inspector's <c>transport do=metadata</c>: a CAPTURED catalog answer (the official client's, or Wavee's own) committed
    /// through the real decoder, exactly as the wire's answer would land: an extended-metadata response body
    /// (<see cref="Spotify.Decode.ExtendedMetadata"/>), or a Pathfinder JSON answer (<see cref="Spotify.Decode.Export"/>, e.g. a
    /// <c>fetchPlaylist</c>). The fake catalog then holds the payload's tracks with their real verdicts.</summary>
    internal static void CommitMetadata(ReadOnlySpan<byte> response)
    {
        if (Current is null) return;
        var s = Staging.Rent();
        try
        {
            if (response.Length > 0 && response[0] == (byte)'{') Spotify.Decode.Export(response, s);
            else Spotify.Decode.ExtendedMetadata(response, s);
            Commit(s);
        }
        finally { Staging.Return(s); }
    }

    /// <summary>The catalogue classifies <paramref name="show"/> as an AUDIOBOOK, as the show's own list header does
    /// (<c>is_audiobook=true</c>, <see cref="StagedShow.HeaderFacts"/>): the bit is ORed on and nothing else the show knows moves. The
    /// fake library holds no book; the inspector's <c>transport do=audiobook</c> stages one for the Connect state's book branch.</summary>
    internal static void RuleAudiobook(EntityId show)
    {
        if (show.Kind != EntityKind.Show || Current is null) return;
        var s = Staging.Rent();
        try
        {
            ref var row = ref s.Shows.RowFor(s.AddText(Utf8(show.Text)), Authority.Thin, 0u);
            row.HeaderFacts = (uint)ShowFlags.Audiobook;
            s.Shows.Settle();
            Commit(s);
        }
        finally { Staging.Return(s); }
    }

    /// <summary>The demo's autoplay answer (<c>Playback.UseFakeAutoplay</c>): <paramref name="count"/> pool tracks the queue does not hold
    /// yet, walking the pool from a stable offset of the context's uri, as a radio of similar songs would.</summary>
    internal static EntityId[] FakeAutoplay(EntityId context, int count)
    {
        uint h = 2166136261u;
        foreach (char c in context.Text) h = (h ^ c) * 16777619u;
        var held = new HashSet<EntityId>();
        for (int i = 0; i < Queue.Count; i++) held.Add(Queue.RefAt(i).Id);
        var picked = new List<EntityId>(count);
        for (int k = 0; k < TrackCount && picked.Count < count; k++)
        {
            EntityId id = EntityId.Parse(TrackUri((int)(h % TrackCount) + 100 + k).AsSpan());
            if (id.IsPlayable && held.Add(id)) picked.Add(id);
        }
        return picked.ToArray();
    }

    /// <summary>The demo's outputs (<c>Playback.Audio.UseFake</c>) as Windows reports them on a Snapdragon laptop, raw names and all, so the
    /// naming rules run on them (<c>Playback.AudioDeviceNaming</c>): Bluetooth headphones (the default) and the hands-free twin the audio adapter
    /// offloads for them (same container, hidden), a USB-C adapter, the built-in speakers and a display over HDMI.</summary>
    internal static Playback.AudioDeviceNaming.Facts[] FakeOutputs() =>
    [
        new("fake:out:airpods", "Headphones (Alex’s AirPods Max - Find My)", "Alex’s AirPods Max - Find My", "Headphones", 3,
            Playback.OutputConnection.Bluetooth, FakeAirPodsContainer, MachineContainer: false, IsDefault: true),
        new("fake:out:airpods-handsfree", "Headset (Qualcomm(R) Aqstic(TM) Audio Adapter Device)", "Qualcomm(R) Aqstic(TM) Audio Adapter Device", "Headset", 5,
            Playback.OutputConnection.Unknown, FakeAirPodsContainer, MachineContainer: false, IsDefault: false),
        new("fake:out:usb", "Speakers (USB-C Audio)", "USB-C Audio", "Speakers", 1,
            Playback.OutputConnection.Usb, "20b9cde5-7039-e011-a935-0002a5d5c51b", MachineContainer: false, IsDefault: false),
        new("fake:out:speakers", "Speakers (Qualcomm(R) Aqstic(TM) Audio Adapter Device)", "Qualcomm(R) Aqstic(TM) Audio Adapter Device", "Speakers", 1,
            Playback.OutputConnection.BuiltIn, "00000000-0000-0000-ffff-ffffffffffff", MachineContainer: true, IsDefault: false),
        new("fake:out:display", "LC34G55T (Qualcomm(R) Aqstic(TM) ACX External Display Audio Device)", "Qualcomm(R) Aqstic(TM) ACX External Display Audio Device",
            "LC34G55T", 9, Playback.OutputConnection.Hdmi, "6c3a0e51-27b1-5a4d-9d0f-3e7a2a1c55b0", MachineContainer: false, IsDefault: false),
    ];

    const string FakeAirPodsContainer = "45796092-228e-530c-ac2e-1f8468be2e89";

    /// <summary>The demo's Spotify Connect devices (<c>Playback.UseFakeConnect</c>, the inspector's <c>mount connect=nearby</c>): a TV, a speaker
    /// and a phone on the same network, each at its own volume (0..65535, the wire scale). The phone keeps its volume to itself, as a
    /// real iPhone does (capability 13, <c>disable_volume</c>): while it plays, every volume rail is disabled. It plays lossless to its
    /// headphones, as the owner's iPhone stated it on 2026-11-25 (hifi, best_matching, target hifi, hi-fi on; Bluetooth "AirPods Max").</summary>
    internal static Playback.FakeConnectDevice[] FakeConnect() =>
    [
        new("fake:connect:tv", "Living room TV", Spotify.Decode.DeviceKind.Tv, 26214),
        new("fake:connect:speaker", "Kitchen speaker", Spotify.Decode.DeviceKind.Speaker, 39321),
        new("fake:connect:phone", "Alex’s iPhone", Spotify.Decode.DeviceKind.Phone, 45875, VolumeFixed: true,
            Quality: new(Spotify.Decode.BitrateLevel.Hifi, Spotify.Decode.BitrateStrategy.BestMatching, Spotify.Decode.BitrateLevel.Hifi, true,
                Spotify.Decode.HiFiStatus.On, Spotify.Decode.BitrateLevel.Hifi, 1),
            OutputName: "AirPods Max", OutputType: 3),
    ];

    static string AlbumUri(int i) => "spotify:album:al" + Wrap(i, AlbumCount);
    static string ArtistUri(int i) => "spotify:artist:ar" + Wrap(i, ArtistCount);
    static string PlaylistUri(int i) => "spotify:playlist:pl" + Wrap(i, PlaylistCount);
    static string ShowUri(int i) => "spotify:show:sh" + Wrap(i, ShowCount);

    /// <summary>The 6-cycle every fake album's release shape follows (ch 31 §2 W4): every artist therefore owns one
    /// album of each of the four <see cref="AlbumKind"/>s across its six slots.</summary>
    static (AlbumKind Kind, int Tracks) AlbumShape(int i) => Wrap(i, 6) switch
    {
        0 => (AlbumKind.Single, 1),
        1 => (AlbumKind.EP, 5),
        2 => (AlbumKind.Album, 12),
        3 => (AlbumKind.Single, 2),
        4 => (AlbumKind.Compilation, 18),
        _ => (AlbumKind.Album, 10),
    };

    static void SeedRows(Staging s)
    {
        // ── users: me + three owners, and me's profile address (FakeProfileUri) ───────────────────────────────────
        for (int i = 0; i < 5; i++)
        {
            int u = i < 4 ? i : 0;   // the profile address is me again
            ref var row = ref s.Users.RowFor(s.AddText(Utf8(i < 4 ? UserUri(i) : FakeProfileUri)), Authority.Seed, (uint)UserFields.Identity);
            row.Name = s.AddText(Utf8(u == 0 ? "Wavee Listener" : s_artistNames[u - 1]));
            row.Image = s.AddText(Utf8(Cover(u)));
            row.Color = s_userColors[u];
        }

        // ── tracks: the 166-row liked pool, reused (via Wrap) as album and playlist membership ─────────────────────
        for (int i = 0; i < TrackCount; i++)
        {
            ref var row = ref s.Tracks.RowFor(s.AddText(Utf8(TrackUri(i))), Authority.Seed,
                (uint)(TrackFields.Identity | TrackFields.PlayCount | TrackFields.Year | TrackFields.Availability
                     | TrackFields.Audio));
            row.Title = s.AddText(Utf8(s_titles[Wrap(i, s_titles.Length)]));
            row.ArtistLine = s.AddText(Utf8(s_artistNames[Wrap(i, s_artistNames.Length)]));
            row.Image = s.AddText(Utf8(Cover(i)));
            row.AlbumUri = s.AddText(Utf8(AlbumUri(i % AlbumCount)));
            row.DurationMs = 138_000 + (i * 37 % 150) * 1000;
            row.Year = (ushort)(2008 + i % 17);
            row.Tempo = (ushort)((70 + i % 90) * 10);
            row.Camelot = (byte)(1 + Wrap(i, 12));
            row.CamelotColor = s_camelotColors[Wrap(i, 12)];
            row.PlayCount = (uint)(50_000 + i * 977 % 2_000_000);
            row.Flags = i % 6 == 0 ? (uint)TrackFlags.Explicit : 0;
        }

        // ── albums: the four AlbumKinds, cycling every six ─────────────────────────────────────────────────────────
        for (int i = 0; i < AlbumCount; i++)
        {
            var shape = AlbumShape(i);
            ref var row = ref s.Albums.RowFor(s.AddText(Utf8(AlbumUri(i))), Authority.Seed, (uint)AlbumFields.Identity);
            row.Title = s.AddText(Utf8(s_titles[Wrap(i, s_titles.Length)]));
            row.Image = s.AddText(Utf8(Cover(i)));
            row.Year = (ushort)(2008 + i % 17);
            row.TrackCount = shape.Tracks;
            row.Kind = (byte)shape.Kind;
        }

        // ── artists: identity only (name, avatar) — enough for FollowedArtists and a credit line ──────────────────
        for (int i = 0; i < ArtistCount; i++)
        {
            ref var row = ref s.Artists.RowFor(s.AddText(Utf8(ArtistUri(i))), Authority.Seed, (uint)ArtistFields.Identity);
            row.Name = s.AddText(Utf8(s_artistNames[i]));
            row.Image = s.AddText(Utf8(Cover(i + 3)));
        }

        // ── playlists: the rootlist's seven named rows ─────────────────────────────────────────────────────────────
        for (int i = 0; i < PlaylistCount; i++)
        {
            ref var row = ref s.Playlists.RowFor(s.AddText(Utf8(PlaylistUri(i))), Authority.Seed,
                (uint)(PlaylistFields.Identity | PlaylistFields.Capabilities));
            row.Title = s.AddText(Utf8(s_playlistNames[i]));
            row.Image = s.AddText(Utf8(Cover(i + 7)));
            int ownerIndex = i == 0 ? 0 : 1 + Wrap(i, 3);           // the first row is the account's own playlist
            row.OwnerUri = s.AddText(Utf8(UserUri(ownerIndex)));
            row.TrackCount = PlaylistTrackCount(i);
            row.Caps = (byte)(ownerIndex == 0 ? (PlaylistCaps.CanView | PlaylistCaps.CanEditItems
                                                | PlaylistCaps.CanEditMetadata | PlaylistCaps.IsOwner)
                                              : PlaylistCaps.CanView);
        }

        // ── shows: identity only, backing SavedShows ───────────────────────────────────────────────────────────────
        for (int i = 0; i < ShowCount; i++)
        {
            ref var row = ref s.Shows.RowFor(s.AddText(Utf8(ShowUri(i))), Authority.Seed, (uint)ShowFields.Identity);
            row.Title = s.AddText(Utf8(s_showNames[i]));
            row.Image = s.AddText(Utf8(Cover(i + 2)));
            row.Publisher = s.AddText(Utf8("Wavee Podcasts"));
        }
    }

    static int PlaylistTrackCount(int i) => i switch
    {
        0 => 50, 1 => 4, 2 => 22, 3 => 50, 4 => 15, 5 => 30, _ => 50,
    };

    static void SeedMemberships()
    {
        Span<int> targets = stackalloc int[64];
        Span<AlbumTrackEdge> albumPayload = stackalloc AlbumTrackEdge[64];
        Span<PlaylistTrackEdge> playlistPayload = stackalloc PlaylistTrackEdge[64];

        // AlbumTracks: exactly the row count each album's AlbumShape declared, so the header's track count and the
        // tracklist's row count always agree (ch 31 §0.8's "two fixtures must agree with each other" rule).
        for (int a = 0; a < AlbumCount; a++)
        {
            int count = Math.Min(AlbumShape(a).Tracks, targets.Length);
            int start = Wrap(a * 13, TrackCount);
            for (int k = 0; k < count; k++)
            {
                int t = Wrap(start + k, TrackCount);
                targets[k] = ResolveSeedSlot(EntityKind.Track, TrackUri(t));
                albumPayload[k] = new AlbumTrackEdge(1, (ushort)(k + 1));
            }
            int albumSlot = ResolveSeedSlot(EntityKind.Album, AlbumUri(a));
            if (albumSlot == Table.None) continue;
            Current.Edges.AlbumTracks.ReplaceRun(albumSlot, targets[..count], albumPayload[..count]);
        }

        // PlaylistTracks: a deterministic, wrapping slice of the 166-track pool per playlist.
        for (int p = 0; p < PlaylistCount; p++)
        {
            int count = Math.Min(PlaylistTrackCount(p), targets.Length);
            int start = Wrap(p * 23, TrackCount);
            for (int k = 0; k < count; k++)
            {
                int t = Wrap(start + k, TrackCount);
                targets[k] = ResolveSeedSlot(EntityKind.Track, TrackUri(t));
                playlistPayload[k] = new PlaylistTrackEdge(StringId.Empty, 0, Table.None, 0, 0, 0, 0);
            }
            int playlistSlot = ResolveSeedSlot(EntityKind.Playlist, PlaylistUri(p));
            if (playlistSlot == Table.None) continue;
            Current.Edges.PlaylistTracks.ReplaceRun(playlistSlot, targets[..count], playlistPayload[..count]);
        }
    }

    static void SeedLibrary(User me, long now0)
    {
        // Liked: 166 tracks, newest first, AddedAt spread over ~332 days (ch 31 §2 W16's formula) so the week-spark
        // and "since" surfaces have real evidence once they exist.
        Span<int> likedSlots = new int[TrackCount];
        Span<LibraryEdge> likedPayload = new LibraryEdge[TrackCount];
        for (int i = 0; i < TrackCount; i++)
        {
            likedSlots[i] = ResolveSeedSlot(EntityKind.Track, TrackUri(i));
            long addedAt = now0 - (i * 2L * 86_400 + i % 5 * 86_400);
            likedPayload[i] = new LibraryEdge((int)addedAt, 0);
        }
        me.Replace(LibraryEdgeKind.Liked, likedSlots, likedPayload);

        // SavedAlbums (13), FollowedArtists (12), SavedShows (8) — the library's other three sets.
        Span<int> albumSlots = new int[AlbumCount];
        Span<LibraryEdge> albumPayload = new LibraryEdge[AlbumCount];
        for (int i = 0; i < AlbumCount; i++)
        {
            albumSlots[i] = ResolveSeedSlot(EntityKind.Album, AlbumUri(i));
            albumPayload[i] = new LibraryEdge((int)(now0 - i * 3L * 86_400), 0);
        }
        me.Replace(LibraryEdgeKind.SavedAlbums, albumSlots, albumPayload);

        Span<int> artistSlots = new int[ArtistCount];
        Span<LibraryEdge> artistPayload = new LibraryEdge[ArtistCount];
        for (int i = 0; i < ArtistCount; i++)
        {
            artistSlots[i] = ResolveSeedSlot(EntityKind.Artist, ArtistUri(i));
            artistPayload[i] = new LibraryEdge((int)(now0 - i * 5L * 86_400), 0);
        }
        me.Replace(LibraryEdgeKind.FollowedArtists, artistSlots, artistPayload);

        Span<int> showSlots = new int[ShowCount];
        Span<LibraryEdge> showPayload = new LibraryEdge[ShowCount];
        for (int i = 0; i < ShowCount; i++)
        {
            showSlots[i] = ResolveSeedSlot(EntityKind.Show, ShowUri(i));
            showPayload[i] = new LibraryEdge((int)(now0 - i * 7L * 86_400), 0);
        }
        me.Replace(LibraryEdgeKind.SavedShows, showSlots, showPayload);

        // Pins (5): playlists only. `LibraryEdge` carries no kind bit (User.cs:227-234's own note — a pin's target
        // slot is ambiguous across tables until that lands), so this cut pins one kind rather than guess a shape a
        // later batch would have to unpick.
        Span<int> pinTargets = stackalloc int[5];
        Span<LibraryEdge> pinPayload = stackalloc LibraryEdge[5];
        int[] pinnedPlaylists = [0, 1, 2, 4, 6];
        for (int i = 0; i < pinnedPlaylists.Length; i++)
        {
            pinTargets[i] = ResolveSeedSlot(EntityKind.Playlist, PlaylistUri(pinnedPlaylists[i]));
            pinPayload[i] = new LibraryEdge((int)(now0 - i * 86_400), 0);
        }
        me.Replace(LibraryEdgeKind.Pins, pinTargets, pinPayload);
    }

    /// <summary>The rootlist fixtures a mount stages (`mount rootlist=`): <c>base</c> (the seed's, <see cref="SeedRootlist"/>) or <c>long</c> (the seed's,
    /// then the forty editorial playlists and the four owned extras: 52 playlists, the playlists pivot's "many" and the jump layer's long list).</summary>
    public static readonly string[] RootlistFixtures = ["base", "long"];

    /// <summary>The rootlist fixture the account holds now.</summary>
    public static string RootlistFixture { get; private set; } = "base";

    /// <summary>Re-seed the account's rootlist from the named fixture. False for an unknown name or no account row. A no-op when it already holds it.</summary>
    public static bool StageRootlistFixture(string name)
    {
        if (Array.IndexOf(RootlistFixtures, name) < 0) return false;
        if (name == RootlistFixture) return true;
        if (Current.MeSlot == Table.None) return false;
        var me = new User(Current.MeSlot);
        long now0 = Platform.Clock.SeedEpoch;
        if (name == "long") SeedLongRootlist(me, now0);
        else SeedRootlist(me, now0);
        RootlistFixture = name;
        Current.PublishAll();
        return true;
    }

    /// <summary>The long rootlist: the seed's twelve entries, then hp0-hp39 and the owned extras plx0, plx1, plx5 and plx6, a day apart.</summary>
    static void SeedLongRootlist(User me, long now0)
    {
        const int Extra = CatalogueCount + 4;
        var targets = new int[12 + Extra];
        var payload = new RootlistEdge[12 + Extra];
        int n = 0;
        void Entry(string uri, int depth, int ageDays)
        {
            targets[n] = ResolveSeedSlot(EntityKind.Playlist, uri);
            payload[n] = new RootlistEdge((ushort)n, (byte)depth, (byte)RootlistKind.Item, StringId.Empty, (int)(now0 - ageDays * 86_400));
            n++;
        }
        void Folder(string name, int depth, bool start)
        {
            StringId folderName = default;
            if (start) RetainText(ref folderName, Intern(Utf8(name)));
            targets[n] = Table.None;
            payload[n] = new RootlistEdge((ushort)n, (byte)depth, (byte)(start ? RootlistKind.FolderStart : RootlistKind.FolderEnd), folderName, 0);
            n++;
        }
        Entry(PlaylistUri(0), 0, 0);
        Entry(PlaylistUri(1), 0, 1);
        Folder(s_folderNames[0], 0, true);
        Entry(PlaylistUri(2), 1, 2);
        Folder(s_folderNames[1], 1, true);
        Entry(PlaylistUri(3), 2, 3);
        Folder("", 1, false);
        Entry(PlaylistUri(4), 1, 4);
        Folder("", 0, false);
        Entry(PlaylistUri(5), 0, 5);
        Entry(PlaylistUri(6), 0, 6);
        Entry(LibrarySeed.DjUri, 0, 7);
        for (int i = 0; i < CatalogueCount; i++) Entry(CatalogueUri(i), 0, 8 + i);
        foreach (int k in (ReadOnlySpan<int>)[0, 1, 5, 6]) Entry(LibrarySeed.ExtraUri(k), 0, 48 + k);
        me.ReplaceRootlist(targets.AsSpan(0, n), payload.AsSpan(0, n));
    }

    /// <summary>The rootlist: seven playlists with a folder inside a folder (ch 31 §2 W13's shape), then the AI DJ's list as a real
    /// account's rootlist carries it (Spotify's, under "made for you") — <c>pl0, pl1, [Cafe &amp; chill: pl2, [Late night: pl3], pl4], pl5,
    /// pl6, pldj</c>.</summary>
    static void SeedRootlist(User me, long now0)
    {
        // Arrays, not stackalloc spans: the local functions below capture them, and a ref local cannot be captured.
        // The seed runs once per fake boot, so the two small arrays are not on any hot path.
        var targets = new int[12];
        var payload = new RootlistEdge[12];
        int n = 0;

        Item(0, 0);
        Item(1, 0);
        FolderStart(s_folderNames[0], 0);
        Item(2, 1);
        FolderStart(s_folderNames[1], 1);
        Item(3, 2);
        FolderEnd(1);
        Item(4, 1);
        FolderEnd(0);
        Item(5, 0);
        Item(6, 0);
        Entry(LibrarySeed.DjUri, 0, 7);

        me.ReplaceRootlist(targets.AsSpan(0, n), payload.AsSpan(0, n));

        void Item(int playlistIndex, int depth) => Entry(PlaylistUri(playlistIndex), depth, playlistIndex);

        void Entry(string uri, int depth, int ageDays)
        {
            targets[n] = ResolveSeedSlot(EntityKind.Playlist, uri);
            payload[n] = new RootlistEdge((ushort)n, (byte)depth, (byte)RootlistKind.Item, StringId.Empty,
                (int)(now0 - ageDays * 86_400));
            n++;
        }

        void FolderStart(string name, int depth)
        {
            StringId folderName = default;
            RetainText(ref folderName, Intern(Utf8(name)));
            targets[n] = Table.None;
            payload[n] = new RootlistEdge((ushort)n, (byte)depth, (byte)RootlistKind.FolderStart, folderName, 0);
            n++;
        }

        void FolderEnd(int depth)
        {
            targets[n] = Table.None;
            payload[n] = new RootlistEdge((ushort)n, (byte)depth, (byte)RootlistKind.FolderEnd, StringId.Empty, 0);
            n++;
        }
    }

    // ── the default queue (ch 31 §3.1 "default queue", §7.1 row 56; 0.2.9 FakeData.DefaultQueue, owner Q) ────────────

    /// <summary>Rows in the default queue: one on the deck, three the user queued, five from the context, three autoplay.</summary>
    public const int QueueSeedRows = 12;

    /// <summary>The first item id the seed stamps. A LITERAL, not a mint: every value here is a pure function of its
    /// fixture index (ch 31 §7.2 rule A), and the queue's local mint carries the top bit, so the two never meet.</summary>
    public const ulong QueueSeedFirstItemId = 0xFA4E_0001UL;

    /// <summary>The default queue (1 + 3 + 8, the last three autoplay), written through the queue's own whole-list write —
    /// the same <c>Queue.Replace</c> a context load lands through — so the rail's queue panel, the stage pane, the NPV
    /// "Next up" and the sidebar's queue feed render a loaded state before anything plays. The rows are tracks the seed
    /// already committed; a later context load replaces them.</summary>
    static void SeedQueue()
    {
        Span<EntityRef> refs = stackalloc EntityRef[QueueSeedRows];
        Span<QueueEdge> rows = stackalloc QueueEdge[QueueSeedRows];
        for (int i = 0; i < QueueSeedRows; i++)
        {
            refs[i] = new EntityRef(EntityKind.Track, ResolveSeedSlot(EntityKind.Track, TrackUri(20 + i * 7)));
            (QueueBucket bucket, QueueProvider provider) = i switch
            {
                0 => (QueueBucket.NowPlaying, QueueProvider.Context),
                <= 3 => (QueueBucket.UserQueue, QueueProvider.Queue),
                <= 8 => (QueueBucket.NextUp, QueueProvider.Context),
                _ => (QueueBucket.NextUp, QueueProvider.Autoplay),
            };
            rows[i] = new QueueEdge(QueueSeedFirstItemId + (ulong)i, (byte)provider, (byte)bucket);
        }
        Queue.Replace(refs, rows);
    }

    static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    /// <summary>Resolve an already-committed uri to its slot — the same factories <see cref="Track(EntityUri)"/> etc.
    /// use for a deep link or a route, kept in one place so every membership builder above spells the resolve the
    /// same way. Allocates nothing new: the row was already committed by <see cref="SeedRows"/> under this exact
    /// uri text, so the factory's own "allocate if unseen" path never fires here.</summary>
    static int ResolveSeedSlot(EntityKind kind, string uri)
    {
        var id = EntityUri.Parse(uri.AsSpan());
        return kind switch
        {
            EntityKind.Track => Track(id).Slot,
            EntityKind.Album => Album(id).Slot,
            EntityKind.Artist => Artist(id).Slot,
            EntityKind.Playlist => Playlist(id).Slot,
            EntityKind.Show => Show(id).Slot,
            EntityKind.Episode => Episode(id).Slot,
            EntityKind.User => User(id).Slot,
            _ => Table.None,
        };
    }
}
