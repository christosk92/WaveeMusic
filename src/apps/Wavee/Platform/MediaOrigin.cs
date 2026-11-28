// ── Platform/MediaOrigin.cs — Wavee's media origin (media.cproducts.dev): the URLs, the one HTTP pool, the app area's cache ─────────────
//
// Media the package no longer carries lives on the media origin, one folder per Wavee version, every object immutable:
//
//   <base>wavee/<semver>/notes/<file>          a release's What's new media (the motion WebP, a video; its poster stills stay in the package)
//   <base>wavee/<semver>/app/<area>/<path>     media this build fetches at runtime (the settings explainer clips)
//
// <base> is the build's stamped `MediaBaseUrl` (Wavee.csproj `WaveeMediaBaseUrl`, `pack-wavee-msix.ps1 -MediaBaseUrl`), never a runtime
// switch; the local release harness packs a build that reads a loopback origin. A request carries no id, no cookie and no account data:
// a plain anonymous GET with a `Wavee/<version>` user agent (PRIVACY.md). Publishing is `ops/media/Publish-WaveeMedia.ps1`.
//
// THE APP AREA. `<LocalFolder>\cache\media\<semver>\app\<path>`: fetched once when first shown, then read from disk, so it works offline
// after one view. The folder of another version is removed on the first fetch of this one (an update brings its own copies). The table
// of what is on disk is UI-thread only; the disk and the network run on the pool and post back (`Epoch` bumps when a file lands).

using System.Net;
using System.Net.Http;
using FluentGpu.Signals;

namespace Wavee;

public static class MediaOrigin
{
    /// <summary>The key areas under a version's folder.</summary>
    public const string Notes = "notes", App = "app";

    const string LogCategory = "media";

    /// <summary>The stamped origin root (ends in "/").</summary>
    public static string Base => Platform.Version.MediaBaseUrl;

    /// <summary>The URL of <paramref name="path"/> (forward slashes) in <paramref name="area"/> of <paramref name="semver"/>'s folder.</summary>
    public static string Url(string semver, string area, string path) => Url(Base, semver, area, path);

    /// <summary><see cref="Url(string, string, string)"/> against an explicit root.</summary>
    public static string Url(string root, string semver, string area, string path)
        => WaveeVersionInfo.NormalizeMediaBaseUrl(root) + "wavee/" + semver + "/" + area + "/" + path.Replace('\\', '/');

    static HttpClient? s_http;

    /// <summary>The media pool: a product-token user agent and nothing else (no GitHub accept header, no cookies). Any thread.</summary>
    public static HttpClient Http
    {
        get
        {
            if (Volatile.Read(ref s_http) is { } live) return live;
            var client = new HttpClient(Wire.Handler("media", new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5), PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
                MaxConnectionsPerServer = 4, AutomaticDecompression = DecompressionMethods.All, UseCookies = false,
            }, storms: false)) { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.UserAgent.TryParseAdd("Wavee/" + Platform.Version.Core);
            return Interlocked.CompareExchange(ref s_http, client, null) ?? client;
        }
    }

    /// <summary>GET <paramref name="url"/> into <paramref name="target"/> (through a <c>.part</c> file, so a cut transfer never leaves a
    /// half file), checked against <paramref name="sha256"/> when one is given. True when the file is on disk. Never throws but on
    /// cancellation.</summary>
    public static async Task<bool> FetchAsync(HttpClient http, string url, string target, string? sha256, CancellationToken ct)
    {
        string part = target + ".part";
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Log.Info(LogCategory, "media.fetch " + (int)response.StatusCode + " " + url);
                return false;
            }
            if (Path.GetDirectoryName(target) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            await using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
                await response.Content.CopyToAsync(file, ct).ConfigureAwait(false);
            if (sha256 is { Length: > 0 } want)
            {
                string got;
                await using (var read = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true))
                    got = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(read, ct).ConfigureAwait(false));
                if (!string.Equals(got, want, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warn(LogCategory, "media.fetch hash mismatch " + url + "; not cached");
                    TryDelete(part);
                    return false;
                }
            }
            File.Move(part, target, overwrite: true);
            if (Log.IsEnabled(WaveeLogLevel.Info)) Log.Info(LogCategory, "media.fetched bytes=" + new FileInfo(target).Length + " " + url);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { TryDelete(part); throw; }
        catch (Exception ex)
        {
            Log.Warn(LogCategory, "media.fetch failed " + url + " " + ex.GetType().Name + ": " + ex.Message);
            TryDelete(part);
            return false;
        }
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
    }

    // ── the app area ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Bumps when an app-area file lands on disk (UI thread).</summary>
    public static readonly Signal<int> Epoch = new(0);

    static Action<Action>? s_post;
    static readonly Dictionary<string, string> s_ready = new(StringComparer.Ordinal);
    static readonly HashSet<string> s_inflight = new(StringComparer.Ordinal);
    static readonly Dictionary<string, long> s_failedAt = new(StringComparer.Ordinal);

    /// <summary>A path that failed (offline, not published) is not asked again for this long: its still stands in meanwhile.</summary>
    const long RetryAfterMs = 60_000;
    static int s_pruned;

    /// <summary>The app area's cache root for this build's version.</summary>
    public static string AppFolder => Path.Combine(Platform.LocalFolder, "cache", "media", Platform.Version.MediaVersion, App);

    /// <summary>The UI poster the landings come back through (a component's <c>UsePost</c>). Idempotent: the first one stays.</summary>
    public static void Install(Action<Action> post) => Interlocked.CompareExchange(ref s_post, post, null);

    /// <summary>The app-area file <paramref name="path"/> when this session already has it on disk, else null. Starts nothing. UI thread.</summary>
    public static string? Ready(string path) => s_ready.TryGetValue(path, out var ready) ? ready : null;

    /// <summary>The app-area file <paramref name="path"/> (forward slashes, under <c>app/</c>) on disk, or null while it is not there yet: a
    /// fetch is started (the disk first, then the origin) and <see cref="Epoch"/> bumps when it lands. A path that failed is asked again
    /// only a minute later (its still stands in meanwhile). UI thread.</summary>
    public static string? Ensure(string path)
    {
        if (path.Length == 0) return null;
        if (s_ready.TryGetValue(path, out var ready)) return ready;
        if (s_failedAt.TryGetValue(path, out long failed) && Environment.TickCount64 - failed < RetryAfterMs) return null;
        if (!s_inflight.Add(path)) return null;
        string version = Platform.Version.MediaVersion, folder = AppFolder;
        _ = Task.Run(() => FetchAppAsync(path, version, folder));
        return null;
    }

    static async Task FetchAppAsync(string path, string version, string folder)
    {
        string target = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
        bool landed = false;
        try
        {
            if (File.Exists(target)) landed = true;
            else
            {
                PruneOtherVersions(version);
                landed = await FetchAsync(Http, Url(version, App, path), target, null, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) { Log.Warn(LogCategory, "media.app failed " + path + " " + ex.GetType().Name); }
        void Land()
        {
            s_inflight.Remove(path);
            if (landed) { s_ready[path] = target; s_failedAt.Remove(path); }
            else s_failedAt[path] = Environment.TickCount64;
            Epoch.Value = Epoch.Peek() + 1;
        }
        if (Volatile.Read(ref s_post) is { } post) post(Land);
        else Land();
    }

    /// <summary>The app area of every other version goes, once per process (this version brings its own copies). Pool thread.</summary>
    static void PruneOtherVersions(string version)
    {
        if (Interlocked.Exchange(ref s_pruned, 1) != 0) return;
        try
        {
            string root = Path.Combine(Platform.LocalFolder, "cache", "media");
            if (!Directory.Exists(root)) return;
            foreach (var dir in new DirectoryInfo(root).GetDirectories())
                if (!string.Equals(dir.Name, version, StringComparison.OrdinalIgnoreCase))
                    try { dir.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception ex) { Log.Warn(LogCategory, "media.prune failed " + ex.GetType().Name); }
    }
}
