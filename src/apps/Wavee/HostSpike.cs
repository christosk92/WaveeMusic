using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FluentGpu.Pal;
using FluentGpu.WindowsApi.Activation;

namespace Wavee;

public static unsafe partial class HostSpike
{
    const string WindowClass = "FluentGpuWindow";
    const uint Work = 0x8001;
    static readonly ConcurrentQueue<Action> Pending = new();
    static nint s_hwnd;
    static string s_code = "";

    public static int Run(string[] args)
    {
        var profile = Diagnostics.Probe.ProfileArg(args);
        if (string.IsNullOrEmpty(profile)) throw new ArgumentException("A scratch --profile is required.");
        using var gate = new SingleInstanceGate();
        var instance = InstanceIdRules.For(profile);
        if (!gate.TryAcquire(instance, WindowClass, "spike:second")) return 73;
        Platform.ProfileRoot = profile;
        Platform.UiThreadId = Environment.CurrentManagedThreadId;
        nint module = GetModuleHandleW(null);
        fixed (char* name = WindowClass)
        {
            var wc = new WindowClassData { Name = name, Instance = module, Procedure = &WndProc };
            if (RegisterClassW(&wc) == 0) throw new Win32Exception();
        }
        s_hwnd = CreateWindowExW(0x80, WindowClass, "Wavee service window", 0, -32000, -32000, 1, 1, 0, 0, module, 0);
        if (s_hwnd == 0) throw new Win32Exception();
        if (SetPropW(s_hwnd, InstanceIdentity.WindowPropertyName, (nint)(nuint)InstanceIdentity.TagOf(instance)) == 0)
            throw new Win32Exception();
        try
        {
            Platform.Boot(Environment.GetCommandLineArgs(), BootProfile.Service);
            Playback.ToUi = Post;
            Spotify.Post = Post;
            Store.Post = Post;
            Palette.Post = Post;
            Lyrics.Store.ToUi = Post;
            Sidebar.Activate(Post);
            Fetch.WakeForDrain = static () => Post(FetchWork);
            App.BootCore(BootProfile.Service);
            Playback.Audio.LocalPath = LocalLibrary.PathOf;
            Playback.Os.Activate(s_hwnd, Playback.Snap());
            Console.WriteLine($"boot writer={Environment.CurrentManagedThreadId} apartment={Thread.CurrentThread.GetApartmentState()} visible={IsWindowVisible(s_hwnd)} smtc={Playback.Os.SpikeSmtcAttached}");
            using var timer = new Timer(static _ => Post(FetchWork), null, 1000, 1000);
            new Thread(ReadConsole) { IsBackground = true }.Start();
            var message = default(Message);
            int result;
            while ((result = GetMessageW(ref message, 0, 0, 0)) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
            return result < 0 ? 1 : 0;
        }
        finally
        {
            Spotify.Library.Shutdown();
            Playback.Os.Shutdown();
            Playback.Audio.Shutdown();
            Modules.Shutdown();
            Store.Shutdown();
            Platform.Shutdown();
            DestroyWindow(s_hwnd);
        }
    }

    static void FetchWork()
    {
        Entities.Now = Store.ToApp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Fetch.Drain();
        var state = Spotify.SignIn.State.Peek();
        if (state.UserCode is { Length: > 0 } code && code != s_code)
        {
            s_code = code;
            Console.WriteLine($"authorize {state.VerificationUri} code={code}");
        }
    }

    static void ReadConsole()
    {
        while (Console.ReadLine() is { } line)
            Post(() => Command(line));
    }

    static void Command(string line)
    {
        if (line == "quit") PostQuitMessage(0);
        else if (line == "login") Spotify.SignIn.Start(Spotify.SignInMethod.DeviceCode);
        else if (line.StartsWith("play ", StringComparison.Ordinal)) PlayFile(line[5..]);
        else if (line == "status")
        {
            var state = Playback.Snap();
            Console.WriteLine($"phase={state.Phase} fault={state.Error} position={state.Position(Playback.FrameNowMs())} online={Spotify.Current.IsOnline} smtc={Playback.Os.SpikeSmtcAttached}");
        }
        else if (line == "pause") Playback.Pause("spike");
        else if (line == "resume") Playback.Resume("spike");
    }

    internal static void PlayFile(string path)
    {
        var track = Playlist.ImportLocalFile(Path.GetFullPath(path));
        var row = new EntityRef(EntityKind.Track, track.Slot);
        Span<EntityRef> rows = [row];
        Span<QueueEdge> edges = stackalloc QueueEdge[1];
        int count = Diagnostics.Headless.BuildContextQueue(rows, 0, rows, edges);
        Queue.Replace(rows[..count], edges[..count]);
        Playback.PlayNow(row, Playlist.LocalFiles.Id, Queue.CursorOf(0), Playback.PlayableKind.Audio, 0);
    }

    static void Post(Action action)
    {
        Pending.Enqueue(action);
        PostMessageW(s_hwnd, Work, 0, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint WndProc(nint hwnd, uint msg, nuint wp, nint lp)
    {
        if (msg == Work)
        {
            try
            {
                if (Pending.TryDequeue(out var action)) action();
                Entities.Publish();
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            return 0;
        }
        if (msg == 0x4a && lp != 0 && *(nuint*)lp == SingleInstanceGate.ActivationCopyDataCookie)
        {
            Console.WriteLine("activation forwarded on writer");
            return 1;
        }
        return DefWindowProcW(hwnd, msg, wp, lp);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowClassData
    {
        public uint Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* Menu, Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public nint Hwnd;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);
    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassW(WindowClassData* wc);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int SetPropW(nint hwnd, string key, nint data);
    [LibraryImport("user32.dll")] private static partial int IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int GetMessageW(ref Message msg, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll")] private static partial int TranslateMessage(ref Message msg);
    [LibraryImport("user32.dll")] private static partial nint DispatchMessageW(ref Message msg);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint msg, nuint wp, nint lp);
    [LibraryImport("user32.dll")] private static partial int PostMessageW(nint hwnd, uint msg, nuint wp, nint lp);
    [LibraryImport("user32.dll")] private static partial void PostQuitMessage(int code);
    [LibraryImport("user32.dll")] private static partial int DestroyWindow(nint hwnd);
}
