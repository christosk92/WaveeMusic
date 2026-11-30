using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Wavee.Cli;

internal static unsafe partial class HostLaunch
{
    const uint CreateNoWindow = 0x08000000;
    const uint UseShowWindow = 1;

    internal static void Start(string image, IEnumerable<string> args, bool background)
    {
        var command = new StringBuilder();
        AppendArgument(command, image);
        foreach (string arg in args)
        {
            command.Append(' ');
            AppendArgument(command, arg);
        }
        command.Append('\0');
        var characters = new char[command.Length];
        command.CopyTo(0, characters, 0, characters.Length);
        var startup = new StartupInfo
        {
            Size = (uint)sizeof(StartupInfo),
            Flags = background ? UseShowWindow : 0,
        };

        // Explicitly forbid inherited handles. A capture pipe owned by an agent must reach EOF when
        // wavee.exe exits, even though the host remains running.
        fixed (char* argv = characters)
        {
            if (CreateProcessW(image, argv, 0, 0, 0, background ? CreateNoWindow : 0, 0, 0, in startup, out var child) == 0)
                throw new Win32Exception();
            CloseHandle(child.Thread);
            CloseHandle(child.Process);
        }
    }

    static void AppendArgument(StringBuilder result, string arg)
    {
        result.Append('"');
        int backslashes = 0;
        foreach (char ch in arg)
        {
            if (ch == '\\') { backslashes++; continue; }
            result.Append('\\', ch == '"' ? backslashes * 2 + 1 : backslashes);
            result.Append(ch);
            backslashes = 0;
        }
        result.Append('\\', backslashes * 2);
        result.Append('"');
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfo
    {
        internal uint Size;
        internal nint Reserved, Desktop, Title;
        internal uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
        internal ushort ShowWindow, ReservedByteCount;
        internal nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInformation
    {
        internal nint Process, Thread;
        internal uint ProcessId, ThreadId;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int CreateProcessW(string image, char* command, nint processSecurity,
        nint threadSecurity, int inheritHandles, uint flags, nint environment, nint directory,
        in StartupInfo startup, out ProcessInformation child);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
