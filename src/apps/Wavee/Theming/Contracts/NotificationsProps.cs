// ── Theming/Contracts/NotificationsProps.cs — the props of `Overlay.Notifications` (themes plan 6.0, T11a) ─────────────────────
//
// THE NOTIFICATION PANEL. The bell and the account menu's row open ONE panel (`Shell.OpenNotificationPanel` owns the popup: placement, light
// dismiss, focus trap, the panel-opened demand and the close seam the verbs use). What goes in the popup is this key: the header, the filter
// pills, the Sync group (offline plan 10.6) and the feed's rows.
//
// WHAT STAYED CORE. The feed and its states (`Notify.Items`, `SocialState`, `ReleasesState`), the active filter and which rows pass it
// (`Notify.PassesFilter`), the empty line's key, the relative clock (the 30 s tick that re-renders the open panel), the expanded row, the
// update progress mirror, and every verb a click runs (`INotificationVerbs`: open a social or release row, run an update row's pill, mark all
// read, undo an activity). The pure decisions a picture asks for (`Notify.UpdateRow`, `Notify.RelativeAge`, `Notify.ReleaseTypeKey`, the
// update sentence) are `Notify` functions the view calls.
//
// WVTH006: a sealed record built per render by the core host (the host re-renders on the feed, the filter and the tick, exactly as the panel did).

using FluentGpu.Controls;
using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

/// <summary>Where an activity row's detail points: the target's words and, when the subject routes, the "Open" jump.</summary>
/// <param name="Text">The target line (the destination's title, or the subject's own text).</param>
/// <param name="Open">Go there and dismiss the panel, or null when the subject does not route.</param>
public readonly record struct NotificationActivityTarget(string Text, Action? Open);

/// <summary>What a notification row's clicks reach: the core's state and verbs.</summary>
public interface INotificationsHost
{
    /// <summary>The panel's verbs (open, run, mark, undo).</summary>
    INotificationVerbs Verbs { get; }

    /// <summary>Pick a filter pill (on the model, so a re-open keeps it).</summary>
    void SetFilter(NotifyFilter filter);

    /// <summary>An activity row was pressed: mark it read and expand it, or collapse it when it was the expanded one.</summary>
    void ToggleActivity(in Notification n);

    /// <summary>Undo an invertible activity row (a failure says so in a toast). Only called while <see cref="NotificationsProps.CanUndo"/>.</summary>
    void Undo(in Notification n);

    /// <summary>An activity row's detail target (the subject's words and its jump), or null when the row has no subject.</summary>
    NotificationActivityTarget? ActivityTarget(in Notification n);

    /// <summary>A new-release row's right-click menu (an album release answers with the container menu), or null when the row has none.</summary>
    Func<ContextMenuModel?>? ReleaseMenu(in Notification n);
}

/// <summary>The props of <see cref="ViewKeys.OverlayNotifications"/>.</summary>
public sealed record NotificationsProps
{
    /// <summary>The active filter pill.</summary>
    public required NotifyFilter Filter { get; init; }

    /// <summary>The rows that pass the filter, in feed order.</summary>
    public required IReadOnlyList<Notification> Rows { get; init; }

    /// <summary>"Now" in unix milliseconds: the relative times are measured against it.</summary>
    public required long Now { get; init; }

    /// <summary>The expanded activity row's id, or "".</summary>
    public required string ExpandedId { get; init; }

    /// <summary>The empty line (resolved), shown when no row passes.</summary>
    public required string EmptyText { get; init; }

    /// <summary>No row passes YET: a remote feed this filter shows is still loading (contract 1.59, audit B7). A structure draws the feed's skeleton at
    /// its loaded size instead of the <see cref="EmptyText"/> line ("Loading…"), so the rows landing replace bars in place.</summary>
    public bool Loading { get; init; }

    /// <summary>"Clear" for the activity filter, or null (no link).</summary>
    public Action? Clear { get; init; }

    /// <summary>An activity row offers Undo.</summary>
    public required bool CanUndo { get; init; }

    /// <summary>The update row's download fraction (bound).</summary>
    public required FloatSignal UpdateProgress { get; init; }

    /// <summary>The Sync group (offline plan 10.6), the panel's first group: the outbox's waiting and failed actions, every word and verb built
    /// by the core. Its own component subscribes, so the outbox draining never re-renders the feed. <see cref="SyncGroup.IsEmpty"/>: the group is
    /// absent. Replaces the old one-line "n playlist changes still syncing" (<c>PendingEdits</c>, removed).</summary>
    public required IReadSignal<SyncGroup> Sync { get; init; }

    /// <summary>The state and verbs the rows reach.</summary>
    public required INotificationsHost Host { get; init; }

    /// <summary>The header's settings door (W-Notifications' gear, design 5.4): closes the panel and opens Settings at the Notifications category.
    /// Null: no door. Appended (contract 1.117).</summary>
    public Action? OpenSettings { get; init; }
}

// ── the Sync group (offline-app-behaviour 10.6, 7.6.1, 7.7; package O12) ─────────────────────────────────────────────────────────────────────
//
// The outbox's actions that wait or failed, as the notification panel's first group. The core (`SyncUi.Group`) reads the outbox and the
// connection and builds every word and verb; a theme draws the group: the head line (waiting, in Offline mode, sending), the actions waiting
// longer than 30 days, then the failed heading with "Discard all" and one card per failure with its two choices. Nothing waiting and nothing
// failed: the group is absent.

/// <summary>What the group's head line says (10.6).</summary>
public enum SyncHeadState : byte
{
    /// <summary>Nothing waits: no head line.</summary>
    None,
    /// <summary>"{n} changes waiting to sync" over "They'll be sent when you're back online." (or no body while online and held back).</summary>
    Waiting,
    /// <summary>"{n} changes waiting to sync" over "Offline mode is on." with "Go online".</summary>
    WaitingMode,
    /// <summary>"Syncing {n} changes…" over an indeterminate bar.</summary>
    Sending,
}

/// <summary>One verb of the group: its label (built by the core) and what a press runs.</summary>
/// <param name="Label">The button's words.</param>
/// <param name="Run">The verb.</param>
public readonly record struct SyncVerb(string Label, Action Run);

/// <summary>One card of the group: a failed action (or a group of them: one playlist's lost permission), or an action waiting longer than 30 days.</summary>
/// <param name="Key">A stable key (the first row's id), for the card's enter and exit.</param>
/// <param name="Text">The sentence ("Couldn't add 3 songs to Road Trip · You can no longer edit this playlist.").</param>
/// <param name="Sub">A second, quieter line ("Waiting since Oct 31"), or "".</param>
/// <param name="Primary">The first choice ("Try again", "Create it", "Add again", "Use mine", "Save to a new playlist", "Discard").</param>
/// <param name="Secondary">The second choice ("Discard", "Dismiss"), or null.</param>
public sealed record SyncCard(string Key, string Text, string Sub, SyncVerb Primary, SyncVerb? Secondary);

/// <summary>The Sync group as the panel draws it. Built per change by the core; a theme only draws it.</summary>
public sealed record SyncGroup
{
    /// <summary>Nothing waiting, nothing failed.</summary>
    public static readonly SyncGroup Empty = new();

    /// <summary>The group is absent.</summary>
    public bool IsEmpty => Head == SyncHeadState.None && Old.Count == 0 && Failed.Count == 0;

    /// <summary>The head line's state.</summary>
    public SyncHeadState Head { get; init; }

    /// <summary>The head line ("3 changes waiting to sync", "Syncing 3 changes…"), or "".</summary>
    public string HeadTitle { get; init; } = "";

    /// <summary>The head line's body ("They'll be sent when you're back online.", "Offline mode is on."), or "".</summary>
    public string HeadBody { get; init; } = "";

    /// <summary>The head line's verb ("Go online" in Offline mode), or null.</summary>
    public SyncVerb? HeadVerb { get; init; }

    /// <summary>The actions waiting longer than 30 days, each with "Waiting since {date}" and "Discard".</summary>
    public IReadOnlyList<SyncCard> Old { get; init; } = [];

    /// <summary>"{n} changes didn't sync", or "" when nothing failed.</summary>
    public string FailedHeading { get; init; } = "";

    /// <summary>"Discard all" (it asks first), or null when nothing failed.</summary>
    public SyncVerb? DiscardAll { get; init; }

    /// <summary>One card per failure, oldest first.</summary>
    public IReadOnlyList<SyncCard> Failed { get; init; } = [];
}
