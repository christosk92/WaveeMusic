using System.Text.Json.Nodes;

namespace Wavee;

/// <summary>Operator sign-in uses Spotify's existing flows in either host mode.</summary>
internal static class HostApiAuth
{
    private static string? s_browserUrl;
    private static int s_captureBrowser;
    private static bool s_initialized;

    internal static void Initialize()
    {
        if (s_initialized) return;
        s_initialized = true;
        var open = Spotify.SignIn.OpenBrowser;
        Spotify.SignIn.OpenBrowser = url =>
        {
            if (Interlocked.Exchange(ref s_captureBrowser, 0) == 1) Volatile.Write(ref s_browserUrl, url);
            open(url);
        };
    }

    internal static string AccountState()
    {
        var session = Spotify.Current;
        if (session.LoggedIn) return session.IsOnline ? "signed_in" : "reconnecting";
        var progress = Spotify.SignIn.State.Peek();
        if (progress.Handed || progress.Browser is Spotify.SignInStage.Starting or Spotify.SignInStage.Waiting ||
            progress.Code is Spotify.SignInStage.Starting or Spotify.SignInStage.Waiting)
            return "signing_in";
        return Platform.HasStoredCredential() ? "connecting" : "sign_in_required";
    }

    internal static JsonObject Status()
    {
        var state = Spotify.SignIn.State.Peek();
        var result = new JsonObject
        {
            ["accountState"] = AccountState(),
            ["signedIn"] = Spotify.Current.LoggedIn,
            ["browserStage"] = state.Browser.ToString().ToLowerInvariant(),
            ["deviceCodeStage"] = state.Code.ToString().ToLowerInvariant(),
        };
        if (state.Error != Spotify.SignInError.None) result["error"] = state.Error.ToString().ToLowerInvariant();
        if (state.HasChallenge)
        {
            result["userCode"] = state.UserCode;
            result["verificationUri"] = state.VerificationUri;
            result["verificationUriComplete"] = state.VerificationUriComplete;
            result["expiresAtMs"] = state.CodeExpiresAtMs;
        }
        if (state.Browser == Spotify.SignInStage.Waiting && Volatile.Read(ref s_browserUrl) is { } url)
            result["browserUrl"] = url;
        if (Spotify.Current.LoggedIn) result["deviceName"] = Environment.MachineName + " - Wavee";
        return result;
    }

    internal static JsonObject Login(bool browser)
    {
        if (Spotify.Current.LoggedIn || Spotify.SignIn.State.Peek().Handed) return Status();
        var method = browser ? Spotify.SignInMethod.Browser : Spotify.SignInMethod.DeviceCode;
        var state = Spotify.SignIn.State.Peek();
        var stage = browser ? state.Browser : state.Code;
        if (stage is not (Spotify.SignInStage.Starting or Spotify.SignInStage.Waiting or Spotify.SignInStage.Exchanging))
        {
            if (browser)
            {
                Volatile.Write(ref s_browserUrl, null);
                Volatile.Write(ref s_captureBrowser, 1);
            }
            Spotify.SignIn.Start(method);
        }
        var result = Status();
        result["requested"] = browser ? "browser" : "device_code";
        return result;
    }

    internal static JsonObject Logout()
    {
        Volatile.Write(ref s_browserUrl, null);
        Volatile.Write(ref s_captureBrowser, 0);
        Spotify.SignIn.Reset();
        Spotify.Logout();
        return new JsonObject { ["accepted"] = true };
    }
}

