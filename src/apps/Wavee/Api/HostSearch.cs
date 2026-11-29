using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using FluentGpu.Foundation;
using FluentGpu.Signals;

namespace Wavee;

internal static partial class HostSearch
{
    const int MaxCursors = 256;
    static readonly TimeSpan ProviderWait = TimeSpan.FromSeconds(8);
    static readonly TimeSpan CursorLifetime = TimeSpan.FromMinutes(2);
    static readonly Dictionary<string, SearchCursor> s_cursors = new(StringComparer.Ordinal);

    enum Source : byte { Local, Liked, Library, MadeForYou, Recent, Catalog }
    enum Order : byte { Relevance, Title, Duration, Recent, MostPlayed }
    enum Kind : byte { Any, Track, Playlist, Folder, Album, Artist, Episode, Show, Collection }

    sealed record Query(Kind Kind, Source Source, Order Order, string Text, string Artist, string Album,
        int? MinDuration, int? MaxDuration, int? MinYear, int? MaxYear, int Limit);

    sealed record Candidate(EntityId Id, Kind Kind, Source Source, string Reason, string Title,
        long Duration = 0, string Artist = "", string Album = "", int Year = 0, StringId Image = default,
        long LocalId = 0, long PlayedAt = 0, int Plays = 0, int Count = 0, bool Playable = true, int Rank = 0);

    sealed class View
    {
        public readonly List<Candidate> Items = [];
        public bool Pending;
        public bool Partial;
        public bool Failed;
        public bool Choice;
        public bool CanPageProvider;
        public long OldestPlay;
        public long NewestPlay;

        public string Completeness => (Pending, Partial, Failed) switch
        {
            (false, false, false) => "complete",
            (true, _, _) when Items.Count == 0 => "pending",
            (false, _, true) when Items.Count == 0 => "unavailable",
            _ => "partial",
        };

        public void Observe(EdgeState state)
        {
            Pending |= state == EdgeState.Unknown;
            Partial |= state == EdgeState.Partial;
            Failed |= state == EdgeState.Failed;
        }
    }

    sealed record SearchCursor(Query Query, uint Account, string Revision, int Offset, long ExpiresAt, bool MayExtend);

    internal static async ValueTask<JsonObject> RunAsync(string method, JsonObject args, bool display, CancellationToken ct)
    {
        if (!TryQuery(method, args, out Query? query, out string? error))
            return HostApiError.Create("INVALID_ARGUMENTS", error ?? "Invalid search arguments.");

        var key = query!;
        uint account = Entities.ScopeEpoch.Peek();
        string? token = (string?)args["cursor"];
        SearchCursor? cursor = null;
        if (token is not null && (!s_cursors.TryGetValue(token, out cursor) || cursor.Account != account
            || cursor.ExpiresAt <= Environment.TickCount64 || cursor.Query != key))
            return HostApiError.Create("STALE_REVISION", "The search page expired. Make a fresh search to continue.");

        View view = Read(key, cursor?.Offset ?? 0);
        if (view.Pending)
        {
            await WaitAsync(account, () =>
            {
                var current = Read(key, cursor?.Offset ?? 0);
                return current.Pending ? null : current;
            }, ct).ConfigureAwait(false);
            return await HostRuntime.OnWriterAsync(() =>
            {
                if (Entities.ScopeEpoch.Peek() != account) return AccountChanged();
                return Page(key, Read(key, cursor?.Offset ?? 0), display, account, cursor);
            }, ct).ConfigureAwait(false);
        }
        return Page(key, view, display, account, cursor);
    }

    static JsonObject AccountChanged() =>
        HostApiError.Create("STALE_REVISION", "The account changed. Make a fresh search to continue.");

    static View Read(Query query, int offset)
    {
        if (query.Kind == Kind.Any) return ReadResolve(query, offset);
        var view = new View();
        switch (query.Source)
        {
            case Source.Local: AddLocal(view, query); break;
            case Source.Liked: AddLiked(view); break;
            case Source.Library:
                if (query.Kind == Kind.Track) AddLiked(view, Source.Library);
                else AddLibrary(view, query.Kind);
                break;
            case Source.MadeForYou: AddHome(view, query.Kind); break;
            case Source.Recent: AddRecents(view, query.Kind, query.Order == Order.MostPlayed); break;
            case Source.Catalog: AddCatalog(view, query, offset); break;
        }
        FilterAndSort(view, query);
        return view;
    }

    static void FilterAndSort(View view, Query query)
    {
        var seen = new HashSet<EntityId>();
        int count = 0;
        for (int i = 0; i < view.Items.Count; i++)
        {
            Candidate row = view.Items[i];
            if (row.Id.IsEmpty || !Matches(row, query)) continue;
            int rank = row.Rank + (query.Text.Length == 0 ? 0 : Equal(row.Title, query.Text) ? 2 : 1);
            view.Items[count++] = row with { Rank = rank };
        }
        view.Items.RemoveRange(count, view.Items.Count - count);

        // Retain provider order as the last comparison, including for equally ranked catalogue results.
        var ordered = view.Items.Select((row, at) => (row, at)).ToList();
        ordered.Sort((a, b) =>
        {
            int comparison = query.Order switch
            {
                Order.Title => StringComparer.OrdinalIgnoreCase.Compare(a.row.Title, b.row.Title),
                Order.Duration => a.row.Duration.CompareTo(b.row.Duration),
                Order.Recent => b.row.PlayedAt.CompareTo(a.row.PlayedAt),
                Order.MostPlayed => b.row.Plays.CompareTo(a.row.Plays),
                _ => b.row.Rank.CompareTo(a.row.Rank),
            };
            return comparison == 0 ? a.at.CompareTo(b.at) : comparison;
        });
        view.Items.Clear();
        foreach (var (row, _) in ordered)
            if (seen.Add(row.Id)) view.Items.Add(row);
    }

    static bool Matches(Candidate row, Query query) =>
        (row.Source == Source.Catalog || query.Text.Length == 0 || Contains(row.Title, query.Text)
            || Contains(row.Artist, query.Text) || Contains(row.Album, query.Text))
        && (query.Artist.Length == 0 || Contains(row.Artist, query.Artist))
        && (query.Album.Length == 0 || Contains(row.Album, query.Album))
        && (query.MinDuration is null || row.Duration > 0 && row.Duration >= query.MinDuration)
        && (query.MaxDuration is null || row.Duration > 0 && row.Duration <= query.MaxDuration)
        && (query.MinYear is null || row.Year > 0 && row.Year >= query.MinYear)
        && (query.MaxYear is null || row.Year > 0 && row.Year <= query.MaxYear);

    static bool Contains(string text, string query) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
    static bool Equal(string text, string query) => string.Equals(text, query, StringComparison.OrdinalIgnoreCase);

    static JsonObject Page(Query query, View view, bool display, uint account, SearchCursor? cursor)
    {
        string revision = RevisionOf(query, view, account);
        if (cursor is not null && cursor.Revision != (cursor.MayExtend
            ? RevisionOf(query, view, account, cursor.Offset) : revision))
            return HostApiError.Create("STALE_REVISION", "The search results changed. Make a fresh search to continue.");
        if (view.Failed && !view.Pending && view.Items.Count == 0)
            return HostApiError.Create("SOURCE_INCOMPLETE", "The requested source could not be read. Retry when it is available.");

        int offset = cursor?.Offset ?? 0;
        var items = new JsonArray();
        int through = Math.Min(offset + query.Limit, view.Items.Count);
        for (int i = offset; i < through; i++) items.Add((JsonNode)Project(view.Items[i], display));

        string? next = null;
        if (through < view.Items.Count || view.CanPageProvider && through > offset)
        {
            if (s_cursors.Count >= MaxCursors)
            {
                long now = Environment.TickCount64;
                foreach (string expired in s_cursors.Where(pair => pair.Value.ExpiresAt <= now || pair.Value.Account != account)
                    .Select(pair => pair.Key).ToArray())
                    s_cursors.Remove(expired);
                if (s_cursors.Count >= MaxCursors) s_cursors.Remove(s_cursors.Keys.First());
            }
            next = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            bool mayExtend = query.Source == Source.Catalog && query.Kind != Kind.Any;
            s_cursors.Add(next, new SearchCursor(query, account,
                mayExtend ? RevisionOf(query, view, account, through) : revision,
                through, Environment.TickCount64 + (long)CursorLifetime.TotalMilliseconds, mayExtend));
        }

        var result = new JsonObject
        {
            ["items"] = items,
            ["nextCursor"] = next,
            ["revision"] = revision,
            ["completeness"] = view.Completeness,
        };
        if (query.Kind == Kind.Any)
        {
            string status = view.Pending ? "pending" : view.Items.Count == 0 ? "no_match"
                : view.Choice ? "ambiguous" : "resolved";
            result["status"] = status;
            if (status == "resolved")
                result["handle"] = HostHandles.Entity(view.Items[0].Id);
            else if (status == "ambiguous")
            {
                result["code"] = "AMBIGUOUS_TARGET";
                result["message"] = "Choose one of the matching items.";
            }
        }
        if (view.OldestPlay > 0)
        {
            result["historyWindow"] = new JsonObject
            {
                ["fromUtcMs"] = view.OldestPlay,
                ["throughUtcMs"] = view.NewestPlay,
            };
        }
        return result;
    }

    static string RevisionOf(Query query, View view, uint account, int? prefix = null)
    {
        // Only changes to this query's ordered view retire its cursors. An unrelated provider commit does not.
        HashCode hash = new();
        hash.Add(query);
        if (prefix is null)
        {
            hash.Add(view.Completeness);
            hash.Add(view.Choice);
            hash.Add(view.OldestPlay);
            hash.Add(view.NewestPlay);
        }
        int end = Math.Min(prefix ?? view.Items.Count, view.Items.Count);
        hash.Add(end);
        for (int i = 0; i < end; i++) hash.Add(view.Items[i]);
        return "s:" + account.ToString("x", CultureInfo.InvariantCulture) + ":"
            + hash.ToHashCode().ToString("x8", CultureInfo.InvariantCulture);
    }

    static bool TryQuery(string method, JsonObject args, out Query? query, out string? error)
    {
        query = null;
        Kind kind = method switch
        {
            "search.resolve" => Kind.Any,
            "search.tracks" => Kind.Track,
            "search.playlists" => Kind.Playlist,
            "search.folders" => Kind.Folder,
            _ => throw new ArgumentException("Unknown search operation.", nameof(method)),
        };

        string text = ((string?)args["text"] ?? "").Trim();
        string artist = ((string?)args["artist"] ?? "").Trim();
        string album = ((string?)args["album"] ?? "").Trim();
        int? minDuration = (int?)args["minDurationMs"];
        int? maxDuration = (int?)args["maxDurationMs"];
        int? minYear = (int?)args["minYear"];
        int? maxYear = (int?)args["maxYear"];
        int limit = (int?)args["limit"] ?? 50;
        string sourceName = (string?)args["source"] ?? (kind == Kind.Track ? "catalog" : "library");
        string sortName = (string?)args["sort"] ?? "relevance";

        Source? source = sourceName switch
        {
            "local" => Source.Local,
            "liked" => Source.Liked,
            "library" => Source.Library,
            "made_for_you" => Source.MadeForYou,
            "recent" => Source.Recent,
            "catalog" => Source.Catalog,
            _ => null,
        };
        Order? order = sortName switch
        {
            "relevance" => Order.Relevance,
            "title" => Order.Title,
            "duration" => Order.Duration,
            "recent" => Order.Recent,
            "most_played" => Order.MostPlayed,
            _ => null,
        };

        error = (kind, source, order) switch
        {
            (Kind.Any, _, _) when text.Length == 0 => "text is required.",
            (_, null, _) => "source is unsupported.",
            (_, _, null) => "sort is unsupported.",
            (Kind.Folder, not Source.Library, _) => "Folder search requires the library source.",
            (Kind.Playlist, Source.Local or Source.Liked, _) => "This source contains tracks, not playlists.",
            (_, not Source.Recent, Order.Recent or Order.MostPlayed) => "This sort requires the recent source.",
            (Kind.Folder, _, Order.Duration) => "Folders have no duration.",
            (Kind.Track or Kind.Playlist, Source.Catalog, _) when text.Length == 0 => "text is required for catalog search.",
            (not Kind.Track, _, _) when artist.Length != 0 || album.Length != 0 || minYear is not null || maxYear is not null
                || minDuration is not null || maxDuration is not null => "Track metadata and duration filters require search.tracks.",
            _ when minDuration > maxDuration => "minDurationMs must be at most maxDurationMs.",
            _ when minYear > maxYear => "minYear must be at most maxYear.",
            _ => null,
        };
        if (error is not null) return false;
        query = new Query(kind, source!.Value, order!.Value, text, artist, album, minDuration, maxDuration, minYear, maxYear, limit);
        return true;
    }

    static async ValueTask<T?> WaitAsync<T>(uint account, Func<T?> read, CancellationToken ct) where T : class
    {
        var ready = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new ReactiveRuntime();
        bool flushPosted = false;
        runtime.FrameRequested = () =>
        {
            if (flushPosted) return;
            flushPosted = true;
            Playback.ToUi(() => { flushPosted = false; runtime.Flush(); });
        };
        var effect = new Effect(runtime, () =>
        {
            if (Entities.ScopeEpoch.Value != account || ct.IsCancellationRequested)
            {
                ready.TrySetResult(null);
                return;
            }

            var scope = Entities.Current;
            _ = Spotify.Status.Value;
            _ = scope.Searches.Changed.Value;
            _ = scope.Edges.SearchResult.Changed.Value;
            _ = scope.Homes.Changed.Value;
            _ = scope.Edges.HomeSection.Changed.Value;
            _ = scope.Edges.SectionCards.Changed.Value;
            _ = scope.Edges.SectionPreviewTracks.Changed.Value;
            _ = scope.Edges.Recents.Changed.Value;
            _ = scope.Edges.Rootlist.Changed.Value;
            _ = scope.Edges.Liked.Changed.Value;
            _ = scope.Edges.SavedAlbums.Changed.Value;
            _ = scope.Edges.FollowedArtists.Changed.Value;
            _ = scope.Edges.Pins.Changed.Value;
            _ = scope.Tracks.Changed.Value;
            _ = scope.Albums.Changed.Value;
            _ = scope.Artists.Changed.Value;
            _ = scope.Playlists.Changed.Value;
            _ = LocalLibrary.Epoch.Value;
            if (read() is { } value) ready.TrySetResult(value);
        });

        try { return await ready.Task.WaitAsync(ProviderWait, ct).ConfigureAwait(false); }
        catch (TimeoutException) { return null; }
        finally
        {
            await HostRuntime.OnWriterAsync(() => { effect.Dispose(); return true; }, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}
