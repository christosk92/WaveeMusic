using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using FluentGpu.WindowsApi.Activation;
using FluentGpu.WindowsApi.Packaging;

namespace Wavee;

internal static class HostStartup
{
    const string TaskId = "WaveeStartup";
    const string RunName = "Wavee";

    internal static async ValueTask<JsonObject> AutostartAsync(bool? enabled, CancellationToken ct)
    {
        string mode = HostRuntime.UiInstalled ? HostRuntime.StartupSelection() : "headless";
        if (Platform.Args.Fake)
        {
            if (enabled is { } fake) Platform.Settings.Set(Platform.Keys.StartOnLogin, fake);
            return Result(Platform.Settings.Get(Platform.Keys.StartOnLogin), mode, "simulation");
        }
        if (!InstanceIdRules.OwnsOsIntegration(Platform.ProfileRoot))
            return HostApiError.Create("STARTUP_UNAVAILABLE", "Start at sign-in is available for the default profile.");

        if (!PackageIdentity.IsPackaged)
        {
            try
            {
                if (enabled is { } requested)
                {
                    SetRunEntry(requested);
                    Platform.Settings.Set(Platform.Keys.StartOnLogin, requested);
                }
                return Result(Platform.Settings.Get(Platform.Keys.StartOnLogin), mode, "run");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
            {
                Log.Warn("host", "start-at-sign-in registration failed", ex);
                return HostApiError.Create("STARTUP_UNAVAILABLE", "Windows could not change the sign-in registration.");
            }
        }

        try
        {
            // A packaged full-trust desktop app can request this without an OS consent dialog. Keep WinRT work
            // off the writer and return only the effective system state to the settings facade.
            int state = await Task.Run(() => StartupTaskNative.Update(TaskId, enabled, ct), ct).ConfigureAwait(false);
            bool active = state is 2 or 4;
            await HostRuntime.OnWriterAsync(() =>
            {
                Platform.Settings.Set(Platform.Keys.StartOnLogin, active);
                return true;
            }, ct).ConfigureAwait(false);
            if (enabled is { } desired && desired != active)
                return HostApiError.Create("STARTUP_MANAGED_BY_WINDOWS",
                    "Change the Wavee startup task in Windows Settings.", "open_windows_startup_settings");
            return Result(active, mode, "startup_task");
        }
        catch (Exception ex) when (ex is COMException or TimeoutException or Win32Exception)
        {
            Log.Warn("host", "start-at-sign-in task unavailable", ex);
            return HostApiError.Create("STARTUP_UNAVAILABLE", "Windows could not read or update the sign-in task.");
        }
    }

    internal static void SyncRunEntry()
    {
        if (PackageIdentity.IsPackaged || Platform.Args.Fake || !InstanceIdRules.OwnsOsIntegration(Platform.ProfileRoot)) return;
        try { SetRunEntry(Platform.Settings.Get(Platform.Keys.StartOnLogin)); }
        catch (Exception ex) { Log.Warn("host", "start-at-sign-in registration failed", ex); }
    }

    static void SetRunEntry(bool enabled)
    {
        if (!enabled) { ProtocolRegistrar.UnregisterStartup(RunName); return; }
        string image = Environment.ProcessPath ?? throw new IOException("The host executable path is unavailable.");
        ProtocolRegistrar.RegisterStartup(RunName, image, HostRuntime.StartupArgument);
    }

    static JsonObject Result(bool enabled, string mode, string mechanism) => new()
    {
        ["enabled"] = enabled, ["mode"] = mode, ["mechanism"] = mechanism,
    };
}
