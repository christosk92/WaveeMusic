// ── Playback/Playback.Host.Wire.cs ──────────────────────────────────────────────────────────────────────────────────
// The PutState's parity half captured on the UI thread — the queue window with its rows' metadata, the session and
// playback ids, the queue revision, the private-session flag, the output device, the controller the PUT answers — the
// foreign owner's queue as its clusters state it, the queue writes forwarded to that owner, the BecameInactive a
// sign-out owes, and the deck carried across a scope switch (gap batch R4-1)
//
// Role: SHELL
// Owner: G
// Wave: gap batch R4-1
// Budget: 500 lines
// Spec: gap register G-240 (thin PutState), G-246 (command ageing), G-248 (queue forwards), G-036 (the inactive PUT on
//       sign-out), G-241 (the rebind); 0.2.9 `Backend/DeviceStatePublisher.cs` (BuildSnapshot, the ids, the revision) and
//       `Backend/PlaybackController.cs` (the set_queue / add_to_queue forwards)
//
// A NAMED PARTIAL OF `Playback.Host.cs`, declared when the loop was already past its budget and two page packages may
// still patch it. The same SHELL rules: the UI thread reads the tables and the queue (C1); everything it hands the api
// thread is a value or an immutable `WireWindow` (`Playback.Wire.cs`); the routing decision is the reducer's
// (`DoQueueToOwner`), this file only turns the forwarded verb into a body.
//
//   announce ─▶ SnapshotForConnect ─▶ CaptureWire ─┬─ WindowNow   (≤ 50 prev · deck · ≤ 50 next; REUSED while the queue,
//                                                   │               the cursor, the deck, the context and every row's
//                                                   │               table version are unchanged — so a pause, a seek or a
//                                                   │               volume drag builds nothing)
//                                                   ├─ RevisionNow (moves with the queue, the deck row and the options)
//                                                   └─ s_wireIds   (minted as a row's registration opens: WireStarted)
//
//   cluster (foreign) ─▶ s_foreign.Take ─▶ QueueToOwner ─▶ reducer Forward ─▶ ForwardQueue ─▶ add_to_queue | set_queue

using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

using FluentGpu.Foundation;

using ClusterBuffer = Wavee.Spotify.Decode.ClusterBuffer;
using ClusterTrack = Wavee.Spotify.Decode.ClusterTrack;
using RemoteCmd = Wavee.Spotify.Decode.RemoteCmd;
using RepeatMode = Wavee.Spotify.Decode.RepeatMode;

namespace Wavee;

public static partial class Playback
{
    // ── 1. the capture (UI thread, per announce) ──────────────────────────────────────────────────────────────────────

    /// <summary>The parity half of the PUT about to be captured. While we are not the active device (or hold nothing) only
    /// the device facts travel; the player half is empty by construction (<see cref="Snapshot.Of"/>).</summary>
    static WireOrigin? s_wireOrigin;
    static EntityId s_wireOriginContext;

    static void CaptureOrigin(in Spotify.Decode.RemoteLoad load, ClusterBuffer buffer)
    {
        s_wireOriginContext = EntityId.Parse(buffer.Utf8(load.ContextUri));
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadMetadata(load.ResolvedMetadata);
        ReadMetadata(load.ContextMetadata); // The command's explicit sort/filter wins over resolver defaults.
        void ReadMetadata(TextRef source)
        {
            if (source.IsEmpty) return;
            using var json = System.Text.Json.JsonDocument.Parse(buffer.Utf8(source).ToArray());
            if (json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var property in json.RootElement.EnumerateObject())
                    if (property.Value.ValueKind == System.Text.Json.JsonValueKind.String && property.Value.GetString() is { } value
                        && Queue.ContextMetadataValueSound(value))
                        metadata[property.Name] = value;
        }
        s_wireOrigin = new WireOrigin(Text(load.FeatureIdentifier), Text(load.FeatureVersion), Text(load.ViewUri),
            Text(load.ExternalReferrer), Text(load.ReferrerIdentifier), Text(load.DeviceIdentifier), Text(load.CommandId), metadata.ToArray());
        string Text(TextRef value) => value.IsEmpty ? "" : Encoding.UTF8.GetString(buffer.Utf8(value));
    }

    /// <summary>The foreign owner's own account of its context — <c>play_origin</c> and the whole <c>context_metadata</c> map
    /// as its last cluster stated them — kept while it owns playback so a takeover (<see cref="AdoptForeignOrigin"/>) publishes
    /// on as the owner with the context's description instead of a bare <c>player.arch</c>. Rebuilt only when the cluster's
    /// bytes moved, so a heartbeat allocates nothing (<see cref="DeviceHash(ReadOnlySpan{byte})"/> over the same texts).</summary>
    static WireOrigin? s_foreignOrigin;
    static EntityId s_foreignOriginContext;
    static ulong s_foreignOriginHash;

    static void CaptureForeignOrigin(ClusterBuffer buffer, in Spotify.Decode.ClusterDelta d, EntityId context)
    {
        ulong hash = DeviceHash(buffer.Utf8(d.FeatureIdentifier));
        hash = hash * 31UL + DeviceHash(buffer.Utf8(d.FeatureVersion));
        hash = hash * 31UL + DeviceHash(buffer.Utf8(d.ViewUri));
        hash = hash * 31UL + DeviceHash(buffer.Utf8(d.ExternalReferrer));
        hash = hash * 31UL + DeviceHash(buffer.Utf8(d.ReferrerIdentifier));
        hash = hash * 31UL + DeviceHash(buffer.Utf8(d.DeviceIdentifier));
        ReadOnlySpan<Spotify.Decode.ClusterMeta> meta = buffer.Meta(d.MetaStart, d.MetaCount);
        foreach (ref readonly Spotify.Decode.ClusterMeta entry in meta)
            hash = (hash * 31UL + DeviceHash(buffer.Utf8(entry.Key))) * 31UL + DeviceHash(buffer.Utf8(entry.Value));
        if (hash == s_foreignOriginHash && s_foreignOrigin is not null && context.Equals(s_foreignOriginContext)) return;
        s_foreignOriginHash = hash;
        s_foreignOriginContext = context;
        var map = new KeyValuePair<string, string>[meta.Length];
        for (int k = 0; k < meta.Length; k++) map[k] = new(Text(meta[k].Key), Text(meta[k].Value));
        s_foreignOrigin = new WireOrigin(Text(d.FeatureIdentifier), Text(d.FeatureVersion), Text(d.ViewUri),
            Text(d.ExternalReferrer), Text(d.ReferrerIdentifier), Text(d.DeviceIdentifier), "", map);
        string Text(TextRef value) => value.IsEmpty ? "" : Encoding.UTF8.GetString(buffer.Utf8(value));
    }

    /// <summary>A takeover (<c>Effects.TakeoverSeed</c>, UI thread): the context on the deck is the previous owner's, so what we
    /// publish about it is that owner's description — its play origin and <c>context_metadata</c> (<see cref="Queue.OwnedContextMetadata"/>:
    /// the keys we write ourselves still win). With nothing held for this context the origin of an earlier play of another
    /// context is dropped rather than mislabelling this one.</summary>
    static void AdoptForeignOrigin()
    {
        EntityId context = s_state.Context;
        if (s_foreignOrigin is { } origin && context.Equals(s_foreignOriginContext))
        {
            s_wireOrigin = origin with { Metadata = Queue.OwnedContextMetadata(origin.Metadata, takeover: true) };
            s_wireOriginContext = context;
        }
        else if (!context.Equals(s_wireOriginContext)) s_wireOrigin = null;
    }

    static WireExtras CaptureWire(long frameNowMs)
    {
        string? sender = s_state.LastCommandSender != 0 && s_state.LastCommandMessageId != 0
                         && CommandAttribution.Fresh(s_state.LastCommandAtMs, frameNowMs)
            ? Devices.IdOf(s_state.LastCommandSender)
            : null;
        bool privateSession = Platform.Settings.Get(Platform.Keys.PrivateSession);
        string output = OutputDeviceName();
        if (!Ownership.IsActiveOnWire(in s_state.Own) || !s_state.HasCurrent || Entities.Current is null)
            return new WireExtras(null, 0, default, privateSession, output, sender,
                mix: s_state.HasCurrent && Entities.Current is not null ? Mix.WireNow(in s_state) : null);   // #48: the context and the playing row
        string likedPlaylist = LikedOnWire(out string likedOwner);
        // Our own Local Files list (#240 E4): its size rides the PUT's context metadata (playlist_number_of_tracks).
        int localFiles = Spotify.Egress.IsLocalFiles(s_state.Context) ? Entities.Current.Edges.PlaylistTracks.Targets(Playlist.LocalFiles.Slot).Length : 0;
        s_wireQuality = QualityNow();
        WireWindow window = WindowNow();
        return new WireExtras(window, RevisionNow(), in s_wireIds, privateSession, output, sender, s_state.PlayRate, s_wireOrigin,
            OutputDeviceKind(), ContextIsAudiobook(), likedPlaylist, likedOwner, Mix.WireNow(in s_state), localFiles, s_wireQuality,
            Dj.WireNow(s_state.Context, window.Current.ItemId, s_state.Narrating, DjFadeOutStart()));   // AI DJ: null unless the deck plays a lexicon session
    }

    /// <summary>AI DJ: the deck track's planned fade-out start (f11 = <c>fade_out_start_time</c>, dj-protocol §7) while the playing seam
    /// fades it (radio, or ducked under its outro); 0 otherwise.</summary>
    static int DjFadeOutStart()
    {
        Dj.SeamFacts seam = Mix.DjSeam;
        return seam.Timing.Mix && seam.VoiceA is null && seam.A.Equals(s_state.CurrentId) ? (int)seam.Timing.OutStartMs : 0;
    }

    // ── the quality the PUT states (Spotify.Decode.Quality.cs) ────────────────────────────────────────────────────────

    /// <summary>The <c>playback_quality</c> the last captured PUT stated, so a quality move republishes once and only when it moved.</summary>
    static Spotify.Decode.PlaybackQuality s_wireQuality;

    /// <summary>The format the pump last opened, as an int for the pump thread's exchange (-1 = none yet).</summary>
    static int s_openedFormat = -1;

    /// <summary>What Wavee plays, for the PUT: the pump's open for the deck row (unstated while another row's open is still the
    /// pump's), against the rung the open asks for (a pinned format, else the preferred quality: the setting, the metered cap, a build
    /// that cannot open lossless). UI thread, inside the capture.</summary>
    static Spotify.Decode.PlaybackQuality QualityNow()
    {
        Audio.Opened opened = Audio.PlayingOpened;
        bool deck = !s_state.CurrentId.IsEmpty && Audio.PlayingId.Equals(s_state.CurrentId);
        return Spotify.Decode.Outgoing(deck ? opened.Format : Spotify.Audio.Format.Unknown, deck ? opened.BitrateKbps : 0,
            s_state.CurrentId.IsEmpty ? Spotify.Audio.PreferredQuality() : QualityFor(s_state.CurrentId));
    }

    /// <summary>The pump opened a file (any thread): when its format differs from the last open's, the UI thread re-states the PUT's
    /// quality — a lossless open, the Ogg 320 demotion after a refused key, a quality setting that applies from this track — while this
    /// device plays and the stated quality moved. Allocation-free on the pump thread.</summary>
    internal static void NoteOpenedFormat(Spotify.Audio.Format format)
    {
        if (Interlocked.Exchange(ref s_openedFormat, (int)format) != (int)format) ToUi(s_qualityMoved);
    }

    static readonly Action s_qualityMoved = static () =>
    {
        if (s_state.Own.Kind != Owner.Us || !s_state.HasCurrent || Spotify.Current.ConnectionId.IsEmpty) return;
        if (QualityNow() == s_wireQuality) return;
        Announce(PublishReason.PlayerStateChanged);
    };

    /// <summary>Our own Liked Songs playback as the PUT names it (remote-play plan 5.4): the account's Liked Songs PLAYLIST and
    /// the username its liked-songs metadata names, when the deck's context is a Liked collection spelling and both are known;
    /// "" otherwise, and the PUT keeps today's collection spelling. Wavee published <c>spotify:collection:tracks</c> (bbbb.saz
    /// 109, 321), a spelling no official client was seen publishing; the iPhone, playing Liked Songs, publishes the playlist
    /// with <c>format_list_type: liked-songs</c> (capture record #1702, liked-format-list-facts.txt §3). UI thread, inside the
    /// capture: no allocation (the playlist and the username are held strings).</summary>
    static string LikedOnWire(out string owner)
    {
        owner = "";
        if (!ForwardPlayEnvelope.IsLikedSpelling(s_state.Context)) return "";
        string playlist = Spotify.Connect.KnownLikedPlaylist;
        if (playlist.Length == 0 || Spotify.Current.Username.IsEmpty) return "";
        owner = Entities.Strings.Resolve(Spotify.Current.Username);
        return owner.Length > 0 ? playlist : "";
    }

    /// <summary>Is the deck's context an audiobook? The catalogue's classification of the show (<see cref="ShowFlags.Audiobook"/>), the
    /// deck row's own (<see cref="Episode.IsAudiobookChapter"/>), or what the context's resolve said (<c>is_audiobook</c>). Columns only,
    /// no signal read: this runs inside the drain's capture.</summary>
    static bool ContextIsAudiobook()
    {
        EntityId context = s_state.Context;
        if (context.Kind != EntityKind.Show || Entities.Current is not { } scope) return false;
        if (scope.Shows.TryGetSlot(context, out int show) && (new Show(show).Flags & ShowFlags.Audiobook) != 0) return true;
        if (s_state.CurrentId.Kind == EntityKind.Episode && scope.Episodes.TryGetSlot(s_state.CurrentId, out int chapter)
            && new Episode(chapter).IsAudiobookChapter) return true;
        if (s_wireOrigin is { } origin && context.Equals(s_wireOriginContext))
            foreach (var entry in origin.Metadata)
                if (entry.Key == "is_audiobook") return entry.Value == "true";
        return false;
    }

    /// <summary>The OS endpoint we render to: the one the user chose, else the system default's row. "" when unknown —
    /// never another machine's name (0.2.9's rule).</summary>
    static byte OutputDeviceKind()
    {
        if (Audio.CurrentEndpoint is { } active) return active.Kind;
        foreach (Audio.LocalAudioDevice device in Audio.Devices.Peek())
            if (device.IsDefault) return device.Kind;
        return 0;
    }

    static string OutputDeviceName()
    {
        if (Audio.CurrentEndpoint is { } active)
        {
            Spotify.Telemetry.AudioRoute(active.Id, active.Name, active.Kind.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return active.Name;
        }
        foreach (Audio.LocalAudioDevice device in Audio.Devices.Peek())
            if (device.IsDefault)
            {
                Spotify.Telemetry.AudioRoute(device.Id, device.Name, device.Kind.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return device.Name ?? "";
            }
        return "";
    }

    static WireWindow? s_window;
    static Scope? s_windowScope;
    static uint s_windowQueue;
    static int s_windowCursor = int.MinValue;
    static EntityId s_windowCurrent, s_windowContext;
    static ulong s_windowRows;
    static string s_windowStation = "";
    static bool s_windowTargetUnder;

    /// <summary>The queue around the deck. Rebuilt only when what it would contain changed; otherwise the SAME immutable
    /// window is handed to the next snapshot — which is what keeps a pause, a seek and a volume drag allocation-free.</summary>
    static WireWindow WindowNow()
    {
        Scope scope = Entities.Current!;
        ReadOnlySpan<QueueEdge> rows = Queue.Rows;
        int cursor = s_state.Cursor.Index;
        // Only a queue laid under the deck names its neighbours: a replace the reducer has not folded yet names nothing.
        bool laid = FollowsQueue(in s_state, Queue.RefAt(cursor)) && (uint)cursor < (uint)rows.Length;
        int first = laid ? Math.Max(0, cursor - WireWindow.MaxPrev) : 0;
        int end = laid ? Math.Min(rows.Length, cursor + 1 + WireWindow.MaxNext) : 0;

        ulong versions = RowVersion(s_state.Current);
        for (int k = first; k < end; k++) versions = (versions ^ RowVersion(Queue.RefAt(k))) * 1099511628211UL;
        uint queueVersion = Queue.Version;
        string station = s_autoplay.StationFor(s_state.Context);
        int windowCursor = laid ? cursor : -1;
        if (s_window is { } kept && ReferenceEquals(scope, s_windowScope) && queueVersion == s_windowQueue
            && windowCursor == s_windowCursor && s_state.CurrentId.Equals(s_windowCurrent)
            && s_state.Context.Equals(s_windowContext) && versions == s_windowRows && ReferenceEquals(station, s_windowStation)
            && s_state.TargetUnder == s_windowTargetUnder)
            return kept;

        int prevCount = laid ? cursor - first : 0;
        int nextCount = laid ? end - cursor - 1 : 0;
        WireRow[] scratch = ArrayPool<WireRow>.Shared.Rent(Math.Max(1, prevCount + nextCount));
        try
        {
            int n = 0;
            for (int k = first; k < first + prevCount; k++) scratch[n++] = DjKeysOn(RowOf(Queue.RefAt(k), in rows[k]));
            // AI DJ: the track an intro talks over leaves next_tracks once it sounds under the voice (dj-protocol §1.3).
            int skip = laid && s_state.TargetUnder ? Queue.NextIndex(rows, cursor) : -1;
            if (skip > cursor && skip < end) nextCount--;
            else skip = -1;
            for (int k = cursor + 1; laid && k < end; k++) if (k != skip) scratch[n++] = DjKeysOn(RowOf(Queue.RefAt(k), in rows[k]));
            QueueEdge deck = laid ? rows[cursor] : new QueueEdge(0, (byte)QueueProvider.Context, (byte)QueueBucket.NowPlaying);
            WireRow current = DjKeysOn(RowOf(s_state.Current, in deck, s_state.CurrentId));
            int contextIndex = 0;
            for (int k = 0; laid && k < cursor; k++) if (rows[k].Provider == (byte)QueueProvider.Context) contextIndex++;
            s_window = new WireWindow(in current, scratch.AsSpan(0, prevCount), scratch.AsSpan(prevCount, nextCount),
                s_state.Context.Kind == EntityKind.Show ? -1 : contextIndex, station);
        }
        finally { ArrayPool<WireRow>.Shared.Return(scratch, clearArray: true); }

        s_windowScope = scope;
        s_windowQueue = queueVersion;
        s_windowCursor = windowCursor;
        s_windowCurrent = s_state.CurrentId;
        s_windowContext = s_state.Context;
        s_windowRows = versions;
        s_windowStation = station;
        s_windowTargetUnder = s_state.TargetUnder;
        return s_window;
    }

    /// <summary>The signed-in account's canonical username — <c>queued_by</c> on a row THIS device queued; "" before a login names one.</summary>
    static string CanonicalUser() => Spotify.Current.Username.IsEmpty ? "" : Entities.Strings.Resolve(Spotify.Current.Username);

    /// <summary>A row the user queues on this device: an item id booked under the next <c>q&lt;n&gt;</c> uid
    /// (<see cref="UidBook.MintQueued"/>). The queue's own writes (Add to queue, Play next, a controller's
    /// <c>add_to_queue</c>) mint through here; context and autoplay rows keep their own scheme. UI thread.</summary>
    internal static ulong MintQueuedItemId() => s_uids.MintQueued();

    /// <summary>The <c>queued_by</c> a queued row publishes: what its owner stated, else the signed-in user for a row this device
    /// queued (an item id we minted, never one an owner sent), else nothing (<see cref="QueueAttribution"/>).</summary>
    static string QueuedByOf(in QueueEdge edge)
    {
        if (edge.Provider != (byte)QueueProvider.Queue || edge.ItemId == 0) return "";
        bool carried = s_uids.TryQueuedBy(edge.ItemId, out string stated);
        return QueueAttribution.QueuedBy(stated, queuedHere: !carried, CanonicalUser());
    }

    /// <summary>The autoplay answers' stations and decision ids, by the rows they produced.</summary>
    static readonly AutoplayBook s_autoplay = new();

    /// <summary>A row's table version with its slot, so a row that moved and a row that changed both move the key.</summary>
    static ulong RowVersion(EntityRef row)
    {
        if (row.IsNone) return 0;
        Table? table = Entities.TableFor(row.Kind);
        uint version = table is not null && (uint)row.Slot < (uint)table.Count ? table.Version[row.Slot] : 0;
        return ((ulong)(uint)row.Slot << 32) | version;
    }

    /// <summary>One queue row → its wire row: the identity, the uid exactly as it was booked, the provenance, and the display
    /// picks the catalog already holds (a row it has not fetched carries its uri alone, as 0.2.9's placeholder did).</summary>
    static WireRow RowOf(EntityRef row, in QueueEdge edge, EntityId id = default)
    {
        if (id.IsEmpty) id = row.Id;
        var provider = (QueueProvider)edge.Provider;
        string? uid = s_uids.TextOf(edge.ItemId);
        string? decision = provider == QueueProvider.Autoplay ? s_autoplay.DecisionOf(edge.ItemId) : null;
        string? queuedBy = provider == QueueProvider.Queue ? QueuedByOf(in edge) : null;
        Scope? scope = Entities.Current;
        if (row.IsNone || scope is null) return new WireRow(id, edge.ItemId, uid, provider, decisionId: decision, queuedBy: queuedBy);

        if (row.Kind == EntityKind.Track && (uint)row.Slot < (uint)scope.Tracks.Count)
        {
            var track = new Track(row.Slot);
            // A Wavee local file (#240 §3.14): no artist or album entity, so its names are its tags', and its wire name is minted from them.
            if (id.Provider == EntityProvider.Local && LocalUriOf(track) is { } local)
                return new WireRow(id, edge.ItemId, uid, provider, Interned(track.TitleId), local.Artist, local.Album, null, default, default,
                    decision, queuedBy, local.Uri);
            string? artistName = null, albumTitle = null, image = Interned(track.ImageId);
            EntityId artistId = default, albumId = default;
            ReadOnlySpan<int> artists = track.ArtistSlots;
            if (artists.Length > 0 && artists[0] > 0 && artists[0] < scope.Artists.Count)
            {
                var artist = new Artist(artists[0]);
                artistName = Interned(artist.NameId);
                artistId = artist.Id;
            }
            int container = track.AlbumSlot;
            if (container > 0 && track.IsPodcast && container < scope.Shows.Count)
            {
                var show = new Show(container);
                albumTitle = Interned(show.TitleId);
                albumId = show.Id;
                image ??= Interned(show.ImageId);
            }
            else if (container > 0 && !track.IsPodcast && container < scope.Albums.Count)
            {
                var album = new Album(container);
                albumTitle = Interned(album.TitleId);
                albumId = album.Id;
                image ??= Interned(album.ImageId);
            }
            return new WireRow(id, edge.ItemId, uid, provider, Interned(track.TitleId), artistName, albumTitle, image, albumId, artistId, decision, queuedBy);
        }

        if (row.Kind == EntityKind.Episode && (uint)row.Slot < (uint)scope.Episodes.Count)
        {
            var episode = new Episode(row.Slot);
            Show show = episode.Show;
            bool known = show.Slot > 0 && show.Slot < scope.Shows.Count;
            string? showTitle = known ? Interned(show.TitleId) : null;
            // The row's "artist" is the show's PUBLISHER: a podcast's publisher, an audiobook's author (SHOW_V4 field 66 carries the
            // author for a book). The show's own name rides album_title only; it used to be written as the author too.
            string? publisher = known ? Interned(show.PublisherId) : null;
            string? image = Interned(episode.ImageId) ?? (known ? Interned(show.ImageId) : null);
            return new WireRow(id, edge.ItemId, uid, provider, Interned(episode.TitleId), publisher, showTitle, image,
                known ? show.Id : default, decisionId: decision, queuedBy: queuedBy);
        }
        return new WireRow(id, edge.ItemId, uid, provider, decisionId: decision, queuedBy: queuedBy);
    }

    static string? Interned(StringId id) => id.IsEmpty ? null : Entities.Strings.Resolve(id);

    /// <summary>A context row of the playing lexicon session carries the keys its page stated (plan-dj §1.9): the DJ book's, by item id.
    /// Every other row comes back as it was (a lookup that misses: the book holds only DJ rows).</summary>
    static WireRow DjKeysOn(WireRow row)
        => row.Provider == QueueProvider.Context && Dj.RowOf(row.ItemId) is { } dj ? row.WithDj(dj.Keys)
           : row.Provider == QueueProvider.Narration && Dj.NarrationOf(row.ItemId) is { } sp ? row.WithNarration(Dj.WireOf(sp))   // the item, as the official player names it
           : row;

    /// <summary>A Wavee local file's names and its <c>spotify:local:</c> name, as the official client names a file (#240 E1, E4): its artist
    /// line and album from its tags (<see cref="Playlist.LocalNamesOf"/>), its title, its length truncated to seconds. Null when it has no
    /// title (it is then left out, as before) or its name would not fit. UI thread (reads the row's uri and the interner).</summary>
    internal static (string Uri, string? Artist, string? Album)? LocalUriOf(Track track)
    {
        // An indexed file is named by its OWN names (LocalLibrary.LocalUriOfFile): what its row shows (a rename, the file name's split, an
        // accepted match's Spotify info) is Wavee's, never the name other devices and reports match the file by.
        if (LocalLibrary.TryLocalIdOf(track.Uri.Text, out long localId))
            return LocalLibrary.LocalUriOfFile(localId) is { } own ? (own.Uri, own.Artist.Length > 0 ? own.Artist : null, own.Album.Length > 0 ? own.Album : null) : null;
        string? title = Interned(track.TitleId);
        if (string.IsNullOrEmpty(title)) return null;
        (string artist, string album) = Playlist.LocalNamesOf(track.Uri.Text);
        Span<byte> utf8 = stackalloc byte[Spotify.Egress.MaxLocalUriBytes];
        int n = Spotify.Egress.LocalTrackUri(artist, album, title, track.DurationMs, utf8);
        if (n <= 0) return null;
        return (Encoding.UTF8.GetString(utf8[..n]), artist.Length > 0 ? artist : null, album.Length > 0 ? album : null);
    }

    // ── 2. the queue revision and the ids ─────────────────────────────────────────────────────────────────────────────

    static ulong s_revision;
    static Scope? s_revisionScope;
    static uint s_revisionQueue;
    static int s_revisionCursor;
    static EntityId s_revisionCurrent;
    static bool s_revisionShuffle;
    static RepeatMode s_revisionRepeat;

    /// <summary><c>queue_revision</c>: a random 64-bit start (0.2.9), moved by one whenever the queue, the deck row, the
    /// shuffle or the repeat mode changed since the last capture — exactly when a controller's cached queue went stale.</summary>
    static ulong RevisionNow()
    {
        Scope? scope = Entities.Current;
        uint queueVersion = scope is null ? 0 : Queue.Version;
        bool same = s_revision != 0 && ReferenceEquals(scope, s_revisionScope) && queueVersion == s_revisionQueue
                    && s_state.Cursor.Index == s_revisionCursor && s_state.CurrentId.Equals(s_revisionCurrent)
                    && s_state.Shuffle == s_revisionShuffle && s_state.Repeat == s_revisionRepeat;
        if (same) return s_revision;
        s_revision = s_revision == 0 ? (ulong)Random.Shared.NextInt64(1, long.MaxValue) : s_revision + 1;
        s_revisionScope = scope;
        s_revisionQueue = queueVersion;
        s_revisionCursor = s_state.Cursor.Index;
        s_revisionCurrent = s_state.CurrentId;
        s_revisionShuffle = s_state.Shuffle;
        s_revisionRepeat = s_state.Repeat;
        return s_revision;
    }

    static WireIds s_wireIds;
    /// <summary>The session id the inbound play now being started was offered (<c>options.session_id</c>); zero = none.
    /// <see cref="StartContext"/> sets it just before its Play step, <see cref="WireStarted"/> takes it.</summary>
    static UInt128 s_wireOffered;

    /// <summary>A row's audio began (the play report's Started, UI thread): a new <c>playback_id</c> for it, and the
    /// session <see cref="PlayerSession.NextSession"/> names — a new one (<c>session_id</c>, <c>session_command_id</c>, the
    /// interaction and page-instance ids) for a local play, a transfer or a remote play with no offer; the offered one for a
    /// remote play that carries one; the same one for everything that advances.</summary>
    static void WireStarted(SessionCause cause)
    {
        UInt128 offered = s_wireOffered;
        s_wireOffered = default;
        UInt128 session = PlayerSession.NextSession(s_wireIds.SessionId, cause, offered, Random128);
        UInt128 playback = Random128();
        s_wireIds = session == s_wireIds.SessionId
            ? s_wireIds with { PlaybackId = playback }
            : new WireIds(session, playback, Random128(), Random128(), Random128());
    }

    /// <summary>The wire's <c>playback_id</c> as the 16 bytes the play registration is keyed by — one id for both, as 0.2.9
    /// had it (<c>e.Ids.PlaybackIdHex</c>).</summary>
    static byte[] PlaybackIdBytes()
    {
        byte[] bytes = new byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, s_wireIds.PlaybackId == UInt128.Zero ? Random128() : s_wireIds.PlaybackId);
        return bytes;
    }

    static UInt128 Random128()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        UInt128 value = BinaryPrimitives.ReadUInt128BigEndian(bytes);
        return value == UInt128.Zero ? UInt128.One : value;
    }

    // ── 3. the foreign owner's queue and the forwards (G-248) ─────────────────────────────────────────────────────────

    /// <summary>The queue the foreign owner's last cluster stated — the rows a forwarded <c>set_queue</c> must echo back
    /// verbatim (uid and provenance kept), and the revision it must quote. Copied out of the pooled cluster buffer into
    /// grow-only arrays, so a heartbeat allocates nothing after the first push. UI thread.
    ///
    /// <para>Each row keeps its whole <c>ProvidedTrack</c> as the owner sent it (remote-play plan 5.2): the official client's
    /// set_queue echoes the owner's rows with their own provider (<c>context</c>, <c>queue</c> or <c>autoplay</c>), their 12-52
    /// metadata keys, their removed/blocked lists and album/artist uris (moreptions.saz 794, qoptions.saz 58). Wavee echoed
    /// uri + uid only, every row not queued relabelled <c>context</c>, so after a "Play next" the owner's autoplay run came
    /// back as its context, without its metadata (gap analysis 2.1).</para></summary>
    sealed class ForeignQueue
    {
        public const int MaxRows = 128;

        byte[] _text = new byte[8192];
        int _textLength, _revisionStart, _revisionLength;
        readonly (int Uri, int UriLength, int Uid, int UidLength, bool Queued, bool Autoplay, int By, int ByLength, int Raw, int RawLength)[] _rows
            = new (int, int, int, int, bool, bool, int, int, int, int)[2 * MaxRows];
        ulong _stamp;

        public int PrevCount { get; private set; }
        public int NextCount { get; private set; }
        /// <summary>Did the last <see cref="Take"/> move the owner's (session id, queue revision) stamp — a new playback
        /// session, or its queue was edited (by anyone, a forwarded Play next included)? True after a <see cref="Clear"/>
        /// too, so the first cluster of a mirror always re-derives the rows.</summary>
        public bool Changed { get; private set; } = true;

        public void Clear() { Reset(); _stamp = 0; Changed = true; }

        void Reset() { _textLength = 0; _revisionLength = 0; PrevCount = 0; NextCount = 0; }

        public void Take(ClusterBuffer buffer, in Spotify.Decode.ClusterDelta delta)
        {
            Reset();
            ulong stamp = Playback.DeviceHash(buffer.Utf8(delta.SessionId)) * 31UL + Playback.DeviceHash(buffer.Utf8(delta.QueueRevision)) + 1UL;
            Changed = stamp != _stamp;
            _stamp = stamp;
            (_revisionStart, _revisionLength) = Add(buffer.Utf8(delta.QueueRevision));
            ReadOnlySpan<ClusterTrack> prev = buffer.Tracks(delta.PrevStart, delta.PrevCount);
            ReadOnlySpan<ClusterTrack> next = buffer.Tracks(delta.NextStart, delta.NextCount);
            int p = Math.Min(prev.Length, MaxRows), q = Math.Min(next.Length, MaxRows);
            for (int k = prev.Length - p; k < prev.Length; k++) Put(PrevCount++, buffer, in prev[k]);
            for (int k = 0; k < q; k++) Put(MaxRows + NextCount++, buffer, in next[k]);
        }

        void Put(int slot, ClusterBuffer buffer, in ClusterTrack track)
        {
            var (uri, uriLength) = Add(buffer.Utf8(track.Uri));
            var (uid, uidLength) = Add(buffer.Utf8(track.Uid));
            var (by, byLength) = Add(buffer.Utf8(track.QueuedBy));
            var (raw, rawLength) = Add(buffer.Utf8(track.Raw));
            ReadOnlySpan<byte> provider = buffer.Utf8(track.Provider);
            _rows[slot] = (uri, uriLength, uid, uidLength, provider.SequenceEqual("queue"u8), provider.SequenceEqual("autoplay"u8), by, byLength,
                raw, rawLength);
        }

        (int, int) Add(ReadOnlySpan<byte> utf8)
        {
            if (_textLength + utf8.Length > _text.Length) Array.Resize(ref _text, Math.Max(_text.Length * 2, _textLength + utf8.Length));
            utf8.CopyTo(_text.AsSpan(_textLength));
            int start = _textLength;
            _textLength += utf8.Length;
            return (start, utf8.Length);
        }

        /// <summary><c>queue_revision</c> as the uint64 it is on the wire (0 when the cluster stated none).</summary>
        public ulong Revision
            => Utf8Parser.TryParse(_text.AsSpan(_revisionStart, _revisionLength), out ulong value, out _) ? value : 0UL;

        /// <summary>The rows as the body writer takes them — COLD (a user's queue click): strings made here, and each row's
        /// <c>ProvidedTrack</c> copied out whole, so the set_queue echoes the owner's own row (5.2).</summary>
        public Spotify.Connect.QueueWireRow[] Rows(bool next)
        {
            int count = next ? NextCount : PrevCount, offset = next ? MaxRows : 0;
            var rows = new Spotify.Connect.QueueWireRow[count];
            for (int k = 0; k < count; k++)
            {
                var r = _rows[offset + k];
                rows[k] = new Spotify.Connect.QueueWireRow(Encoding.UTF8.GetString(_text, r.Uri, r.UriLength),
                    Encoding.UTF8.GetString(_text, r.Uid, r.UidLength), r.Queued,
                    r.RawLength > 0 ? _text.AsSpan(r.Raw, r.RawLength).ToArray() : null);
            }
            return rows;
        }

        /// <summary>One row's uri, RAW — no string until a caller actually needs one. What bug I's cluster seed reads
        /// (`Playback.Host.Remote.cs`'s <c>SeedFromForeignQueue</c>) to pack a queue row without paying for
        /// <see cref="Rows"/>'s whole array of strings first.</summary>
        public ReadOnlySpan<byte> Utf8Uri(bool next, int index) => Slice(next, index, uid: false);

        /// <inheritdoc cref="Utf8Uri(bool,int)"/>
        public ReadOnlySpan<byte> Utf8Uid(bool next, int index) => Slice(next, index, uid: true);

        /// <summary>Which of the rows carrying this row's uid it is, counted outward from the deck: 0, 1, 2, ... through the
        /// next tracks, −1, −2, ... back through the history (<see cref="UidBook.ItemIdOf(ReadOnlySpan{byte}, int)"/>). An
        /// owner repeating its context sends every lap with the same uids, so the uid alone names several rows. 0 for a row
        /// with no uid. Cold (a mirror replace): a scan of the side's rows ahead of it.</summary>
        public int UidOccurrence(bool next, int index)
        {
            ReadOnlySpan<byte> uid = Slice(next, index, uid: true);
            if (uid.IsEmpty) return 0;
            int laps = 0;
            if (next)
            {
                for (int k = 0; k < index; k++) if (Slice(true, k, uid: true).SequenceEqual(uid)) laps++;
                return laps;
            }
            for (int k = index + 1; k < PrevCount; k++) if (Slice(false, k, uid: true).SequenceEqual(uid)) laps++;
            return -1 - laps;
        }

        /// <summary>Was this row the mirrored device's OWN user queue ("Next in queue"), by its wire provenance?</summary>
        public bool IsQueued(bool next, int index) => _rows[(next ? MaxRows : 0) + index].Queued;

        /// <summary>The row's <c>queued_by</c> exactly as the owner stated it, RAW; empty when it stated none. Kept so a row we
        /// mirror and re-announce is not relabelled as ours.</summary>
        public ReadOnlySpan<byte> Utf8QueuedBy(bool next, int index)
        {
            var r = _rows[(next ? MaxRows : 0) + index];
            return r.ByLength > 0 ? _text.AsSpan(r.By, r.ByLength) : default;
        }

        /// <summary>Was this row the owner's autoplay tail, by its wire provenance?</summary>
        public bool IsAutoplay(bool next, int index) => _rows[(next ? MaxRows : 0) + index].Autoplay;

        ReadOnlySpan<byte> Slice(bool next, int index, bool uid)
        {
            var r = _rows[(next ? MaxRows : 0) + index];
            return uid ? (r.UidLength > 0 ? _text.AsSpan(r.Uid, r.UidLength) : default) : _text.AsSpan(r.Uri, r.UriLength);
        }
    }

    static readonly ForeignQueue s_foreign = new();

    /// <summary>The rows staged for a forward; the reducer's effect names a run of them (offset in the high word).</summary>
    static readonly List<EntityId> s_forward = new();

    /// <summary>"Add to queue" / "Play next" while ANOTHER device owns playback (G-248): the rows go to that device as a
    /// Connect command instead of into our stale local queue. UI thread. True when the rows were handed to the reducer to
    /// forward (the owner is foreign and at least one row is a Spotify playable) — the caller's "added" toast; false when
    /// playback routes locally and the caller writes its own queue.</summary>
    public static bool QueueToOwner(ReadOnlySpan<EntityRef> rows, bool next)
    {
        if (s_state.Own.Kind != Owner.Foreign || rows.IsEmpty) return false;
        int offset = s_forward.Count;
        foreach (EntityRef row in rows)
        {
            EntityId id = row.Id;
            if (id.IsPlayable && id.Provider == EntityProvider.Spotify) s_forward.Add(id);
        }
        int count = s_forward.Count - offset;
        if (count == 0) return false;
        Post(Input.QueueToOwner(count, next, offset, FrameNowMs()));
        return true;
    }

    /// <summary>The reducer forwarded a staged run (<see cref="DoQueueToOwner"/>): one track appended is <c>add_to_queue</c>;
    /// otherwise a <c>set_queue</c> of the owner's own queue with the run spliced in — at the head of its queued rows for
    /// "play next", after them for an append (0.2.9's splice). The body is built here, sent on an api thread.</summary>
    static void ForwardQueue(string target, ulong device, RemoteCmd cmd, long arg, bool next)
    {
        int offset = (int)(arg >> 32), count = (int)(arg & 0xFFFF_FFFF);
        if (offset < 0 || count <= 0 || offset + count > s_forward.Count) return;
        if (cmd == RemoteCmd.AddToQueue)
        {
            string uri = s_forward[offset].Text;
            RunForward(RemoteVerb.Queue, device, () => Answered(RemoteVerb.Queue, device,
                Spotify.Connect.AddToQueue(target, uri, CancellationToken.None)));
            return;
        }
        var added = new Spotify.Connect.QueueWireRow[count];
        for (int k = 0; k < count; k++) added[k] = new Spotify.Connect.QueueWireRow(s_forward[offset + k].Text, "", Queued: true);
        Spotify.Connect.QueueWireRow[] prev = s_foreign.Rows(next: false);
        Spotify.Connect.QueueWireRow[] rows = Spotify.Connect.SpliceQueued(s_foreign.Rows(next: true), added, next ? 0 : int.MaxValue);
        ulong revision = s_foreign.Revision;
        RunForward(RemoteVerb.Queue, device, () => Answered(RemoteVerb.Queue, device,
            Spotify.Connect.SetQueue(target, revision, prev, rows, CancellationToken.None)));
    }

    // ── 4. the BecameInactive a sign-out owes (G-036) ─────────────────────────────────────────────────────────────────

    /// <summary>UI thread, BEFORE the sign-out is folded (<c>Spotify.Connect.RetireThen</c>): the inactive PUT this device
    /// owes the cluster when playback is OURS. False — nothing owed — when another device or nobody owns playback. The
    /// reducer's own <c>Release(Logout)</c> still runs after; its announce finds no connection and sends nothing twice.</summary>
    public static bool RetireForSignOut(out Snapshot inactive)
    {
        inactive = default;
        if (s_state.Own.Kind != Owner.Us) return false;
        int finalPosition = s_state.Position(FrameNowMs());
        if (IsSpotifyEpisode(s_state.CurrentId)) LeaveEpisode(s_state.CurrentId, finalPosition, UnixNowMs(), "shutdown");
        if (s_registration.Open) Spotify.Telemetry.Ended(ref s_registration, finalPosition, "logout");
        s_registration = default;
        s_registeredId = default;
        ArmProgressMirror(false);
        var device = new WireExtras(null, 0, default, Platform.Settings.Get(Platform.Keys.PrivateSession), OutputDeviceName(), null);
        inactive = Snapshot.Retiring(in s_state, in s_identity, UnixNowMs(), in device);
        return true;
    }

    // ── 5. the deck across a scope switch (G-241) ─────────────────────────────────────────────────────────────────────

    /// <summary>The scope the deck's and the queue's SLOTS belong to. A slot means nothing in another scope's table.</summary>
    static Scope? s_boundScope;

    /// <summary>Carry the deck across an <c>Entities.Switch</c> (G-241). The boot scope has no market and tier 0, so the
    /// first welcome ALWAYS switches — and the launch restore (or anything played from store-warmed pages before the login)
    /// lived in the scope that just went: the new scope's queue is empty and <c>State.Current</c> names a slot in an
    /// unrelated table. This re-lays the queue from the retired scope's rows BY IDENTITY (their item ids, uids and buckets
    /// kept), re-slots the deck row and its cursor, and lets the next drain re-arm what plays next — and it is what the
    /// window above reads, so a PUT never names another scope's rows. A Boot is not a switch (its scope epoch restarts), so
    /// a fresh graph never inherits a queue. UI thread; a reference compare when nothing switched. The drain, the hello, a
    /// held-rows play, a restore and an append call it first; <c>Spotify.Session</c>'s welcome effect should call it
    /// straight after the switch.</summary>
    public static void Rebind()
    {
        Scope? scope = Entities.Current;
        if (scope is null || ReferenceEquals(scope, s_boundScope)) return;
        Scope? retired = s_boundScope;
        s_boundScope = scope;
        if (retired is null || scope.Epoch <= retired.Epoch) return;   // a Boot, not a Switch: nothing carries over
        if (!string.IsNullOrEmpty(retired.Key.Account) && !string.IsNullOrEmpty(scope.Key.Account)
            && !string.Equals(retired.Key.Account, scope.Key.Account, StringComparison.Ordinal))
        {
            Apply(Input.Release(ReleaseCause.Logout));
            return;
        }

        int cursor = s_state.Cursor.IsNone ? -1 : s_state.Cursor.Index, landed = -1, n = 0;
        ReadOnlySpan<int> targets = retired.Edges.Queue.Targets(Queue.Session);
        ReadOnlySpan<QueueEdge> edges = retired.Edges.Queue.Payload(Queue.Session);
        int count = Math.Min(targets.Length, edges.Length);
        int[] packed = ArrayPool<int>.Shared.Rent(Math.Max(1, count));
        QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(Math.Max(1, count));
        EntityRef[] laid = ArrayPool<EntityRef>.Shared.Rent(Math.Max(1, count));
        try
        {
            for (int k = 0; k < count; k++)
            {
                EntityId id = IdIn(retired, Queue.Unpack(targets[k]));
                EntityRef row = id.IsPlayable ? Entities.Ref(id) : default;
                int target = row.IsNone ? 0 : Queue.Pack(row);
                if (target == 0) continue;
                if (k == cursor) landed = n;
                packed[n] = target;
                rows[n] = edges[k];
                laid[n] = row;
                n++;
            }
            if (n > 0)
            {
                Queue.Replace(packed.AsSpan(0, n), rows.AsSpan(0, n));
                // The retired scope's fetches were refused under its epoch: ask this scope for every row, deck first.
                EnsureRestoredIdentities(laid.AsSpan(0, n), Math.Max(0, landed));
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(packed);
            ArrayPool<QueueEdge>.Shared.Return(rows);
            ArrayPool<EntityRef>.Shared.Return(laid);
        }

        s_state.Current = s_state.CurrentId.IsEmpty ? default : Entities.Ref(s_state.CurrentId);
        s_state.Cursor = landed >= 0 && Queue.RefAt(landed) == s_state.Current ? Queue.CursorOf(landed) : QueueCursor.None;
        s_orderRefs = null;                               // packed targets of the retired scope: meaningless now
        s_orderRows = null;
        s_followScope = null;
        s_queueVersion = 0;
        s_watchId = default;
        if (!s_state.CurrentId.IsEmpty) EnsureRow(s_state.CurrentId);
        Log.Info("playback", "deck rebound across a scope switch: rows=" + n + " cursor=" + s_state.Cursor.Index
            + " current=" + (s_state.Current.IsNone ? "none" : "kept"));
        if (!s_draining) { Publish(); RequestDrain(); }
    }

    /// <summary>A packed queue row's identity in a RETIRED scope — its own tables, not the current ones.</summary>
    static EntityId IdIn(Scope scope, EntityRef row)
    {
        if (row.IsNone) return default;
        Table? table = row.Kind switch
        {
            EntityKind.Track => scope.Tracks,
            EntityKind.Episode => scope.Episodes,
            _ => null,
        };
        return table is not null && (uint)row.Slot < (uint)table.Count ? table.Id[row.Slot] : default;
    }

    // ── 6. test seam ──────────────────────────────────────────────────────────────────────────────────────────────────

    static void ResetWireForTests()
    {
        s_window = null;
        s_windowScope = null;
        s_windowCursor = int.MinValue;
        s_revision = 0;
        s_revisionScope = null;
        s_wireIds = default;
        s_wireOrigin = null;
        s_wireOriginContext = default;
        s_foreignOrigin = null;
        s_foreignOriginContext = default;
        s_foreignOriginHash = 0;
        s_autoplay.Clear();
        s_wireOffered = default;
        s_foreign.Clear();
        s_forward.Clear();
    }
}
