using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Wavee.Sdk.Host;

/// <summary>Windows named-pipe rendezvous and process-image checks for the Wavee Host API.</summary>
[SupportedOSPlatform("windows")]
public static partial class HostPipeEndpoint
{
    private const uint Duplex = 3, Overlapped = 0x40000000, FirstInstance = 0x00080000, RejectRemote = 0x8;
    private const int BufferBytes = 64 * 1024;
    public const int MaxInstances = 17;

    public static string ForInstance(string instanceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        if (instanceId.Length > 80 || instanceId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
            throw new ArgumentException("Invalid Wavee instance ID.", nameof(instanceId));

        return $"Wavee-{UserSid()}-{instanceId}-api-v{HostWire.Version}";
    }

    private static string UserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("The Windows user SID is unavailable.");
    }

    /// <summary>Uses a protected user-only DACL and denies remote SMB clients at pipe creation.</summary>
    public static NamedPipeServerStream CreateServer(string name, bool first)
    {
        string sid = UserSid();
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor($"O:{sid}D:P(A;;GA;;;{sid})", 1, out nint descriptor, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        try
        {
            var security = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                Descriptor = descriptor,
            };
            var handle = CreateNamedPipe(@"\\.\pipe\" + name,
                Duplex | Overlapped | (first ? FirstInstance : 0), RejectRemote,
                MaxInstances, BufferBytes, BufferBytes, 0, ref security);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            try { return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle); }
            catch { handle.Dispose(); throw; }
        }
        finally
        {
            _ = LocalFree(descriptor);
        }
    }

    public static string? ServerImage(NamedPipeClientStream pipe) =>
        GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid) ? Image(pid) : null;

    public static string? ClientImage(NamedPipeServerStream pipe) =>
        GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) ? Image(pid) : null;

    public static bool SameImage(string? found, string? expected) =>
        found is not null && expected is not null &&
        string.Equals(NormalizeImage(found), NormalizeImage(expected), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeImage(string path)
    {
        string full = Path.GetFullPath(path);
        try { return File.ResolveLinkTarget(full, returnFinalTarget: true)?.FullName ?? full; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return full; }
    }

    /// <summary>Diagnoses a different product install without authorizing its pipe.</summary>
    internal static unsafe string? OtherInstall(NamedPipeClientStream pipe, string? image)
    {
        if (image is null || !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid)) return null;
        if (Path.GetFileName(image).Equals("Wavee.exe", StringComparison.OrdinalIgnoreCase))
        {
            using var process = OpenProcess(0x1000, false, pid);
            if (process.IsInvalid) return null;
            Span<char> family = stackalloc char[256];
            uint length = (uint)family.Length;
            fixed (char* pointer = family)
            {
                if (GetPackageFamilyName(process, ref length, pointer) == 0 &&
                    ((ReadOnlySpan<char>)family).StartsWith("cproducts.Wavee_", StringComparison.OrdinalIgnoreCase))
                    return "desktop";
            }
        }
        if (Path.GetFileName(image).Equals("wavee-host.exe", StringComparison.OrdinalIgnoreCase) &&
            Path.GetDirectoryName(image) is { } directory && File.Exists(Path.Combine(directory, "wavee.exe")))
            return "cli";
        return null;
    }

    public static bool IsInstallCli(string? client, string? host)
    {
        if (client is null || host is null) return false;
        var hostDir = new DirectoryInfo(Path.GetDirectoryName(host)!);
        if (Path.GetFileName(host).Equals("wavee-host.exe", StringComparison.OrdinalIgnoreCase) &&
            SameImage(client, Path.Combine(hostDir.FullName, "wavee.exe"))) return true;
        if (SameImage(client, Path.Combine(hostDir.FullName, "Cli", "wavee.exe"))) return true;

        return hostDir.Parent is { Name: "Wavee" or "Wavee.Host", Parent: { } build } &&
            SameImage(client, Path.Combine(build.FullName, "Wavee.Cli", hostDir.Name, "wavee.exe"));
    }

    /// <summary>Host executable shipped beside this CLI, in the containing package, or in the same dev build output.</summary>
    public static string? FindInstallHost(string? cli)
    {
        if (cli is null) return null;
        // WinGet invokes the portable executable through its links directory.
        var cliDir = new FileInfo(NormalizeImage(cli)).Directory;
        if (cliDir is null) return null;
        string portable = Path.Combine(cliDir.FullName, "wavee-host.exe");
        if (File.Exists(portable)) return portable;
        if (cliDir.Name.Equals("Cli", StringComparison.OrdinalIgnoreCase) && cliDir.Parent is { } package)
        {
            string desktop = Path.Combine(package.FullName, "Wavee.exe");
            if (File.Exists(desktop)) return desktop;
        }
        if (cliDir.Parent is { Name: "Wavee.Cli", Parent: { } build })
        {
            string desktop = Path.Combine(build.FullName, "Wavee", cliDir.Name, "Wavee.exe");
            if (File.Exists(desktop)) return desktop;
            string host = Path.Combine(build.FullName, "Wavee.Host", cliDir.Name, "wavee-host.exe");
            if (File.Exists(host)) return host;
        }
        return null;
    }

    private static unsafe string? Image(uint pid)
    {
        const uint QueryLimitedInformation = 0x1000;
        using var process = OpenProcess(QueryLimitedInformation, false, pid);
        if (process.IsInvalid) return null;
        Span<char> buffer = stackalloc char[512];
        uint size = (uint)buffer.Length;
        fixed (char* pointer = buffer)
            if (QueryFullProcessImageName(process, 0, pointer, ref size))
                return new string(buffer[..checked((int)size)]);

        var longer = new char[32_768];
        size = (uint)longer.Length;
        fixed (char* pointer = longer)
            return QueryFullProcessImageName(process, 0, pointer, ref size)
                ? new string(longer.AsSpan(0, checked((int)size))) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint Descriptor;
        public int InheritHandle;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW",
        StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out nint descriptor, nint size);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, int maxInstances,
        int outputSize, int inputSize, uint timeout, ref SecurityAttributes security);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint pid);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetPackageFamilyName(SafeProcessHandle process, ref uint length, char* family);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* path, ref uint size);
}
