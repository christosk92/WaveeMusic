// ── Entities/Entities.Fake.Shelves.cs — the inspector's staged LIBRARY shelves: a library tab cold (loading) or empty ─────────────────────
//
// Every --fake library relation (saved albums, followed artists, saved shows, likes) is seeded whole at boot, so the Library page never
// shows its loading skeleton or its empty state. The inspector stages one (`state kind=loading|empty page=albums|artists|podcasts|
// audiobooks|library`, Screens/Diagnostics.Inspect.cs): the account's relations behind that tab are written back to Unknown (nothing
// answered: the navigator's skeleton, as on a cold start) or to Complete with no rows (the tab's empty state), and the next mount puts the
// boot's rows back (`RestoreStagedShelves`). The Artists tab reads three relations (the followed artists are its rows, the saved albums
// and the likes their counts), so it stages all three; Podcasts and Audiobooks split one relation (saved shows) and stage it whole.
//
// Inspector-only. Under --fake an Unknown relation the page asks for again stays in flight (the wire refuses, the ask never answers), as the
// cold playlist does (Entities.Fake.Cold.cs).

using FluentGpu.Foundation;

namespace Wavee;

public static partial class Entities
{
    /// <summary>One relation as the boot left it, so the next mount puts it back.</summary>
    sealed record StagedShelf(EdgeTable<LibraryEdge> Table, int Parent, int[] Targets, LibraryEdge[] Payload, EdgeState State, int Total);

    static readonly List<StagedShelf> s_stagedShelves = [];

    /// <summary>The account relations behind a library tab (`albums`, `artists`, `podcasts`, `audiobooks`) or Liked Songs (`liked`), or empty for any
    /// other word.</summary>
    static EdgeTable<LibraryEdge>[] ShelvesOf(string tab)
    {
        Edges e = Current.Edges;
        return tab switch
        {
            "albums" => [e.SavedAlbums],
            "artists" => [e.FollowedArtists, e.SavedAlbums, e.Liked],
            "podcasts" or "audiobooks" => [e.SavedShows],
            // Liked Songs: the account's likes alone (its page's loading band, or its empty state).
            "liked" => [e.Liked],
            _ => [],
        };
    }

    /// <summary>Stage the library tab <paramref name="tab"/>: its relations Unknown (<paramref name="loading"/>) or Complete with no rows.
    /// False for a word that is not a library tab or with no account row.</summary>
    public static bool StageLibraryShelf(string tab, bool loading)
    {
        int me = Current.MeSlot;
        EdgeTable<LibraryEdge>[] tables = ShelvesOf(tab);
        if (me <= Table.None || tables.Length == 0) return false;
        foreach (EdgeTable<LibraryEdge> t in tables)
        {
            bool remembered = false;
            foreach (StagedShelf s in s_stagedShelves) remembered |= ReferenceEquals(s.Table, t) && s.Parent == me;
            if (!remembered)
                s_stagedShelves.Add(new StagedShelf(t, me, t.Targets(me).ToArray(), t.Payload(me).ToArray(), t.State(me), t.Total(me)));
            t.Replace(me, ReadOnlySpan<int>.Empty, ReadOnlySpan<LibraryEdge>.Empty, loading ? EdgeState.Unknown : EdgeState.Complete, 0);
        }
        Current.PublishAll();
        return true;
    }

    /// <summary>Stage a picked show's two vacancies in Library > Podcasts (`state kind=loading|empty page=podcast-pane`): the saved shows gain, newest
    /// added, the pending show the fake never answers (<c>shzzqx</c>, <paramref name="loading"/>) or the show with no episodes (<c>sh8</c>), so the
    /// library lists it first and a click picks it. Returns the staged show's uri, or "" with no account row. The next mount puts the shelf back.</summary>
    public static string StageShowPick(bool loading)
    {
        int me = Current.MeSlot;
        if (me <= Table.None) return "";
        string uri = loading ? "spotify:show:shzzqx" : "spotify:show:sh8";
        int show = Show(EntityUri.Parse(uri)).Slot;
        if (show <= Table.None) return "";
        EdgeTable<LibraryEdge> t = Current.Edges.SavedShows;
        bool remembered = false;
        foreach (StagedShelf s in s_stagedShelves) remembered |= ReferenceEquals(s.Table, t) && s.Parent == me;
        if (!remembered) s_stagedShelves.Add(new StagedShelf(t, me, t.Targets(me).ToArray(), t.Payload(me).ToArray(), t.State(me), t.Total(me)));
        var targets = new List<int>(t.Targets(me).ToArray());
        var payload = new List<LibraryEdge>(t.Payload(me).ToArray());
        int newest = 0;
        foreach (LibraryEdge e in payload) newest = Math.Max(newest, e.AddedAt);
        int at = targets.IndexOf(show);
        if (at >= 0) { targets.RemoveAt(at); payload.RemoveAt(at); }
        targets.Insert(0, show);
        payload.Insert(0, new LibraryEdge(newest + 1, 0));
        t.Replace(me, targets.ToArray(), payload.ToArray(), EdgeState.Complete, targets.Count);
        Current.PublishAll();
        return uri;
    }

    /// <summary>Every staged shelf back as the boot left it (the next mount). Nothing when none was staged.</summary>
    public static void RestoreStagedShelves()
    {
        if (s_stagedShelves.Count == 0) return;
        foreach (StagedShelf s in s_stagedShelves) s.Table.Replace(s.Parent, s.Targets, s.Payload, s.State, s.Total);
        s_stagedShelves.Clear();
        Current.PublishAll();
    }
}
