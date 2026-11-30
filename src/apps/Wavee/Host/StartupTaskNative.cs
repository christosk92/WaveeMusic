using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Wavee;

/// <summary>WinRT StartupTask for a packaged full-trust app. All interfaces stay in one worker's MTA.</summary>
internal static unsafe partial class StartupTaskNative
{
    const string RuntimeClass = "Windows.ApplicationModel.StartupTask";
    static readonly Guid Statics = new("ee5b60bd-a148-41a7-b26e-e8b88a1e62f8");
    static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");

    internal static int Update(string taskId, bool? enabled, CancellationToken ct)
    {
        Check(RoInitialize(1));
        nint className = 0, taskName = 0, factory = 0, get = 0, task = 0, set = 0;
        try
        {
            Check(WindowsCreateString(RuntimeClass, RuntimeClass.Length, out className));
            Check(WindowsCreateString(taskId, taskId.Length, out taskName));
            Guid statics = Statics;
            Check(RoGetActivationFactory(className, &statics, &factory));
            // IStartupTaskStatics.GetAsync and IAsyncOperation<StartupTask>.GetResults.
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Method(factory, 7))(factory, taskName, &get));
            Wait(get, ct);
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(get, 8))(get, &task));

            int state;
            Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(task, 8))(task, &state));
            if (enabled == true && state == 0)
            {
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(task, 6))(task, &set));
                Wait(set, ct);
                Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(set, 8))(set, &state));
            }
            else if (enabled == false && state == 2)
            {
                Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(task, 7))(task));
                Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(task, 8))(task, &state));
            }
            return state;
        }
        finally
        {
            Release(set);
            Release(task);
            Release(get);
            Release(factory);
            if (taskName != 0) WindowsDeleteString(taskName);
            if (className != 0) WindowsDeleteString(className);
            RoUninitialize();
        }
    }

    static void Wait(nint operation, CancellationToken ct)
    {
        nint info = 0;
        Guid iid = AsyncInfo;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(operation, 0))(operation, &iid, &info));
        long start = Stopwatch.GetTimestamp();
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int status;
                Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(info, 7))(info, &status));
                if (status == 1) return;
                if (status == 2) throw new COMException("The Windows startup operation was canceled.");
                if (status == 3)
                {
                    int error;
                    Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(info, 8))(info, &error));
                    throw new COMException("The Windows startup operation failed.", error);
                }
                if (Stopwatch.GetElapsedTime(start) >= TimeSpan.FromSeconds(10))
                    throw new TimeoutException("The Windows startup operation did not finish.");
                ct.WaitHandle.WaitOne(25);
            }
        }
        catch
        {
            _ = ((delegate* unmanaged[Stdcall]<nint, int>)Method(info, 9))(info);
            throw;
        }
        finally { Release(info); }
    }

    static nint Method(nint self, int index) => (*(nint**)self)[index];
    static void Check(int hr) { if (hr < 0) throw new COMException("Windows startup task API failed.", hr); }
    static void Release(nint self)
    {
        if (self != 0) _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Method(self, 2))(self);
    }

    [LibraryImport("combase.dll")] private static partial int RoInitialize(uint type);
    [LibraryImport("combase.dll")] private static partial void RoUninitialize();
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint className, Guid* iid, nint* factory);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string value, int length, out nint hstring);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint hstring);
}
