// ── Platform/Usage.cs — the anonymous daily usage count (docs/guide/usage-count.md) ─────────────────────────────────────────────
//
// Role: CORE (engine-free) + the one sender
//
// WHAT IT IS. At most once a UTC day, a couple of minutes after launch, Wavee POSTs one small JSON body to
// `https://ping.cproducts.dev/v1/ping` (ops/usage/worker), so the author can count the copies in use across the Microsoft Store,
// the GitHub .appinstaller and the zip, instead of guessing from download counts:
//
//     {"v":"0.4.0","ch":"store","arch":"x64","w":1,"m":0,"n":0}
//
// `w`, `m` and `n` say whether this is the first count this ISO week, this calendar month and ever on this install: the app decides
// them from the last UTC day, week and month it counted (four settings values, no id), so the service can add up daily, weekly and
// monthly users and new installs without ever knowing which install sent what. There is no install id (the crash service's is never
// reused), no account or Spotify data, nothing about the PC, no locale, no cookie; the User-Agent is just "Wavee".
//
// A CONDITION OF USE. The owner made the count a condition of using Wavee: the setup wizard's Terms page shows it with the exact body,
// and Wavee does not continue until it is accepted (`Setup.WizardModel`); an existing install is asked once after the update, with a
// "What changed" block. The acceptance is stored with `PolicyVersion`, so a future change to what is sent asks again.
//
// WHEN IT NEVER SENDS (`Blocked`): `--fake`, `--inspect` / headless, a dev build, a build without the stamped endpoint (every
// `dotnet run`, verify build and local end-to-end package: only the release runner's pack steps stamp `WaveeUsagePingUrl`), before the
// policy is accepted, and on an architecture the service does not count.
//
// THE SCHEDULE. One timer: `StartDelay` after launch (a launch-and-quit inside it is not counted), then, for a Wavee left running, a
// check `StartDelay` after each UTC midnight. A failed send (offline, a 5xx, a 429) is retried ONCE, `RetryDelay` later; a second
// failure waits for the next day. The flags are written only when the service answered 204, so a lost count is resent, never doubled.

using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;

namespace Wavee;

public static class Usage
{
    /// <summary>The version of what the count sends and of the words that explain it. Bump it when either changes: every install
    /// is asked again (the wizard re-arms, <see cref="Setup.Bootstrap"/>), and PRIVACY.md's "What changed" gets a dated entry.</summary>
    public const int PolicyVersion = 1;

    /// <summary>The date the current policy took effect (UTC), shown in the "What changed" block.</summary>
    public static readonly DateOnly PolicyDate = new(2026, 11, 28);

    /// <summary>The path on the stamped endpoint.</summary>
    public const string Path = "/v1/ping";

    /// <summary>The privacy policy's section on the count.</summary>
    public const string PolicyUrl = "https://github.com/christosk92/WaveeMusic/blob/main/PRIVACY.md#anonymous-usage-count";

    /// <summary>How long Wavee must have been up before it counts (and after each UTC midnight, for one left running).</summary>
    public static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(2);

    /// <summary>The one retry after a failed send, the same day.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromHours(1);

    // ══ 1. PURE: the flags, the body, the channel ═══════════════════════════════════════════════════════════════════════════════

    /// <summary>What the app remembers between counts: the last counted UTC day, ISO week and month ("" = none) and whether a count
    /// ever went out. Nothing else.</summary>
    public readonly record struct State(string LastDay, string LastWeek, string LastMonth, bool Ever)
    {
        public static State Read(IAppSettings s) => new(s.Get(Platform.Keys.UsageLastDay), s.Get(Platform.Keys.UsageLastWeek),
            s.Get(Platform.Keys.UsageLastMonth), s.Get(Platform.Keys.UsagePingedEver));
    }

    /// <summary>The decision for one UTC day: whether a count is due, and its three flags.</summary>
    public readonly record struct Flags(bool Due, int W, int M, int N, string Day, string Week, string Month);

    public static string DayKey(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string WeekKey(DateOnly d)
    {
        var dt = d.ToDateTime(TimeOnly.MinValue);
        return ISOWeek.GetYear(dt).ToString("D4", CultureInfo.InvariantCulture) + "-W" + ISOWeek.GetWeekOfYear(dt).ToString("D2", CultureInfo.InvariantCulture);
    }

    public static string MonthKey(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>PURE. Due unless the last count was today (UTC); <c>w</c>/<c>m</c> are 1 when the last count was in another ISO week /
    /// month, <c>n</c> when none ever went out. A first count is always the first of its week and month (the service refuses
    /// <c>n:1</c> otherwise), whatever a hand-edited store says.</summary>
    public static Flags Decide(DateOnly todayUtc, in State last)
    {
        string day = DayKey(todayUtc), week = WeekKey(todayUtc), month = MonthKey(todayUtc);
        int n = last.Ever ? 0 : 1;
        int w = n == 1 || !string.Equals(last.LastWeek, week, StringComparison.Ordinal) ? 1 : 0;
        int m = n == 1 || !string.Equals(last.LastMonth, month, StringComparison.Ordinal) ? 1 : 0;
        return new Flags(!string.Equals(last.LastDay, day, StringComparison.Ordinal), w, m, n, day, week, month);
    }

    /// <summary>The state after the service accepted <paramref name="f"/>'s count.</summary>
    public static State After(in Flags f) => new(f.Day, f.Week, f.Month, true);

    /// <summary>PURE. The exact body: six keys, in this order, no whitespace. <paramref name="version"/> must be digits-only
    /// MAJOR.MINOR.PATCH (the service refuses anything else).</summary>
    public static string Body(string version, string channel, string arch, in Flags f) =>
        "{\"v\":\"" + version + "\",\"ch\":\"" + channel + "\",\"arch\":\"" + arch + "\",\"w\":" + Bit(f.W) + ",\"m\":" + Bit(f.M) + ",\"n\":" + Bit(f.N) + "}";

    static string Bit(int b) => b == 0 ? "0" : "1";

    /// <summary>PURE. Where this copy came from: <c>store</c> (a Store-channel package), <c>github</c> (any other package: the
    /// .appinstaller / .msix from GitHub) or <c>zip</c> (not packaged).</summary>
    public static string ChannelOf(bool storeBuild, bool packaged) => !packaged ? "zip" : storeBuild ? "store" : "github";

    /// <summary>PURE. The build's architecture as the service counts it, or null for one it does not (x86, Arm32).</summary>
    public static string? ArchOf(Architecture process) => process switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        _ => null,
    };

    /// <summary>PURE. Digits-only MAJOR.MINOR.PATCH, each part 1-4 digits.</summary>
    public static bool IsPlainVersion(string v)
    {
        var parts = v.Split('.');
        if (parts.Length != 3) return false;
        foreach (string p in parts)
        {
            if (p.Length is < 1 or > 4) return false;
            foreach (char c in p) if (!char.IsAsciiDigit(c)) return false;
        }
        return true;
    }

    /// <summary>PURE. Why this process never sends, or null when it may (once accepted). Checked in this order, so a log line names the
    /// first reason.</summary>
    public static string? Blocked(bool fake, bool headless, WaveeVersionInfo build, string? arch)
    {
        if (fake) return "--fake";
        if (headless) return "headless/--inspect";
        if (build.IsDev) return "dev build";
        if (!build.UsagePingAvailable) return "no endpoint stamped in this build";
        if (!IsPlainVersion(build.Core)) return "version '" + build.Core + "' is not MAJOR.MINOR.PATCH";
        if (arch is null) return "architecture not counted";
        return null;
    }

    // ══ 2. THE ACCEPTANCE ═══════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Accepted at the current <see cref="PolicyVersion"/> (or a newer one).</summary>
    public static bool IsAccepted(IAppSettings? s) => s is not null && s.Get(Platform.Keys.UsageAcceptedVersion) >= PolicyVersion;

    /// <summary>The wizard's "Accept and continue": stamps the policy version and the UTC date, then lets the sender start.</summary>
    public static void Accept(IAppSettings s, DateTime utcNow)
    {
        s.Set(Platform.Keys.UsageAcceptedVersion, PolicyVersion);
        s.Set(Platform.Keys.UsageAcceptedOn, DayKey(DateOnly.FromDateTime(utcNow)));
        Log.Info("usage", "usage.accepted policy=" + PolicyVersion);
        Arm();
    }

    // ══ 3. WHAT THIS BUILD WOULD SEND (Settings and the inspector read it) ═══════════════════════════════════════════════════════

    /// <summary>This build's three facts: version, channel, architecture (arch null: not counted).</summary>
    public static (string Version, string Channel, string? Arch) Facts()
    {
        bool packaged = false;
        try { packaged = FluentGpu.WindowsApi.Packaging.PackageIdentity.IsPackaged; } catch { }
        var build = Platform.Version;
        return (build.Core, ChannelOf(build.IsStore, packaged), ArchOf(RuntimeInformation.ProcessArchitecture));
    }

    /// <summary>The body this build would send today, from the stored state (what the wizard shows as "exactly this").</summary>
    public static string PreviewBody(IAppSettings s, DateTime utcNow)
    {
        var (v, ch, arch) = Facts();
        var f = Decide(DateOnly.FromDateTime(utcNow), State.Read(s));
        return Body(IsPlainVersion(v) ? v : "0.0.0", ch, arch ?? "x64", in f);
    }

    /// <summary>A date in words in the UI culture ("28 November 2026"); an unreadable value comes back as it is.</summary>
    public static string DateWords(DateOnly d) => d.ToString("d MMMM yyyy", CultureInfo.CurrentUICulture);

    /// <summary><see cref="DateWords(DateOnly)"/> over a stored <c>yyyy-MM-dd</c> (or the date part of an ISO 8601 stamp).</summary>
    public static string DateWords(string iso)
        => iso.Length >= 10 && DateOnly.TryParseExact(iso[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? DateWords(d) : iso;

    /// <summary>The reason this process never sends, or null.</summary>
    public static string? BlockedNow() => Blocked(Platform.Args.Fake, Platform.Args.Headless || IsInspect(), Platform.Version, Facts().Arch);

    static bool IsInspect() => Array.IndexOf(Environment.GetCommandLineArgs(), "--inspect") >= 0;

    // ══ 4. THE SENDER ═══════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Action<Action>? s_post;
    static System.Threading.Timer? s_timer;
    static int s_attempt;          // 0 = the day's first try, 1 = its one retry
    static string s_attemptDay = "";
    static int s_sending;
    static readonly Lazy<HttpClient> s_http = new(BuildClient);

    /// <summary>When the next check is due (UTC), or null when none is scheduled; the inspector's `usage` readout.</summary>
    public static DateTime? NextCheckUtc { get; private set; }

    /// <summary>The last outcome of this process, for the inspector ("" = none yet).</summary>
    public static string LastOutcome { get; private set; } = "";

    /// <summary>Called once at boot (App.cs, GUI only), with the UI poster every settings write goes through. Logs why it will never
    /// send, or waits for the acceptance, or schedules the first check.</summary>
    public static void Install(Action<Action> post)
    {
        s_post = post;
        if (BlockedNow() is { } why) { Log.Info("usage", "usage.off reason=" + why); return; }
        if (!IsAccepted(Platform.Settings)) { Log.Info("usage", "usage.waiting for the policy to be accepted"); return; }
        Arm();
    }

    /// <summary>Schedule the first check <see cref="StartDelay"/> from now (a no-op when this process never sends or nothing installed it).</summary>
    static void Arm()
    {
        if (s_post is null || BlockedNow() is not null || !IsAccepted(Platform.Settings)) return;
        Schedule(StartDelay, "launch");
    }

    static void Schedule(TimeSpan delay, string why)
    {
        NextCheckUtc = DateTime.UtcNow + delay;
        s_timer ??= new System.Threading.Timer(static _ => s_post?.Invoke(Check), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        s_timer.Change(delay, System.Threading.Timeout.InfiniteTimeSpan);
        Log.Info("usage", "usage.scheduled in " + (int)delay.TotalSeconds + " s (" + why + ")");
    }

    /// <summary>The time from <paramref name="utcNow"/> to <see cref="StartDelay"/> past the next UTC midnight.</summary>
    public static TimeSpan UntilNextDay(DateTime utcNow) => utcNow.Date.AddDays(1) + StartDelay - utcNow;

    /// <summary>UI THREAD (the timer posts it). Decides, and hands a due count to a background send.</summary>
    static void Check()
    {
        NextCheckUtc = null;
        var s = Platform.Settings;
        if (BlockedNow() is not null || !IsAccepted(s)) return;
        DateTime now = DateTime.UtcNow;
        var f = Decide(DateOnly.FromDateTime(now), State.Read(s));
        if (!f.Due)
        {
            LastOutcome = "already counted today";
            Log.Info("usage", "usage.skip already counted " + f.Day);
            Schedule(UntilNextDay(now), "next day");
            return;
        }
        if (!string.Equals(s_attemptDay, f.Day, StringComparison.Ordinal)) { s_attemptDay = f.Day; s_attempt = 0; }
        var (v, ch, arch) = Facts();
        string body = Body(v, ch, arch!, in f);
        string url = Platform.Version.UsagePingUrl.TrimEnd('/') + Path;
        if (Interlocked.Exchange(ref s_sending, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            int status = await Send(url, body).ConfigureAwait(false);
            s_post?.Invoke(() => Settle(f, body, status));
        });
    }

    /// <summary>UI THREAD. 204: remember the day, week and month and the exact body. A failure that may pass (offline, 429, 5xx) is
    /// retried once, <see cref="RetryDelay"/> later; anything else, and a failed retry, wait for the next day.</summary>
    static void Settle(Flags f, string body, int status)
    {
        Volatile.Write(ref s_sending, 0);
        var s = Platform.Settings;
        DateTime now = DateTime.UtcNow;
        if (status == 204)
        {
            Record(s, in f, body, now);
            LastOutcome = "sent";
            Log.Info("usage", "usage.sent 204 " + body);
            Schedule(UntilNextDay(now), "next day");
            return;
        }
        bool transient = status is 0 or 429 or >= 500;
        LastOutcome = "failed " + (status == 0 ? "offline" : status.ToString(CultureInfo.InvariantCulture));
        if (transient && s_attempt == 0)
        {
            s_attempt = 1;
            Log.Warn("usage", "usage.failed " + LastOutcome + " — one retry later today");
            Schedule(RetryDelay, "retry");
            return;
        }
        Log.Warn("usage", "usage.failed " + LastOutcome + " — next try tomorrow");
        Schedule(UntilNextDay(now), "next day");
    }

    /// <summary>UI THREAD. What a 204 leaves: the day, week and month counted, the "ever" bit, and the exact body and when (Settings shows them). The
    /// inspector's `usage record=true` calls it too, to draw Settings after a count without the network.</summary>
    public static void Record(IAppSettings s, in Flags f, string body, DateTime utcNow)
    {
        var next = After(in f);
        s.Set(Platform.Keys.UsageLastDay, next.LastDay);
        s.Set(Platform.Keys.UsageLastWeek, next.LastWeek);
        s.Set(Platform.Keys.UsageLastMonth, next.LastMonth);
        s.Set(Platform.Keys.UsagePingedEver, true);
        s.Set(Platform.Keys.UsageLastBody, body);
        s.Set(Platform.Keys.UsageLastSentAt, utcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        Sent.Value = Sent.Peek() + 1;
    }

    /// <summary>Bumped on each accepted count, so Settings' "See exactly what's sent" re-reads.</summary>
    public static readonly FluentGpu.Signals.Signal<int> Sent = new(0);

    /// <summary>One POST; the HTTP status, or 0 when nothing came back (offline, a timeout, a refused connection).</summary>
    static async Task<int> Send(string url, string body)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            using var response = await s_http.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            return (int)response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException)
        {
            return 0;
        }
    }

    /// <summary>No cookies, no redirects, no proxy credentials, no header but the User-Agent "Wavee" (and the content type).</summary>
    static HttpClient BuildClient()
    {
        var http = new HttpClient(Wire.Handler("usage", new System.Net.Http.SocketsHttpHandler
        {
            UseCookies = false, AllowAutoRedirect = false, PreAuthenticate = false, UseProxy = true, DefaultProxyCredentials = null,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        })) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Wavee");
        return http;
    }
}
