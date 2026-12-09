// ── Screens/Diagnostics.Inspect.Stale.cs ───────────────────────────────────────────────────────────────────────────
// The stale-age door (offline-app-behaviour-implementation.md 6.3, 10.4; run V8):
//   `state kind=stale age=3d|12h|90m|0|off` (the inspector)
//
// Role: SHELL (UI thread; stages Detail.StageStale, which the page status line reads)
//
// THE PATH. The inspector's pages answer from the in-process fake at once, so nothing on them is old. `age=` stages how long
// ago the open page's header last answered (Detail.StagedStaleAge): the status line then writes its stamp ("Updated 3 days
// ago") as though the page had come from disk that old and the service could not be asked. `age=off` (or `0`) puts the real
// age back; the next `mount` (or `reset`) does too (RestoreStale, called beside RestoreNet).

using System.Globalization;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>`state kind=stale age=&lt;n&gt;d|h|m|s|off`.</summary>
        string StaleState(int id, string name, Inspect.Args a)
        {
            if (a.Has("age"))
            {
                string v = a.Str("age").Trim().ToLowerInvariant();
                if (v is "off" or "none" or "-1") Detail.StageStale(-1);
                else if (TryAge(v, out int seconds)) Detail.StageStale(seconds);
                else return Inspect.Reply.Fail(id, name, "state kind=stale wants age=<n>d|<n>h|<n>m|<n>s|off, not '" + v + "'");
            }
            if (!a.Has("trace") && a.Bool("settle", true)) RunFrames(30);
            return Settled(id, name, a, w =>
            {
                w.WriteString("kind", "stale");
                w.WriteNumber("ageSeconds", Detail.StagedStaleAge.Peek());
                w.WriteNumber("agedRowsWaiting", Fetch.AgedWaiting);
                w.WriteNumber("agedRows", Fetch.AgedRows);
                w.WriteNumber("revalidated", Fetch.Revalidated);
            });
        }

        /// <summary>"3d", "12h", "90m", "45s" or a bare number of seconds.</summary>
        static bool TryAge(string v, out int seconds)
        {
            seconds = 0;
            if (v.Length == 0) return false;
            int unit = v[^1] switch { 'd' => Fetch.DaySeconds, 'h' => Fetch.HourSeconds, 'm' => 60, 's' => 1, _ => 0 };
            string digits = unit == 0 ? v : v[..^1];
            if (unit == 0) unit = 1;
            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n > int.MaxValue / unit) return false;
            seconds = n * unit;
            return true;
        }

        /// <summary>The next mount puts the real age back (a `state kind=stale` staged one).</summary>
        internal static void RestoreStale()
        {
            if (Detail.StagedStaleAge.Peek() >= 0) Detail.StageStale(-1);
        }
    }
}
