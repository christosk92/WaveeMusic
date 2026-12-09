// ── Offline/OfflineTransferSource.cs ─────────────────────────────────────────────────────────────────────────────────
// OfflineTransferSource: one offline provider as the transfer engine's ITransferProvider; Offline.AttachTransfers,
// Offline.RootIdOf
//
// Role: ADAPTER (offline-transfer-engine-implementation.md section 2.2; offline-app-behaviour-implementation.md section 14,
// M2 link 2)
//
//   engine threads   PlanTransferAsync, CommitAsync, IsCommittedAsync and RunManagedAsync run on the engine's workers. Each
//                    rebuilds the AcquisitionRequest from TransferRequest.Payload under the LIVE binding (the epoch never
//                    travels in the payload: the adapter attaches the live one) and forwards to the provider.
//
// THE RACES WITH REMOVE. A plan for an asset that is no longer wanted (retired, or gone) ends the transfer for good
// (CommitRejected). A commit checks again before the provider takes the file, and once more after: an object that was
// placed after its asset retired is removed at once (the cleanup's orphan queue), and the transfer ends Rejected, so no
// file outlives the intent that asked for it. With no live binding the transfer waits at the engine's Auth gate, which the
// next bind lifts (Transfers.AuthRestored).

using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Wavee;

/// <summary>The transfer engine's view of one offline provider (transfer plan section 2.2).</summary>
internal sealed class OfflineTransferSource(IOfflineProvider provider) : ITransferProvider
{
    const string Category = "offline";

    public IOfflineProvider Provider { get; } = provider;

    public string Id { get; } = Offline.TransferProviderId(provider.Id);

    /// <summary>Read once: the engine asks for the facts on every scheduler pass.</summary>
    public TransferProviderFacts Facts { get; } = provider.TransferFacts;

    public async ValueTask<TransferPlan> PlanTransferAsync(TransferRequest request, CancellationToken ct)
    {
        AcquisitionRequest acquisition = Rebuild(request);
        AssetState state = await Offline.AssetStateOfAsync(acquisition.Id).ConfigureAwait(false);
        if (state is not (AssetState.Acquiring or AssetState.Queued or AssetState.Repair))
            throw new TransferFaultException(TransferFault.CommitRejected, "offline: the asset is no longer wanted (" + state + ")");
        return await Provider.PlanTransferAsync(acquisition, ct).ConfigureAwait(false);
    }

    public async ValueTask<CommitResult> CommitAsync(TransferRequest request, StagedFile staged, CancellationToken ct)
    {
        AcquisitionRequest acquisition;
        try { acquisition = Rebuild(request); }
        catch (TransferFaultException ex) { return new CommitResult(CommitOutcome.Rejected, Detail: ex.Message); }

        AssetState before = await Offline.AssetStateOfAsync(acquisition.Id).ConfigureAwait(false);
        if (before is not (AssetState.Acquiring or AssetState.Queued or AssetState.Repair or AssetState.Ready))
            return new CommitResult(CommitOutcome.Rejected, Detail: "offline: the asset retired before its commit");

        CommitResult result = await Provider.CommitAsync(acquisition, staged, ct).ConfigureAwait(false);
        if (result.Outcome != CommitOutcome.Committed) return result;

        // The file is the provider's now. If its asset retired meanwhile, take it away again.
        AssetState after = await Offline.AssetStateOfAsync(acquisition.Id).ConfigureAwait(false);
        if (after is AssetState.Retiring or AssetState.None)
        {
            Offline.RemoveOrphan(acquisition.Id);
            return new CommitResult(CommitOutcome.Rejected, Detail: "offline: the asset retired during its commit; the object is removed");
        }
        Offline.CommittedOutsideHook();
        return result;
    }

    public ValueTask<bool> IsCommittedAsync(TransferRequest request, CancellationToken ct)
    {
        if (Offline.Binding is not { } binding || !AcquisitionRequest.TryFromPayload(request.Payload, binding, out AcquisitionRequest acquisition))
            return ValueTask.FromResult(false);
        LocalVerdict verdict = Provider.InspectLocal(binding, acquisition.Id).Verdict;
        return ValueTask.FromResult(verdict is not (LocalVerdict.None or LocalVerdict.Missing or LocalVerdict.Corrupt));
    }

    public async ValueTask<CommitResult> RunManagedAsync(TransferRequest request, ITransferTicket ticket, CancellationToken ct)
    {
        AcquisitionRequest acquisition = Rebuild(request);
        AssetState state = await Offline.AssetStateOfAsync(acquisition.Id).ConfigureAwait(false);
        if (state is not (AssetState.Acquiring or AssetState.Queued or AssetState.Repair))
            return new CommitResult(CommitOutcome.Rejected, Detail: "offline: the asset is no longer wanted (" + state + ")");
        return await Provider.AcquireManagedAsync(acquisition, ticket, ct).ConfigureAwait(false);
    }

    /// <summary>The request a payload carries, under the live binding of this provider. No live binding: the Auth gate
    /// (the next bind lifts it). Another binding's payload: refused for good.</summary>
    AcquisitionRequest Rebuild(TransferRequest request)
    {
        if (Offline.Binding is not { } binding || binding.ProviderId != Provider.Id || !Offline.IsLive(binding))
            throw new TransferFaultException(TransferFault.Auth, "offline: no live binding for " + Provider.Id);
        if (!AcquisitionRequest.TryFromPayload(request.Payload, binding, out AcquisitionRequest acquisition))
            throw new TransferFaultException(TransferFault.CommitRejected, "offline: the payload belongs to another binding, or is not one");
        if (acquisition.Id.Value != request.Id.Value)
            throw new TransferFaultException(TransferFault.CommitRejected, "offline: the payload names another acquisition");
        return acquisition;
    }
}

internal static partial class Offline
{
    static readonly ConcurrentDictionary<string, string> s_rootIds = new(StringComparer.Ordinal);

    /// <summary>The storage root a provider's files land under: the fixture's own root (so its commit renames within one
    /// volume), else the media root of Settings › Storage.</summary>
    internal static string RootIdOf(string providerId)
        => s_rootIds.TryGetValue(providerId, out string? id) ? id : Settings.DownloadsRootId;

    /// <summary>Register the provider's adapter (and the fixture's root) with the engine. Idempotent; called at Register,
    /// at bind and before each enqueue, so an engine that started (or restarted) after them knows them too.</summary>
    internal static void AttachTransfers(IOfflineProvider? provider)
    {
        if (provider is null) return;
        // Once per engine (each Use makes new options): a second Register would drop the engine's clients mid-run.
        object engine = (object?)Transfers.Options ?? s_noEngine;
        if (s_attached.TryGetValue(provider.Id, out (object Engine, IOfflineProvider Provider) held)
            && ReferenceEquals(held.Engine, engine) && ReferenceEquals(held.Provider, provider)) return;
        s_attached[provider.Id] = (engine, provider);
        if (provider is Fixture fixture)
        {
            s_rootIds[provider.Id] = fixture.Root.Id;
            Transfers.AddRoot(fixture.Root);
        }
        Transfers.Register(new OfflineTransferSource(provider));
    }

    static readonly object s_noEngine = new();
    static readonly ConcurrentDictionary<string, (object Engine, IOfflineProvider Provider)> s_attached = new(StringComparer.Ordinal);

    /// <summary>Any thread: an asset's state by its acquisition (None: no such row, or offline.db is not open).</summary>
    internal static async Task<AssetState> AssetStateOfAsync(AcquisitionId acquisition)
    {
        if (Db is not { } db) return AssetState.None;
        try { return await db.AskAsync(db => AssetStateOf(db, null, acquisition)).ConfigureAwait(false); }
        catch (InvalidOperationException) { return AssetState.None; }
    }

    /// <summary>Db thread.</summary>
    internal static AssetState AssetStateOf(OfflineDb db, SqliteTransaction? tx, AcquisitionId acquisition)
    {
        if (db.Connection is null) return AssetState.None;
        object? state = db.Bind("SELECT state FROM assets WHERE acquisition_id=$acquisition;", tx)
            .WithValue("$acquisition", acquisition.Value).ExecuteScalar();
        return state is string s ? OfflineStore.StateOf(s) : AssetState.None;
    }

    /// <summary>The adapter's commit succeeded. With the guarded completion installed (TransferOptions.OnCompleting) the
    /// engine's completion makes the asset Ready in its own transaction; an engine started without it (the inspector's
    /// `downloads do=start` before it passes the hook) completes its row only, and recovery's reconcile settles the asset.</summary>
    internal static void CommittedOutsideHook()
    {
        if (Transfers.Options?.OnCompleting is null) ReconcileSoon();
    }
}
