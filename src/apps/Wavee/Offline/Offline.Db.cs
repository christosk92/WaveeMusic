// ── Offline/Offline.Db.cs ────────────────────────────────────────────────────────────────────────────────────────────
// OfflineStore: migration 2 of offline.db (bindings, collections, entries, assets, leases), migration 4 (the new-episode policy's
// episode_policies and episode_auto) and the manager's statements
//
// Role: PERSISTENCE (offline-app-behaviour-implementation.md section 14, M1; the owner design's durable state; transfer plan
// D3 and D4)
//
//   module load        the migrations register themselves with OfflineDb.AddMigration(2) and (4) before anything can open the
//                      file, so a file at version 2 or 4 never reads as TooNew. (3 is the outbox's, Entities/Outbox.Db.cs.)
//   wavee-offline-db   every statement below runs on OfflineDb's one thread, inside a job it was posted with (Write for a
//                      change, Post or AskAsync for a read). Provider calls and transfers never run inside a transaction.
//
// Transfer plan D3: the engine owns run_id, attempts, retry_at, block_reason and reserved_bytes in its own `transfers` row,
// whose transfer_id is assets.acquisition_id. stored_bytes stays here: it outlives the transfer row. The guarded
// completion is the engine's UPDATE then CompleteAsset, in one transaction (TransferOptions.OnCompleting).

using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace Wavee;

internal static class OfflineStore
{
    /// <summary>offline.db's version once the manager's tables exist.</summary>
    public const int Schema = 2;

    /// <summary>offline.db's version once the new-episode policy's tables exist (offline plan 14.4, M6).</summary>
    public const int EpisodesSchema = 4;

    static readonly Action<SqliteConnection, SqliteTransaction> s_migration2 = static (c, tx) =>
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Migration2;
        cmd.ExecuteNonQuery();
    };

    static readonly Action<SqliteConnection, SqliteTransaction> s_migration4 = static (c, tx) =>
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Migration4;
        cmd.ExecuteNonQuery();
    };

    /// <summary>Registers migrations 2 and 4 when the assembly loads: before Transfers.Use or the inspector can open the file.</summary>
    [ModuleInitializer]
    internal static void RegisterSchema()
    {
        OfflineDb.AddMigration(Schema, "offline manager", s_migration2);
        OfflineDb.AddMigration(EpisodesSchema, "new-episode policy", s_migration4);
    }

    /// <summary>The new-episode policy's record (Offline.Episodes.cs). IF NOT EXISTS: a file at version 3 that a build before this
    /// migration already gave the two tables (the policy created them itself then, with these very columns) upgrades without
    /// touching them; a file without them gets them. Either way the file ends at version 4 with the same tables.</summary>
    const string Migration4 = """
        CREATE TABLE IF NOT EXISTS episode_policies (
          binding_id  TEXT    NOT NULL,
          show_uri    TEXT    NOT NULL,
          keep        INTEGER NOT NULL,
          on_utc_ms   INTEGER NOT NULL,
          PRIMARY KEY (binding_id, show_uri));
        CREATE TABLE IF NOT EXISTS episode_auto (
          binding_id         TEXT    NOT NULL,
          item_id            TEXT    NOT NULL,
          show_uri           TEXT    NOT NULL,
          published_utc_ms   INTEGER NOT NULL,
          downloaded_utc_ms  INTEGER NOT NULL,
          played_utc_ms      INTEGER NOT NULL DEFAULT 0,
          state              INTEGER NOT NULL,
          PRIMARY KEY (binding_id, item_id));
        """;

    const string Migration2 = """
        CREATE TABLE bindings (
          binding_id           TEXT PRIMARY KEY,
          provider             TEXT NOT NULL,
          account_ref          TEXT NOT NULL,
          status               TEXT NOT NULL DEFAULT 'Active' CHECK (status IN ('Active', 'Closed')),
          local_state          INTEGER NOT NULL DEFAULT 0,
          grant_expiry_utc_ms  INTEGER,
          created_utc_ms       INTEGER NOT NULL,
          closed_utc_ms        INTEGER NOT NULL DEFAULT 0
        ) WITHOUT ROWID;
        CREATE UNIQUE INDEX bindings_live ON bindings(provider, account_ref) WHERE status = 'Active';

        CREATE TABLE collections (
          binding_id           TEXT NOT NULL REFERENCES bindings(binding_id) ON DELETE CASCADE,
          collection_id        TEXT NOT NULL,
          intent_id            TEXT NOT NULL,
          requested_quality    INTEGER NOT NULL,
          paused               INTEGER NOT NULL DEFAULT 0,
          refresh_seq          INTEGER NOT NULL DEFAULT 1,
          applied_refresh_seq  INTEGER NOT NULL DEFAULT 0,
          committed_revision   TEXT NOT NULL DEFAULT '',
          kind                 TEXT NOT NULL DEFAULT '',
          title                TEXT NOT NULL DEFAULT '',
          subtitle             TEXT NOT NULL DEFAULT '',
          saved_utc_ms         INTEGER NOT NULL,
          refreshed_utc_ms     INTEGER NOT NULL DEFAULT 0,
          PRIMARY KEY (binding_id, collection_id)
        ) WITHOUT ROWID;

        CREATE TABLE assets (
          binding_id           TEXT NOT NULL REFERENCES bindings(binding_id) ON DELETE CASCADE,
          asset_id             TEXT NOT NULL,
          item_id              TEXT NOT NULL,
          rendition_key        TEXT NOT NULL,
          quality              INTEGER NOT NULL,
          format               TEXT NOT NULL DEFAULT '',
          acquisition_id       TEXT NOT NULL,
          state                TEXT NOT NULL CHECK (state IN ('Queued', 'Acquiring', 'Ready', 'Unavailable', 'Retiring', 'Repair')),
          length_hint          INTEGER NOT NULL DEFAULT -1,
          stored_bytes         INTEGER NOT NULL DEFAULT 0,
          detail               TEXT NOT NULL DEFAULT '',
          created_utc_ms       INTEGER NOT NULL,
          updated_utc_ms       INTEGER NOT NULL,
          PRIMARY KEY (binding_id, asset_id)
        ) WITHOUT ROWID;
        CREATE UNIQUE INDEX assets_acquisition ON assets(acquisition_id);
        CREATE UNIQUE INDEX assets_live_rendition ON assets(binding_id, rendition_key) WHERE state <> 'Retiring';
        CREATE INDEX assets_state ON assets(binding_id, state);

        CREATE TABLE entries (
          binding_id           TEXT NOT NULL,
          collection_id        TEXT NOT NULL,
          ordinal              INTEGER NOT NULL,
          item_id              TEXT NOT NULL,
          title                TEXT NOT NULL DEFAULT '',
          subtitle             TEXT NOT NULL DEFAULT '',
          duration_ms          INTEGER NOT NULL DEFAULT 0,
          outcome              INTEGER NOT NULL DEFAULT 0,
          target_asset_id      TEXT,
          fallback_asset_id    TEXT,
          failure              TEXT NOT NULL DEFAULT '',
          PRIMARY KEY (binding_id, collection_id, ordinal),
          FOREIGN KEY (binding_id, collection_id) REFERENCES collections(binding_id, collection_id) ON DELETE CASCADE,
          FOREIGN KEY (binding_id, target_asset_id) REFERENCES assets(binding_id, asset_id),
          FOREIGN KEY (binding_id, fallback_asset_id) REFERENCES assets(binding_id, asset_id)
        ) WITHOUT ROWID;
        CREATE INDEX entries_target ON entries(binding_id, target_asset_id);
        CREATE INDEX entries_fallback ON entries(binding_id, fallback_asset_id);
        CREATE INDEX entries_item ON entries(binding_id, item_id);

        CREATE TABLE leases (
          lease_id             INTEGER PRIMARY KEY,
          binding_id           TEXT NOT NULL,
          asset_id             TEXT NOT NULL,
          acquisition_id       TEXT NOT NULL,
          holder               TEXT NOT NULL DEFAULT '',
          taken_utc_ms         INTEGER NOT NULL,
          FOREIGN KEY (binding_id, asset_id) REFERENCES assets(binding_id, asset_id) ON DELETE CASCADE
        );
        CREATE INDEX leases_acquisition ON leases(acquisition_id);
        """;

    // ══ codes ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    public static string StateText(AssetState s) => s switch
    {
        AssetState.Queued => "Queued",
        AssetState.Acquiring => "Acquiring",
        AssetState.Ready => "Ready",
        AssetState.Unavailable => "Unavailable",
        AssetState.Retiring => "Retiring",
        AssetState.Repair => "Repair",
        _ => throw new ArgumentOutOfRangeException(nameof(s), s, "an asset row has a state"),
    };

    public static AssetState StateOf(string? text) => text switch
    {
        "Queued" => AssetState.Queued,
        "Acquiring" => AssetState.Acquiring,
        "Ready" => AssetState.Ready,
        "Unavailable" => AssetState.Unavailable,
        "Retiring" => AssetState.Retiring,
        "Repair" => AssetState.Repair,
        _ => AssetState.None,
    };

    // ══ bindings ══════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A stored binding row.</summary>
    internal readonly record struct StoredBinding(Guid BindingId, string ProviderId, string AccountRef, bool Active, BindingState LocalState, long GrantExpiryUtcMs);

    /// <summary>Db thread: the live binding of (provider, account), or null.</summary>
    public static StoredBinding? FindActiveBinding(OfflineDb db, string providerId, string accountRef)
    {
        SqliteCommand cmd = db.Bind("SELECT binding_id, provider, account_ref, status, local_state, grant_expiry_utc_ms FROM bindings " +
                                    "WHERE provider=$provider AND account_ref=$account AND status='Active';", null)
            .WithValue("$provider", providerId).WithValue("$account", accountRef);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? ReadBinding(r) : null;
    }

    public static StoredBinding? ReadBinding(OfflineDb db, Guid bindingId)
    {
        SqliteCommand cmd = db.Bind("SELECT binding_id, provider, account_ref, status, local_state, grant_expiry_utc_ms FROM bindings " +
                                    "WHERE binding_id=$binding;", null)
            .WithValue("$binding", Id(bindingId));
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? ReadBinding(r) : null;
    }

    static StoredBinding ReadBinding(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetString(3) == "Active", (BindingState)r.GetInt64(4),
        r.IsDBNull(5) ? 0 : r.GetInt64(5));

    /// <summary>Insert the binding (Active) or refresh its local state and grant.</summary>
    public static void SaveBinding(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, BindingState local, long grantExpiryUtcMs, long nowUtcMs)
        => db.Bind("INSERT INTO bindings (binding_id, provider, account_ref, status, local_state, grant_expiry_utc_ms, created_utc_ms) " +
                   "VALUES ($binding, $provider, $account, 'Active', $local, $expiry, $now) " +
                   "ON CONFLICT(binding_id) DO UPDATE SET status='Active', local_state=excluded.local_state, " +
                   "grant_expiry_utc_ms=excluded.grant_expiry_utc_ms, closed_utc_ms=0;", tx)
            .WithValue("$binding", binding.Id).WithValue("$provider", binding.ProviderId).WithValue("$account", binding.AccountRef)
            .WithValue("$local", (long)local).WithValue("$expiry", grantExpiryUtcMs > 0 ? grantExpiryUtcMs : null).WithValue("$now", nowUtcMs)
            .ExecuteNonQuery();

    /// <summary>Sign-out or an account switch: committed before the account's selector and credentials go. Nothing of the
    /// binding is deleted here; retention runs only within the binding, later.</summary>
    public static bool CloseBinding(OfflineDb db, SqliteTransaction tx, Guid bindingId, long nowUtcMs)
        => db.Bind("UPDATE bindings SET status='Closed', local_state=$closed, closed_utc_ms=$now WHERE binding_id=$binding AND status='Active';", tx)
            .WithValue("$binding", Id(bindingId)).WithValue("$closed", (long)BindingState.Closed).WithValue("$now", nowUtcMs)
            .ExecuteNonQuery() == 1;

    // ══ collections: the intent ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Save: insert the collection with a new intent ID, or, when it is already saved, change its quality (and ask
    /// for a refresh) only when the quality differs. Repeating Save with the same quality changes nothing.</summary>
    public static void UpsertCollection(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key, OfflineQuality quality,
        string intentId, long nowUtcMs)
        => db.Bind("INSERT INTO collections (binding_id, collection_id, intent_id, requested_quality, saved_utc_ms) " +
                   "VALUES ($binding, $collection, $intent, $quality, $now) " +
                   "ON CONFLICT(binding_id, collection_id) DO UPDATE SET requested_quality=excluded.requested_quality, " +
                   "refresh_seq=refresh_seq+1 WHERE requested_quality<>excluded.requested_quality;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$intent", intentId)
            .WithValue("$quality", (long)quality).WithValue("$now", nowUtcMs).ExecuteNonQuery();

    /// <summary>Remove: the collection and its entries go (ON DELETE CASCADE); every asset that loses its last reference turns
    /// Retiring in the same transaction. Returns the number retired.</summary>
    public static int DeleteCollection(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key, long nowUtcMs)
    {
        int deleted = db.Bind("DELETE FROM collections WHERE binding_id=$binding AND collection_id=$collection;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).ExecuteNonQuery();
        return deleted == 0 ? 0 : RetireOrphans(db, tx, binding, nowUtcMs);
    }

    public static bool SetPaused(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key, bool paused)
        => db.Bind("UPDATE collections SET paused=$paused WHERE binding_id=$binding AND collection_id=$collection;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$paused", paused ? 1L : 0L)
            .ExecuteNonQuery() == 1;

    /// <summary>Ask for a refresh (Retry, a reconnect, a settled revision change): refresh_seq rises; the applied sequence
    /// catches up when a guarded replace commits.</summary>
    public static bool RequestRefresh(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key)
        => db.Bind("UPDATE collections SET refresh_seq=refresh_seq+1 WHERE binding_id=$binding AND collection_id=$collection;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).ExecuteNonQuery() == 1;

    /// <summary>What a refresh captures before it reads the provider, and checks again before it replaces anything.</summary>
    internal readonly record struct RefreshGuard(string IntentId, long RefreshSeq, long AppliedRefreshSeq, OfflineQuality Quality);

    public static RefreshGuard? ReadGuard(OfflineDb db, ProviderBinding binding, CollectionKey key)
    {
        SqliteCommand cmd = db.Bind("SELECT intent_id, refresh_seq, applied_refresh_seq, requested_quality FROM collections " +
                                    "WHERE binding_id=$binding AND collection_id=$collection;", null)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? new RefreshGuard(r.GetString(0), r.GetInt64(1), r.GetInt64(2), (OfflineQuality)r.GetInt64(3)) : null;
    }

    /// <summary>The collections of a binding whose refresh is owed (refresh_seq ahead of the applied one).</summary>
    public static List<CollectionKey> OwedRefreshes(OfflineDb db, ProviderBinding binding)
    {
        var owed = new List<CollectionKey>();
        SqliteCommand cmd = db.Bind("SELECT collection_id FROM collections WHERE binding_id=$binding AND refresh_seq>applied_refresh_seq " +
                                    "ORDER BY saved_utc_ms;", null)
            .WithValue("$binding", binding.Id);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read()) owed.Add(new CollectionKey(r.GetString(0)));
        return owed;
    }

    /// <summary>The guarded replace: only when the intent and the refresh sequence captured before the read still hold (the
    /// binding epoch is the caller's check, before and after). Each occurrence keeps the asset links its earlier occurrence
    /// had (the k-th occurrence of an item takes the k-th earlier one's), so a reorder moves nothing on disk. Assets that
    /// lost their last reference turn Retiring in the same transaction. False: the guard failed, nothing changed.</summary>
    public static bool ReplaceMembership(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key, in RefreshGuard guard,
        CollectionSnapshot snapshot, long nowUtcMs)
    {
        SqliteCommand check = db.Bind("SELECT 1 FROM collections WHERE binding_id=$binding AND collection_id=$collection " +
                                      "AND intent_id=$intent AND refresh_seq=$seq;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$intent", guard.IntentId).WithValue("$seq", guard.RefreshSeq);
        if (check.ExecuteScalar() is null) return false;

        var links = new Dictionary<string, Queue<(string? Target, string? Fallback, string Failure)>>(StringComparer.Ordinal);
        SqliteCommand old = db.Bind("SELECT item_id, target_asset_id, fallback_asset_id, failure FROM entries " +
                                    "WHERE binding_id=$binding AND collection_id=$collection ORDER BY ordinal;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value);
        using (SqliteDataReader r = old.ExecuteReader())
        {
            while (r.Read())
            {
                string item = r.GetString(0);
                if (!links.TryGetValue(item, out var queue)) links[item] = queue = new();
                queue.Enqueue((r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3)));
            }
        }

        db.Bind("DELETE FROM entries WHERE binding_id=$binding AND collection_id=$collection;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).ExecuteNonQuery();

        SqliteCommand insert = db.Bind("INSERT INTO entries (binding_id, collection_id, ordinal, item_id, title, subtitle, duration_ms, outcome, " +
                                       "target_asset_id, fallback_asset_id, failure) VALUES ($binding, $collection, $ordinal, $item, $title, " +
                                       "$subtitle, $duration, $outcome, $target, $fallback, $failure);", tx);
        for (int i = 0; i < snapshot.Entries.Count; i++)
        {
            SnapshotEntry e = snapshot.Entries[i];
            (string? target, string? fallback, string failure) = links.TryGetValue(e.Item.Value, out var queue) && queue.Count > 0
                ? queue.Dequeue() : (null, null, "");
            insert.WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$ordinal", (long)i)
                .WithValue("$item", e.Item.Value).WithValue("$title", e.Title).WithValue("$subtitle", e.Subtitle)
                .WithValue("$duration", e.DurationMs).WithValue("$outcome", (long)e.Outcome)
                .WithValue("$target", target).WithValue("$fallback", fallback)
                .WithValue("$failure", e.Outcome == ItemOutcome.Available ? failure : "")
                .ExecuteNonQuery();
        }

        db.Bind("UPDATE collections SET committed_revision=$revision, applied_refresh_seq=$seq, kind=$kind, title=$title, subtitle=$subtitle, " +
                "refreshed_utc_ms=$now WHERE binding_id=$binding AND collection_id=$collection;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$revision", snapshot.Revision)
            .WithValue("$seq", guard.RefreshSeq).WithValue("$kind", snapshot.Kind).WithValue("$title", snapshot.Title)
            .WithValue("$subtitle", snapshot.Subtitle).WithValue("$now", nowUtcMs).ExecuteNonQuery();
        RetireOrphans(db, tx, binding, nowUtcMs);
        return true;
    }

    /// <summary>Every live asset of the binding that no entry references (as target or fallback) turns Retiring.</summary>
    public static int RetireOrphans(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, long nowUtcMs)
        => db.Bind("UPDATE assets SET state='Retiring', updated_utc_ms=$now WHERE binding_id=$binding AND state<>'Retiring' " +
                   "AND NOT EXISTS (SELECT 1 FROM entries e WHERE e.binding_id=assets.binding_id " +
                   "AND (e.target_asset_id=assets.asset_id OR e.fallback_asset_id=assets.asset_id));", tx)
            .WithValue("$binding", binding.Id).WithValue("$now", nowUtcMs).ExecuteNonQuery();

    // ══ assets (M2 plans and completes through these) ═════════════════════════════════════════════════════════════════

    /// <summary>The live asset of a rendition in the binding, or null: a plan with a matching key attaches to it.</summary>
    public static (string AssetId, AcquisitionId Acquisition, AssetState State)? FindLiveAsset(OfflineDb db, SqliteTransaction? tx,
        ProviderBinding binding, string renditionKey)
    {
        SqliteCommand cmd = db.Bind("SELECT asset_id, acquisition_id, state FROM assets WHERE binding_id=$binding AND rendition_key=$rendition " +
                                    "AND state<>'Retiring';", tx)
            .WithValue("$binding", binding.Id).WithValue("$rendition", renditionKey);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), new AcquisitionId(r.GetString(1)), StateOf(r.GetString(2))) : null;
    }

    /// <summary>A new asset for a plan, with its acquisition ID persisted before any external work.</summary>
    public static void InsertAsset(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, string assetId, AcquisitionId acquisition,
        RenditionPlan plan, AssetState state, long nowUtcMs)
        => db.Bind("INSERT INTO assets (binding_id, asset_id, item_id, rendition_key, quality, format, acquisition_id, state, length_hint, " +
                   "created_utc_ms, updated_utc_ms) VALUES ($binding, $asset, $item, $rendition, $quality, $format, $acquisition, $state, " +
                   "$length, $now, $now);", tx)
            .WithValue("$binding", binding.Id).WithValue("$asset", assetId).WithValue("$item", plan.Item.Value)
            .WithValue("$rendition", plan.RenditionKey).WithValue("$quality", (long)plan.Quality).WithValue("$format", plan.Format)
            .WithValue("$acquisition", acquisition.Value).WithValue("$state", StateText(state)).WithValue("$length", plan.LengthHint)
            .WithValue("$now", nowUtcMs).ExecuteNonQuery();

    /// <summary>Point the entries of a collection that hold <paramref name="item"/> at an asset (and, on a quality change,
    /// keep the old one as the fallback until the new one is Ready).</summary>
    public static int AttachTarget(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key, ItemKey item, string assetId,
        string? fallbackAssetId)
        => db.Bind("UPDATE entries SET target_asset_id=$asset, fallback_asset_id=$fallback, failure='' WHERE binding_id=$binding " +
                   "AND collection_id=$collection AND item_id=$item;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$item", item.Value)
            .WithValue("$asset", assetId).WithValue("$fallback", fallbackAssetId).ExecuteNonQuery();

    /// <summary>A refusal or a failure on the entries of a collection that hold <paramref name="item"/>.</summary>
    public static int SetEntryFailure(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key, ItemKey item,
        ItemOutcome outcome, string failure)
        => db.Bind("UPDATE entries SET outcome=$outcome, failure=$failure WHERE binding_id=$binding AND collection_id=$collection AND item_id=$item;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$item", item.Value)
            .WithValue("$outcome", (long)outcome).WithValue("$failure", failure).ExecuteNonQuery();

    /// <summary>Move an asset from one state to another (the <paramref name="from"/> guard keeps a late writer out).</summary>
    public static bool SetAssetState(OfflineDb db, SqliteTransaction tx, AcquisitionId acquisition, AssetState from, AssetState to, string detail,
        long nowUtcMs)
        => db.Bind("UPDATE assets SET state=$to, detail=$detail, updated_utc_ms=$now WHERE acquisition_id=$acquisition AND state=$from;", tx)
            .WithValue("$acquisition", acquisition.Value).WithValue("$from", StateText(from)).WithValue("$to", StateText(to))
            .WithValue("$detail", detail).WithValue("$now", nowUtcMs).ExecuteNonQuery() == 1;

    /// <summary>The owner design's guarded completion, after the engine's own UPDATE in the same transaction: Ready only for
    /// an acquisition that is Acquiring and still the target of an entry. Zero rows: the caller reconciles (a late
    /// duplicate for an already-Ready acquisition is harmless; an unreferenced one is retired through its row).</summary>
    public static bool CompleteAsset(SqliteConnection c, SqliteTransaction tx, AcquisitionId acquisition, long storedBytes, long nowUtcMs)
    {
        OfflineDb db = OfflineDb.Current ?? throw new InvalidOperationException("offline.db is not open");
        _ = c;   // the engine hands its connection; the prepared statement lives on the same one
        return db.Bind("UPDATE assets SET state='Ready', stored_bytes=$stored, detail='', updated_utc_ms=$now WHERE acquisition_id=$acquisition " +
                       "AND state='Acquiring' AND EXISTS (SELECT 1 FROM entries e WHERE e.binding_id=assets.binding_id " +
                       "AND e.target_asset_id=assets.asset_id);", tx)
            .WithValue("$acquisition", acquisition.Value).WithValue("$stored", storedBytes).WithValue("$now", nowUtcMs)
            .ExecuteNonQuery() == 1;
    }

    /// <summary>The Retiring assets of a binding: the cleanup's work list (repeated at every start: idempotent removal).</summary>
    public static List<(string AssetId, AcquisitionId Acquisition)> Retiring(OfflineDb db, ProviderBinding binding)
    {
        var list = new List<(string, AcquisitionId)>();
        SqliteCommand cmd = db.Bind("SELECT asset_id, acquisition_id FROM assets WHERE binding_id=$binding AND state='Retiring';", null)
            .WithValue("$binding", binding.Id);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read()) list.Add((r.GetString(0), new AcquisitionId(r.GetString(1))));
        return list;
    }

    /// <summary>The asset row goes once its local removal is confirmed. Refused while an entry still references it.</summary>
    public static bool DeleteRetired(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, string assetId)
        => db.Bind("DELETE FROM assets WHERE binding_id=$binding AND asset_id=$asset AND state='Retiring' AND NOT EXISTS " +
                   "(SELECT 1 FROM entries e WHERE e.binding_id=assets.binding_id AND (e.target_asset_id=assets.asset_id " +
                   "OR e.fallback_asset_id=assets.asset_id));", tx)
            .WithValue("$binding", binding.Id).WithValue("$asset", assetId).ExecuteNonQuery() == 1;

    // ══ leases (M3 takes and releases them) ═══════════════════════════════════════════════════════════════════════════

    /// <summary>A lease row from an earlier process holds nothing: cleared at bind (recovery), before any open.</summary>
    public static int ClearLeases(OfflineDb db, SqliteTransaction tx)
        => db.Bind("DELETE FROM leases;", tx).ExecuteNonQuery();

    public static long InsertLease(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, string assetId, AcquisitionId acquisition,
        string holder, long nowUtcMs)
        => Convert.ToInt64(db.Bind("INSERT INTO leases (binding_id, asset_id, acquisition_id, holder, taken_utc_ms) VALUES " +
                                   "($binding, $asset, $acquisition, $holder, $now) RETURNING lease_id;", tx)
            .WithValue("$binding", binding.Id).WithValue("$asset", assetId).WithValue("$acquisition", acquisition.Value)
            .WithValue("$holder", holder).WithValue("$now", nowUtcMs).ExecuteScalar(), CultureInfo.InvariantCulture);

    public static bool DeleteLease(OfflineDb db, SqliteTransaction tx, long leaseId)
        => db.Bind("DELETE FROM leases WHERE lease_id=$lease;", tx).WithValue("$lease", leaseId).ExecuteNonQuery() == 1;

    // ══ the inventory ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Db thread: the binding's committed inventory. <paramref name="binding"/> null: an empty inventory at the
    /// file's schema.</summary>
    public static OfflineInventory LoadInventory(OfflineDb db, ProviderBinding? binding, long version)
    {
        int schema = db.Facts.Schema;
        var items = new Dictionary<string, OfflineItem>(StringComparer.Ordinal);
        if (binding is null || schema < Schema || db.Connection is null)
            return new OfflineInventory(version, schema, null, [], default, items);

        OfflineBindingInfo? info = null;
        if (ReadBinding(db, binding.BindingId) is { } b)
            info = new OfflineBindingInfo(b.BindingId, b.ProviderId, b.AccountRef, binding.Epoch, b.Active ? b.LocalState : BindingState.Closed, b.GrantExpiryUtcMs);

        // entries, in collection then ordinal order, with the effective asset (the target, or a Ready fallback)
        var byCollection = new Dictionary<string, List<OfflineEntry>>(StringComparer.Ordinal);
        SqliteCommand entries = db.Bind(
            "SELECT e.collection_id, e.ordinal, e.item_id, e.title, e.subtitle, e.duration_ms, e.outcome, e.failure, " +
            "t.asset_id, t.acquisition_id, t.state, t.length_hint, t.stored_bytes, f.asset_id, f.acquisition_id, f.state, f.stored_bytes " +
            "FROM entries e LEFT JOIN assets t ON t.binding_id=e.binding_id AND t.asset_id=e.target_asset_id " +
            "LEFT JOIN assets f ON f.binding_id=e.binding_id AND f.asset_id=e.fallback_asset_id " +
            "WHERE e.binding_id=$binding ORDER BY e.collection_id, e.ordinal;", null)
            .WithValue("$binding", binding.Id);
        using (SqliteDataReader r = entries.ExecuteReader())
        {
            while (r.Read())
            {
                string assetId = r.IsDBNull(8) ? "" : r.GetString(8);
                var acquisition = new AcquisitionId(r.IsDBNull(9) ? "" : r.GetString(9));
                AssetState state = r.IsDBNull(10) ? AssetState.None : StateOf(r.GetString(10));
                long length = r.IsDBNull(11) ? -1 : r.GetInt64(11), stored = r.IsDBNull(12) ? 0 : r.GetInt64(12);
                if (state != AssetState.Ready && !r.IsDBNull(15) && StateOf(r.GetString(15)) == AssetState.Ready)
                {
                    assetId = r.GetString(13);
                    acquisition = new AcquisitionId(r.GetString(14));
                    state = AssetState.Ready;
                    stored = r.GetInt64(16);
                }
                var entry = new OfflineEntry((int)r.GetInt64(1), new ItemKey(r.GetString(2)), r.GetString(3), r.GetString(4), r.GetInt64(5),
                    (ItemOutcome)r.GetInt64(6), assetId, acquisition, state, length, stored, r.GetString(7));
                string collection = r.GetString(0);
                if (!byCollection.TryGetValue(collection, out List<OfflineEntry>? list)) byCollection[collection] = list = [];
                list.Add(entry);
                if (!items.TryGetValue(entry.Item.Value, out OfflineItem known) || Rank(state) > Rank(known.State))
                    items[entry.Item.Value] = new OfflineItem(entry.Item, state, acquisition, assetId);
            }
        }

        var collections = new List<OfflineCollection>();
        int entryCount = 0;
        SqliteCommand rows = db.Bind(
            "SELECT collection_id, kind, title, subtitle, requested_quality, paused, intent_id, refresh_seq, applied_refresh_seq, " +
            "committed_revision, saved_utc_ms FROM collections WHERE binding_id=$binding ORDER BY saved_utc_ms, collection_id;", null)
            .WithValue("$binding", binding.Id);
        using (SqliteDataReader r = rows.ExecuteReader())
        {
            while (r.Read())
            {
                string id = r.GetString(0);
                IReadOnlyList<OfflineEntry> list = byCollection.TryGetValue(id, out List<OfflineEntry>? l) ? l : [];
                entryCount += list.Count;
                bool paused = r.GetInt64(5) != 0;
                long applied = r.GetInt64(8);
                collections.Add(Summarize(new OfflineCollection(new CollectionKey(id), r.GetString(1), r.GetString(2), r.GetString(3),
                    (OfflineQuality)r.GetInt64(4), paused, r.GetString(6), r.GetInt64(7), applied, r.GetString(9), r.GetInt64(10), list)));
            }
        }

        int queued = 0, acquiring = 0, ready = 0, unavailable = 0, retiring = 0, repair = 0;
        long storedBytes = 0, plannedBytes = 0;
        SqliteCommand census = db.Bind("SELECT state, COUNT(*), TOTAL(stored_bytes), TOTAL(MAX(length_hint, 0)) FROM assets " +
                                       "WHERE binding_id=$binding GROUP BY state;", null)
            .WithValue("$binding", binding.Id);
        using (SqliteDataReader r = census.ExecuteReader())
        {
            while (r.Read())
            {
                int n = (int)r.GetInt64(1);
                switch (StateOf(r.GetString(0)))
                {
                    case AssetState.Queued: queued = n; break;
                    case AssetState.Acquiring: acquiring = n; break;
                    case AssetState.Ready: ready = n; break;
                    case AssetState.Unavailable: unavailable = n; break;
                    case AssetState.Retiring: retiring = n; break;
                    case AssetState.Repair: repair = n; break;
                }
                storedBytes += (long)r.GetDouble(2);
                plannedBytes += (long)r.GetDouble(3);
            }
        }
        int leases = (int)Convert.ToInt64(db.Bind("SELECT COUNT(*) FROM leases WHERE binding_id=$binding;", null)
            .WithValue("$binding", binding.Id).ExecuteScalar(), CultureInfo.InvariantCulture);

        var counts = new OfflineCounts(collections.Count, entryCount, queued, acquiring, ready, unavailable, retiring, repair,
            storedBytes, plannedBytes, leases);
        return new OfflineInventory(version, schema, info, collections, counts, items);
    }

    /// <summary>Which of two states a row's mark shows when an item is in several collections.</summary>
    static int Rank(AssetState s) => s switch
    {
        AssetState.Ready => 6,
        AssetState.Acquiring => 5,
        AssetState.Queued => 4,
        AssetState.Repair => 3,
        AssetState.Unavailable => 2,
        AssetState.Retiring => 1,
        _ => 0,
    };

    static OfflineCollection Summarize(OfflineCollection c)
    {
        int ready = 0, pending = 0, refused = 0, moving = 0;
        long stored = 0, planned = 0;
        foreach (OfflineEntry e in c.Entries)
        {
            if (e.Outcome != ItemOutcome.Available || e.State == AssetState.Unavailable) { refused++; continue; }
            if (e.State == AssetState.Ready) { ready++; stored += e.StoredBytes; }
            else
            {
                pending++;
                if (e.State == AssetState.Acquiring) moving++;
            }
            if (e.LengthHint > 0) planned += e.LengthHint;
        }
        OfflineCollectionState state =
            c.Paused ? OfflineCollectionState.Paused
            : c.AppliedRefreshSeq == 0 ? OfflineCollectionState.Reading
            : pending == 0 ? (refused > 0 ? OfflineCollectionState.Partial : OfflineCollectionState.Downloaded)
            : ready == 0 && moving == 0 ? OfflineCollectionState.Waiting
            : OfflineCollectionState.Downloading;
        return c with { Ready = ready, Pending = pending, Refused = refused, StoredBytes = stored, PlannedBytes = planned, State = state };
    }

    static string Id(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);
}
