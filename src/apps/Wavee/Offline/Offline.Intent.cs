// ── Offline/Offline.Intent.cs ────────────────────────────────────────────────────────────────────────────────────────
// Offline: Refresh, WhenRefreshed (the membership refresh with its guarded replace), PlanMissingAsync (the renditions that
// are missing, and the quality change with a fallback), EnqueueQueuedAsync (planned assets to the transfer engine),
// Removed, PausedChanged, Retried; OfflineIntentStore (the statements of this file)
//
// Role: HOST (offline-app-behaviour-implementation.md section 14, M2 link 1 and 2; the owner design's sync and planning)
//
//   pool             the refresh and the planning: provider calls (ReadCollectionAsync, PlanAsync) run here, outside every
//                    transaction, one collection at a time (s_refreshGate).
//   db thread        every read and write below, each write one transaction under the live epoch (checked before it,
//                    inside it, and after it).
//
// THE CHAIN. Save commits the intent (Offline.Host.cs), then Refresh reads the complete snapshot and replaces the
// membership only when the epoch, the intent and the refresh sequence captured before the read still hold. Planning then
// asks the provider for each entry without a rendition at the collection's quality, attaches each entry to the live asset
// of its rendition key (a shared one when another collection already planned it) or to a new asset whose acquisition ID is
// persisted (Queued) before any external work, and retires what lost its last reference, in one transaction guarded by
// the intent and the quality. Queued assets of collections that are not paused turn Acquiring in a transaction of their
// own, and only then go to the engine (Transfers.Enqueue, idempotent by ID): an Acquiring asset with no transfer row is
// what recovery enqueues again (Offline.Complete.cs).
//
// THE QUALITY CHANGE. A Save at another quality raises the refresh sequence; the refresh keeps every entry's links; the
// plan finds the targets whose quality is not the one the provider offers for the request, and points those entries at
// the new rendition while the old Ready asset stays their fallback (the inventory shows the fallback as Ready, so the
// entry keeps playing). The completion of the new asset drops the fallback in its own transaction (Offline.Complete.cs).

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Wavee;

internal static partial class Offline
{
    // ══ the membership refresh (the guarded replace) ═════════════════════════════════════════════════════════════════

    static readonly SemaphoreSlim s_refreshGate = new(1, 1);
    static readonly ConcurrentDictionary<string, Task<bool>> s_refreshes = new(StringComparer.Ordinal);

    /// <summary>Start (or join the queue for) a refresh of <paramref name="collection"/>'s membership, then plan what it
    /// is missing. Refreshes run one at a time; the guard makes a late one harmless.</summary>
    internal static Task<bool> Refresh(CollectionKey collection)
    {
        ProviderBinding? binding = Binding;
        if (binding is null) return Task.FromResult(false);
        Task<bool> task = RefreshAsync(binding, collection, WorkToken);
        s_refreshes[collection.Value] = task;
        return task;
    }

    /// <summary>The newest refresh started for <paramref name="collection"/> (completed true when none is known). It
    /// completes after the plan of the refreshed membership has committed and its transfers were handed to the engine.</summary>
    internal static Task<bool> WhenRefreshed(CollectionKey collection)
        => s_refreshes.TryGetValue(collection.Value, out Task<bool>? task) ? task : Task.FromResult(true);

    /// <summary>Capture the epoch, the intent and the refresh sequence; read the complete snapshot outside the writer; replace
    /// the membership in one transaction only if all three still match. A failed or partial read leaves the last complete
    /// snapshot in place. A newer save that moved the sequence meanwhile is read again (twice at most). Then plan.</summary>
    static async Task<bool> RefreshAsync(ProviderBinding binding, CollectionKey collection, CancellationToken ct)
    {
        try { await s_refreshGate.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (!IsLive(binding) || Db is not { } db || Provider is not { } provider) return false;
                OfflineStore.RefreshGuard? guard = await db.AskAsync(db => OfflineStore.ReadGuard(db, binding, collection)).ConfigureAwait(false);
                if (guard is not { } g) return false;                         // removed meanwhile
                if (g.AppliedRefreshSeq >= g.RefreshSeq && attempt > 0) return true;

                CollectionSnapshot snapshot;
                long started = Stopwatch.GetTimestamp();
                try { snapshot = await provider.ReadCollectionAsync(binding, collection, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
                catch (Exception ex)
                {
                    Log.Warn(Category, $"refresh {collection}: the read failed; the last complete snapshot stays", ex);
                    return false;
                }
                if (!snapshot.Complete)
                {
                    Log.Info(Category, $"refresh {collection}: a partial snapshot ({snapshot.Entries.Count}); the last complete one stays");
                    return false;
                }
                foreach (SnapshotEntry e in snapshot.Entries)
                {
                    if (AcquisitionRequest.IsCarriable(e.Item.Value)) continue;
                    Log.Warn(Category, $"refresh {collection}: an item key the payload cannot carry; refused");
                    return false;
                }

                long now = NowUtcMs;
                bool replaced = await db.WriteAsync((db, tx) => IsLive(binding)
                    && OfflineStore.ReplaceMembership(db, tx, binding, collection, g, snapshot, now)).ConfigureAwait(false);
                if (replaced && IsLive(binding))
                {
                    Log.Info(Category, $"refresh {collection} rev={snapshot.Revision} entries={snapshot.Entries.Count} " +
                                       $"ms={(long)Stopwatch.GetElapsedTime(started).TotalMilliseconds}");
                    PublishSoon();
                    CleanupSoon();                                             // what the replace retired
                    await PlanMissingAsync(binding, provider, collection, ct).ConfigureAwait(false);
                    return true;
                }
                if (!IsLive(binding)) return false;
                // the guard failed: a newer save or a retry moved the sequence; read again under the new one
            }
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or SqliteException)
        {
            Log.Info(Category, $"refresh {collection} stopped: {ex.Message}");
            return false;
        }
        finally { s_refreshGate.Release(); }
    }

    /// <summary>After a bind's recovery: refresh every collection whose refresh was owed when the last process ended.</summary>
    static async Task RefreshOwedAsync(ProviderBinding binding)
    {
        try
        {
            if (Db is not { } db) return;
            List<CollectionKey> owed = await db.AskAsync(db => OfflineStore.OwedRefreshes(db, binding)).ConfigureAwait(false);
            foreach (CollectionKey key in owed)
            {
                if (!IsLive(binding)) return;
                await Refresh(key).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException)
        {
            Log.Info(Category, "owed refreshes stopped: " + ex.Message);
        }
    }

    // ══ planning: the renditions that are missing ════════════════════════════════════════════════════════════════════

    /// <summary>The quality the provider will answer for <paramref name="requested"/>: the offered one nearest to it (the
    /// lower on a tie). A provider that offers none answers the request as is.</summary>
    static OfflineQuality NearestOffered(OfflineQuality requested, OfflineCapabilities caps)
    {
        if (caps.Qualities.Count == 0) return requested;
        OfflineQuality best = caps.Qualities[0];
        foreach (OfflineQuality q in caps.Qualities)
        {
            int d = Math.Abs((int)q - (int)requested), bd = Math.Abs((int)best - (int)requested);
            if (d < bd || (d == bd && q < best)) best = q;
        }
        return best;
    }

    /// <summary>Plan the collection's entries that have no asset at its quality, commit the plans in one guarded
    /// transaction, then hand the Queued assets to the engine. Pool; provider calls outside every transaction.</summary>
    internal static async Task PlanMissingAsync(ProviderBinding binding, IOfflineProvider provider, CollectionKey collection, CancellationToken ct)
    {
        if (!IsLive(binding) || Db is not { } db) return;
        OfflineIntentStore.PlanWork? work = await db.AskAsync(db => OfflineIntentStore.ReadPlanWork(db, binding, collection)).ConfigureAwait(false);
        if (work is null) return;                                             // removed meanwhile

        OfflineQuality expected = NearestOffered(work.Quality, provider.Capabilities(binding));
        var asked = new HashSet<string>(StringComparer.Ordinal);
        var plans = new List<RenditionPlan>();
        var failures = new List<(ItemKey Item, string Detail)>();
        foreach (OfflineIntentStore.PlanRow row in work.Rows)
        {
            if (row.Outcome != ItemOutcome.Available) continue;
            bool missing = row.TargetAssetId is null || row.TargetQuality != expected || row.TargetState == AssetState.Unavailable;
            if (!missing || !asked.Add(row.Item.Value)) continue;
            try
            {
                RenditionPlan plan = await provider.PlanAsync(binding, collection, row.Item, work.Quality, ct).ConfigureAwait(false);
                plans.Add(plan with { Item = row.Item });
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Log.Warn(Category, $"plan {collection} {row.Item}: the provider failed; the entry waits for a retry", ex);
                failures.Add((row.Item, "plan failed: " + ex.Message));
            }
        }

        if ((plans.Count > 0 || failures.Count > 0) && IsLive(binding))
        {
            long now = NowUtcMs;
            int retired = 0;
            bool committed = await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                retired = OfflineIntentStore.ApplyPlans(db, tx, binding, collection, work.IntentId, work.Quality, plans, failures, now);
                return retired >= 0;
            }).ConfigureAwait(false);
            if (!IsLive(binding)) return;
            if (committed)
            {
                Log.Info(Category, $"plan {collection} quality={work.Quality} planned={plans.Count} failed={failures.Count} retired={retired}");
                if (retired > 0) CleanupSoon();
            }
            else Log.Info(Category, $"plan {collection}: the guard failed (a newer save, a removal or another binding); the next refresh plans again");
        }
        await EnqueueQueuedAsync(binding).ConfigureAwait(false);
        PublishSoon();
    }

    // ══ to the engine ════════════════════════════════════════════════════════════════════════════════════════════════

    static readonly SemaphoreSlim s_enqueueGate = new(1, 1);

    /// <summary>Every Queued asset of the binding that an unpaused collection references turns Acquiring (one transaction),
    /// then goes to the engine under that collection's group. A paused collection's assets stay Queued until it resumes.</summary>
    internal static async Task EnqueueQueuedAsync(ProviderBinding binding)
    {
        if (!IsLive(binding) || Db is not { } db) return;
        await s_enqueueGate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<OfflineIntentStore.Pending> pending = await db.AskAsync(db => OfflineIntentStore.ReadQueued(db, binding)).ConfigureAwait(false);
            if (pending.Count == 0 || !IsLive(binding)) return;
            long now = NowUtcMs;
            bool committed = await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                foreach (OfflineIntentStore.Pending p in pending)
                    OfflineStore.SetAssetState(db, tx, p.Acquisition, AssetState.Queued, AssetState.Acquiring, "", now);
                return true;
            }).ConfigureAwait(false);
            if (!committed || !IsLive(binding)) return;
            AttachTransfers(Provider);                                          // an engine started after the bind knows the adapter too
            var requests = new List<TransferRequest>(pending.Count);
            foreach (OfflineIntentStore.Pending p in pending) requests.Add(RequestOf(binding, p));
            Transfers.Enqueue(requests);
            Log.Info(Category, $"enqueue {requests.Count} transfer(s)");
            PublishSoon();
        }
        catch (Exception ex) when (ex is InvalidOperationException or SqliteException)
        {
            Log.Warn(Category, "enqueue: stopped", ex);
        }
        finally { s_enqueueGate.Release(); }
    }

    /// <summary>The transfer group of a collection: the unit a person pauses.</summary>
    internal static string GroupOf(CollectionKey collection) => "offline:" + collection.Value;

    /// <summary>The engine's request for one asset: its acquisition ID, the adapter's provider id, the collection's group,
    /// the provider's root, and the payload the adapter rebuilds the <see cref="AcquisitionRequest"/> from.</summary>
    internal static TransferRequest RequestOf(ProviderBinding binding, OfflineIntentStore.Pending p)
    {
        var plan = new RenditionPlan(p.Item, p.RenditionKey, p.Quality, p.Format, p.LengthHint);
        var request = new AcquisitionRequest(binding, p.Acquisition, plan, Math.Max(0, p.LengthHint));
        return new TransferRequest
        {
            Id = p.Acquisition.AsTransfer,
            ProviderId = TransferProviderId(binding.ProviderId),
            GroupId = GroupOf(p.Collection),
            GroupLabel = p.CollectionTitle.Length > 0 ? p.CollectionTitle : p.Collection.Value,
            RootId = RootIdOf(binding.ProviderId),
            Label = p.Title.Length > 0 ? p.Title : p.Item.Value,
            LengthHint = p.LengthHint,
            Class = TransferClass.User,
            Payload = request.ToPayload(),
        };
    }

    // ══ the commands' after-steps (Offline.Host.cs calls them once the intent has committed) ═════════════════════════

    /// <summary>Remove: the retired assets' transfers stop and their files go once no lease holds them.</summary>
    static void Removed(ProviderBinding binding, CollectionKey collection, int retired)
    {
        _ = binding;
        if (retired > 0) CleanupSoon();
        Log.Info(Category, $"removed {collection}: {retired} asset(s) retiring");
    }

    /// <summary>Pause or resume the collection's transfer group; a resume hands its Queued assets to the engine.</summary>
    static void PausedChanged(ProviderBinding binding, CollectionKey collection, bool paused)
    {
        Transfers.PauseGroup(GroupOf(collection), paused);
        if (!paused) _ = EnqueueQueuedAsync(binding);
    }

    /// <summary>Retry: the collection's failed transfers are due again, and recovery re-enqueues what has no row.</summary>
    static void Retried(ProviderBinding binding, CollectionKey collection)
    {
        Transfers.RetryGroup(GroupOf(collection));
        ReconcileSoon();
        _ = binding;
    }
}

/// <summary>The statements of the intent and planning steps (Offline.Intent.cs). Db thread, inside the job they were posted
/// with. The schema is migration 2 (Offline.Db.cs).</summary>
internal static class OfflineIntentStore
{
    /// <summary>One entry as planning sees it: its item, its outcome, and its target asset (null: none).</summary>
    internal readonly record struct PlanRow(ItemKey Item, ItemOutcome Outcome, string? TargetAssetId, OfflineQuality TargetQuality, AssetState TargetState);

    internal sealed record PlanWork(string IntentId, OfflineQuality Quality, bool Paused, IReadOnlyList<PlanRow> Rows);

    /// <summary>A Queued asset ready to hand to the engine, with the collection (unpaused) that groups it.</summary>
    internal readonly record struct Pending(
        AcquisitionId Acquisition, ItemKey Item, string RenditionKey, OfflineQuality Quality, string Format, long LengthHint,
        CollectionKey Collection, string CollectionTitle, string Title);

    public static PlanWork? ReadPlanWork(OfflineDb db, ProviderBinding binding, CollectionKey key)
    {
        SqliteCommand head = db.Bind("SELECT intent_id, requested_quality, paused FROM collections WHERE binding_id=$binding AND collection_id=$collection;", null)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value);
        string intent;
        OfflineQuality quality;
        bool paused;
        using (SqliteDataReader r = head.ExecuteReader())
        {
            if (!r.Read()) return null;
            intent = r.GetString(0);
            quality = (OfflineQuality)r.GetInt64(1);
            paused = r.GetInt64(2) != 0;
        }
        var rows = new List<PlanRow>();
        SqliteCommand entries = db.Bind(
            "SELECT e.item_id, e.outcome, t.asset_id, t.quality, t.state FROM entries e " +
            "LEFT JOIN assets t ON t.binding_id=e.binding_id AND t.asset_id=e.target_asset_id " +
            "WHERE e.binding_id=$binding AND e.collection_id=$collection ORDER BY e.ordinal;", null)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value);
        using (SqliteDataReader r = entries.ExecuteReader())
        {
            while (r.Read())
            {
                rows.Add(new PlanRow(new ItemKey(r.GetString(0)), (ItemOutcome)r.GetInt64(1), r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? OfflineQuality.Low : (OfflineQuality)r.GetInt64(3), r.IsDBNull(4) ? AssetState.None : OfflineStore.StateOf(r.GetString(4))));
            }
        }
        return new PlanWork(intent, quality, paused, rows);
    }

    /// <summary>The plan's one transaction: only while the collection still holds <paramref name="intentId"/> at
    /// <paramref name="quality"/>. Each refused plan marks its entries; each accepted one attaches its entries to the live
    /// asset of its rendition key or to a new Queued asset (its acquisition ID persisted now), keeping a Ready asset the
    /// entries had as their fallback. Then what lost its last reference retires. Returns the number retired, or -1 when
    /// the guard failed (nothing changed).</summary>
    public static int ApplyPlans(OfflineDb db, SqliteTransaction tx, ProviderBinding binding, CollectionKey key, string intentId, OfflineQuality quality,
        IReadOnlyList<RenditionPlan> plans, IReadOnlyList<(ItemKey Item, string Detail)> failures, long nowUtcMs)
    {
        SqliteCommand check = db.Bind("SELECT 1 FROM collections WHERE binding_id=$binding AND collection_id=$collection " +
                                      "AND intent_id=$intent AND requested_quality=$quality;", tx)
            .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$intent", intentId).WithValue("$quality", (long)quality);
        if (check.ExecuteScalar() is null) return -1;

        foreach ((ItemKey item, string detail) in failures)
            OfflineStore.SetEntryFailure(db, tx, binding, key, item, ItemOutcome.Available, detail);

        foreach (RenditionPlan plan in plans)
        {
            if (plan.Refused)
            {
                OfflineStore.SetEntryFailure(db, tx, binding, key, plan.Item, plan.Outcome, plan.Detail);
                continue;
            }
            if (!AcquisitionRequest.IsCarriable(plan.RenditionKey) || plan.Format.AsSpan().IndexOfAny('\t', '\n', '\r') >= 0)
            {
                OfflineStore.SetEntryFailure(db, tx, binding, key, plan.Item, ItemOutcome.Unavailable, "the provider's rendition cannot be carried");
                continue;
            }

            string assetId;
            AssetState state;
            if (OfflineStore.FindLiveAsset(db, tx, binding, plan.RenditionKey) is { } live)
            {
                assetId = live.AssetId;
                state = live.State;
            }
            else
            {
                assetId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
                state = AssetState.Queued;
                OfflineStore.InsertAsset(db, tx, binding, assetId, AcquisitionId.New(), plan, AssetState.Queued, nowUtcMs);
            }

            // The fallback: what the entries play now, while the new target is not Ready.
            string? fallback = null;
            if (state != AssetState.Ready)
            {
                SqliteCommand held = db.Bind(
                    "SELECT t.asset_id, t.state, f.asset_id, f.state FROM entries e " +
                    "LEFT JOIN assets t ON t.binding_id=e.binding_id AND t.asset_id=e.target_asset_id " +
                    "LEFT JOIN assets f ON f.binding_id=e.binding_id AND f.asset_id=e.fallback_asset_id " +
                    "WHERE e.binding_id=$binding AND e.collection_id=$collection AND e.item_id=$item LIMIT 1;", tx)
                    .WithValue("$binding", binding.Id).WithValue("$collection", key.Value).WithValue("$item", plan.Item.Value);
                using SqliteDataReader r = held.ExecuteReader();
                if (r.Read())
                {
                    if (!r.IsDBNull(0) && r.GetString(0) != assetId && OfflineStore.StateOf(r.GetString(1)) == AssetState.Ready) fallback = r.GetString(0);
                    else if (!r.IsDBNull(2) && r.GetString(2) != assetId && OfflineStore.StateOf(r.GetString(3)) == AssetState.Ready) fallback = r.GetString(2);
                }
            }
            OfflineStore.AttachTarget(db, tx, binding, key, plan.Item, assetId, fallback);
        }
        return OfflineStore.RetireOrphans(db, tx, binding, nowUtcMs);
    }

    /// <summary>Every Queued asset of the binding with the first unpaused collection that references it (as a target).</summary>
    public static List<Pending> ReadQueued(OfflineDb db, ProviderBinding binding)
    {
        var list = new List<Pending>();
        SqliteCommand cmd = db.Bind(
            "SELECT a.acquisition_id, a.item_id, a.rendition_key, a.quality, a.format, a.length_hint, c.collection_id, c.title, " +
            "(SELECT e2.title FROM entries e2 WHERE e2.binding_id=a.binding_id AND e2.target_asset_id=a.asset_id LIMIT 1) " +
            "FROM assets a JOIN collections c ON c.binding_id=a.binding_id AND c.paused=0 AND c.collection_id=(" +
            "SELECT e.collection_id FROM entries e JOIN collections ec ON ec.binding_id=e.binding_id AND ec.collection_id=e.collection_id " +
            "AND ec.paused=0 WHERE e.binding_id=a.binding_id AND e.target_asset_id=a.asset_id ORDER BY ec.saved_utc_ms, e.ordinal LIMIT 1) " +
            "WHERE a.binding_id=$binding AND a.state='Queued' ORDER BY c.saved_utc_ms, a.created_utc_ms;", null)
            .WithValue("$binding", binding.Id);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Pending(new AcquisitionId(r.GetString(0)), new ItemKey(r.GetString(1)), r.GetString(2), (OfflineQuality)r.GetInt64(3),
                r.GetString(4), r.GetInt64(5), new CollectionKey(r.GetString(6)), r.GetString(7), r.IsDBNull(8) ? "" : r.GetString(8)));
        }
        return list;
    }

    /// <summary>One asset as a Pending row (recovery's re-enqueue), with the first collection that references it.</summary>
    public static Pending? ReadPending(OfflineDb db, ProviderBinding binding, AcquisitionId acquisition)
    {
        SqliteCommand cmd = db.Bind(
            "SELECT a.acquisition_id, a.item_id, a.rendition_key, a.quality, a.format, a.length_hint, e.collection_id, c.title, e.title " +
            "FROM assets a JOIN entries e ON e.binding_id=a.binding_id AND e.target_asset_id=a.asset_id " +
            "JOIN collections c ON c.binding_id=e.binding_id AND c.collection_id=e.collection_id " +
            "WHERE a.binding_id=$binding AND a.acquisition_id=$acquisition ORDER BY c.saved_utc_ms, e.ordinal LIMIT 1;", null)
            .WithValue("$binding", binding.Id).WithValue("$acquisition", acquisition.Value);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read()
            ? new Pending(new AcquisitionId(r.GetString(0)), new ItemKey(r.GetString(1)), r.GetString(2), (OfflineQuality)r.GetInt64(3),
                r.GetString(4), r.GetInt64(5), new CollectionKey(r.GetString(6)), r.GetString(7), r.GetString(8))
            : null;
    }
}
