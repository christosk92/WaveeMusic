// ── Offline/Offline.Leases.cs ────────────────────────────────────────────────────────────────────────────────────────
// Offline: the item an entity is (ItemOf, the developer links), the local verdicts the rows read (LocalVerdictOf,
// ProviderDownloadsNow, VerdictVersion), the read leases (OpenForPlayback, LeasedSource, IsLeased, Unleased), the seam
// OnUnbinding, and the developer door that stands a collection's assets up as Ready (StageReadyAsync); LocalOpen
//
// Role: HOST (offline-app-behaviour-implementation.md section 14, M3: link 4 of 14.1, local authorization and playback;
// section 8.1's verdict term and 8.2's LocalOnly open)
//
//   pump (the playback worker)   OpenForPlayback: the published inventory (an immutable snapshot, no SQLite), the binding's
//                                grant, a read lease, then the provider's OpenLocal. Local work only: never the network.
//   decoder thread               LeasedSource.Read / Seek: the provider's source and nothing else (no SQLite, no network).
//   any thread                   LeasedSource.Close: releases the lease once (in memory at once; its row through one queued
//                                write on offline.db's thread, never waited for).
//   pool                         the verdict watch: each published inventory is asked again (InspectLocal, local work) and the
//                                answers go to the UI thread as one map.
//   UI thread                    LocalVerdictOf / ProviderDownloadsNow (tracked through VerdictVersion: a row binds its dim and
//                                its reason word, and a new answer re-runs the binding, never the row's render).
//
// THE LEASE RULE (the owner design). A ready verdict gets a read lease before the open, and the lease lives exactly as long
// as the source: released on every error of the open and on Close. Removal waits for it (M2's cleanup reads the leases table
// and runs again at each last release, CleanupSoon; IsLeased is the in-memory truth, true from before the row is written).
// A lease never outlives its process: the bind clears the table (Offline.Host.cs). Sign-out revokes every live lease of the
// old binding at once (its reads fail, the deck closes them).
//
// THE ITEM. A provider's item key is the catalogue uri of the row (the owner design: provider-issued identifiers, persisted as
// is), so a downloaded song is found from its EntityId with no lookup table. The developer links (LinkCollection) stand the
// fixture's items (fixture:track:N) in for real rows, so a fixture run dims and plays the rows of a page.
//
// Wavee never decides on its own that a stored object may be opened: every answer here is the provider's (InspectLocal,
// OpenLocal), or "nothing held".

using System.Collections.Concurrent;
using System.Globalization;
using FluentGpu.Media;
using FluentGpu.Signals;

namespace Wavee;

/// <summary>A local open for playback: <see cref="Held"/> false when the manager holds no usable copy of the item (play it as
/// before); else the leased seekable source (<see cref="Verdict"/> Ready) or the provider's typed reason.</summary>
internal readonly record struct LocalOpen(bool Held, LocalVerdict Verdict, IMediaByteSource? Source, string Format, long Length, string Detail)
{
    public static LocalOpen NotHeld => default;
    public static LocalOpen Refused(LocalVerdict verdict, string detail) => new(true, verdict, null, "", 0, detail);
}

internal static partial class Offline
{
    const string LeaseCategory = "offline-open";

    // ══ the item an entity is ════════════════════════════════════════════════════════════════════════════════════════

    static readonly ConcurrentDictionary<EntityId, string> s_itemOfEntity = new();
    static readonly ConcurrentDictionary<string, EntityId> s_entityOfItem = new(StringComparer.Ordinal);
    /// <summary>The list each developer-linked collection stands for (collection key -> list uri). Any thread.</summary>
    static readonly ConcurrentDictionary<string, string> s_listOfCollection = new(StringComparer.Ordinal);

    /// <summary>The entity uri a developer link maps an offline key (a collection's or an item's) to, or null. Any thread: the
    /// downloads tier (Offline.Host.FeedConsumers) pins it beside the key.</summary>
    internal static string? LinkedUriOf(string key) =>
        s_listOfCollection.TryGetValue(key, out string? list) ? list : s_entityOfItem.TryGetValue(key, out EntityId row) ? row.Text : null;

    /// <summary>The provider item a playable is: a developer link, else its catalogue uri. Any thread (the text is materialised:
    /// an open, not a frame).</summary>
    internal static ItemKey ItemOf(EntityId id)
        => s_itemOfEntity.TryGetValue(id, out string? linked) ? new ItemKey(linked) : new ItemKey(id.Text);

    /// <summary>The row an item key is: a developer link, else the uri parsed (a playable kind only). UI thread (it interns).</summary>
    static EntityId EntityOfItem(string item)
    {
        if (s_entityOfItem.TryGetValue(item, out EntityId linked)) return linked;
        EntityId id = EntityId.Parse(item.AsSpan());
        return id.IsValid && id.IsPlayable ? id : default;
    }

    /// <summary>Developer door: stand <paramref name="collection"/>'s entries in, by ordinal, for the tracks of
    /// <paramref name="list"/> (a playlist or an album on this PC), so a fixture run dims and plays real rows. UI thread.
    /// Returns how many entries were linked.</summary>
    internal static int LinkCollection(CollectionKey collection, EntityId list)
    {
        RequireDeveloperDoor("link");
        if (Current.Find(collection) is not { } c) throw new InvalidOperationException("link: " + collection + " is not saved (offline do=mark first)");
        if (Entities.Current is null) throw new InvalidOperationException("link: no entity store (mount first)");
        ReadOnlySpan<int> slots = Playback.Playability.SavedSlots(list);
        if (slots.IsEmpty) throw new InvalidOperationException("link: " + list.Text + " has no tracks on this PC");
        int linked = 0;
        foreach (OfflineEntry e in c.Entries)
        {
            if (e.Ordinal < 0 || e.Ordinal >= slots.Length) continue;
            EntityId row = new Track(slots[e.Ordinal]).Id;
            if (row.IsEmpty) continue;
            if (s_entityOfItem.TryGetValue(e.Item.Value, out EntityId old)) s_itemOfEntity.TryRemove(old, out _);
            s_itemOfEntity[row] = e.Item.Value;
            s_entityOfItem[e.Item.Value] = row;
            linked++;
        }
        s_listOfCollection[collection.Value] = list.Text;
        Log.Info(LeaseCategory, $"link {collection} -> {list.Text}: {linked} rows");
        PublishSoon();                                                         // the verdict watch maps the items again
        return linked;
    }

    /// <summary>The developer links, for the inspector's reply: item, row.</summary>
    internal static IReadOnlyList<KeyValuePair<string, EntityId>> Links => [.. s_entityOfItem.OrderBy(static p => p.Key, StringComparer.Ordinal)];

    static void RequireDeveloperDoor(string what)
    {
        if (!Platform.Developer.Enabled.Peek() && !Platform.Args.Headless && Array.IndexOf(Environment.GetCommandLineArgs(), "--inspect") < 0)
            throw new InvalidOperationException(what + " runs in developer mode or --inspect only");
    }

    // ══ the verdicts the rows read ═══════════════════════════════════════════════════════════════════════════════════

    static Dictionary<EntityId, LocalVerdict> s_verdicts = [];               // UI thread only; replaced as a whole
    static bool s_providerDownloads;                                         // UI thread only
    static long s_verdictsFrom = -1;                                          // UI thread only: the inventory version applied
    static int s_watching;

    /// <summary>UI thread: bumped once per changed verdict map. <see cref="LocalVerdictOf"/> reads it TRACKED, so a bound dim
    /// follows a new answer without a row render.</summary>
    internal static readonly Signal<int> VerdictVersion = new(0);

    /// <summary>The provider's local verdict for a row (8.1's verdict term): <see cref="LocalVerdict.None"/> when nothing is
    /// downloaded for it. UI thread, no allocation, TRACKED (<see cref="VerdictVersion"/>).</summary>
    internal static LocalVerdict LocalVerdictOf(EntityId id)
    {
        EnsureVerdictWatch();
        _ = VerdictVersion.Value;
        return s_verdicts.Count != 0 && s_verdicts.TryGetValue(id, out LocalVerdict v) ? v : LocalVerdict.None;
    }

    /// <summary>The bound provider offers downloads (a row on no disk reads "Not downloaded", else "Needs a connection"). UI
    /// thread, TRACKED.</summary>
    internal static bool ProviderDownloadsNow
    {
        get
        {
            EnsureVerdictWatch();
            _ = VerdictVersion.Value;
            return s_providerDownloads;
        }
    }

    static void EnsureVerdictWatch()
    {
        if (Volatile.Read(ref s_watching) != 0 || Interlocked.Exchange(ref s_watching, 1) != 0) return;
        _ = Task.Run(WatchVerdictsAsync);
    }

    /// <summary>Each published inventory, asked again: one answer per held item, off the UI thread (InspectLocal is local file
    /// work), then one map to the UI thread.</summary>
    static async Task WatchVerdictsAsync()
    {
        try
        {
            await foreach (OfflineInventory inventory in Downloads.WatchAsync(CancellationToken.None).ConfigureAwait(false))
                AskVerdicts(inventory);
        }
        catch (Exception ex)
        {
            Log.Warn(LeaseCategory, "the verdict watch stopped; the next read starts it again", ex);
            Volatile.Write(ref s_watching, 0);
        }
    }

    static void AskVerdicts(OfflineInventory inventory)
    {
        ProviderBinding? binding = Binding;
        IOfflineProvider? provider = Provider;
        var answers = new List<KeyValuePair<string, LocalVerdict>>(inventory.Items.Count);
        bool downloads = false;
        if (binding is not null && provider is not null && inventory.Binding is { } info && info.BindingId == binding.BindingId)
        {
            try { downloads = provider.Capabilities(binding).Downloads; }
            catch (Exception ex) { Log.Warn(LeaseCategory, "verdicts: the provider's capabilities threw", ex); }
            foreach (OfflineItem item in inventory.Items.Values)
            {
                LocalVerdict v = VerdictOf(provider, binding, info.State, item);
                if (v != LocalVerdict.None) answers.Add(new(item.Item.Value, v));
            }
        }
        long version = inventory.Version;
        Post(() => ApplyVerdicts(answers, downloads, version));
    }

    /// <summary>One held item's verdict: the grant first (the binding's state), then the provider's own answer for its
    /// committed object. Asset states short of Ready hold nothing to open.</summary>
    static LocalVerdict VerdictOf(IOfflineProvider provider, ProviderBinding binding, BindingState grant, OfflineItem item)
    {
        switch (item.State)
        {
            case AssetState.Repair: return LocalVerdict.Missing;
            case AssetState.Ready: break;
            default: return LocalVerdict.None;
        }
        if (GrantVerdict(grant) is { } refused) return refused;
        try
        {
            LocalVerdict v = provider.InspectLocal(binding, item.Acquisition).Verdict;
            return v == LocalVerdict.None ? LocalVerdict.Missing : v;      // Ready in the database, nothing on the provider's side
        }
        catch (Exception ex)
        {
            Log.Warn(LeaseCategory, $"verdicts: InspectLocal {item.Item} threw", ex);
            return LocalVerdict.Corrupt;
        }
    }

    /// <summary>The binding's local grant as a verdict: null when it authorizes opens (each object still answers for itself).</summary>
    static LocalVerdict? GrantVerdict(BindingState grant) => grant switch
    {
        BindingState.Ready => null,
        BindingState.NeedsRenewal => LocalVerdict.NeedsRenewal,
        _ => LocalVerdict.Revoked,
    };

    /// <summary>UI thread: swap the map when it changed, and tell the deck (a prepared next row that no longer plays is chosen
    /// again, 8.2).</summary>
    static void ApplyVerdicts(List<KeyValuePair<string, LocalVerdict>> answers, bool downloads, long version)
    {
        if (version < s_verdictsFrom) return;                                  // an older inventory's answers, posted late
        s_verdictsFrom = version;
        var next = new Dictionary<EntityId, LocalVerdict>(answers.Count);
        foreach (KeyValuePair<string, LocalVerdict> a in answers)
        {
            EntityId row = EntityOfItem(a.Key);
            if (!row.IsEmpty) next[row] = a.Value;
        }
        if (downloads == s_providerDownloads && SameVerdicts(next, s_verdicts)) return;
        s_verdicts = next;
        s_providerDownloads = downloads;
        VerdictVersion.Value = VerdictVersion.Peek() + 1;
        Log.Info(LeaseCategory, $"verdicts v={version} rows={next.Count} ready={CountOf(next, LocalVerdict.Ready)} downloads={(downloads ? 1 : 0)}");
        Playback.Playability.VerdictsChanged();
    }

    static bool SameVerdicts(Dictionary<EntityId, LocalVerdict> a, Dictionary<EntityId, LocalVerdict> b)
    {
        if (a.Count != b.Count) return false;
        foreach (KeyValuePair<EntityId, LocalVerdict> p in a)
            if (!b.TryGetValue(p.Key, out LocalVerdict v) || v != p.Value) return false;
        return true;
    }

    static int CountOf(Dictionary<EntityId, LocalVerdict> map, LocalVerdict verdict)
    {
        int n = 0;
        foreach (LocalVerdict v in map.Values) if (v == verdict) n++;
        return n;
    }

    // ══ the local open (the pump) ════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Does the published inventory hold a Ready copy of <paramref name="id"/>? Any thread; no SQLite, no provider call.</summary>
    internal static bool HoldsReady(EntityId id)
        => Running && Binding is not null && Current.Items.Count != 0 && Current.Item(ItemOf(id)) is { State: AssetState.Ready };

    /// <summary>The playback worker's local open of <paramref name="id"/>: the published inventory (no SQLite), the grant, a
    /// read lease, then the provider's OpenLocal. Never waits on the network. <see cref="LocalOpen.Held"/> false: nothing usable
    /// is downloaded (the caller plays it as before, or refuses it under LocalOnly). A refusal releases the lease before it
    /// returns; a Missing or Corrupt answer marks the asset for repair. <paramref name="holder"/> names the reader in the
    /// lease row ("deck", "prepare").</summary>
    internal static LocalOpen OpenForPlayback(EntityId id, string holder, CancellationToken ct)
    {
        if (!Running || Binding is not { } binding || Provider is not { } provider) return LocalOpen.NotHeld;
        OfflineInventory inventory = Current;
        if (inventory.Items.Count == 0) return LocalOpen.NotHeld;
        ItemKey key = ItemOf(id);
        if (inventory.Item(key) is not { } item || !item.Acquisition.IsValid) return LocalOpen.NotHeld;
        if (item.State == AssetState.Repair) return LocalOpen.Refused(LocalVerdict.Missing, "the asset waits for repair");
        if (item.State != AssetState.Ready) return LocalOpen.NotHeld;
        if (!IsLive(binding)) return LocalOpen.NotHeld;
        if (inventory.Binding is not { } info || info.BindingId != binding.BindingId) return LocalOpen.NotHeld;
        if (GrantVerdict(info.State) is { } grant) return LocalOpen.Refused(grant, "the binding is " + info.State);

        ReadLease lease = TakeLease(binding, item, holder);
        LocalOpenResult result;
        try { result = provider.OpenLocal(binding, item.Acquisition, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lease.Release("the provider's open threw");
            Log.Warn(LeaseCategory, $"open {key}: the provider's OpenLocal threw", ex);
            return LocalOpen.Refused(LocalVerdict.Corrupt, ex.GetType().Name);
        }
        catch (OperationCanceledException)
        {
            lease.Release("cancelled");
            throw;
        }

        if (!result.IsOpen || !IsLive(binding) || ct.IsCancellationRequested)
        {
            try { result.Source?.Close(); } catch (Exception ex) { Log.Warn(LeaseCategory, "open: closing a refused source threw", ex); }
            LocalVerdict verdict = result.IsOpen ? LocalVerdict.Revoked : result.Verdict == LocalVerdict.Ready ? LocalVerdict.Corrupt : result.Verdict;
            lease.Release("refused " + verdict);
            if (verdict is LocalVerdict.Missing or LocalVerdict.Corrupt) MarkRepair(item.Acquisition, verdict + ": " + result.Detail);
            Log.Info(LeaseCategory, $"open {key} refused verdict={verdict} detail={result.Detail}");
            return LocalOpen.Refused(verdict, result.Detail);
        }

        var source = new LeasedSource(result.Source!, lease);
        lease.Source = source;
        Log.Info(LeaseCategory, $"open {key} acquisition={item.Acquisition} fmt={result.Format} len={result.Length} holder={holder} leases={LiveLeaseCount}");
        return new LocalOpen(true, LocalVerdict.Ready, source, result.Format, result.Length, "");
    }

    /// <summary>Ready in the database, but the open found the object missing or damaged: the asset becomes Repair (M2's
    /// repair path plans it again). One queued write; the pump never waits for it.</summary>
    static void MarkRepair(AcquisitionId acquisition, string detail)
    {
        if (Db is not { } db) return;
        long now = NowUtcMs;
        _ = db.WriteAsync((db, tx) => OfflineStore.SetAssetState(db, tx, acquisition, AssetState.Ready, AssetState.Repair, detail, now))
            .ContinueWith(static t =>
            {
                if (t.IsCompletedSuccessfully && t.Result) PublishSoon();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // ══ the read leases ══════════════════════════════════════════════════════════════════════════════════════════════

    static readonly Lock s_leaseGate = new();
    static readonly List<ReadLease> s_leases = [];                          // under s_leaseGate
    static readonly Dictionary<string, int> s_leaseCounts = new(StringComparer.Ordinal);   // acquisition → live leases, under s_leaseGate

    /// <summary>Raised (on the releasing thread) when the last lease of an acquisition goes: the cleanup that waits for leases
    /// (M2) tries its removal again.</summary>
    internal static event Action<AcquisitionId>? Unleased;

    /// <summary>Does a reader hold <paramref name="acquisition"/> open? Any thread. Removal waits while true.</summary>
    internal static bool IsLeased(AcquisitionId acquisition)
    {
        lock (s_leaseGate) return s_leaseCounts.ContainsKey(acquisition.Value ?? "");
    }

    /// <summary>Live read leases in this process.</summary>
    internal static int LiveLeaseCount
    {
        get { lock (s_leaseGate) return s_leases.Count; }
    }

    /// <summary>Completes when no lease holds <paramref name="acquisition"/> (at once when none does).</summary>
    internal static Task WhenUnleasedAsync(AcquisitionId acquisition, CancellationToken ct)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnUnleased(AcquisitionId a)
        {
            if (a.Value == acquisition.Value) done.TrySetResult();
        }
        Unleased += OnUnleased;
        if (!IsLeased(acquisition)) done.TrySetResult();
        CancellationTokenRegistration reg = ct.Register(static d => ((TaskCompletionSource)d!).TrySetCanceled(), done);
        return done.Task.ContinueWith(t =>
        {
            Unleased -= OnUnleased;
            reg.Dispose();
            return t;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).Unwrap();
    }

    /// <summary>One reader's hold on one acquisition. In memory it is the truth (taken before the open, gone at release); its
    /// row in offline.db is written and deleted on the db thread, in that order, for the snapshot and the cleanup's SQL.</summary>
    internal sealed class ReadLease(ProviderBinding binding, string assetId, AcquisitionId acquisition, string holder)
    {
        public readonly ProviderBinding Binding = binding;
        public readonly string AssetId = assetId;
        public readonly AcquisitionId Acquisition = acquisition;
        public readonly string Holder = holder;
        public long Row;                                                        // db thread
        public LeasedSource? Source;
        int _released;

        public bool Released => Volatile.Read(ref _released) != 0;

        /// <summary>Once: out of memory at once, then its row (queued, never waited for).</summary>
        public void Release(string why)
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            bool last;
            lock (s_leaseGate)
            {
                s_leases.Remove(this);
                string key = Acquisition.Value;
                int n = s_leaseCounts.TryGetValue(key, out int held) ? held - 1 : 0;
                last = n <= 0;
                if (last) s_leaseCounts.Remove(key);
                else s_leaseCounts[key] = n;
            }
            Db?.Write(static (db, tx, s) =>
            {
                var lease = (ReadLease)s!;
                return lease.Row > 0 && OfflineStore.DeleteLease(db, tx, lease.Row);
            }, this);
            Log.Info(LeaseCategory, $"lease release {Acquisition} holder={Holder} why={why} last={(last ? 1 : 0)}");
            if (!last) return;
            // The cleanup that waits for leases (Offline.Complete.cs) runs again; its read of the leases table is queued behind
            // the row delete above, on the same thread.
            CleanupSoon();
            try { Unleased?.Invoke(Acquisition); }
            catch (Exception ex) { Log.Warn(LeaseCategory, "an Unleased handler threw", ex); }
        }
    }

    static ReadLease TakeLease(ProviderBinding binding, OfflineItem item, string holder)
    {
        var lease = new ReadLease(binding, item.AssetId, item.Acquisition, holder);
        lock (s_leaseGate)
        {
            s_leases.Add(lease);
            string key = item.Acquisition.Value;
            s_leaseCounts[key] = s_leaseCounts.TryGetValue(key, out int held) ? held + 1 : 1;
        }
        Db?.Write(static (db, tx, s) =>
        {
            var l = (ReadLease)s!;
            if (l.Released) return false;                                     // released before its row was written: nothing to keep
            l.Row = OfflineStore.InsertLease(db, tx, l.Binding, l.AssetId, l.Acquisition, l.Holder, NowUtcMs);
            return true;
        }, lease);
        return lease;
    }

    /// <summary>The seam (Offline.Host.cs): sign-out or an account switch. Every live lease of the old binding is revoked at
    /// once: its source's reads fail from here (the deck sees an error and closes it, which releases the lease). Prepared
    /// sources are revoked the same way.</summary>
    static partial void OnUnbinding(ProviderBinding old)
    {
        List<LeasedSource> revoke = [];
        lock (s_leaseGate)
        {
            foreach (ReadLease l in s_leases)
                if (l.Binding.BindingId == old.BindingId && l.Source is { } s) revoke.Add(s);
        }
        foreach (LeasedSource s in revoke) s.Revoke();
        if (revoke.Count > 0) Log.Info(LeaseCategory, $"unbinding {old.Id}: revoked {revoke.Count} open sources");
    }

    // ══ the leased source ════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The provider's seekable source with the read lease beside it. Reads and seeks are the provider's alone (no
    /// SQLite, no network). The first open is kept: the content probe opens it, and the decoder's open then seeks back instead
    /// of opening twice. Close (once) closes the source and releases the lease; a revoked source answers −1.</summary>
    internal sealed class LeasedSource : IMediaByteSource
    {
        readonly IMediaByteSource _inner;
        readonly ReadLease _lease;
        int _state;                                                             // 0 not open, 1 open, 2 closed
        volatile bool _revoked;

        internal LeasedSource(IMediaByteSource inner, ReadLease lease)
        {
            _inner = inner;
            _lease = lease;
        }

        /// <summary>The acquisition this source reads.</summary>
        public AcquisitionId Acquisition => _lease.Acquisition;

        public bool TryOpen(in DataSpec spec)
        {
            if (_revoked || Volatile.Read(ref _state) == 2) return false;
            if (Volatile.Read(ref _state) == 1) return _inner.Seek(Math.Max(0, spec.Position)) >= 0;
            if (!_inner.TryOpen(in spec)) return false;
            Interlocked.CompareExchange(ref _state, 1, 0);
            return true;
        }

        public int Read(Span<byte> dst) => _revoked ? -1 : _inner.Read(dst);

        public long Seek(long offset) => _revoked ? -1 : _inner.Seek(offset);

        public long? Length => _inner.Length;

        public SourceCaps Caps => _inner.Caps;

        public void Cancel() => _inner.Cancel();

        public void Close()
        {
            if (Interlocked.Exchange(ref _state, 2) == 2) return;
            try { _inner.Close(); }
            catch (Exception ex) { Log.Warn(LeaseCategory, "close: the provider's source threw", ex); }
            _lease.Release("closed");
        }

        /// <summary>Sign-out: reads fail from now on; the owner still closes it (and so releases the lease).</summary>
        internal void Revoke()
        {
            _revoked = true;
            try { _inner.Cancel(); }
            catch (Exception ex) { Log.Warn(LeaseCategory, "revoke: the provider's cancel threw", ex); }
        }
    }

    // ══ the developer door: a collection's assets stood up as Ready (until M2's chain runs them) ══════════════════════

    /// <summary>Developer door (the fixture provider only): plan every available entry of <paramref name="collection"/> that
    /// has no Ready asset, write the tone the fixture would have transferred, let the provider commit it, and record the asset
    /// Ready, as the engine's guarded completion would. Returns how many assets it stood up. <paramref name="repair"/>: that entry's asset is
    /// then marked Repair (a file found missing or damaged), so its row reads "Failed" without a real transfer failing first.</summary>
    internal static async Task<int> StageReadyAsync(CollectionKey collection, CancellationToken ct, ItemKey? repair = null)
    {
        RequireDeveloperDoor("stage");
        ProviderBinding binding = RequireBinding();
        if (Provider is not Fixture fixture) throw new InvalidOperationException("stage: the bound provider is not the fixture");
        if (Db is not { } db) throw new InvalidOperationException("stage: offline.db is not open");
        if (Current.Find(collection) is not { } c) throw new InvalidOperationException("stage: " + collection + " is not saved (offline do=mark first)");

        int staged = 0;
        foreach (OfflineEntry e in c.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (e.State == AssetState.Ready || e.Outcome != ItemOutcome.Available) continue;
            RenditionPlan plan = await fixture.PlanAsync(binding, collection, e.Item, c.Quality, ct).ConfigureAwait(false);
            if (plan.Refused || plan.LengthHint <= 44) continue;

            var live = await db.AskAsync(db => OfflineStore.FindLiveAsset(db, null, binding, plan.RenditionKey)).ConfigureAwait(false);
            string assetId = live?.AssetId ?? Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            AcquisitionId acquisition = live?.Acquisition ?? AcquisitionId.New();
            if (live is { State: AssetState.Ready })
            {
                await db.WriteAsync((db, tx) => IsLive(binding)
                    && OfflineStore.AttachTarget(db, tx, binding, collection, e.Item, assetId, null) >= 0).ConfigureAwait(false);
                staged++;
                if (repair?.Value == e.Item.Value) await MarkRepairAsync(db, binding, acquisition).ConfigureAwait(false);
                continue;
            }

            var request = new AcquisitionRequest(binding, acquisition, plan, plan.LengthHint);
            string stage = Path.Combine(fixture.RootPath, acquisition.Hex + ".stage");
            await WriteToneAsync(stage, plan.LengthHint, staged + 1, ct).ConfigureAwait(false);
            CommitResult commit = await fixture.CommitAsync(request, new StagedFile(stage, plan.LengthHint, Integrity.None), ct).ConfigureAwait(false);
            if (commit.Outcome != CommitOutcome.Committed)
            {
                File.Delete(stage);
                Log.Warn(LeaseCategory, $"stage {e.Item}: the fixture did not commit ({commit.Outcome} {commit.Detail})");
                continue;
            }
            long now = NowUtcMs, stored = plan.LengthHint;
            bool fresh = live is null;
            bool ok = await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                if (fresh) OfflineStore.InsertAsset(db, tx, binding, assetId, acquisition, plan, AssetState.Acquiring, now);
                else OfflineStore.SetAssetState(db, tx, acquisition, live!.Value.State, AssetState.Acquiring, "", now);
                OfflineStore.AttachTarget(db, tx, binding, collection, e.Item, assetId, null);
                return OfflineStore.CompleteAsset(db.Connection!, tx, acquisition, stored, now);
            }).ConfigureAwait(false);
            if (ok) { staged++; Log.Info(LeaseCategory, $"stage {e.Item}: Ready acquisition={acquisition}"); }
            else Log.Warn(LeaseCategory, $"stage {e.Item}: the asset row was not committed");
            if (ok && repair?.Value == e.Item.Value) await MarkRepairAsync(db, binding, acquisition).ConfigureAwait(false);
        }
        Log.Info(LeaseCategory, $"stage {collection}: {staged} assets Ready");
        PublishSoon();
        return staged;
    }

    /// <summary>The developer door's Repair: a Ready asset found missing or damaged, as a check would mark it.</summary>
    static async Task MarkRepairAsync(OfflineDb db, ProviderBinding binding, AcquisitionId acquisition)
    {
        long now = NowUtcMs;
        bool ok = await db.WriteAsync((db, tx) => IsLive(binding)
            && OfflineStore.SetAssetState(db, tx, acquisition, AssetState.Ready, AssetState.Repair, "staged repair", now)).ConfigureAwait(false);
        Log.Info(LeaseCategory, $"stage repair acquisition={acquisition}: " + (ok ? "Repair" : "not changed"));
    }

    /// <summary>The transfer fixture's tone (16-bit mono 44.1 kHz WAV), <paramref name="length"/> bytes: its header and first
    /// second, then that second again to the length (the tone is generated once, not per byte: track 6 is 40 MiB).</summary>
    static async Task WriteToneAsync(string path, long length, int number, CancellationToken ct)
    {
        const int Head = 44, Block = 44_100 * 2;
        byte[] first = new byte[(int)Math.Min(Head + Block, length)];
        Transfers.Fixture.Fill(number, 1, length, 0, first);
        await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
        await file.WriteAsync(first, ct).ConfigureAwait(false);
        ReadOnlyMemory<byte> block = first.AsMemory(Math.Min(Head, first.Length));
        if (block.IsEmpty) return;
        for (long at = first.Length; at < length; at += block.Length)
        {
            int n = (int)Math.Min(block.Length, length - at);
            await file.WriteAsync(block[..n], ct).ConfigureAwait(false);
        }
    }
}
