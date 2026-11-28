// ── Screens/Diagnostics.Inspect.Usage.cs ────────────────────────────────────────────────────────────────────────────────
// `usage [sim=<dates>] [fresh=true]`: the anonymous daily usage count, proven without the network
//
// Role: SHELL (UI thread; reads Usage and the settings store; writes it only for accept= / record=)
//
// `accept=true` and `record=true` write the in-memory `--fake` store as the wizard's Accept and a 204 would (never the network), so Settings can be drawn
// in each state.
//
// THE PATH. The inspector refuses every request (`Wire.GoOffline`) and `--inspect` is one of the count's own blocks, so the sender never runs
// here. What can be proven is everything up to the socket: why this process would not send (`blocked`), the acceptance the wizard stored, the
// four state values, today's decision and the exact body (`Usage.Decide` / `Usage.Body`, the code the sender runs), the scheduler's facts. `sim=`
// walks a list of UTC dates through the same pure functions, each from the state the previous due day leaves (as if the service answered 204),
// so the week / month / first-ever flags can be read for any calendar: a Sunday-to-Monday week edge, a month edge mid-week, a repeat day.

using System.Globalization;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>`usage [sim=yyyy-MM-dd,...] [fresh=true]`.</summary>
        string UsageVerb(int id, string name, Inspect.Args a)
        {
            var s = Platform.Settings;
            var (version, channel, arch) = Usage.Facts();
            DateTime now = DateTime.UtcNow;
            // `accept=true` stamps the acceptance as the wizard's Accept does; `record=true` stores today's count as a 204 would (the in-memory `--fake` store,
            // never the network), so Settings › Privacy can be drawn after a count.
            if (a.Bool("accept", false) && !Usage.IsAccepted(s))
            {
                s.Set(Platform.Keys.UsageAcceptedVersion, Usage.PolicyVersion);
                s.Set(Platform.Keys.UsageAcceptedOn, Usage.DayKey(DateOnly.FromDateTime(now)));
            }
            if (a.Bool("record", false))
            {
                var due = Usage.Decide(DateOnly.FromDateTime(now), Usage.State.Read(s));
                if (due.Due) Usage.Record(s, in due, Usage.Body(Usage.IsPlainVersion(version) ? version : "0.0.0", channel, arch ?? "x64", in due), now);
            }
            var stored = Usage.State.Read(s);
            var today = Usage.Decide(DateOnly.FromDateTime(now), in stored);

            var sim = new List<(string Day, Usage.Flags Flags)>();
            if (a.Has("sim"))
            {
                var state = a.Bool("fresh", false) ? new Usage.State("", "", "", false) : stored;
                foreach (string raw in a.Str("sim").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                        return Inspect.Reply.Fail(id, name, "sim= wants comma-separated yyyy-MM-dd dates, not '" + raw + "'");
                    var f = Usage.Decide(day, in state);
                    sim.Add((raw, f));
                    if (f.Due) state = Usage.After(in f);
                }
            }

            return Inspect.Reply.Ok(id, name, w =>
            {
                string? blocked = Usage.BlockedNow();
                if (blocked is null) w.WriteNull("blocked"); else w.WriteString("blocked", blocked);
                w.WriteString("endpoint", Platform.Version.UsagePingUrl.Length == 0 ? "" : Platform.Version.UsagePingUrl.TrimEnd('/') + Usage.Path);
                w.WriteNumber("policyVersion", Usage.PolicyVersion);
                w.WriteNumber("acceptedVersion", s.Get(Platform.Keys.UsageAcceptedVersion));
                w.WriteString("acceptedOn", s.Get(Platform.Keys.UsageAcceptedOn));
                w.WriteBoolean("accepted", Usage.IsAccepted(s));
                w.WriteStartObject("facts");
                w.WriteString("v", version);
                w.WriteString("ch", channel);
                if (arch is null) w.WriteNull("arch"); else w.WriteString("arch", arch);
                w.WriteEndObject();
                w.WriteStartObject("state");
                w.WriteString("lastDay", stored.LastDay);
                w.WriteString("lastWeek", stored.LastWeek);
                w.WriteString("lastMonth", stored.LastMonth);
                w.WriteBoolean("ever", stored.Ever);
                w.WriteEndObject();
                w.WriteStartObject("today");
                w.WriteString("day", today.Day);
                w.WriteBoolean("due", today.Due);
                w.WriteString("body", Usage.PreviewBody(s, now));
                w.WriteEndObject();
                w.WriteNumber("startDelaySec", (int)Usage.StartDelay.TotalSeconds);
                w.WriteNumber("retryDelaySec", (int)Usage.RetryDelay.TotalSeconds);
                if (Usage.NextCheckUtc is { } next) w.WriteString("nextCheckUtc", next.ToString("o", CultureInfo.InvariantCulture)); else w.WriteNull("nextCheckUtc");
                w.WriteString("lastOutcome", Usage.LastOutcome);
                w.WriteString("lastBody", s.Get(Platform.Keys.UsageLastBody));
                w.WriteString("lastSentAt", s.Get(Platform.Keys.UsageLastSentAt));
                if (sim.Count > 0)
                {
                    w.WriteStartArray("sim");
                    foreach (var (day, f) in sim)
                    {
                        w.WriteStartObject();
                        w.WriteString("day", day);
                        w.WriteString("week", f.Week);
                        w.WriteBoolean("due", f.Due);
                        if (f.Due) w.WriteString("body", Usage.Body(Usage.IsPlainVersion(version) ? version : "0.0.0", channel, arch ?? "x64", in f));
                        else w.WriteNull("body");
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
            });
        }
    }
}
