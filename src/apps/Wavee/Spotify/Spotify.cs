// ── Spotify/Spotify.cs ─────────────────────────────────────────────────────────────────────────────────────────────
// Session struct, AP keepalive, Shannon, DH, hashcash, PKCE, base62, dealer frame, request fold
//
// Role: CORE
// Owner: D
// Wave: 2
// Budget: 1400 lines
// Spec: plan
//
// THE PROTOCOL, WITHOUT A SOCKET. Everything Spotify's wire demands that is a *decision* rather than an I/O call
// lives here: the session state machine, the AP keepalive (B6), the Shannon packet codec, the AP handshake fold, the
// two proof-of-work puzzles, the dealer frame parse, the audio-key packet shapes, and the request fold that turns "I
// want the album page" into (verb, host, path, header set, body). `Spotify.Session.cs` (SHELL) owns the threads and the sockets and
// calls in here; `Spotify.Api.cs` (owner F) is one function per request over `Build`.
//
// The rules this file is written under (design record §5.11/§5.12, P1-P16 / C1-C10):
//   P8/P9  no allocation after warm-up, no LINQ, no closures, no async, no boxing. Spans in, spans out: every
//          routine that produces bytes or characters writes into a buffer the caller owns and returns the length.
//          The four allocating exceptions are named where they happen and all four are once-per-login:
//          `Handshake.PublicKey`/`SharedSecret` (BigInteger.ModPow), `Handshake.VerifyGs` (RSA), and
//          `DealerFrame.Parse` ONLY when the frame is gzipped (GZipStream over the caller's scratch array).
//   P4     the batch is the API: `Build` takes the whole request, never a field at a time.
//   C1     nothing here touches a table, an edge, a signal or the interner. The SHELL decodes on its own thread and
//          posts; the UI drain is the only writer. `Session` is a VALUE — a shell reads a snapshot, never a field.
//   C2     inputs are values. `Step(ref Session, in SessionEvent)` is the whole state machine, and every transition
//          in it is a test in `SpotifyCoreTests`.
//   C4     an epoch bumps whenever a shell must abandon in-flight work; an answer stamped with an older epoch is
//          dropped rather than applied. B4: the two transports have their OWN epochs — `Session.ApEpoch` for the AP
//          channel, `Session.Epoch` for the dealer (and the login above both) — so one socket's reset abandons only that
//          socket's work, and a stale word from one never touches the other (`IsStale`, checked first in `Step`).
//
// WHY THE TOKENS ARE SPANS AND NOT STRINGS. A session's secrets (the access token, the client token, the connection
// id, the resolved hosts) are read by the HTTP and websocket shells, on their own threads. `StringId` cannot cross
// that line — `Entities/Store.cs`'s header states the rule: "the store thread NEVER resolves", because a released id
// is recycled 16 ticks later. So the text lives in `Spotify.Text`, an APPEND-ONLY UTF-8 arena (Spotify.Session.cs):
// an entry is written once and never moved or overwritten, growth copies into a larger array while leaving the old
// one intact, and a reader that took the array reference keeps reading valid bytes forever. A `TokenRef` is (offset,
// length) into it. `StringId` is kept for the three fields the UI itself paints (username, country, product).

using System.Buffers.Binary;
using System.Buffers.Text;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using FluentGpu.Foundation;

namespace Wavee;

public static partial class Spotify
{
    // ── 1. the session as a value ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Where the session is. Until this login's welcome the ladder is strictly ordered and it is the AP's: every
    /// phase from <see cref="SessionPhase.Resolving"/> to <see cref="SessionPhase.Authenticating"/> is one step of the AP
    /// thread's procedure. From the welcome on, the phase follows the DEALER (B4) — <see cref="SessionPhase.Online"/> while
    /// it holds a connection id, <see cref="SessionPhase.Reconnecting"/> while it does not — and an AP reset reconnects under
    /// <see cref="Session.Ap"/> without moving it.</summary>
    public enum SessionPhase : byte
    {
        /// <summary>Nothing is running. The resting state, and the state a logout returns to.</summary>
        Offline = 0,
        /// <summary>Asking apresolve for access points / spclient / dealer hosts.</summary>
        Resolving = 1,
        /// <summary>A TCP socket is opening to an access point.</summary>
        Connecting = 2,
        /// <summary>ClientHello sent; the DH exchange and the RSA check are in flight.</summary>
        Handshaking = 3,
        /// <summary>The Shannon channel is up and the credential has been presented.</summary>
        Authenticating = 4,
        /// <summary>Welcome received; the client-token and the login5 access token are being minted and the dealer is
        /// opening for the first time.</summary>
        Minting = 5,
        /// <summary>The account is signed in — this login's AP welcome was a Premium one and a bearer is held — AND the dealer
        /// holds a connection id: this device is a Connect device, and requests may be built.
        /// <para>B4: the AP is NOT part of it once the login is done. An AP reset (~29 a day, <c>SocketException 10054</c>)
        /// leaves the session Online, because nothing that reads Online needs the AP — requests ride the bearer over HTTPS,
        /// Connect rides the dealer — and the one thing that does, the audio key, answers <c>Offline</c> by itself while
        /// <see cref="Session.Ap"/> is not <see cref="LinkPhase.Up"/>. A dealer drop DOES leave Online, because the
        /// consumers keyed on Online's edge and on <see cref="Session.Epoch"/> (the library's reconnect sync, the feeds,
        /// Playback's <c>SessionOnline</c>) are recovering exactly what a lost dealer connection may have carried.</para>
        /// <para>The one Online with no transport at all is <c>--fake</c>'s (<see cref="SessionEventKind.FakeOnline"/>).</para></summary>
        Online = 6,
        /// <summary>Something the session needs dropped and is serving its backoff or retrying: the dealer (the session had
        /// been, or was about to be, Online), or the AP while the session was not yet Online (the login ladder, or its first
        /// mint). Each transport climbs its own ladder (<see cref="Session.Ap"/>, <see cref="Session.Dealer"/>).</summary>
        Reconnecting = 7,
        /// <summary>Terminal for this credential: see <see cref="Session.Fault"/>. Only a new login leaves it.</summary>
        Failed = 8,
    }

    /// <summary>One transport's own ladder (B4). The AP channel and the dealer websocket each have one: each drops, backs
    /// off and reconnects on its own, and neither's reset moves the other.</summary>
    public enum LinkPhase : byte
    {
        /// <summary>Not running and not owed: no session, a teardown, or (the dealer) not yet opened in this login.</summary>
        Down = 0,
        /// <summary>Its thread is opening it — the AP: apresolve, connect, handshake, login; the dealer: the wss handshake up
        /// to the pusher's hello.
        /// <para>The dealer's <c>Opening</c> is bounded by <see cref="DealerHelloRules.HelloDeadlineMs"/>: a socket that is
        /// open but never registered (no pusher hello) is dropped by its own thread and climbs the dealer ladder like any
        /// drop, with <see cref="SessionFault.Protocol"/> (dealer-hello-rca.md).</para></summary>
        Opening = 1,
        /// <summary>Open. The AP: logged in (the welcome arrived), its pump answering pings and routing audio keys. The
        /// dealer: a connection id is held.</summary>
        Up = 2,
        /// <summary>It dropped; its OWN backoff is being served before its own retry.</summary>
        Waiting = 3,
    }

    /// <summary>Which transport an event belongs to (B4) — and therefore which epoch it must carry to be folded
    /// (<see cref="IsStale"/>).</summary>
    public enum SessionLink : byte
    {
        /// <summary>Not a transport's event: a login, a sign-out, a disconnect, <c>--fake</c>, and the two token mints —
        /// a bearer and an attestation belong to the LOGIN, not to a socket (an api thread's 401 re-mint posts one too).</summary>
        None = 0,
        /// <summary>The AP thread's: its ladder, its welcome or refusal, its drop, and its retry. Carries
        /// <see cref="Session.ApEpoch"/>.</summary>
        Ap = 1,
        /// <summary>The dealer thread's: its hello, its drop, and its retry. Carries <see cref="Session.Epoch"/>.</summary>
        Dealer = 2,
    }

    /// <summary>Why the session stopped. A fault is what the UI reports and what decides whether the stored credential
    /// survives: only <see cref="SessionFault.CredentialRejected"/> (a bad-credentials verdict CONFIRMED against a fresh
    /// access point, D24) and a definitely-Free <see cref="SessionFault.NotPremium"/> (D12) clear it — 0.2.9's rule, and
    /// its reason: a connectivity blip must never wipe a valid credential.</summary>
    public enum SessionFault : byte
    {
        None = 0, NoCredential, CredentialRejected, NoAccessPoint, Network, Protocol, TokenRefused, NotPremium,
        /// <summary>The AP refused the login for a reason that is NOT a verdict on the credential (a protocol error, a
        /// travel restriction, "could not validate", an unreadable failure). The credential is KEPT (D24): the chip offers
        /// Reconnect, never a sign-in.</summary>
        LoginRefused,
    }

    /// <summary>The account's product tier, from the AP's ProductInfo push (cmd 0x50) — the authoritative source
    /// (0.2.9 `SpotifyLiveLogin`: a missing push is treated as Free, never optimistically as Premium).</summary>
    public enum Tier : byte { Unknown = 0, Free = 1, Premium = 2 }

    /// <summary>A slice of the session text arena. Valid for the life of the process once written (file header).</summary>
    public readonly record struct TokenRef(int Offset, int Length)
    {
        public bool IsEmpty => Length == 0;
    }

    /// <summary>THE session, as a value. Copied out of <c>Spotify.Current</c> by whoever reads it, folded by
    /// <see cref="Step"/>, published by the shell. No references, so a copy is a memcpy and a reader on another
    /// thread cannot observe half a transition (the publication swaps an immutable box).</summary>
    public struct Session
    {
        public SessionPhase Phase;
        public SessionFault Fault;
        public Tier Tier;
        /// <summary>THE session epoch (C4) — and the dealer's. It bumps when the login itself is abandoned (a new login, a
        /// refusal, a sign-out, a disconnect) AND when the dealer drops; never when only the AP does (B4). Everything the
        /// dealer delivered is stamped with it — the Connect mailbox (<c>Connect.Item.Epoch</c>, dropped by
        /// <c>Playback.Host</c> once stale), and it keys the library's reconnect sync (<c>LibrarySyncRules</c>) and the
        /// feeds' once-per-session refresh — because each of those describes, or must re-read, what that dealer connection
        /// carried. The dealer thread's events (<see cref="SessionLink.Dealer"/>) carry it.</summary>
        public uint Epoch;
        /// <summary>The AP channel's epoch (B4): bumps with <see cref="Epoch"/> when the login is abandoned, and ALONE when
        /// the AP drops. The AP thread's events (<see cref="SessionLink.Ap"/>) carry it; nothing above the shell reads it,
        /// because nothing above the shell ever sees an AP frame.</summary>
        public uint ApEpoch;
        /// <summary>The AP channel's own ladder (B4).</summary>
        public LinkPhase Ap;
        /// <summary>The dealer websocket's own ladder (B4). <see cref="LinkPhase.Up"/> exactly while
        /// <see cref="ConnectionId"/> is held.</summary>
        public LinkPhase Dealer;
        /// <summary>Consecutive failed attempts of each transport. Each climbs its own backoff ladder (<see cref="BackoffMs"/>)
        /// and is reset by its own success — the AP's by a welcome, the dealer's by a hello.</summary>
        public uint ApAttempt, DealerAttempt;
        /// <summary>This login's AP welcome was a Premium one: the account is signed in. From here an AP drop is a transport
        /// event that moves only <see cref="Ap"/> (B4) and the AP's ladder events stop walking <see cref="Phase"/>. Cleared
        /// only by what ends the login — a new login, a refusal, a sign-out, a disconnect — never by a drop.</summary>
        public bool LoggedIn;

        // identity the UI paints — interned on the UI thread, never resolved off it (C1).
        public StringId Username, Country, Product;

        // text the shells read as spans — append-only arena, safe from any thread (file header).
        public TokenRef DeviceId, ClientId, Locale, AccessToken, ClientToken, ConnectionId, SpclientHost, DealerHost;

        /// <summary>Unix ms after which <see cref="AccessToken"/> must be re-minted. 0 = none held.</summary>
        public long AccessExpiresAtMs;
        /// <summary>Unix ms after which <see cref="ClientToken"/> must be re-minted. 0 = none held.</summary>
        public long ClientTokenExpiresAtMs;

        // the server clock: serverNow = localNow + ClockOffsetMs, iff ClockSynced (the drift check reads it).
        public long ClockOffsetMs, ClockRttMs;
        public bool ClockSynced, ClockProbed;

        /// <summary>A reusable credential is on disk for this account.</summary>
        public bool HasCredential;

        /// <summary>Signed in with the dealer up — see <see cref="SessionPhase.Online"/>. The AP may be reconnecting (B4):
        /// read <see cref="Ap"/> for that.</summary>
        public readonly bool IsOnline => Phase == SessionPhase.Online;
    }

    /// <summary>What happened, as a value (C2). Everything a shell learns becomes one of these and is folded on the
    /// UI thread; nothing else writes a session field. Which transport owns each is <see cref="LinkOf"/>.</summary>
    public enum SessionEventKind : byte
    {
        None = 0,
        /// <summary>A login was asked for. <c>Flag</c> = a stored credential is present.</summary>
        Login,
        /// <summary>apresolve answered. <c>Text</c> = the spclient host, <c>Text2</c> = the dealer host.</summary>
        Hosts,
        /// <summary>The TCP socket is open to an access point.</summary>
        Connected,
        /// <summary>The Shannon channel is negotiated (gs verified, keys derived).</summary>
        HandshakeOk,
        /// <summary>APWelcome. <c>Id</c> = username, <c>Id2</c> = country, <c>Id3</c> = product, <c>Number</c> = tier.
        /// Anything but a confirmed Premium tier is refused here (the Premium gate, D12) — on a login's FIRST welcome. An AP
        /// reconnect's welcome whose product packet came late (tier Unknown) keeps the tier that first welcome settled; only
        /// a Free verdict ends the login from a reconnect.</summary>
        Welcome,
        /// <summary>The AP refused the login. Terminal. <c>Number</c> = a <see cref="RejectVerdict"/>: only
        /// <see cref="RejectVerdict.Definitive"/> and <see cref="RejectVerdict.NotPremium"/> clear the stored credential;
        /// the default, <see cref="RejectVerdict.Transient"/>, keeps it (D24).</summary>
        AuthRejected,
        /// <summary>The client-token was minted. <c>Text</c> = the token, <c>Number</c> = expiry (unix ms).</summary>
        ClientTokenMinted,
        /// <summary>login5 answered. <c>Text</c> = the access token, <c>Number</c> = expiry (unix ms).</summary>
        AccessTokenMinted,
        /// <summary>The dealer websocket is up and sent its connection id. <c>Text</c> = the id.</summary>
        DealerOnline,
        /// <summary>The AP channel dropped (a reset, a timeout, a failed mint on its thread). <c>Number</c> = a
        /// <see cref="SessionFault"/>. Reconnects the AP ALONE (B4): the dealer, its connection id and
        /// <see cref="Session.Epoch"/> are untouched.</summary>
        ApDropped,
        /// <summary>The dealer websocket dropped. <c>Number</c> = a <see cref="SessionFault"/>. Reconnects the dealer ALONE
        /// (B4); its connection id goes with its socket, so the next one owes a hello (B3).</summary>
        DealerDropped,
        /// <summary>The AP's backoff elapsed; try the AP again.</summary>
        ApRetry,
        /// <summary>The dealer's backoff elapsed; try the dealer again.</summary>
        DealerRetry,
        /// <summary>The OS says the network may be back (a wake from sleep, an address change): every link that is only
        /// WAITING for its backoff tries now, with its ladder reset so a kick that lands before the network is really up
        /// retries in 3 s, not 30. A link that is Opening or Up ignores it, so a flapping adapter can never stack sockets.
        /// A session-level event: no epoch, never stale.</summary>
        LinksKick,
        /// <summary>The user signed out: close everything and WIPE the stored credential.</summary>
        Logout,
        /// <summary>Close the session and forget its tokens, but KEEP the stored credential — a shutdown, a headless run
        /// ending, a "go offline". Only <see cref="Logout"/> (and a genuine rejection) ever clears the credential.</summary>
        Disconnect,
        /// <summary>`--fake` (G-065): present as signed in with the seeded profile — no socket, no credential slot, no
        /// login5. <c>Id</c>/<c>Id2</c>/<c>Id3</c> = username/country/product, exactly like <see cref="Welcome"/>, but the
        /// tier is always Premium (the demo previews every gated surface) and no effect follows: the offline seed is
        /// already the app's whole "backend". One-way — nothing ever leaves this phase except a fresh <c>--fake</c> launch.</summary>
        FakeOnline,
    }

    /// <summary>One folded event. A value with no spans, so a shell can post it across a thread (C2).
    /// <para><c>Epoch</c> is the epoch of the transport that produced it (B4, <see cref="LinkOf"/>): an AP event carries
    /// <see cref="Session.ApEpoch"/> as its thread started with it, a dealer event <see cref="Session.Epoch"/>, a retry the
    /// epoch its backoff was armed for. One whose transport has moved on since is folded to nothing
    /// (<see cref="IsStale"/>). A session-level event leaves it 0 and it is never read.</para></summary>
    public readonly record struct SessionEvent(
        SessionEventKind Kind,
        StringId Id = default, StringId Id2 = default, StringId Id3 = default,
        TokenRef Text = default, TokenRef Text2 = default,
        long Number = 0, bool Flag = false, uint Epoch = 0);

    /// <summary>What the shell must start or stop after a fold. A SET, not a list: ten events in one drain produce
    /// one union, so a burst opens one socket (C3).</summary>
    [Flags]
    public enum SessionEffects : uint
    {
        None = 0,
        /// <summary>Start the AP thread for <see cref="Session.ApEpoch"/> — apresolve first, then the rest of its one
        /// straight-line procedure. A login's first step, and the AP's retry.</summary>
        ResolveHosts = 1 << 0,
        OpenAp = 1 << 1,
        MintClientToken = 1 << 2,
        MintAccessToken = 1 << 3,
        /// <summary>Start the dealer thread for <see cref="Session.Epoch"/>: once per login on its first bearer, and the
        /// dealer's retry.</summary>
        OpenDealer = 1 << 4,
        /// <summary>Persist the reusable credential the welcome carried.</summary>
        SaveCredential = 1 << 5,
        /// <summary>Wipe the stored credential — ONLY on a sign-out, a confirmed bad-credentials verdict or a Free account.</summary>
        ClearCredential = 1 << 6,
        /// <summary>Serve <see cref="BackoffMs"/> of <see cref="Session.ApAttempt"/>, then post
        /// <see cref="SessionEventKind.ApRetry"/> stamped with the AP epoch it was armed for.</summary>
        ApBackoff = 1 << 7,
        /// <summary>Abandon the AP epoch (C4): cancel its thread, close its socket, fail its audio-key waiters. The dealer
        /// is not touched (B4).</summary>
        CloseAp = 1 << 8,
        /// <summary>The account is known: copy its market into <c>Api.Market</c> and switch the catalog to the signed-in
        /// scope (<see cref="WelcomeScope"/>) — the promise <c>Platform.Scope</c>'s doc makes (headless plan §1.6 item 2).</summary>
        Welcome = 1 << 9,
        /// <summary>A fresh dealer connection id: announce this device to connect-state (the hello PUT, headless plan §1.6
        /// item 5). Owed to every NEW connection id (B3) — a dealer reconnect announces again; an AP reconnect never
        /// produces one (B4).</summary>
        AnnounceDevice = 1 << 10,
        /// <summary>The account is gone from this PC (a sign-out, a confirmed rejection, a Free account refused): release
        /// playback ownership and take the account's OS surfaces down — the jump-list recents and every scheduled toast
        /// (G-036/G-037). Always travels with <see cref="ClearCredential"/>.</summary>
        SignedOut = 1 << 11,
        /// <summary>Abandon the dealer epoch (C4): cancel its thread and its keepalive, close its socket, and empty the Connect
        /// mailbox — every queued cluster describes a connection that no longer exists (G-036). The AP is not touched (B4).</summary>
        CloseDealer = 1 << 12,
        /// <summary>Serve <see cref="BackoffMs"/> of <see cref="Session.DealerAttempt"/>, then post
        /// <see cref="SessionEventKind.DealerRetry"/> stamped with the dealer epoch it was armed for.</summary>
        DealerBackoff = 1 << 13,
        /// <summary>The LOGIN ended — a sign-out, a disconnect, a refusal, a login over a running one: both transports go.
        /// The fold only ever returns both close bits together for one of those, never for two drops (each drop is its own
        /// event and its own fold), which is how the shell knows to cancel the login's token mints too.</summary>
        CloseAll = CloseAp | CloseDealer,
    }

    /// <summary>The transport <paramref name="kind"/> belongs to — the epoch it must carry (B4). PURE.</summary>
    public static SessionLink LinkOf(SessionEventKind kind) => kind switch
    {
        SessionEventKind.Hosts or SessionEventKind.Connected or SessionEventKind.HandshakeOk or SessionEventKind.Welcome
            or SessionEventKind.AuthRejected or SessionEventKind.ApDropped or SessionEventKind.ApRetry => SessionLink.Ap,
        SessionEventKind.DealerOnline or SessionEventKind.DealerDropped or SessionEventKind.DealerRetry => SessionLink.Dealer,
        _ => SessionLink.None,
    };

    /// <summary>Is <paramref name="e"/> a transport's word from an epoch of THAT transport the session has already
    /// abandoned (B4)? A dead AP thread's late drop, welcome or refusal; a dead dealer's late hello or drop; a retry armed
    /// before a sign-out. <see cref="Step"/> folds it to nothing, so the other transport never hears of it. PURE.</summary>
    public static bool IsStale(in Session s, in SessionEvent e) => LinkOf(e.Kind) switch
    {
        SessionLink.Ap => e.Epoch != s.ApEpoch,
        SessionLink.Dealer => e.Epoch != s.Epoch,
        _ => false,
    };

    /// <summary>THE state machine. Pure: same session + same event ⇒ same session + same effects, no clock, no socket,
    /// no allocation. Every transition in it is a test. (Its one read outside its arguments, <see cref="SameText"/>, is of
    /// the append-only text arena, where the bytes behind a slice never change once written.)
    /// <para>B4, the two transports: the AP and the dealer each have their own <see cref="LinkPhase"/>, epoch and backoff.
    /// An AP reset reconnects the AP only — the dealer, its connection id and <see cref="Session.Epoch"/> stay, so nothing
    /// re-announces and nothing re-syncs; a dealer drop reconnects the dealer only, and its new connection id owes the hello
    /// (B3). The login — the credential, the account, the bearer — is shared, and only what ends it closes both.</para></summary>
    public static SessionEffects Step(ref Session s, in SessionEvent e)
    {
        if (IsStale(in s, in e)) return SessionEffects.None;

        switch (e.Kind)
        {
            case SessionEventKind.Login:
            {
                // A login over a session still running is a restart: its transports go first, or the old epochs' threads
                // would go on holding sockets whose every later word this fold now refuses as stale.
                bool resting = s.Phase is SessionPhase.Offline or SessionPhase.Failed;
                SessionEffects close = resting ? SessionEffects.None : SessionEffects.CloseAll;
                EndTransports(ref s);
                s.ApAttempt = 0;
                s.DealerAttempt = 0;
                s.HasCredential = e.Flag;
                if (!e.Flag) { s.Phase = SessionPhase.Failed; s.Fault = SessionFault.NoCredential; return close; }
                s.Phase = SessionPhase.Resolving;
                s.Fault = SessionFault.None;
                s.Ap = LinkPhase.Opening;
                return close | SessionEffects.ResolveHosts;
            }

            case SessionEventKind.Hosts:
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                s.SpclientHost = e.Text;
                s.DealerHost = e.Text2;
                // Before this login's welcome the AP's ladder IS the session's; after it, an AP reconnect walks its own
                // ladder under `s.Ap` and the session's phase does not move (B4).
                if (!s.LoggedIn) s.Phase = SessionPhase.Connecting;
                return SessionEffects.OpenAp;

            case SessionEventKind.Connected:
                if (s.LoggedIn || s.Phase != SessionPhase.Connecting) return SessionEffects.None;
                s.Phase = SessionPhase.Handshaking;
                return SessionEffects.None;

            case SessionEventKind.HandshakeOk:
                if (s.LoggedIn || s.Phase != SessionPhase.Handshaking) return SessionEffects.None;
                s.Phase = SessionPhase.Authenticating;
                return SessionEffects.None;

            case SessionEventKind.Welcome:
            {
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                var tier = (Tier)(byte)e.Number;
                // An AP RECONNECT (the account already signed in by this login's Premium welcome) whose ProductInfo (0x50)
                // missed its 3 s trailer window reads Unknown. That is not a verdict on the account (D24's reason), and under
                // the gate below it used to end the WHOLE login — the one way left, after B4, for an AP reset to take the
                // session out of Online. The tier this login's first welcome settled stands, and with it the product the UI
                // paints; only a first login needs the packet.
                bool lateProduct = tier == Tier.Unknown && s.LoggedIn;
                s.Username = e.Id;
                s.Country = e.Id2;
                if (!lateProduct)
                {
                    s.Product = e.Id3;
                    s.Tier = tier;
                }
                s.ApAttempt = 0;
                if (s.Tier != Tier.Premium)
                {
                    // THE PREMIUM GATE (D12, 0.2.9 `LiveSessionHost`): only a CONFIRMED Premium product streams. A known
                    // Free account is refused and its credential wiped, so the next launch cannot resume straight back into
                    // the wall. An UNKNOWN tier on a FIRST login (the 0x50 trailer missed its window) is refused too — never
                    // optimistically Premium — but its credential is KEPT: a late packet is not a verdict on the account
                    // (D24's reason). A verdict (Free) ends the login whichever welcome carried it — a reconnect's included.
                    bool free = s.Tier == Tier.Free;
                    EndTransports(ref s);
                    s.Phase = SessionPhase.Failed;
                    s.Fault = SessionFault.NotPremium;
                    s.HasCredential = s.HasCredential && !free;
                    return SessionEffects.CloseAll
                         | (free ? SessionEffects.ClearCredential | SessionEffects.SignedOut : SessionEffects.None);
                }
                s.HasCredential = true;
                s.Ap = LinkPhase.Up;
                // The FIRST welcome of this login signs the account in and moves the ladder on; a reconnect's welcome (the
                // AP came back under an account already signed in) moves only the AP (B4).
                bool firstWelcome = !s.LoggedIn;
                if (firstWelcome)
                {
                    s.LoggedIn = true;
                    s.Phase = SessionPhase.Minting;
                }
                SessionEffects welcome = SessionEffects.SaveCredential | SessionEffects.MintClientToken | SessionEffects.Welcome;
                // A working AP proves the network is up: a dealer still waiting out its backoff (up to 30 s) opens now. Only a
                // RECONNECT's welcome can find it waiting — the first one precedes the dealer's first open.
                if (!firstWelcome && s.Dealer == LinkPhase.Waiting)
                {
                    s.Dealer = LinkPhase.Opening;
                    s.DealerAttempt = 0;
                    welcome |= SessionEffects.OpenDealer;
                }
                return welcome;
            }

            case SessionEventKind.AuthRejected:
                EndTransports(ref s);
                s.Phase = SessionPhase.Failed;
                switch ((RejectVerdict)(byte)e.Number)
                {
                    case RejectVerdict.Definitive:
                        s.Fault = SessionFault.CredentialRejected;
                        s.HasCredential = false;
                        return SessionEffects.ClearCredential | SessionEffects.CloseAll | SessionEffects.SignedOut;
                    case RejectVerdict.NotPremium:
                        s.Fault = SessionFault.NotPremium;
                        s.HasCredential = false;
                        return SessionEffects.ClearCredential | SessionEffects.CloseAll | SessionEffects.SignedOut;
                    default:
                        // Not a verdict on the credential: stop, keep it, let the user (or the next launch) try again.
                        s.Fault = SessionFault.LoginRefused;
                        return SessionEffects.CloseAll;
                }

            case SessionEventKind.ClientTokenMinted:
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                s.ClientToken = e.Text;
                s.ClientTokenExpiresAtMs = e.Number;
                // The bearer's mint is gated on the attestation, so the two are ordered, not parallel — at LOGIN. A refresh
                // while Online (G-035) replaces the attestation alone: the bearer it gated is still good.
                return s.Phase == SessionPhase.Online ? SessionEffects.None : SessionEffects.MintAccessToken;

            case SessionEventKind.AccessTokenMinted:
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                s.AccessToken = e.Text;
                s.AccessExpiresAtMs = e.Number;
                // The dealer opens ONCE per login, on the first bearer minted after this login's welcome. Every other mint
                // is a refresh — a 401 re-mint on an api thread (which can land mid-ladder, before the welcome), the AP's
                // re-login mint under an account already signed in — and must not open it: a live dealer holds its socket on
                // this token, and a dropped one serves its OWN backoff (B4), which a second open here would race.
                if (!s.LoggedIn || s.Dealer != LinkPhase.Down) return SessionEffects.None;
                s.Dealer = LinkPhase.Opening;
                return SessionEffects.OpenDealer;

            case SessionEventKind.DealerOnline:
            {
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                TokenRef previousConnectionId = s.ConnectionId;
                s.ConnectionId = e.Text;
                s.Dealer = LinkPhase.Up;
                s.DealerAttempt = 0;
                if (s.LoggedIn)
                {
                    s.Phase = SessionPhase.Online;
                    s.Fault = SessionFault.None;
                }
                // B3: the hello is owed to a NEW connection id, not a phase transition. The old rule (`wasOnline ?
                // None : AnnounceDevice`) silently swallowed a genuinely new id that arrived while already Online —
                // adopted into `s.ConnectionId`, never announced, so the picker kept showing a device that had
                // quietly changed connections underneath it. An exact repeat of the id already held (idempotent
                // redelivery) is the only case that announces nothing — a repeat of its BYTES (`SameText`): the dealer
                // thread writes every hello's id into the arena afresh, so a redelivered id arrives as a new slice, and the
                // first cut's slice comparison (`==` on the `TokenRef`) announced it again every time.
                return SameText(previousConnectionId, e.Text) ? SessionEffects.None : SessionEffects.AnnounceDevice;
            }

            case SessionEventKind.ApDropped:
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                s.ApEpoch++;
                s.ApAttempt++;
                s.Ap = LinkPhase.Waiting;
                // B4. Online is the account signed in with the dealer up, so an AP reset under it leaves the phase, the
                // dealer, its connection id and the session epoch exactly where they were: no re-announce, no library resync,
                // no chrome flicker — 29 a day of each, before this. Anything short of Online was waiting on the AP (the login
                // ladder, or the first mint the dealer needs), so it says so.
                if (s.Phase != SessionPhase.Online)
                {
                    s.Phase = SessionPhase.Reconnecting;
                    s.Fault = (SessionFault)(byte)e.Number;
                }
                return SessionEffects.CloseAp | SessionEffects.ApBackoff;

            case SessionEventKind.DealerDropped:
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                // Everything the dealer delivered belonged to that connection: the session epoch moves (the Connect mailbox
                // is emptied and anything still queued is stale), and the id goes with its socket — the next one owes a
                // hello (B3). The AP, its epoch and its channel are untouched (B4).
                s.Epoch++;
                s.DealerAttempt++;
                s.Dealer = LinkPhase.Waiting;
                s.ConnectionId = default;
                s.Phase = SessionPhase.Reconnecting;
                s.Fault = (SessionFault)(byte)e.Number;
                return SessionEffects.CloseDealer | SessionEffects.DealerBackoff;

            case SessionEventKind.ApRetry:
                if (s.Ap != LinkPhase.Waiting || s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                s.Ap = LinkPhase.Opening;
                if (!s.LoggedIn) s.Phase = SessionPhase.Resolving;      // the login ladder starts again from the top
                return SessionEffects.ResolveHosts;

            case SessionEventKind.DealerRetry:
                // The dealer's retry never waits on the AP: its bearer is the login's (login5 over HTTPS), not the AP socket's.
                if (s.Dealer != LinkPhase.Waiting || s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                s.Dealer = LinkPhase.Opening;
                return SessionEffects.OpenDealer;

            case SessionEventKind.LinksKick:
            {
                if (s.Phase is SessionPhase.Offline or SessionPhase.Failed) return SessionEffects.None;
                SessionEffects kicked = SessionEffects.None;
                // The retry timers' own transitions, taken early and with the ladder reset. Their pending timers are stamped
                // with the epoch they were armed for: they land on a link that is no longer Waiting (or, if this attempt
                // fails first, on a bumped epoch) and fold to nothing — a kick can never double-open (B4).
                if (s.Ap == LinkPhase.Waiting)
                {
                    s.Ap = LinkPhase.Opening;
                    s.ApAttempt = 0;
                    if (!s.LoggedIn) s.Phase = SessionPhase.Resolving;
                    kicked |= SessionEffects.ResolveHosts;
                }
                if (s.Dealer == LinkPhase.Waiting)
                {
                    s.Dealer = LinkPhase.Opening;
                    s.DealerAttempt = 0;
                    kicked |= SessionEffects.OpenDealer;
                }
                return kicked;
            }

            case SessionEventKind.Logout:
            {
                // Everything the account owned goes; the boot identity stays, because a sign-in after a sign-out is the
                // same device (Disconnect's rule below, minus the credential).
                Session kept = s;
                s = default;
                s.Epoch = kept.Epoch + 1;
                s.ApEpoch = kept.ApEpoch + 1;
                s.DeviceId = kept.DeviceId;
                s.ClientId = kept.ClientId;
                s.Locale = kept.Locale;
                return SessionEffects.CloseAll | SessionEffects.ClearCredential | SessionEffects.SignedOut;
            }

            case SessionEventKind.Disconnect:
            {
                // Logout's teardown without its wipe: the tokens, hosts and connection id go (they belong to the
                // sockets), the boot identity and the fact of a stored credential stay.
                Session kept = s;
                s = default;
                s.Epoch = kept.Epoch + 1;
                s.ApEpoch = kept.ApEpoch + 1;
                s.HasCredential = kept.HasCredential;
                s.DeviceId = kept.DeviceId;
                s.ClientId = kept.ClientId;
                s.Locale = kept.Locale;
                return SessionEffects.CloseAll;
            }

            case SessionEventKind.FakeOnline:
                // `--fake` (G-065): a pure fact, not a login — no epoch bump (nothing was ever in flight to abandon),
                // no `SaveCredential`/`ClearCredential` (the slot is never touched) and no `Welcome`/`AnnounceDevice`
                // effect (there is no catalog scope to adopt and no Connect device to announce; the offline seed and
                // `Platform.Scope`'s fake arm already did the one thing a real welcome's effect would have done). Both
                // transports stay Down: the one Online that owns no socket.
                s.HasCredential = true;
                s.LoggedIn = true;
                s.Username = e.Id;
                s.Country = e.Id2;
                s.Product = e.Id3;
                s.Tier = Tier.Premium;
                s.Phase = SessionPhase.Online;
                s.Fault = SessionFault.None;
                return SessionEffects.None;

            default:
                return SessionEffects.None;
        }
    }

    /// <summary>The login itself is abandoned (a login over a running one, a refusal, a non-Premium welcome): BOTH epochs
    /// move, both transports go Down, the dealer's connection id goes with its socket, and the account is no longer signed
    /// in for this session. The caller answers <see cref="SessionEffects.CloseAll"/> when anything was running.</summary>
    static void EndTransports(ref Session s)
    {
        s.Epoch++;
        s.ApEpoch++;
        s.Ap = LinkPhase.Down;
        s.Dealer = LinkPhase.Down;
        s.LoggedIn = false;
        s.ConnectionId = default;
    }

    /// <summary>The catalog scope a welcome implies (D9): the signed-in account, its market and tier, over the LAUNCH's locale
    /// and explicit filter (<c>Platform.Scope</c>, the boot scope). Not the current scope's: the store may have adopted another
    /// locale's rows at boot (offline plan §5.3 step 3, the UI language changed while offline), and the welcome must bring
    /// the app back to the language it runs in rather than keep the borrowed one. A scope that was the offline demo one (no
    /// stored credential at boot) becomes the "spotify" provider's. Equal to <paramref name="current"/> when nothing changed
    /// — a reconnect's welcome, or an ordinary launch whose boot scope came from <c>session.lastScope</c> — which is how the
    /// shell knows not to rebuild the table set. Pure but for the launch's boot scope, fixed once <c>Platform.Boot</c> ran.</summary>
    public static CatalogScope WelcomeScope(in CatalogScope current, string account, string market, Tier tier)
        => new("spotify",
            string.IsNullOrEmpty(account) ? current.Account : account,
            Platform.Scope.Locale,
            market,
            (byte)tier,
            Platform.Scope.AllowExplicit);

    /// <summary>The reconnect ladder: 3, 6, 12, 24, capped at 30 s — 0.2.9's `LiveDealerTransport` ladder. One ladder, two
    /// climbers (B4): the AP passes <see cref="Session.ApAttempt"/>, the dealer <see cref="Session.DealerAttempt"/>, so a
    /// flapping AP never lengthens the dealer's wait, or the reverse. PURE.</summary>
    public static int BackoffMs(uint attempt)
    {
        int shift = (int)Math.Min(attempt == 0 ? 0u : attempt - 1, 4u);
        return Math.Min(30, 3 * (1 << shift)) * 1000;
    }

    // ── 1b. the refusal ladder (D24), the token lead (G-035), the account memory (G-031) ─────────────────────────────

    /// <summary>What one AP refusal means for the stored credential. <see cref="Transient"/> is the DEFAULT (0), so a
    /// refusal nobody classified can never cost the user their sign-in.</summary>
    public enum RejectVerdict : byte { Transient = 0, Definitive = 1, NotPremium = 2 }

    /// <summary>What the AP thread does after one refusal.</summary>
    public enum RejectStep : byte { Stop = 0, RetryFreshAccessPoint, NextAccessPoint }

    /// <summary><c>keyexchange.proto</c> <c>ErrorCode</c>s the ladder reads; every other code is not a verdict.</summary>
    public const int ApErrorTryAnotherAp = 0x2, ApErrorPremiumRequired = 0xb, ApErrorBadCredentials = 0xc;

    /// <summary>THE D24 LADDER. A bad-credentials answer is believed only when a SECOND access point repeats it: the first
    /// one asks for one retry against a fresh access point, the second stops with <see cref="RejectVerdict.Definitive"/>
    /// (the one verdict that clears the credential). "Premium required" is the AP's own tier verdict (D12). "Try another
    /// AP" is failover, not a refusal. Anything else — or an unreadable failure (<c>-1</c>) — stops and keeps the
    /// credential. PURE; <paramref name="badCredentialsSoFar"/> is the count this login attempt has already seen.</summary>
    public static RejectStep OnApReject(int apErrorCode, int badCredentialsSoFar, out RejectVerdict verdict)
    {
        switch (apErrorCode)
        {
            case ApErrorBadCredentials:
                verdict = RejectVerdict.Definitive;
                return badCredentialsSoFar == 0 ? RejectStep.RetryFreshAccessPoint : RejectStep.Stop;
            case ApErrorPremiumRequired:
                verdict = RejectVerdict.NotPremium;
                return RejectStep.Stop;
            case ApErrorTryAnotherAp:
                verdict = RejectVerdict.Transient;
                return RejectStep.NextAccessPoint;
            default:
                verdict = RejectVerdict.Transient;
                return RejectStep.Stop;
        }
    }

    /// <summary>How long before its expiry a token is re-minted — one lead for the bearer and the attestation, so a request
    /// never leaves on a token that dies in flight.</summary>
    public const long TokenRefreshLeadMs = 120_000;

    /// <summary>Is a token expiring at <paramref name="expiresAtMs"/> due for a re-mint at <paramref name="nowMs"/>? 0 = none
    /// held, which is always due. PURE: the clock is the argument.</summary>
    public static bool TokenDue(long nowMs, long expiresAtMs) => expiresAtMs <= 0 || nowMs >= expiresAtMs - TokenRefreshLeadMs;

    /// <summary>How the account that just went live relates to the last one this install saw.</summary>
    public enum AccountChange : byte { Same = 0, First, Switched }

    /// <summary>Remember the account that went live in <c>session.lastAccount</c> — what <c>Platform.Scope</c> falls back to
    /// when the credential slot is empty, and the only witness of an account switch. Writes ONLY on a change; the name is
    /// kept as the AP spelled it (the scope carries that spelling) and compared case-insensitively.</summary>
    public static AccountChange RememberAccount(IAppSettings settings, string? account)
    {
        string next = account?.Trim() ?? "";
        if (next.Length == 0) return AccountChange.Same;
        string last = settings.Get(Platform.Keys.LastAccount);
        if (string.Equals(last, next, StringComparison.OrdinalIgnoreCase)) return AccountChange.Same;
        settings.Set(Platform.Keys.LastAccount, next);
        return last.Length == 0 ? AccountChange.First : AccountChange.Switched;
    }

    /// <summary>Remember the scope a welcome named in <c>session.lastScope</c> (offline plan §5.3, F2): its market, tier and
    /// explicit filter with the account they belong to, so the next launch boots into the scope its rows were written under,
    /// online or not (<c>Platform.ResolveScope</c>). Called at every welcome, before the scope switch; also by the store's
    /// boot adoption. Writes ONLY on a change, and only for a real account's scope (the offline demo scope has none).</summary>
    public static void RememberScope(IAppSettings settings, in CatalogScope scope)
    {
        if (scope.Provider != "spotify") return;
        string next = Platform.ScopeMemory.Encode(in scope);
        if (next.Length == 0 || string.Equals(settings.Get(Platform.Keys.LastScope), next, StringComparison.Ordinal)) return;
        settings.Set(Platform.Keys.LastScope, next);
    }

    // ── 1c. the AP keepalive (B6) ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>THE AP KEEPALIVE, as a value (B6): librespot's <c>KeepAliveState</c> + <c>DispatchTask</c>
    /// (<c>core/src/session.rs:670-957</c>, librespot #1359 "Rework session keep-alive logic", 2024-10) ported as a pure
    /// fold. The access point pings (0x04) right behind the welcome and then every two minutes — the only traffic on an idle
    /// channel (2026-09-19: 120.00 s ± 30 ms between 106 pings over 3.6 hours). librespot does not answer at once: it
    /// HOLDS the Pong (0x49) for <see cref="PongDelayMs"/>, then owes the server's PongAck (0x4a) within
    /// <see cref="PongAckTimeoutMs"/>, then the next Ping within <see cref="PingTimeoutMs"/> — the server's same 120 s
    /// period, seen from the other side of the held pong — and any of them missing means the channel died silently:
    /// <code>
    ///  Connected ─► AwaitingFirstPing ─Ping─► PendingPong ─60 s, SendPong─► AwaitingPongAck ─Ack─► AwaitingPing
    ///                       │ 20 s                 ▲                               │ 20 s             │     │ 80 s
    ///                       ▼                      └──────────── Ping ─────────────┼──────────────────┘     ▼
    ///              Dead(no-first-ping)                                     Dead(no-pong-ack)          Dead(no-ping)
    /// </code>
    /// <para>WHY — the one hypothesis of the 09-18 Connect plan: until B6 Wavee ponged IMMEDIATELY and ignored the ack, and 8
    /// of the 12 AP resets of 2026-09-19 (<c>SocketException 10054</c>) came 11-57 ms after that pong. Whether the held pong
    /// lowers the reset rate is what the always-on <c>ap.keepalive</c> / <c>ap.exit</c> lines are for.</para>
    /// <para>THE THREE PORTS DISAGREE, and this follows librespot. go-librespot (<c>ap/ap.go:29,350-357,416-438</c>) pongs at
    /// once, echoing the ping's payload, and closes the channel when no PongAck arrived for 120 s (checked by a 120 s ticker,
    /// so 120-240 s in practice). librespot-java (<c>core/Session.java:1460-1477</c>) pongs at once, echoing the payload,
    /// ignores the ack, and reconnects when no Ping arrived for 120 s + <c>connectionTimeout</c> (10 s by default). librespot
    /// is the one that holds the pong and the one whose watchdog reads the ack — exactly the two things the hypothesis is
    /// about — and it ponged at once itself before #1359, so the delay is a deliberate change there, not an accident of
    /// porting. The payload is librespot's too: four zero bytes (the other two echo the server's timestamp).</para>
    /// <para>Out-of-turn inputs are obeyed the way librespot obeys them (it warns, then does the same thing): a Ping in any
    /// phase re-arms the held pong from itself; a PongAck in any phase starts the wait for the next Ping. <see cref="Expected"/>
    /// says which were in turn, for the shell's log line.</para>
    /// <para>Times are the caller's monotonic milliseconds (<c>Environment.TickCount64</c> in the shell) and are compared by
    /// DIFFERENCE, never by magnitude, so a clock that wraps still orders correctly. PURE: no clock, no socket, no
    /// allocation; every transition is a fact in <c>ApKeepAliveTests</c>.</para></summary>
    public static class ApKeepAlive
    {
        /// <summary>How long a Ping's Pong is HELD before it is sent. librespot <c>PONG_DELAY</c> = 60 s
        /// (<c>core/src/session.rs:685</c>, armed on the Ping at <c>:761-764</c>). go-librespot and librespot-java: 0 — the
        /// pong goes out as the ping is read, which is what Wavee did until B6.</summary>
        public const int PongDelayMs = 60_000;

        /// <summary>After our Pong, the server's PongAck is owed within this. librespot <c>PONG_ACK_TIMEOUT</c> = 20 s
        /// (<c>:686</c>, armed as the pong is sent at <c>:946-949</c>). go-librespot: 120 s since the last ack, checked every
        /// 120 s; librespot-java: the ack is ignored.</summary>
        public const int PongAckTimeoutMs = 20_000;

        /// <summary>After a PongAck, the next Ping is owed within this — librespot's own comment: "60s expected + 20s buffer",
        /// since with the pong held 60 s the server's next ping of its 120 s period lands ~60 s after the ack. librespot
        /// <c>PING_TIMEOUT</c> = 80 s (<c>:684</c>, armed on the ack at <c>:787-790</c>). librespot-java: 130 s since the last
        /// Ping; go-librespot: no ping watchdog (its ack watchdog covers it).</summary>
        public const int PingTimeoutMs = 80_000;

        /// <summary>After <see cref="Input.Connected"/>, the first Ping is owed within this — the AP pings right behind the
        /// welcome. librespot <c>INITIAL_PING_TIMEOUT</c> = 20 s (<c>:683</c>, armed in <c>DispatchTask::new</c> at
        /// <c>:727-734</c>). Neither other port watches the first ping separately.</summary>
        public const int FirstPingTimeoutMs = 20_000;

        /// <summary>Where the keepalive is. <see cref="Idle"/> is "not running": before <see cref="Input.Connected"/> and after
        /// a <see cref="EffectKind.Dead"/> verdict, and it ignores every input but a new <see cref="Input.Connected"/>.</summary>
        public enum Phase : byte
        {
            Idle = 0,
            /// <summary>Connected; the AP's first Ping is owed by <see cref="State.DeadlineMs"/>.</summary>
            AwaitingFirstPing,
            /// <summary>A Ping arrived; our Pong is held until <see cref="State.DeadlineMs"/>.</summary>
            PendingPong,
            /// <summary>Our Pong went out; the server's PongAck is owed by <see cref="State.DeadlineMs"/>.</summary>
            AwaitingPongAck,
            /// <summary>The PongAck arrived; the next Ping is owed by <see cref="State.DeadlineMs"/>.</summary>
            AwaitingPing,
        }

        /// <summary>What happened.</summary>
        public enum Input : byte
        {
            /// <summary>The channel is up and its pump is reading: (re)starts the machine from the top, whatever it was doing.</summary>
            Connected = 0,
            /// <summary>0x04 arrived.</summary>
            PingReceived,
            /// <summary>0x4a arrived.</summary>
            PongAckReceived,
            /// <summary>Time passed — the shell's one-shot timer, armed for <see cref="DueInMs"/>. Before the deadline it is a
            /// no-op, so an early or spurious wake costs nothing.</summary>
            Tick,
        }

        /// <summary>What the shell must do after a step.</summary>
        public enum EffectKind : byte
        {
            None = 0,
            /// <summary>Send the held Pong now, on this channel.</summary>
            SendPong,
            /// <summary>The channel is dead (<see cref="Effect.Reason"/>): end it; the AP reconnects alone (B4).</summary>
            Dead,
        }

        /// <summary>Which of the three windows lapsed.</summary>
        public enum DeadReason : byte { None = 0, NoFirstPing, NoPongAck, NoPing }

        /// <summary>The machine: a phase and the one instant it is waiting for (the caller's clock). A value, so the shell
        /// holds it in a field and a fact builds it by hand.</summary>
        public readonly record struct State(Phase Phase, long DeadlineMs);

        /// <summary>One step's effect: nothing, send the pong, or dead with its reason.</summary>
        public readonly record struct Effect(EffectKind Kind, DeadReason Reason)
        {
            public static Effect None => default;
            public static Effect SendPong => new(EffectKind.SendPong, DeadReason.None);
            public static Effect Dead(DeadReason reason) => new(EffectKind.Dead, reason);
        }

        /// <summary>THE fold. <paramref name="nowMs"/> is when <paramref name="input"/> happened — which may be EARLIER than
        /// the previous step's instant: the shell feeds the Ping that arrived with the welcome, at the time it arrived, right
        /// after <see cref="Input.Connected"/> at the pump's start, so its pong is held from the ping and not from the pump.
        /// A <see cref="EffectKind.Dead"/> verdict leaves the machine <see cref="Phase.Idle"/>: it is returned once.</summary>
        public static (State Next, Effect Effect) Step(in State s, Input input, long nowMs)
        {
            switch (input)
            {
                case Input.Connected:
                    return (Arm(Phase.AwaitingFirstPing, nowMs, FirstPingTimeoutMs), Effect.None);

                case Input.PingReceived:
                    return s.Phase == Phase.Idle ? (s, Effect.None) : (Arm(Phase.PendingPong, nowMs, PongDelayMs), Effect.None);

                case Input.PongAckReceived:
                    return s.Phase == Phase.Idle ? (s, Effect.None) : (Arm(Phase.AwaitingPing, nowMs, PingTimeoutMs), Effect.None);

                case Input.Tick:
                    if (!IsDue(in s, nowMs)) return (s, Effect.None);
                    return s.Phase switch
                    {
                        // The ack window runs from the pong's actual send, not from when it was due (librespot `:949`).
                        Phase.PendingPong => (Arm(Phase.AwaitingPongAck, nowMs, PongAckTimeoutMs), Effect.SendPong),
                        Phase.AwaitingFirstPing => (default(State), Effect.Dead(DeadReason.NoFirstPing)),
                        Phase.AwaitingPongAck => (default(State), Effect.Dead(DeadReason.NoPongAck)),
                        Phase.AwaitingPing => (default(State), Effect.Dead(DeadReason.NoPing)),
                        _ => (s, Effect.None),
                    };

                default:
                    return (s, Effect.None);
            }
        }

        static State Arm(Phase phase, long nowMs, int windowMs) => new(phase, unchecked(nowMs + windowMs));

        /// <summary>Has <paramref name="s"/>'s deadline come at <paramref name="nowMs"/>? Never while Idle. By difference, so a
        /// wrapped clock still answers right.</summary>
        public static bool IsDue(in State s, long nowMs) => s.Phase != Phase.Idle && unchecked(nowMs - s.DeadlineMs) >= 0;

        /// <summary>How long from <paramref name="nowMs"/> until the next <see cref="Input.Tick"/> can matter — what the shell
        /// arms its one-shot timer for: 0 when already due, <c>-1</c> (<c>Timeout.Infinite</c>) while Idle.</summary>
        public static long DueInMs(in State s, long nowMs)
            => s.Phase == Phase.Idle ? -1 : Math.Max(0L, unchecked(s.DeadlineMs - nowMs));

        /// <summary>Was <paramref name="input"/> in turn for <paramref name="phase"/>? A Ping is owed while awaiting one, an ack
        /// while awaiting it; anything else out of turn is obeyed anyway (see the class) and the shell's line says
        /// <c>unexpected</c> — librespot's <c>warn!("Received unexpected Ping/PongAck from server")</c>.</summary>
        public static bool Expected(Phase phase, Input input) => input switch
        {
            Input.PingReceived => phase is Phase.AwaitingFirstPing or Phase.AwaitingPing,
            Input.PongAckReceived => phase == Phase.AwaitingPongAck,
            _ => true,
        };

        /// <summary>The log word for a verdict (<c>ap.keepalive dead reason=</c>).</summary>
        public static string Word(DeadReason reason) => reason switch
        {
            DeadReason.NoFirstPing => "no-first-ping",
            DeadReason.NoPongAck => "no-pong-ack",
            DeadReason.NoPing => "no-ping",
            _ => "none",
        };
    }

    // ── 2. the server clock (ported from Backend/SpotifyServerClock.cs, folded into the session) ─────────────────────
    //
    // Cluster snapshots carry the SERVER's clock. To age a remote position by the transit that elapsed since it was
    // emitted, "now" has to be in the server's domain. The estimate is NTP-shaped: probe with round-trip correction,
    // keep the lowest-RTT sample of a round, and take the free per-cluster timestamp as a bootstrap. A passive sample
    // is one-way-downlink biased, so it NEVER overrides a probe — it only seeds the offset before the first probe
    // lands and reports gross drift.

    /// <summary>Drift (ms) between a passive sample and a probed offset that warrants an early re-probe.</summary>
    public const long ClockDriftTriggerMs = 2000;

    /// <summary>The free sample every cluster carries. Returns true when the caller should re-probe (drift).</summary>
    public static bool ObservePassiveClock(ref Session s, long serverTimestampMs, long localNowMs)
    {
        if (serverTimestampMs <= 0) return false;
        long passive = serverTimestampMs - localNowMs;
        if (!s.ClockSynced) { s.ClockOffsetMs = passive; s.ClockSynced = true; return false; }
        return s.ClockProbed && Math.Abs(passive - s.ClockOffsetMs) > ClockDriftTriggerMs;
    }

    /// <summary>One probe sample: local t1, the server's answer, local t2. Midpoint-corrected and kept only when its
    /// round trip beats the best of this round (the caller threads <paramref name="bestRtt"/> through the samples,
    /// starting at <see cref="long.MaxValue"/>).</summary>
    public static void ObserveClockProbe(ref Session s, long t1, long serverMs, long t2, ref long bestRtt)
    {
        if (serverMs <= 0) return;
        long rtt = Math.Max(0, t2 - t1);
        if (rtt >= bestRtt) return;
        bestRtt = rtt;
        s.ClockOffsetMs = serverMs - ((t1 + t2) / 2);   // symmetric latency ⇒ the midpoint is "now"
        s.ClockRttMs = rtt;
        s.ClockSynced = true;
        s.ClockProbed = true;
    }

    // ── 3. Shannon (the AP packet cipher) ────────────────────────────────────────────────────────────────────────────
    //
    // LIFTED protocol mechanic: a fixed spec that must match librespot's shannon crate bit for bit, pinned by the
    // vectors in `SpotifyCoreTests`. Ported from _old/Wavee/Backend/Spotify/Shannon.cs with one change: the three
    // 16-word registers are `[InlineArray]` fields of a STRUCT, so a codec lives in the AP thread's own frame and a
    // packet costs zero allocations (0.2.9 allocated three `uint[16]` per cipher, two ciphers per connection).

    /// <summary>Sixteen 32-bit words — a Shannon register.</summary>
    [InlineArray(ShannonWords)]
    internal struct ShannonRegister { uint _e0; }

    internal const int ShannonWords = 16;

    /// <summary>The Shannon stream cipher (Rose, Qualcomm) — Spotify's AP packet codec. Mutable struct: hold it in a
    /// field and pass it by <c>ref</c>; a copy forks the keystream.</summary>
    public struct Shannon
    {
        const uint InitKonst = 0x6996c53a;
        const int Keyp = 13;

        ShannonRegister _r, _crc, _initR;
        uint _konst, _sbuf, _mbuf;
        int _nbuf;

        /// <summary>A cipher over a 32-byte key (the derived send or receive key).</summary>
        public Shannon(ReadOnlySpan<byte> key)
        {
            if (key.Length != 32) throw new ArgumentException("Shannon key must be exactly 32 bytes", nameof(key));
            this = default;       // every field, including the three registers, before any method may read `this`
            InitState();
            LoadKey(key);
            _konst = _r[0];
            for (int i = 0; i < ShannonWords; i++) _initR[i] = _r[i];
        }

        /// <summary>Re-key for one packet: the per-direction packet counter, big-endian.</summary>
        public void Nonce(uint nonce)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, nonce);
            for (int i = 0; i < ShannonWords; i++) _r[i] = _initR[i];
            _konst = InitKonst;
            LoadKey(b);
            _konst = _r[0];
            _nbuf = 0;
            _mbuf = 0;
        }

        public void Encrypt(Span<byte> buffer)
        {
            int offset = 0, remaining = buffer.Length;
            while (_nbuf != 0 && remaining > 0)
            {
                _mbuf ^= (uint)buffer[offset] << (32 - _nbuf);
                buffer[offset] ^= (byte)((_sbuf >> (32 - _nbuf)) & 0xFF);
                offset++; _nbuf -= 8; remaining--;
            }
            if (_nbuf == 0 && offset > 0) { MacFunc(_mbuf); _mbuf = 0; }
            while (remaining >= 4)
            {
                Cycle();
                uint pt = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset, 4));
                MacFunc(pt);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(offset, 4), pt ^ _sbuf);
                offset += 4; remaining -= 4;
            }
            if (remaining > 0)
            {
                Cycle(); _mbuf = 0; _nbuf = 32;
                while (remaining > 0)
                {
                    _mbuf ^= (uint)buffer[offset] << (32 - _nbuf);
                    buffer[offset] ^= (byte)((_sbuf >> (32 - _nbuf)) & 0xFF);
                    offset++; _nbuf -= 8; remaining--;
                }
            }
        }

        public void Decrypt(Span<byte> buffer)
        {
            int offset = 0, remaining = buffer.Length;
            while (_nbuf != 0 && remaining > 0)
            {
                buffer[offset] ^= (byte)((_sbuf >> (32 - _nbuf)) & 0xFF);
                _mbuf ^= (uint)buffer[offset] << (32 - _nbuf);
                offset++; _nbuf -= 8; remaining--;
            }
            if (_nbuf == 0 && offset > 0) { MacFunc(_mbuf); _mbuf = 0; }
            while (remaining >= 4)
            {
                Cycle();
                uint ct = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset, 4));
                uint pt = ct ^ _sbuf;
                MacFunc(pt);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(offset, 4), pt);
                offset += 4; remaining -= 4;
            }
            if (remaining > 0)
            {
                Cycle(); _mbuf = 0; _nbuf = 32;
                while (remaining > 0)
                {
                    buffer[offset] ^= (byte)((_sbuf >> (32 - _nbuf)) & 0xFF);
                    _mbuf ^= (uint)buffer[offset] << (32 - _nbuf);
                    offset++; _nbuf -= 8; remaining--;
                }
            }
        }

        /// <summary>The 4-byte packet MAC, little-endian.</summary>
        public void Finish(Span<byte> mac4)
        {
            if (mac4.Length != 4) throw new ArgumentException("MAC must be exactly 4 bytes", nameof(mac4));
            if (_nbuf != 0) MacFunc(_mbuf);
            Cycle();
            _r[Keyp] ^= InitKonst ^ (uint)(_nbuf << 3);
            _nbuf = 0;
            for (int i = 0; i < ShannonWords; i++) _r[i] ^= _crc[i];
            Diffuse();
            Cycle();
            BinaryPrimitives.WriteUInt32LittleEndian(mac4, _sbuf);
        }

        /// <summary>Constant-time MAC check. False ⇒ the frame was tampered with (or the keystream desynced) and the
        /// connection is finished: a Shannon channel cannot resynchronise.</summary>
        public bool CheckMac(ReadOnlySpan<byte> receivedMac)
        {
            if (receivedMac.Length != 4) return false;
            Span<byte> computed = stackalloc byte[4];
            Finish(computed);
            return CryptographicOperations.FixedTimeEquals(receivedMac, computed);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint SBox1(uint w) { w ^= RotL(w, 5) | RotL(w, 7); w ^= RotL(w, 19) | RotL(w, 22); return w; }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint SBox2(uint w) { w ^= RotL(w, 7) | RotL(w, 22); w ^= RotL(w, 5) | RotL(w, 19); return w; }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint RotL(uint v, int c) => (v << c) | (v >> (32 - c));

        void Cycle()
        {
            uint t = _r[12] ^ _r[13] ^ _konst;
            t = SBox1(t) ^ RotL(_r[0], 1);
            for (int i = 1; i < ShannonWords; i++) _r[i - 1] = _r[i];
            _r[ShannonWords - 1] = t;
            t = SBox2(_r[2] ^ _r[15]);
            _r[0] ^= t;
            _sbuf = t ^ _r[8] ^ _r[12];
        }

        void CrcFunc(uint input)
        {
            uint t = _crc[0] ^ _crc[2] ^ _crc[15] ^ input;
            for (int j = 1; j < ShannonWords; j++) _crc[j - 1] = _crc[j];
            _crc[ShannonWords - 1] = t;
        }

        void MacFunc(uint input) { CrcFunc(input); _r[Keyp] ^= input; }

        void InitState()
        {
            _r[0] = 1; _r[1] = 1;
            for (int i = 2; i < ShannonWords; i++) _r[i] = _r[i - 1] + _r[i - 2];
            _konst = InitKonst;
        }

        void Diffuse() { for (int i = 0; i < ShannonWords; i++) Cycle(); }

        void LoadKey(ReadOnlySpan<byte> key)
        {
            int keylen = key.Length, i = 0;
            while (i < (keylen & ~0x3)) { _r[Keyp] ^= BinaryPrimitives.ReadUInt32LittleEndian(key[i..]); Cycle(); i += 4; }
            if (i < keylen)
            {
                Span<byte> xtra = stackalloc byte[4];
                xtra.Clear();
                int j = 0;
                while (i < keylen) xtra[j++] = key[i++];
                _r[Keyp] ^= BinaryPrimitives.ReadUInt32LittleEndian(xtra);
                Cycle();
            }
            _r[Keyp] ^= (uint)keylen;
            Cycle();
            for (int k = 0; k < ShannonWords; k++) _crc[k] = _r[k];
            Diffuse();
            for (int k = 0; k < ShannonWords; k++) _r[k] ^= _crc[k];
        }
    }

    /// <summary>The AP frame codec: <c>[cmd:1][len:2 BE][payload][mac:4]</c>, Shannon-encrypted with a per-direction
    /// nonce that increments once per packet. Directional — the client's send key is the server's receive key.
    /// Mutable struct: one lives in the AP thread's frame and is passed by <c>ref</c>.</summary>
    public struct ApCodec
    {
        Shannon _send, _recv;
        uint _sendNonce, _recvNonce;

        public ApCodec(ReadOnlySpan<byte> sendKey, ReadOnlySpan<byte> receiveKey)
        {
            _send = new Shannon(sendKey);
            _recv = new Shannon(receiveKey);
            _sendNonce = 0;
            _recvNonce = 0;
        }

        /// <summary>Bytes a frame of <paramref name="payloadLength"/> occupies on the wire.</summary>
        public static int FrameLength(int payloadLength) => 3 + payloadLength + 4;

        /// <summary>Encode one packet into <paramref name="dst"/>; returns the frame length.</summary>
        public int Encode(byte cmd, ReadOnlySpan<byte> payload, Span<byte> dst)
        {
            if (payload.Length > ushort.MaxValue) throw new ArgumentException("payload too large", nameof(payload));
            int n = FrameLength(payload.Length);
            if (dst.Length < n) throw new ArgumentException("destination too small", nameof(dst));
            dst[0] = cmd;
            BinaryPrimitives.WriteUInt16BigEndian(dst[1..], (ushort)payload.Length);
            payload.CopyTo(dst[3..]);
            _send.Nonce(_sendNonce++);
            _send.Encrypt(dst[..(3 + payload.Length)]);
            _send.Finish(dst.Slice(3 + payload.Length, 4));
            return n;
        }

        /// <summary>Decrypt the 3-byte header IN PLACE to learn the command and the payload length. Advances the
        /// receive nonce, so the matching <see cref="EndDecode"/> must follow or the channel is desynced.</summary>
        public (byte Cmd, int Length) BeginDecode(Span<byte> header3)
        {
            _recv.Nonce(_recvNonce++);
            _recv.Decrypt(header3[..3]);
            return (header3[0], BinaryPrimitives.ReadUInt16BigEndian(header3[1..3]));
        }

        /// <summary>Decrypt the payload in place and verify the MAC. False ⇒ drop the connection.</summary>
        public bool EndDecode(Span<byte> payload, ReadOnlySpan<byte> mac4)
        {
            _recv.Decrypt(payload);
            return _recv.CheckMac(mac4);
        }
    }

    // ── 4. the AP handshake (DH-768, the RSA check, the key derivation, the framing) ─────────────────────────────────

    /// <summary>The handshake fold: bytes in, bytes out, no I/O. The protobuf bodies are built by the SHELL (the
    /// generated <c>Wavee.Protocol</c> types); everything that decides what those bytes MEAN is here.</summary>
    public static class Handshake
    {
        // RFC 2409 / Oakley group 1 — Spotify's key exchange, generator 2.
        static ReadOnlySpan<byte> Prime =>
        [
            0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xff,0xc9,0x0f,0xda,0xa2,0x21,0x68,0xc2,
            0x34,0xc4,0xc6,0x62,0x8b,0x80,0xdc,0x1c,0xd1,0x29,0x02,0x4e,0x08,0x8a,0x67,
            0xcc,0x74,0x02,0x0b,0xbe,0xa6,0x3b,0x13,0x9b,0x22,0x51,0x4a,0x08,0x79,0x8e,
            0x34,0x04,0xdd,0xef,0x95,0x19,0xb3,0xcd,0x3a,0x43,0x1b,0x30,0x2b,0x0a,0x6d,
            0xf2,0x5f,0x14,0x37,0x4f,0xe1,0x35,0x6d,0x6d,0x51,0xc2,0x45,0xe4,0x85,0xb5,
            0x76,0x62,0x5e,0x7e,0xc6,0xf4,0x4c,0x42,0xe9,0xa6,0x3a,0x36,0x20,0xff,0xff,
            0xff,0xff,0xff,0xff,0xff,0xff,
        ];

        // Spotify's well-known 2048-bit AP server key (exponent 65537). The AP socket is RAW TCP; this signature over
        // `gs` is the ONLY thing that authenticates the peer, and verifying it BEFORE deriving keys is what stops an
        // active MITM from negotiating the channel and reading the login packet (which carries the credential).
        static ReadOnlySpan<byte> ServerKey =>
        [
            0xac,0xe0,0x46,0x0b,0xff,0xc2,0x30,0xaf,0xf4,0x6b,0xfe,0xc3,0xbf,0xbf,0x86,0x3d,
            0xa1,0x91,0xc6,0xcc,0x33,0x6c,0x93,0xa1,0x4f,0xb3,0xb0,0x16,0x12,0xac,0xac,0x6a,
            0xf1,0x80,0xe7,0xf6,0x14,0xd9,0x42,0x9d,0xbe,0x2e,0x34,0x66,0x43,0xe3,0x62,0xd2,
            0x32,0x7a,0x1a,0x0d,0x92,0x3b,0xae,0xdd,0x14,0x02,0xb1,0x81,0x55,0x05,0x61,0x04,
            0xd5,0x2c,0x96,0xa4,0x4c,0x1e,0xcc,0x02,0x4a,0xd4,0xb2,0x0c,0x00,0x1f,0x17,0xed,
            0xc2,0x2f,0xc4,0x35,0x21,0xc8,0xf0,0xcb,0xae,0xd2,0xad,0xd7,0x2b,0x0f,0x9d,0xb3,
            0xc5,0x32,0x1a,0x2a,0xfe,0x59,0xf3,0x5a,0x0d,0xac,0x68,0xf1,0xfa,0x62,0x1e,0xfb,
            0x2c,0x8d,0x0c,0xb7,0x39,0x2d,0x92,0x47,0xe3,0xd7,0x35,0x1a,0x6d,0xbd,0x24,0xc2,
            0xae,0x25,0x5b,0x88,0xff,0xab,0x73,0x29,0x8a,0x0b,0xcc,0xcd,0x0c,0x58,0x67,0x31,
            0x89,0xe8,0xbd,0x34,0x80,0x78,0x4a,0x5f,0xc9,0x6b,0x89,0x9d,0x95,0x6b,0xfc,0x86,
            0xd7,0x4f,0x33,0xa6,0x78,0x17,0x96,0xc9,0xc3,0x2d,0x0d,0x32,0xa5,0xab,0xcd,0x05,
            0x27,0xe2,0xf7,0x10,0xa3,0x96,0x13,0xc4,0x2f,0x99,0xc0,0x27,0xbf,0xed,0x04,0x9c,
            0x3c,0x27,0x58,0x04,0xb6,0xb2,0x19,0xf9,0xc1,0x2f,0x02,0xe9,0x48,0x63,0xec,0xa1,
            0xb6,0x42,0xa0,0x9d,0x48,0x25,0xf8,0xb3,0x9d,0xd0,0xe8,0x6a,0xf9,0x48,0x4d,0xa1,
            0xc2,0xba,0x86,0x30,0x42,0xea,0x9d,0xb3,0x08,0x6c,0x19,0x0e,0x48,0xb3,0x9d,0x66,
            0xeb,0x00,0x06,0xa2,0x5a,0xee,0xa1,0x1b,0x13,0x87,0x3c,0xd7,0x19,0xe6,0x55,0xbd,
        ];

        /// <summary>Bytes of DH private key the client generates.</summary>
        public const int PrivateKeySize = 95;
        /// <summary>The modulus width — every public key and every shared secret is LEFT-PADDED to it.</summary>
        public const int ModulusSize = 96;

        // AP packet commands (librespot's names).
        public const byte CmdLogin = 0xAB, CmdApWelcome = 0xAC, CmdAuthFailure = 0xAD;
        public const byte CmdPing = 0x04, CmdPong = 0x49, CmdPongAck = 0x4A;
        public const byte CmdAesKeyRequest = 0x0C, CmdAesKey = 0x0D, CmdAesKeyError = 0x0E;
        public const byte CmdLocalePreamble = 0x0F, CmdPreferredLocale = 0x74;
        public const byte CmdCountryCode = 0x1B, CmdProductInfo = 0x50;

        /// <summary>g^priv mod p, left-padded to <see cref="ModulusSize"/>. ALLOCATES (BigInteger) — once per login.
        /// The private key is the caller's: the shell fills it from the CSPRNG, so this fold is deterministic and its
        /// test needs no random source.</summary>
        public static int PublicKey(ReadOnlySpan<byte> priv, Span<byte> pub)
        {
            var p = new BigInteger(Prime, isUnsigned: true, isBigEndian: true);
            var x = new BigInteger(priv, isUnsigned: true, isBigEndian: false);
            return WritePadded(BigInteger.ModPow(2, x, p), pub);
        }

        /// <summary>remote^priv mod p, left-padded to 96 bytes. The padding is load-bearing: <c>ToByteArray</c> drops
        /// leading zeros, so ~1 in 256 secrets would otherwise be 95 bytes and derive different keys than the server
        /// (RFC 2631 §2.1.2 mandates a fixed-width ZZ).</summary>
        public static int SharedSecret(ReadOnlySpan<byte> priv, ReadOnlySpan<byte> remotePublic, Span<byte> secret)
        {
            if (remotePublic.IsEmpty) return 0;
            var p = new BigInteger(Prime, isUnsigned: true, isBigEndian: true);
            var x = new BigInteger(priv, isUnsigned: true, isBigEndian: false);
            var g = new BigInteger(remotePublic, isUnsigned: true, isBigEndian: true);
            return WritePadded(BigInteger.ModPow(g, x, p), secret);
        }

        static int WritePadded(BigInteger value, Span<byte> dst)
        {
            if (dst.Length < ModulusSize) throw new ArgumentException("needs 96 bytes", nameof(dst));
            dst[..ModulusSize].Clear();
            byte[] raw = value.ToByteArray(isUnsigned: true, isBigEndian: true);
            if (raw.Length > ModulusSize) return 0;
            raw.CopyTo(dst[(ModulusSize - raw.Length)..]);
            return ModulusSize;
        }

        /// <summary>Verify the AP's RSA-SHA1 signature over its DH public key. Fails CLOSED: a malformed signature is
        /// an invalid one. ALLOCATES (RSA) — once per login.</summary>
        public static bool VerifyGs(ReadOnlySpan<byte> gs, ReadOnlySpan<byte> signature)
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportParameters(new RSAParameters { Modulus = ServerKey.ToArray(), Exponent = [0x01, 0x00, 0x01] });
                return rsa.VerifyData(gs, signature, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);
            }
            catch (CryptographicException) { return false; }
        }

        /// <summary>HMAC-SHA1(secret, packets ++ i) for i in 1..5 ⇒ 100 bytes: challenge = HMAC(data[0..20], packets),
        /// send = data[20..52], receive = data[52..84]. Deterministic, and unit-tested without a server.</summary>
        public static void DeriveKeys(ReadOnlySpan<byte> sharedSecret, ReadOnlySpan<byte> accumulator,
            Span<byte> challenge20, Span<byte> sendKey32, Span<byte> receiveKey32)
        {
            if (challenge20.Length < 20 || sendKey32.Length < 32 || receiveKey32.Length < 32)
                throw new ArgumentException("challenge/send/receive need 20/32/32 bytes");

            Span<byte> data = stackalloc byte[100];
            int n = accumulator.Length + 1;
            byte[]? heap = n > 4096 ? new byte[n] : null;             // once per login; a hello+response pair is ~1 KB
            Span<byte> input = heap is not null ? heap : stackalloc byte[n];
            accumulator.CopyTo(input);
            for (int i = 1; i <= 5; i++)
            {
                input[accumulator.Length] = (byte)i;
                HMACSHA1.HashData(sharedSecret, input[..n], data.Slice((i - 1) * 20, 20));
            }
            HMACSHA1.HashData(data[..20], accumulator, challenge20);
            data.Slice(20, 32).CopyTo(sendKey32);
            data.Slice(52, 32).CopyTo(receiveKey32);
        }

        /// <summary>The ClientHello frame: <c>[0x00][0x04][size:4 BE][protobuf]</c>. The size counts the WHOLE frame,
        /// and these bytes go into the handshake accumulator exactly as written.</summary>
        public static int WriteHelloFrame(ReadOnlySpan<byte> proto, Span<byte> dst)
        {
            int n = 6 + proto.Length;
            if (dst.Length < n) throw new ArgumentException("destination too small", nameof(dst));
            dst[0] = 0x00;
            dst[1] = 0x04;
            BinaryPrimitives.WriteUInt32BigEndian(dst[2..], (uint)n);
            proto.CopyTo(dst[6..]);
            return n;
        }

        /// <summary>The ClientResponsePlaintext frame: <c>[size:4 BE][protobuf]</c>.</summary>
        public static int WriteResponseFrame(ReadOnlySpan<byte> proto, Span<byte> dst)
        {
            int n = 4 + proto.Length;
            if (dst.Length < n) throw new ArgumentException("destination too small", nameof(dst));
            BinaryPrimitives.WriteUInt32BigEndian(dst, (uint)n);
            proto.CopyTo(dst[4..]);
            return n;
        }

        /// <summary>The APResponse body length from its 4-byte size prefix. UNTRUSTED input, pre-auth: anything
        /// outside (4, 1 MiB] answers 0 and the shell drops the connection.</summary>
        public static int ApResponseBodyLength(ReadOnlySpan<byte> size4)
        {
            if (size4.Length < 4) return 0;
            uint size = BinaryPrimitives.ReadUInt32BigEndian(size4);
            return size is < 4 or > (1 << 20) ? 0 : (int)size - 4;
        }

        /// <summary>The 0x74 preferred-locale packet body: <c>[00 00 10 00 02]["preferred-locale"][xx]</c>. The AP
        /// expects a 20-byte random 0x0f preamble immediately before it (the shell sends that).</summary>
        public static int WritePreferredLocale(ReadOnlySpan<byte> language2, Span<byte> dst)
        {
            ReadOnlySpan<byte> key = "preferred-locale"u8;
            int n = 5 + key.Length + language2.Length;
            if (dst.Length < n) throw new ArgumentException("destination too small", nameof(dst));
            dst[..n].Clear();
            dst[2] = 0x10;
            dst[4] = 0x02;
            key.CopyTo(dst[5..]);
            language2.CopyTo(dst[(5 + key.Length)..]);
            return n;
        }
    }

    // ── 5. hashcash (the login5 + client-token proof of work) ────────────────────────────────────────────────────────

    /// <summary>Spotify's hashcash: find a 16-byte suffix such that SHA1(context ++ prefix ++ suffix) has at least
    /// <c>target</c> LEADING ZERO BITS. login5 hashes context = login_context with a RAW-byte suffix; the client-token
    /// variant uses an empty context and a HEX suffix — same solver, different packaging.</summary>
    public static class Hashcash
    {
        /// <summary>Solve in place. The caller seeds <paramref name="suffix16"/> (the shell fills it from the CSPRNG so
        /// two attempts never walk the same path); the fold increments it. PURE and allocation-free — a test seeds a
        /// fixed suffix and gets the same answer every run. Returns how many hashes were tried.</summary>
        public static long Solve(ReadOnlySpan<byte> context, ReadOnlySpan<byte> prefix, int target, Span<byte> suffix16)
        {
            if (suffix16.Length != 16) throw new ArgumentException("suffix must be 16 bytes", nameof(suffix16));
            if (target is <= 0 or > 160) throw new ArgumentOutOfRangeException(nameof(target));

            int n = context.Length + prefix.Length + 16;
            byte[]? heap = n > 512 ? new byte[n] : null;
            Span<byte> input = heap is not null ? heap : stackalloc byte[n];
            context.CopyTo(input);
            prefix.CopyTo(input[context.Length..]);
            Span<byte> tail = input.Slice(context.Length + prefix.Length, 16);
            suffix16.CopyTo(tail);

            Span<byte> hash = stackalloc byte[20];
            for (long tries = 1; ; tries++)
            {
                SHA1.HashData(input[..n], hash);
                if (LeadingZeroBits(hash) >= target) { tail.CopyTo(suffix16); return tries; }
                Increment(tail);
            }
        }

        /// <summary>A 128-bit big-endian increment over the suffix — a search, not a secret.</summary>
        static void Increment(Span<byte> suffix)
        {
            for (int i = suffix.Length - 1; i >= 0; i--) if (++suffix[i] != 0) return;
        }

        /// <summary>Leading zero BITS of a digest — the property the server checks.</summary>
        public static int LeadingZeroBits(ReadOnlySpan<byte> hash)
        {
            int count = 0;
            for (int i = 0; i < hash.Length; i++)
            {
                byte b = hash[i];
                if (b == 0) { count += 8; continue; }
                count += BitOperations.LeadingZeroCount((uint)b) - 24;
                break;
            }
            return count;
        }
    }

    // ── 6. PKCE (RFC 7636) ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The OAuth authorization-code exchange's proof key: verifier = <c>[A-Za-z0-9-._~]{43..128}</c>,
    /// challenge = base64url(SHA256(verifier)) with no padding. Pinned to the RFC's Appendix B vector.</summary>
    public static class Pkce
    {
        const string Unreserved = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

        /// <summary>Fill <paramref name="verifier"/> (43..128 chars) with rejection-sampled unreserved characters —
        /// uniform over the 66-character set, where a <c>% 66</c> would be biased.</summary>
        public static void NewVerifier(Span<char> verifier)
        {
            if (verifier.Length is < 43 or > 128) throw new ArgumentOutOfRangeException(nameof(verifier));
            RandomNumberGenerator.GetItems(Unreserved.AsSpan(), verifier);
        }

        /// <summary>base64url(SHA256(verifier)), unpadded. Returns the characters written (43).</summary>
        public static int Challenge(ReadOnlySpan<char> verifier, Span<char> challenge)
        {
            Span<byte> ascii = stackalloc byte[128];
            if (verifier.Length > ascii.Length) throw new ArgumentException("verifier too long", nameof(verifier));
            for (int i = 0; i < verifier.Length; i++) ascii[i] = (byte)verifier[i];
            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(ascii[..verifier.Length], hash);
            return Base64Url(hash, challenge);
        }

        /// <summary>Unpadded base64url of <paramref name="data"/>.</summary>
        public static int Base64Url(ReadOnlySpan<byte> data, Span<char> dst)
        {
            Span<char> b64 = stackalloc char[88];
            if (!Convert.TryToBase64Chars(data, b64, out int written)) throw new ArgumentException("too long", nameof(data));
            int n = 0;
            for (int i = 0; i < written; i++)
            {
                char c = b64[i];
                if (c == '=') break;
                dst[n++] = c == '+' ? '-' : c == '/' ? '_' : c;
            }
            return n;
        }
    }

    // ── 7. hex (file ids) ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Audio file ids are 20 raw bytes on the wire and lowercase hex in every url. (Entity ids are NOT hex —
    /// they are base62 over a 128-bit gid, and <see cref="Base62"/> in <c>Entities/Entities.cs</c> owns that; this
    /// file deliberately does not carry a second base62.)</summary>
    public static class Hex
    {
        const string Digits = "0123456789abcdef";

        public static int Encode(ReadOnlySpan<byte> bytes, Span<char> dst)
        {
            if (dst.Length < bytes.Length * 2) throw new ArgumentException("destination too small", nameof(dst));
            for (int i = 0; i < bytes.Length; i++)
            {
                dst[i * 2] = Digits[bytes[i] >> 4];
                dst[i * 2 + 1] = Digits[bytes[i] & 0xF];
            }
            return bytes.Length * 2;
        }

        public static bool TryDecode(ReadOnlySpan<char> hex, Span<byte> dst)
        {
            if ((hex.Length & 1) != 0 || dst.Length < hex.Length / 2) return false;
            for (int i = 0; i < hex.Length; i += 2)
            {
                int hi = Digit(hex[i]), lo = Digit(hex[i + 1]);
                if (hi < 0 || lo < 0) return false;
                dst[i / 2] = (byte)((hi << 4) | lo);
            }
            return true;
        }

        static int Digit(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1,
        };
    }

    // ── 8. the dealer frame ──────────────────────────────────────────────────────────────────────────────────────────

    public enum DealerFrameKind : byte { Unknown = 0, Ping, Pong, Message, Request }

    /// <summary>One decoded dealer websocket frame. A <c>ref struct</c>: every field is a view into the frame bytes or
    /// into the caller's scratch, so a parse costs nothing and nothing outlives the receive loop's iteration.</summary>
    public readonly ref struct DealerMessage
    {
        public readonly DealerFrameKind Kind;
        /// <summary>The <c>hm://</c> topic of a MESSAGE frame.</summary>
        public readonly ReadOnlySpan<byte> Uri;
        /// <summary>The <c>message_ident</c> of a REQUEST frame.</summary>
        public readonly ReadOnlySpan<byte> Ident;
        /// <summary>The reply key of a REQUEST frame — what <c>Api.Reply</c> answers with.</summary>
        public readonly ReadOnlySpan<byte> Key;
        /// <summary>The <c>Spotify-Connection-Id</c> header, present on the dealer's first MESSAGE.</summary>
        public readonly ReadOnlySpan<byte> ConnectionId;
        /// <summary>The decoded payload: base64 chunks concatenated and, when the frame said so, gunzipped.</summary>
        public readonly ReadOnlySpan<byte> Payload;
        /// <summary>The payload did not fit the scratch buffer and was dropped (the topic is still usable).</summary>
        public readonly bool Truncated;

        internal DealerMessage(DealerFrameKind kind, ReadOnlySpan<byte> uri, ReadOnlySpan<byte> ident,
            ReadOnlySpan<byte> key, ReadOnlySpan<byte> connectionId, ReadOnlySpan<byte> payload, bool truncated)
        {
            Kind = kind;
            Uri = uri;
            Ident = ident;
            Key = key;
            ConnectionId = connectionId;
            Payload = payload;
            Truncated = truncated;
        }

        public bool IsRequest => Kind == DealerFrameKind.Request;
        /// <summary>A Connect cluster push — the frame `Spotify.Connect` folds into <c>Input.Cluster</c> (plan §4.10).</summary>
        public bool IsClusterUpdate => Kind == DealerFrameKind.Message && Uri.StartsWith("hm://connect-state/v1/cluster"u8);
        /// <summary>Another device moved OUR volume (`connect/volume`): a MESSAGE whose payload is a `SetVolumeCommand`,
        /// read by <see cref="DealerFrame.TryReadSetVolume"/> (0.2.9 subscribed the same topic).</summary>
        public bool IsConnectVolume => Kind == DealerFrameKind.Message && Uri.StartsWith("hm://connect-state/v1/connect/volume"u8);
        /// <summary>Another device asked this one to log out (`connect/logout`) — the verb PutState's `supports_logout`
        /// advertises.</summary>
        public bool IsConnectLogout => Kind == DealerFrameKind.Message && Uri.StartsWith("hm://connect-state/v1/connect/logout"u8);
    }

    /// <summary>The dealer's JSON frames. Reflection-free (<c>Utf8JsonReader</c>, never a DOM) and allocation-free
    /// except for the gzip case, which <see cref="Parse"/> names.</summary>
    public static class DealerFrame
    {
        /// <summary>Parse one frame. <paramref name="scratch"/> is the caller's reusable buffer (the receive loop owns
        /// one per connection): base64 payload chunks are decoded into its head and, when the frame is gzipped,
        /// inflated into its tail — so the returned <c>Payload</c> is always ready to decode.
        /// <para>MESSAGE frames carry a <c>payloads</c> ARRAY of base64 chunks that concatenate; REQUEST frames carry a
        /// SINGULAR <c>payload</c> object whose <c>compressed</c> field is base64 → gzip → the command JSON. A
        /// non-base64 entry (social-connect ships a plain object there) is skipped rather than failing the frame:
        /// losing the topic turned a broadcast push into an Unknown in 0.2.9 and the router had nothing to classify.</para>
        /// <para>ALLOCATES only for a gzipped frame: one <c>MemoryStream</c> + one <c>GZipStream</c>, both scoped to
        /// the call. Cluster pushes arrive a few per second at most; the hot path (ping/pong, uncompressed message)
        /// allocates nothing.</para></summary>
        public static DealerMessage Parse(ReadOnlySpan<byte> utf8, byte[] scratch)
        {
            if (utf8.IsEmpty || scratch.Length < 64) return default;
            try
            {
                var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = 64, CommentHandling = JsonCommentHandling.Skip });
                var kind = DealerFrameKind.Unknown;
                ReadOnlySpan<byte> uri = default, key = default, ident = default, connectionId = default;
                bool gzip = false, truncated = false;
                int payloadLength = -1;

                while (reader.Read())
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    if (reader.ValueTextEquals("type"u8))
                    {
                        reader.Read();
                        kind = reader.ValueTextEquals("ping"u8) ? DealerFrameKind.Ping
                             : reader.ValueTextEquals("pong"u8) ? DealerFrameKind.Pong
                             : reader.ValueTextEquals("message"u8) ? DealerFrameKind.Message
                             : reader.ValueTextEquals("request"u8) ? DealerFrameKind.Request
                             : DealerFrameKind.Unknown;
                    }
                    else if (reader.ValueTextEquals("uri"u8)) { reader.Read(); uri = Value(ref reader); }
                    else if (reader.ValueTextEquals("key"u8)) { reader.Read(); key = Value(ref reader); }
                    else if (reader.ValueTextEquals("message_ident"u8)) { reader.Read(); ident = Value(ref reader); }
                    else if (reader.ValueTextEquals("headers"u8)) { reader.Read(); ReadHeaders(ref reader, ref gzip, ref connectionId); }
                    else if (reader.ValueTextEquals("payloads"u8)) { reader.Read(); payloadLength = ReadPayloads(ref reader, scratch, ref truncated); }
                    else if (reader.ValueTextEquals("payload"u8)) { reader.Read(); payloadLength = ReadRequestPayload(ref reader, scratch, ref gzip, ref truncated); }
                }

                ReadOnlySpan<byte> payload = payloadLength > 0 ? scratch.AsSpan(0, payloadLength) : default;
                if (payloadLength > 0 && gzip)
                {
                    int inflated = Inflate(scratch, payloadLength, scratch, payloadLength, scratch.Length - payloadLength);
                    if (inflated < 0) { payload = default; truncated = true; }
                    else payload = scratch.AsSpan(payloadLength, inflated);
                }
                return new DealerMessage(kind, uri, ident, key, connectionId, payload, truncated);
            }
            catch (JsonException)
            {
                return default;   // malformed ⇒ Unknown, exactly as 0.2.9's parser answered
            }
        }

        /// <summary>The raw bytes of the string token the reader is on. The input is one contiguous span, so a value
        /// never arrives as a sequence.</summary>
        static ReadOnlySpan<byte> Value(scoped ref Utf8JsonReader reader)
            => reader.TokenType == JsonTokenType.String && !reader.HasValueSequence ? reader.ValueSpan : default;

        static void ReadHeaders(scoped ref Utf8JsonReader reader, ref bool gzip, ref ReadOnlySpan<byte> connectionId)
        {
            if (reader.TokenType != JsonTokenType.StartObject) return;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) return;
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                bool isEncoding = reader.ValueTextEquals("Transfer-Encoding"u8) || reader.ValueTextEquals("transfer-encoding"u8);
                bool isConnection = reader.ValueTextEquals("Spotify-Connection-Id"u8) || reader.ValueTextEquals("spotify-connection-id"u8);
                reader.Read();
                if (isEncoding) { if (Value(ref reader).IndexOf("gzip"u8) >= 0) gzip = true; }
                else if (isConnection) connectionId = Value(ref reader);
            }
        }

        static int ReadPayloads(scoped ref Utf8JsonReader reader, byte[] scratch, ref bool truncated)
        {
            if (reader.TokenType != JsonTokenType.StartArray) return -1;
            int written = 0;
            bool any = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) break;
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) { reader.Skip(); continue; }
                if (reader.TokenType != JsonTokenType.String) continue;
                var status = Base64.DecodeFromUtf8(Value(ref reader), scratch.AsSpan(written), out _, out int decoded);
                if (status == System.Buffers.OperationStatus.InvalidData) continue;              // a plain-JSON entry
                if (status == System.Buffers.OperationStatus.DestinationTooSmall) { truncated = true; break; }
                written += decoded;
                any = true;
            }
            return any ? written : -1;
        }

        static int ReadRequestPayload(scoped ref Utf8JsonReader reader, byte[] scratch, ref bool gzip, ref bool truncated)
        {
            if (reader.TokenType != JsonTokenType.StartObject) return -1;
            int written = -1;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                bool compressed = reader.ValueTextEquals("compressed"u8);
                reader.Read();
                if (!compressed || reader.TokenType != JsonTokenType.String) continue;
                var status = Base64.DecodeFromUtf8(Value(ref reader), scratch, out _, out int decoded);
                if (status == System.Buffers.OperationStatus.DestinationTooSmall) { truncated = true; continue; }
                if (status == System.Buffers.OperationStatus.InvalidData) continue;
                written = decoded;
                gzip = true;    // the compressed request payload is always gzip
            }
            return written;
        }

        /// <summary>Gunzip <paramref name="length"/> bytes of <paramref name="src"/> into <paramref name="dst"/> at
        /// <paramref name="dstOffset"/>. Returns the inflated length, or -1 when it did not fit / was not gzip.</summary>
        internal static int Inflate(byte[] src, int length, byte[] dst, int dstOffset, int dstLength)
        {
            if (dstLength <= 0) return -1;
            try
            {
                using var input = new MemoryStream(src, 0, length, writable: false);
                using var gz = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
                int total = 0;
                while (total < dstLength)
                {
                    int read = gz.Read(dst, dstOffset + total, dstLength - total);
                    if (read == 0) return total;
                    total += read;
                }
                return -1;   // more inflated bytes than the buffer holds
            }
            catch (InvalidDataException) { return -1; }
        }

        /// <summary>A `SetVolumeCommand` (the `connect/volume` MESSAGE): field 1 = volume (varint, 0..65535), field 2 =
        /// `command_options` whose field 1 is the SENDER's message id (the id our PutState must echo). Unknown fields are
        /// skipped; a body with no volume answers false. PURE, allocation-free (ported from 0.2.9
        /// `ConnectCommandRouter.TryParseSetVolume`).</summary>
        public static bool TryReadSetVolume(ReadOnlySpan<byte> payload, out int volume, out uint messageId)
        {
            volume = 0;
            messageId = 0;
            bool haveVolume = false;
            int o = 0;
            while (o < payload.Length)
            {
                if (!TryVarint(payload, ref o, out ulong key)) break;
                int field = (int)(key >> 3), wire = (int)(key & 7);
                if (field == 1 && wire == 0)
                {
                    if (!TryVarint(payload, ref o, out ulong raw) || raw > int.MaxValue) break;
                    volume = (int)Math.Min(raw, 65535UL);
                    haveVolume = true;
                }
                else if (field == 2 && wire == 2)
                {
                    if (!TryVarint(payload, ref o, out ulong length) || length > (ulong)(payload.Length - o)) break;
                    ReadOnlySpan<byte> options = payload.Slice(o, (int)length);
                    o += (int)length;
                    int p = 0;
                    while (p < options.Length && TryVarint(options, ref p, out ulong k))
                    {
                        if (k == 0x08) { if (TryVarint(options, ref p, out ulong id)) messageId = unchecked((uint)id); break; }
                        if (!SkipField(options, ref p, (int)(k & 7))) break;
                    }
                }
                else if (!SkipField(payload, ref o, wire)) break;
            }
            return haveVolume;
        }

        static bool TryVarint(ReadOnlySpan<byte> bytes, ref int offset, out ulong value)
        {
            value = 0;
            for (int shift = 0; shift < 64 && offset < bytes.Length; shift += 7)
            {
                byte b = bytes[offset++];
                value |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return true;
            }
            return false;
        }

        static bool SkipField(ReadOnlySpan<byte> bytes, ref int offset, int wire)
        {
            switch (wire)
            {
                case 0: return TryVarint(bytes, ref offset, out _);
                case 1: if (bytes.Length - offset < 8) return false; offset += 8; return true;
                case 2:
                    if (!TryVarint(bytes, ref offset, out ulong length) || length > (ulong)(bytes.Length - offset)) return false;
                    offset += (int)length;
                    return true;
                case 5: if (bytes.Length - offset < 4) return false; offset += 4; return true;
                default: return false;
            }
        }

        /// <summary>The REQUEST ack. The key is escaped, never concatenated raw.</summary>
        public static int WriteReply(Span<byte> dst, ReadOnlySpan<byte> key, bool ok)
        {
            int n = Write("{\"type\":\"reply\",\"key\":\""u8, dst);
            if (n == 0) return 0;
            for (int i = 0; i < key.Length; i++)
            {
                byte b = key[i];
                if (b is (byte)'"' or (byte)'\\')
                {
                    if (n + 2 > dst.Length) return 0;
                    dst[n++] = (byte)'\\';
                    dst[n++] = b;
                }
                else if (b >= 0x20)
                {
                    if (n + 1 > dst.Length) return 0;
                    dst[n++] = b;
                }
            }
            int tail = Write(ok ? "\",\"payload\":{\"success\":true}}"u8 : "\",\"payload\":{\"success\":false}}"u8, dst[n..]);
            return tail == 0 ? 0 : n + tail;
        }

        static int Write(ReadOnlySpan<byte> literal, Span<byte> dst)
        {
            if (dst.Length < literal.Length) return 0;
            literal.CopyTo(dst);
            return literal.Length;
        }
    }

    // ── 9. the audio-key packets (0x0c / 0x0d / 0x0e) ────────────────────────────────────────────────────────────────

    /// <summary>The AP's key exchange, proto-free: request = file_id(20) ++ track_gid(16) ++ seq(u32 BE) ++ 00 00;
    /// the AP answers 0x0d = seq ++ key(16) or 0x0e = seq ++ code(u16).</summary>
    public static class AudioKey
    {
        public const int RequestLength = 42;
        public const int KeyLength = 16;

        public static int WriteRequest(ReadOnlySpan<byte> fileId, ReadOnlySpan<byte> trackGid, uint seq, Span<byte> dst)
        {
            int n = fileId.Length + trackGid.Length + 6;
            if (dst.Length < n) throw new ArgumentException("destination too small", nameof(dst));
            dst[..n].Clear();
            fileId.CopyTo(dst);
            trackGid.CopyTo(dst[fileId.Length..]);
            BinaryPrimitives.WriteUInt32BigEndian(dst[(fileId.Length + trackGid.Length)..], seq);
            return n;
        }

        /// <summary>0x0d: seq ++ key(16).</summary>
        public static bool TryReadKey(ReadOnlySpan<byte> payload, out uint seq, Span<byte> key16)
        {
            seq = 0;
            if (payload.Length < 20 || key16.Length < KeyLength) return false;
            seq = BinaryPrimitives.ReadUInt32BigEndian(payload);
            payload.Slice(4, KeyLength).CopyTo(key16);
            return true;
        }

        /// <summary>0x0e: seq ++ code(u16). A missing code answers -1 (0.2.9's shape).</summary>
        public static bool TryReadError(ReadOnlySpan<byte> payload, out uint seq, out int code)
        {
            seq = 0;
            code = -1;
            if (payload.Length < 4) return false;
            seq = BinaryPrimitives.ReadUInt32BigEndian(payload);
            if (payload.Length >= 6) code = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(4, 2));
            return true;
        }
    }

    // ── 10. the request fold ─────────────────────────────────────────────────────────────────────────────────────────
    //
    // 0.2.9 had ~20 `Spotify*Service` classes, each re-deciding a url, a verb and a header dictionary (three
    // `Dictionary<string,string>` allocations per call). Here a request is a VALUE folded from (session, kind, args):
    // `Spotify.Api.cs` picks the kind and fills the arguments, and the runner turns the value into an
    // `HttpRequestMessage`. The header SET is a bit field, so "which headers does this route need" is a constant
    // rather than a dictionary — and the captured desktop tuple the gateway gates its mutation routes on is ONE flag
    // rather than a copied dictionary literal in every caller.

    public enum Verb : byte { Get, Post, Put, Delete, Patch }

    /// <summary>Which host answers. The two variable ones (<see cref="ApiHost.Spclient"/>, <see cref="ApiHost.Dealer"/>)
    /// come from apresolve and live in the session; the rest are fixed names.</summary>
    public enum ApiHost : byte { Spclient = 0, SpclientWg, Pathfinder, Login5, ClientToken, ApResolve, Dealer }

    /// <summary>The headers a route needs. Bearer / client-token / identity are stamped by the runner from the
    /// session; the rest are constants the fold selects.</summary>
    [Flags]
    public enum HeaderSet : uint
    {
        None = 0,
        Bearer = 1 << 0,
        ClientToken = 1 << 1,
        /// <summary>App-Platform + Spotify-App-Version + User-Agent — the gateway's client-identity tuple.</summary>
        Identity = 1 << 2,
        AcceptLanguage = 1 << 3,
        AcceptProtobuf = 1 << 4,
        AcceptJson = 1 << 5,
        ContentProtobuf = 1 << 6,
        ContentJson = 1 << 7,
        /// <summary>x-www-form-urlencoded DESPITE a protobuf body — the playlist-v2 gateway quirk. Anything else
        /// routes to a passive read handler that 200-OKs without mutating (the silent no-op class).</summary>
        ContentForm = 1 << 8,
        /// <summary>The body is gzipped and carries <c>X-Transfer-Encoding: gzip</c>.</summary>
        GzipBody = 1 << 9,
        /// <summary>X-Spotify-Connection-Id, from the dealer's first frame.</summary>
        ConnectionId = 1 << 10,
        NoStore = 1 << 11,
        ApplyLenses = 1 << 12,
        AppliedLenses = 1 << 13,
        AcceptListItems = 1 << 14,
        AcceptGeoblock = 1 << 15,
        DsaMode = 1 << 16,
        Origin = 1 << 17,
        PathfinderDesktop = 1 << 18,
        PathfinderWeb = 1 << 19,
        /// <summary>Origin + Referer of the xpui shell — the video manifest and PlayReady licence routes' CORS fence (G-144).</summary>
        XpuiOrigin = 1 << 20,
        /// <summary>Accept: */* (the video manifest route, G-144).</summary>
        AcceptAny = 1 << 21,
        /// <summary>The PlayReady licence POST: text/xml; charset=utf-8 + the AcquireLicense SOAPAction (G-144).</summary>
        SoapLicense = 1 << 22,
        /// <summary>The bare word <c>Accept: protobuf</c> — what the official client puts on the connect-state transfer POST
        /// (capture 2026-10-01, 3 of 3); not the <c>application/protobuf</c> of <see cref="AcceptProtobuf"/>.</summary>
        AcceptBareProtobuf = 1 << 23,
        /// <summary>#48 Mix: <c>spotify-apply-lenses: mix,auto</c> (instead of <see cref="ApplyLenses"/>'s <c>auto</c>) and
        /// <c>spotify-list-player-enabled: true</c>, as the official client sends on a mixed list (capture report §3.6).</summary>
        MixLens = 1 << 24,
        /// <summary>#48 Mix M8: the <c>harmonize</c> lens ahead of the others (Smart reorder: Spotify's own order for smooth transitions,
        /// the lens the official client requests with its Auto mix toggle). Which place the name takes in the header is open.</summary>
        HarmonizeLens = 1 << 25,
        /// <summary>AI DJ: <c>x-dynamic-device-context</c>, the value <c>Spotify.Api.DeviceContext</c> holds (plan-dj §1.2: every lexicon
        /// session GET carries it).</summary>
        DeviceContext = 1 << 26,
        /// <summary>AI DJ: <c>Time-Zone</c>, the local zone as an IANA id (<c>Spotify.Api.LocalTimeZone</c>), as the official client sends it on
        /// the lexicon session routes (dj-protocol §2.1).</summary>
        TimeZone = 1 << 27,
        /// <summary>AI DJ: <c>X-Client-Id</c>, the keymaster client id this session authenticated with (<c>Identity.ClientId</c>), as the
        /// official client sends it on the lexicon session routes (dj-protocol §2.1).</summary>
        ClientId = 1 << 28,
    }

    /// <summary>Which request. One per FAMILY, not one per caller: <c>Spotify.Api.cs</c>'s function per request picks
    /// the kind and fills the arguments.</summary>
    public enum RequestKind : byte
    {
        /// <summary>POST /extended-metadata/v0/extended-metadata — the 300-uri batch (P4).</summary>
        ExtendedMetadata = 0,
        /// <summary>POST the pathfinder persisted query (api-partner).</summary>
        Pathfinder,
        PlaylistRead, PlaylistDiff, PlaylistChanges, PlaylistCreate, PlaylistSignals, RootlistRead, RootlistChanges,
        RecentsPage, RecentsDiff,
        CollectionPage, CollectionDelta, CollectionWrite,
        ConnectStatePut, ConnectStateTransfer, ConnectStateCommand, ConnectStateVolume,
        ContextResolve, Autoplay, StorageResolve, ServerTime, Profile, Popcount,
        /// <summary>GET <c>/inspiredby-mix/v2/seed_to_playlist/&lt;seed uri&gt;?response-format=json</c> — "Start radio"'s
        /// seed → its radio PLAYLIST (G-251, 0.2.9 <c>GetInspiredByMixPlaylistAsync</c>). <c>Args.Id</c> is the literal
        /// <c>spotify:track:…</c> / <c>spotify:artist:…</c>; its colons stay unescaped in the path segment.</summary>
        RadioSeed,
        /// <summary>The escape hatch: <c>Args.Path</c> verbatim on <c>Args.Host</c> with <c>Args.Headers</c>. A new
        /// route lands here first and graduates to a kind when a second caller wants it.</summary>
        Custom,
    }

    /// <summary>#48 Mix: how a <see cref="RequestKind.PlaylistSignals"/> POST travels (<see cref="RequestArgs.Number"/>): the
    /// <c>spotify-apply-lenses</c> header and the <c>spotify-playlist-sync-reason</c> (protocol §1.1, §3). Which write takes
    /// which route is <c>Spotify.Mixes.RouteOf</c>'s table, the one place to change it.</summary>
    public enum SignalRoute : byte
    {
        /// <summary><c>auto</c>, <c>CA8QAQ==</c> {1:15,2:1}: every signal outside Mix, and Mix off [wire].</summary>
        Edit = 0,
        /// <summary><c>mix,auto</c> (+ <c>spotify-list-player-enabled</c>), <c>CBAQAQ==</c> {1:16,2:1}: Mix on [wire].</summary>
        MixOn = 1,
        /// <summary><c>mix,auto</c> (+ <c>spotify-list-player-enabled</c>), <c>CA8QAQ==</c>: a transition save, sent after Mix on in
        /// the captured page session [wire].</summary>
        MixLens = 2,
    }

    /// <summary>What a request needs beyond the session. A <c>ref struct</c> with writable fields, so a caller builds
    /// it with an object initializer and nothing is copied.</summary>
    public ref struct RequestArgs
    {
        /// <summary>The primary id in the path (a playlist id, our device id, a file id hex, a username).</summary>
        public ReadOnlySpan<char> Id;
        /// <summary>The secondary id (the target device of a transfer / command / volume, a revision).</summary>
        public ReadOnlySpan<char> Id2;
        /// <summary>The request body, already encoded (protobuf or JSON).</summary>
        public ReadOnlySpan<byte> Body;
        /// <summary>The route's one number — a revision, a volume, a page size.</summary>
        public long Number;
        /// <summary>The route's one flag (autopodcast vs autoplay, web-player vs desktop pathfinder).</summary>
        public bool Flag;
        /// <summary><see cref="RequestKind.Custom"/> only: the verbatim path (must start with '/').</summary>
        public ReadOnlySpan<char> Path;
        /// <summary><see cref="RequestKind.Custom"/> only.</summary>
        public ApiHost Host;
        /// <summary><see cref="RequestKind.Custom"/> only.</summary>
        public Verb Verb;
        /// <summary><see cref="RequestKind.Custom"/> only.</summary>
        public HeaderSet Headers;
    }

    /// <summary>A folded request. <see cref="Request.Path"/> points into the buffer the caller passed to
    /// <see cref="Build"/> and <see cref="Request.Body"/> into the caller's body: nothing here allocates, and nothing
    /// outlives the call that sends it.</summary>
    public readonly ref struct Request
    {
        public readonly Verb Verb;
        public readonly ApiHost Host;
        public readonly ReadOnlySpan<char> Path;
        public readonly HeaderSet Headers;
        public readonly ReadOnlySpan<byte> Body;
        /// <summary>The <c>spotify-playlist-sync-reason</c> value, or empty. The gateway gates the playlist routes on
        /// it: CAk= edit, CAw= create, CA8QAQ== signals, CAwQAQ== cold list, CAEQAQ== list diff.</summary>
        public readonly ReadOnlySpan<char> SyncReason;

        internal Request(Verb verb, ApiHost host, ReadOnlySpan<char> path, HeaderSet headers,
            ReadOnlySpan<byte> body, ReadOnlySpan<char> syncReason = default)
        {
            Verb = verb;
            Host = host;
            Path = path;
            Headers = headers;
            Body = body;
            SyncReason = syncReason;
        }

        public bool IsEmpty => Path.IsEmpty;
    }

    /// <summary>Appends into the caller's path buffer. No string, no interpolation, no allocation.</summary>
    public ref struct PathWriter
    {
        readonly Span<char> _buffer;
        int _length;

        public PathWriter(Span<char> buffer)
        {
            _buffer = buffer;
            _length = 0;
        }

        public readonly ReadOnlySpan<char> Written => _buffer[.._length];

        public void Append(ReadOnlySpan<char> s)
        {
            if (_length + s.Length > _buffer.Length) throw new ArgumentException("path buffer too small");
            s.CopyTo(_buffer[_length..]);
            _length += s.Length;
        }

        public void Append(long value)
        {
            if (!value.TryFormat(_buffer[_length..], out int written)) throw new ArgumentException("path buffer too small");
            _length += written;
        }

        /// <summary>Percent-encode everything outside the unreserved set: an id goes into a path SEGMENT, and a
        /// user-minted playlist id or a device id is not guaranteed to be url-safe.</summary>
        public void AppendEscaped(ReadOnlySpan<char> s)
        {
            const string HexDigits = "0123456789ABCDEF";
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.' or '~')
                {
                    Append(s.Slice(i, 1));
                }
                else if (c < 0x80)
                {
                    Append("%");
                    Append(HexDigits.AsSpan(c >> 4, 1));
                    Append(HexDigits.AsSpan(c & 0xF, 1));
                }
                else
                {
                    Append("_");   // non-ASCII never appears in a Spotify id; fold it rather than mis-encode it
                }
            }
        }
    }

    /// <summary>THE fold: (kind, args) ⇒ the request. Pure — no clock, no socket, no allocation — so every route in
    /// <c>Spotify.Api.cs</c> is pinned by a test that asserts the verb, the path and the header set.</summary>
    public static Request Build(RequestKind kind, in RequestArgs args, Span<char> path)
    {
        // The session is the RUNNER's business (which host answers, which bearer is stamped); the fold reads only the
        // kind and the args, which is what makes every route's test one line with no session to build.
        const HeaderSet Common = HeaderSet.Bearer | HeaderSet.ClientToken | HeaderSet.Identity | HeaderSet.AcceptLanguage;
        // The captured desktop tuple the playlist-v2 gateway gates its mutation routes on. A request missing it
        // 200-OKs against a PASSIVE handler that never mutates state — the silent no-op class 0.2.9 chased for a week.
        const HeaderSet Mutation = Common | HeaderSet.ContentForm | HeaderSet.ApplyLenses | HeaderSet.NoStore
                                 | HeaderSet.AcceptGeoblock | HeaderSet.DsaMode | HeaderSet.Origin;

        var w = new PathWriter(path);
        switch (kind)
        {
            case RequestKind.ExtendedMetadata:
                w.Append("/extended-metadata/v0/extended-metadata");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.ContentProtobuf | HeaderSet.AcceptProtobuf, args.Body);

            case RequestKind.Pathfinder:
                w.Append("/pathfinder/v2/query");
                return new Request(Verb.Post, ApiHost.Pathfinder, w.Written,
                    Common | HeaderSet.ContentJson | HeaderSet.AcceptJson
                    | (args.Flag ? HeaderSet.PathfinderWeb : HeaderSet.PathfinderDesktop), args.Body);

            case RequestKind.PlaylistRead:
                w.Append("/playlist/v2/playlist/");
                w.AppendEscaped(args.Id);
                return new Request(Verb.Get, ApiHost.Spclient, w.Written, Common | HeaderSet.AcceptProtobuf, default);

            case RequestKind.PlaylistDiff:
                w.Append("/playlist/v2/playlist/");
                w.AppendEscaped(args.Id);
                w.Append("/diff?revision=");
                w.AppendEscaped(args.Id2);
                return new Request(Verb.Get, ApiHost.Spclient, w.Written, Common | HeaderSet.AcceptProtobuf, default);

            case RequestKind.PlaylistChanges:
                w.Append("/playlist/v2/playlist/");
                w.AppendEscaped(args.Id);
                w.Append("/changes");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written, Mutation, args.Body, "CAk=");

            case RequestKind.PlaylistCreate:
                w.Append("/playlist/v2/playlist/");
                w.AppendEscaped(args.Id);
                w.Append("/changes");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written, Mutation, args.Body, "CAw=");

            case RequestKind.PlaylistSignals:
                w.Append("/playlist/v2/playlist/");
                w.AppendEscaped(args.Id);
                w.Append("/signals");
                // #48 Mix: args.Number is the SignalRoute (protocol §1.1, §3): the lens header and the sync-reason a signal travels
                // with. Edit (0, every signal before Mix, the Tune strip) = `auto` + {1:15,2:1}; MixOn = `mix,auto` + {1:16,2:1};
                // MixLens = `mix,auto` + {1:15,2:1}.
                var route = (SignalRoute)args.Number;
                return new Request(Verb.Post, ApiHost.Spclient, w.Written,
                    Mutation | HeaderSet.AcceptProtobuf | (route == SignalRoute.Edit ? HeaderSet.None : HeaderSet.MixLens), args.Body,
                    route == SignalRoute.MixOn ? "CBAQAQ==" : "CA8QAQ==");

            case RequestKind.RootlistRead:
                w.Append("/playlist/v2/user/");
                w.AppendEscaped(args.Id);
                w.Append("/rootlist?decorate=revision");
                return new Request(Verb.Get, ApiHost.Spclient, w.Written, Common | HeaderSet.AcceptProtobuf, default);

            case RequestKind.RootlistChanges:
                w.Append("/playlist/v2/user/");
                w.AppendEscaped(args.Id);
                w.Append("/rootlist/changes");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written, Mutation, args.Body, "CAk=");

            case RequestKind.RecentsPage:
            case RequestKind.RecentsDiff:
                bool diff = kind == RequestKind.RecentsDiff;
                w.Append(diff ? "/playlist/v2/list/recents/page/diff" : "/playlist/v2/list/recents/page");
                return new Request(Verb.Get, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.AcceptProtobuf | HeaderSet.ApplyLenses | HeaderSet.AcceptListItems
                    | (diff ? HeaderSet.AppliedLenses : HeaderSet.None),
                    default, diff ? "CAEQAQ==" : "CAwQAQ==");

            case RequestKind.CollectionPage:
                w.Append("/collection/v2/paging");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.ContentProtobuf | HeaderSet.AcceptProtobuf, args.Body);

            case RequestKind.CollectionDelta:
                w.Append("/collection/v2/delta");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.ContentProtobuf | HeaderSet.AcceptProtobuf, args.Body);

            case RequestKind.CollectionWrite:
                w.Append("/collection/v2/write");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.ContentProtobuf | HeaderSet.AcceptProtobuf, args.Body);

            case RequestKind.ConnectStatePut:
                w.Append("/connect-state/v1/devices/");
                w.AppendEscaped(args.Id);
                if (args.Flag) w.Append("?wake-devices=false");   // the picker-opened PUT only (3 of 3 captured; the sibling POST wakes)
                return new Request(Verb.Put, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.ContentProtobuf | HeaderSet.ConnectionId | HeaderSet.GzipBody, args.Body);

            case RequestKind.ConnectStateTransfer:
                w.Append("/connect-state/v1/connect/transfer/from/");
                w.AppendEscaped(args.Id);
                w.Append("/to/");
                w.AppendEscaped(args.Id2);
                return new Request(Verb.Post, ApiHost.Spclient, w.Written, Common | HeaderSet.ContentProtobuf, args.Body);

            case RequestKind.ConnectStateCommand:
                w.Append("/connect-state/v1/player/command/from/");
                w.AppendEscaped(args.Id);
                w.Append("/to/");
                w.AppendEscaped(args.Id2);
                return new Request(Verb.Post, ApiHost.Spclient, w.Written, Common | HeaderSet.ContentJson, args.Body);

            case RequestKind.ConnectStateVolume:
                w.Append("/connect-state/v1/connect/volume/from/");
                w.AppendEscaped(args.Id);
                w.Append("/to/");
                w.AppendEscaped(args.Id2);
                return new Request(Verb.Post, ApiHost.Spclient, w.Written, Common | HeaderSet.ContentJson, args.Body);

            case RequestKind.ContextResolve:
                w.Append("/context-resolve/v1/");
                w.AppendEscaped(args.Id);
                return new Request(Verb.Get, ApiHost.Spclient, w.Written, Common | HeaderSet.AcceptJson, default);

            case RequestKind.Autoplay:
                w.Append(args.Flag ? "/context-resolve/v1/autopodcast" : "/context-resolve/v1/autoplay");
                return new Request(Verb.Post, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.ContentJson | HeaderSet.AcceptJson, args.Body);

            case RequestKind.RadioSeed:
                // The seed is our own well-formed `spotify:<kind>:<base62>` text: ':' is a legal pchar (RFC 3986 §3.3) and
                // the captured desktop client sends it literally, so it is appended raw rather than through AppendEscaped.
                w.Append("/inspiredby-mix/v2/seed_to_playlist/");
                w.Append(args.Id);
                w.Append("?response-format=json");
                return new Request(Verb.Get, ApiHost.Spclient, w.Written, Common | HeaderSet.AcceptJson, default);

            case RequestKind.StorageResolve:
                // v2, and the format segment is the whole point. v1 (`/storage-resolve/files/audio/interactive/{id}`)
                // is a url SIGNER keyed by the file id alone, so whatever the id's format it signs a url into the OGG
                // object namespace: a FLAC id resolved through it answers a mirror set whose host never had that
                // object, and every body range 404s at byte 0 while the id-keyed head service happily serves 80 KiB of
                // the same id. `Args.Number` is the wire format (`metadata.proto` AudioFile.Format: 0/1/2 Ogg, 16
                // FLAC, 22 FLAC 24-bit); `?product=0` is the captured desktop form.
                w.Append("/storage-resolve/v2/files/audio/interactive/");
                w.Append(args.Number);
                w.Append("/");
                w.AppendEscaped(args.Id);
                w.Append("?product=0");
                return new Request(Verb.Get, ApiHost.Spclient, w.Written, Common | HeaderSet.AcceptProtobuf, default);

            case RequestKind.ServerTime:
                w.Append("/melody/v1/time");
                return new Request(Verb.Get, ApiHost.Spclient, w.Written,
                    Common | HeaderSet.AcceptJson | HeaderSet.NoStore, default);

            case RequestKind.Popcount:
                w.Append("/popcount/v2/playlist/");
                w.AppendEscaped(args.Id);
                w.Append("/count");
                return new Request(Verb.Get, ApiHost.Spclient, w.Written, Common | HeaderSet.AcceptJson, default);

            case RequestKind.Custom:
                w.Append(args.Path);
                return new Request(args.Verb, args.Host, w.Written, args.Headers, args.Body);

            default:
                return default;
        }
    }

    // ── 11. two small wire parses the session itself needs ───────────────────────────────────────────────────────────

    /// <summary>apresolve answers <c>{"accesspoint":["host:port",…],"spclient":[…],"dealer-g2":[…]}</c>. Returns how many
    /// hosts were written, as RANGES into <paramref name="json"/> — no strings, and the caller keeps the order (the
    /// AP failover walks it, :4070 first).</summary>
    public static int ParseHosts(ReadOnlySpan<byte> json, ReadOnlySpan<byte> key, Span<Range> into)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = 8 });
        int n = 0;
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals(key)) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) return 0;
            while (reader.Read() && reader.TokenType == JsonTokenType.String && n < into.Length)
            {
                int start = (int)reader.TokenStartIndex + 1;             // past the opening quote
                into[n++] = new Range(start, start + reader.ValueSpan.Length);
            }
            return n;
        }
        return 0;
    }

    /// <summary>Split a <c>host:port</c> entry. A missing or malformed port answers <paramref name="fallbackPort"/>.</summary>
    public static (int HostLength, int Port) SplitHostPort(ReadOnlySpan<byte> entry, int fallbackPort)
    {
        int colon = entry.IndexOf((byte)':');
        if (colon < 0) return (entry.Length, fallbackPort);
        int port = 0;
        for (int i = colon + 1; i < entry.Length; i++)
        {
            if (entry[i] is < (byte)'0' or > (byte)'9') { port = 0; break; }
            port = port * 10 + (entry[i] - '0');
        }
        return (colon, port == 0 ? fallbackPort : port);
    }

    /// <summary>The AP's ProductInfo push (cmd 0x50) is an XML blob. The facts the session wants out of it are element
    /// VALUES, so the whole parse is "find <c>&lt;name&gt;</c>, take bytes until <c>&lt;</c>" — no XML DOM, no
    /// reflection, no allocation — and a malformed blob answers empty instead of throwing.</summary>
    public static class ProductXml
    {
        public static ReadOnlySpan<byte> Value(ReadOnlySpan<byte> xml, ReadOnlySpan<byte> element)
        {
            for (int i = 0; i + element.Length + 2 < xml.Length; i++)
            {
                if (xml[i] != (byte)'<' || !xml[(i + 1)..].StartsWith(element)) continue;
                int close = i + 1 + element.Length;
                if (close >= xml.Length || xml[close] != (byte)'>') continue;
                int start = close + 1;
                int end = xml[start..].IndexOf((byte)'<');
                return end < 0 ? default : xml.Slice(start, end);
            }
            return default;
        }

        /// <summary>Premium (including premium_mini / _student / _family). Anything else is Free, and an UNREADABLE
        /// blob is <see cref="Tier.Unknown"/> — which the gate treats as Free, never optimistically as Premium.</summary>
        public static Tier TierOf(ReadOnlySpan<byte> xml)
        {
            var type = Value(xml, "type"u8);
            return type.IsEmpty ? Tier.Unknown : type.StartsWith("premium"u8) ? Tier.Premium : Tier.Free;
        }
    }
}
