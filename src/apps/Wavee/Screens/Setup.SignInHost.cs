// ── Screens/Setup.SignInHost.cs ────────────────────────────────────────────────────────────────────────────────────────
// the sign-in flows as a view sees them (`ISetupSignInHost`, themes plan T11c)
//
// Role: CORE (engine-free: reads the sign-in state, the session and the account; no element, token or role)
//
// The door's body and footer and the wizard's Sign in page used to read `Spotify.SignIn.State`, `Spotify.Status`, `Spotify.Fault` and the account's user row themselves. A theme may not name
// those types (WVTH002), so the views read these facts instead: every fact method reads the same signals the components read, in the same order, so the reading render subscribes to
// exactly what it did before. The verbs are the ones the door and the wizard already shared (`WizardModel.cs` §4).

using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class Setup
{
    /// <summary>The one implementation of <see cref="ISetupSignInHost"/> (stateless: everything it answers is read live).</summary>
    sealed class SignInHost : ISetupSignInHost
    {
        /// <summary>The inspector's signed-out phase (<c>dialog kind=signin</c>), held while its surface is open; null everywhere else. UI THREAD.</summary>
        internal static Spotify.SessionPhase? StagedPhase;

        public static readonly SignInHost Instance = new();

        public SetupSignInFacts Facts()
        {
            Spotify.SignInState st = Spotify.SignIn.State.Value;
            Spotify.SessionPhase phase = Phase();
            Spotify.SessionFault fault = Spotify.Fault.Value;
            SignInFacet facet = SignInRules.Project(in st, phase, fault);
            bool notOnline = NotOnline();
            return new SetupSignInFacts(
                facet,
                st.Handed,
                phase == Spotify.SessionPhase.Minting,
                Commands.BusyMessageKey(in st),
                facet == SignInFacet.Failed ? SignInRules.FailureKey(in st, fault) : "",
                facet != SignInFacet.Done && !notOnline && SignInRules.NeedsPairingCode(in st),   // offline plan 10.10: no code is asked for while not online
                st.HasChallenge ? st.UserCode : "",
                SignInRules.ShowsOffline(facet, notOnline),
                SignInRules.IsOfflineMode(Connectivity.State.Value));
        }

        public SetupPairingFacts Pairing()
        {
            Spotify.SignInState st = Spotify.SignIn.State.Value;
            bool notOnline = NotOnline();
            // Not online and no code under way: none is asked for (offline plan 10.10), so the card is not "working" and does not offer "Get a new code".
            bool offline = notOnline && st.Code != Spotify.SignInStage.Starting;
            bool working = !offline && (st.Code == Spotify.SignInStage.Starting || (st.Code == Spotify.SignInStage.Idle && !st.Handed));
            if (!st.HasChallenge) return new SetupPairingFacts(false, working, st.Code == Spotify.SignInStage.Failed, "", "", 0L, offline);
            string scanUri = st.VerificationUriComplete.Length > 0 ? st.VerificationUriComplete : st.VerificationUri;
            return new SetupPairingFacts(true, working, st.Code == Spotify.SignInStage.Failed, st.UserCode, scanUri, st.CodeExpiresAtMs);
        }

        public SetupLoginStepFacts Step()
        {
            Spotify.SignInState st = Spotify.SignIn.State.Value;
            Spotify.SessionPhase phase = Phase();
            return new SetupLoginStepFacts(Commands.LoginStep(st.Handed, phase), phase == Spotify.SessionPhase.Failed);
        }

        public bool NeedsPairingChallenge(WizardPage activePage)
        {
            Spotify.SignInState st = Spotify.SignIn.State.Value;
            Spotify.SessionFault fault = Spotify.Fault.Value;
            SignInFacet facet = SignInRules.Project(in st, Phase(), fault);
            return !NotOnline() && Commands.NeedsPairingChallenge(activePage, facet, in st);   // offline plan 10.10: no code while not online
        }

        public SetupAccountFacts Account()
        {
            _ = Entities.Current.Users.Changed.Value;   // subscribe: the account's identity lands a tick after Online
            User me = User.Me;
            bool known = me.IsValid && me.Knows(UserFields.Identity);
            Spotify.Session s = Spotify.Current;
            string account = s.Username.IsEmpty ? "" : Entities.Strings.Resolve(s.Username);
            string name = SignInPresentation.DisplayNameFor(known ? new AccountName(account, Entities.Strings.Resolve(me.NameId)) : null, null) ?? account;
            return new SetupAccountFacts(name, known ? Controls.ArtUrl(me.ImageId) : null, s.Tier == Spotify.Tier.Premium);
        }

        public void StartBrowser() => Setup.StartBrowser();
        public void StartPairing() => Setup.StartPairing();
        public void CancelBrowser() => Setup.CancelBrowser();
        public void Retry() => RetryFor(Spotify.SignIn.State.Peek())();
        public void SwitchAccount() => Setup.SwitchAccount();

        public void RetryConnection() => RetryLink();

        /// <summary>Offline plan 10.10's Retry, the dialog's and the wizard's: the link is asked again. In Offline mode it is "Go online" (the strip's
        /// verb for the mode, 10.2): the mode goes off through the toggles' one door, which writes the setting and then
        /// <see cref="Connectivity.SetOfflineMode"/>, so the state starts at Connecting.</summary>
        internal static void RetryLink()
        {
            if (SignInRules.IsOfflineMode(Connectivity.State.Peek())) Shell.RequestOfflineMode(false, null);
            else Connectivity.RetryNow();
            // A flow that failed (or a code that lapsed) while the line was down is not retried by itself: clear it, so the surface asks for a
            // fresh code the moment the state allows it. A token already handed over is the session's and is left alone.
            Spotify.SignInState st = Spotify.SignIn.State.Peek();
            if (!st.Handed && (st.Code is Spotify.SignInStage.Failed or Spotify.SignInStage.Expired || st.Browser is Spotify.SignInStage.Failed or Spotify.SignInStage.Expired))
                Spotify.SignIn.Reset();
        }

        public void OpenLocalFiles()
        {
            CloseSignIn();
            LibraryActivity.OpenLocalFiles();
        }
        public void CloseDoor() => CloseSignIn();
        public void OpenSignUp() => OpenExternal(SpotifySignUpUrl);
        public void OpenPremium() => OpenExternal(SpotifyPremiumUrl);
        public void OpenExternal(string uri) => Setup.OpenExternal(uri);

        /// <summary>The session's phase (subscribes the calling render to it). The inspector's door stages a signed-out phase over the
        /// <c>--fake</c> session, which is always signed in (<see cref="StagedPhase"/>).</summary>
        static Spotify.SessionPhase Phase()
        {
            Spotify.SessionPhase phase = Spotify.Status.Value;
            return StagedPhase ?? phase;
        }

        /// <summary>The published network state allows no request (subscribes the calling render to it).</summary>
        static bool NotOnline() => SignInRules.NotOnline(Connectivity.State.Value);
    }
}
