using System.Runtime.InteropServices;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

public readonly partial struct User
{
    /// <summary>Your Episodes, over the ONE track table (B2 plan §3.2/§3.5): the listen-later list is a real Spotify
    /// playlist (<see cref="Spotify.Podcasts.SavedPlaylistUri"/>), so once <see cref="Spotify.Podcasts.SavedState"/>
    /// discovers it the episodes are just <see cref="Track.TableSource.ForPlaylist"/> rows — the same selection bar,
    /// menu and row template as any other episode-carrying table, no bespoke list here any more. The states this
    /// component still owns are the ones ABOVE the table: has the listen-later playlist even been discovered yet
    /// (<see cref="Spotify.Podcasts.SavedReadState"/> Pending/Empty/Failed) — Ready hands off to the table, which then
    /// owns its OWN membership loading via the edge's state.
    /// <para>T10c1: the states' picture (the cold seed rows, the fade-only reveal) is the structure's `Library.SavedEpisodes` view (Classic: `ClassicLibrarySavedEpisodes`).</para>
    /// <para>A structure that draws its own list instead of the table (Zune's feed; WinUI's, owner 2026-12-30) reads the same episodes as plain rows
    /// (<see cref="FeedOf"/>) and acts through the props' verbs, which do what the table's rows do.</para></summary>
    [CoreHost]
    sealed class SavedEpisodesReader : Component
    {
        static readonly Track.TableProfile s_profile = Track.TableProfile.From(
            Detail.Config.Playlist with
            {
                Content = DetailContent.Episodes,
                Heart = HeartMode.None,
                Recommendations = false,
                ShowTempo = false,
                ShowVersions = false,
                PlaysColumnOptIn = false,
                ShowTrackArtist = false,
            });

        /// <summary>The one fixture the Fake demo carries for the listen-later playlist (present in
        /// <c>assets/spotify/playlists.json</c>); discovery itself is not faked (<see cref="Spotify.Podcasts.ReadSavedAsync"/>
        /// short-circuits under <c>--fake</c>), so this is the fixed point Fake mode resolves instead.</summary>
        const string FakeSavedUri = "spotify:playlist:37i9dQZF1FgnTBfUlzkeKt";

        /// <summary>The order a structure's own list was left in (oldest first), for this session: shared like <see cref="PodcastsMode"/>, so it is still there when the page is
        /// opened again.</summary>
        static readonly Signal<bool> s_oldestFirst = new(false);

        public override Element Render()
        {
            uint epoch = Entities.ScopeEpoch.Value;
            var read = UseResource(ct => Platform.Args.Fake
                ? Task.FromResult(new Spotify.Podcasts.Mutation(true, 200))
                : Spotify.Podcasts.ReadSavedAsync(ct), new Spotify.Podcasts.Mutation(false, 0), DepKey.From((int)epoch));

            string uri = Platform.Args.Fake ? FakeSavedUri : Spotify.Podcasts.SavedPlaylistUri;
            // Fake mode runs no discovery, so nothing else ever asks for the fixture playlist: its row is minted here (the factory allocates an empty row for an unseen uri, which
            // the effect below then fills), instead of waiting forever on a row nobody creates.
            int slot = uri.Length == 0 ? Table.None
                : Platform.Args.Fake ? Entities.Playlist(EntityId.Parse(uri)).Slot
                : Entities.Current.Playlists.TryGetSlot(EntityId.Parse(uri), out int s) ? s : Table.None;

            // Fake mode never runs discovery (ReadSavedAsync short-circuits to 501), so SavedState never reaches
            // Ready there — the fixture playlist's OWN membership edge is what Fake mode has, so a resolved slot is
            // Ready by itself.
            var state = Platform.Args.Fake
                ? (slot > Table.None ? Spotify.Podcasts.SavedReadState.Ready : Spotify.Podcasts.SavedReadState.Pending)
                : Spotify.Podcasts.SavedState;

            UseEffect(() =>
            {
                if (slot <= Table.None) return;
                if (Platform.Args.Fake) Entities.Ensure(new Playlist(slot), PlaylistFields.Identity | PlaylistFields.TrackCount);
                Entities.EnsureEdge(FetchEdge.PlaylistTracks, slot, 0);
                Fetch.Resume(new Playlist(slot).Id);   // opened: asked for once more if Spotify refused it
            }, DepKey.From(slot, (int)epoch));

            return Slots.View(ViewKeys.LibrarySavedEpisodes, new LibrarySavedEpisodesProps
            {
                Pending = state == Spotify.Podcasts.SavedReadState.Pending,
                Failed = state == Spotify.Podcasts.SavedReadState.Failed,
                Content = () => state == Spotify.Podcasts.SavedReadState.Ready && slot > Table.None
                    ? TableOf(slot)
                    : PodcastReaderUI.Quiet(Loc.Get(Strings.Podcast.Reader.SavedEmpty)),
                OnFailed = () => PodcastReaderUI.Failed(read.Refresh),
                Feed = () => FeedOf(slot),
                PlayEpisode = static uri => Playback.PlayOrToggleContext(uri),
                OpenEpisode = s_openPage,
                OpenShow = s_openPage,
                PlayFrom = (uri, order) => PlayFrom(slot, uri, order),
                EpisodeMenu = static uri => EpisodeOf(uri) is { IsValid: true } e ? Episode.Menu(e, new Episode.MenuOptions(ShowGoToShow: true)) : null,
                EpisodeDrag = PodcastPages.RowDrag,
                RetryEpisode = static uri => Episode.RetryRow(EpisodeOf(uri)),
                Retry = () =>
                {
                    read.Refresh();
                    if (slot <= Table.None) return;
                    Entities.RefreshEdge(FetchEdge.PlaylistTracks, slot);
                    Fetch.Resume(new Playlist(slot).Id);   // and the episodes, if Spotify refused them
                },
                OldestFirst = static () => s_oldestFirst,
            });
        }

        /// <summary>Opens the page of an episode or a show by its uri and title.</summary>
        static readonly Action<string, string> s_openPage = static (uri, title) =>
        {
            var id = EntityId.Parse(uri);
            if (id.IsValid) Shell.GoTo(Shell.For(new EntityUri(id), title));
        };

        /// <summary>The episode a row names, or an invalid one when no row of the table holds it.</summary>
        static Episode EpisodeOf(string uri)
            => EntityId.Parse(uri) is { IsValid: true } id && Entities.Current.Episodes.TryGetSlot(id, out int slot) ? new Episode(slot) : default;

        /// <summary>Play (or toggle) one of them and then the others in the order the list shows them, from the listen-later playlist, as the table's rows do
        /// (<c>Track.Table.StartVisible</c>): the queue mirrors the screen, and another device that owns playback is told the rows as shown.</summary>
        static void PlayFrom(int slot, string uri, IReadOnlyList<string> order)
        {
            var picked = EpisodeOf(uri);
            if (!picked.IsValid) return;
            Episode.Invoke(picked, () =>
            {
                var rows = new List<EntityRef>(order.Count);
                int start = -1;
                foreach (string shown in order)
                {
                    var e = EpisodeOf(shown);
                    if (!e.IsValid) continue;
                    if (e.Slot == picked.Slot) start = rows.Count;
                    rows.Add(new EntityRef(EntityKind.Episode, e.Slot));
                }
                if (start < 0) { start = 0; rows.Insert(0, new EntityRef(EntityKind.Episode, picked.Slot)); }
                var held = CollectionsMarshal.AsSpan(rows);
                Playback.PlayRows(held, start, slot > Table.None ? new Playlist(slot).Id : default, -1, Playback.ForwardsPlays ? FactsOf(slot, held) : null);
            });
        }

        /// <summary>What a play sent to another device says of each row beside its identity: the uid the list gave it and its place in the list. The order shown (groups, a filter)
        /// is neither a column's sort nor a text search, so it goes as the rows themselves.</summary>
        static Playback.PageFacts FactsOf(int slot, ReadOnlySpan<EntityRef> rows)
        {
            var edge = Entities.Current.Edges.PlaylistTracks;
            var targets = edge.Targets(slot);
            var payload = edge.Payload(slot);
            var at = new Dictionary<int, int>(targets.Length);
            for (int i = 0; i < targets.Length && i < payload.Length; i++)
                if (payload[i].Kind == PlaylistItemKind.Episode) at.TryAdd(targets[i], i);
            var uids = new StringId[rows.Length];
            var origins = new int[rows.Length];
            for (int i = 0; i < rows.Length; i++)
                if (at.TryGetValue(rows[i].Slot, out int o)) { uids[i] = payload[o].ItemId; origins[i] = o; }
            return new Playback.PageFacts(uids, origins, Track.SortSpec.Default, "", otherFilters: true);
        }

        /// <summary>The listen-later episodes as rows, newest published first (a reactive read: the membership, the episode table and the show names). Asks for the rest of a list that
        /// came in part and for the rows' identity and progress, like the table does; a track in a mixed list is not an episode and is left out.</summary>
        static LibraryEpisodesFeed FeedOf(int slot)
        {
            _ = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            _ = scope.Episodes.Changed.Value; _ = scope.Shows.Changed.Value;
            if (slot <= Table.None) return new LibraryEpisodesFeed(Array.Empty<LibraryEpisodeRow>(), 0);
            var state = scope.Edges.PlaylistTracks.Observe(slot);
            if (state is EdgeState.Unknown or EdgeState.Failed)
                return new LibraryEpisodesFeed(Array.Empty<LibraryEpisodeRow>(), 0) { Load = state == EdgeState.Failed ? PodcastLoad.Failed : PodcastLoad.Pending };
            var targets = scope.Edges.PlaylistTracks.Targets(slot);
            if (state == EdgeState.Partial) Entities.EnsureEdge(FetchEdge.PlaylistTracks, slot, targets.Length);
            var payload = scope.Edges.PlaylistTracks.Payload(slot);
            var episodes = new List<int>(targets.Length);
            for (int i = 0; i < targets.Length; i++)
                if (i < payload.Length && payload[i].Kind == PlaylistItemKind.Episode) episodes.Add(targets[i]);
            if (episodes.Count > 0) Entities.Ensure(MemoryMarshal.Cast<int, Episode>(CollectionsMarshal.AsSpan(episodes)), EpisodeFields.Identity | EpisodeFields.Progress);
            var items = new List<(int Published, LibraryEpisodeRow Row)>(episodes.Count);
            var shows = new Dictionary<int, (string Uri, long Visit)>();   // once per show: its uri's text, and when its page was last opened (an episode out since then is "New", as there)
            long total = 0;
            long now = Platform.Args.Fake ? Platform.Clock.SeedEpoch : DateTimeOffset.UtcNow.ToUnixTimeSeconds();   // the demo's fixed instant, so its dates group the same on any day
            var playing = Playback.CurrentId.Value;
            foreach (int e in episodes)
            {
                var ep = new Episode(e);
                if (!ep.IsValid) continue;
                float pct = ep.ProgressMs == int.MaxValue ? 1f : ep.DurationMs > 0 ? Math.Clamp(ep.ProgressMs / (float)ep.DurationMs, 0f, 1f) : 0f;
                byte status = (byte)(Episode.Rules.Played(pct) ? 2 : Episode.Rules.InProgress(pct) ? 1 : 0);
                long age = now - ep.PublishedAt;
                byte bucket = (byte)(age < 86_400L ? 0 : age < 7 * 86_400L ? 1 : 2);
                string show = ep.ShowSlot > Table.None ? new Show(ep.ShowSlot).Title : "";
                total += Math.Max(0, ep.DurationMs);
                string uri = ep.Uri.Text;
                var load = Episode.ReaderLoadState(ep) switch { LoadState.Ready => PodcastLoad.Ready, LoadState.Failed => PodcastLoad.Failed, _ => PodcastLoad.Pending };
                (string Uri, long Visit) of = ("", 0);
                if (ep.ShowSlot > Table.None && !shows.TryGetValue(ep.ShowSlot, out of))
                {
                    string text = new Show(ep.ShowSlot).Uri.Text;
                    shows.Add(ep.ShowSlot, of = (text, text.Length > 0 ? PodcastPages.LastVisitOf(text) : 0));
                }
                items.Add((ep.PublishedAt, new LibraryEpisodeRow(uri, ep.Title, show, Controls.ArtUrl(ep.ImageId) ?? "", Episode.DurationLabel(ep.DurationMs),
                    status == 1 ? Episode.LeftLabel(ep.ProgressMs, ep.DurationMs) : "", status, bucket, ep.Id == playing)
                {
                    Load = load, Episode = load == PodcastLoad.Ready ? PodcastPages.SavedEpisodeOf(ep, show, of.Visit) : null, ShowUri = of.Uri, PlayedAt = ep.PlayedAt,
                }));
            }
            items.Sort(static (a, b) => b.Published.CompareTo(a.Published));
            var rows = new LibraryEpisodeRow[items.Count];
            for (int i = 0; i < rows.Length; i++) rows[i] = items[i].Row;
            return new LibraryEpisodesFeed(rows, total);
        }

        Element TableOf(int slot) => Track.Table(new Track.TableArgs
        {
            Source = Track.TableSource.ForPlaylist(new Playlist(slot)),
            Profile = s_profile,
            ShowToolbar = false,
            Embedded = true,
            ScrollKey = "saved-episodes:" + slot,
        });
    }
}
