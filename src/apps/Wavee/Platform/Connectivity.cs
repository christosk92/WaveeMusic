// ── Platform/Connectivity.cs ────────────────────────────────────────────────────────────────────────────────────────
// The connectivity model's pure half (docs/plans/wavee/offline-app-behaviour-implementation.md section 4): the two folded
// values (`NetState`, `AccountStanding`), the facts they fold from, the provider's side (`IProviderLink`) and the rules
// (`ConnectivityRules`: `Fold`, `Classify`, `Hold`, `Flap`, `ShowsStrip`). Nothing but `System`: every time is
// `Environment.TickCount64` handed in, so a wall-clock jump never moves a state.
//
// Role: CORE (pure)
//
// The static host (the OS subscription, the evidence counters, the signals, the verbs, the inspector's door) is
// `Platform/Connectivity.Host.cs`. No provider is named here: the account's provider registers an `IProviderLink` at the
// composition root (`App.cs`).

namespace Wavee;

/// <summary>Is there a network the account's provider answers on. Folded apart from <see cref="AccountStanding"/>, because
/// "is there a network" and "who is signed in" fail differently.</summary>
public enum NetState : byte
{
    /// <summary>The account's provider answered recently.</summary>
    Online = 0,
    /// <summary>A launch or a wake inside its grace: nothing is said yet.</summary>
    Connecting = 1,
    /// <summary>No route: the OS has none, or nothing at all answers.</summary>
    NoNetwork = 2,
    /// <summary>A network that answers with its own page (hotel, train, proxy sign-in).</summary>
    Portal = 3,
    /// <summary>The network works; the provider does not answer, or will not sign this device in right now.</summary>
    ServiceDown = 4,
    /// <summary>The user asked for it: nothing is sent.</summary>
    OfflineMode = 5,
}

/// <summary>Who is signed in, as the account's provider says.</summary>
public enum AccountStanding : byte
{
    /// <summary>Signed in, the provider's session is up.</summary>
    Live = 0,
    /// <summary>A credential is stored, the session is not up.</summary>
    Resumable = 1,
    /// <summary>The provider refused the credential, or the user signed out.</summary>
    SignInRequired = 2,
    /// <summary>No account was ever used on this profile (first run).</summary>
    None = 3,
}

/// <summary>The OS's connectivity hint (the Network List Manager's level). A hint only: <see cref="Local"/> alone never
/// takes the app offline.</summary>
public enum OsLevel : byte { Unknown = 0, None = 1, Local = 2, Internet = 3 }

/// <summary>What the provider's own session is doing.</summary>
public enum LinkKind : byte
{
    /// <summary>The session is up.</summary>
    Up = 0,
    /// <summary>Opening or reconnecting, since <see cref="LinkStanding.SinceMs"/>.</summary>
    Retrying = 1,
    /// <summary>Not running and not retrying (never started, or parked with the credential kept).</summary>
    Parked = 2,
    /// <summary>The provider refused this device's sign-in; <see cref="LinkStanding.KeepsCredential"/> says whether the
    /// credential survives (a refusal that keeps it is a service fault, not a sign-in fault).</summary>
    Refused = 3,
}

/// <summary>The provider session's standing: Up | Retrying(sinceMs) | Parked | Refused(keepsCredential).</summary>
public readonly record struct LinkStanding(LinkKind Kind, long SinceMs = 0, bool KeepsCredential = true)
{
    public static LinkStanding Up => new(LinkKind.Up);
    public static LinkStanding Parked => new(LinkKind.Parked);
    public static LinkStanding Retrying(long sinceMs) => new(LinkKind.Retrying, sinceMs);
    public static LinkStanding Refused(long atMs, bool keepsCredential) => new(LinkKind.Refused, atMs, keepsCredential);
}

/// <summary>What the account's provider tells Wavee about its own connection. Wavee never looks inside it.</summary>
internal interface IProviderLink
{
    string ProviderId { get; }
    /// <summary>The {provider} in the strings.</summary>
    string DisplayName { get; }
    /// <summary>Any thread.</summary>
    LinkStanding Standing { get; }
    /// <summary>Any thread.</summary>
    AccountStanding Account { get; }
    /// <summary>Raised on any thread when <see cref="Standing"/> or <see cref="Account"/> may have changed.</summary>
    event Action? Changed;
    /// <summary>Which Wire clients are this provider's evidence.</summary>
    bool OwnsClient(string wireClient);
    /// <summary>"The network may be back": try now.</summary>
    void Kick();
    /// <summary>Stop retrying and keep the credential (no network, or Offline mode).</summary>
    void Park();
    void Unpark();
}

/// <summary>Everything the fold reads. All times are <c>Environment.TickCount64</c>; 0 means "never".</summary>
public readonly record struct NetFacts(
    bool Forced,                        // the Offline mode setting
    OsLevel Os, long OsChangedMs,       // the hint, and when it last changed
    long ProviderOkMs,                  // the last answered provider request, or the session going live
    long ProviderFailMs,                // the last provider request that nothing answered (or refused)
    int ProviderFailsInARow, long ProviderFirstFailMs,
    int ProviderRefusalsInARow,         // answered, but 5xx or 429
    long OtherOkMs,                     // the last answer from any other host (images, lyrics, updates)
    long PortalSeenMs,                  // the last portal evidence
    long LinkWaitingSinceMs,            // the provider's session has been retrying since (0: up, or parked)
    long GraceUntilMs);                 // launch and wake grace

/// <summary>Which fact decided a fold: the transition log names it.</summary>
public enum NetCause : byte
{
    None = 0, Inert, Forced, Portal, OsNone, ProviderOk, Grace, NoEvidence, ProviderRefused, ProviderSilent, LinkWaiting,
    Staged, Held,
}

/// <summary>One HTTP outcome, as <see cref="ConnectivityRules.Classify"/> reads it.</summary>
public enum NetOutcome : byte
{
    /// <summary>Not evidence: a cancel, another host's failure, a request with no answer and no error.</summary>
    Nothing = 0,
    /// <summary>A provider client got an answer below 500 (bar 407 and 429): the line works.</summary>
    ProviderOk,
    /// <summary>A provider client got 5xx or 429: answered, so the internet is proven, but refused.</summary>
    Refusal,
    /// <summary>407, 511 or a foreign answer.</summary>
    Portal,
    /// <summary>A provider client threw (name resolution, connect, secure channel, reset, connect timeout).</summary>
    Silent,
    /// <summary>Any other client got an answer.</summary>
    OtherOk,
}

/// <summary>How a request ended without a status.</summary>
public enum NetError : byte { None = 0, Transport = 1, Cancelled = 2 }

/// <summary>The hold state <see cref="ConnectivityRules.Hold"/> keeps between folds: what is published, since when, the
/// raw answer's age, and the flap guard. A value the host owns on its UI thread.</summary>
public struct NetHold
{
    public NetState Published;
    public long PublishedAtMs;
    public NetState Raw;
    public long RawSinceMs;
    /// <summary>The last three published changes (oldest first), for the flap guard.</summary>
    public long Change0Ms, Change1Ms, Change2Ms;
    /// <summary>3 published changes inside 60 s: a non-online state then stays at least <see cref="UnsteadyHoldMs"/>.</summary>
    public bool Unsteady;
    public int UnsteadyHoldMs;

    public static NetHold Start(long now) => new() { Published = NetState.Connecting, PublishedAtMs = now, Raw = NetState.Connecting, RawSinceMs = now };
}

/// <summary>A packed reading of the published values, safe from any thread (one int behind <c>Volatile</c>).</summary>
public readonly record struct NetSnapshot(NetState State, AccountStanding Account, bool Steady, bool Staged)
{
    /// <summary>No byte may leave for the network now (no route, a portal, or Offline mode).</summary>
    public bool Offline => State is NetState.NoNetwork or NetState.Portal or NetState.OfflineMode;

    internal int Pack() => 1 << 16 | (int)State | (int)Account << 4 | (Steady ? 1 << 8 : 0) | (Staged ? 1 << 9 : 0);

    internal static NetSnapshot Unpack(int p) => (p & 1 << 16) == 0
        ? new NetSnapshot(NetState.Connecting, AccountStanding.None, false, false)
        : new NetSnapshot((NetState)(p & 0xF), (AccountStanding)(p >> 4 & 0xF), (p & 1 << 8) != 0, (p & 1 << 9) != 0);
}

public static class ConnectivityRules
{
    public const int DownHoldMs = 2_000, FailCount = 3, FailSpanMs = 8_000, LinkWaitMs = 10_000, GraceMs = 8_000;

    /// <summary>Up is evidence: one proper provider answer, then this long with no silent failure.</summary>
    public const int UpHoldMs = 3_000;
    /// <summary>The flap guard: <see cref="FlapChanges"/> published changes inside <see cref="FlapWindowMs"/> make the state
    /// unsteady; a non-online state then stays <see cref="FlapHoldMs"/>, doubling to <see cref="FlapHoldMaxMs"/>; it clears
    /// after <see cref="FlapClearMs"/> with no change.</summary>
    public const int FlapChanges = 3, FlapWindowMs = 60_000, FlapHoldMs = 30_000, FlapHoldMaxMs = 120_000, FlapClearMs = 300_000;
    /// <summary><c>Steady</c>: <c>Online</c> unbroken for this long (<see cref="SteadyUnsteadyMs"/> while unsteady).</summary>
    public const int SteadyMs = 10_000, SteadyUnsteadyMs = 30_000;
    /// <summary>The user's Retry and the link kick: at most once per this long.</summary>
    public const int RetryGapMs = 5_000;
    /// <summary>Faults in the first this-long after a wake are not counted (the transfer plan's rule, 9.2).</summary>
    public const int WakeQuietMs = 10_000;

    /// <summary>The raw answer. Pure; all times are Environment.TickCount64. Hold and Flap shape what is published.</summary>
    public static NetState Fold(in NetFacts f, long now) => Fold(in f, now, out _);

    /// <summary><see cref="Fold(in NetFacts, long)"/>, naming the fact that decided it.</summary>
    public static NetState Fold(in NetFacts f, long now, out NetCause why)
    {
        if (f.Forced) { why = NetCause.Forced; return NetState.OfflineMode; }
        if (f.PortalSeenMs != 0 && f.PortalSeenMs > f.ProviderOkMs) { why = NetCause.Portal; return NetState.Portal; }   // until the provider answers as itself
        if (f.Os == OsLevel.None && now - f.OsChangedMs >= DownHoldMs) { why = NetCause.OsNone; return NetState.NoNetwork; }
        if (f.ProviderOkMs != 0 && f.ProviderOkMs >= f.ProviderFailMs) { why = NetCause.ProviderOk; return NetState.Online; }   // the newest evidence is good
        if (now < f.GraceUntilMs) { why = NetCause.Grace; return NetState.Connecting; }

        bool refusing = f.ProviderRefusalsInARow >= FailCount;
        bool failsSilent = f.ProviderFailsInARow >= FailCount && now - f.ProviderFirstFailMs >= FailSpanMs;
        bool linkSilent = f.LinkWaitingSinceMs != 0 && now - f.LinkWaitingSinceMs >= LinkWaitMs;
        if (!refusing && !failsSilent && !linkSilent)   // one slow call is not an outage
        {
            why = f.ProviderOkMs != 0 ? NetCause.ProviderOk : NetCause.NoEvidence;
            return f.ProviderOkMs != 0 ? NetState.Online : NetState.Connecting;
        }

        why = refusing ? NetCause.ProviderRefused : failsSilent ? NetCause.ProviderSilent : NetCause.LinkWaiting;
        bool internetProven = refusing || f.OtherOkMs > f.ProviderFirstFailMs || f.Os == OsLevel.Internet;
        return internetProven ? NetState.ServiceDown : NetState.NoNetwork;
    }

    /// <summary>One HTTP outcome as evidence. <paramref name="provider"/>: the client is the account provider's
    /// (<see cref="IProviderLink.OwnsClient"/>). A 401, 403 or 404 is an answer: the line works. PURE.</summary>
    public static NetOutcome Classify(bool provider, int status, NetError error)
    {
        if (error == NetError.Cancelled) return NetOutcome.Nothing;
        if (status is 407 or 511) return NetOutcome.Portal;
        if (error == NetError.Transport) return provider ? NetOutcome.Silent : NetOutcome.Nothing;   // one image host down is not a state
        if (status <= 0) return NetOutcome.Nothing;
        if (!provider) return NetOutcome.OtherOk;
        return status >= 500 || status == 429 ? NetOutcome.Refusal : NetOutcome.ProviderOk;
    }

    /// <summary>The published answer from the raw one: the up-hold, the launch grace and the flap guard, all here. Updates
    /// <paramref name="h"/>; returns what is published now. PURE (the clock is passed in).
    /// <list type="bullet">
    /// <item>Offline mode on or off, and the end of a launch's <c>Connecting</c>, are published at once (the first evidence
    /// either way ends the grace).</item>
    /// <item>To <c>Online</c>: from <c>Portal</c> at once (the user finished the sign-in page); otherwise after
    /// <see cref="UpHoldMs"/> of raw <c>Online</c> with no silent failure, and while unsteady not before the state has
    /// stood <see cref="NetHold.UnsteadyHoldMs"/>.</item>
    /// <item>To <c>Connecting</c> (a wake's grace): only from <c>Online</c>; a down state stays until evidence.</item>
    /// <item>To a down state: at once; the fold already debounced it (2 s of no route, 3 failures over 8 s, 10 s retrying).</item>
    /// </list></summary>
    public static NetState Hold(ref NetHold h, NetState raw, in NetFacts f, long now)
    {
        if (raw != h.Raw) { h.Raw = raw; h.RawSinceMs = now; }
        if (raw == NetState.Online && f.ProviderFailMs > h.RawSinceMs) h.RawSinceMs = f.ProviderFailMs;   // a silent failure restarts the up-hold
        if (h.Unsteady && now - h.Change2Ms >= FlapClearMs) { h.Unsteady = false; h.UnsteadyHoldMs = 0; }
        if (raw == h.Published || !Admit(in h, raw, now)) return h.Published;
        Flap(ref h, now);
        h.Published = raw;
        h.PublishedAtMs = now;
        return raw;
    }

    static bool Admit(in NetHold h, NetState raw, long now)
    {
        if (raw == NetState.OfflineMode || h.Published == NetState.OfflineMode) return true;   // the user's word is immediate
        if (h.Published == NetState.Connecting) return true;
        return raw switch
        {
            NetState.Online => h.Published == NetState.Portal
                || (now - h.RawSinceMs >= UpHoldMs && (!h.Unsteady || now - h.PublishedAtMs >= h.UnsteadyHoldMs)),
            NetState.Connecting => h.Published == NetState.Online,
            _ => true,
        };
    }

    /// <summary>Record one published change; the third inside <see cref="FlapWindowMs"/> makes the state unsteady, and each
    /// further one while unsteady doubles the hold up to <see cref="FlapHoldMaxMs"/>. PURE.</summary>
    public static void Flap(ref NetHold h, long now)
    {
        h.Change0Ms = h.Change1Ms;
        h.Change1Ms = h.Change2Ms;
        h.Change2Ms = now;
        if (h.Change0Ms == 0 || now - h.Change0Ms > FlapWindowMs) return;
        h.UnsteadyHoldMs = h.Unsteady ? Math.Min(h.UnsteadyHoldMs * 2, FlapHoldMaxMs) : FlapHoldMs;
        h.Unsteady = true;
    }

    /// <summary><c>Online</c> unbroken for <see cref="SteadyMs"/> (<see cref="SteadyUnsteadyMs"/> while unsteady): the outbox
    /// and the fetch resume wait for it. PURE.</summary>
    public static bool IsSteady(in NetHold h, long now)
        => h.Published == NetState.Online && now - h.PublishedAtMs >= (h.Unsteady ? SteadyUnsteadyMs : SteadyMs);

    /// <summary>The shell's caution lane is up: a state that is not online, for an account that can still use its saved
    /// pages (with no sign-in, the sign-in surface owns the window instead). PURE.</summary>
    public static bool ShowsStrip(NetState state, AccountStanding account)
        => state is NetState.NoNetwork or NetState.Portal or NetState.ServiceDown or NetState.OfflineMode
           && account is AccountStanding.Live or AccountStanding.Resumable;

    /// <summary>The words the inspector and the diag door take: online|connecting|offline|portal|service|mode.</summary>
    public static bool TryParseState(string word, out NetState state)
    {
        switch (word)
        {
            case "online": state = NetState.Online; return true;
            case "connecting": state = NetState.Connecting; return true;
            case "offline": state = NetState.NoNetwork; return true;
            case "portal": state = NetState.Portal; return true;
            case "service": state = NetState.ServiceDown; return true;
            case "mode": state = NetState.OfflineMode; return true;
            default: state = default; return false;
        }
    }

    /// <summary>live|resumable|signin|none.</summary>
    public static bool TryParseAccount(string word, out AccountStanding account)
    {
        switch (word)
        {
            case "live": account = AccountStanding.Live; return true;
            case "resumable": account = AccountStanding.Resumable; return true;
            case "signin": account = AccountStanding.SignInRequired; return true;
            case "none": account = AccountStanding.None; return true;
            default: account = default; return false;
        }
    }

    /// <summary>The word of <paramref name="state"/> (the inverse of <see cref="TryParseState"/>).</summary>
    public static string Word(NetState state) => state switch
    {
        NetState.Online => "online", NetState.Connecting => "connecting", NetState.NoNetwork => "offline",
        NetState.Portal => "portal", NetState.ServiceDown => "service", NetState.OfflineMode => "mode", _ => "?",
    };

    /// <summary>The word of <paramref name="account"/> (the inverse of <see cref="TryParseAccount"/>).</summary>
    public static string Word(AccountStanding account) => account switch
    {
        AccountStanding.Live => "live", AccountStanding.Resumable => "resumable", AccountStanding.SignInRequired => "signin",
        AccountStanding.None => "none", _ => "?",
    };
}
