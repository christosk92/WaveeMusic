// ── Platform/Features.cs — features that ship switched off, turned on from the environment ─────────────────────────────────────
//
// `WAVEE_FEATURES` names the features to turn on: a list split on commas, semicolons or spaces, case-insensitive
// (`WAVEE_FEATURES=timecode`). It is read once, when the type is first touched. A feature that is off has no settings and does not
// run, whatever its saved settings say; turning it on again finds them as they were. The inspector inherits the variable from the
// shell that starts it.

namespace Wavee;

public static class Features
{
    /// <summary>The environment variable that turns features on.</summary>
    public const string EnvVar = "WAVEE_FEATURES";

    /// <summary>#154: timecode for lighting and video software: the LTC output and CLX on the network (Settings › Sound › Timecode).
    /// Off for 0.4 while it needs work.</summary>
    public static readonly bool Timecode = Has("timecode");

    static bool Has(string name)
    {
        string? list = Environment.GetEnvironmentVariable(EnvVar);
        if (string.IsNullOrWhiteSpace(list)) return false;
        foreach (var part in list.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (string.Equals(part, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
