// ── Theming/Contracts/OverlayProps.cs — the props of the overlay keys (themes plan 6.0, T11a) ──────────────────────────────────
//
// Each record is what ONE render of the picture needs; the core host builds it, mounts `Slots.View(key, props)` and keeps the state, the
// overlay handles and the verbs. WVTH006: sealed records, init-only members, no writable `Signal<T>`.

using FluentGpu.Controls;
using FluentGpu.Foundation;
using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

/// <summary>The props of <see cref="ViewKeys.OverlayProfileChip"/>.</summary>
public sealed record ProfileChipProps
{
    /// <summary>The account's identity is known (false: the skeleton chip).</summary>
    public required bool Known { get; init; }

    /// <summary>The display name ("" while presenting).</summary>
    public required string Name { get; init; }

    /// <summary>The avatar's url, or null.</summary>
    public string? AvatarUrl { get; init; }

    /// <summary>The chrome ladder's named form (the name beside the avatar) is on.</summary>
    public required bool ShowName { get; init; }

    /// <summary>Presentation mode (a listing image): the avatar alone, no name.</summary>
    public required bool Presenting { get; init; }

    /// <summary>The name caption's hard cap (<c>Actions.ProfileRules.NameCap</c>).</summary>
    public required float NameCap { get; init; }

    /// <summary>Open (or close) the account menu.</summary>
    public required Action Open { get; init; }

    /// <summary>Report the chip's node: the menu anchors to it.</summary>
    public required Action<NodeHandle> Realized { get; init; }

    /// <summary>The chip is the nav drawer's account ROW (contract 1.15, TC2): the larger avatar, the name and its "Account and more" line,
    /// the row's width; false: the title bar's chip.</summary>
    public bool Drawer { get; init; }

    /// <summary>The badge on the avatar's lower right corner (offline plan 10.3), read tracked: a bind, never a re-render. Caution while the
    /// shell's strip says the network or the service is down, neutral in Offline mode, none otherwise. It adds no width. The core's own
    /// reading by default (<see cref="Shell.FrameRules.ChipBadgeNow"/>).</summary>
    public Func<ChipBadge> Badge { get; init; } = Shell.FrameRules.ChipBadgeNow;

    /// <summary>The badge's words for the chip's tooltip ("Offline", "Network sign-in needed", ...; "" with no badge), read tracked.</summary>
    public Func<string> BadgeTip { get; init; } = Shell.FrameRules.ChipBadgeTipNow;
}

/// <summary>The profile chip's badge (offline plan 10.3).</summary>
public enum ChipBadge : byte
{
    /// <summary>No badge.</summary>
    None,
    /// <summary>The caution dot: no network, a portal, or the service is down.</summary>
    Caution,
    /// <summary>The neutral dot: Offline mode (the user chose it).</summary>
    Neutral,
}

/// <summary>The props of <see cref="ViewKeys.OverlayProfileMenu"/>.</summary>
public sealed record ProfileMenuProps
{
    /// <summary>The account's identity is known (false: quiet bars at the header's height).</summary>
    public required bool Known { get; init; }

    /// <summary>The display name.</summary>
    public required string Name { get; init; }

    /// <summary>The avatar's url, or null.</summary>
    public string? AvatarUrl { get; init; }

    /// <summary>The tier is known and gets a line (an unknown tier prints nothing).</summary>
    public required bool ShowsTier { get; init; }

    /// <summary>The tier is Premium (a star and the premium ink), else the plain Free badge.</summary>
    public required bool Premium { get; init; }

    /// <summary>The rows, in the row table's order (the core decided which exist; every row closes the menu first, then acts).</summary>
    public required IReadOnlyList<MenuFlyoutItem> Items { get; init; }

    /// <summary>Close the menu.</summary>
    public required Action Close { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.OverlayRuntimeBanner"/>.</summary>
public sealed record RuntimeBannerProps
{
    /// <summary>The banner is up (false: a bare zero-footprint box; it floats and never reflows the page).</summary>
    public required bool Show { get; init; }

    /// <summary>The body line for the runtime's issue (resolved text).</summary>
    public required string Message { get; init; }

    /// <summary>Dismiss the banner (its close button).</summary>
    public required Action Dismiss { get; init; }

    /// <summary>Open the runtime setup card (the "Set up" button).</summary>
    public required Action SetUp { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.OverlayToast"/>.</summary>
public sealed record ToastCardProps
{
    /// <summary>The card's title.</summary>
    public required string Title { get; init; }

    /// <summary>The download's fraction: the bar is BOUND to it, so a progress tick is a float write, not a reconcile.</summary>
    public required FloatSignal Progress { get; init; }
}

/// <summary>Which connectivity state the offline strip speaks for (offline plan 10.2). The first three are caution; <see cref="Mode"/> is
/// neutral, because the user chose it.</summary>
public enum OfflineStripKind : byte
{
    /// <summary>No network.</summary>
    Offline,
    /// <summary>A network that wants its own sign-in page first (a captive portal).</summary>
    Portal,
    /// <summary>The network works; the account's provider does not answer.</summary>
    Service,
    /// <summary>Offline mode is on.</summary>
    Mode,
}

/// <summary>The props of <see cref="ViewKeys.OverlayOfflineStrip"/> (offline plan 10.2, 10.12). The strip stays mounted while the state moves
/// between the four kinds, so every member that follows the state is a tracked read the view BINDS (a text, a fill, an opacity), never reads in
/// its render: a change swaps words and nothing else moves. The core builds every word.</summary>
public sealed record OfflineStripProps
{
    /// <summary>A fixed notice in place of the bound words (null: the words follow <see cref="Kind"/>).</summary>
    public string? Message { get; init; }

    /// <summary>A fixed Retry in place of the bound action (null: the bound action, <see cref="OnAction"/>).</summary>
    public Action? OnRetry { get; init; }

    /// <summary>The state the strip speaks for, read tracked (the fill and the glyph's ink: caution, or neutral for <see cref="OfflineStripKind.Mode"/>).</summary>
    public Func<OfflineStripKind> Kind { get; init; } = static () => OfflineStripKind.Offline;

    /// <summary>The one-line notice (Classic: "You're offline · showing saved content."), read tracked.</summary>
    public Func<string> Line { get; init; } = static () => "";

    /// <summary>The InfoBar's title (WinUI: "You're offline"), read tracked.</summary>
    public Func<string> Title { get; init; } = static () => "";

    /// <summary>The InfoBar's body (WinUI: "Showing what's saved on this PC."), read tracked.</summary>
    public Func<string> Body { get; init; } = static () => "";

    /// <summary>The notice line at full width (Zune: "You're offline · showing what's on this PC"), read tracked.</summary>
    public Func<string> Notice { get; init; } = static () => "";

    /// <summary>The short form a compact window shows (Zune: "Offline"), read tracked.</summary>
    public Func<string> Short { get; init; } = static () => "";

    /// <summary>The action's label ("Retry", "Open sign-in page", "Go online", or "Trying…" while <see cref="Busy"/>), read tracked.</summary>
    public Func<string> ActionLabel { get; init; } = static () => "";

    /// <summary>Every label the action can show. The view sizes the action's slot to the widest, so a state change never moves the strip.</summary>
    public IReadOnlyList<string> ActionLabels { get; init; } = [];

    /// <summary>The action for the state on screen (the core dispatches: Retry, the network sign-in page, Offline mode off). Null: no action.</summary>
    public Action? OnAction { get; init; }

    /// <summary>A Retry is in flight (up to 5 s), read tracked: the action reads "Trying…", is disabled and keeps its width.</summary>
    public Func<bool> Busy { get; init; } = static () => false;
}

/// <summary>The props of <see cref="ViewKeys.OverlayOfflineVacancy"/> (contract 1.8, tuned Classic X1; offline plan 10.7): a page that has nothing
/// saved to show while the app is not online. The title follows the state while the vacancy stays mounted, so it is a tracked read the view binds.</summary>
public sealed record OfflineVacancyProps
{
    /// <summary>The page's own name ("Browse"), for "Browse needs a connection." Empty: the generic sentence.</summary>
    public string Page { get; init; } = "";

    /// <summary>The title, read tracked: "You're offline", "Network sign-in needed", "Can't reach {provider}" or "Offline mode is on". Null:
    /// the view's own "You're offline".</summary>
    public Func<string>? Title { get; init; }

    /// <summary>The sentence under the title, for the route on screen (null: the view's sentence from <see cref="Page"/>).</summary>
    public string? Body { get; init; }

    /// <summary>The route's own way out ("Open local files"); null: <see cref="GoToLibrary"/> is the way out.</summary>
    public string? ActionLabel { get; init; }

    /// <summary>The route's own way out, with <see cref="ActionLabel"/> (null: none).</summary>
    public Action? OnAction { get; init; }

    /// <summary>Retry: reconnect and load the page again (null: no button). Null while the shell's strip is up: the strip owns Retry.</summary>
    public Action? OnRetry { get; init; }

    /// <summary>Go to the saved library, which works offline (null: no link).</summary>
    public Action? GoToLibrary { get; init; }

    /// <summary>Offline mode's way back, the vacancy's FIRST action while the state is Offline mode (offline plan 10.7: "in Offline mode the first action is
    /// Go online"; board OfflineVacancies): its label, already worded by the core. Null: none. Shown only while <see cref="GoOnlineShown"/> reads true.</summary>
    public string? GoOnlineLabel { get; init; }

    /// <summary>Turns Offline mode off (the toggles' one door), with <see cref="GoOnlineLabel"/>.</summary>
    public Action? OnGoOnline { get; init; }

    /// <summary>A tracked read: the state is Offline mode now. The vacancy stays mounted while the state moves, so the view binds its button's
    /// <c>Visible</c> to it.</summary>
    public Func<bool>? GoOnlineShown { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.StateVacancy"/> (contract 1.37): the vacancy the core decided on, in its words. The core has already chosen the voice's default
/// sentence only where the caller gave none: <see cref="Title"/> and <see cref="Subtitle"/> are null where the theme should speak the voice's own default
/// (<see cref="Controls.VacancyDefault"/> resolves them).</summary>
public sealed record VacancyProps
{
    /// <summary>Which sentence the vacancy speaks.</summary>
    public required Controls.VacancyVoice Voice { get; init; }

    /// <summary>The page scale, or the rail scale.</summary>
    public Controls.VacancyScale Scale { get; init; }

    /// <summary>The heading the surface knows (null: the voice's default).</summary>
    public string? Title { get; init; }

    /// <summary>The sentence under it (null: the voice's default).</summary>
    public string? Subtitle { get; init; }

    /// <summary>The one action's label (null: the voice's default, "Retry" for an error or offline vacancy with an action).</summary>
    public string? ActionLabel { get; init; }

    /// <summary>The action (null: none).</summary>
    public Action? OnAction { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.MenuContext"/>.</summary>
/// <param name="ArtUrl">The art's url.</param>
/// <param name="Circular">A circle (an artist) rather than a rounded square.</param>
public sealed record ContextMenuTileProps(string ArtUrl, bool Circular);

/// <summary>The props of <see cref="ViewKeys.OverlayContextSheet"/> (contract 1.11): one context menu, decided by the core, drawn as a sheet.</summary>
public sealed record ContextSheetProps
{
    /// <summary>The identity strip (the art, a title and a subtitle), or null for a menu with none.</summary>
    public ContextMenuHeader? Header { get; init; }

    /// <summary>The quick-action strip (transport verbs and the save toggle); empty for a plain menu.</summary>
    public required IReadOnlyList<AppBarCommand> Primary { get; init; }

    /// <summary>The rows (commands, toggles, separators, sub-menus), in the menu's order.</summary>
    public required IReadOnlyList<MenuFlyoutItem> Rows { get; init; }

    /// <summary>Close the sheet. A row closes it FIRST, then acts, as every menu row does.</summary>
    public required Action Close { get; init; }

    /// <summary>A card's own body drawn in the sheet instead of menu rows (contract 1.14): the list's filter card at Compact (board C-Flyouts-Compact,
    /// TC5). Null for a menu; with it, <see cref="Primary"/> and <see cref="Rows"/> are empty.</summary>
    public FluentGpu.Dsl.Element? Content { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.DialogLogoutConfirm"/>.</summary>
public sealed record LogoutConfirmProps
{
    /// <summary>Cancel (closes the card).</summary>
    public required Action Cancel { get; init; }

    /// <summary>Log out (closes the card, then signs out).</summary>
    public required Action Confirm { get; init; }
}
