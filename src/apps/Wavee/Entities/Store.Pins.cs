// ── Entities/Store.Pins.cs — SHELL (a named partial of Store.cs; offline plan §5.4, package O5) ─────────────────────
//
// THREE TIERS, ONE OF THEM A CACHE. `library.db` holds what the provider said, and until O5 the sweep judged every row
// the same: 30 days unread, then the 64 MB budget. A library the user keeps (liked songs, saved albums, followed
// artists, the playlists of the rootlist) is not a cache in that sense, and neither is what is downloaded. So:
//
//     tier        what                                                         evicted                    in the budget
//     downloads   every uri the offline manager posts (SetDiskPins)            never, while downloaded    no
//     library     the children and the owner of a library edge; the rootlist's never, while in the library no
//                 playlists; every member of a playlist the rootlist holds
//     cache       everything else                                              30 days unread, budget     yes
//
// THE LIBRARY TIER IS A SQL CLAUSE (`LibraryPinned`), not a write: the sweep's candidate query leaves those rows out,
// so pinning or unpinning costs nothing and a playlist that leaves the library falls back to the cache tier at the next
// pass with its own `touched` time (it goes within 30 days, not at once). Four non-correlated `IN` subqueries, each
// answered once per statement by an index (`ix_edge_child`, the `list_item` primary key); measured on a real profile
// (V1 copy, 79,039 rows, 1,839 of them pinned): 0.37 s for the largest kind's window, once per 6-hour pass.
//
// THE DOWNLOADS TIER IS A SET IN MEMORY. The offline manager posts it whole (any thread) at start, after every change
// to what is downloaded and after a recovery. The tier is more than the set (plan §5.4: "every row, list, cover and lyric
// of a downloaded collection or item"): a downloaded playlist must open with ALL its rows, not only the songs that are
// Ready yet, and each row must draw its artists and album. So each pass (O16) closes the set over the file, on the store
// thread, into `temp.disk_keep` on the write connection (`DiskTierCore`):
//
//     the posted set ─ + the members of every persisted list it names (list_item: a downloaded playlist's or album's rows)
//                    ─ + the artists of those rows (edge TrackArtists) and their albums (the track row's album_uri)
//
// The sweep's candidate query leaves that table out (as it leaves the library tier out, so downloaded rows can never fill
// the window and starve the cache rows behind them), "Clear metadata" keeps it, and the census counts it.
// GENERATION 0 MEANS "NOT KNOWN YET": the sweep evicts nothing before the first real generation (the first pass is
// 30 s after open, and a download must never be swept in the window before the manager has spoken). A manager that
// cannot read `offline.db` says so (`DiskPinsUnavailable`), and the sweep evicts nothing this session.
//
// THE BUDGET COUNTS THE CACHE TIER ONLY. The file's bytes include both pinned tiers, so each pass estimates their share
// (pinned rows over all rows, times the file) and hands the sweep schedule the rest. A pinned row is a ROW of the file in
// either tier, counted once: a downloaded song that is also liked is one row, and a posted key with no row (a collection
// not cached yet, a provider's own item key) is none. The same census is the "kept
// offline" figure of Settings › Storage (`MetadataCensus`, `Settings.MetadataCacheSnapshot`).
//
// Rules: C1/C9 (the UI thread never touches sqlite: the census is computed on the store thread and read back from a
// field), P7 (unix seconds on disk). No DDL: a set in memory and a SQL clause (plan §5.5).

using Microsoft.Data.Sqlite;

namespace Wavee;

public static partial class Store
{
    /// <summary>The generation of the posted download set: 0 = not known yet, &lt; 0 = <c>offline.db</c> could not be
    /// read this session (the sweep evicts nothing). Any thread writes (<see cref="SetDiskPins"/>), the store thread reads.</summary>
    static long s_pinGeneration;

    /// <summary>The posted set, swapped whole. Never mutated after it is published.</summary>
    static volatile IReadOnlySet<string> s_diskPins = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>A pass found the pins unknown and evicted nothing: the first real generation asks for a pass at once
    /// rather than six hours later.</summary>
    static volatile bool s_sweepOwed;

    /// <summary>The last census (store thread writes, any thread reads), or null before the first one.</summary>
    static Settings.MetadataCacheSnapshot? s_census;

    /// <summary>The offline manager posts the uris of every downloaded collection and item (any thread; replaces the set).
    /// generation 0 means "not known yet": the sweep does not run before the first real generation arrives.
    /// <para>A post older than the one already held is ignored (two posts may race across threads); the set is taken as
    /// given and never mutated, so the caller hands over a set it will not touch again.</para></summary>
    public static void SetDiskPins(long generation, IReadOnlySet<string> downloaded)
    {
        ArgumentNullException.ThrowIfNull(downloaded);
        if (generation <= 0) return;
        lock (s_pinLock)
        {
            long held = Interlocked.Read(ref s_pinGeneration);
            if (held < 0 || generation < held) return;                 // the session is off, or a stale post
            s_diskPins = downloaded;                                   // the set first: a reader that sees the generation sees it
            Interlocked.Exchange(ref s_pinGeneration, generation);
        }
        if (s_sweepOwed)
        {
            s_sweepOwed = false;
            Tick();
        }
    }

    /// <summary>The offline manager could not read <c>offline.db</c> this session: it cannot say what is downloaded, so
    /// the sweep evicts nothing until the next launch (plan §5.4's guard).</summary>
    public static void DiskPinsUnavailable()
    {
        lock (s_pinLock) Interlocked.Exchange(ref s_pinGeneration, -1);
    }

    static readonly object s_pinLock = new();

    /// <summary>The generation the sweep is judging by (0 = not known yet, &lt; 0 = off this session).</summary>
    public static long DiskPinGeneration => Interlocked.Read(ref s_pinGeneration);

    /// <summary>Is this uri downloaded (the downloads tier)? Any thread; an ordinal set lookup.</summary>
    public static bool IsDiskPinned(string uri) => !string.IsNullOrEmpty(uri) && s_diskPins.Contains(uri);

    /// <summary>May the sweep evict anything? Only once the download set is known.</summary>
    static bool SweepMayEvict => Interlocked.Read(ref s_pinGeneration) >= 1;

    /// <summary>The library tier, as a boolean SQL expression over a kind table's <c>uri</c> (parameter <c>$s</c> = the
    /// scope): the child or the owner of a library edge (Liked, SavedAlbums, FollowedArtists, SavedShows, Pins), a
    /// playlist the rootlist holds, a member of such a playlist. Rootlist keys are <c>rootlist:&lt;owner&gt;</c>, a
    /// prefix range on the primary key (<c>':'</c> is 0x3A, <c>';'</c> the next byte). Every subquery is non-correlated,
    /// so sqlite answers each once per statement.</summary>
    static readonly string LibraryPinned =
        "(uri IN (SELECT child FROM edge WHERE scope_id=$s AND kind BETWEEN " + (int)EdgeRelation.Liked + " AND " + (int)EdgeRelation.Pins + ")" +
        " OR uri IN (SELECT parent FROM edge WHERE scope_id=$s AND kind BETWEEN " + (int)EdgeRelation.Liked + " AND " + (int)EdgeRelation.Pins + ")" +
        " OR uri IN (SELECT uri FROM list_item WHERE scope_id=$s AND list>='rootlist:' AND list<'rootlist;')" +
        " OR uri IN (SELECT uri FROM list_item WHERE scope_id=$s AND list IN" +
        " (SELECT uri FROM list_item WHERE scope_id=$s AND list>='rootlist:' AND list<'rootlist;')))";

    /// <summary>THE SWEEP'S CANDIDATE QUERY for one kind table: its coldest rows of this scope, the library tier left
    /// out (so pinned rows can never fill the window and starve the cache rows behind them).</summary>
    static string SweepCandidates(string table)
        => $"SELECT uri,touched,fetched_at,length(uri)+64 FROM {table} WHERE scope_id=$s AND NOT {LibraryPinned} AND NOT {DiskKept} ORDER BY touched ASC LIMIT $n;";

    /// <summary>The downloads tier, as a boolean SQL expression over a kind table's <c>uri</c>: the closure
    /// <see cref="DiskTierCore"/> wrote. Valid on the WRITE connection only (a temp table is the connection's).</summary>
    const string DiskKept = "(uri IN (SELECT uri FROM temp.disk_keep))";

    /// <summary>The closure as the last pass built it (store thread writes, any thread reads; swapped whole).</summary>
    static volatile HashSet<string> s_diskKept = new(StringComparer.Ordinal);

    /// <summary>STORE THREAD, under the write lock (inside <paramref name="tx"/> when one is open): close the posted set over
    /// the file into <c>temp.disk_keep</c> for each of <paramref name="scopes"/> (see the file header), and publish it as
    /// <see cref="s_diskKept"/>. Three statements per scope, each answered by a primary key (<c>list_item</c>, <c>edge</c>,
    /// the track table) against the temp table's.</summary>
    static HashSet<string> DiskTierCore(Db db, SqliteTransaction? tx, ReadOnlySpan<long> scopes)
    {
        lock (db.WriteLock)
        {
            Run("CREATE TEMP TABLE IF NOT EXISTS disk_keep(uri TEXT PRIMARY KEY) WITHOUT ROWID;", 0);
            Run("DELETE FROM temp.disk_keep;", 0);
            IReadOnlySet<string> posted = s_diskPins;
            if (posted.Count > 0)
            {
                using var keep = db.Write.CreateCommand();
                keep.Transaction = tx;
                keep.CommandText = "INSERT OR IGNORE INTO temp.disk_keep(uri) VALUES($u);";
                var u = keep.Parameters.Add(new SqliteParameter("$u", ""));
                foreach (string uri in posted) { u.Value = uri; keep.ExecuteNonQuery(); }

                string? tracks = s_shapes[(byte)EntityKind.Track]?.Shape.Table;
                foreach (long scope in scopes)
                {
                    // The rows of every downloaded list (a playlist's, an album's), then those rows' artists and albums.
                    Run("INSERT OR IGNORE INTO temp.disk_keep(uri) SELECT uri FROM list_item WHERE scope_id=$s AND list IN (SELECT uri FROM temp.disk_keep);", scope);
                    Run("INSERT OR IGNORE INTO temp.disk_keep(uri) SELECT child FROM edge WHERE scope_id=$s AND kind=" + (int)EdgeRelation.TrackArtists +
                        " AND parent IN (SELECT uri FROM temp.disk_keep);", scope);
                    if (tracks is not null)
                        Run($"INSERT OR IGNORE INTO temp.disk_keep(uri) SELECT album_uri FROM {tracks} WHERE scope_id=$s AND uri IN (SELECT uri FROM temp.disk_keep)" +
                            " AND typeof(album_uri)='text' AND album_uri<>'';", scope);
                }
            }

            var kept = new HashSet<string>(StringComparer.Ordinal);
            using (var read = db.Write.CreateCommand())
            {
                read.Transaction = tx;
                read.CommandText = "SELECT uri FROM temp.disk_keep;";
                using SqliteDataReader r = read.ExecuteReader();
                while (r.Read()) kept.Add(r.GetString(0));
            }
            s_diskKept = kept;
            return kept;
        }

        void Run(string sql, long scope)
        {
            using var cmd = db.Write.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.Add(new SqliteParameter("$s", scope));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>A candidate's flags: <see cref="SweepFlags.Pinned"/> when it is in the downloads tier. The candidate query
    /// already leaves both pinned tiers out; this is the second guard, for a set posted after the pass closed it.</summary>
    static SweepFlags SweepFlagsOf(string uri) => IsDiskPinned(uri) || s_diskKept.Contains(uri) ? SweepFlags.Pinned : SweepFlags.None;

    /// <summary>STORE THREAD, at the start of a pass. Close the downloads tier over the file (<see cref="DiskTierCore"/>), count
    /// the rows of this scope and the pinned ones (a row of either tier, once), and estimate the pinned tiers' share of the
    /// file. Published as the census; returns the pinned bytes the budget leg must not count. Reads on the write connection,
    /// under its lock, because the downloads tier is a temp table there.</summary>
    static long CensusCore(Db db, long fileBytes)
    {
        int rows = 0, pinned = 0, overviews = 0, lists = 0;
        try
        {
            lock (db.WriteLock)
            {
                DiskTierCore(db, null, [s_scopeId]);
                for (int k = 0; k < s_shapes.Length; k++)
                {
                    if (s_shapes[k] is not { } sql) continue;
                    using var cmd = db.Write.CreateCommand();
                    cmd.CommandText = $"SELECT count(*), coalesce(sum({LibraryPinned} OR {DiskKept}),0) FROM {sql.Shape.Table} WHERE scope_id=$s;";
                    cmd.Parameters.Add(new SqliteParameter("$s", s_scopeId));
                    using SqliteDataReader r = cmd.ExecuteReader();
                    if (!r.Read()) continue;
                    rows += (int)r.GetInt64(0);
                    pinned += (int)r.GetInt64(1);
                    if (sql.Shape.Kind == EntityKind.Artist) overviews = (int)r.GetInt64(0);
                }
                using (var cmd = db.Write.CreateCommand())
                {
                    cmd.CommandText = "SELECT count(*) FROM list_head WHERE scope_id=$s;";
                    cmd.Parameters.Add(new SqliteParameter("$s", s_scopeId));
                    lists = cmd.ExecuteScalar() is long n ? (int)n : 0;
                }
            }
        }
        catch (Exception ex) { s_faults++; Fault("census", ex); return 0; }

        var census = Settings.KeptOffline(fileBytes, rows, pinned, overviews, lists, s_policy.ByteBudget);
        lock (s_pinLock) s_census = census;
        return census.PinnedBytes;
    }

    /// <summary>Settings › Storage's metadata line (<see cref="Settings.MetadataCacheSnapshot"/>, the "kept offline"
    /// figure): the last census, and a fresh one queued behind it. Any thread, never blocks: null until the store has
    /// counted once (the line shows its generic sentence until then).</summary>
    public static Settings.MetadataCacheSnapshot? MetadataCensus()
    {
        if (s_open)
            Enqueue(static () =>
            {
                if (s_db is { } db) CensusCore(db, FileBytes(db));
            });
        lock (s_pinLock) return s_census;
    }
}
