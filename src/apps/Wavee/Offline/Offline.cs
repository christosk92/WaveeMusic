// ── Offline/Offline.cs ───────────────────────────────────────────────────────────────────────────────────────────────
// CollectionKey, ItemKey, AcquisitionId, OfflineQuality, ProviderProfile, ProviderBinding, BindingState, LocalBindingStatus,
// BindingStatus, OfflineCapabilities, ItemOutcome, SnapshotEntry, CollectionSnapshot, RenditionPlan, AcquisitionRequest,
// LocalAssetStatus, LocalOpenResult, IOfflineProvider, IOfflineDownloads, AssetState, OfflineCollectionState,
// OfflineInventory, OfflineBindingInfo, OfflineCollection, OfflineEntry, OfflineItem, OfflineCounts
//
// Role: CONTRACTS (offline-app-behaviour-implementation.md section 14, M1; the owner design's IOfflineDownloads and
// IOfflineProvider, wavee-offline-backend-design.html, with the transfer plan's change in section 2.2)
//
// The host submits collection commands (IOfflineDownloads) and reads an immutable inventory. A provider owns its
// catalogue's identifiers, the rendition it plans, where its bytes come from (PlanTransferAsync), what it does with the
// verified file (CommitAsync), and the local verdict: Wavee never decides on its own that a stored object may be opened
// (InspectLocal, OpenLocal). Nothing here names a service, a licence or a key.

using System.Globalization;
using FluentGpu.Media;

namespace Wavee;

// ══ identity ═════════════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>A provider-issued collection identifier (a playlist, an album, a show, a single episode). Persisted as is.</summary>
internal readonly record struct CollectionKey(string Value)
{
    public bool IsValid => !string.IsNullOrEmpty(Value);
    public override string ToString() => Value ?? "";
}

/// <summary>A provider-issued item identifier (a track, an episode). Persisted as is.</summary>
internal readonly record struct ItemKey(string Value)
{
    public bool IsValid => !string.IsNullOrEmpty(Value);
    public override string ToString() => Value ?? "";
}

/// <summary>The random identity of one acquisition, persisted before any external work starts. A re-add or a repair gets a
/// new one, so late cleanup of an old acquisition can never delete the new object. Its text is the transfer engine's
/// <see cref="TransferId"/> (transfer plan D3: <c>assets.acquisition_id</c> is <c>transfers.transfer_id</c>).</summary>
internal readonly record struct AcquisitionId(string Value)
{
    public const string Prefix = "offline:";

    public bool IsValid => !string.IsNullOrEmpty(Value);
    public TransferId AsTransfer => new(Value);
    /// <summary>The part after the prefix: 32 lower-case hex digits. A provider derives its file names from it.</summary>
    public string Hex => Value is { } v && v.StartsWith(Prefix, StringComparison.Ordinal) ? v[Prefix.Length..] : Value ?? "";
    public override string ToString() => Value ?? "";

    public static AcquisitionId New() => new(Prefix + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
}

/// <summary>The quality a collection asks for. Provider-neutral steps; a provider maps them onto its own renditions and
/// answers the nearest it has (<see cref="RenditionPlan.Quality"/>). Stored as an integer: append only.</summary>
internal enum OfflineQuality : byte { Low = 0, Normal = 1, High = 2, VeryHigh = 3, Lossless = 4 }

// ══ binding ══════════════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>What a provider restores its local binding from: the provider, the account the profile is signed in to (an
/// opaque, provider-validated reference) and the profile's offline folder.</summary>
internal sealed record ProviderProfile(string ProviderId, string AccountRef, string ProfileFolder);

/// <summary>A provider account and its local authorization context, as the manager hands it to every provider call.
/// <see cref="Epoch"/> is the app's own: it rises at every bind, sign-out and account switch, and a result carrying an
/// older epoch is refused before and after its transaction.</summary>
internal sealed record ProviderBinding(Guid BindingId, string ProviderId, string AccountRef, long Epoch)
{
    public string Id => BindingId.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>The state of a provider's local authorization. Stored as an integer: append only.</summary>
internal enum BindingState : byte
{
    /// <summary>No local binding (never bound on this profile, or closed).</summary>
    None = 0,
    /// <summary>Bound; local opens are authorized as far as the binding goes (each object still has its own verdict).</summary>
    Ready = 1,
    /// <summary>Bound, but the grant wants renewing online before new opens are authorized.</summary>
    NeedsRenewal = 2,
    /// <summary>The provider withdrew the binding.</summary>
    Revoked = 3,
    /// <summary>Closed by sign-out or an account switch (committed before the credentials go).</summary>
    Closed = 4,
}

/// <summary>A provider's local answer at start: local work only, no network.</summary>
internal readonly record struct LocalBindingStatus(BindingState State, DateTimeOffset? GrantExpiryUtc, string Detail);

/// <summary>A provider's answer to a renewal (which may use the network).</summary>
internal readonly record struct BindingStatus(BindingState State, DateTimeOffset? GrantExpiryUtc, string Detail);

/// <summary>What a provider offers for a binding. <see cref="Downloads"/> false: the download controls stay hidden and
/// <see cref="Unavailable"/> says why (in the log, never on screen).</summary>
internal sealed record OfflineCapabilities(
    bool Downloads, bool Collections, bool Episodes, IReadOnlyList<OfflineQuality> Qualities, OfflineQuality DefaultQuality,
    int MaxConcurrent, string Unavailable)
{
    public static OfflineCapabilities None { get; } = new(false, false, false, [], OfflineQuality.Normal, 0, "no provider");
}

// ══ collections and plans ════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>Whether an item may be downloaded. Stored as an integer: append only.</summary>
internal enum ItemOutcome : byte
{
    Available = 0,
    /// <summary>The provider has no copy to offer (removed, region, not released).</summary>
    Unavailable = 1,
    /// <summary>The provider offers it for streaming only.</summary>
    NotDownloadable = 2,
}

/// <summary>One occurrence in a collection. A duplicate is two entries.</summary>
internal sealed record SnapshotEntry(ItemKey Item, string Title, string Subtitle, long DurationMs, ItemOutcome Outcome);

/// <summary>A collection's complete, ordered membership at one revision. Only a complete snapshot replaces the stored one
/// (<see cref="Complete"/> false: a partial read, kept out of the database). <see cref="Revision"/> is the provider's
/// revision or a durable adapter version; an opaque revision is compared for equality only.</summary>
internal sealed record CollectionSnapshot(
    CollectionKey Key, string Revision, string Kind, string Title, string Subtitle, IReadOnlyList<SnapshotEntry> Entries,
    bool Complete = true);

/// <summary>The rendition a provider chose for an item. <see cref="RenditionKey"/> includes the media variant and the
/// authorization boundary (a provider whose grants are per collection puts the collection in it): two entries with the
/// same key share one asset. <see cref="Outcome"/> other than Available is an explicit refusal, persisted on the entry.</summary>
internal sealed record RenditionPlan(
    ItemKey Item, string RenditionKey, OfflineQuality Quality, string Format, long LengthHint, ItemOutcome Outcome = ItemOutcome.Available,
    string Detail = "")
{
    public bool Refused => Outcome != ItemOutcome.Available;
}

/// <summary>What the manager hands a provider for one acquisition: the binding (with its epoch), the persisted acquisition
/// ID, the rendition plan and the byte reservation. It travels through the transfer engine as
/// <see cref="TransferRequest.Payload"/> (<see cref="ToPayload"/>, <see cref="TryFromPayload"/>); the epoch never does: the
/// adapter attaches the live one.</summary>
internal sealed record AcquisitionRequest(ProviderBinding Binding, AcquisitionId Id, RenditionPlan Plan, long ReservedBytes)
{
    const string PayloadVersion = "o1";

    /// <summary>Tab-separated, versioned: binding, acquisition, item, rendition key, quality, format, length hint, reserve.
    /// Provider keys never hold a tab or a line break; a key that does is refused at plan time.</summary>
    public string ToPayload() => string.Join('\t',
        PayloadVersion, Binding.Id, Id.Value, Plan.Item.Value, Plan.RenditionKey,
        ((int)Plan.Quality).ToString(CultureInfo.InvariantCulture), Plan.Format,
        Plan.LengthHint.ToString(CultureInfo.InvariantCulture), ReservedBytes.ToString(CultureInfo.InvariantCulture));

    /// <summary>The request a payload carries, under <paramref name="binding"/> (the live one: false when the payload was
    /// written for another binding).</summary>
    public static bool TryFromPayload(string payload, ProviderBinding binding, out AcquisitionRequest request)
    {
        request = null!;
        string[] p = (payload ?? "").Split('\t');
        if (p.Length != 9 || p[0] != PayloadVersion) return false;
        if (!Guid.TryParse(p[1], out Guid bindingId) || bindingId != binding.BindingId) return false;
        if (!int.TryParse(p[5], NumberStyles.None, CultureInfo.InvariantCulture, out int quality)
            || !long.TryParse(p[7], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long length)
            || !long.TryParse(p[8], NumberStyles.None, CultureInfo.InvariantCulture, out long reserved)) return false;
        request = new AcquisitionRequest(binding, new AcquisitionId(p[2]),
            new RenditionPlan(new ItemKey(p[3]), p[4], (OfflineQuality)quality, p[6], length), reserved);
        return true;
    }

    /// <summary>A key a payload can carry.</summary>
    public static bool IsCarriable(string key) => !string.IsNullOrEmpty(key) && key.AsSpan().IndexOfAny('\t', '\n', '\r') < 0;
}

// ══ local verdicts ═══════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>A provider's local answer for one acquisition: local work only (<see cref="LocalVerdict"/> is the playability
/// rule's own type, Playback/Playability.cs). <see cref="LocalVerdict.None"/>: the provider holds nothing for it.</summary>
internal readonly record struct LocalAssetStatus(LocalVerdict Verdict, long StoredBytes, string Detail)
{
    public bool IsReady => Verdict == LocalVerdict.Ready;
}

/// <summary>A local open: a seekable source for a supported format, or a typed reason. The source is the caller's to close
/// (on every error and on Close, with the read lease released beside it).</summary>
internal sealed record LocalOpenResult(LocalVerdict Verdict, IMediaByteSource? Source, string Format, long Length, string Detail)
{
    public bool IsOpen => Verdict == LocalVerdict.Ready && Source is not null;

    public static LocalOpenResult Refused(LocalVerdict verdict, string detail) => new(verdict, null, "", 0, detail);
}

// ══ the provider ═════════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>A provider that explicitly supports offline acquisition and local playback (the owner design, with the transfer
/// plan's split of AcquireAsync into PlanTransferAsync and CommitAsync). Calls that say "local" do no network work.</summary>
internal interface IOfflineProvider
{
    /// <summary>Stable id: the <c>bindings.provider</c> column.</summary>
    string Id { get; }

    /// <summary>What the transfer engine needs to move this provider's bytes (its Wire client, its transport, its caps).
    /// The adapter (OfflineTransferSource, M2) registers it with the engine under <see cref="Offline.TransferProviderId"/>.</summary>
    TransferProviderFacts TransferFacts { get; }

    OfflineCapabilities Capabilities(ProviderBinding account);
    LocalBindingStatus RestoreLocalBinding(ProviderProfile profile);
    ValueTask<BindingStatus> RenewBindingAsync(ProviderBinding account, CancellationToken ct);
    ValueTask CloseLocalBindingAsync(ProviderBinding account, CancellationToken ct);
    ValueTask<CollectionSnapshot> ReadCollectionAsync(ProviderBinding account, CollectionKey collection, CancellationToken ct);
    ValueTask<RenditionPlan> PlanAsync(ProviderBinding account, CollectionKey collection, ItemKey item, OfflineQuality quality, CancellationToken ct);

    /// <summary>Where the bytes are and what they must hash to. May use the network. Throws
    /// <see cref="TransferFaultException"/> to say why not.</summary>
    ValueTask<TransferPlan> PlanTransferAsync(AcquisitionRequest request, CancellationToken ct);

    /// <summary>Take the verified staged file. Idempotent: a second call for a file it already holds answers Committed.</summary>
    ValueTask<CommitResult> CommitAsync(AcquisitionRequest request, StagedFile staged, CancellationToken ct);

    /// <summary>Provider-managed media only (<see cref="TransferPlanKind.ProviderManaged"/>): the provider moves the bytes
    /// itself, under the engine's slot, gates, reservation and byte accounting.</summary>
    ValueTask<CommitResult> AcquireManagedAsync(AcquisitionRequest request, ITransferTicket ticket, CancellationToken ct);

    /// <summary>Local: the verdict for one acquisition. Also how recovery finds an object committed before the database.</summary>
    LocalAssetStatus InspectLocal(ProviderBinding account, AcquisitionId id);

    /// <summary>Local: a seekable source, or the typed reason there is none.</summary>
    LocalOpenResult OpenLocal(ProviderBinding account, AcquisitionId id, CancellationToken ct);

    /// <summary>Local, idempotent, scoped to exactly this acquisition.</summary>
    ValueTask RemoveLocalAsync(AcquisitionId id, CancellationToken ct);
}

// ══ the manager ══════════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>The host's door (the owner design). Each command returns once its intent transaction has committed; transfers
/// and completions arrive later as a new <see cref="OfflineInventory"/>.</summary>
internal interface IOfflineDownloads
{
    ValueTask SaveAsync(CollectionKey collection, OfflineQuality quality, CancellationToken ct);
    ValueTask RemoveAsync(CollectionKey collection, CancellationToken ct);
    ValueTask SetPausedAsync(CollectionKey collection, bool paused, CancellationToken ct);
    ValueTask RetryAsync(CollectionKey collection, CancellationToken ct);
    OfflineInventory Current { get; }
    IAsyncEnumerable<OfflineInventory> WatchAsync(CancellationToken ct);
}

// ══ the inventory: immutable, replaced as a whole ════════════════════════════════════════════════════════════════════

/// <summary>An asset's durable state (<c>assets.state</c>). <see cref="None"/>: the entry has no asset yet (not planned).</summary>
internal enum AssetState : byte
{
    None = 0,
    /// <summary>Planned, not yet handed to the transfer engine.</summary>
    Queued,
    /// <summary>Handed to the transfer engine; the guarded completion moves it to Ready.</summary>
    Acquiring,
    /// <summary>The provider committed a complete local object. Playable is still the provider's verdict at open time.</summary>
    Ready,
    /// <summary>The provider refused the item for good.</summary>
    Unavailable,
    /// <summary>No reference left: local removal is scheduled (and waits for leases).</summary>
    Retiring,
    /// <summary>Ready in the database, but the open found it missing or damaged.</summary>
    Repair,
}

/// <summary>A collection as one word, for the header control and the snapshot.</summary>
internal enum OfflineCollectionState : byte
{
    /// <summary>Saved; its membership has not been read yet.</summary>
    Reading = 0,
    /// <summary>Every entry is waiting (nothing moving yet).</summary>
    Waiting,
    /// <summary>Some entries ready or moving, more to come.</summary>
    Downloading,
    /// <summary>Every available entry is Ready.</summary>
    Downloaded,
    /// <summary>Done as far as it goes: some entries are refused or failed.</summary>
    Partial,
    Paused,
}

internal sealed record OfflineBindingInfo(Guid BindingId, string ProviderId, string AccountRef, long Epoch, BindingState State, long GrantExpiryUtcMs);

/// <param name="Ordinal">The entry's position in the collection, from 0.</param>
/// <param name="Failure">The per-item refusal or failure text; "" when none.</param>
internal readonly record struct OfflineEntry(
    int Ordinal, ItemKey Item, string Title, string Subtitle, long DurationMs, ItemOutcome Outcome,
    string AssetId, AcquisitionId Acquisition, AssetState State, long LengthHint, long StoredBytes, string Failure);

internal sealed record OfflineCollection(
    CollectionKey Key, string Kind, string Title, string Subtitle, OfflineQuality Quality, bool Paused, string IntentId,
    long RefreshSeq, long AppliedRefreshSeq, string Revision, long SavedUtcMs, IReadOnlyList<OfflineEntry> Entries)
{
    public int Ready { get; init; }
    public int Pending { get; init; }
    public int Refused { get; init; }
    public long StoredBytes { get; init; }
    public long PlannedBytes { get; init; }
    public OfflineCollectionState State { get; init; }
}

/// <summary>One item's best state across every collection that holds it (Ready wins), for a row's mark.</summary>
internal readonly record struct OfflineItem(ItemKey Item, AssetState State, AcquisitionId Acquisition, string AssetId);

internal readonly record struct OfflineCounts(
    int Collections, int Entries, int Queued, int Acquiring, int Ready, int Unavailable, int Retiring, int Repair,
    long StoredBytes, long PlannedBytes, int Leases);

/// <summary>The binding's committed inventory. Immutable; the host replaces it as a whole after each committed change.
/// <see cref="Schema"/> is offline.db's user_version (2 once the manager's tables exist).</summary>
internal sealed record OfflineInventory(
    long Version, int Schema, OfflineBindingInfo? Binding, IReadOnlyList<OfflineCollection> Collections, OfflineCounts Counts,
    IReadOnlyDictionary<string, OfflineItem> Items)
{
    public static OfflineInventory Empty { get; } = new(0, 0, null, [], default, new Dictionary<string, OfflineItem>(StringComparer.Ordinal));

    public OfflineCollection? Find(CollectionKey key)
    {
        foreach (OfflineCollection c in Collections) if (string.Equals(c.Key.Value, key.Value, StringComparison.Ordinal)) return c;
        return null;
    }

    public OfflineItem? Item(ItemKey key) => Items.TryGetValue(key.Value ?? "", out OfflineItem item) ? item : null;
}
