using System.Text.Json.Nodes;

namespace Wavee;

/// <summary>Operator sign-in uses Spotify's existing flows in either host mode.</summary>
internal static class HostApiAuth
{
    private static Spotify.SignInMethod? s_startPosted;

    internal static string AccountState()
    {
        var session = Spotify.Current;
        if (session.IsOnline) return "signed_in";
        if (session.LoggedIn && session.Phase != Spotify.SessionPhase.Failed) return "reconnecting";
        var progress = Spotify.SignIn.State.Peek();
        if (s_startPosted is not null || Active(progress.Browser) || Active(progress.Code)
            || (progress.Handed && session.Phase != Spotify.SessionPhase.Failed))
            return "signing_in";
        return CredentialConnecting(in session) ? "connecting" : "sign_in_required";
    }

    private static bool Active(Spotify.SignInStage stage) => stage is Spotify.SignInStage.Starting
        or Spotify.SignInStage.Waiting or Spotify.SignInStage.Exchanging;

    private static bool CredentialConnecting(in Spotify.Session session) => session.HasCredential
        && session.Phase is not (Spotify.SessionPhase.Offline or Spotify.SessionPhase.Failed);

    internal static JsonObject Status()
    {
        var state = Spotify.SignIn.State.Peek();
        var session = Spotify.Current;
        var result = new JsonObject
        {
            ["accountState"] = AccountState(),
            ["signedIn"] = session.LoggedIn && session.Phase != Spotify.SessionPhase.Failed,
            ["online"] = session.IsOnline,
            ["authorizationReceived"] = state.Handed,
            ["browserStage"] = state.Browser.ToString().ToLowerInvariant(),
            ["deviceCodeStage"] = state.Code.ToString().ToLowerInvariant(),
        };
        bool terminalSession = session.Phase == Spotify.SessionPhase.Failed && s_startPosted is null
            && !Active(state.Browser) && !Active(state.Code)
            && (state.Handed || session.Fault != Spotify.SessionFault.NoCredential);
        if (terminalSession)
        {
            result["code"] = "SIGN_IN_FAILED";
            result["message"] = "Wavee could not establish a Spotify session. Start a new sign-in to retry.";
        }
        if (state.Error != Spotify.SignInError.None) result["error"] = state.Error.ToString().ToLowerInvariant();
        if (!session.IsOnline && state.HasChallenge)
        {
            result["userCode"] = state.UserCode;
            result["verificationUri"] = state.VerificationUri;
            result["verificationUriComplete"] = state.VerificationUriComplete;
            result["expiresAtMs"] = state.CodeExpiresAtMs;
        }
        if (!session.IsOnline && state.Browser == Spotify.SignInStage.Waiting && Spotify.SignIn.ReadOperatorBrowser() is { } browser)
        {
            result["browserUrl"] = browser.Url;
            result["browserOpened"] = browser.Opened;
        }
        if (session.IsOnline && !Platform.Args.Fake) result["deviceName"] = Playback.DeviceName;
        return result;
    }

    internal static JsonObject Login(bool browser)
    {
        var session = Spotify.Current;
        if (session.IsOnline || CredentialConnecting(in session)
            || (session.LoggedIn && session.Phase != Spotify.SessionPhase.Failed)) return Status();
        var method = browser ? Spotify.SignInMethod.Browser : Spotify.SignInMethod.DeviceCode;
        var state = Spotify.SignIn.State.Peek();
        if (state.Handed && session.Phase != Spotify.SessionPhase.Failed) return Status();
        var stage = browser ? state.Browser : state.Code;
        if (s_startPosted is null && !Active(stage))
        {
            if (state.Handed) Spotify.SignIn.Reset();
            s_startPosted = method;
            Spotify.SignIn.StartOperator(method);
            Spotify.Post(static () => s_startPosted = null);
        }
        var result = Status();
        if (s_startPosted is not null)
        {
            result.Remove("code");
            result.Remove("message");
            result[browser ? "browserStage" : "deviceCodeStage"] = "starting";
        }
        result["requested"] = browser ? "browser" : "device_code";
        return result;
    }

    internal static JsonObject Logout()
    {
        Spotify.SignIn.Reset();
        Spotify.Logout();
        return new JsonObject { ["accepted"] = true };
    }
}
