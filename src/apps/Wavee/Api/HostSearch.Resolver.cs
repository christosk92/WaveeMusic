using Wavee.HomeUi;

namespace Wavee;

internal static partial class HostSearch
{
    sealed record ResolvedDaylist(EntityId Id);
    static readonly TimeSpan DaylistRetryDelay = TimeSpan.FromSeconds(15);
    static uint s_daylistRequestAccount;
    static int s_daylistRequestedWindow;
    static long s_daylistRequestedAt;

    static View ReadResolve(Query query, int offset)
    {
        var (role, mix) = RoleOf(query.Text);
        var view = new View();
        if (role == Shortcut.Liked)
        {
            view.Items.Add(new Candidate(EntityId.Parse(EntityUri.LikedCollection), Kind.Collection,
                Source.Liked, "liked_songs", LikedTitle()));
            return view;
        }
        if (role == Shortcut.Recent)
        {
            AddRecents(view, Kind.Any, rankContexts: false);
            view.Items.Sort(static (a, b) => b.PlayedAt.CompareTo(a.PlayedAt));
            return view;
        }
        if (role == Shortcut.MostPlayed)
        {
            AddHome(view, Kind.Playlist, Shortcut.OnRepeat);
            if (view.Items.Count > 1) view.Items.RemoveRange(1, view.Items.Count - 1);
            var history = new View();
            AddRecents(history, Kind.Playlist, rankContexts: true);
            if (history.Items.OrderByDescending(row => row.Plays).ThenByDescending(row => row.PlayedAt)
                .FirstOrDefault() is { } top)
            {
                if (view.Items.Count > 0 && view.Items[0].Id == top.Id)
                    view.Items[0] = view.Items[0] with { Reason = "spotify_on_repeat_and_history_plays",
                        Plays = top.Plays, PlayedAt = top.PlayedAt };
                else view.Items.Add(top);
            }
            view.Pending |= history.Pending;
            view.Partial |= history.Partial;
            view.Failed |= history.Failed;
            view.OldestPlay = history.OldestPlay;
            view.NewestPlay = history.NewestPlay;
            view.Choice = view.Items.Count > 1;
            return view;
        }
        if (role != Shortcut.None)
        {
            AddHome(view, Kind.Playlist, role, mix);
            view.Choice = view.Items.Count > 1;
            return view;
        }

        // Personal and library names precede history and catalog results. An exact library title wins over
        // a history match. A tie at the first rank stays ambiguous and returns every candidate on the page.
        query = query with { Text = NameOf(query.Text) };
        AddLibrary(view, Kind.Any);
        AddRecents(view, Kind.Any, rankContexts: false);
        FilterAndSort(view, query);

        bool exact = view.Items.Count > 0 && Equal(view.Items[0].Title, query.Text);
        if (!exact && !view.Pending)
        {
            var catalog = new View();
            AddCatalog(catalog, query, offset);
            FilterAndSort(catalog, query);
            view.Pending = catalog.Pending;
            view.Partial |= catalog.Partial;
            view.Failed |= catalog.Failed;
            var seen = new HashSet<EntityId>(view.Items.Select(row => row.Id));
            foreach (Candidate candidate in catalog.Items)
                if (seen.Add(candidate.Id)) view.Items.Add(candidate);
        }

        if (view.Items.Count > 1)
        {
            var top = view.Items[0];
            var second = view.Items[1];
            view.Choice = top.Source == Source.Catalog
                ? !Equal(top.Title, query.Text) || Equal(second.Title, query.Text)
                : top.Rank == second.Rank || !Equal(top.Title, query.Text);
        }
        return view;
    }

    static void AddHome(View view, Kind kind, Shortcut role = Shortcut.None, int mix = 0)
    {
        Home home = Entities.HomeFeed();
        bool ready = home.Knows(HomeFields.Sections);
        bool online = Platform.Args.Fake || Spotify.Current.IsOnline;
        if (!ready)
        {
            var state = Entities.Current.Homes.StateOf(home.Slot, (uint)HomeFields.Sections);
            if (online && !PageReadiness.Stopped(state))
            {
                Home.EnsureFeed(home);
                view.Pending = true;
            }
            else
            {
                view.Failed = true;
                if (home.SectionState == EdgeState.Unknown) return;
            }
        }
        view.Observe(home.SectionState);
        if (!online) view.Pending = false;
        IReadOnlyList<SectionInput> sections = SectionReader.Read(home);
        if (role == Shortcut.Daylist)
        {
            if (DaylistSource.Find(sections) is { } found)
            {
                var card = found.Card;
                view.Items.Add(new Candidate(DaylistAlias(), Kind.Playlist, Source.MadeForYou, "current_daylist",
                    card.Title, card.DurationMs, Count: card.TrackCount, Image: new Playlist(card.Target.Slot).ImageId));
            }
            return;
        }

        var seen = new HashSet<EntityId>();
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (SectionInput section in sections)
        {
            bool personal = SectionRoles.Of(section, now, allFacet: true) is SectionRole.Personal or SectionRole.Daylist;
            foreach (HomeCard card in section.Cards)
            {
                if (!SectionRoles.IsUsable(card)) continue;
                var (cardRole, cardMix) = RoleOf(card.Title);
                Shortcut actual = card.Format switch
                {
                    "daylist" => Shortcut.Daylist,
                    "daily-mix" => Shortcut.DailyMix,
                    "discover-weekly" => Shortcut.DiscoverWeekly,
                    "release-radar" => Shortcut.ReleaseRadar,
                    "on-repeat" => Shortcut.OnRepeat,
                    "repeat-rewind" => Shortcut.RepeatRewind,
                    _ when card.IsDj => Shortcut.Dj,
                    _ => cardRole,
                };
                if (role == Shortcut.None)
                {
                    if (!personal && actual == Shortcut.None) continue;
                }
                else if (actual != role || role == Shortcut.DailyMix && cardMix != mix) continue;

                if (kind == Kind.Playlist && card.Target.Kind != EntityKind.Playlist
                    || kind == Kind.Track && card.Target.Kind != EntityKind.Track || !seen.Add(card.Id)) continue;
                if (actual == Shortcut.Daylist)
                {
                    view.Items.Add(new Candidate(DaylistAlias(), Kind.Playlist, Source.MadeForYou, "current_daylist",
                        card.Title, card.DurationMs, Count: card.TrackCount, Image: new Playlist(card.Target.Slot).ImageId));
                    continue;
                }
                string reason = actual == Shortcut.OnRepeat ? "spotify_on_repeat"
                    : role == Shortcut.None ? "personal_home" : "shortcut";
                Add(view, card.Target, Source.MadeForYou, reason);
            }
            if (kind == Kind.Track && personal)
                foreach (HomeCard preview in section.Preview)
                    if (preview.Target.Kind == EntityKind.Track && seen.Add(preview.Id))
                        Add(view, preview.Target, Source.MadeForYou, "personal_home_preview");
        }
    }

    static EntityId DaylistAlias() => EntityId.ForText(EntityKind.Playlist, EntityProvider.UserPlaylist,
        Entities.Strings.Intern("wavee:playlist:host-daylist"));

    internal static EntityId ResolvePlayHandle(string handle)
    {
        if (!HostHandles.TryEntity(handle, out EntityId id) || (!id.IsPlayable && !id.IsContainer)) return default;
        return id == DaylistAlias() ? CurrentDaylist(request: true) : id;
    }

    internal static async ValueTask<EntityId> ResolvePlayHandleAsync(string handle, CancellationToken ct)
    {
        EntityId id = ResolvePlayHandle(handle);
        uint account = Entities.ScopeEpoch.Peek();
        if (!id.IsEmpty || !HostHandles.TryEntity(handle, out EntityId alias) || alias != DaylistAlias()
            || !Spotify.Current.IsOnline) return id;

        ResolvedDaylist? landed = await WaitAsync(account, () =>
        {
            EntityId current = CurrentDaylist(request: false);
            return current.IsEmpty ? null : new ResolvedDaylist(current);
        }, ct).ConfigureAwait(false);
        return landed?.Id ?? default;
    }

    static EntityId CurrentDaylist(bool request)
    {
        Home home = Entities.HomeFeed();
        var sections = SectionReader.Read(home);
        var daylist = DaylistSource.Find(sections);
        int until = 0;
        if (daylist is { } found)
        {
            until = new Playlist(found.Card.Target.Slot).DaylistExpiresAt;
            if (until > DateTimeOffset.UtcNow.ToUnixTimeSeconds() || Platform.Args.Fake) return found.Card.Id;
        }
        if (!request || !Spotify.Current.IsOnline) return default;

        uint account = Entities.ScopeEpoch.Peek();
        long now = Environment.TickCount64;
        if (s_daylistRequestAccount == account && s_daylistRequestedWindow == until
            && now - s_daylistRequestedAt < DaylistRetryDelay.TotalMilliseconds)
            return default;

        s_daylistRequestAccount = account;
        s_daylistRequestedWindow = until;
        s_daylistRequestedAt = now;
        int slot = home.Slot;
        Entities.Invalidate(Entities.Current.Homes, new ReadOnlySpan<int>(in slot), (uint)HomeFields.Sections,
            FetchPriority.Visible);
        if (daylist is { } expired)
        {
            int playlist = expired.Card.Target.Slot;
            Entities.Invalidate(Entities.Current.Playlists, new ReadOnlySpan<int>(in playlist),
                (uint)DaylistRollover.Groups, FetchPriority.Visible);
            Entities.InvalidateEdge(FetchEdge.PlaylistTracks, playlist);
        }
        return default;
    }
}
