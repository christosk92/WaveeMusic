// ── Home/LocalFeed.cs: the offline Home's local feed (offline-app-behaviour 6.5, Q15, O15) ─────────────────────────────────
//
// Role: CORE (UI thread). When the All facet's server feed is not on hand and the shell is offline (NoNetwork, Portal, ServiceDown
// with no feed in memory, Offline mode), the board's feed slot draws THESE sections instead of the one offline line, built from the
// Home's own shelf parts (a cover shelf of entity cards, `Zone` over `HomeCard`s), in the order Q15 fixed:
//
//   Jump back in       play-log.json + play-recency.json (Shell.PlayLog), newest first, contexts and albums, playable ones first
//   Your downloads     the offline inventory as the download manager posts it (PostDownloads), newest first; "See all" opens Downloads
//   On this PC         the local file index, newest arrivals first, one song per album
//   From your library  saved albums and playlists from the disk edges, most recently played first
//
// Each section shows only when it has a card; none at all leaves the feed slot's offline vacancy. Nothing here fetches: every row is
// what the tables (and the disk edges they were read from) hold now, so the feed is true the moment it draws.
//
// ONE RESOLVE (6.5, "the launch grace matters here"). The projection reads `Settled` before it swaps its placeholders for this feed: the
// library edges answered (from disk, or failed fast offline) and the local files list staged, or a short cap after `Warm` (the page's effect)
// ran. Until then the slot keeps its loading placeholders, so the board packs once, from the placeholders to the local feed, never to a
// half feed that grows when the library lands.
//
// THE DOWNLOADS SEAM (M2). The download manager owns the offline inventory; it posts the downloaded items' uris here, newest first, on the UI
// thread, whenever its set changes (`PostDownloads`). Until it posts, "Your downloads" is absent (null: not known; an empty list: none).
//
// The sections are cached per input version (the signals read below), so a projection that re-runs for an unrelated table change gets the
// same zones back. Nothing runs per frame.

using System.Collections.Generic;
using FluentGpu.Localization;
using FluentGpu.Signals;

namespace Wavee.HomeUi;

/// <summary>The offline Home's local feed (see the file header).</summary>
public static class LocalFeed
{
    /// <summary>The section keys' prefix (a section ref's key and family, the entry's id after the feed prefix).</summary>
    public const string Prefix = "wavee:local-feed:";

    /// <summary>The four sections' keys, in their order (Q15).</summary>
    public const string JumpKey = Prefix + "jump", DownloadsKey = Prefix + "downloads", ThisPcKey = Prefix + "this-pc", LibraryKey = Prefix + "library";

    /// <summary>The section family (a hide by family hides the whole local feed's kind of section).</summary>
    public const string Family = Prefix + "section";

    /// <summary>The most cards one section holds (more than any theme's shelf shows in one row; the shelf pages the rest).</summary>
    public const int Cap = 12;

    /// <summary>How long the feed waits for its sources after <see cref="Warm"/> before it draws what it has.</summary>
    const int SettleCapMs = 1500;

    static readonly Signal<IReadOnlyList<string>?> s_downloads = new(null) { DebugName = "home.localFeed.downloads" };
    static readonly Signal<bool> s_capped = new(false) { DebugName = "home.localFeed.capped" };
    static uint s_warmedEpoch = uint.MaxValue;
    static Timer? s_cap;

    /// <summary>The offline inventory as the download manager posted it: item uris, newest first. Null until it posts.</summary>
    public static IReadSignal<IReadOnlyList<string>?> Downloads => s_downloads;

    /// <summary>The download manager's seam: post the downloaded items' uris (albums, playlists, songs, episodes), newest first, whenever the
    /// set changes. Null withdraws the set ("Your downloads" hides). UI thread.</summary>
    public static void PostDownloads(IReadOnlyList<string>? uris) => s_downloads.Value = uris;

    /// <summary>Is the zone one of the local feed's?</summary>
    public static bool IsLocal(string sectionKey) => sectionKey.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>A local section's "See all": "Your downloads" opens Downloads; the others have none (null).</summary>
    public static Action? SeeAllOf(Zone zone) => zone.Key == ZoneKeyOf(DownloadsKey) ? s_openDownloads : null;

    static readonly Action s_openDownloads = static () => Shell.GoTo(new Shell.Route(Shell.RouteKind.Downloads));

    /// <summary>The zone key of a local section (the section tile's key family, as a Spotify section's).</summary>
    public static string ZoneKeyOf(string sectionKey) => "home:section:" + sectionKey;

    /// <summary>Ask for what the feed reads (the library edges, from disk first) and start the settle cap: once per scope. The page calls it from
    /// an effect while the shell is offline; never from a render.</summary>
    public static void Warm()
    {
        uint epoch = Entities.ScopeEpoch.Peek();
        if (s_warmedEpoch == epoch) return;
        s_warmedEpoch = epoch;
        s_capped.Value = false;
        var scope = Entities.Current;
        if (scope is not null && scope.MeSlot > Table.None)
        {
            Entities.EnsureEdge(FetchEdge.SavedAlbums, scope.MeSlot);
            Entities.EnsureEdge(FetchEdge.Rootlist, scope.MeSlot);
        }
        s_cap?.Dispose();
        s_cap = new Timer(static _ => Playback.ToUi(static () => s_capped.Value = true), null, SettleCapMs, Timeout.Infinite);
    }

    /// <summary>Have the feed's sources answered (a subscribing read)? The library edges known or failed, the local files list staged when there
    /// are music folders; or the settle cap ran out. Until then the feed slot keeps its loading placeholders (one resolve).</summary>
    public static bool Settled()
    {
        if (s_capped.Value) return true;
        _ = Entities.ScopeEpoch.Value;
        var scope = Entities.Current;
        if (scope is null) return true;
        int me = scope.MeSlot;
        if (me > Table.None
            && (scope.Edges.SavedAlbums.Observe(me) == EdgeState.Unknown || scope.Edges.Rootlist.Observe(me) == EdgeState.Unknown))
            return false;
        if (LocalLibrary.Folders.Count == 0) return true;
        _ = LocalLibrary.Epoch.Value;
        return scope.Playlists.TryGetSlot(Playlist.LocalFilesUri.AsSpan(), out int local)
            && scope.Edges.PlaylistTracks.Observe(local) != EdgeState.Unknown;
    }

    // ── the sections ───────────────────────────────────────────────────────────────────────────────────────────────────

    readonly record struct Inputs(uint Scope, int Plays, IReadOnlyList<string>? Downloads, int Local, uint Albums, uint Playlists,
        uint Tracks, uint Shows, uint Saved, uint Rootlist, uint Members);

    static Inputs s_key;
    static IReadOnlyList<Zone>? s_zones;

    /// <summary>The local feed's sections, in order, each with at least one card (a subscribing read of every source). Empty: nothing on this PC.</summary>
    public static IReadOnlyList<Zone> Zones()
    {
        uint epoch = Entities.ScopeEpoch.Value;
        var scope = Entities.Current;
        if (scope is null) return [];
        var key = new Inputs(epoch, Shell.PlayLog.Version.Value, s_downloads.Value, LocalLibrary.Epoch.Value,
            scope.Albums.Changed.Value, scope.Playlists.Changed.Value, scope.Tracks.Changed.Value, scope.Shows.Changed.Value,
            scope.Edges.SavedAlbums.Changed.Value, scope.Edges.Rootlist.Changed.Value, scope.Edges.PlaylistTracks.Changed.Value);
        if (s_zones is { } cached && key.Equals(s_key)) return cached;
        s_key = key;
        return s_zones = Build(scope, key.Downloads);
    }

    static List<Zone> Build(Scope scope, IReadOnlyList<string>? downloads)
    {
        var zones = new List<Zone>(4);
        var seen = new HashSet<long>();   // a card shows once, in the first section that has it
        var downloaded = new HashSet<long>();
        var downloadCards = new List<HomeCard>();
        if (downloads is not null)
            foreach (string uri in downloads)
                if (CardOf(uri) is { } c && downloaded.Add(c.DedupeKey)) downloadCards.Add(c);

        // Jump back in: the play log's contexts (a context-less play: the song's album), newest first, playable ones first.
        var jump = new List<HomeCard>(Cap);
        var later = new List<HomeCard>(Cap);
        var entries = Shell.PlayLog.Entries;
        var tracks = scope.Tracks;
        for (int i = entries.Count - 1; i >= 0 && jump.Count + later.Count < Cap * 2; i--)
        {
            var e = entries[i];
            HomeCard? card = e.Context.IsValid ? CardOf(e.Context) : null;
            if (card is null && e.Track.IsValid && tracks.TryGetSlot(e.Track.Id, out int t) && t > Table.None && t < tracks.Count
                && tracks.Album[t] > Table.None)
                card = Named(new HomeCard(new EntityRef(EntityKind.Album, tracks.Album[t])));
            if (card is not { } c || c.Kind == HomeCardKind.Track || !seen.Add(c.DedupeKey)) continue;
            (PlaysHere(c, downloaded) ? jump : later).Add(c);
        }
        for (int i = 0; i < later.Count && jump.Count < Cap; i++) jump.Add(later[i]);
        if (jump.Count > Cap) jump.RemoveRange(Cap, jump.Count - Cap);
        Add(zones, JumpKey, Loc.Get(Strings.Home.JumpBackIn), jump);

        // Your downloads: as posted (absent until the download manager posts its set).
        var mine = new List<HomeCard>(Cap);
        foreach (var c in downloadCards)
            if (mine.Count < Cap && seen.Add(c.DedupeKey)) mine.Add(c);
        Add(zones, DownloadsKey, Loc.Get(Strings.Home.Local.Downloads), mine, downloadCards.Count);

        // On this PC: the newest arrivals of the local index, one song per album.
        Add(zones, ThisPcKey, Loc.Get(Strings.Home.Local.OnThisPc), LocalCards(scope, seen));

        // From your library: saved albums and playlists, most recently played first.
        Add(zones, LibraryKey, Loc.Get(Strings.Home.Local.FromLibrary), LibraryCards(scope, seen));
        return zones;
    }

    static void Add(List<Zone> zones, string key, string title, List<HomeCard> cards, int total = 0)
    {
        if (cards.Count == 0) return;
        zones.Add(new Zone(ZoneKind.CoverShelf, ZoneKeyOf(key), title, null, cards, TotalCount: Math.Max(total, cards.Count)));
    }

    /// <summary>A context plays now when it is downloaded or is the local files list.</summary>
    static bool PlaysHere(in HomeCard c, HashSet<long> downloaded)
        => downloaded.Contains(c.DedupeKey) || c.Uri == Playlist.LocalFilesUri;

    static List<HomeCard> LocalCards(Scope scope, HashSet<long> seen)
    {
        var cards = new List<HomeCard>(Cap);
        if (LocalLibrary.Folders.Count == 0) return cards;
        var all = LocalLibrary.Index.Snapshot();
        if (all.Length == 0) return cards;
        var order = new List<LocalEntry>(all.Length);
        foreach (var e in all) if (e.Playable && e.State != LocalState.Missing) order.Add(e);
        order.Sort(static (a, b) => b.FirstSeenTicks.CompareTo(a.FirstSeenTicks));
        var albums = new HashSet<string>(StringComparer.Ordinal);
        var tracks = scope.Tracks;
        foreach (var e in order)
        {
            if (cards.Count >= Cap) break;
            var f = LocalCollection.FactsOf(e);
            if (f.Album.Length > 0 && !albums.Add(LocalCollection.AlbumKey(f.Artist, f.Album))) continue;
            if (!tracks.TryGetSlot(LocalLibrary.UriOf(e.LocalId).AsSpan(), out int slot) || slot <= Table.None || slot >= tracks.Count) continue;
            if (Named(new HomeCard(new EntityRef(EntityKind.Track, slot))) is { } c && seen.Add(c.DedupeKey)) cards.Add(c);
        }
        return cards;
    }

    static List<HomeCard> LibraryCards(Scope scope, HashSet<long> seen)
    {
        var cards = new List<HomeCard>(Cap);
        int me = scope.MeSlot;
        if (me <= Table.None) return cards;
        var recency = Shell.PlayLog.Recency;
        var pool = new List<(HomeCard Card, long Played, int Order)>();
        int n = 0;
        foreach (int slot in scope.Edges.SavedAlbums.Targets(me))
            if (slot > Table.None && Named(new HomeCard(new EntityRef(EntityKind.Album, slot))) is { } c)
                pool.Add((c, LibraryRows.PlayedOf(recency, c.Id), n++));
        foreach (int slot in scope.Edges.Rootlist.Targets(me))
            if (slot > Table.None && slot < scope.Playlists.Count && Named(new HomeCard(new EntityRef(EntityKind.Playlist, slot))) is { } c)
                pool.Add((c, LibraryRows.PlayedOf(recency, c.Id), n++));
        // Most recently played first; never played keeps the library's own order after them.
        pool.Sort(static (a, b) => a.Played != b.Played ? b.Played.CompareTo(a.Played) : a.Order.CompareTo(b.Order));
        foreach (var p in pool)
        {
            if (cards.Count >= Cap) break;
            if (seen.Add(p.Card.DedupeKey)) cards.Add(p.Card);
        }
        return cards;
    }

    /// <summary>The card of a uri whose row this scope already holds with a name (no row is made, nothing is asked), or null.</summary>
    static HomeCard? CardOf(string uri) => uri.Length == 0 ? null : CardOf(EntityUri.Parse(uri));

    static HomeCard? CardOf(EntityUri uri)
    {
        if (!uri.IsValid) return null;
        var kind = uri.Kind;
        if (SectionTable.CardTable(kind) is not { } table || !table.TryGetSlot(uri.Id, out int slot) || slot <= Table.None || slot >= table.Count)
            return null;
        return Named(new HomeCard(new EntityRef(kind, slot)));
    }

    /// <summary>The card when its row has a name to show; a nameless row (never loaded) is left out rather than drawn blank.</summary>
    static HomeCard? Named(HomeCard c) => c.Title.Length > 0 ? c : null;
}
