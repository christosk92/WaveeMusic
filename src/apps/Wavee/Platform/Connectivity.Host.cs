// ── Platform/Connectivity.Host.cs ───────────────────────────────────────────────────────────────────────────────────
// The connectivity host (offline-app-behaviour-implementation.md 4.2-4.6): the OS subscription, the evidence counters, the
// 1 s fold tick while not steady online, the published signals, `Now`, the verbs (`RetryNow`, `SetOfflineMode`), the
// park policy and the inspector's `Stage` door. The rules it applies are `ConnectivityRules` (Connectivity.cs), pure.
//
// Role: SHELL
//
// THREADS. Evidence arrives on any thread (`Report` from `Wire.Note`, the OS sink, the provider link's `Changed`) and
// only moves `Interlocked`/`Volatile` counters, then asks for ONE coalesced evaluation on the UI thread through the post
// seam `App.cs` installs. The evaluation folds, holds, writes the signals and logs a transition (`net` category). Steady
// online costs nothing: an answered provider request writes one long and posts nothing, and the tick is off.
//
// THE HEADLESS INSPECTOR. Its wire is refused for the whole process and its session is the in-process fake, so the host is
// installed inert there (`live: false`): the state reads Online until `Stage` says otherwise (section 4.6).

using FluentGpu.Signals;

namespace Wavee;

public static partial class Connectivity
{
    /// <summary>The published network state. UI thread.</summary>
    public static readonly Signal<NetState> State = new(NetState.Connecting);
    /// <summary>The published account standing. UI thread.</summary>
    public static readonly Signal<AccountStanding> Account = new(AccountStanding.None);
    /// <summary><c>Online</c> for 10 s unbroken (30 s while the state flaps): the outbox and the fetch resume wait for it. UI thread.</summary>
    public static readonly Signal<bool> Steady = new(false);
    /// <summary>The Offline mode the host holds (the setting's two toggles bind it). UI thread.</summary>
    public static readonly Signal<bool> OfflineModeOn = new(false);
    /// <summary>The user's Retry is in flight: the action reads "Trying…" in its reserved width until evidence or 5 s. UI thread.</summary>
    public static readonly Signal<bool> Trying = new(false);

    /// <summary>The published values, from any thread: one packed int behind <c>Volatile</c> (like <c>Platform.Network.Current</c>).</summary>
    public static NetSnapshot Now => NetSnapshot.Unpack(Volatile.Read(ref s_packed));

    /// <summary>The shell's caution lane is up (the Downloads page's banner rule reads it). Any thread.</summary>
    public static bool ShowsStrip
    {
        get
        {
            NetSnapshot now = Now;
            return ConnectivityRules.ShowsStrip(now.State, now.Account);
        }
    }

    /// <summary>The account provider's display name, for the {provider} in the strings ("" before install).</summary>
    public static string ProviderName => s_link?.DisplayName ?? "";

    /// <summary>UI thread: the user pressed Retry (and it was not refused by the 5 s gap). Held fetches resume on it.</summary>
    public static event Action? RetryRequested;

    static int s_packed;
    static int s_installed, s_live, s_evalPosted;
    static Action<Action>? s_post;
    static IProviderLink? s_link;
    static Timer? s_tick;
    static IDisposable? s_osSub;
    static readonly Action s_evaluate = static () => { Volatile.Write(ref s_evalPosted, 0); Evaluate(); };

    // ── evidence: any thread ─────────────────────────────────────────────────────────────────────────────────────────
    static long s_providerOkMs, s_providerFailMs, s_firstFailMs, s_otherOkMs, s_portalSeenMs, s_osChangedMs, s_graceUntilMs, s_quietUntilMs;
    static int s_failsInARow, s_refusalsInARow, s_os;

    // ── the fold: UI thread ──────────────────────────────────────────────────────────────────────────────────────────
    static NetHold s_hold;
    static bool s_forced, s_ticking, s_parkedByUs, s_staged;
    static NetState s_stagedState;
    /// <summary>A forced start's staged down state shows from this tick on; before it the launch's "Connecting…" (Install).</summary>
    static long s_stageFromMs;
    static AccountStanding s_stagedAccount;
    static bool s_stageState, s_stageAccount;
    static LinkKind s_lastLink = LinkKind.Parked;
    static long s_linkUpMs, s_lastRetryMs = long.MinValue / 2, s_tryingUntilMs, s_retryParkHoldUntilMs;
    static NetCause s_lastCause;
    static string s_force = "";

    // ── the transition log: the last 20, UI thread ───────────────────────────────────────────────────────────────────
    /// <summary>One published change and the fact that caused it.</summary>
    public readonly record struct Transition(long AtMs, NetState From, NetState To, AccountStanding Account, NetCause Cause);
    const int TransitionCap = 20;
    static readonly Transition[] s_transitions = new Transition[TransitionCap];
    static int s_transitionCount;

    /// <summary>Once, from the composition root (`App.cs`), before the session logs in.
    /// <paramref name="post"/>: the UI-thread poster (read at every call, so the headless host's per-mount poster works).
    /// <paramref name="link"/>: the account provider's link. <paramref name="live"/>: false for the headless inspector (no
    /// OS subscription, no tick; Online until staged). <paramref name="forced"/>: the stored Offline mode.</summary>
    internal static void Install(Action<Action> post, IProviderLink link, bool live, bool forced)
    {
        if (Interlocked.Exchange(ref s_installed, 1) != 0) return;
        s_post = post;
        s_link = link;
        long now = Environment.TickCount64;
        s_hold = NetHold.Start(now);
        Volatile.Write(ref s_graceUntilMs, now + ConnectivityRules.GraceMs);
        Volatile.Write(ref s_live, live ? 1 : 0);
        link.Changed += OnLinkChanged;
        if (live)
        {
            s_forced = forced;
            s_force = ReadForce();
            if (s_force.Length > 0 && ConnectivityRules.TryParseState(s_force, out NetState st))
            {
                StageState(st);
                // A forced START is the launch it stands for (offline plan section 9, case A): "Connecting…" first, the state
                // only when the fold would have said it — no route after the down hold, a silent provider after the grace.
                // Staged at once, it skipped the chip and painted the strip into the first frame (V14 real-window run).
                if (st is NetState.NoNetwork or NetState.ServiceDown)
                    s_stageFromMs = now + (st == NetState.NoNetwork ? ConnectivityRules.DownHoldMs : ConnectivityRules.GraceMs);
            }
            s_parkedByUs = HoldsLogin;   // the composition skips the boot login: going online unparks it
            ApplyGate();
            s_tick = new Timer(static _ => Post(s_evaluate), null, Timeout.Infinite, Timeout.Infinite);
            SubscribeOs();
            try { FluentGpu.WindowsApi.Power.PowerSession.Resumed += OnResumed; }
            catch (Exception ex) { Log.Warn("net", "net: wake subscribe failed", ex); }
        }
        Log.Info("net", "net.install live=" + live + " forced=" + forced + (s_force.Length > 0 ? " force=" + s_force : "") + " provider=" + link.ProviderId);
        Evaluate();
    }

    internal static void Shutdown()
    {
        try { s_osSub?.Dispose(); } catch { }
        try { FluentGpu.WindowsApi.Power.PowerSession.Resumed -= OnResumed; } catch { }
        s_tick?.Dispose();
        s_tick = null;
        s_osSub = null;
    }

    /// <summary>The composition must not log in at boot: Offline mode is on, or a diag force keeps the run off the network.
    /// The login then waits for the state to allow it (the link's <c>Unpark</c>).</summary>
    internal static bool HoldsLogin => s_forced || s_force is "offline" or "portal";

    // ── reports: any thread ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>ANY THREAD, from <c>Wire.Note</c>: one HTTP outcome of client <paramref name="client"/>. In-process transports
    /// never get here. No allocation.</summary>
    public static void Report(string client, int status, Exception? error)
    {
        if (Volatile.Read(ref s_live) == 0 || s_link is not { } link) return;
        long now = Environment.TickCount64;
        switch (ConnectivityRules.Classify(link.OwnsClient(client), status, ErrorOf(error)))
        {
            case NetOutcome.ProviderOk:
                Volatile.Write(ref s_providerOkMs, now);
                Volatile.Write(ref s_failsInARow, 0);
                Volatile.Write(ref s_refusalsInARow, 0);
                Volatile.Write(ref s_firstFailMs, 0);
                if (!QuietOnline()) EvaluateSoon();
                break;
            case NetOutcome.Refusal:
                if (now < Volatile.Read(ref s_quietUntilMs)) return;
                Interlocked.Increment(ref s_refusalsInARow);
                Volatile.Write(ref s_providerFailMs, now);
                EvaluateSoon();
                break;
            case NetOutcome.Silent:
                if (now < Volatile.Read(ref s_quietUntilMs)) return;
                if (Interlocked.Increment(ref s_failsInARow) == 1) Volatile.Write(ref s_firstFailMs, now);
                Volatile.Write(ref s_providerFailMs, now);
                EvaluateSoon();
                break;
            case NetOutcome.Portal:
                Volatile.Write(ref s_portalSeenMs, now);
                EvaluateSoon();
                break;
            case NetOutcome.OtherOk:
                Volatile.Write(ref s_otherOkMs, now);
                if (!QuietOnline()) EvaluateSoon();
                break;
        }
    }

    /// <summary>ANY THREAD: something answered with a page that is not the one asked for (the transfer engine's HTML where a
    /// file was promised; the provider's client's foreign answer). Cleared by the next proper provider answer.</summary>
    public static void ReportPortal(string source)
    {
        if (Volatile.Read(ref s_live) == 0) return;
        if (Interlocked.Exchange(ref s_portalSeenMs, Environment.TickCount64) == 0) Log.Info("net", "net.portal evidence from " + source);
        EvaluateSoon();
    }

    /// <summary>A transport failure, a cancel, or nothing. A cancel whose cause is a connect timeout is a failure; the app's
    /// own cancel (and the client's request timeout, which the handler cannot tell from it) is not evidence.</summary>
    static NetError ErrorOf(Exception? error) => error switch
    {
        null => NetError.None,
        OperationCanceledException { InnerException: TimeoutException } => NetError.Transport,
        OperationCanceledException => NetError.Cancelled,
        _ => NetError.Transport,
    };

    /// <summary>Steady online: good news changes nothing, so it posts nothing.</summary>
    static bool QuietOnline()
    {
        NetSnapshot now = Now;
        return now.State == NetState.Online && now.Steady;
    }

    static void OnLinkChanged() => EvaluateSoon();

    static void EvaluateSoon()
    {
        if (Interlocked.Exchange(ref s_evalPosted, 1) == 0) Post(s_evaluate);
    }

    static void Post(Action a)
    {
        if (s_post is { } post) post(a);
    }

    // ── the OS and the wake: OS worker threads ───────────────────────────────────────────────────────────────────────

    static void SubscribeOs()
    {
        try { s_osSub = FluentGpu.WindowsApi.Network.NetworkStatus.Subscribe(static _ => ReadOs()); }
        catch (Exception ex) { Log.Warn("net", "net: OS connectivity subscribe failed", ex); }
        ReadOs();
    }

    static void ReadOs()
    {
        _ = ReadOsAsync();

        static async Task ReadOsAsync()
        {
            OsLevel level;
            try
            {
                level = await FluentGpu.WindowsApi.Network.NetworkStatus.ReadConnectivityAsync().ConfigureAwait(false) switch
                {
                    FluentGpu.WindowsApi.Network.NetworkConnectivityLevel.None => OsLevel.None,
                    FluentGpu.WindowsApi.Network.NetworkConnectivityLevel.LocalAccess => OsLevel.Local,
                    FluentGpu.WindowsApi.Network.NetworkConnectivityLevel.InternetAccess => OsLevel.Internet,
                    _ => OsLevel.Unknown,
                };
            }
            catch { level = OsLevel.Unknown; }
            SetOs(level);
        }
    }

    /// <summary>ANY THREAD. A changed hint re-checks the portal (its evidence is cleared and reported again if it is still
    /// there); a route coming back kicks the provider's link once.</summary>
    static void SetOs(OsLevel level)
    {
        int before = Interlocked.Exchange(ref s_os, (int)level);
        if (before == (int)level) return;
        Volatile.Write(ref s_osChangedMs, Environment.TickCount64);
        Volatile.Write(ref s_portalSeenMs, 0);
        Log.Info("net", "net.os " + (OsLevel)before + "→" + level);
        if ((OsLevel)before == OsLevel.None && level != OsLevel.None) Post(static () => { if (!s_parkedByUs) s_link?.Kick(); });
        EvaluateSoon();
    }

    /// <summary>A wake: the evidence is cleared, the grace restarts, and faults in the first 10 s are not counted. The link
    /// itself is kicked by the session's own wake path.</summary>
    static void OnResumed()
    {
        ClearEvidence(Environment.TickCount64);
        Log.Info("net", "net.wake: evidence cleared, grace restarted");
        EvaluateSoon();
    }

    static void ClearEvidence(long now)
    {
        Volatile.Write(ref s_providerOkMs, 0);
        Volatile.Write(ref s_providerFailMs, 0);
        Volatile.Write(ref s_firstFailMs, 0);
        Volatile.Write(ref s_failsInARow, 0);
        Volatile.Write(ref s_refusalsInARow, 0);
        Volatile.Write(ref s_otherOkMs, 0);
        Volatile.Write(ref s_portalSeenMs, 0);
        Volatile.Write(ref s_graceUntilMs, now + ConnectivityRules.GraceMs);
        Volatile.Write(ref s_quietUntilMs, now + ConnectivityRules.WakeQuietMs);
        Post(static () => { s_lastLink = LinkKind.Parked; s_linkUpMs = 0; });   // a link still up counts again, as new evidence
    }

    // ── the fold: UI thread ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The facts as of <paramref name="now"/>. The session going live counts as an answer; with no session to ask
    /// (no account), the OS's claim of a route is the only evidence there is.</summary>
    static NetFacts Facts(long now, in LinkStanding link, AccountStanding account)
    {
        long ok = Volatile.Read(ref s_providerOkMs);
        if (link.Kind == LinkKind.Up) ok = Math.Max(ok, s_linkUpMs);
        long fail = Volatile.Read(ref s_providerFailMs);
        int refusals = Volatile.Read(ref s_refusalsInARow);
        OsLevel os = (OsLevel)Volatile.Read(ref s_os);
        if (account is AccountStanding.None or AccountStanding.SignInRequired && os != OsLevel.None && fail == 0) ok = now;
        if (link.Kind == LinkKind.Refused && link.KeepsCredential)
        {
            // A login refused for a reason that keeps the credential: the service will not sign this device in right now.
            fail = Math.Max(fail, link.SinceMs);
            refusals = Math.Max(refusals, ConnectivityRules.FailCount);
        }
        return new NetFacts(
            Forced: s_forced,
            Os: os, OsChangedMs: Volatile.Read(ref s_osChangedMs),
            ProviderOkMs: ok,
            ProviderFailMs: fail,
            ProviderFailsInARow: Volatile.Read(ref s_failsInARow), ProviderFirstFailMs: Volatile.Read(ref s_firstFailMs),
            ProviderRefusalsInARow: refusals,
            OtherOkMs: Volatile.Read(ref s_otherOkMs),
            PortalSeenMs: Volatile.Read(ref s_portalSeenMs),
            LinkWaitingSinceMs: link.Kind == LinkKind.Retrying ? link.SinceMs : 0,
            GraceUntilMs: Volatile.Read(ref s_graceUntilMs));
    }

    /// <summary>The facts as the fold sees them now (the diag snapshot). UI thread.</summary>
    internal static NetFacts CurrentFacts()
    {
        LinkStanding link = s_link?.Standing ?? LinkStanding.Parked;
        return Facts(Environment.TickCount64, in link, s_link?.Account ?? AccountStanding.None);
    }

    /// <summary>UI THREAD: fold, hold, publish, then the park policy and the tick.</summary>
    static void Evaluate()
    {
        if (Volatile.Read(ref s_installed) == 0) return;
        long now = Environment.TickCount64;
        LinkStanding link = s_link?.Standing ?? LinkStanding.Parked;
        AccountStanding account = s_link?.Account ?? AccountStanding.None;
        if (link.Kind == LinkKind.Up && s_lastLink != LinkKind.Up) s_linkUpMs = now;
        s_lastLink = link.Kind;

        NetState state;
        NetCause cause;
        bool steady;
        if (Volatile.Read(ref s_live) == 0)
        {
            // An inert run (the inspector, --fake) has no fold, but Offline mode is the user's word and reads as the live fold's does
            // (ConnectivityRules.Fold: forced is OfflineMode), so its toggles and "Go online" act on what the screen shows.
            state = s_forced ? NetState.OfflineMode : NetState.Online;
            cause = s_forced ? NetCause.Forced : NetCause.Inert;
            steady = true;
        }
        else
        {
            NetFacts f = Facts(now, in link, account);
            NetState raw = ConnectivityRules.Fold(in f, now, out cause);
            state = ConnectivityRules.Hold(ref s_hold, raw, in f, now);
            if (state != raw) cause = NetCause.Held;
            steady = ConnectivityRules.IsSteady(in s_hold, now);
        }
        if (s_staged)
        {
            if (s_stageState && now < s_stageFromMs) { state = NetState.Connecting; cause = NetCause.Grace; steady = false; }   // a forced start's grace
            else if (s_stageState) { state = s_stagedState; cause = NetCause.Staged; steady = state == NetState.Online; }
            if (s_stageAccount) account = s_stagedAccount;
        }
        Publish(state, account, steady, cause, now);
        if (Trying.Peek() && now >= s_tryingUntilMs) Trying.Value = false;
        if (Volatile.Read(ref s_live) != 0)
        {
            ApplyParkPolicy(now);
            ArmTick(!(state == NetState.Online && steady) || Trying.Peek());
        }
    }

    static void Publish(NetState state, AccountStanding account, bool steady, NetCause cause, long now)
    {
        Volatile.Write(ref s_packed, new NetSnapshot(state, account, steady, s_staged).Pack());
        NetState before = State.Peek();
        AccountStanding accountBefore = Account.Peek();
        if (before != state || accountBefore != account)
        {
            s_transitions[s_transitionCount % TransitionCap] = new Transition(now, before, state, account, cause);
            s_transitionCount++;
            s_lastCause = cause;
            Log.Info("net", "net.state " + ConnectivityRules.Word(before) + "→" + ConnectivityRules.Word(state)
                + " account " + ConnectivityRules.Word(accountBefore) + "→" + ConnectivityRules.Word(account) + " cause=" + cause
                + (s_hold.Unsteady ? " unsteady hold=" + s_hold.UnsteadyHoldMs + "ms" : ""));
            if (before != state && Trying.Peek()) Trying.Value = false;   // the Retry got its answer
        }
        if (before != state) State.Value = state;
        if (accountBefore != account) Account.Value = account;
        if (Steady.Peek() != steady) Steady.Value = steady;
    }

    /// <summary>Park the provider's link while it cannot work (Offline mode, a diag force, or no route that the OS itself
    /// confirms) and unpark it once it can: one kick when the route returns replaces a retry every 30 s for the length of
    /// a flight. The inspector's stage never parks: it is a picture, not a network.</summary>
    static void ApplyParkPolicy(long now)
    {
        if (s_link is not { } link) return;
        bool noRoute = s_hold.Published == NetState.NoNetwork && (OsLevel)Volatile.Read(ref s_os) == OsLevel.None && now >= s_retryParkHoldUntilMs;
        bool park = HoldsLogin || noRoute;
        if (park == s_parkedByUs) return;
        s_parkedByUs = park;
        Log.Info("net", park ? "net.link park (" + (s_forced ? "offline mode" : s_force.Length > 0 ? "force=" + s_force : "no route") + ")" : "net.link unpark");
        if (park) link.Park(); else link.Unpark();
    }

    static void ArmTick(bool on)
    {
        if (on == s_ticking || s_tick is null) return;
        s_ticking = on;
        s_tick.Change(on ? 1_000 : Timeout.Infinite, on ? 1_000 : Timeout.Infinite);
    }

    // ── verbs: UI thread ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>UI THREAD: the user's Retry. Kicks the provider's link and resumes held fetches (<see cref="RetryRequested"/>);
    /// once per 5 s like the link's own kick, so ten presses open one connection. <see cref="Trying"/> holds until evidence
    /// or 5 s.</summary>
    public static void RetryNow()
    {
        long now = Environment.TickCount64;
        if (now - s_lastRetryMs < ConnectivityRules.RetryGapMs) return;
        s_lastRetryMs = now;
        s_tryingUntilMs = now + ConnectivityRules.RetryGapMs;
        Trying.Value = true;
        Log.Info("net", "net.retry");
        if (s_parkedByUs && !HoldsLogin)
        {
            s_retryParkHoldUntilMs = now + ConnectivityRules.LinkWaitMs;   // let the login try before the policy parks it again
            s_parkedByUs = false;
            s_link?.Unpark();
        }
        else s_link?.Kick();
        RetryRequested?.Invoke();
        Evaluate();
    }

    /// <summary>UI THREAD: Offline mode on or off. On: nothing is sent (the Wire gate is armed, the link parked). Off: the
    /// state starts at Connecting (evidence cleared, grace restarted) and the link unparks. Persisting the setting is the
    /// caller's (the toggles write the key, then call this).</summary>
    public static void SetOfflineMode(bool on)
    {
        if (s_forced == on) return;
        s_forced = on;
        OfflineModeOn.Value = on;
        Log.Info("net", "net.offline-mode " + (on ? "on" : "off"));
        if (!on) ClearEvidenceNow();
        ApplyGate();
        Evaluate();
    }

    static void ClearEvidenceNow()
    {
        long now = Environment.TickCount64;
        ClearEvidence(now);
        s_lastLink = LinkKind.Parked;
        s_linkUpMs = 0;
    }

    /// <summary>The Wire gate: armed while Offline mode is on or a diag force keeps the run off the network.</summary>
    static void ApplyGate()
    {
        bool on = s_forced || s_force == "offline";
        if (on == Wire.IsGated) return;
        Wire.Gate(on, s_forced ? "offline mode" : on ? "diag force=offline" : "");
    }

    // ── the inspector's and the diag door's stage ────────────────────────────────────────────────────────────────────

    /// <summary>UI THREAD, the inspector's door: show <paramref name="state"/> and <paramref name="account"/> in place of the
    /// fold (null leaves that half to the fold). Both null puts the fold back. Nothing is parked or gated.</summary>
    internal static void Stage(NetState? state, AccountStanding? account)
    {
        s_stageState = state is not null;
        s_stagedState = state ?? default;
        s_stageAccount = account is not null;
        s_stagedAccount = account ?? default;
        s_staged = s_stageState || s_stageAccount;
        if (s_staged) Log.Info("net", "net.stage " + (state is { } s ? ConnectivityRules.Word(s) : "-") + " account " + (account is { } a ? ConnectivityRules.Word(a) : "-"));
        Evaluate();
    }

    static void StageState(NetState state)
    {
        s_stageFromMs = 0;   // a stage takes effect at once; only a forced start defers (Install)
        s_stageState = true;
        s_stagedState = state;
        s_staged = true;
    }

    /// <summary>A state is staged (the inspector's or the diag door's).</summary>
    internal static bool IsStaged => s_staged;

    /// <summary>The staged account standing, or null when the account is the fold's.</summary>
    internal static AccountStanding? StagedAccount => s_stageAccount ? s_stagedAccount : null;

    /// <summary>UI THREAD, <c>wavee://diag?cmd=net&amp;force=offline|portal|service|off</c>: stage a state in a real window and
    /// keep it across a restart (a file in the profile folder), so a run can quit and start again forced. <c>offline</c> also
    /// arms the Wire gate and parks the link: the run sends nothing. False for an unknown word.</summary>
    internal static bool Force(string word)
    {
        if (word == "off")
        {
            s_force = "";
            WriteForce("");
            Stage(null, null);
            ClearEvidenceNow();
        }
        else
        {
            if (word is not ("offline" or "portal" or "service") || !ConnectivityRules.TryParseState(word, out NetState state)) return false;
            s_force = word;
            WriteForce(word);
            Stage(state, null);
        }
        ApplyGate();
        Evaluate();
        return true;
    }

    /// <summary>The diag force in effect ("" when none).</summary>
    internal static string ForceWord => s_force;

    static string ForcePath => Path.Combine(Platform.LocalFolder, "net-force.txt");

    static string ReadForce()
    {
        try { return File.Exists(ForcePath) ? File.ReadAllText(ForcePath).Trim() : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    static void WriteForce(string word)
    {
        try
        {
            if (word.Length == 0) { if (File.Exists(ForcePath)) File.Delete(ForcePath); }
            else File.WriteAllText(ForcePath, word);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("net", "net: force file not written", ex); }
    }

    // ── the diag snapshot's reads: UI thread ─────────────────────────────────────────────────────────────────────────

    /// <summary>The last transitions, oldest first (at most 20).</summary>
    internal static Transition[] Transitions()
    {
        int n = Math.Min(s_transitionCount, TransitionCap);
        var list = new Transition[n];
        for (int i = 0; i < n; i++) list[i] = s_transitions[(s_transitionCount - n + i) % TransitionCap];
        return list;
    }

    /// <summary>Whether the host runs (a GUI process) or is inert (the headless inspector).</summary>
    internal static bool IsLive => Volatile.Read(ref s_live) != 0;
    /// <summary>The flap guard's verdict and its current hold.</summary>
    internal static (bool Unsteady, int HoldMs) Flapping => (s_hold.Unsteady, s_hold.UnsteadyHoldMs);
    /// <summary>The raw fold's answer before the hold.</summary>
    internal static NetState Raw => s_hold.Raw;
    internal static NetCause LastCause => s_lastCause;
    internal static bool ParkedByUs => s_parkedByUs;
    internal static LinkStanding LinkNow => s_link?.Standing ?? LinkStanding.Parked;
}
