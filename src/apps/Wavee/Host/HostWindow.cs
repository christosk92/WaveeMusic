using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FluentGpu.Pal;
using FluentGpu.WindowsApi.Activation;

namespace Wavee;

/// <summary>The service writer's top-level window and Win32 message pump. It never creates a render surface.</summary>
internal sealed unsafe partial class HostWindow : IDisposable
{
    internal const string ClassName = "FluentGpuWindow";
    const uint CopyData = 0x004a;
    const uint Close = 0x0010;
    const uint QueryEndSession = 0x0011;
    const uint EndSession = 0x0016;
    const uint Quit = 0x0012;
    const uint AllInput = 0x04ff;
    const uint InputAvailable = 4;
    const uint WaitFailed = uint.MaxValue;
    const int CopyLimit = 32768;
    static HostWindow? s_active;

    readonly ConcurrentQueue<Action> _posts = new();
    readonly AutoResetEvent _work = new(false);
    readonly object _lifetime = new();
    readonly nint _module;
    readonly Action<string> _activation;
    readonly Action<bool> _close;
    bool _disposed;
    bool _registered;

    internal nint Handle { get; private set; }

    internal HostWindow(string instanceId, Action<string> activation, Action<bool> close)
    {
        _activation = activation;
        _close = close;
        _module = GetModuleHandleW(null);
        if (_module == 0) throw new Win32Exception();
        if (s_active is not null) throw new InvalidOperationException("The service writer already owns a window.");
        s_active = this;
        try
        {
            fixed (char* name = ClassName)
            {
                var data = new WindowClass { ClassName = name, Instance = _module, Procedure = &WindowProc };
                if (RegisterClassW(&data) == 0) throw new Win32Exception();
                _registered = true;
            }
            Handle = CreateWindowExW(0x80, ClassName, "Wavee service", 0, -32000, -32000, 1, 1, 0, 0, _module, 0);
            if (Handle == 0) throw new Win32Exception();
            nint tag = (nint)(nuint)InstanceIdentity.TagOf(instanceId);
            if (SetPropW(Handle, InstanceIdentity.WindowPropertyName, tag) == 0) throw new Win32Exception();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Post(Action action)
    {
        lock (_lifetime)
        {
            if (_disposed) return;
            _posts.Enqueue(action);
            _work.Set();
        }
    }

    internal int Run(Action afterPost)
    {
        nint wake = _work.SafeWaitHandle.DangerousGetHandle();
        while (true)
        {
            // A busy worker or a burst of window traffic must leave time for the other queue.
            for (int n = 0; n < 64 && PeekMessageW(out var message, 0, 0, 0, 1) != 0; n++)
            {
                if (message.Id == Quit) return (int)message.WParam;
                TranslateMessage(in message);
                DispatchMessageW(in message);
            }
            for (int n = 0; n < 64 && _posts.TryDequeue(out Action? action); n++)
            {
                action();
                afterPost();
            }
            if (_posts.IsEmpty && MsgWaitForMultipleObjectsEx(1, &wake, uint.MaxValue, AllInput, InputAvailable) == WaitFailed)
                throw new Win32Exception();
        }
    }

    internal static void Stop() => PostQuitMessage(0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (s_active is { } window)
        {
            try
            {
                switch (message)
                {
                    case CopyData when lParam != 0:
                        var copy = *(CopyMessage*)lParam;
                        if (copy.Cookie != SingleInstanceGate.ActivationCopyDataCookie || copy.Bytes > CopyLimit
                            || (copy.Bytes & 1) != 0 || (copy.Bytes != 0 && copy.Text == null)) return 0;
                        string payload = copy.Bytes == 0 ? "" : new string(copy.Text, 0, (int)copy.Bytes / 2).TrimEnd('\0');
                        window.Post(() => window._activation(payload));
                        return 1;
                    case QueryEndSession:
                        return 1;
                    case EndSession when wParam != 0:
                        window._close(true);
                        return 0;
                    case Close:
                        window.Post(() => window._close(false));
                        return 0;
                }
            }
            catch (Exception error)
            {
                Log.Warn("host", "service window message failed", error);
                return 0;
            }
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed) return;
            _disposed = true;
            _work.Dispose();
        }
        if (Handle != 0)
        {
            RemovePropW(Handle, InstanceIdentity.WindowPropertyName);
            DestroyWindow(Handle);
            Handle = 0;
        }
        if (_registered) UnregisterClassW(ClassName, _module);
        s_active = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowClass
    {
        public uint Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CopyMessage
    {
        public nuint Cookie;
        public uint Bytes;
        public char* Text;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public nint Handle;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassW(WindowClass* data);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(uint styleEx, string cls, string title, uint style, int x, int y, int w, int h,
        nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int SetPropW(nint hwnd, string key, nint value);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint RemovePropW(nint hwnd, string key);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int UnregisterClassW(string cls, nint instance);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint ms, uint mask, uint flags);

    [LibraryImport("user32.dll")] private static partial int DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial void PostQuitMessage(int exitCode);
    [LibraryImport("user32.dll")] private static partial int PeekMessageW(out Message msg, nint hwnd, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] private static partial int TranslateMessage(in Message msg);
    [LibraryImport("user32.dll")] private static partial nint DispatchMessageW(in Message msg);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
}
