using System.Globalization;
using System.Text.Json.Nodes;
using FluentGpu.Foundation;

namespace Wavee;

internal static partial class HostSearch
{
    static int s_localIndexVersion = -1;
    static (LocalEntry Entry, string Artist)[] s_localSnapshot = [];

    static void AddLocal(View view, Query query)
    {
        int version = LocalLibrary.Index.Version;
        if (s_localIndexVersion != version)
        {
            s_localSnapshot = LocalLibrary.Index.Snapshot()
                .Select(static entry => (entry, string.Join(", ", entry.Tags.Artists))).ToArray();
            s_localIndexVersion = version;
        }
        view.Partial = LocalLibrary.Scanning;
        foreach (var (entry, artist) in s_localSnapshot)
        {
            var tags = entry.Tags;
            // The same tag columns support matching and projection. A handle is minted only for a matching file.
            var row = new Candidate(default, Kind.Track, Source.Local, "indexed_file", entry.MatchTitle,
                tags.DurationMs, artist, tags.Album, tags.Year, LocalId: entry.LocalId,
                Playable: entry.State == LocalState.Present && entry.Playable);
            if (!Matches(row, query)) continue;
            EntityId id = EntityId.Parse(LocalLibrary.UriOf(entry.LocalId));
            // The scan commits before the writer publishes the playable row and its path.
            EntityRef track = Entities.Ref(id);
            if (track.IsNone || LocalLibrary.LocalIdOf(id) != entry.LocalId)
            {
                view.Partial = true;
                continue;
            }
            view.Items.Add(row with { Id = id, Playable = row.Playable && new Track(track.Slot).IsPlayable });
        }
    }

    static void AddLiked(View view, Source source = Source.Liked)
    {
        User me = User.Me;
        if (!me.IsValid) { view.Failed = true; return; }
        var edges = Entities.Current.Edges.Liked;
        var readiness = edges.Readiness(me.Slot);
        view.Observe(readiness);
        bool online = Spotify.Current.IsOnline;
        if (readiness == EdgeState.Unknown && online) Entities.EnsureEdge(FetchEdge.Liked, me.Slot);
        if (readiness == EdgeState.Unknown && !online) { view.Pending = false; view.Failed = true; }
        foreach (int slot in me.LikedTrackSlots)
        {
            if (me.PendingOf(LibraryEdgeKind.Liked, slot) != EdgePending.None) { view.Partial = true; continue; }
            Add(view, new EntityRef(EntityKind.Track, slot), source, "saved_track");
        }
    }

    static void AddLibrary(View view, Kind kind)
    {
        User me = User.Me;
        if (!me.IsValid) { view.Failed = true; return; }
        bool online = Spotify.Current.IsOnline;
        var root = me.RootlistReadiness;
        if (root == EdgeState.Unknown)
        {
            if (online) Entities.EnsureEdge(FetchEdge.Rootlist, me.Slot);
            else root = EdgeState.Failed;
        }
        view.Observe(root);
        var rootRows = me.Rootlist;
        var rootSlots = me.RootlistSlots;
        for (int i = 0; i < rootRows.Length && i < rootSlots.Length; i++)
        {
            ref readonly RootlistEdge entry = ref rootRows[i];
            switch ((RootlistKind)entry.Kind)
            {
                case RootlistKind.Item when kind is Kind.Any or Kind.Playlist:
                    Add(view, new EntityRef(EntityKind.Playlist, rootSlots[i]), Source.Library, "library_title", Rank: 20);
                    break;
                case RootlistKind.FolderStart when kind is Kind.Any or Kind.Folder:
                    StringId text = entry.FolderId.IsEmpty
                        ? Entities.Strings.Intern(Platform.Args.Fake
                            ? Spotify.Library.Automation.FakeFolderIdAt(entry.Position)
                            : "wavee:folder:position:" + entry.Position.ToString(CultureInfo.InvariantCulture))
                        : entry.FolderId;
                    EntityId id = EntityId.ForText(EntityKind.List, EntityProvider.Spotify, text);
                    view.Items.Add(new Candidate(id, Kind.Folder, Source.Library, "library_title",
                        Entities.Strings.Resolve(entry.FolderName), Playable: false, Rank: 20));
                    break;
            }
        }

        if (kind == Kind.Folder) return;
        ObserveLibrary(LibraryEdgeKind.Pins, FetchEdge.Pins);
        var pins = me.PinSlots;
        var pinEdges = me.PinEdges;
        for (int i = 0; i < pins.Length && i < pinEdges.Length; i++)
        {
            EntityKind target = User.EntityKindOf((PinKind)pinEdges[i].Flags);
            if (target == EntityKind.Unknown || (kind == Kind.Playlist && target != EntityKind.Playlist)) continue;
            Add(view, new EntityRef(target, pins[i]), Source.Library, "pinned", Rank: 20);
        }
        if (kind == Kind.Any)
        {
            ObserveLibrary(LibraryEdgeKind.SavedAlbums, FetchEdge.SavedAlbums);
            ObserveLibrary(LibraryEdgeKind.FollowedArtists, FetchEdge.FollowedArtists);
            foreach (int album in me.SavedAlbumSlots)
                Add(view, new EntityRef(EntityKind.Album, album), Source.Library, "saved_album", Rank: 20);
            foreach (int artist in me.FollowedArtistSlots)
                Add(view, new EntityRef(EntityKind.Artist, artist), Source.Library, "followed_artist", Rank: 20);
        }

        void ObserveLibrary(LibraryEdgeKind relation, FetchEdge fetch)
        {
            EdgeState state = me.Readiness(relation);
            if (state == EdgeState.Unknown)
            {
                if (online) Entities.EnsureEdge(fetch, me.Slot);
                else state = EdgeState.Failed;
            }
            view.Observe(state);
        }
    }

    static void AddRecents(View view, Kind kind, bool rankContexts)
    {
        Recents recents = Recents.Me;
        if (recents.Slot <= Table.None) { view.Failed = true; return; }
        EdgeState readiness = recents.Readiness;
        if (readiness == EdgeState.Unknown)
        {
            if (Spotify.Current.IsOnline) Entities.EnsureEdge(FetchEdge.Recents, recents.Slot);
            else readiness = EdgeState.Failed;
        }
        view.Observe(readiness);
        if (recents.Count == 0) return;

        var rows = RecentsSnapshot.Of(in recents);
        var counts = new Dictionary<EntityId, (EntityRef Row, int Count, long PlayedAt)>();
        for (int i = 0; i < rows.Count; i++)
        {
            ref readonly RecentsEdge row = ref rows.Rows[i];
            if (row.Why != RecentsReason.Played) continue;
            Observe(row.PlayedAtMs);
            var members = rows.MembersOf(i);
            foreach (ref readonly var member in members) Observe(member.PlayedAtMs);

            EntityRef target = RecentsView.EntitySlotOf(rows, i);
            if (kind == Kind.Track)
            {
                if (target.Kind == EntityKind.Track)
                    Count(target, row.PlayedAtMs, 1);
                var targets = rows.MemberTargetsOf(i);
                for (int j = 0; j < members.Length && j < targets.Length; j++)
                    if (targets[j].Kind == EntityKind.Track)
                        Count(targets[j], members[j].PlayedAtMs, 1);
            }
            else if ((kind == Kind.Any || target.Kind == EntityKind.Playlist) && (!rankContexts || target.Kind == EntityKind.Playlist))
            {
                Count(target, row.PlayedAtMs, row.Shape == RecentsRowKind.Group ? Math.Max(1, row.ChildCount) : 1);
            }
        }
        foreach (var value in counts.Values)
            Add(view, value.Row, Source.Recent, rankContexts ? "history_plays" : "recently_played",
                PlayedAt: value.PlayedAt, Plays: value.Count, Rank: 10);

        void Count(EntityRef target, long playedAt, int contribution)
        {
            EntityId id = IdOf(target);
            if (id.IsEmpty) return;
            counts.TryGetValue(id, out var current);
            counts[id] = (target, current.Count + contribution, Math.Max(playedAt, current.PlayedAt));
        }
        void Observe(long playedAt)
        {
            if (playedAt <= 0) return;
            view.NewestPlay = Math.Max(view.NewestPlay, playedAt);
            view.OldestPlay = view.OldestPlay == 0 ? playedAt : Math.Min(view.OldestPlay, playedAt);
        }
    }

    static void AddCatalog(View view, Query query, int offset)
    {
        SearchFacet facet = query.Kind switch
        {
            Kind.Playlist => SearchFacet.Playlists,
            Kind.Track => SearchFacet.Tracks,
            _ => SearchFacet.All,
        };
        Search search = Entities.Search(query.Text, facet);
        var scope = Entities.Current;
        bool connected = Platform.Args.Fake || Spotify.Current.IsOnline;
        if (!search.Knows(SearchFields.Results))
        {
            if (!connected || PageReadiness.Stopped(scope.Searches.StateOf(search.Slot, (uint)SearchFields.Results)))
            {
                view.Failed = true;
                return;
            }
            Entities.Ensure(search, SearchFields.Results);
        }

        var edge = scope.Edges.SearchResult;
        var state = edge.Readiness(search.Slot);
        view.Observe(state);
        int count = Math.Min(search.ResultCount, Search.FacetHitCeiling);
        for (int i = 0; i < count; i++)
        {
            EntityRef target = search.ResultRef(i);
            if (query.Kind == Kind.Any && target.Kind is not (EntityKind.Track or EntityKind.Playlist or EntityKind.Album or EntityKind.Artist))
                continue;
            Add(view, target, Source.Catalog, "catalog_rank");
        }

        if (search.ResultCount > count) view.Partial = true;
        if (facet == SearchFacet.All || !Search.KeepsPaging(state, count) || !connected
            || edge.IsFailed(search.Slot)) return;
        view.CanPageProvider = true;
        int wanted = query.Order == Order.Relevance ? offset + query.Limit + 1 : Search.FacetHitCeiling;
        if (view.Items.Count(row => Matches(row, query)) < wanted)
        {
            Entities.EnsureEdge(FetchEdge.SearchResults, search.Slot, search.ResultCount);
            view.Pending = true;
        }
    }

    static EntityId IdOf(EntityRef target) => target.Kind == EntityKind.Collection
        ? EntityId.Parse(EntityUri.LikedCollection)
        : target.Id;

    static void Add(View view, EntityRef target, Source source, string reason,
        long PlayedAt = 0, int Plays = 0, int Rank = 0)
    {
        EntityId id = IdOf(target);
        if (id.IsEmpty || !id.IsContainer && !id.IsPlayable) return;
        Candidate row;
        switch (target.Kind)
        {
            case EntityKind.Track:
                var track = new Track(target.Slot);
                var album = track.Album;
                long localId = LocalLibrary.LocalIdOf(id);
                bool playable = track.IsPlayable;
                if (localId > 0 && LocalLibrary.Index.TryGet(localId, out LocalEntry? local))
                    playable &= local.State == LocalState.Present && local.Playable;
                row = new Candidate(id, Kind.Track, source, reason, track.Title, track.DurationMs, track.CreditLine,
                    album.IsValid ? album.Title : "", track.Year > 0 ? track.Year : album.IsValid ? album.Year : 0,
                    track.ImageId, localId, Playable: playable);
                break;
            case EntityKind.Playlist:
                var playlist = new Playlist(target.Slot);
                if (!playlist.CanView || !playlist.Live) return;
                row = new Candidate(id, Kind.Playlist, source, reason, Entities.Strings.Resolve(playlist.TitleId),
                    playlist.DurationMs, Image: playlist.ImageId, Count: playlist.TrackCount);
                break;
            case EntityKind.Album:
                var release = new Album(target.Slot);
                row = new Candidate(id, Kind.Album, source, reason, release.Title, Year: release.Year, Image: release.ImageId);
                break;
            case EntityKind.Artist:
                var artist = new Artist(target.Slot);
                row = new Candidate(id, Kind.Artist, source, reason, artist.Name, Image: artist.ImageId);
                break;
            case EntityKind.Episode:
                var episode = new Episode(target.Slot);
                row = new Candidate(id, Kind.Episode, source, reason, episode.Title, episode.DurationMs,
                    Image: episode.ImageId, Playable: (episode.Flags & EpisodeFlags.Unplayable) == 0);
                break;
            case EntityKind.Show:
                var show = new Show(target.Slot);
                row = new Candidate(id, Kind.Show, source, reason, show.Title, Image: show.ImageId);
                break;
            default:
                row = new Candidate(id, Kind.Collection, source, reason, LikedTitle());
                break;
        }
        view.Items.Add(row with { PlayedAt = PlayedAt, Plays = Plays, Rank = Rank });
    }

    static JsonObject Project(Candidate row, bool display)
    {
        var result = new JsonObject
        {
            ["handle"] = HostHandles.Entity(row.Id),
            ["kind"] = row.Kind.ToString().ToLowerInvariant(),
            ["source"] = row.Source == Source.MadeForYou ? "made_for_you" : row.Source.ToString().ToLowerInvariant(),
            ["reason"] = row.Reason,
            ["playable"] = row.Playable,
        };
        if (row.Duration > 0) result["durationMs"] = row.Duration;
        if (row.Count > 0) result["trackCount"] = row.Count;
        if (row.PlayedAt > 0) result["playedAtUtcMs"] = row.PlayedAt;
        if (row.Plays > 0) result["playsInWindow"] = row.Plays;
        if (display)
        {
            if (row.Title.Length > 0) result["title"] = row.Title;
            if (row.Artist.Length > 0) result["artists"] = row.Artist;
            if (row.Album.Length > 0) result["album"] = row.Album;
            if (row.Year > 0) result["releaseYear"] = row.Year;
            AddArtwork(result, row);
        }
        return result;
    }

    static void AddArtwork(JsonObject result, Candidate row)
    {
        string? image = Controls.ArtUrl(row.Image);
        if (Uri.TryCreate(image, UriKind.Absolute, out Uri? url) && url.Scheme == Uri.UriSchemeHttps
            && url.UserInfo.Length == 0 && url.Query.Length == 0 && url.Fragment.Length == 0)
        {
            result["artworkUrl"] = url.AbsoluteUri;
            return;
        }

        if (row.LocalId > 0) image = LocalArt.CoverUri(row.LocalId);
        if (!Uri.TryCreate(image, UriKind.Absolute, out url) || !url.IsFile) return;
        // The source can be a folder image outside the cache. Publish only the leaf of files Wavee owns.
        if (!string.Equals(Path.GetDirectoryName(url.LocalPath), LocalArt.CacheDir, StringComparison.OrdinalIgnoreCase)) return;
        result["thumbnailPath"] = "Cache/art/" + Path.GetFileName(url.LocalPath);
    }
}
