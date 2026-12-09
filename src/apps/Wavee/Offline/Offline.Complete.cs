// ── Offline/Offline.Complete.cs ──────────────────────────────────────────────────────────────────────────────────────
// Offline: OnCompleting (the guarded completion), RecoverAsync and ReconcileSoon (complete or retry), CleanupSoon (retire on
// remove; the cleanup that waits for leases and for the engine), RemoveOrphan, StopCompletion; OfflineCompleteStore
//
// Role: HOST (offline-app-behaviour-implementation.md section 14, M2 link 3; transfer plan section 2.2's guarded completion)
//
//   db thread        OnCompleting runs INSIDE the engine's completion transaction, after its own UPDATE of the transfer row
//                    (TransferOptions.OnCompleting, composed in App.cs): the asset turns Ready in the same transaction, or
//                    neither row changes. The inventory publish and the cleanup are posted behind it, so they run after it
//                    committed (or rolled back, when they find nothing new).
//   pool             recovery, the reconcile and the cleanup: provider calls (InspectLocal, RemoveLocalAsync) and engine verbs
//                    outside every transaction.
//
// COMPLETE OR RETRY (recovery, at bind and whenever the engine completed without the hook). For each Acquiring asset:
//   transfer row Done                          the bytes are committed: the asset turns Ready (if an entry still targets it)
//   no transfer row, the provider holds it     committed before the database said so: Ready
//   no transfer row, nothing held              back to Queued, and enqueued again (the engine is idempotent by ID)
//   transfer row Failed                        retried once per bind (Transfers.Retry)
//   transfer row Queued, Active, Committing    the engine's
// and every Queued asset goes to the engine.
//
// THE CLEANUP. A Retiring asset is removed only when no lease holds it and no transfer of it runs: a running or queued
// transfer is cancelled first and the asset waits for the next pass; a leased one waits for its release (M3 calls
// CleanupSoon at each last release), with a slow poll as the safety net. A lease counts from the moment M3 takes
// it in memory (IsLeased), before its row lands. Then the provider removes its object (idempotent, scoped to exactly
// that acquisition), the engine forgets its Done row (the quota), and the asset row goes. A late completion of a retired
// or deleted asset is accepted by the engine (its row is done) and its object is removed through the orphan queue.

using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Wavee;

internal static partial class Offline
{
    // ══ the guarded completion (TransferOptions.OnCompleting) ════════════════════════════════════════════════════════

    /// <summary>The engine's completion hook. Db thread, inside the completion transaction, after the engine's own UPDATE.
    /// An offline asset that is Acquiring (or Queued, or under Repair) and still targeted turns Ready, the entries drop the
    /// fallback it replaces, and what that left unreferenced retires. A duplicate for a Ready asset, or a completion of a
    /// retired or removed one, is accepted (the engine's row is done either way) and reconciled after the commit. Transfers
    /// of other providers (packs) pass through.</summary>
    internal static bool OnCompleting(SqliteConnection connection, SqliteTransaction tx, TransferRequest request, CommitResult result)
    {
        if (!request.ProviderId.StartsWith(TransferPrefix, StringComparison.Ordinal)) return true;
        if (OfflineDb.Current is not { } db) return true;
        var acquisition = new AcquisitionId(request.Id.Value);
        long now = NowUtcMs;
        bool ready = OfflineStore.CompleteAsset(connection, tx, acquisition, result.StoredBytes, now)
                     || OfflineCompleteStore.CompleteOther(db, tx, acquisition, result.StoredBytes, now);
        if (ready)
        {
            int retired = OfflineCompleteStore.DropFallbacks(db, tx, acquisition, now);
            Log.Info(Category, $"complete {acquisition} stored={result.StoredBytes}{(retired > 0 ? " retired=" + retired : "")}");
        }
        else
        {
            AssetState state = AssetStateOf(db, tx, acquisition);
            switch (state)
            {
                case AssetState.Ready:
                    break;                                                     // a late duplicate: harmless
                case AssetState.None:
                    s_orphans.Enqueue(acquisition);                            // no asset row: the object goes
                    break;
                default:
                    OfflineCompleteStore.RetireUnreferenced(db, tx, acquisition, now);   // Retiring stays; an unreferenced one retires
                    break;
            }
            Log.Info(Category, $"complete {acquisition}: not completed as Ready (was {state}); reconciled after the commit");
        }
        db.Post(s_afterCompletion);                                            // behind this transaction
        return true;
    }

    const string TransferPrefix = "offline:";

    /// <summary>Db thread, after a completion transaction: the inventory change signal, and the cleanup of anything it retired.</summary>
    static readonly Action<OfflineDb, object?> s_afterCompletion = static (_, _) =>
    {
        PublishSoon();
        CleanupSoon();
    };

    // ══ complete or retry ════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>After a bind: the adapter joins the engine and its Auth gate lifts, the reconcile settles every asset left
    /// mid-way, the cleanup runs, Queued assets go to the engine, the paused collections' groups are paused, unplanned
    /// entries are planned, and the owed refreshes run.</summary>
    static async Task RecoverAsync(ProviderBinding binding, IOfflineProvider provider)
    {
        try
        {
            AttachTransfers(provider);
            Transfers.AuthRestored(TransferProviderId(provider.Id));
            await ReconcileAsync(binding, provider, retryFailed: true).ConfigureAwait(false);
            CleanupSoon();
            if (Db is not { } db || !IsLive(binding)) return;
            List<(CollectionKey Key, bool Paused)> collections = await db.AskAsync(db => OfflineCompleteStore.Collections(db, binding)).ConfigureAwait(false);
            foreach ((CollectionKey key, bool paused) in collections)
            {
                if (paused) Transfers.PauseGroup(GroupOf(key), true);
                if (!IsLive(binding)) return;
                await PlanMissingAsync(binding, provider, key, WorkToken).ConfigureAwait(false);
            }
            await RefreshOwedAsync(binding).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or SqliteException)
        {
            Log.Info(Category, "recovery stopped: " + ex.Message);
        }
    }

    static int s_reconcileQueued;
    static Timer? s_reconcileTimer;

    /// <summary>Settle the assets the engine finished without the hook, soon (coalesced: 300 ms).</summary>
    internal static void ReconcileSoon()
    {
        if (Interlocked.Exchange(ref s_reconcileQueued, 1) == 1) return;
        Timer timer = LazyInitializer.EnsureInitialized(ref s_reconcileTimer, static () => new Timer(static _ =>
        {
            Volatile.Write(ref s_reconcileQueued, 0);
            if (Binding is { } b && Provider is { } p) _ = ReconcileAsync(b, p, retryFailed: false);
        }));
        timer.Change(300, Timeout.Infinite);
    }

    /// <summary>Complete or retry every Acquiring asset (the table in the file header), then enqueue the Queued ones.</summary>
    static async Task ReconcileAsync(ProviderBinding binding, IOfflineProvider provider, bool retryFailed)
    {
        if (!IsLive(binding) || Db is not { } db) return;
        try
        {
            List<OfflineCompleteStore.InFlight> rows = await db.AskAsync(db => OfflineCompleteStore.Acquiring(db, binding)).ConfigureAwait(false);
            var complete = new List<(AcquisitionId Id, long Stored)>();
            var requeue = new List<AcquisitionId>();
            foreach (OfflineCompleteStore.InFlight row in rows)
            {
                switch (row.TransferState)
                {
                    case TransferState.Done:
                        complete.Add((row.Acquisition, row.TransferStored));
                        break;
                    case null:
                        LocalAssetStatus held = provider.InspectLocal(binding, row.Acquisition);
                        if (held.Verdict is not (LocalVerdict.None or LocalVerdict.Missing or LocalVerdict.Corrupt)) complete.Add((row.Acquisition, held.StoredBytes));
                        else requeue.Add(row.Acquisition);
                        break;
                    case TransferState.Failed when retryFailed:
                        Transfers.Retry(row.Acquisition.AsTransfer);
                        break;
                }
            }
            if (complete.Count > 0 || requeue.Count > 0)
            {
                long now = NowUtcMs;
                int done = 0;
                await db.WriteAsync((db, tx) =>
                {
                    if (!IsLive(binding)) return false;
                    foreach ((AcquisitionId id, long stored) in complete)
                    {
                        if (!OfflineCompleteStore.CompleteOther(db, tx, id, stored, now, fromAcquiring: true)) continue;
                        OfflineCompleteStore.DropFallbacks(db, tx, id, now);
                        done++;
                    }
                    foreach (AcquisitionId id in requeue)
                        OfflineStore.SetAssetState(db, tx, id, AssetState.Acquiring, AssetState.Queued, "recovery: no transfer row and no object", now);
                    OfflineStore.RetireOrphans(db, tx, binding, now);
                    return true;
                }).ConfigureAwait(false);
                Log.Info(Category, $"reconcile: completed={done} requeued={requeue.Count}");
                CleanupSoon();
            }
            await EnqueueQueuedAsync(binding).ConfigureAwait(false);
            PublishSoon();
        }
        catch (Exception ex) when (ex is InvalidOperationException or SqliteException)
        {
            Log.Warn(Category, "reconcile: stopped", ex);
        }
    }

    // ══ the cleanup: retire on remove, wait for leases and for the engine ═══════════════════════════════════════════

    static int s_cleanupOwed, s_cleanupRunning;
    static Timer? s_cleanupTimer;
    static readonly ConcurrentQueue<AcquisitionId> s_orphans = new();

    /// <summary>Any thread: run the cleanup soon (coalesced). M3 calls it after it releases a lease.</summary>
    internal static void CleanupSoon()
    {
        Volatile.Write(ref s_cleanupOwed, 1);
        if (Interlocked.CompareExchange(ref s_cleanupRunning, 1, 0) != 0) return;
        _ = Task.Run(CleanupLoopAsync);
    }

    /// <summary>An object placed for an acquisition that has no live asset: remove it.</summary>
    internal static void RemoveOrphan(AcquisitionId acquisition)
    {
        s_orphans.Enqueue(acquisition);
        CleanupSoon();
    }

    /// <summary>Retiring assets waiting for a lease (or for the engine) as of the last pass: the snapshot's figure.</summary>
    internal static int CleanupWaiting => Volatile.Read(ref s_cleanupWaiting);
    static int s_cleanupWaiting;

    static async Task CleanupLoopAsync()
    {
        int retryMs = 0;
        try
        {
            while (Interlocked.Exchange(ref s_cleanupOwed, 0) == 1)
                retryMs = await CleanupOnceAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or SqliteException or IOException or UnauthorizedAccessException)
        {
            Log.Warn(Category, "cleanup: stopped; the next pass tries again", ex);
            retryMs = 2_000;
        }
        finally { Volatile.Write(ref s_cleanupRunning, 0); }
        if (Volatile.Read(ref s_cleanupOwed) == 1) CleanupSoon();              // owed while the loop was ending
        else if (retryMs > 0 && Running)
        {
            Timer timer = LazyInitializer.EnsureInitialized(ref s_cleanupTimer, static () => new Timer(static _ => CleanupSoon()));
            timer.Change(retryMs, Timeout.Infinite);
        }
    }

    /// <summary>One pass. Returns the delay before the next one (0: nothing waits).</summary>
    static async Task<int> CleanupOnceAsync()
    {
        if (Db is not { } db || Binding is not { } binding || Provider is not { } provider) return 0;
        CancellationToken ct = WorkToken;

        while (s_orphans.TryDequeue(out AcquisitionId orphan))
        {
            await provider.RemoveLocalAsync(orphan, ct).ConfigureAwait(false);
            Transfers.Forget(orphan.AsTransfer);
            Log.Info(Category, $"cleanup: orphan {orphan} removed");
        }

        List<OfflineCompleteStore.Retiree> retiring = await db.AskAsync(db => OfflineCompleteStore.Retiring(db, binding)).ConfigureAwait(false);
        int leased = 0, moving = 0;
        var removed = new List<(string AssetId, AcquisitionId Acquisition)>();
        foreach (OfflineCompleteStore.Retiree r in retiring)
        {
            if (r.Leases > 0 || IsLeased(r.Acquisition)) { leased++; continue; }   // a lease row, or one taken in memory before its row
            if (r.TransferState is TransferState.Queued or TransferState.Active or TransferState.Committing)
            {
                Transfers.Cancel(r.Acquisition.AsTransfer);                     // the engine deletes the row and its staged file
                moving++;
                continue;
            }
            if (!IsLive(binding)) return 0;
            await provider.RemoveLocalAsync(r.Acquisition, ct).ConfigureAwait(false);
            if (r.TransferState is not null) Transfers.Forget(r.Acquisition.AsTransfer);
            removed.Add((r.AssetId, r.Acquisition));
        }
        if (removed.Count > 0)
        {
            int deleted = 0;
            await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                foreach ((string asset, AcquisitionId acquisition) in removed)
                    if (OfflineCompleteStore.DeleteRetiredUnleased(db, tx, binding, asset, acquisition)) deleted++;
                return true;
            }).ConfigureAwait(false);
            Log.Info(Category, $"cleanup: removed={deleted} leased={leased} cancelling={moving}");
            PublishSoon();
        }
        else if (leased + moving > 0) Log.Info(Category, $"cleanup: waiting leased={leased} cancelling={moving}");
        Volatile.Write(ref s_cleanupWaiting, leased + moving);
        return moving > 0 ? 500 : leased > 0 ? 5_000 : 0;
    }

    /// <summary>Shutdown: the timers stop; what is owed runs at the next start (recovery repeats the cleanup).</summary>
    static void StopCompletion()
    {
        s_cleanupTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        s_reconcileTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        Volatile.Write(ref s_reconcileQueued, 0);
    }
}

/// <summary>The statements of completion, recovery and cleanup (Offline.Complete.cs). Db thread, inside the job they were
/// posted with (or the engine's completion transaction). The engine's `transfers` table is migration 1 of the same file.</summary>
internal static class OfflineCompleteStore
{
    /// <summary>The completion of an asset the owner statement (OfflineStore.CompleteAsset: Acquiring only) did not take: one
    /// Queued (re-queued by a reconcile while its run finished) or under Repair, still targeted. <paramref name="fromAcquiring"/>:
    /// Acquiring too (recovery's reconcile, outside the engine's transaction).</summary>
    public static bool CompleteOther(OfflineDb db, SqliteTransaction tx, AcquisitionId acquisition, long storedBytes, long nowUtcMs, bool fromAcquiring = false)
        => db.Bind("UPDATE assets SET state='Ready', stored_bytes=$stored, detail='', updated_utc_ms=$now WHERE acquisition_id=$acquisition " +
                   "AND (state IN ('Queued', 'Repair') OR ($acquiring=1 AND state='Acquiring')) AND EXISTS (SELECT 1 FROM entries e " +
                   "WHERE e.binding_id=assets.binding_id AND e.target_asset_id=assets.asset_id);", tx)
            .WithValue("$acquisition", acquisition.Value).WithValue("$stored", storedBytes).WithValue("$now", nowUtcMs)
            .WithValue("$acquiring", fromAcquiring ? 1L : 0L).ExecuteNonQuery() == 1;

    /// <summary>The new target is Ready: the entries it is the target of drop their fallback, and what that left with no
    /// reference retires. Returns the number retired.</summary>
    public static int DropFallbacks(OfflineDb db, SqliteTransaction tx, AcquisitionId acquisition, long nowUtcMs)
    {
        int dropped = db.Bind("UPDATE entries SET fallback_asset_id=NULL WHERE fallback_asset_id IS NOT NULL AND EXISTS (SELECT 1 FROM assets a " +
                              "WHERE a.acquisition_id=$acquisition AND a.binding_id=entries.binding_id AND a.asset_id=entries.target_asset_id);", tx)
            .WithValue("$acquisition", acquisition.Value).ExecuteNonQuery();
        return dropped == 0 ? 0 : RetireOrphansOf(db, tx, acquisition, nowUtcMs);
    }

    /// <summary>The asset of <paramref name="acquisition"/> retires if no entry references it.</summary>
    public static int RetireUnreferenced(OfflineDb db, SqliteTransaction tx, AcquisitionId acquisition, long nowUtcMs)
        => db.Bind("UPDATE assets SET state='Retiring', updated_utc_ms=$now WHERE acquisition_id=$acquisition AND state<>'Retiring' " +
                   "AND NOT EXISTS (SELECT 1 FROM entries e WHERE e.binding_id=assets.binding_id " +
                   "AND (e.target_asset_id=assets.asset_id OR e.fallback_asset_id=assets.asset_id));", tx)
            .WithValue("$acquisition", acquisition.Value).WithValue("$now", nowUtcMs).ExecuteNonQuery();

    /// <summary>RetireOrphans for the binding of <paramref name="acquisition"/> (the engine's transaction knows no binding).</summary>
    static int RetireOrphansOf(OfflineDb db, SqliteTransaction tx, AcquisitionId acquisition, long nowUtcMs)
        => db.Bind("UPDATE assets SET state='Retiring', updated_utc_ms=$now WHERE binding_id=(SELECT binding_id FROM assets " +
                   "WHERE acquisition_id=$acquisition) AND state<>'Retiring' AND NOT EXISTS (SELECT 1 FROM entries e " +
                   "WHERE e.binding_id=assets.binding_id AND (e.target_asset_id=assets.asset_id OR e.fallback_asset_id=assets.asset_id));", tx)
            .WithValue("$acquisition", acquisition.Value).WithValue("$now", nowUtcMs).ExecuteNonQuery();

    /// <summary>An Acquiring asset with its transfer row's state (null: no row) and stored bytes.</summary>
    internal readonly record struct InFlight(AcquisitionId Acquisition, byte? TransferState, long TransferStored);

    public static List<InFlight> Acquiring(OfflineDb db, ProviderBinding binding)
    {
        var list = new List<InFlight>();
        SqliteCommand cmd = db.Bind("SELECT a.acquisition_id, t.state, t.stored_bytes FROM assets a LEFT JOIN transfers t ON t.transfer_id=a.acquisition_id " +
                                    "WHERE a.binding_id=$binding AND a.state='Acquiring';", null)
            .WithValue("$binding", binding.Id);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new InFlight(new AcquisitionId(r.GetString(0)), r.IsDBNull(1) ? null : (byte)r.GetInt64(1), r.IsDBNull(2) ? 0 : r.GetInt64(2)));
        return list;
    }

    /// <summary>A Retiring asset with its leases and its transfer row's state (null: no row).</summary>
    internal readonly record struct Retiree(string AssetId, AcquisitionId Acquisition, int Leases, byte? TransferState);

    public static List<Retiree> Retiring(OfflineDb db, ProviderBinding binding)
    {
        var list = new List<Retiree>();
        SqliteCommand cmd = db.Bind("SELECT a.asset_id, a.acquisition_id, (SELECT COUNT(*) FROM leases l WHERE l.acquisition_id=a.acquisition_id), t.state " +
                                    "FROM assets a LEFT JOIN transfers t ON t.transfer_id=a.acquisition_id " +
                                    "WHERE a.binding_id=$binding AND a.state='Retiring';", null)
            .WithValue("$binding", binding.Id);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new Retiree(r.GetString(0), new AcquisitionId(r.GetString(1)), (int)r.GetInt64(2), r.IsDBNull(3) ? null : (byte)r.GetInt64(3)));
        return list;
    }

    /// <summary>The asset row goes once its object is removed: still Retiring, unreferenced, and (checked again in this
    /// transaction) with no lease.</summary>
    public static bool DeleteRetiredUnleased(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, string assetId, AcquisitionId acquisition)
    {
        object? leases = db.Bind("SELECT COUNT(*) FROM leases WHERE binding_id=$binding AND asset_id=$asset;", tx)
            .WithValue("$binding", binding.Id).WithValue("$asset", assetId).ExecuteScalar();
        if (leases is long n && n > 0) return false;
        return !Offline.IsLeased(acquisition) && OfflineStore.DeleteRetired(db, tx, binding, assetId);
    }

    /// <summary>The binding's collections and whether each is paused.</summary>
    public static List<(CollectionKey Key, bool Paused)> Collections(OfflineDb db, ProviderBinding binding)
    {
        var list = new List<(CollectionKey, bool)>();
        SqliteCommand cmd = db.Bind("SELECT collection_id, paused FROM collections WHERE binding_id=$binding ORDER BY saved_utc_ms;", null)
            .WithValue("$binding", binding.Id);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read()) list.Add((new CollectionKey(r.GetString(0)), r.GetInt64(1) != 0));
        return list;
    }
}
