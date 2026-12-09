// ── Offline/Offline.Host.cs ──────────────────────────────────────────────────────────────────────────────────────────
// Offline: Use, Register, BindAsync, UnbindAsync, Shutdown, the binding epoch, the clock, Downloads (IOfflineDownloads),
// the membership refresh, the inventory (Current, Inventory, Version, WatchAsync); OfflineOptions, OfflineBindResult
//
// Role: HOST (offline-app-behaviour-implementation.md section 14, M1; the owner design's account lifecycle and sync)
//
//   any thread       the commands (Save, Remove, SetPaused, Retry) and Bind/Unbind: each change is one Write on
//                    offline.db's thread, and returns once it has committed. Provider calls run outside every transaction.
//   db thread        the statements (Offline.Db.cs) and the inventory load after each committed change.
//   UI thread        the Inventory and Version signals, through Post (by default the playback poster, which the GUI and the
//                    headless host both point at their UI thread).
//
// THE EPOCH. Every bind, sign-out and account switch raises it first, which closes admission at once: a ProviderBinding
// carrying an older epoch is stale, and every write checks the live epoch before its transaction and again inside it.
// A completion, a refresh or an open that started under the old binding can then never land in the new one.
//
// THE CHAIN (M2). Intent to transfer is Offline.Intent.cs (the membership refresh, planning, enqueueing), the engine's
// door is OfflineTransferSource.cs, and completion, recovery and the cleanup that waits for leases are Offline.Complete.cs.
// The host calls them directly. M3 (leases and local open) and M6 (episodes) hang off the partial methods at the end of
// this file; with no implementation they compile away. M3 calls CleanupSoon at each last release. Nothing here names
// a provider: providers arrive through Register from the composition root (App.cs) or from the inspector.
//
// THE CONSUMERS. Each published inventory also feeds the metadata store's downloads tier (Store.SetDiskPins, generation =
// the inventory's version, so it rises at every change) and Home's "Your downloads" (LocalFeed.PostDownloads).

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using FluentGpu.Signals;
using Microsoft.Data.Sqlite;

namespace Wavee;

/// <summary>What the composition root hands <see cref="Offline.Use"/>.</summary>
internal sealed record OfflineOptions
{
    /// <summary>&lt;LocalFolder&gt;\Offline: offline.db's folder (the transfer engine's DbFolder).</summary>
    public required string DbFolder { get; init; }
    /// <summary>Open offline.db here when no one has (the inspector, before the transfer engine runs). The GUI leaves it
    /// false: the engine opens the file (transfer plan D4) and the manager posts to the same thread.</summary>
    public bool OpenDb { get; init; }
}

/// <summary>A bind's answer.</summary>
internal readonly record struct OfflineBindResult(bool Ok, ProviderBinding? Binding, BindingState State, string Detail);

internal static partial class Offline
{
    const string Category = "offline";

    /// <summary>The UI poster for the inventory signals. Read at each call.</summary>
    public static Action<Action> Post { get; set; } = static a => Playback.ToUi(a);

    /// <summary>The transfer engine's provider id for an offline provider's adapter (OfflineTransferSource, M2).</summary>
    public static string TransferProviderId(string offlineProviderId) => "offline:" + offlineProviderId;

    // ══ composition ══════════════════════════════════════════════════════════════════════════════════════════════════

    static OfflineOptions? s_options;
    static TransferLock? s_ownLock;
    static OfflineDb? s_ownDb;
    static readonly ConcurrentDictionary<string, IOfflineProvider> s_providers = new(StringComparer.Ordinal);

    /// <summary>True after <see cref="Use"/> and before <see cref="Shutdown"/>.</summary>
    public static bool Running => s_options is not null;

    /// <summary>offline.db, once open (the engine's, or the one <see cref="OfflineOptions.OpenDb"/> opened).</summary>
    internal static OfflineDb? Db => OfflineDb.Current;

    /// <summary>Once per profile, after settings and the account binding are available (App.cs), or from the inspector. The
    /// local projection loads without waiting for a network login.</summary>
    internal static void Use(OfflineOptions options)
    {
        OfflineStore.RegisterSchema();                                       // idempotent; the module load already did it
        s_options = options;
        if (options.OpenDb && OfflineDb.Current is null)
        {
            Directory.CreateDirectory(options.DbFolder);
            s_ownLock = TransferLock.TryTake(options.DbFolder);
            s_ownDb = OfflineDb.Open(options.DbFolder, writable: s_ownLock is not null);
            if (s_ownLock is null) Log.Warn(Category, "use: another process holds the offline lock; the inventory is read-only");
        }
        Log.Info(Category, $"use folder={options.DbFolder} db={(OfflineDb.Current is null ? "none" : "open")}");
        PublishSoon();
    }

    /// <summary>A provider joins. It binds only when asked (<see cref="BindAsync"/>).</summary>
    internal static void Register(IOfflineProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        s_providers[provider.Id] = provider;
        AttachTransfers(provider);
        Log.Info(Category, "provider registered: " + provider.Id);
    }

    internal static IOfflineProvider? ProviderOf(string providerId) => s_providers.TryGetValue(providerId, out IOfflineProvider? p) ? p : null;

    /// <summary>Exit tail, after the audio host released its sources: close admission, cancel the manager's work. The
    /// transfer engine closes offline.db after this; the file this host opened itself (the inspector's) closes here.</summary>
    public static void Shutdown()
    {
        if (s_options is null) return;
        Interlocked.Increment(ref s_epoch);
        CancelWork();
        StopCompletion();
        s_options = null;
        if (s_ownDb is { } db)
        {
            db.Close(2_000);
            s_ownDb = null;
        }
        s_ownLock?.Dispose();
        s_ownLock = null;
        Log.Info(Category, "shutdown");
    }

    // ══ the binding and its epoch ════════════════════════════════════════════════════════════════════════════════════

    static long s_epoch;
    static ProviderBinding? s_binding;
    static IOfflineProvider? s_provider;
    static CancellationTokenSource s_work = new();

    /// <summary>The live binding, or null (no provider bound, signed out).</summary>
    internal static ProviderBinding? Binding => Volatile.Read(ref s_binding);

    /// <summary>The provider of the live binding, or null.</summary>
    internal static IOfflineProvider? Provider => Volatile.Read(ref s_provider);

    /// <summary>The live epoch.</summary>
    internal static long Epoch => Volatile.Read(ref s_epoch);

    /// <summary>True while <paramref name="binding"/> is the live binding at the live epoch: checked before and after every
    /// write, and by every completion, refresh and open.</summary>
    internal static bool IsLive(ProviderBinding? binding)
        => binding is not null && Volatile.Read(ref s_binding) is { } live && live.BindingId == binding.BindingId
           && binding.Epoch == Volatile.Read(ref s_epoch);

    /// <summary>Establish the local binding of <paramref name="providerId"/> for <paramref name="accountRef"/>: restore it
    /// locally (no network), renew it when the provider has none, persist it, clear the leases an earlier process left,
    /// publish the binding's committed inventory. A different live binding is closed first (an account switch).</summary>
    internal static async Task<OfflineBindResult> BindAsync(string providerId, string accountRef, CancellationToken ct)
    {
        if (s_options is not { } options) return new(false, null, BindingState.None, "the offline host is not running");
        if (ProviderOf(providerId) is not { } provider) return new(false, null, BindingState.None, "no provider '" + providerId + "'");
        if (Db is not { } db) return new(false, null, BindingState.None, "offline.db is not open");
        OfflineDbFacts facts = await db.Opened.WaitAsync(ct).ConfigureAwait(false);
        if (!facts.Writable) return new(false, null, BindingState.None, "offline.db is " + facts.Status + " (" + facts.Detail + ")");
        if (facts.Schema < OfflineStore.Schema) return new(false, null, BindingState.None, "offline.db is at schema " + facts.Schema.ToString(CultureInfo.InvariantCulture));

        if (Binding is { } current)
        {
            if (current.ProviderId == providerId && current.AccountRef == accountRef)
                return new(true, current, BindingState.Ready, "already bound");
            await UnbindAsync(ct).ConfigureAwait(false);
        }

        LocalBindingStatus local = provider.RestoreLocalBinding(new ProviderProfile(providerId, accountRef, options.DbFolder));
        OfflineStore.StoredBinding? stored = await db.AskAsync(db => OfflineStore.FindActiveBinding(db, providerId, accountRef)).ConfigureAwait(false);
        Guid id = stored?.BindingId ?? Guid.NewGuid();
        long epoch = Interlocked.Increment(ref s_epoch);
        var binding = new ProviderBinding(id, providerId, accountRef, epoch);

        BindingState state = local.State;
        DateTimeOffset? expiry = local.GrantExpiryUtc;
        string detail = local.Detail;
        if (state is BindingState.None or BindingState.Closed)
        {
            BindingStatus renewed = await provider.RenewBindingAsync(binding, ct).ConfigureAwait(false);
            (state, expiry, detail) = (renewed.State, renewed.GrantExpiryUtc, renewed.Detail);
        }
        if (state is BindingState.None or BindingState.Closed or BindingState.Revoked)
            return new(false, null, state, "the provider did not bind: " + detail);

        long now = NowUtcMs;
        long expiryMs = expiry?.ToUnixTimeMilliseconds() ?? 0;
        bool saved = await db.WriteAsync((db, tx) =>
        {
            if (Volatile.Read(ref s_epoch) != epoch) return false;           // another bind or a sign-out overtook this one
            OfflineStore.SaveBinding(db, tx, binding, state, expiryMs, now);
            OfflineStore.ClearLeases(db, tx);                                  // recovery: no reader survives its process
            return true;
        }).ConfigureAwait(false);
        if (!saved || Volatile.Read(ref s_epoch) != epoch) return new(false, null, state, "overtaken by another bind or a sign-out");

        CancelWork();
        Volatile.Write(ref s_provider, provider);
        Volatile.Write(ref s_binding, binding);
        Log.Info(Category, $"bound provider={providerId} binding={binding.Id} epoch={epoch} state={state}");
        OnBound(binding, provider);
        OnEpisodesBound(binding, provider);
        PublishSoon();
        _ = RecoverAsync(binding, provider);                                   // complete or retry, cleanup, then the owed refreshes
        return new(true, binding, state, detail);
    }

    /// <summary>At start (App.cs): bind again the stored Active binding of each registered provider, so what was downloaded
    /// is the inventory (and the pins) before anyone asks. The provider restores locally first; no network unless it has no
    /// local binding. Nothing stored: nothing binds.</summary>
    internal static async Task RestoreAsync(CancellationToken ct)
    {
        try
        {
            if (s_options is null || Db is not { } db) return;
            OfflineDbFacts facts = await db.Opened.WaitAsync(ct).ConfigureAwait(false);
            if (!facts.Writable || facts.Schema < OfflineStore.Schema || Binding is not null) return;
            foreach (IOfflineProvider provider in s_providers.Values)
            {
                string? account = await db.AskAsync(db =>
                {
                    object? held = db.Bind("SELECT account_ref FROM bindings WHERE provider=$provider AND status='Active' ORDER BY created_utc_ms DESC LIMIT 1;", null)
                        .WithValue("$provider", provider.Id).ExecuteScalar();
                    return held as string;
                }).ConfigureAwait(false);
                if (account is null) continue;
                OfflineBindResult bound = await BindAsync(provider.Id, account, ct).ConfigureAwait(false);
                Log.Info(Category, $"restore provider={provider.Id} ok={bound.Ok} state={bound.State} detail={bound.Detail}");
                if (bound.Ok) return;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or SqliteException)
        {
            Log.Info(Category, "restore: stopped: " + ex.Message);
        }
    }

    /// <summary>Sign-out or an account switch: close admission and raise the epoch at once, cancel the old work (and, through
    /// M3, open sources), then commit the closure before the account's selector and credentials go. Nothing is deleted.</summary>
    internal static async Task UnbindAsync(CancellationToken ct)
    {
        ProviderBinding? old = Interlocked.Exchange(ref s_binding, null);
        IOfflineProvider? provider = Interlocked.Exchange(ref s_provider, null);
        Interlocked.Increment(ref s_epoch);
        CancelWork();
        if (old is null) return;
        OnUnbinding(old);
        OnEpisodesUnbinding(old);
        long now = NowUtcMs;
        if (Db is { } db) await db.WriteAsync((db, tx) => { OfflineStore.CloseBinding(db, tx, old.BindingId, now); return true; }).ConfigureAwait(false);
        if (provider is not null)
        {
            try { await provider.CloseLocalBindingAsync(old, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn(Category, "unbind: the provider's local close failed", ex); }
        }
        Log.Info(Category, $"unbound binding={old.Id}");
        PublishSoon();
    }

    /// <summary>The binding is required: the live one, or a refusal.</summary>
    static ProviderBinding RequireBinding()
        => Binding ?? throw new InvalidOperationException("no offline binding (offline do=bind, or sign in with a provider that offers downloads)");

    /// <summary>Cancelled at every epoch change and at shutdown: a refresh or a plan in flight stops.</summary>
    internal static CancellationToken WorkToken => Volatile.Read(ref s_work).Token;

    static void CancelWork()
    {
        CancellationTokenSource old = Interlocked.Exchange(ref s_work, new CancellationTokenSource());
        try { old.Cancel(); } catch (AggregateException ex) { Log.Warn(Category, "cancel: a callback threw", ex); }
        old.Dispose();
    }

    // ══ the clock (`offline do=clock`) ═══════════════════════════════════════════════════════════════════════════════

    static long s_clockOffsetMs;

    /// <summary>Wall-clock UTC milliseconds plus the inspector's offset: grant expiry, the 24-hour episode rule (M6), the
    /// stamps in offline.db. Never a frame clock.</summary>
    internal static long NowUtcMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Volatile.Read(ref s_clockOffsetMs);

    internal static long ClockOffsetMs => Volatile.Read(ref s_clockOffsetMs);

    /// <summary>`offline do=clock by=+24h`: move the manager's clock forward (or back); <paramref name="reset"/>: real again.
    /// Publishes, so a rule that reads the clock is asked again.</summary>
    internal static void AdvanceClock(long byMs, bool reset = false)
    {
        if (reset) Volatile.Write(ref s_clockOffsetMs, 0);
        else Interlocked.Add(ref s_clockOffsetMs, byMs);
        OnClockChanged();
        PublishSoon();
    }

    // ══ the manager: IOfflineDownloads ═══════════════════════════════════════════════════════════════════════════════

    /// <summary>The host's door (the owner design's IOfflineDownloads).</summary>
    internal static IOfflineDownloads Downloads { get; } = new Manager();

    sealed class Manager : IOfflineDownloads
    {
        public OfflineInventory Current => Offline.Current;

        public async ValueTask SaveAsync(CollectionKey collection, OfflineQuality quality, CancellationToken ct)
        {
            ProviderBinding binding = RequireBinding();
            if (!collection.IsValid || !AcquisitionRequest.IsCarriable(collection.Value)) throw new ArgumentException("not a collection key", nameof(collection));
            string intent = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            long now = NowUtcMs;
            await CommitAsync(binding, "save", (db, tx) =>
            {
                OfflineStore.UpsertCollection(db, tx, binding, collection, quality, intent, now);
                return true;
            }).ConfigureAwait(false);
            Log.Info(Category, $"save {collection} quality={quality}");
            PublishSoon();
            _ = Refresh(collection);                                           // the read runs on; the inventory carries its result
        }

        public async ValueTask RemoveAsync(CollectionKey collection, CancellationToken ct)
        {
            ProviderBinding binding = RequireBinding();
            long now = NowUtcMs;
            int retired = 0;
            await CommitAsync(binding, "remove", (db, tx) =>
            {
                retired = OfflineStore.DeleteCollection(db, tx, binding, collection, now);
                return true;
            }).ConfigureAwait(false);
            Log.Info(Category, $"remove {collection} retired={retired}");
            Removed(binding, collection, retired);
            PublishSoon();
        }

        public async ValueTask SetPausedAsync(CollectionKey collection, bool paused, CancellationToken ct)
        {
            ProviderBinding binding = RequireBinding();
            await CommitAsync(binding, "pause", (db, tx) => OfflineStore.SetPaused(db, tx, binding, collection, paused)).ConfigureAwait(false);
            PausedChanged(binding, collection, paused);
            PublishSoon();
        }

        public async ValueTask RetryAsync(CollectionKey collection, CancellationToken ct)
        {
            ProviderBinding binding = RequireBinding();
            await CommitAsync(binding, "retry", (db, tx) => OfflineStore.RequestRefresh(db, tx, binding, collection)).ConfigureAwait(false);
            Retried(binding, collection);
            PublishSoon();
            _ = Refresh(collection);
        }

        public IAsyncEnumerable<OfflineInventory> WatchAsync(CancellationToken ct) => Watch(ct);
    }

    /// <summary>One intent write under the live epoch, checked before the transaction and inside it. Throws when the binding
    /// went stale, the file refused the write, or the job rolled back (a collection that is not saved).</summary>
    static async Task CommitAsync(ProviderBinding binding, string what, Func<OfflineDb, SqliteTransaction, bool> change)
    {
        if (Db is not { } db) throw new InvalidOperationException("offline.db is not open");
        if (!IsLive(binding)) throw new InvalidOperationException(what + ": the binding changed");
        bool committed = await db.WriteAsync((db, tx) => IsLive(binding) && change(db, tx)).ConfigureAwait(false);
        if (!committed) throw new InvalidOperationException(what + ": not committed (not saved, stale binding, or offline.db refused it)");
    }

    // ══ the inventory ════════════════════════════════════════════════════════════════════════════════════════════════

    static OfflineInventory s_current = OfflineInventory.Empty;
    static long s_version;
    static int s_publishQueued;
    static readonly List<Channel<OfflineInventory>> s_watchers = [];

    /// <summary>Any thread: the last published inventory.</summary>
    internal static OfflineInventory Current => Volatile.Read(ref s_current);

    /// <summary>UI thread: the inventory, replaced as a whole after each committed change. Bind it; never read it in Render.</summary>
    internal static readonly Signal<OfflineInventory> Inventory = new(OfflineInventory.Empty);

    /// <summary>UI thread: bumped once per published inventory (the one effect a surface keys on).</summary>
    public static readonly Signal<int> Version = new(0);

    /// <summary>Load the binding's committed inventory on the db thread and publish it (coalesced: one load queued at most).
    /// Any thread.</summary>
    internal static void PublishSoon()
    {
        if (Db is not { } db) return;
        if (Interlocked.Exchange(ref s_publishQueued, 1) == 1) return;
        if (!db.Post(static (db, _) => LoadAndPublish(db))) Volatile.Write(ref s_publishQueued, 0);
    }

    /// <summary>Wait until a publish queued before this call has landed (the inspector's replies). Never the UI thread of a
    /// window.</summary>
    internal static bool FlushPublish(int timeoutMs) => Db is not { } db || db.Flush(timeoutMs);

    static void LoadAndPublish(OfflineDb db)
    {
        Volatile.Write(ref s_publishQueued, 0);
        if (db.Facts.Status is OfflineDbStatus.TooNew or OfflineDbStatus.Failed)
        {
            Store.DiskPinsUnavailable();                                       // it cannot say what is downloaded: the sweep evicts nothing
            return;
        }
        ProviderBinding? binding = Binding;
        OfflineInventory inventory;
        try { inventory = OfflineStore.LoadInventory(db, binding, Interlocked.Increment(ref s_version)); }
        catch (Exception ex)
        {
            Log.Warn(Category, "inventory: the load failed; the last one stands", ex);
            return;
        }
        if (binding is not null && !IsLive(binding)) return;                  // a newer binding publishes its own
        Volatile.Write(ref s_current, inventory);
        lock (s_watchers) foreach (Channel<OfflineInventory> w in s_watchers) w.Writer.TryWrite(inventory);
        IReadOnlyList<string>? downloads = FeedConsumers(inventory, binding is not null, out bool postDownloads);
        Post(() =>
        {
            if (Inventory.Peek().Version > inventory.Version) return;         // an older load posted late
            Inventory.Value = inventory;
            Version.Value = Version.Peek() + 1;
            if (postDownloads) PostDownloadsOnce(downloads, inventory.Version);
        });
    }

    // ══ the inventory's consumers: the metadata store's downloads tier, Home's "Your downloads" ═════════════════════

    // Db thread only (LoadAndPublish): what was last handed to each consumer. Null: nothing yet, so the first publish posts.
    static string? s_pinsKey;
    static string? s_downloadsKey;
    const string Unbound = "(unbound)";
    // UI thread only: the version of the last list Home got.
    static long s_downloadsPosted;

    /// <summary>Db thread, after each load: post the downloaded set to the store when it changed (its generation is the
    /// inventory's version, which rises at every publish), and say what Home gets: <paramref name="post"/> false when its
    /// list did not change; a null list withdraws "Your downloads" (nothing bound).</summary>
    static IReadOnlyList<string>? FeedConsumers(OfflineInventory inventory, bool bound, out bool post)
    {
        // Pinned: every saved collection (its page is what opens offline) and every item with a Ready asset.
        var pins = new HashSet<string>(StringComparer.Ordinal);
        foreach (OfflineCollection c in inventory.Collections)
        {
            pins.Add(c.Key.Value);
            if (LinkedUriOf(c.Key.Value) is { } linked) pins.Add(linked);       // a developer link (offline do=link)
        }
        foreach (KeyValuePair<string, OfflineItem> item in inventory.Items)
            if (item.Value.State == AssetState.Ready)
            {
                pins.Add(item.Key);
                if (LinkedUriOf(item.Key) is { } row) pins.Add(row);
            }
        var sorted = new List<string>(pins);
        sorted.Sort(StringComparer.Ordinal);
        string pinsKey = string.Join('\n', sorted);
        if (!string.Equals(pinsKey, s_pinsKey, StringComparison.Ordinal))
        {
            s_pinsKey = pinsKey;
            Store.SetDiskPins(Math.Max(1, inventory.Version), pins);
        }

        if (!bound)
        {
            post = !string.Equals(s_downloadsKey, Unbound, StringComparison.Ordinal);
            s_downloadsKey = Unbound;
            return null;
        }
        // Home: the collections with something on disk, newest saved first.
        var list = new List<string>();
        for (int i = inventory.Collections.Count - 1; i >= 0; i--)
        {
            OfflineCollection c = inventory.Collections[i];
            if (c.Ready > 0) list.Add(c.Key.Value);
        }
        string listKey = string.Join('\n', list);
        post = !string.Equals(listKey, s_downloadsKey, StringComparison.Ordinal);
        s_downloadsKey = listKey;
        return list;
    }

    /// <summary>UI thread: hand Home its list (null withdraws "Your downloads"), never an older one after a newer.</summary>
    static void PostDownloadsOnce(IReadOnlyList<string>? uris, long version)
    {
        if (version < s_downloadsPosted) return;
        s_downloadsPosted = version;
        HomeUi.LocalFeed.PostDownloads(uris);
    }

    /// <summary>The current inventory, then each new one (a slow reader sees the newest, never a backlog).</summary>
    static async IAsyncEnumerable<OfflineInventory> Watch([EnumeratorCancellation] CancellationToken ct)
    {
        var channel = Channel.CreateBounded<OfflineInventory>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false,
        });
        lock (s_watchers) s_watchers.Add(channel);
        try
        {
            yield return Current;
            while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                while (channel.Reader.TryRead(out OfflineInventory? next)) yield return next;
        }
        finally
        {
            lock (s_watchers) s_watchers.Remove(channel);
        }
    }

    // ══ the seams of the later packages (no implementation: the call compiles away) ══════════════════════════════════

    /// <summary>M3: recovery under a new binding (the playback admission). M2's recovery is <see cref="RecoverAsync"/>.</summary>
    static partial void OnBound(ProviderBinding binding, IOfflineProvider provider);
    /// <summary>M3: close admission, cancel active and prepared sources of the old binding.</summary>
    static partial void OnUnbinding(ProviderBinding old);
    /// <summary>M6: the clock moved (`offline do=clock`).</summary>
    static partial void OnClockChanged();
    /// <summary>M6: bound (app start or a bind): the new-episode policy loads its record and runs its start pass.</summary>
    static partial void OnEpisodesBound(ProviderBinding binding, IOfflineProvider provider);
    /// <summary>M6: the binding goes; the policy's record is the old binding's.</summary>
    static partial void OnEpisodesUnbinding(ProviderBinding old);
}
