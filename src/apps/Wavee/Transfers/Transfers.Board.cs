// ── Transfers/Transfers.Board.cs ─────────────────────────────────────────────────────────────────────────────────────
// TransferBoard, LiveSlot, LiveFigures, TransferRowFacts, TransferTotals, TransferIssue, RootMoveMode, TransferStaged,
// TransferText
//
// Role: HOST companion (UI-thread state; plan offline-transfer-engine-implementation.md §11.2)
//
// What the screen binds. Structure (rows, totals, issues) changes on events: the scheduler builds a new immutable
// array and the UI thread assigns it. Figures (bytes, speed, ETA) change 4 times a second: they reach fixed LiveSlots as
// quantised keys, and TransferText turns a key into a cached string, so a steady frame allocates nothing. The signals
// here are written by Transfers.Host.cs only, on the UI thread.

using System.Globalization;
using FluentGpu.Localization;
using FluentGpu.Signals;

namespace Wavee;

/// <summary>The engine's state as the UI thread sees it. One instance, <c>Transfers.Board</c>.</summary>
internal sealed class TransferBoard
{
    /// <summary>6 can run; 2 spare for rows ending in the same tick.</summary>
    public const int Slots = 8;
    /// <summary>The <see cref="LiveFigures.Slot"/> that carries the totals (the head's bar and tiles).</summary>
    public const int TotalSlot = -1;

    /// <summary>Every row, in the page's stable order (group, then enqueue order). Rebuilt on structure events only.</summary>
    public readonly Signal<IReadOnlyList<TransferRowFacts>> Rows = new(Array.Empty<TransferRowFacts>());
    /// <summary>Bumped once per structure publish (rows, totals or issues). The page's one effect reads it.</summary>
    public readonly Signal<int> Version = new(0);
    /// <summary>Counts and the banner: changes on events.</summary>
    public readonly Signal<TransferTotals> Totals = new(default);
    /// <summary>The newest issues first, at most 50 (plan §11.1). Changes on events.</summary>
    public readonly Signal<IReadOnlyList<TransferIssue>> Issues = new(Array.Empty<TransferIssue>());
    public readonly FloatSignal TotalFraction = new(0f);
    /// <summary>Speed in 0.1 MB/s steps (<see cref="TransferRules.SpeedKey"/>).</summary>
    public readonly Signal<int> TotalSpeedKey = new(0);
    /// <summary>Rounded seconds (<see cref="TransferRules.EtaSeconds"/>); -1 unknown.</summary>
    public readonly Signal<int> TotalEtaKey = new(-1);
    /// <summary>Bytes in 0.1 GB / 1 MB steps (<see cref="TransferRules.BytesKey"/>).</summary>
    public readonly Signal<long> TotalDoneKey = new(0);
    /// <summary>Fixed, created once. A running row owns one (its <see cref="TransferRowFacts.LiveSlot"/>).</summary>
    public readonly LiveSlot[] Live = Make();

    static LiveSlot[] Make()
    {
        var live = new LiveSlot[Slots];
        for (int i = 0; i < live.Length; i++) live[i] = new LiveSlot();
        return live;
    }
}

/// <summary>The figures of one running row. Bound, never read in a render.</summary>
internal sealed class LiveSlot
{
    public readonly FloatSignal Fraction = new(0f);
    public readonly Signal<int> SpeedKey = new(0);
    public readonly Signal<int> EtaKey = new(-1);
    public readonly Signal<long> DoneKey = new(0);
}

/// <summary>One slot's figures in a frame the scheduler fills and the UI drains. <see cref="Slot"/> is an index into
/// <see cref="TransferBoard.Live"/>, or <see cref="TransferBoard.TotalSlot"/> for the totals. <see cref="Rate"/> is bytes
/// per second; <see cref="Eta"/> rounded seconds, -1 unknown.</summary>
internal struct LiveFigures { public int Slot; public long Done, Total; public double Rate; public int Eta; }

/// <summary>One row as the scheduler knows it. Immutable; the array is rebuilt on structure events only.</summary>
/// <param name="State">A <see cref="TransferState"/> code.</param>
/// <param name="LiveSlot">The index into <see cref="TransferBoard.Live"/> while it runs; -1 otherwise.</param>
internal readonly record struct TransferRowFacts(
    string Id, string ProviderId, string GroupId, string GroupLabel, string Label, long Length, long DurableBytes,
    byte State, BlockReason Reason, string ReasonDetail, TransferFault LastFault, int LastStatus,
    long RetryAtUtcMs, GateOverride Override, bool GroupPaused, int LiveSlot, long Seq);

/// <param name="Volume">The drive the banner and the free tile name ("C:").</param>
/// <param name="ShortBy">Bytes the eligible queue needs beyond the headroom; 0 when it fits.</param>
/// <param name="AuthProviderId">The provider whose rows wait for sign-in; "" for none.</param>
/// <param name="WindowStart">The schedule window's start, minutes after midnight (the "Starts at 01:00" words).</param>
internal readonly record struct TransferTotals(
    int Running, int Queued, int Failed, long TotalBytes, string Volume, long FreeBytes, long ShortBy,
    bool PausedAll, bool ReadOnly, string AuthProviderId, int WindowStart);

/// <param name="Event">A <see cref="TransferEvent"/> code.</param>
internal readonly record struct TransferIssue(long AtUtcMs, string Id, string Label, byte Event, TransferFault Fault, int Status, long Bytes, int Ms);

/// <summary>The download-location move (plan §8.4); stored as `root_moves.mode`.</summary>
internal enum RootMoveMode : byte { Move, StartEmptyDeleteOld, StartEmptyKeepOld }

/// <summary>What the inspector stages (plan §13.1): a whole board, with figures for the live slots.</summary>
internal sealed record TransferStaged(
    IReadOnlyList<TransferRowFacts> Rows, TransferTotals Totals, IReadOnlyList<TransferIssue> Issues, LiveFigures[] Figures);

/// <summary>Cached words for quantised figures (plan §11.2). UI thread only. A value seen before costs nothing; a new
/// value allocates its string once.</summary>
internal static class TransferText
{
    static readonly string?[] s_speed = new string?[TransferRules.SpeedKeys];
    static readonly Dictionary<int, string> s_eta = [];
    static readonly Dictionary<long, string> s_bytes = [];
    static string[]? s_hours;

    /// <summary>key = bytes per second / 104,858 (0.1 MB/s steps): "12.4 MB/s".</summary>
    public static string Speed(int key)
    {
        int k = Math.Clamp(key, 0, TransferRules.SpeedKeys - 1);
        return s_speed[k] ??= string.Create(CultureInfo.InvariantCulture, $"{k / 10}.{k % 10} MB/s");
    }

    /// <summary>-1 (unknown) and 0 (nothing left): "". Under a minute, "Less than a minute"; then "About 6 min",
    /// "About 1 h 20 min".</summary>
    public static string Eta(int seconds)
    {
        if (seconds <= 0) return "";
        if (s_eta.TryGetValue(seconds, out string? text)) return text;
        if (seconds < 60) text = Loc.Get(Strings.Downloads.Eta.Under);
        else if (seconds < 3_600) text = Strings.Downloads.Eta.Minutes((seconds + 59) / 60);
        else
        {
            int minutes = (seconds + 59) / 60;
            text = Strings.Downloads.Eta.Hours(minutes / 60, minutes % 60);
        }
        s_eta[seconds] = text;
        return text;
    }

    /// <summary>key from <see cref="TransferRules.BytesKey"/>: "412 MB", "1.8 GB" (binary divisors, the app's units).</summary>
    public static string Bytes(long key)
    {
        if (s_bytes.TryGetValue(key, out string? text)) return text;
        long v = TransferRules.BytesKeyValue(key);
        text = TransferRules.BytesKeyIsGb(key)
            ? string.Create(CultureInfo.InvariantCulture, $"{v / 10}.{v % 10} GB")
            : string.Create(CultureInfo.InvariantCulture, $"{v} MB");
        s_bytes[key] = text;
        return text;
    }

    /// <summary>24 entries, the hours of a day in the system's short time pattern (the schedule dials' choices).</summary>
    public static IReadOnlyList<string> Hours => s_hours ??= MakeHours();

    static string[] MakeHours()
    {
        var culture = CultureInfo.CurrentCulture;
        string pattern = culture.DateTimeFormat.ShortTimePattern;
        var hours = new string[24];
        for (int h = 0; h < hours.Length; h++) hours[h] = new DateTime(2000, 1, 1, h, 0, 0, DateTimeKind.Unspecified).ToString(pattern, culture);
        return hours;
    }
}
