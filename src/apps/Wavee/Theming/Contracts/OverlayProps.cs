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

    /// <summary>The same rows as named parts, for a template that places each one itself (null: draw <see cref="Items"/>). Every action
    /// closes the menu first, then acts, exactly as its row in <see cref="Items"/> does.</summary>
    public ProfileMenuParts? Parts { get; init; }
}

/// <summary>The account menu's actions by name (<see cref="ProfileMenuProps.Parts"/>).</summary>
public sealed record ProfileMenuParts
{
    /// <summary>Open the own profile, or null when the account has no user row.</summary>
    public Action? Profile { get; init; }
    /// <summary>Open Settings.</summary>
    public required Action Settings { get; init; }
    /// <summary>The Play submenu row, or null when the build can play nothing of its own.</summary>
    public MenuFlyoutItem? Play { get; init; }
    /// <summary>Toggle the friends pane.</summary>
    public required Action Friends { get; init; }
    /// <summary>The App mode dial's title, choices and current index; <see cref="SetAppMode"/> writes it.</summary>
    public required string AppModeTitle { get; init; }
    /// <summary>The App mode choices (System, Light, Dark).</summary>
    public required IReadOnlyList<string> AppModeChoices { get; init; }
    /// <summary>The current App mode choice.</summary>
    public required int AppMode { get; init; }
    /// <summary>Write an App mode choice.</summary>
    public required Action<int> SetAppMode { get; init; }
    /// <summary>Private session's label.</summary>
    public required string PrivateSessionLabel { get; init; }
    /// <summary>Private session is on.</summary>
    public required bool PrivateSession { get; init; }
    /// <summary>Write Private session.</summary>
    public required Action<bool> SetPrivateSession { get; init; }
    /// <summary>The rate-or-star door's label.</summary>
    public required string SupportLabel { get; init; }
    /// <summary>The rate-or-star door.</summary>
    public required Action Support { get; init; }
    /// <summary>Log out's label.</summary>
    public required string LogOutLabel { get; init; }
    /// <summary>Log out (through the confirm).</summary>
    public required Action LogOut { get; init; }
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

/// <summary>The props of <see cref="ViewKeys.OverlayOfflineStrip"/>.</summary>
public sealed record OfflineStripProps
{
    /// <summary>The notice (null: the localized "You're offline · showing saved content.").</summary>
    public string? Message { get; init; }

    /// <summary>Retry (null: no button).</summary>
    public Action? OnRetry { get; init; }
}

/// <summary>The props of <see cref="ViewKeys.OverlayOfflineVacancy"/> (contract 1.8, tuned Classic X1): a page that has nothing saved to show
/// while the session is offline.</summary>
public sealed record OfflineVacancyProps
{
    /// <summary>The page's own name ("Browse"), for "Browse needs a connection." Empty: the generic sentence.</summary>
    public string Page { get; init; } = "";

    /// <summary>Retry: reconnect and load the page again (null: no button).</summary>
    public Action? OnRetry { get; init; }

    /// <summary>Go to the saved library, which works offline (null: no link).</summary>
    public Action? GoToLibrary { get; init; }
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
