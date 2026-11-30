using System.Diagnostics;
using FluentGpu.WindowsApi.Activation;

namespace Wavee;

/// <summary>Process mode, writer dispatch and the saved-session hand-off.</summary>
internal static class HostRuntime
{
    internal const string ServiceArgument = "--host";
    internal const string ProbeArgument = "--probe";
    internal const string StartupArgument = "--host-startup";
    internal const string ResumeArgument = "--resume-handoff";
    internal const string ServiceRequest = "wavee-internal:request-service";
    internal const string ProbeRequest = "wavee-internal:probe";
    internal const int AlreadyRunning = 73;

    internal static readonly SettingKey<string> StartupMode = new("host.startupMode", "");
    internal static readonly SettingKey<bool> CloseToService = new("host.closeToService", false);
    internal static readonly SettingKey<bool> AllowBackgroundStart = new("host.allowBackgroundStart", false);

    static Action<Action>? s_post;
    static Action? s_quit;
    static Func<string?, bool>? s_open;
    static bool s_service;
    static bool s_windowShown;
    static bool s_stopping;
    static ProcessStartInfo? s_successor;

    internal static string Mode => s_service ? "headless" : s_windowShown ? "desktop" : "tray";
    internal static bool WindowShown => !s_service && s_windowShown;
    internal static bool IsService => s_service;
    internal static bool HandoffPending => s_successor is not null;
    internal static bool UiInstalled { get; private set; }

    internal static void AttachDesktop(Action<Action> post, Func<string?, bool> open, Action quit)
    {
        s_post = post;
        s_open = open;
        s_quit = quit;
        s_windowShown = true;
        UiInstalled = true;
    }

    internal static void AttachInspectionWriter(Action<Action>? post) => s_post = post;

    internal static void SetWindowShown(bool shown)
    {
        if (s_windowShown == shown) return;
        s_windowShown = shown;
        HostState.Refresh();
    }

    internal static bool CanOpen(string? uri) => UiInstalled && !s_stopping
        && (string.IsNullOrEmpty(uri) || HostResourceLinks.IsSupported(uri));

    internal static bool Open(string? uri) => CanOpen(uri) && s_open?.Invoke(uri) == true;

    internal static void Quit() => s_quit?.Invoke();

    internal static Task<T> OnWriterAsync<T>(Func<T> action, CancellationToken ct)
        => OnWriterAsync<T>(() => ValueTask.FromResult(action()), ct);

    internal static Task<T> OnWriterAsync<T>(Func<ValueTask<T>> action, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<T>(ct);
        if (Platform.UiThreadId == Environment.CurrentManagedThreadId)
        {
            try { return action().AsTask(); }
            catch (Exception ex) { return Task.FromException<T>(ex); }
        }
        if (s_post is not { } post) return Task.FromException<T>(new InvalidOperationException("The host writer is unavailable."));
        return DispatchAsync(post, action, ct);
    }

    static async Task<T> DispatchAsync<T>(Action<Action> post, Func<ValueTask<T>> action, CancellationToken ct)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        post(() =>
        {
            if (ct.IsCancellationRequested) { done.TrySetCanceled(ct); return; }
            _ = CompleteAsync();
        });
        return await done.Task.WaitAsync(ct).ConfigureAwait(false);

        async Task CompleteAsync()
        {
            try { done.TrySetResult(await action().ConfigureAwait(false)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { done.TrySetCanceled(ct); }
            catch (Exception ex) { done.TrySetException(ex); }
        }
    }

    internal static string StartupSelection()
    {
        string requested = Platform.Settings.Get(StartupMode);
        if (requested is "desktop" or "tray" or "headless") return requested;
        return Platform.Settings.Get(Platform.Keys.TrayStartHidden) ? "tray" : "desktop";
    }

    internal static bool IsStartup(string[] args)
        => args.Contains(StartupArgument, StringComparer.Ordinal)
           || ActivationArgs.FromCurrentProcess("wavee", Shell.ValueOptions).Kind == ActivationKind.StartupTask;

    internal static bool PrepareHeadlessHandoff()
        => !s_stopping && !Platform.Args.Fake && PrepareSuccessor(service: true, null);

    internal static void CancelHandoff()
    {
        s_successor = null;
        s_stopping = false;
    }

    static bool PrepareSuccessor(bool service, string? activation)
    {
        if (Environment.ProcessPath is not { Length: > 0 } image) return false;
        if (s_successor is not null) return true;
        var next = new ProcessStartInfo(image) { UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden };
        if (Platform.ProfileRoot.Length > 0)
        {
            next.ArgumentList.Add("--profile");
            next.ArgumentList.Add(Path.GetFullPath(Platform.ProfileRoot));
            CopyWindowOption(next, "--window-monitor");
            CopyWindowOption(next, "--window-rect");
        }
        if (Platform.Args.Fake) next.ArgumentList.Add("--fake");
        if (service) next.ArgumentList.Add(ServiceArgument);

        var deck = Playback.Snap();
        if (deck.Owner == Playback.Owner.Us && deck.Phase == Playback.Phase.Playing)
            next.ArgumentList.Add(ResumeArgument);
        if (!string.IsNullOrEmpty(activation))
        {
            if (activation.StartsWith("wavee://state/playlist/", StringComparison.Ordinal)
                && HostHandles.TryEntity(activation["wavee://state/playlist/".Length..], out var playlist))
                activation = "wavee://open?route=playlist&arg=" + Uri.EscapeDataString(playlist.Text);
            next.ArgumentList.Add(activation);
        }
        s_successor = next;
        return true;
    }

    static void CopyWindowOption(ProcessStartInfo next, string key)
    {
        var args = Platform.Args.Argv;
        int i = Array.IndexOf(args, key);
        if (i < 0 || i + 1 == args.Length) return;
        next.ArgumentList.Add(key);
        next.ArgumentList.Add(args[i + 1]);
    }

    internal static void StartSuccessor()
    {
        ProcessStartInfo? next = s_successor;
        s_successor = null;
        if (next is null) return;
        try { Process.Start(next)?.Dispose(); }
        catch (Exception ex) { Log.Error("host", "could not start the other host mode", ex); }
    }

    internal static int RunService(string[] args, bool uiInstalled, bool platformReady = false, bool instanceHeld = false)
    {
        string instance = InstanceIdRules.For(Platform.ProfileRoot);
        using (var gate = instanceHeld ? null : new SingleInstanceGate())
        {
            if (gate is not null && !gate.TryAcquire(instance, HostWindow.ClassName, ServiceRequest)) return AlreadyRunning;
            using var lease = instanceHeld ? null : HostProcessLease.TryAcquire(instance);
            if (!instanceHeld && lease is null) return AlreadyRunning;
            s_service = true;
            UiInstalled = uiInstalled;
            using var writer = new HostWindow(instance, Activate, endSession =>
            {
                if (endSession) HostWindow.Stop();
                else StopService();
            });
            s_post = writer.Post;
            s_quit = StopService;
            s_open = OpenFromService;
            Platform.UiThreadId = Environment.CurrentManagedThreadId;
            try
            {
                if (!platformReady) Platform.Boot(args, BootProfile.Service);
                InstallPosters(writer.Post, out var fetch);
                using (fetch)
                {
                    if (!Platform.Args.Fake)
                    {
                        Crash.Host.Install(Platform.LogFolder, Log.BasePath);
                        Crash.Host.BeginGuiRun(Platform.Settings, false);
                    }
                    App.BootServiceCore();
                    Shell.LoadServiceDocuments();
                    Playback.Os.ActivateService(writer.Handle, Playback.Snap());
                    HostApi.Initialize();
                    HostState.Start();
                    try
                    {
                        using var api = HostApi.Start(instance);
                        if (api is null) return 1;
                        Crash.Host.NoteFirstFrame();
                        Log.Info("host", "headless service ready with STA writer and hidden media window");
                        return writer.Run(AfterServicePost);
                    }
                    finally
                    {
                        HostState.Stop();
                        Crash.Host.NoteExiting();
                        if (!s_stopping) Shell.SaveServiceDocuments();
                        Playback.Os.Shutdown();
                        App.ShutdownCore(BootProfile.Service);
                    }
                }
            }
            finally
            {
                Platform.UiThreadId = null;
                s_post = null;
                s_open = null;
                s_quit = null;
            }
        }

        void Activate(string payload)
        {
            switch (payload)
            {
                case ServiceRequest or ProbeRequest:
                    return;
                case "wavee://quit":
                    StopService();
                    return;
                case "wavee://pause":
                    if (Playback.Snap().Owner == Playback.Owner.Us) Playback.Pause("host activation");
                    return;
                case "wavee://resume":
                    if (Playback.Snap().Owner != Playback.Owner.Foreign) Playback.Resume("host activation");
                    return;
                default:
                    OpenFromService(payload);
                    return;
            }
        }

        bool OpenFromService(string? uri)
        {
            if (!UiInstalled || s_stopping || !PrepareSuccessor(service: false, uri)) return false;
            StopService();
            return true;
        }

        void StopService()
        {
            if (s_stopping) return;
            s_stopping = true;
            // Capture the local deck before retiring the Connect player can clear it.
            Shell.SaveServiceDocuments();
            Spotify.Connect.RetireThen(() => s_post?.Invoke(HostWindow.Stop));
        }
    }

    static void InstallPosters(Action<Action> post, out HostFetchPump fetch)
    {
        Playback.ToUi = post;
        Spotify.Post = post;
        Store.Post = post;
        Palette.Post = post;
        Lyrics.Store.ToUi = post;
        Sidebar.Activate(post);
        fetch = new HostFetchPump(post);
        Fetch.WakeForDrain = fetch.Request;
    }

    static void AfterServicePost()
    {
        Entities.Publish();
        Lyrics.Requests.AfterPublish();
    }

    /// <summary>Fetch wakes on a demand edge or at its first retry deadline.</summary>
    sealed class HostFetchPump(Action<Action> post) : IDisposable
    {
        Timer? _timer;
        int _posted;

        internal void Request()
        {
            if (Interlocked.Exchange(ref _posted, 1) == 0) post(Pump);
        }

        void Pump()
        {
            Interlocked.Exchange(ref _posted, 0);
            Entities.Now = Store.ToApp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Fetch.Pump(PumpVia.Wake);
            int next = Fetch.NextWakeAt();
            if (next != int.MaxValue)
            {
                _timer ??= new Timer(static arg => ((HostFetchPump)arg!).Request(), this, Timeout.Infinite, Timeout.Infinite);
                _timer.Change(Math.Clamp((next - (long)Entities.Now) * 1000, 1, int.MaxValue), Timeout.Infinite);
            }
            else _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        public void Dispose()
        {
            Fetch.WakeForDrain = null;
            _timer?.Dispose();
        }
    }
}
