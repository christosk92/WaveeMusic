// ── Entities/FakeCatalog.cs — is the `--fake` catalog in this build? (App.Main asks before anything boots) ──────────────────────────────
//
// The fake catalog (assets/spotify: the redacted fixtures; assets/covers and assets/canvas: its art) is read by `--fake` and the inspector
// (`--inspect`) only, so a Release build and every package leave it out (Wavee.csproj `WaveeFakeCatalog`). Asked for it anyway, such a
// build says so and exits with ExitCode, instead of booting a demo whose every page would read files that are not there.

using System.Runtime.InteropServices;

namespace Wavee;

public static partial class FakeCatalog
{
    /// <summary>The exit code of a refused launch (EX_CONFIG).</summary>
    public const int ExitCode = 78;

    /// <summary>The message a refused launch prints (and shows, for a launch with a window).</summary>
    public const string Message = "This Wavee build does not carry the --fake catalog: a Release build and the installed app leave it out. "
        + "Run a Debug build, or build Release with /p:WaveeFakeCatalog=true (docs/guide/frame-bench.md).";

    /// <summary>Whether the fixtures are beside the exe.</summary>
    public static bool Present => Directory.Exists(Path.Combine(AppContext.BaseDirectory, "assets", "spotify"));

    /// <summary>True (with <paramref name="code"/>) when <paramref name="args"/> ask for the fake catalog (<c>--fake</c>, <c>--inspect</c>) and
    /// this build has none: the message went to stderr, and to a message box unless the launch is headless.</summary>
    public static bool TryRefuse(string[] args, out int code)
    {
        code = 0;
        bool inspect = Array.IndexOf(args, "--inspect") >= 0;
        if (!inspect && Array.IndexOf(args, "--fake") < 0) return false;
        if (Present) return false;
        code = ExitCode;
        try { Console.Error.WriteLine(Message); } catch (IOException) { }
        bool headless = inspect || (Array.IndexOf(args, "--probe") >= 0 || Array.IndexOf(args, "--host") >= 0) || Array.IndexOf(args, "--perf-bench") >= 0
                        || Array.IndexOf(args, "--frame-bench") >= 0 || Array.Exists(args, a => a.StartsWith("--frame-bench=", StringComparison.Ordinal));
        if (!headless && OperatingSystem.IsWindows())
            try { _ = MessageBoxW(0, Message, "Wavee", 0x10 /* MB_ICONERROR */); } catch (Exception) { }
        return true;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint hWnd, string lpText, string lpCaption, uint uType);
}
