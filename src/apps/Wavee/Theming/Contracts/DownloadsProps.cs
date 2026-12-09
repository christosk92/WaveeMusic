// ── Theming/Contracts/DownloadsProps.cs — the props of the downloads page and the downloads indicator (transfer plan 12.1-12.3, visuals 4b) ──
//
// Two update paths, as the engine has them (transfer plan 11.2). STRUCTURE (a row appears, ends, changes state or reason; the totals and the banner)
// changes on events: the core rebuilds `Rows`, `Totals` and `Issues` and a template may read them in a render. FIGURES (bytes, speed, time left) change
// four times a second: they live in fixed `DownloadsLive` slots of quantised keys, and a template only BINDS them (a bound text over a cached string, a
// bound width), never reads them in a render. Every string a row or the banner shows is final: the core chose the words.

using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

/// <summary>What a line of the list is: a transfer group's header, a transfer, or a downloaded collection the inventory holds with nothing left to move
/// (M5: the page lists what is downloaded, not only what moves; drawn as a group header with the Downloaded mark and its count, no verb).</summary>
public enum DownloadsRowKind : byte { Group, Item, Collection }

/// <summary>An item's state: what its status box shows (figures while it runs, a chip otherwise).</summary>
public enum DownloadsRowState : byte { Running, Finishing, Waiting, Blocked, Failed }

/// <summary>The one row verb beside Cancel (one home per verb: a row's own verbs live on the row only).</summary>
public enum DownloadsRowAction : byte { None, DownloadNow, Retry, Resume }

/// <summary>A chip's tone.</summary>
public enum DownloadsTone : byte { Neutral, Caution, Critical }

/// <summary>The page's single banner (transfer plan 12.3), chosen by the core in a fixed order.</summary>
public enum DownloadsBanner : byte { None, ReadOnly, Storage, SignIn, Portal, Offline, Metered, BatterySaver, OnBattery, Schedule, Paused }

/// <summary>What the global indicator says at rest (visuals concept 4b).</summary>
public enum DownloadsActivity : byte
{
    /// <summary>Nothing queued: the plain Downloads entry.</summary>
    Idle,
    /// <summary>Something runs: the overall progress, the count and the speed.</summary>
    Active,
    /// <summary>Everything waits behind a gate: pause bars and the reason.</summary>
    Blocked,
    /// <summary>Nothing runs and something failed: a critical dot and the count.</summary>
    Attention,
    /// <summary>The queue waits for the connection.</summary>
    Offline,
    /// <summary>A collection just finished: "Downloaded · 50 songs" for a few seconds, then Idle (visuals 4b).</summary>
    Finished,
}

/// <summary>Where the shell places the indicator; each theme picks its slot (visuals concept 4b).</summary>
public enum DownloadsIndicatorForm : byte
{
    /// <summary>A two-line nav row pinned above Settings in the sidebar footer (WinUI).</summary>
    NavRow,
    /// <summary>A square icon button in the titlebar's right group with a count badge (Classic; WinUI collapsed or Compact).</summary>
    Button,
    /// <summary>A lowercase word line over a 2-DIP line track at the band's right end (Zune).</summary>
    WordLine,
    /// <summary>An outline ring disc whose ring is the progress (Zune at Compact).</summary>
    Disc,
}

/// <summary>One line of the list. Every string is final: the core chose the words.</summary>
/// <param name="Kind">A group header or an item.</param>
/// <param name="Id">The transfer's id (an item) or the group's id (a group).</param>
/// <param name="Title">The item's name, or the group's label (authored as the group's eyebrow).</param>
/// <param name="TotalText">An item's " of 9.4 MB" (after its done figure); "" for a group.</param>
/// <param name="State">An item's state.</param>
/// <param name="Chip">The words of the chip a waiting item shows at rest ("Metered network"); "" while it runs.</param>
/// <param name="Tone">The chip's tone.</param>
/// <param name="LiveSlot">The index into <see cref="DownloadsPageProps.Live"/> while it runs; -1 otherwise.</param>
/// <param name="Action">The row verb beside Cancel (an item), or <see cref="DownloadsRowAction.Resume"/> on a paused group.</param>
/// <param name="CountText">A group's "2 of 5"; "" for an item.</param>
/// <param name="Paused">A group the user paused (its header offers Resume).</param>
/// <param name="DoneText">An item's done figure while it does not run ("412 MB"): its resume point.</param>
/// <param name="Fraction">An item's fraction while it does not run (0..1).</param>
/// <param name="RetryAtUtcMs">An item waiting to retry: when (Unix ms), for the counting-down chip; 0 otherwise.</param>
/// <param name="Group">An item's group label (the flyout's "· mellow pop"); "" for a group.</param>
/// <param name="Link">The page a group or a downloaded collection opens on click (<see cref="DownloadsPageProps.Open"/>); "" for none (an item,
/// or a group no page stands for, such as AI lyrics).</param>
public readonly record struct DownloadsRow(
    DownloadsRowKind Kind, string Id, string Title, string TotalText, DownloadsRowState State,
    string Chip, DownloadsTone Tone, int LiveSlot, DownloadsRowAction Action, string CountText, bool Paused,
    string DoneText, float Fraction, long RetryAtUtcMs, string Group, string Link = "");

/// <summary>One line of the Recent issues log, newest first.</summary>
/// <param name="Time">"14:02".</param>
/// <param name="Title">The item's name.</param>
/// <param name="Text">What happened, in words.</param>
/// <param name="RetryId">The item to retry when the line ended it ("" for a line that needs no verb).</param>
/// <param name="Critical">The line ended the item (drawn in the critical ink).</param>
public readonly record struct DownloadsIssue(string Time, string Title, string Text, string RetryId, bool Critical);

/// <summary>What changes on events, not on ticks.</summary>
/// <param name="Running">Items running now.</param>
/// <param name="Waiting">Items waiting (queued or behind a gate).</param>
/// <param name="Problems">Items that failed.</param>
/// <param name="Items">Every item on the board ("3 of 41").</param>
/// <param name="PausedAll">Pause all holds the queue (the head offers Resume all).</param>
/// <param name="TotalText">The board's " of 6.2 GB" (after the done figure).</param>
/// <param name="FreeText">"214 GB".</param>
/// <param name="FreeLabel">"Free on C:".</param>
/// <param name="RunningText">"3 downloading".</param>
/// <param name="WaitingText">"41 waiting".</param>
/// <param name="ProblemsText">"2 problems"; "" when there are none.</param>
/// <param name="Banner">The one banner, or none.</param>
/// <param name="BannerTitle">Its title.</param>
/// <param name="BannerText">Its message ("" for a one-line banner).</param>
/// <param name="BannerAction">Its action's label ("" for none).</param>
/// <param name="Activity">What the indicator says at rest.</param>
/// <param name="ActivityText">The indicator's words: "3 of 41", "Paused · Metered network", "2 need attention", "Waiting for connection · 41".</param>
/// <param name="FlyoutTitle">The flyout's head: "Downloading 3 of 41".</param>
/// <param name="MoreText">The flyout's "+38 waiting"; "" when every item is listed.</param>
public readonly record struct DownloadsTotals(
    int Running, int Waiting, int Problems, int Items, bool PausedAll, string TotalText, string FreeText, string FreeLabel,
    string RunningText, string WaitingText, string ProblemsText,
    DownloadsBanner Banner, string BannerTitle, string BannerText, string BannerAction,
    DownloadsActivity Activity, string ActivityText, string FlyoutTitle, string MoreText);

/// <summary>The figures of one running transfer (or of the whole board). Signals the template may only bind, never read in a render.</summary>
public sealed record DownloadsLive
{
    /// <summary>0..1.</summary>
    public required FloatSignal Fraction { get; init; }
    /// <summary>Speed in 0.1 MB/s steps (<see cref="DownloadsPageProps.SpeedText"/> words it).</summary>
    public required IReadSignal<int> SpeedKey { get; init; }
    /// <summary>Rounded seconds left; -1 unknown (<see cref="DownloadsPageProps.EtaText"/> words it).</summary>
    public required IReadSignal<int> EtaKey { get; init; }
    /// <summary>Bytes done, quantised (<see cref="DownloadsPageProps.BytesText"/> words it).</summary>
    public required IReadSignal<long> DoneKey { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.DownloadsPage"/>. One cached object for every mount, so an unchanged mount skips the template; the
/// template re-renders on the signals it reads (the totals and the view), never on a changed record.</summary>
public sealed record DownloadsPageProps
{
    /// <summary>The lines of the list, already filtered by <see cref="View"/> (groups and items, in the page's stable order).</summary>
    public required IReadSignal<IReadOnlyList<DownloadsRow>> Rows { get; init; }
    /// <summary>The Recent issues log, newest first, at most 50.</summary>
    public required IReadSignal<IReadOnlyList<DownloadsIssue>> Issues { get; init; }
    /// <summary>Counts, words and the banner: change on events.</summary>
    public required IReadSignal<DownloadsTotals> Totals { get; init; }
    /// <summary>0 All, 1 Problems, 2 Recent issues.</summary>
    public required IReadSignal<int> View { get; init; }
    /// <summary>The whole board's figures (the head's tiles and bar).</summary>
    public required DownloadsLive Total { get; init; }
    /// <summary>Fixed length, created once: a running row's <see cref="DownloadsRow.LiveSlot"/> indexes it.</summary>
    public required IReadOnlyList<DownloadsLive> Live { get; init; }
    /// <summary>A speed key's words, cached ("12.4 MB/s").</summary>
    public required Func<int, string> SpeedText { get; init; }
    /// <summary>A time-left key's words, cached ("About 6 min"; "" unknown).</summary>
    public required Func<int, string> EtaText { get; init; }
    /// <summary>A bytes key's words, cached ("412 MB").</summary>
    public required Func<long, string> BytesText { get; init; }
    /// <summary>A retry deadline's words now ("Retrying in 12 s"), cached by second. The template re-asks once a second.</summary>
    public required Func<long, string> RetryText { get; init; }
    /// <summary>Pick the view (0 All, 1 Problems, 2 Recent issues).</summary>
    public required Action<int> SetView { get; init; }
    /// <summary>Pause all (true) or Resume all (false): the head's verb, kept across a restart.</summary>
    public required Action<bool> PauseAll { get; init; }
    /// <summary>Pause (true) or resume (false) a group: its header's verb.</summary>
    public required Action<string, bool> PauseGroup { get; init; }
    /// <summary>Cancel an item.</summary>
    public required Action<string> Cancel { get; init; }
    /// <summary>An item's row verb (Download now, Retry, Resume).</summary>
    public required Action<string, DownloadsRowAction> Act { get; init; }
    /// <summary>Clear the issue log.</summary>
    public required Action ClearIssues { get; init; }
    /// <summary>Open a line's page (<see cref="DownloadsRow.Link"/>): a downloaded collection, a show's new episodes. Null: no line opens.</summary>
    public Action<string>? Open { get; init; }
    /// <summary>The banner's action.</summary>
    public required Action BannerAct { get; init; }
    /// <summary>The page shown (true) or hidden (false): starts and stops the 4 Hz figures.</summary>
    public required Action<bool> Watching { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.DownloadsIndicator"/>: one cached object per <see cref="Form"/>.</summary>
public sealed record DownloadsIndicatorProps
{
    /// <summary>The slot's shape.</summary>
    public required DownloadsIndicatorForm Form { get; init; }
    /// <summary>The board's totals and the indicator's words.</summary>
    public required IReadSignal<DownloadsTotals> Totals { get; init; }
    /// <summary>The running items the flyout lists (at most three).</summary>
    public required IReadSignal<IReadOnlyList<DownloadsRow>> Active { get; init; }
    /// <summary>The whole board's figures (the ring, the line, the flyout's bar and figures).</summary>
    public required DownloadsLive Total { get; init; }
    /// <summary>The running items' figures (see <see cref="DownloadsRow.LiveSlot"/>).</summary>
    public required IReadOnlyList<DownloadsLive> Live { get; init; }
    /// <summary>A speed key's words, cached.</summary>
    public required Func<int, string> SpeedText { get; init; }
    /// <summary>A time-left key's words, cached.</summary>
    public required Func<int, string> EtaText { get; init; }
    /// <summary>A bytes key's words, cached.</summary>
    public required Func<long, string> BytesText { get; init; }
    /// <summary>A whole percent's words, cached ("34%").</summary>
    public required Func<int, string> PercentText { get; init; }
    /// <summary>Pause all (true) or Resume all (false).</summary>
    public required Action<bool> PauseAll { get; init; }
    /// <summary>Open the Downloads page.</summary>
    public required Action Open { get; init; }
    /// <summary>The banner's action (the flyout's one banner line).</summary>
    public required Action BannerAct { get; init; }
    /// <summary>The indicator mounted (true) or gone (false): it watches the 4 Hz figures while it stands.</summary>
    public required Action<bool> Watching { get; init; }
}
