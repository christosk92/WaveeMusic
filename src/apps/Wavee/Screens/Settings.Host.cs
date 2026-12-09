// ── Screens/Settings.Host.cs ───────────────────────────────────────────────────────────────────────────────────────
// the settings page's side effects: the spotify: scheme association, Explorer, the data-folder census, the clears, the
// audio-cache relocation (the two-dialog flow), the download location (the same two dialogs, then the engine's root move), the factory reset, the notices file, the diagnostics copy, and the
// cross-owner seams they need (the engine-free Storage/About decisions are Settings.cs §10)
//
// Role: SHELL
// Owner: R
// Wave: 6
// Budget: 700 lines
// Spec: ch 27 §9.3, §1.2 (`Settings.Host`: StorageCensus / MetadataCensus / DeleteOldLogs / ClearAudioBodies /
// ClearLicenseKeys / ClearMetadata / FactoryReset / RelocateCache / OpenFolder); ch 27 §7 (the toast inventory), W20, W27
//
// Every side effect lives here, off the UI thread where it touches the disk; the structure's Settings view
// (`Themes\Classic\Structure\Views\Screens\ClassicSettings*.cs`) only calls in and the answer is posted back through the page's poster.

using System.Globalization;
using System.Runtime.InteropServices;
using FluentGpu;
using FluentGpu.Controls;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Rhi.D3D12;
using FluentGpu.Signals;
using FluentGpu.WindowsApi.Activation;
using FluentGpu.WindowsApi.Packaging;
using Wavee.Sdk.Streams;
using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class Settings
{
    // ══ 1. SHARED ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Apply the <c>spotify:</c> association AT THE TOGGLE, in both directions (0.2.9
    /// <c>DeepLink.SyncSpotifySchemeRegistration</c>). UNPACKAGED ONLY: a packaged build's manifest owns its protocols.
    /// Fail-soft (logged).</summary>
    internal static void SyncSpotifyScheme(bool on)
    {
        try
        {
            if (PackageIdentity.IsPackaged || Environment.ProcessPath is not { Length: > 0 } exe) return;
            if (on) ProtocolRegistrar.RegisterProtocol("spotify", exe, "Wavee");
            else ProtocolRegistrar.UnregisterProtocol("spotify");
        }
        catch (Exception ex)
        {
            Log.Warn("settings", "spotify: protocol registration failed", ex);
        }
    }

    /// <summary>Reveal a folder (or a file's folder) in Explorer. Best-effort: a missing path or Explorer never throws
    /// into the UI.</summary>
    internal static void OpenFolder(string path)
    {
        try
        {
            if (!Directory.Exists(path)) path = Path.GetDirectoryName(path) ?? path;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + path + "\"")
            {
                UseShellExecute = false,
            })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn("settings", "could not open folder " + path, ex);
        }
    }


    /// <summary>The stored fullscreen-stage face (already migrated by Prefs.Stage) as its index in the combo's list (the gallery's order).</summary>
    internal static int VisualizerIndex() => Math.Max(0, Visualizer.Catalog.IndexOf((Visualizer.Kind)Prefs.Stage.Visualizer()));

    // ══ 2. THE SEAMS (null = the chapter's honest absent state, never a throw) ══════════════════════════════════════

    /// <summary><c>Playback.Audio.SetNormalization</c>, assigned at boot (G-132, V-PA27): the three normalization rows (the toggle,
    /// the mode, album mode) each persist and then call it, and it re-ramps the playing voices to the new setting within 50 ms.
    /// Null → the key is still written and the next open reads it.</summary>
    public static Action? ApplyNormalization;

    /// <summary>The entities/store owner assigns (G3): the cache-tier census, called OFF the UI thread. Null (or a null
    /// answer) → the Metadata-cache row keeps its generic description.</summary>
    public static Func<MetadataCacheSnapshot?>? MetadataStats;

    /// <summary>Wired in <c>App.cs</c> to <c>Store.DropCatalog</c> (D1): drops the cache TIER of the store file — the
    /// catalog rows, palettes and non-library edges — while the library relations and the pending-intent journal are
    /// kept. Called OFF the UI thread; a no-op if the store never opened (--fake). Null would disable "Clear metadata
    /// cache", but after D1 it never is.</summary>
    public static Action? ClearMetadataCache;

    /// <summary>Wired in <c>App.cs</c> to <c>Spotify.Audio.KeyStore.Count</c> (G-123, G-220): how many license keys the
    /// audio path keeps on disk, called OFF the UI thread. Null (the store is off, detached or broken — it answers null
    /// itself) → the row shows its generic sub and its size only.</summary>
    public static Func<int?>? LicenseKeyCount;

    /// <summary>Wired in <c>App.cs</c> to <c>Spotify.Audio.KeyStore.Clear</c> (G-123, G-272): forget every saved license
    /// key of every account — the session map, the queued writes and the <c>audiokeys.db</c> file set, safely while a
    /// track plays. Called OFF the UI thread; the store owns the file, so nothing here deletes it. Null → nothing to
    /// clear (the toast still shows).</summary>
    public static Action? ClearLicenseKeys;

    /// <summary>The "Wavee right now" block as text — the last receipts tick, for the diagnostics copy (0.2.9
    /// <c>WaveeNowReceipts.LastCopyText</c>). "" until the About tab has ticked once.</summary>
    public static string ReceiptsText { get; private set; } = "";

    /// <summary>One tick of the About "Wavee right now" block: the nine values the receipts card shows.</summary>
    public sealed record ReceiptsSample(string Gpu, string WorkingSet, string Managed, string Uptime, string Fps, string Zoom,
        string GpuAssets, string AppExclusive, string Detail);

    /// <summary>Read the process, the GPU and the frame counter ONCE (the card calls it from a 5 000 ms interval, never from a
    /// render) and keep the block's text for the diagnostics copy.</summary>
    public static ReceiptsSample SampleReceipts()
    {
        using var proc = System.Diagnostics.Process.GetCurrentProcess();   // StartTime only (GetProcessTimes on its handle)
        long ws = Environment.WorkingSet;   // GetProcessMemoryInfo; Process.WorkingSet64 snapshots every process on the machine
        var tier = ReceiptsTier(GpuProfile.Tier);
        var snap = D3D12Device.LastVideoMemory;

        string gpu = ReceiptsGpuLine();
        string workingSet = Receipts.Mb(ws);
        string managed = Receipts.Mb(GC.GetTotalMemory(forceFullCollection: false));
        string uptime = Receipts.Uptime(DateTime.Now - proc.StartTime);
        string fps = Receipts.Fps(Diagnostics.Probe.Host?.LastStats.Fps ?? 0);
        // The tick is plenty for a receipt (a fresh Ctrl+= shows within 5 s) — no zoom subscription to unhook.
        string zoom = ZoomLadder.Percent(FluentApp.Zoom).ToString(CultureInfo.InvariantCulture) + "%";

        string gpuAssets, appExcl, detail;
        if (!snap.Valid)
        {
            gpuAssets = "— (no Present yet)";
            appExcl = Receipts.Dash;
            detail = "GPU video-memory snapshot publishes on the render thread after the first Present.";
        }
        else
        {
            bool shared = Receipts.IsSharedIgpu(tier, snap.LocalCurrentUsage, snap.NonLocalCurrentUsage);
            gpuAssets = Receipts.Mb((long)snap.LocalCurrentUsage) + " local  ·  " + Receipts.Mb((long)snap.NonLocalCurrentUsage) + " non-local";
            appExcl = Receipts.Mb(Receipts.AppExclusive(ws, shared, snap.LocalCurrentUsage, snap.NonLocalCurrentUsage))
                + "  (" + (shared ? "shared / iGPU" : "discrete") + ")";
            var c = CultureInfo.InvariantCulture;
            detail = "Local budget " + Receipts.Mb((long)snap.LocalBudget) + "  ·  non-local budget " + Receipts.Mb((long)snap.NonLocalBudget)
                + "  ·  tracked D3D12 " + Receipts.Mb(snap.TrackedResourceBytes) + " (" + snap.TrackedResourceCount.ToString(c) + ")"
                + "  ·  atlas " + snap.AtlasImages.ToString(c) + "/" + snap.AtlasPages.ToString(c)
                + "  ·  glyphs " + snap.CachedGlyphs.ToString(c) + ". App excl. GPU ≈ working set − "
                + (shared ? "LOCAL (UMA/shared)" : "NON_LOCAL (system-memory overlap)") + ".";
        }

        ReceiptsText = "Working set: " + workingSet + "\nManaged heap: " + managed + "\nUptime: " + uptime
            + "\nFPS: " + fps + "\nZoom: " + zoom + "\nGPU assets: " + gpuAssets
            + "\nApp memory excl. GPU assets: " + appExcl + "\n" + detail;
        return new ReceiptsSample(gpu, workingSet, managed, uptime, fps, zoom, gpuAssets, appExcl, detail);
    }

    // ══ 3. PATHS (every one 0.2.9's, rooted at the profile) ════════════════════════════════════════════════════════

    internal static string AudioCacheDirectory()
        => ChunkDiskCache.ResolveDirectory(Platform.Settings.Get(Platform.Keys.AudioBodyCacheBasePath), Spotify.Audio.DiskCache.DefaultDirectory());

    /// <summary>The audio-body cache's folder as the cache itself reports it (else the resolved setting): what the Storage rows show and open.</summary>
    internal static string AudioCacheFolder() => s_audioStatus?.Directory ?? AudioCacheDirectory();

    internal static string RuntimeDirectory() => Path.Combine(Platform.LocalFolder, "playplay");

    internal static string ImageCacheDirectory() => Path.Combine(Platform.LocalFolder, "cache", "images");

    static long FileBytes(string path)
    {
        try { var fi = new FileInfo(path); return fi.Exists ? fi.Length : 0; }
        catch { return 0; }
    }

    static long TreeBytes(string dir)
    {
        long total = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) total += FileBytes(f);
        }
        catch { }
        return total;
    }

    // ══ 4. THE CENSUS (NotStarted → Loading → Ready | Failed) ══════════════════════════════════════════════════════

    static readonly Signal<StorageLoadPhase> s_storageLoad = new(StorageLoadPhase.NotStarted);
    static StorageSnapshot? s_storage;
    static string? s_storageError;
    static AudioBodyCacheStatus? s_audioStatus;
    static int? s_keyCount;
    static MetadataCacheSnapshot? s_metaStats;
    static bool s_recount;

    /// <summary>Page mount: a fresh mount censuses again on its first Storage visit (0.2.9's per-instance phase). A census already
    /// running is left to finish.</summary>
    static void SeedCensus()
    {
        if (s_storageLoad.Peek() != StorageLoadPhase.Loading) s_storageLoad.Value = StorageLoadPhase.NotStarted;
    }

    /// <summary>The tab changed: the first visit to Storage starts the census.</summary>
    static void EnterStorage(bool active)
    {
        if (active && s_storageLoad.Peek() == StorageLoadPhase.NotStarted) RefreshStorage();
    }

    /// <summary>The AI models bytes of the last census (0 before one lands): what enables the row's Remove, so it agrees with the size shown.</summary>
    internal static long CensusAiModelsBytes => s_storage?.AiModels ?? 0;

    /// <summary>The census as the props carry it. Read from the host's render, so a census that lands re-renders the page (the
    /// phase is a signal; the rest is posted with it).</summary>
    static SettingsStorageProps StorageFacts()
        => new(s_storageLoad.Value, s_storage, s_storageError, s_audioStatus, s_keyCount, s_metaStats, AudioCacheFolder());

    /// <summary>Start (or queue) a census. A clear that lands while one is running re-runs it when it finishes, so the
    /// bar never keeps pre-clear numbers (parity 48b). The row cards render throughout; only their sizes wait.</summary>
    internal static void RefreshStorage()
    {
        if (s_storageLoad.Peek() == StorageLoadPhase.Loading) { s_recount = true; return; }
        s_storage = null;
        s_storageError = null;
        s_storageLoad.Value = StorageLoadPhase.Loading;
        var post = s_post;
        _ = Task.Run(() =>
        {
            StorageSnapshot? snap = null;
            AudioBodyCacheStatus? status = null;
            int? keys = null;
            MetadataCacheSnapshot? meta = null;
            string? error = null;
            try { snap = StorageCensus(out status); }
            catch (Exception ex) { error = ex.Message; Log.Warn("settings", "storage census failed", ex); }
            try { keys = LicenseKeyCount?.Invoke(); } catch (Exception ex) { Log.Warn("settings", "license key count failed", ex); }
            try { meta = MetadataStats?.Invoke(); } catch (Exception ex) { Log.Warn("settings", "metadata cache stats failed", ex); }
            post(() =>
            {
                s_storage = snap;
                s_storageError = error;
                s_audioStatus = status;
                s_keyCount = keys;
                s_metaStats = meta;
                s_storageLoad.Value = snap is null ? StorageLoadPhase.Failed : StorageLoadPhase.Ready;
                if (s_recount) { s_recount = false; RefreshStorage(); }
            });
        });
    }

    /// <summary>0.2.9 `ComputeStorage`, over the 0.3 profile paths. The audio bytes are the cache's own measurement when
    /// the cache exists (the same number the budget meter reads), else the directory size.</summary>
    static StorageSnapshot StorageCensus(out AudioBodyCacheStatus? status)
    {
        string root = Platform.LocalFolder;
        long library = 0, logs = 0;
        int logFiles = 0;
        // Every "library.*" file: the current schema-named set, a not-yet-reaped legacy library.db* set, and any
        // ".dead-*" leftovers a rename-first Delete could not clean up yet — all are bytes the cache occupies.
        try { foreach (string f in Directory.EnumerateFiles(root, "library.*")) library += FileBytes(f); }
        catch { }
        // Only the app log (daily files, size rolls, legacy rolls): the CSV captures and legacy crash txt that also sit in
        // logs\ are not what "Delete old logs" removes, so counting them made the row's "N files" a number it could not clear.
        try
        {
            string logBase = AppLogBase();
            if (Directory.Exists(Platform.LogFolder))
                foreach (string f in LogFileNames.AppLogs(Directory.EnumerateFiles(Platform.LogFolder, LogFileNames.Glob(logBase)), logBase))
                { logs += FileBytes(f); logFiles++; }
        }
        catch { }
        status = null;
        try { status = Spotify.Audio.DiskCache.Shared?.Status(); }
        catch (Exception ex) { Log.Warn("settings", "audio cache status failed", ex); }

        long runtime = TreeBytes(RuntimeDirectory());
        long store = FileBytes(Platform.StorePath) + TreeBytes(Path.Combine(root, "WaveeMusic"));
        long audio = status?.Bytes ?? TreeBytes(AudioCacheDirectory());
        long keys = Spotify.Audio.KeyStore.DiskBytes();      // the whole WAL set, not just the main file
        long images = TreeBytes(ImageCacheDirectory());
        // The AI lyrics folder whole: what the card's (and this tab's) Remove deletes, so the row frees what it says.
        long ai = TreeBytes(AiLyrics.Root);
        int aiLanguages = ai > 0 ? AiLanguagesInstalled() : 0;
        long other = OtherAppDataBytes(root, logs, images);
        return new StorageSnapshot(library, runtime, logs, logFiles, store, audio, keys, images, ai, aiLanguages, other,
            library + runtime + logs + store + audio + keys + images + ai + other);
    }

    /// <summary>The aligner languages whose every file is verified and in place (the pack's own test, <see cref="AiLyrics.Pack.Missing"/>).</summary>
    static int AiLanguagesInstalled()
    {
        int n = 0;
        try
        {
            foreach (var (_, files) in AiLyrics.PackManifest.Embedded.Languages)
                if (AiLyrics.Pack.Missing(files).Count == 0) n++;
        }
        catch (Exception ex) { Log.Warn("settings", "AI language census failed", ex); }
        return n;
    }

    /// <summary>What else the app writes under the profile and no other category counts: the lyrics cache (lyrics\, at most
    /// 50 MB), the crash reports and diagnostic captures beside the app logs (logs\ minus the app logs; crash bundles are
    /// capped at 200 MB), the other caches (cache\ minus the image cache: What's new, podcast transcripts, cover uploads)
    /// and the modules (modules\, modules-data\). The two differences are floored at 0: they are read at two instants.</summary>
    static long OtherAppDataBytes(string root, long appLogs, long images)
        => TreeBytes(Path.Combine(root, "lyrics"))
           + Math.Max(0, TreeBytes(Platform.LogFolder) - appLogs)
           + Math.Max(0, TreeBytes(Path.Combine(root, "cache")) - images)
           + TreeBytes(Path.Combine(root, "modules")) + TreeBytes(Path.Combine(root, "modules-data"));

    /// <summary>After a budget write: trim to the new policy (the cache re-reads the settings on every operation) and
    /// re-read its status, off the UI thread — the meter and the reserve line follow without a full census.</summary>
    internal static void RefreshAudioStatus()
    {
        var post = s_post;
        _ = Task.Run(() =>
        {
            AudioBodyCacheStatus? status = null;
            try
            {
                if (Spotify.Audio.DiskCache.Shared is { } cache) { cache.Trim(); status = cache.Status(); }
            }
            catch (Exception ex) { Log.Warn("settings", "audio cache trim failed", ex); }
            post(() => { s_audioStatus = status; Bump(); });
        });
    }

    // ══ 5. THE CLEARS (N11: each is behind ConfirmThen; each toasts; the storage ones re-run the census) ════════════

    /// <summary>The app-log base path (<c>...\logs\wavee.log</c>) the census and the sweep derive file names from —
    /// the writer's own when the log is configured, else where Boot would put it.</summary>
    static string AppLogBase() => Log.BasePath ?? Path.Combine(Platform.LogFolder, "wavee.log");

    /// <summary>Deletes every app log EXCEPT the file Wavee is writing to right now (today's <c>wavee-yyyyMMdd.log</c>):
    /// earlier days, the size rolls and the legacy rolls (<see cref="LogFileNames.SweepTargets"/>). Crash reports, CSV
    /// captures and other files in <c>logs\</c> are not app logs and stay. Toasts even when there was nothing to delete
    /// (parity 48a). Until 2026-10-02 the sweep matched <c>wavee-*.log</c> and so deleted the live daily file too.</summary>
    internal static void DeleteOldLogs()
    {
        var post = s_post;
        _ = Task.Run(() =>
        {
            int deleted = 0;
            try
            {
                if (Directory.Exists(Platform.LogFolder))
                {
                    string logBase = AppLogBase();
                    foreach (string f in LogFileNames.SweepTargets(Directory.EnumerateFiles(Platform.LogFolder, LogFileNames.Glob(logBase)),
                                 logBase, DateOnly.FromDateTime(DateTime.Now)))
                    {
                        try { File.Delete(f); deleted++; }
                        catch (Exception ex) { Log.Warn("settings", "could not delete " + f, ex); }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("settings", "old log sweep failed", ex); }
            post(() =>
            {
                Notify.Say(deleted > 0
                    ? Loc.Format("settings.storage.oldLogsDeleted", ("count", deleted))
                    : Loc.Get(Strings.Settings.Storage.NoOldLogsDeleted), InfoBarSeverity.Success);
                RefreshStorage();
            });
        });
    }

    internal static void ClearAudioBodies()
        => ClearThenRecount(static () => Spotify.Audio.DiskCache.Shared?.ClearAll(), Strings.Settings.Storage.AudioCacheCleared);

    internal static void ClearSavedKeys() => ClearThenRecount(static () => ClearLicenseKeys?.Invoke(), Strings.Settings.Storage.LicenseKeysCleared);

    internal static void ClearMetadata() => ClearThenRecount(static () => ClearMetadataCache?.Invoke(), Strings.Settings.Storage.MetadataCleared);

    /// <summary>The AI models row's Remove: the AI lyrics card's own verb (<see cref="AiLyrics.RemoveFiles"/>), never a second
    /// deleter. It cancels the running job and any download, unloads the NPU sessions and deletes the folder on the AI worker
    /// after that unload, so no session still maps a file; a runtime DLL this process loaded goes at the next start (the
    /// toast says so). The card falls back to its download state, so the models download again on demand. UI thread.</summary>
    internal static void RemoveAiModels()
        => AiLyrics.RemoveFiles(static deferred =>
        {
            Notify.Say(Loc.Get(deferred ? Strings.Settings.Lyrics.Ai.RemoveDeferred : Strings.Settings.Storage.AiModelsRemoved),
                deferred ? InfoBarSeverity.Informational : InfoBarSeverity.Success);
            RefreshStorage();
        });

    static void ClearThenRecount(Action work, string toastKey)
    {
        var post = s_post;
        _ = Task.Run(() =>
        {
            try { work(); }
            catch (Exception ex) { Log.Warn("settings", "storage clear failed (" + toastKey + ")", ex); }
            post(() =>
            {
                Notify.Say(Loc.Get(toastKey), InfoBarSeverity.Success);
                RefreshStorage();
            });
        });
    }

    // ══ 6. THE CACHE RELOCATION (W27: dialog 1 → Move | Start empty → dialog 2) ═══════════════════════════════════

    internal static void PickCacheLocation()
    {
        // The folder dialog runs on its own thread (Pickers, #155); dialog 1 opens when it answers, UI thread.
        Pickers.Pick(PickerRequest.Folder(Loc.Get(Strings.Settings.Storage.ChooseCacheFolder)),
            done: picked => { if (!string.IsNullOrWhiteSpace(picked)) OfferRelocation(picked); },
            failed: ex => Log.Warn("settings", "cache folder picker failed", ex));
    }

    /// <summary>Dialog 1. <paramref name="newBase"/> is the PARENT the cache owns a child under; "" = the default root.
    /// "Move existing" is the default button (a move loses nothing).</summary>
    internal static void OfferRelocation(string newBase)
    {
        if (s_overlay is not { } overlay || Spotify.Audio.DiskCache.Shared is null) return;
        ContentDialog.Show(overlay, d =>
        {
            d.Title = Loc.Get(Strings.Settings.Storage.MoveCacheTitle);
            d.Message = Loc.Get(Strings.Settings.Storage.MoveCacheBody);
            d.PrimaryText = Loc.Get(Strings.Settings.Storage.MoveExisting);
            d.SecondaryText = Loc.Get(Strings.Settings.Storage.StartEmpty);
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            d.DefaultButton = ContentDialog.DefaultBtn.Primary;
            d.PrimaryClick = () => BeginRelocation(newBase, AudioCacheRelocationMode.Move);
            OverlayFit.Dialog(d, Controls.DialogWidthWide);   // three buttons: the engine's own implicit width
            // Posted: the second dialog opens after the first has finished closing.
            d.SecondaryClick = () => s_post(() => OfferStartEmpty(newBase));
        });
    }

    /// <summary>Dialog 2 — what happens to the old cache (0.2.9 leaves its default button unset: Primary).</summary>
    static void OfferStartEmpty(string newBase)
    {
        if (s_overlay is not { } overlay) return;
        ContentDialog.Show(overlay, d =>
        {
            d.Title = Loc.Get(Strings.Settings.Storage.OldCacheTitle);
            d.Message = Loc.Get(Strings.Settings.Storage.OldCacheBody);
            d.PrimaryText = Loc.Get(Strings.Settings.Storage.DeleteOldCache);
            d.SecondaryText = Loc.Get(Strings.Settings.Storage.LeaveOldCache);
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            d.PrimaryClick = () => BeginRelocation(newBase, AudioCacheRelocationMode.StartEmptyDeleteOld);
            d.SecondaryClick = () => BeginRelocation(newBase, AudioCacheRelocationMode.StartEmptyKeepOld);
            OverlayFit.Dialog(d, Controls.DialogWidthWide);
        });
    }

    /// <summary>The cache prepares the new owned root FIRST; the base path is persisted only after it succeeds.</summary>
    static void BeginRelocation(string newBase, AudioCacheRelocationMode mode)
    {
        var post = s_post;
        _ = Task.Run(async () =>
        {
            bool ok = false;
            try
            {
                if (Spotify.Audio.DiskCache.Shared is { } cache)
                    ok = await cache.PrepareRelocationAsync(newBase, mode).ConfigureAwait(false);
            }
            catch (Exception ex) { Log.Warn("settings", "audio cache relocation failed", ex); }
            post(() =>
            {
                if (!ok)
                {
                    Notify.Say(Loc.Get(Strings.Settings.Storage.CacheLocationFailed), InfoBarSeverity.Error);
                    return;
                }
                Platform.Settings.Set(Platform.Keys.AudioBodyCacheBasePath, newBase);
                Notify.Say(Loc.Get(Strings.Settings.Storage.CacheLocationChanged), InfoBarSeverity.Success);
                RefreshStorage();
                Bump();
            });
        });
    }

    // ══ 6b. THE DOWNLOAD LOCATION (transfer plan §12.4, §8.4: the cache's two dialogs, then the engine's root move) ═══
    //
    // The picked folder IS the download root. The move is the engine's resumable job (Transfers.MoveRoot): it parks the root's
    // rows, copies, verifies and swaps, and writes `Platform.Keys.DownloadsBasePath` after its swap, so a failed move leaves the
    // old folder in charge and the key unchanged. The rows show "Moving files" meanwhile; the caption follows the live root.

    /// <summary>The engine's id of the offline download root (the one root registered Movable).</summary>
    internal const string DownloadsRootId = "media";

    /// <summary>Where downloads go when <see cref="Platform.Keys.DownloadsBasePath"/> is "".</summary>
    internal static string DownloadsDefaultFolder() => Path.Combine(Platform.LocalFolder, "Offline", "media");

    /// <summary>The download root's folder: the engine's live path once the root is registered, else the setting resolved.</summary>
    internal static string DownloadsFolder()
    {
        string live = Transfers.RootPath(DownloadsRootId);
        if (live.Length > 0) return live;
        string stored = Platform.Settings.Get(Platform.Keys.DownloadsBasePath);
        return stored.Length > 0 ? stored : DownloadsDefaultFolder();
    }

    internal static void PickDownloadsLocation()
    {
        Pickers.Pick(PickerRequest.Folder(Loc.Get(Strings.Settings.Downloads.PickTitle)),
            done: picked => { if (!string.IsNullOrWhiteSpace(picked)) OfferDownloadsRelocation(picked); },
            failed: ex => Log.Warn("settings", "downloads folder picker failed", ex));
    }

    /// <summary>Dialog 1. <paramref name="newRoot"/> is the new download folder; "" = the default. "Move existing" is the default
    /// button (a move loses nothing). Picking the folder already in use asks nothing.</summary>
    internal static void OfferDownloadsRelocation(string newRoot)
    {
        if (s_overlay is not { } overlay) return;
        string target = newRoot.Length == 0 ? DownloadsDefaultFolder() : newRoot;
        if (SameFolder(target, DownloadsFolder())) return;
        ContentDialog.Show(overlay, d =>
        {
            d.Title = Loc.Get(Strings.Settings.Downloads.MoveTitle);
            d.Message = Loc.Get(Strings.Settings.Downloads.MoveBody);
            d.PrimaryText = Loc.Get(Strings.Settings.Storage.MoveExisting);
            d.SecondaryText = Loc.Get(Strings.Settings.Storage.StartEmpty);
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            d.DefaultButton = ContentDialog.DefaultBtn.Primary;
            d.PrimaryClick = () => BeginDownloadsMove(target, RootMoveMode.Move);
            OverlayFit.Dialog(d, Controls.DialogWidthWide);   // three buttons: the engine's own implicit width
            // Posted: the second dialog opens after the first has finished closing.
            d.SecondaryClick = () => s_post(() => OfferDownloadsStartEmpty(target));
        });
    }

    /// <summary>Dialog 2: what happens to the downloads in the old folder.</summary>
    static void OfferDownloadsStartEmpty(string target)
    {
        if (s_overlay is not { } overlay) return;
        ContentDialog.Show(overlay, d =>
        {
            d.Title = Loc.Get(Strings.Settings.Downloads.OldTitle);
            d.Message = Loc.Get(Strings.Settings.Downloads.OldBody);
            d.PrimaryText = Loc.Get(Strings.Settings.Downloads.DeleteOld);
            d.SecondaryText = Loc.Get(Strings.Settings.Downloads.LeaveOld);
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            d.PrimaryClick = () => BeginDownloadsMove(target, RootMoveMode.StartEmptyDeleteOld);
            d.SecondaryClick = () => BeginDownloadsMove(target, RootMoveMode.StartEmptyKeepOld);
            OverlayFit.Dialog(d, Controls.DialogWidthWide);
        });
    }

    /// <summary>One command into the engine's inbox; the job reports through the board (the rows' Moving chip, then the new root).</summary>
    static void BeginDownloadsMove(string target, RootMoveMode mode)
    {
        Transfers.MoveRoot(DownloadsRootId, target, mode);
        Notify.Say(Strings.Settings.Downloads.Moving(target));
        Bump();
    }

    static bool SameFolder(string a, string b)
    {
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    // ══ 7. THE FACTORY RESET (G-094 R half; the wipe itself is owner S's `Platform.HostApplyFactoryReset`) ════════

    /// <summary>After the confirm: arm the reset (a custom audio-cache root rides as an extra root — it can live outside
    /// the profile), spawn the restart broker and end this process. The credential blob lives in store.json inside the
    /// profile, so the next launch's wipe signs the user out.</summary>
    internal static void RequestFactoryReset()
    {
        try
        {
            string[]? extra = Platform.Settings.Get(Platform.Keys.AudioBodyCacheBasePath).Length > 0 ? [AudioCacheDirectory()] : null;
            Platform.RequestFactoryResetAndRelaunch(extra);
        }
        catch (Exception ex)
        {
            Log.Error("settings", "factory reset could not be armed", ex);
            Notify.Say(Loc.Get("settings.storage.factoryResetFailed"), InfoBarSeverity.Error);
        }
    }

    // ══ 8. ABOUT: THE NOTICES FILE, THE DIAGNOSTICS COPY, THE IDENTITY STRINGS ═══════════════════════════════════

    internal const string SpotifyAccountUrl = "https://www.spotify.com/account/overview/";
    internal const string IssuesUrl = "https://github.com/christosk92/WaveeMusic/issues";
    /// <summary>Wavee's own website (Settings > Help & about > Links, "Website").</summary>
    internal const string WebsiteUrl = "https://www.cproducts.dev/wavee";
    /// <summary>The source on GitHub, the row under the website ("Source on GitHub"): the repo stays one click away.</summary>
    internal const string SourceUrl = "https://github.com/christosk92/WaveeMusic";

    /// <summary>Staged beside Wavee.exe by ops/build/generate-third-party-notices.ps1 at publish/pack time; a plain
    /// `dotnet run` has none, which is exactly what <c>settings.about.noticesMissing</c> says.</summary>
    internal const string NoticesFileName = "THIRD-PARTY-NOTICES.txt";

    static string NoticesPath => Path.Combine(AppContext.BaseDirectory, NoticesFileName);

    /// <summary>Wavee's OWN license. Everything third-party is enumerated by the generated notices file, never by a list
    /// in code that drifts the moment a PackageReference changes.</summary>
    internal const string WaveeLicense =
        "Copyright (c) 2026 Christos Karapasias\n\n" +
        "Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated " +
        "documentation files (the \"Software\"), to deal in the Software without restriction, including without limitation " +
        "the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and " +
        "to permit persons to whom the Software is furnished to do so, subject to the following conditions:\n\n" +
        "The above copyright notice and this permission notice shall be included in all copies or substantial portions of " +
        "the Software.\n\n" +
        "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO " +
        "THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE " +
        "AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF " +
        "CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER " +
        "DEALINGS IN THE SOFTWARE.";

    // Read once per process: the file is stamped at publish time and cannot change under a running build, and a read per
    // render would be disk I/O on the UI thread.
    static string? s_notices;

    /// <summary>The notices text: the page-mount warm read's result when it has finished, else read here (once).</summary>
    internal static string ReadNotices() => s_notices ??= SettingsFacts.WarmedNotices ?? LoadNotices();

    /// <summary>Read the shipped notices (pool-thread safe: the localized "missing" sentence is the only UI-adjacent call).</summary>
    static string LoadNotices()
    {
        try { return File.Exists(NoticesPath) ? File.ReadAllText(NoticesPath) : Loc.Get(Strings.Settings.About.NoticesMissing); }
        catch (Exception ex)
        {
            Log.Warn("settings", "third-party notices unreadable", ex);
            return Loc.Get(Strings.Settings.About.NoticesMissing);   // unreadable reads the same as absent
        }
    }

    /// <summary>Open the shipped notices with the shell; absent → an Informational toast, unopenable → a Warning.</summary>
    internal static void OpenNotices()
    {
        if (!File.Exists(NoticesPath))
        {
            Notify.Say(Loc.Get(Strings.Settings.About.NoticesMissing), InfoBarSeverity.Informational);
            return;
        }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(NoticesPath) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex)
        {
            Log.Warn("settings", "could not open the third-party notices", ex);
            Notify.Say(Loc.Get(Strings.Settings.About.NoticesMissing), InfoBarSeverity.Warning);
        }
    }

    /// <summary>"Copy diagnostics info": owner S's full block (<see cref="Feedback.DiagnosticsText"/>, the same text a
    /// report carries) when assigned, else the lines this page can vouch for.</summary>
    internal static void CopyDiagnostics()
    {
        string text;
        try { text = Feedback.DiagnosticsText?.Invoke() ?? AboutDiagnosticsText(); }
        catch (Exception ex) { Log.Warn("settings", "diagnostics text failed", ex); text = AboutDiagnosticsText(); }
        try { (s_hooks?.Clipboard ?? InputHooks.Current.Default.Clipboard)?.SetText(text); }
        catch (Exception ex) { Log.Warn("settings", "clipboard write failed", ex); return; }
        Notify.Say(Loc.Get(Strings.Settings.About.DiagnosticsCopied), InfoBarSeverity.Success);
    }

    /// <summary>0.2.9 `DiagInfoText` minus the playback-runtime outcome (owner S's): identity, OS, engine, GPU, data folder,
    /// feed, and the last receipts tick.</summary>
    public static string AboutDiagnosticsText()
        => Platform.Version.OneLine(ArchToken) + "\nOS: " + OsDescription + "\nEngine: FluentGpu · .NET " + Environment.Version
           + "\nGPU: " + ReceiptsGpuLine() + "\nData folder: " + Platform.LocalFolder
           + "\nFeed: " + (Update.Host.FeedUrl is { Length: > 0 } feed ? feed : Receipts.Dash) + "\n" + ReceiptsText;

    /// <summary>The machine architecture as the feed names it ("arm64" / "x64").</summary>
    internal static string ArchToken => RuntimeInformation.OSArchitecture switch
    {
        Architecture.Arm64 => "arm64",
        Architecture.X64 => "x64",
        var other => other.ToString().ToLowerInvariant(),
    };

    internal static string OsDescription => RuntimeInformation.OSDescription + " (" + RuntimeInformation.OSArchitecture + ")";

    /// <summary>The beta channel is a SIDE-BY-SIDE package: the link hands the user to App Installer.</summary>
    internal static string BetaFeedUrl => Update.RepoUrl + "/releases/download/wavee-beta/Wavee.Beta." + ArchToken + ".appinstaller";

    static GpuTier ReceiptsTier(GpuPowerTier tier) => tier switch
    {
        GpuPowerTier.Weak => GpuTier.Weak,
        GpuPowerTier.Strong => GpuTier.Strong,
        _ => GpuTier.Unknown,
    };

    static string ReceiptsGpuLine() => Receipts.GpuLine(GpuProfile.AdapterName, ReceiptsTier(GpuProfile.Tier), GpuProfile.IsSoftwareAdapter);

}
