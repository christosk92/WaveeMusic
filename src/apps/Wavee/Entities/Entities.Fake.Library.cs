// ── Entities/Entities.Fake.Library.cs ──────────────────────────────────────────────────────────────────────────────
// SEED-SURFACES for owner O — the playlist page (every header/notice/tuning/chart/daylist arm), Local Files, the Liked
// facts' descriptors and credits, and the curated chip set (`SeedLibrarySurfaces`, the WP-5.O contract §5)
//
// Role: CORE
// Owner: O (Wave 5, stream B of WP-5.O)
// Wave: 5
// Budget: ~650 lines
// Spec: ch 31 §0, §2 W7/W8/W11/W16, §3.1, §7.1 rows 1/3/6-8/10-14/19-25, §7.2, §7.3 · ch 06 §7 · ch 07 §7 · the WP-5.O
//   contract §5 (fixtures U1 · P0-P6 · X0-X5 · L0 · T0 · T1 · C0)
//
// THE SAME RULES AS `Entities.Fake.cs` (ch 31 §0.1-§0.3, §7.2): rows go through `Staging` + `Commit` at `Authority.Seed`,
// relations through the handle writers (`Playlist.ApplyMembership` / `Apply` / `SetNotice` / `SettleCreate` /
// `ApplyTuning` / `ApplyRecommendations`, `User.SetContentFilters`) or an edge table's whole-run write; every value is a
// pure function of a fixture index and `now0` (UNIX seconds); no `Random`, no clock, no `string.GetHashCode`; nothing
// publishes — `SeedFake` publishes once.
//
// THIS PARTIAL RUNS AFTER THE BASE SEED, THE ALBUM SEED (M) AND THE ARTIST SEED (N), BEFORE THE HOME SEED (P). Two
// relations can therefore already be written when it runs, and it never clobbers either:
//   · TrackArtists (T1) — written ONLY for a pool track whose run is still Unknown (M credits every pool track today, so
//     T1 is the fallback for a build without M's seed);
//   · TrackTags (T0) — an Unknown run gets the 0.2.9 descriptor cycle; a KNOWN one-descriptor run on 1-in-3 rows gains
//     the SECOND descriptor ("Chill", the seventh concept C0's curated set is evidenced by). The primary is never touched.
//
// THE CLOCK (reported): `Platform.Clock.FixedSeedEpoch` is in the past against the wall clock `Entities.Now` follows, so a
// `now0 + …` instant (the daylist rollover) reads expired at launch under the fixed epoch and live under `--live-clock`.
// The contract's offsets are kept verbatim; the album seed's "+730 d" dodge is not copied onto a 4-hour window.

using System.Globalization;
using FluentGpu.Foundation;

namespace Wavee;

public static partial class Entities
{
    static partial void SeedLibrarySurfaces(long now0) => LibrarySeed.Run(now0);

    // ── the fake Tune (Spotify.PlaylistEdits.Tune under --fake) ─────────────────────────────────────────────────────────────────
    // There is no account to POST /signals with, so the seed's tunable mix rebuilds itself the way the reply would: after the reply's
    // flight (wall clock, as the fake catalogue answers), a choice swaps the list for other seed tracks (the seed song stays first) and
    // lights that choice; the reset puts the seed's own list back, untuned.

    /// <summary>The wall-clock flight of a fake Tune reply: long enough that the strip's working state shows.</summary>
    const int FakeTuneMs = 700;

    /// <summary>Each tuned playlist's seed list, kept at its first tune, for the reset.</summary>
    static readonly Dictionary<int, int[]> s_fakeTuneSeed = [];

    /// <summary>Rebuild the fake mix <paramref name="p"/> toward <paramref name="identifier"/> (a choice, or the reset) after
    /// <see cref="FakeTuneMs"/>; <paramref name="settled"/> hears whether it landed. UI THREAD in and out.</summary>
    internal static void FakeTune(global::Wavee.Playlist p, string identifier, Action<bool>? settled)
    {
        if (!p.IsValid || identifier.Length == 0) { settled?.Invoke(false); return; }
        int slot = p.Slot;
        var scope = Current;
        _ = System.Threading.Tasks.Task.Delay(FakeTuneMs).ContinueWith(_ => Spotify.Post(() =>
        {
            if (!ReferenceEquals(scope, Current)) return;
            settled?.Invoke(ApplyFakeTune(new global::Wavee.Playlist(slot), identifier));
        }), System.Threading.Tasks.TaskScheduler.Default);
    }

    static bool ApplyFakeTune(global::Wavee.Playlist p, string identifier)
    {
        if (!p.IsValid) return false;
        // Copied out first: the options run is replaced by the write below (the Edges.cs span rule).
        var options = p.TuningOptions.ToArray();
        int choice = -1;
        bool reset = false;
        for (int i = 0; i < options.Length; i++)
        {
            if (Strings.Resolve(options[i].Identifier) != identifier) continue;
            if ((TuningOptionKind)options[i].Kind == TuningOptionKind.Reset) reset = true; else choice = i;
            break;
        }
        if (choice < 0 && !reset) return false;
        if (!s_fakeTuneSeed.TryGetValue(p.Slot, out var seed)) s_fakeTuneSeed[p.Slot] = seed = p.TrackSlots.ToArray();
        var targets = new int[seed.Length];
        if (reset || seed.Length == 0) seed.CopyTo(targets, 0);
        else
        {
            targets[0] = seed[0];
            for (int k = 1; k < targets.Length; k++)
            {
                int slot = ResolveSeedSlot(EntityKind.Track, TrackUri(FakeTunePoolStart + (k * 7 + choice * 13) % FakeTunePool));
                targets[k] = slot > Table.None ? slot : seed[k];
            }
        }
        p.ApplyMembership(targets, default);
        p.Refold();
        p.ApplyTuning(options, reset ? StringId.Empty : options[choice].Identifier, 0u);
        Current.PublishAll();
        return true;
    }

    /// <summary>Where a fake tune draws its tracks from: a run of the liked seed past the mixes' own.</summary>
    const int FakeTunePoolStart = 40, FakeTunePool = 100;

    /// <summary>Owner O's seed, namespaced so its helpers cannot collide with the other owners' seed partials. Inside it
    /// <c>Track</c>, <c>Playlist</c>, <c>User</c> … are Entities' FACTORY METHODS, so the handle types are spelled
    /// <c>global::Wavee.*</c>.</summary>
    internal static partial class LibrarySeed
    {
        // ── fixture constants (the WP-5.O contract §5) ─────────────────────────────────────────────────────────────

        public const string SpotifyUserUri = "spotify:user:spotify";
        public const string LocalUserUri = "spotify:user:local";
        public const int ExtraCount = 8;             // plx0-plx7
        public const int LocalCount = 14;            // ch 31 §3.1 "local tracks"
        public const int RecommendationCount = 24;   // X0
        public const int ChartNewEntries = 7;        // P4
        public const long ChartAgeSeconds = 7200;    // P4: "Updated 2 hours ago"
        public const int SavesP0 = 18_700_000;
        public const uint DaylistAccent = 0xFF6B3FA0;
        const long Hour = 3600;

        /// <summary>The chart delta bytes as <c>Spotify.Decode.ChartStatus</c> writes them.</summary>
        public const byte ChartEqual = 1, ChartUp = 2, ChartDown = 3, ChartNew = 4;

        public static string ExtraUri(int k) => "spotify:playlist:plx" + Wrap(k, ExtraCount).ToString(CultureInfo.InvariantCulture);
        public static string LocalTrackUri(int i) => "wavee:local:track:" + Wrap(i, LocalCount).ToString(CultureInfo.InvariantCulture);
        static string EpisodeRowUri(int k) => "spotify:episode:plxep" + Wrap(k, 3).ToString(CultureInfo.InvariantCulture);

        static readonly string[] s_extraTitles = ["My Playlist #7", "Cafe Mosaic", "Deleted Mix", "Private Share", "My Playlist #8", "Mixed Bag",
                                                  "Region Check", "Top Songs Recap"];

        /// <summary>0.2.9 <c>FakeData.LocalSeed</c> (:344-351): the titles, and (#240 P1a) the tags a file would carry. Rows 4 and 8
        /// are untagged (no artist, no album: the shape of a file named after its title); row 10 credits two artists.</summary>
        static readonly string[] s_localTitles =
        [
            "Sunset Boulevard", "Paper Planes", "Northern Lights", "Coastline", "Old Cassette", "Rainy Window", "First Snow",
            "Long Drive Home", "Attic Tapes", "Quiet Hours", "Garden Path", "Backroads", "Harbor Lights", "Morning Pages",
        ];

        static readonly string[] s_localArtists =
        [
            "Mara Lind", "Otto Vale", "Mara Lind", "June Harbor", "", "Silas Reed", "Nova Field",
            "Otto Vale", "", "Ellis Grey", "June Harbor, Silas Reed", "Nova Field", "June Harbor", "Ellis Grey",
        ];

        static readonly string[] s_localAlbums =
        [
            "Small Rooms", "Low Tide", "Small Rooms", "Coastal Hours", "", "Low Tide", "Winter Field Notes",
            "Low Tide", "", "Kitchen Radio", "Coastal Hours", "Winter Field Notes", "Coastal Hours", "Kitchen Radio",
        ];

        /// <summary>The fake local track's length: 2:30 to 4:49.</summary>
        static int LocalDurationMs(int i) => 150_000 + (i * 41 % 140) * 1000;

        /// <summary>#240 P1a fixtures: three <c>spotify:local:</c> items at the end of X5 — one names fake local track 3 exactly
        /// (artist, album, title, its truncated seconds), one names no file Wavee has, one has an empty artist and album (an
        /// untagged file in the official client).</summary>
        public static readonly string[] LocalItemUris =
        [
            "spotify:local:June+Harbor:Coastal+Hours:Coastline:" + (LocalDurationMs(3) / 1000).ToString(CultureInfo.InvariantCulture),
            "spotify:local:Rhea+Moss:Night+Ferry:Lanterns+%28Live%29:201",
            "spotify:local:::Voice+Memo+12:47",
        ];

        /// <summary>0.2.9 <c>FakeData.Descriptors</c> (:63), primary-first, cycling.</summary>
        public static readonly string[] Descriptors = ["Pop", "Dance", "Indie", "Hip Hop", "Rock", "Electronic"];
        public const string SecondDescriptor = "Chill";

        /// <summary>C0: eight curated chips in SERVER order — seven evidenced by T0's descriptors, "Jazz" by nothing, placed
        /// mid-set so the evidence ordering has something to move.</summary>
        public static readonly string[] ChipTitles = ["Pop", "Dance", "Jazz", "Indie", "Hip Hop", "Chill", "Rock", "Electronic"];
        public static readonly string[] ChipTokens = ["pop", "dance", "jazz", "indie", "hip-hop", "chill", "rock", "electronic"];

        static readonly string[] s_episodeTitles = ["The Build Trap", "Latency, Honestly", "On Craft"];   // FakeData.cs:380

        // ch 06 W24's session-control vocabulary (0.2.9 PlaylistSignalsTests' identifiers).
        const string TuneDiscovery = "session_control_display$mix$more_discovery";
        const string TuneSoftPop = "session_control_display$mix$soft_pop:nl_genre";
        const string TuneEnergy = "session_control_display$mix$more_energy";
        const string TuneReset = "session-control-reset";

        const string P0Description =
            "Soft vocals, warm guitars and a few surprises for a slow Saturday morning. Start with "
            + "<a href=\"spotify:artist:ar1\">Alex Rivers</a> and let the rest drift in while the coffee is still hot — "
            + "updated whenever something new sounds like a window seat on a rainy afternoon.";

        /// <summary>Owner caps of the account's own playlists.</summary>
        const byte OwnerCaps = (byte)(PlaylistCaps.CanView | PlaylistCaps.CanEditItems | PlaylistCaps.CanEditMetadata | PlaylistCaps.IsOwner);

        public static void Run(long now0)
        {
            var s = Staging.Rent();
            try
            {
                StageUsers(s);
                StageCorePlaylists(s, now0);
                StageExtras(s);
                StageAvailability(s, now0);
                StageLocal(s);
                StageMix(s);
                StageDj(s);
                StageTrackKnowns(s);
                StageQAlbums(s);
                Commit(s);
            }
            finally
            {
                Staging.Return(s);
            }

            LandCoreMemberships(now0);
            LandTuning();
            LandExtras(now0);
            LandLocal();
            LandMix(now0);
            LandDj();
            LandTags();
            LandCredits();
            LandContentFilters();
            LandQAlbums();
            ExtendSavedAlbums(now0);
        }

        static TextRef Text(Staging s, string value) => value.Length == 0 ? default : s.AddText(Utf8(value));

        // ══ 1. ROWS ════════════════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>U1: the editorial owner and the local owner.</summary>
        static void StageUsers(Staging s)
        {
            ref var spotify = ref s.Users.RowFor(Text(s, SpotifyUserUri), Authority.Seed, (uint)UserFields.Identity);
            spotify.Name = Text(s, "Spotify");
            ref var local = ref s.Users.RowFor(Text(s, LocalUserUri), Authority.Seed, (uint)UserFields.Identity);
            local.Name = Text(s, "On this device");
        }

        /// <summary>Re-states one base playlist's Identity group at the same rung (every Identity column is written, so the
        /// base values are restated verbatim where the fixture does not change them).</summary>
        static ref StagedPlaylist Restate(Staging s, int i, PlaylistFields groups, string ownerUri)
        {
            ref var row = ref s.Playlists.RowFor(Text(s, PlaylistUri(i)), Authority.Seed, (uint)(PlaylistFields.Identity | groups));
            row.Title = Text(s, s_playlistNames[Wrap(i, PlaylistCount)]);
            row.Image = Text(s, Cover(i + 7));
            row.OwnerUri = Text(s, ownerUri);
            row.TrackCount = PlaylistTrackCount(i);
            return ref row;
        }

        /// <summary>P0-P6: the seven base playlists, each one playlist-page arm.</summary>
        static void StageCorePlaylists(Staging s, long now0)
        {
            // P0 — the account's own: long description with a link, public, a compact save count.
            ref var p0 = ref Restate(s, 0, PlaylistFields.Capabilities | PlaylistFields.Visibility | PlaylistFields.Saves, UserUri(0));
            p0.Description = Text(s, P0Description);
            p0.Caps = OwnerCaps;
            p0.PermissionRevision = Text(s, "5eed0000");
            p0.Flags = (uint)PlaylistFlags.Public;
            p0.FlagsMask = (uint)PlaylistFlags.Public;
            p0.Saves = SavesP0;

            // P1 — collaborative, owned by alex; the account may edit rows.
            ref var p1 = ref Restate(s, 1, PlaylistFields.Capabilities, UserUri(2));
            p1.Caps = (byte)(PlaylistCaps.CanView | PlaylistCaps.CanEditItems | PlaylistCaps.IsCollaborative);

            // P2 — a followed editorial list: no dates, no adders.
            ref var p2 = ref Restate(s, 2, PlaylistFields.Capabilities | PlaylistFields.Format, SpotifyUserUri);
            p2.Caps = (byte)PlaylistCaps.CanView;
            p2.Format = (byte)PlaylistFormat.Editorial;

            // P3 — the daylist: the rollover window and its payload accent.
            ref var p3 = ref Restate(s, 3, PlaylistFields.Capabilities | PlaylistFields.Format | PlaylistFields.Daylist | PlaylistFields.Accent, SpotifyUserUri);
            p3.Caps = (byte)PlaylistCaps.CanView;
            p3.Format = (byte)PlaylistFormat.Daylist;
            p3.DaylistExpiresAt = (int)(now0 + 4 * Hour + 37 * 60);
            p3.DaylistCreatedAt = (int)(now0 - 3 * Hour - 23 * 60);
            p3.Accent = DaylistAccent;

            // P4 — the chart: the caption facts (the deltas ride the membership).
            ref var p4 = ref Restate(s, 4, PlaylistFields.Capabilities | PlaylistFields.Format | PlaylistFields.Chart, SpotifyUserUri);
            p4.Caps = (byte)PlaylistCaps.CanView;
            p4.Format = (byte)PlaylistFormat.Chart;
            p4.ChartNewEntries = ChartNewEntries;
            p4.ChartUpdatedAt = (int)(now0 - ChartAgeSeconds);
            p4.ChartRankType = Text(s, "weekly");

            // P5 / P6 — the two tunable mixes (their options land through ApplyTuning below).
            // P5 is also the personalised "made for you" mix's capability grant: Spotify owns it and grants the listener permission
            // administration (the owner's Comforting Mix, 2026-11-07). It is not the account's own: Save shows (Playlist.IsOwnPlaylist).
            ref var p5 = ref Restate(s, 5, PlaylistFields.Capabilities | PlaylistFields.Format, SpotifyUserUri);
            p5.Caps = (byte)(PlaylistCaps.CanView | PlaylistCaps.CanAdministratePermissions);
            p5.Format = (byte)PlaylistFormat.DailyMix;
            ref var p6 = ref Restate(s, 6, PlaylistFields.Capabilities | PlaylistFields.Format, SpotifyUserUri);
            p6.Caps = (byte)PlaylistCaps.CanView;
            p6.Format = (byte)PlaylistFormat.InspiredByMix;
        }

        static int ExtraRows(int k) => k switch { 0 => 0, 1 => 12, 2 => 10, 3 => 8, 4 => 0, 6 => AvailabilityRows.Length, 7 => RecapRows, _ => 20 + LocalItemCount };

        /// <summary>X5's trailing <c>spotify:local:</c> items (<see cref="LocalItemUris"/>).</summary>
        const int LocalItemCount = 3;

        // ── X6: the availability verdicts (track-availability-region) ─────────────────────────────────────────────────

        /// <summary>What one X6 row is: a plain pool track that plays, or a row of its own carrying one verdict.</summary>
        enum Verdict : byte { Plays, Relinked, Region, Premium, NotYetOut, Withdrawn }

        /// <summary>X6 "Region Check", modelled on a real 13-row list in one market (rows 2, 3, 9, 11 and 13 region-locked with no
        /// alternative, four rows relinked to an alternative that plays), then the three verdicts that list lacked: Premium only, not
        /// out yet, withdrawn with no reason. Row 12 repeats row 1's id.</summary>
        static readonly Verdict[] AvailabilityRows =
        [
            Verdict.Relinked, Verdict.Region, Verdict.Region, Verdict.Plays, Verdict.Plays, Verdict.Relinked, Verdict.Relinked,
            Verdict.Plays, Verdict.Region, Verdict.Plays, Verdict.Region, Verdict.Relinked, Verdict.Region,
            Verdict.Premium, Verdict.NotYetOut, Verdict.Withdrawn,
        ];

        /// <summary>The pool track whose face X6 row <paramref name="k"/> wears (row 12 is row 1 again).</summary>
        static int AvailabilityPool(int k) => 140 + (k == 12 ? 1 : k);

        /// <summary>X6 row <paramref name="k"/>'s id: the pool track itself when it simply plays, else a row of its own.</summary>
        static string AvailabilityUri(int k)
            => AvailabilityRows[k] == Verdict.Plays ? TrackUri(AvailabilityPool(k))
             : "spotify:track:avr" + AvailabilityPool(k).ToString(CultureInfo.InvariantCulture);

        /// <summary>X6's own rows, each wearing its pool track's face (title, credit, cover, album, length) with a TRACK_V4-shaped
        /// verdict (Spotify.Decode.TrackV4): every row ruled with a release instant two years back (the bit that heals once the
        /// instant passes), the relinked ones pointing at their canonical, the withheld ones adding their reason bit, the
        /// not-yet-out one dated 400 days ahead, the withdrawn one with no instant at all (an envelope's terminal answer).</summary>
        static void StageAvailability(Staging s, long now0)
        {
            const long Day = 86_400;
            for (int k = 0; k < AvailabilityRows.Length; k++)
            {
                Verdict v = AvailabilityRows[k];
                if (v == Verdict.Plays || k == 12) continue;
                int i = AvailabilityPool(k);
                uint groups = (uint)(TrackFields.Row | TrackFields.Year);
                if (v == Verdict.Relinked) groups |= (uint)TrackFields.Canonical;
                var id = new StagedId(Text(s, AvailabilityUri(k)));
                ref var row = ref s.Tracks.RowFor(id, Authority.Seed, groups);
                row.Title = Text(s, s_titles[Wrap(i, s_titles.Length)]);
                row.ArtistLine = Text(s, s_artistNames[Wrap(i, s_artistNames.Length)]);
                row.Image = Text(s, Cover(i));
                row.AlbumUri = Text(s, AlbumUri(i % AlbumCount));
                row.DurationMs = 138_000 + (i * 37 % 150) * 1000;
                row.Year = (ushort)(2008 + i % 17);
                if (v == Verdict.Relinked)
                {
                    row.CanonicalUri = Text(s, TrackUri(i));
                    row.PlayCount = (uint)(50_000 + i * 977 % 2_000_000);
                }
                row.AvailableAt = v switch
                {
                    Verdict.NotYetOut => (int)(now0 + 400 * Day),
                    Verdict.Withdrawn => 0,
                    _ => (int)(now0 - 730 * Day),
                };
                row.Flags = (uint)TrackFlags.Unavailable | v switch
                {
                    Verdict.Region => (uint)TrackFlags.RegionLocked,
                    Verdict.Premium => (uint)TrackFlags.PremiumOnly,
                    _ => 0u,
                };
                var credits = s.Run(Relation.TrackArtists);
                credits.Add(new StagedId(Text(s, ArtistUri(Wrap(i, s_artistNames.Length)))));
                credits.End(in id);
            }
        }

        /// <summary>X0-X6: the arms no base playlist reaches — reachable by route (<c>pl:spotify:playlist:plxN</c>), not in
        /// the sidebar tree (the base rootlist's seven items are a pinned count).</summary>
        static void StageExtras(Staging s)
        {
            for (int k = 0; k < ExtraCount; k++)
            {
                uint groups = (uint)(PlaylistFields.Identity | PlaylistFields.Capabilities);
                if (k is 0 or 1 or 4 or 5) groups |= (uint)PlaylistFields.Visibility;
                if (k == 7) groups |= (uint)PlaylistFields.Chart;   // the chips ride the Chart group's answer
                ref var row = ref s.Playlists.RowFor(Text(s, ExtraUri(k)), Authority.Seed, groups);
                row.Title = Text(s, s_extraTitles[k]);
                row.TrackCount = ExtraRows(k);
                switch (k)
                {
                    case 0:   // X0 — owned, editable, EMPTY: the recommendations arm
                    case 4:   // X4 — owned, the create that failed
                        row.OwnerUri = Text(s, UserUri(0));
                        row.Caps = OwnerCaps;
                        break;
                    case 1:   // X1 — owned, Image KNOWN-EMPTY: the mosaic of its 12 rows' album covers
                        row.OwnerUri = Text(s, UserUri(0));
                        row.Caps = OwnerCaps;
                        break;
                    case 2:   // X2 — followed, deleted by its owner (a latching tombstone)
                        row.Image = Text(s, Cover(3));
                        row.OwnerUri = Text(s, UserUri(3));
                        row.Caps = (byte)PlaylistCaps.CanView;
                        row.Flags = (uint)PlaylistFlags.DeletedByOwner;
                        row.FlagsMask = (uint)PlaylistFlags.DeletedByOwner;
                        break;
                    case 3:   // X3 — capabilities KNOWN and CanView false: access revoked
                        row.Image = Text(s, Cover(5));
                        row.OwnerUri = Text(s, UserUri(1));
                        row.Caps = 0;
                        break;
                    case 7:   // X7 — a year-in-review list: per-row plays and notes, and its own filter chips (LandRecap)
                        row.Image = Text(s, Cover(9));
                        row.OwnerUri = Text(s, SpotifyUserUri);
                        row.Caps = (byte)PlaylistCaps.CanView;
                        row.Description = Text(s, "The songs you played most this year.");
                        row.FilterPills = Text(s, RecapPills(null));
                        break;
                    case 6:   // X6 — owned: every availability verdict a catalog row can carry (StageAvailability)
                        row.Image = Text(s, Cover(8));
                        row.OwnerUri = Text(s, UserUri(0));
                        row.Caps = OwnerCaps;
                        break;
                    default:  // X5 — owned, mixed tracks and episodes
                        row.Image = Text(s, Cover(6));
                        row.OwnerUri = Text(s, UserUri(0));
                        row.Caps = OwnerCaps;
                        break;
                }
                if ((groups & (uint)PlaylistFields.Visibility) != 0)
                {
                    row.Flags |= (uint)PlaylistFlags.Public;
                    row.FlagsMask |= (uint)PlaylistFlags.Public;
                }
            }

            // X5's three episodes: real Episode-table rows (plan §3.1, ledger row 12) — a playlist member's own
            // Kind (PlaylistItemKind, set where the membership lands in LandExtras below) is what says the target
            // slot indexes Episodes rather than Tracks, never a flag on the row itself. Linked to show 0 ("The Wavee
            // Debrief", already staged by the base seed's own show loop, which runs before this partial).
            for (int k = 0; k < 3; k++)
            {
                ref var ep = ref s.Episodes.RowFor(Text(s, EpisodeRowUri(k)), Authority.Seed, (uint)EpisodeFields.Identity);
                ep.Title = Text(s, s_episodeTitles[k]);
                ep.Image = Text(s, Cover(k + 2));
                ep.DurationMs = (22 + (k * 13) % 50) * 60_000;
                ep.ShowUri = Text(s, ShowUri(0));
            }
        }

        /// <summary>L0: the imported-files playlist and its fourteen local rows (ch 31 W11).</summary>
        static void StageLocal(Staging s)
        {
            ref var header = ref s.Playlists.RowFor(Text(s, global::Wavee.Playlist.LocalFilesUri), Authority.Seed,
                (uint)(PlaylistFields.Identity | PlaylistFields.Capabilities));
            header.Title = Text(s, "Local Files");
            header.Description = Text(s, "Music imported from this computer.");
            header.OwnerUri = Text(s, LocalUserUri);
            header.TrackCount = LocalCount;
            header.Caps = OwnerCaps;

            for (int i = 0; i < LocalCount; i++)
            {
                ref var row = ref s.Tracks.RowFor(Text(s, LocalTrackUri(i)), Authority.Seed,
                    (uint)(TrackFields.Identity | TrackFields.Availability));
                row.Title = Text(s, s_localTitles[i]);
                row.ArtistLine = Text(s, s_localArtists[i]);
                row.DurationMs = LocalDurationMs(i);
                // Availability stated, not defaulted: a playable-only filter must not hide the local library (FakeData.cs:364).
                row.Flags = (uint)TrackFlags.Local;
                global::Wavee.Playlist.NoteLocalNames(LocalTrackUri(i), s_localArtists[i], s_localAlbums[i]);
            }

            // The playlist's local items: each row's face is its own uri (Track.LocalUri.cs), as a real list landing stages it. The
            // fake answers no metadata ask for a spotify:local: id (the wire answers 404 and ends the ask), so the row also states its
            // credits as known: otherwise a theme that reveals a row with its credits would hold it on its skeleton for good.
            foreach (string uri in LocalItemUris)
            {
                int before = s.Tracks.Count;
                global::Wavee.LocalTrackUri.StageFace(s, new StagedId(Text(s, uri)), uri);
                if (s.Tracks.Count > before) s.Tracks[s.Tracks.Count - 1].Known |= (uint)TrackFields.Artists;
            }
        }

        /// <summary>T0's Known half: the Tags group on every pool track (the runs land in <see cref="LandTags"/>).</summary>
        static void StageTrackKnowns(Staging s)
        {
            for (int i = 0; i < TrackCount; i++)
                s.Tracks.RowFor(Text(s, TrackUri(i)), Authority.Seed, (uint)TrackFields.Tags);
        }

        // ══ 2. RELATIONS ═══════════════════════════════════════════════════════════════════════════════════════════════

        static int SlotOf(EntityKind kind, string uri) => ResolveSeedSlot(kind, uri);

        /// <summary>A membership's 16-lowercase-hex item id, a pure function of (list, row). Interned without an AddRef —
        /// the same lifetime the staged PlaylistTracks commit gives an item id.</summary>
        static StringId ItemIdFor(int list, int row)
            => Intern(Utf8((0x5EED_0000_0000_0000UL | ((ulong)(uint)list << 20) | (uint)row).ToString("x16", CultureInfo.InvariantCulture)));

        /// <summary>Land a COMPLETE membership and re-derive its commit-time facts from the rows just landed
        /// (<see cref="global::Wavee.Playlist.Refold"/> — the same per-row Kind dispatch a live commit uses,
        /// plan §3.1: a track member's target slot indexes <c>Current.Tracks</c>, an episode member's indexes
        /// <c>Current.Episodes</c>, and only the edge's own <see cref="PlaylistItemKind"/> says which). The seed
        /// used to fold this itself, Track-only, which mis-read an episode member's slot as a Track row once X5
        /// (plan §3.1, ledger row 12) started landing real episode rows; folding through the one already-tested
        /// rule instead of a second copy of it removes that whole class of bug at every call site below.</summary>
        static void Land(global::Wavee.Playlist p, ReadOnlySpan<int> targets, ReadOnlySpan<PlaylistTrackEdge> edges)
        {
            p.ApplyMembership(targets, edges);
            p.Refold();
        }

        /// <summary>P0 / P1 / P4 rewrite their base runs with the payload their arm needs; P2 / P3 / P5 / P6 keep their
        /// runs and gain the commit-time facts (the meta line's duration, the column-existence flags).</summary>
        static void LandCoreMemberships(long now0)
        {
            int me = Current.MeSlot;
            Span<int> targets = stackalloc int[64];
            Span<PlaylistTrackEdge> edges = stackalloc PlaylistTrackEdge[64];
            Span<int> adders = stackalloc int[4];
            for (int u = 0; u < adders.Length; u++) adders[u] = SlotOf(EntityKind.User, UserUri(u));

            for (int i = 0; i < PlaylistCount; i++)
            {
                var p = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, PlaylistUri(i)));
                if (!p.IsValid) continue;
                // Copied out first: a run is never held across its own rewrite (the Edges.cs span rule).
                int n = Math.Min(p.TrackSlots.Length, targets.Length);
                p.TrackSlots[..n].CopyTo(targets);

                switch (i)
                {
                    case 0:   // P0: item ids, a stamp every 7 hours, added by the account
                        for (int k = 0; k < n; k++)
                            edges[k] = new PlaylistTrackEdge(ItemIdFor(0, k), (int)(now0 - k * 7 * Hour), me, 0, 0, 0, 0);
                        Land(p, targets[..n], edges[..n]);
                        break;
                    case 1:   // P1: four adders cycling me / christos / alex / mia, a stamp on every row
                        for (int k = 0; k < n; k++)
                            edges[k] = new PlaylistTrackEdge(ItemIdFor(1, k), (int)(now0 - k * 26 * Hour), adders[Wrap(k, adders.Length)], 0, 0, 0, 0);
                        Land(p, targets[..n], edges[..n]);
                        break;
                    case 4:   // P4: NEW at row 1, UP 2-4, EQUAL 5-8, DOWN 9-12, EQUAL after
                        for (int k = 0; k < n; k++)
                        {
                            ushort pos = (ushort)(k + 1);
                            var (status, prev) = k switch
                            {
                                0 => (ChartNew, (ushort)0),
                                <= 3 => (ChartUp, (ushort)(pos + 2)),
                                <= 7 => (ChartEqual, pos),
                                <= 11 => (ChartDown, (ushort)(pos - 2)),
                                _ => (ChartEqual, pos),
                            };
                            edges[k] = new PlaylistTrackEdge(ItemIdFor(4, k), 0, Table.None, status, pos, prev, 0);
                        }
                        Land(p, targets[..n], edges[..n]);
                        break;
                    default:  // P2 / P3 / P5 / P6: the base run stands; fold its facts (Kind-dispatched, see Refold)
                        p.Refold();
                        break;
                }
            }
        }

        /// <summary>P5 untuned (three choices + a reset: the menu hides Reset), P6 tuned to its second choice (Reset + the
        /// "Current" check). Revision 0 = "no membership revision known" — the seed has no wire revision to bind to.</summary>
        static void LandTuning()
        {
            Span<TuningEdge> options = stackalloc TuningEdge[4];
            options[0] = new TuningEdge(Intern(Utf8(TuneDiscovery)), Intern(Utf8("More discovery tracks")), (byte)TuningOptionKind.Choice);
            options[1] = new TuningEdge(Intern(Utf8(TuneSoftPop)), Intern(Utf8("Make it more soft pop")), (byte)TuningOptionKind.Choice);
            options[2] = new TuningEdge(Intern(Utf8(TuneEnergy)), Intern(Utf8("More energy")), (byte)TuningOptionKind.Choice);
            options[3] = new TuningEdge(Intern(Utf8(TuneReset)), StringId.Empty, (byte)TuningOptionKind.Reset);

            var p5 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, PlaylistUri(5)));
            if (p5.IsValid) p5.ApplyTuning(options, StringId.Empty, 0u);
            var p6 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, PlaylistUri(6)));
            if (p6.IsValid) p6.ApplyTuning(options, options[1].Identifier, 0u);
        }

        static void LandExtras(long now0)
        {
            int me = Current.MeSlot;
            Span<int> targets = stackalloc int[24];
            Span<PlaylistTrackEdge> edges = stackalloc PlaylistTrackEdge[24];

            // X6 — the availability verdicts, in AvailabilityRows' order (row 12 repeats row 1, as a real list may).
            var x6 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, ExtraUri(6)));
            if (x6.IsValid)
            {
                for (int k = 0; k < AvailabilityRows.Length; k++)
                {
                    targets[k] = SlotOf(EntityKind.Track, AvailabilityUri(k));
                    edges[k] = new PlaylistTrackEdge(ItemIdFor(106, k), (int)(now0 - k * 11 * Hour), me, 0, 0, 0, 0);
                }
                Land(x6, targets[..AvailabilityRows.Length], edges[..AvailabilityRows.Length]);
            }

            LandRecap(targets, edges);

            // X0 — Complete-EMPTY and 24 recommendations from the pool.
            var x0 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, ExtraUri(0)));
            if (x0.IsValid)
            {
                Land(x0, default, default);
                for (int k = 0; k < RecommendationCount; k++) targets[k] = SlotOf(EntityKind.Track, TrackUri(100 + k));
                x0.ApplyRecommendations(targets[..RecommendationCount]);
            }

            // X1 — twelve pool tracks from twelve distinct albums behind a known-empty cover. Picked by their committed
            // album, not by consecutive index: the album seed (owner M) lays tracks in album RUNS, so neighbours share one.
            var x1 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, ExtraUri(1)));
            if (x1.IsValid)
            {
                Span<int> albumsSeen = stackalloc int[12];
                int picked = 0;
                for (int i = 0; picked < 12 && i < TrackCount; i++)
                {
                    int slot = SlotOf(EntityKind.Track, TrackUri(60 + i));
                    int album = slot > 0 ? new global::Wavee.Track(slot).Album.Slot : 0;
                    if (album <= 0 || albumsSeen[..picked].Contains(album)) continue;
                    albumsSeen[picked] = album;
                    targets[picked] = slot;
                    edges[picked] = new PlaylistTrackEdge(ItemIdFor(101, picked), (int)(now0 - picked * 3 * Hour), me, 0, 0, 0, 0);
                    picked++;
                }
                Land(x1, targets[..picked], edges[..picked]);
            }

            // X2 — ten rows and the Deleted notice; X3 — eight rows and AccessRevoked.
            LandPlain(ExtraUri(2), 80, 10, DetailNotice.Deleted, targets, edges);
            LandPlain(ExtraUri(3), 90, 8, DetailNotice.AccessRevoked, targets, edges);

            // X4 — Complete-empty, and the optimistic create the server refused (terminal).
            var x4 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, ExtraUri(4)));
            if (x4.IsValid)
            {
                Land(x4, default, default);
                x4.SettleCreate(false);
            }

            // X5 — twenty rows, three of them episodes (rows 5, 12 and 18), a stamp on every row; then the three local items
            // (#240: a match, a miss, an empty artist).
            var x5 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, ExtraUri(5)));
            if (x5.IsValid)
            {
                int pool = 120, episode = 0;
                for (int k = 0; k < 20; k++)
                {
                    bool isEpisode = k is 4 or 11 or 17;
                    targets[k] = isEpisode
                        ? SlotOf(EntityKind.Episode, EpisodeRowUri(episode++))
                        : SlotOf(EntityKind.Track, TrackUri(pool++));
                    edges[k] = new PlaylistTrackEdge(ItemIdFor(105, k), (int)(now0 - k * 5 * Hour), me, 0, 0, 0, 0,
                        isEpisode ? PlaylistItemKind.Episode : PlaylistItemKind.Track);
                }
                for (int j = 0; j < LocalItemCount; j++)
                {
                    int k = 20 + j;
                    targets[k] = SlotOf(EntityKind.Track, LocalItemUris[j]);
                    edges[k] = new PlaylistTrackEdge(ItemIdFor(105, k), (int)(now0 - k * 5 * Hour), me, 0, 0, 0, 0);
                }
                Land(x5, targets[..(20 + LocalItemCount)], edges[..(20 + LocalItemCount)]);
            }
        }

        // ── X7: a year-in-review list (Your Top Songs' shape: playCount and recsplanation per item, filter_pill_metadata) ─────────

        const int RecapRows = 12, RecapPool = 30;

        static readonly (string Id, string Label, string Description)[] s_recapPills =
        [
            ("performances", "Performances", "Live versions of your top songs"),
            ("discoveries", "Discoveries", "Songs you heard for the first time this year"),
            ("new_music", "New music", "Your top songs released this year"),
            ("timeline", "Timeline", "Your year in music, from first listen to last"),
            ("deep_cuts", "Deep cuts", "Your top songs that do not show up on everyone's list"),
        ];

        static readonly string[] s_recapNotes =
        [
            "This held a spot in your rotation for 2 weeks.",
            "This track filled 364 minutes of your year.",
            "You listened to 37 songs by this artist this year.",
            "It took you just 1 day to play this 10 times.",
            "You're in the top 0.1% of listeners for this song.",
            "You played this most on Sunday evenings.",
            "",   // a row the list wrote no note for: the line keeps its air
            "Your most replayed song in March.",
            "You found this through a friend's playlist.",
            "This was on repeat during your longest streak.",
            "You saved this the first day you heard it.",
            "Your go-to song on Friday nights.",
        ];

        /// <summary>X7's filter_pill_metadata, as the server spells it: <paramref name="applied"/> marks that pill applied (a lensed answer).</summary>
        internal static string RecapPills(string? applied)
        {
            var buffer = new System.Buffers.ArrayBufferWriter<byte>(1024);
            using (var w = new System.Text.Json.Utf8JsonWriter(buffer))
            {
                w.WriteStartObject();
                w.WriteBoolean("filter_pills_enabled", true);
                w.WriteStartArray("filter_pill_info");
                foreach (var (id, label, description) in s_recapPills)
                {
                    w.WriteStartObject();
                    w.WriteString("id", id);
                    w.WriteString("localized_text", label);
                    w.WriteString("description", description);
                    w.WriteBoolean("applied", id == applied);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
        }

        static void LandRecap(Span<int> targets, Span<PlaylistTrackEdge> edges)
        {
            var x7 = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, ExtraUri(7)));
            if (!x7.IsValid) return;
            for (int k = 0; k < RecapRows; k++)
            {
                targets[k] = SlotOf(EntityKind.Track, TrackUri(RecapPool + k));
                string note = s_recapNotes[k];
                edges[k] = new PlaylistTrackEdge(ItemIdFor(107, k), 0, Table.None, 0, 0, 0, 0, PlaylistItemKind.Track,
                    Plays: 122 - k * 9, Note: note.Length == 0 ? StringId.Empty : Edges.HoldNote(Intern(Utf8(note))));
            }
            Land(x7, targets[..RecapRows], edges[..RecapRows]);
            if (Platform.Args.Fake) Spotify.Library.Net.PlaylistLens = RecapLens;
        }

        /// <summary>--fake's answer to a chip read of X7: a SelectedListContent whose attributes mark the chip applied and whose rows are a
        /// deterministic slice of the pool per chip (any other list or chip: a 404). Api threads.</summary>
        static Spotify.Api.Result RecapLens(string id, string lens)
        {
            int chip = Array.FindIndex(s_recapPills, p => p.Id == lens);
            if (id != "plx7" || chip < 0) return new Spotify.Api.Result(404, []);
            var item = new System.Buffers.ArrayBufferWriter<byte>(256);
            var contents = new System.Buffers.ArrayBufferWriter<byte>(1024);
            int rows = 4 + chip;
            for (int k = 0; k < rows; k++)
            {
                item.ResetWrittenCount();
                Proto.Bytes(item, 1, System.Text.Encoding.UTF8.GetBytes(TrackUri(RecapPool + Wrap(chip * 3 + k * 2, TrackCount))));
                Proto.Bytes(contents, 3, item.WrittenSpan);
            }
            var kv = new System.Buffers.ArrayBufferWriter<byte>(1024);
            Proto.Bytes(kv, 1, "filter_pill_metadata"u8);
            Proto.Bytes(kv, 2, System.Text.Encoding.UTF8.GetBytes(RecapPills(lens)));
            var attributes = new System.Buffers.ArrayBufferWriter<byte>(1024);
            Proto.Bytes(attributes, 12, kv.WrittenSpan);
            var answer = new System.Buffers.ArrayBufferWriter<byte>(4096);
            Proto.Bytes(answer, 3, attributes.WrittenSpan);
            Proto.Bytes(answer, 5, contents.WrittenSpan);
            return new Spotify.Api.Result(200, answer.WrittenSpan.ToArray());
        }

        /// <summary>The one protobuf write the fake lens answer needs: a length-delimited field.</summary>
        static class Proto
        {
            public static void Bytes(System.Buffers.ArrayBufferWriter<byte> w, int field, ReadOnlySpan<byte> value)
            {
                Varint(w, (ulong)(field << 3 | 2));
                Varint(w, (ulong)value.Length);
                System.Buffers.BuffersExtensions.Write(w, value);
            }

            static void Varint(System.Buffers.ArrayBufferWriter<byte> w, ulong v)
            {
                while (v >= 0x80) { System.Buffers.BuffersExtensions.Write(w, (ReadOnlySpan<byte>)[(byte)(v | 0x80)]); v >>= 7; }
                System.Buffers.BuffersExtensions.Write(w, (ReadOnlySpan<byte>)[(byte)v]);
            }
        }

        static void LandPlain(string uri, int poolStart, int count, DetailNotice notice, Span<int> targets, Span<PlaylistTrackEdge> edges)
        {
            var p = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, uri));
            if (!p.IsValid) return;
            for (int k = 0; k < count; k++)
            {
                targets[k] = SlotOf(EntityKind.Track, TrackUri(poolStart + k));
                edges[k] = default;
            }
            Land(p, targets[..count], edges[..count]);
            p.SetNotice(notice);
        }

        /// <summary>L0's membership: the fourteen local rows, Complete (there is no remote to ask).</summary>
        static void LandLocal()
        {
            var p = new global::Wavee.Playlist(SlotOf(EntityKind.Playlist, global::Wavee.Playlist.LocalFilesUri));
            if (!p.IsValid) return;
            Span<int> targets = stackalloc int[LocalCount];
            Span<PlaylistTrackEdge> edges = stackalloc PlaylistTrackEdge[LocalCount];
            for (int i = 0; i < LocalCount; i++)
            {
                targets[i] = SlotOf(EntityKind.Track, LocalTrackUri(i));
                edges[i] = default;
            }
            Land(p, targets, edges);
        }

        /// <summary>T0's runs. The payload IS the tag id (display name, [0] = primary); targets are unused.</summary>
        static void LandTags()
        {
            var relation = Current.Edges.TrackTags;
            Span<int> zeros = stackalloc int[2];
            Span<StringId> tags = stackalloc StringId[2];
            StringId second = Intern(Utf8(SecondDescriptor));
            for (int i = 0; i < TrackCount; i++)
            {
                int slot = SlotOf(EntityKind.Track, TrackUri(i));
                if (slot == Table.None) continue;
                bool carriesSecond = Wrap(i, 3) == 0;
                if (relation.State(slot) == EdgeState.Unknown)
                {
                    tags[0] = Intern(Utf8(Descriptors[Wrap(i, Descriptors.Length)]));
                    int n = 1;
                    if (carriesSecond) tags[n++] = second;
                    relation.Replace(slot, zeros[..n], tags[..n], EdgeState.Complete, n);
                    continue;
                }
                // Another seed answered first: extend a one-descriptor run, never replace a primary.
                var existing = relation.Payload(slot);
                if (!carriesSecond || existing.Length != 1 || existing[0] == second) continue;
                tags[0] = existing[0];
                tags[1] = second;
                relation.Replace(slot, zeros, tags, EdgeState.Complete, 2);
            }
        }

        /// <summary>T1: the credited artist (the base seed's credit line) and, on 1-in-4 rows, a second one — ONLY for a
        /// pool track whose credit run nobody has answered.</summary>
        static void LandCredits()
        {
            var relation = Current.Edges.TrackArtists;
            Span<int> targets = stackalloc int[2];
            for (int i = 0; i < TrackCount; i++)
            {
                int slot = SlotOf(EntityKind.Track, TrackUri(i));
                if (slot == Table.None || relation.State(slot) != EdgeState.Unknown) continue;
                int first = Wrap(i, ArtistCount);
                targets[0] = SlotOf(EntityKind.Artist, ArtistUri(first));
                int n = 1;
                if (Wrap(i, 4) == 0)
                {
                    int other = Wrap(i * 5 + 3, ArtistCount);
                    if (other == first) other = Wrap(other + 1, ArtistCount);
                    targets[n++] = SlotOf(EntityKind.Artist, ArtistUri(other));
                }
                relation.ReplaceRun(slot, targets[..n], default);
            }
        }

        /// <summary>C0: the account's curated chip set, whole, with its Known bit.</summary>
        static void LandContentFilters()
        {
            var me = new global::Wavee.User(Current.MeSlot);
            if (me.IsValid) me.SetContentFilters(ChipTitles, ChipTokens);
        }

        // ══ 3. THE LIBRARY-REWORK ADDITIONS (wave L1, owner Q — ch `library-rework-implementation.md` §9) ═════════════
        //
        // The base seed (Entities.Fake.cs) already leaves every one of the 12 followed artists with EXACTLY the
        // AlbumArtists billing `Billed()` (Entities.Fake.Album.cs) assigns across al0-al12: ar0 = {al0, al12} (2),
        // ar3 = {al3, al4} (2), ar5 = {al2, al5} (2), ar1/ar6/ar7/ar8/ar9/ar10/ar11 = one album each, and — because
        // `Billed`'s default case never lands on it (al4's compilation override takes the slot Wrap(4,12)=4 would
        // otherwise reach) — ar4 (Nova Kite) already has ZERO. So the reworked pages' two hard shapes (>=2 followed
        // artists with >=2 saved albums each, >=1 followed artist with 0) exist in the seed TODAY; nothing about
        // al0-al12's own AlbumArtists edges, or the base FollowedArtists list, needs to move. What is missing is a
        // THIRD saved album on at least one of those artists, and a saved album whose tracklist is Failed (W5's
        // strip) — five new album rows, entirely new uris, added here rather than by reassigning anyone else's
        // fixture (Entities.Fake.Album.cs and Entities.Fake.Artist.cs are untouched).
        //
        // Q0 "…But Seriously" -> ar0 (Christos: al0, al12, alq0 = 3)
        // Q1 "[05]"           -> ar1 (Alex Rivers: al1, alq1 = 2, and +alq4 below = 3)
        // Q2 "The Wall"       -> ar3 (The Wavee Collective: al3, al4, alq2 = 3) — AlbumTracks seeded FAILED
        // Q3 "새벽의 노래"      -> ar6 (Half Moon Radio: al6, alq3 = 2)
        // Q4 "88 Nights"      -> ar1 (Alex Rivers again: al1, alq1, alq4 = 3)
        //
        // Titles exercise the letter rule (ch 31 §8's LibraryLetters, plan §9): an ellipsis-led title, a bracket-led
        // title, an article-led title ("The …"), a Hangul title and a digit-led title — five distinct first-glyph
        // classes among the Albums library's letter groups.
        //
        // Every artist here (including ar4) already has >=2 catalogue-only releases NOT in SavedAlbums: ArtistSeed's
        // own `FacetCount` gives every non-showcase artist 2 ArtistAlbums + 3 ArtistSingles + 1 ArtistCompilations,
        // each under its own `spotify:album:dg{artist}…` uri — a disjoint namespace from `alq*`/`al*`, so none of
        // them was ever a candidate for SavedAlbums. Nothing to add there.
        //
        // THE FAILED EDGE: `EdgeTableBase.MarkFailed` (Edges.cs) is the real mark a live 5xx lands through —
        // `Readiness(parent)` reads `EdgeState.Failed` for exactly as long as `State(parent)` stays Unknown and a
        // failure mark is set (Edges.cs:128-135). Q2's AlbumTracks run is simply never committed (no `ReplaceRun`),
        // then `MarkFailed` is called — the same door `Fetch.Edges.cs`'s `EdgesFailed` calls for a real terminal
        // answer. The fake decoder path CAN express this. What it can NOT do: `--fake` seeds identity through this
        // same `Staging`/`Commit` path and then runs no second transport (ch 31 §0.1) — `alq2`'s uri parses to
        // `EntityProvider.Spotify` (`Entities.ProviderOf`, every `spotify:` uri does, seed or not) with no live
        // session behind it, so a page's own Retry (which un-asks the page — `MarkFailed`'s own doc) re-plans a
        // fetch that has nowhere real to land. The strip renders correctly on first paint; whether Retry can ever
        // "land the rows" against this fixture specifically is a page/transport question, out of this file's reach —
        // flagged for the orchestrator rather than worked around here.

        /// <summary>al0-al12 are the base seed's, al13/al14 the album seed's prerelease/waterfall — Q's five are a
        /// disjoint uri family (<c>alq0</c>..<c>alq4</c>), never reachable through <c>AlbumUri</c>'s own
        /// <c>Wrap(i, AlbumCount)</c>.</summary>
        const int QAlbumCount = 5;

        /// <summary>Q2, "The Wall": the one saved album whose <c>AlbumTracks</c> run is seeded FAILED rather than committed.</summary>
        const int QFailedAlbum = 2;

        static readonly string[] s_qAlbumTitles = ["…But Seriously", "[05]", "The Wall", "새벽의 노래", "88 Nights"];

        /// <summary>The billed (and sole) artist of each Q album, as a fixture index into the base 12.</summary>
        static readonly int[] s_qAlbumArtist = [0, 1, 3, 6, 1];
        static readonly AlbumKind[] s_qAlbumKind = [AlbumKind.Album, AlbumKind.EP, AlbumKind.Album, AlbumKind.Album, AlbumKind.Compilation];
        static readonly ushort[] s_qAlbumYear = [2016, 2019, 2011, 2021, 2014];
        static readonly int[] s_qAlbumTracks = [9, 5, 11, 7, 14];

        static string QAlbumUri(int q) => "spotify:album:alq" + q.ToString(CultureInfo.InvariantCulture);
        static string QTrackUri(int q, int k) => "spotify:track:trq" + q.ToString(CultureInfo.InvariantCulture) + "n" + k.ToString(CultureInfo.InvariantCulture);

        /// <summary>Q's five album rows (Title/Image/Year/TrackCount/Kind — <c>AlbumFields.Identity</c>) and,
        /// for every album except <c>QFailedAlbum</c>, its named member tracks with durations. Q2 stages NO
        /// track rows at all: its <c>AlbumTracks</c> run stays Unknown until <c>LandQAlbums</c> marks it Failed.</summary>
        static void StageQAlbums(Staging s)
        {
            for (int q = 0; q < QAlbumCount; q++)
            {
                ref var album = ref s.Albums.RowFor(Text(s, QAlbumUri(q)), Authority.Seed, (uint)AlbumFields.Identity);
                album.Title = Text(s, s_qAlbumTitles[q]);
                album.Image = Text(s, Cover(q + 30));
                album.Year = s_qAlbumYear[q];
                album.TrackCount = s_qAlbumTracks[q];
                album.Kind = (byte)s_qAlbumKind[q];

                if (q == QFailedAlbum) continue;

                string artistName = s_artistNames[s_qAlbumArtist[q]];
                for (int k = 0; k < s_qAlbumTracks[q]; k++)
                {
                    ref var track = ref s.Tracks.RowFor(Text(s, QTrackUri(q, k)), Authority.Seed, (uint)(TrackFields.Row | TrackFields.Year));
                    track.Title = Text(s, s_titles[Wrap(q * 11 + k, s_titles.Length)]);
                    track.ArtistLine = Text(s, artistName);
                    track.Image = Text(s, Cover(q + k + 30));
                    track.AlbumUri = Text(s, QAlbumUri(q));
                    track.DurationMs = 150_000 + (k * 41_000 + q * 7_000) % 180_000;
                    track.PlayCount = (uint)(400_000 + k * 37_000 + q * 91_000);
                    track.Year = s_qAlbumYear[q];
                }
            }
        }

        /// <summary>The relations Q's albums need: <c>AlbumArtists</c> (one billed artist each), <c>AlbumTracks</c>
        /// (a real run for every album except Q2, which gets <c>EdgeTableBase.MarkFailed</c> instead), the
        /// member tracks' own <c>TrackArtists</c> run, and the star (<c>Album.DeriveTopTrack</c>) for the albums that
        /// actually have rows to rank.</summary>
        static void LandQAlbums()
        {
            var e = Current.Edges;
            // Every span is sized once, outside the loop, and re-sliced per album (the same shape LandExtras above
            // uses for its own scratch) — never a fresh stackalloc per iteration.
            Span<int> targets = stackalloc int[16];
            Span<AlbumTrackEdge> numbers = stackalloc AlbumTrackEdge[16];
            Span<int> oneArtist = stackalloc int[1];

            for (int q = 0; q < QAlbumCount; q++)
            {
                int albumSlot = SlotOf(EntityKind.Album, QAlbumUri(q));
                if (albumSlot == Table.None) continue;

                int artistSlot = SlotOf(EntityKind.Artist, ArtistUri(s_qAlbumArtist[q]));
                targets[0] = artistSlot;
                e.AlbumArtists.ReplaceRun(albumSlot, targets[..1], default);

                if (q == QFailedAlbum)
                {
                    e.AlbumTracks.MarkFailed(albumSlot, 0, 503);
                    continue;
                }

                int count = s_qAlbumTracks[q];
                for (int k = 0; k < count; k++)
                {
                    targets[k] = SlotOf(EntityKind.Track, QTrackUri(q, k));
                    numbers[k] = new AlbumTrackEdge(1, (ushort)(k + 1));
                }
                e.AlbumTracks.ReplaceRun(albumSlot, targets[..count], numbers[..count]);

                oneArtist[0] = artistSlot;
                for (int k = 0; k < count; k++)
                    e.TrackArtists.ReplaceRun(targets[k], oneArtist, default);

                global::Wavee.Album.DeriveTopTrack(albumSlot);
            }
        }

        /// <summary>Re-states the WHOLE <c>SavedAlbums</c> relation — the base seed's 13 (untouched, same ids, same
        /// <c>AddedAt</c> formula) plus Q's five — because <c>User.Replace</c> replaces a relation wholesale; there
        /// is no "add one row" primitive for a whole-run edge (ch 31 §0.1's own commit path). Extends the base
        /// seed's 13 <c>i</c>-keyed <c>now0 - i·3d</c> formula into Q's five rather than inventing a second one.
        ///
        /// <para><b>Pinned-test note:</b> this bumps <c>User.Me.Count(LibraryEdgeKind.SavedAlbums)</c> from 13 to 18.
        /// <c>Wavee.Tests/EntitiesFakeTests.cs</c>'s <c>The_library_has_the_registers_four_sets_plus_liked_and_pins</c>
        /// asserts 13 — that assertion needs to become 18 (reported, not edited here; ADD rows, never edit a pinned
        /// test).</para></summary>
        static void ExtendSavedAlbums(long now0)
        {
            var me = new global::Wavee.User(Current.MeSlot);
            if (!me.IsValid) return;

            const int total = AlbumCount + QAlbumCount;
            Span<int> slots = stackalloc int[total];
            Span<LibraryEdge> payload = stackalloc LibraryEdge[total];
            for (int i = 0; i < AlbumCount; i++)
            {
                slots[i] = SlotOf(EntityKind.Album, AlbumUri(i));
                payload[i] = new LibraryEdge((int)(now0 - i * 3L * 86_400), 0);
            }
            for (int q = 0; q < QAlbumCount; q++)
            {
                int i = AlbumCount + q;
                slots[i] = SlotOf(EntityKind.Album, QAlbumUri(q));
                payload[i] = new LibraryEdge((int)(now0 - i * 3L * 86_400), 0);
            }
            me.Replace(LibraryEdgeKind.SavedAlbums, slots, payload);
        }
    }
}
