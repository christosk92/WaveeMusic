using System.ComponentModel;
using System.Runtime.InteropServices;
using FluentGpu.WindowsApi.Packaging;

namespace Wavee;

public static partial class Update
{
    // The running process keeps its original package identity even after an update.
    // Query the current user's registrations for the same name, architecture, resource ID and publisher.
    static unsafe bool IsTargetRegistered(string? targetQuad)
    {
        string? current = PackageIdentity.PackageFullName;
        string? family = PackageIdentity.PackageFamilyName;
        if (current is null || family is null || !Version.TryParse(targetQuad, out var target)) return false;
        string[] identity = current.Split('_');
        if (identity.Length != 5) return false;

        uint count = 0, length = 0;
        const int insufficientBuffer = 122;
        int error = GetPackagesByPackageFamily(family, ref count, null, ref length, null);
        while (error == insufficientBuffer)
        {
            var names = new nint[count];
            var buffer = new char[length];
            fixed (nint* pointers = names)
            fixed (char* chars = buffer)
            {
                error = GetPackagesByPackageFamily(family, ref count, pointers, ref length, chars);
                if (error != 0) continue;
                for (int i = 0; i < count; i++)
                {
                    string[] candidate = new string((char*)pointers[i]).Split('_');
                    if (candidate.Length == 5 && candidate[0] == identity[0] && candidate[2] == identity[2]
                        && candidate[3] == identity[3] && candidate[4] == identity[4]
                        && Version.TryParse(candidate[1], out var version) && version >= target) return true;
                }
            }
        }
        if (error != 0) Log.Warn(LogCategory, "package registration query failed", new Win32Exception(error));
        return false;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagesByPackageFamily(string family, ref uint count, nint* names,
        ref uint length, char* buffer);
}
