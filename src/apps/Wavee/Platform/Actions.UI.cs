// ── Platform/Actions.UI.cs ─────────────────────────────────────────────────────────────────────────────────────────
// the menu vocabulary, ActionIcons, the destination picker
//
// Role: UI
// Owner: I
// Wave: 4
// Budget: 1200 lines
// Spec: ch 29 §9.10 (Actions.Menus.cs 900 + Actions.UI.cs 300)
//
// WHAT THIS FILE IS — AND IS NOT. It is the VOCABULARY every context menu in the app is spelled in: the one icon
// table, the three projections of an action (menu row / command-bar button / swipe), the grammar's shared shapes (the
// header tile, groups, Share ▸, the ONE deposit submenu, Organize ▸, the absolute pin pair, the
// layout-extras splice), and the modal destination picker. It is NOT the per-kind compositions: the track menu is owner
// M's `Entities/Track.UI.cs`, the card and sidebar arms are the page/sidebar owners', and the VERBS are the entity
// files' `AppActions.Register` calls (ch 29 §9.10) — which is why a verb is looked up here by `ActionId` and a row for a
// verb nobody has registered yet is simply absent rather than dead.
//
// THE MENU GRAMMAR (0.2.9 `Menus.cs`, D48), restated because every composition built on this file must keep it:
//   order   transport (Play · Play next · Play after) → state (Save) → collection (Add to playlist · Move · Pin)
//           → navigation (Open · Go to album · Go to artist) → Share → surface extras → destructive LAST (behind a
//           separator);
//   shape   header tile → a labeled command strip of the transport verbs → short separator-delimited groups, where a
//           group of low-frequency related verbs collapses into ONE named submenu (Organize ▸).
// A core verb may be omitted only where its seam genuinely does not exist for that kind, and then with a comment.
//
// Every builder here runs at MENU-OPEN time (a human-rate thunk), never per frame, so it allocates freely.

using System.Collections.Generic;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

// ══ 1. THE ONE ICON TABLE ═════════════════════════════════════════════════════════════════════════════════════════

public static partial class ActionIcons
{
    /// <summary>Key → an <see cref="IconRef"/>. Keys the ThemedIcon starter set covers resolve to a layered vector name
    /// with a glyph fallback (<c>IconRef.Themed</c>); the rest are plain Segoe Fluent glyphs. <paramref name="isChecked"/>
    /// picks the filled variant of a stateful icon (the saved heart, a saved container). An unknown key is the "…"
    /// glyph — visible, never a blank column. Only this table changes as the themed harvest grows.</summary>
    public static IconRef Resolve(string key, bool isChecked = false) => key switch
    {
        Play => IconRef.Themed("Play", Icons.Play),
        // The two-tone layered marks mirror the app's CUSTOM rail glyphs, which stay the fallback — hence the explicit
        // Font, so the fallback resolves against the WaveeIcons face and not Segoe (the 0.2.9 tofu, round-2 defect 6a).
        PlayNext => new IconRef { ThemedName = "PlayNext", Glyph = WaveeIcons.PlayNext, Font = WaveeIcons.Font },
        Queue => new IconRef { ThemedName = "AddToQueue", Glyph = WaveeIcons.PlayAfter, Font = WaveeIcons.Font },
        Like or Heart => isChecked ? IconRef.Themed("HeartFill", Icons.HeartFill) : IconRef.Themed("Heart", Icons.Heart),
        // Saving a container is not liking a track: the add/check pair keeps the two registry rows visually distinct.
        Save => isChecked ? Icons.Check : IconRef.Themed("Add", Icons.Add),
        Add => IconRef.Themed("Add", Icons.Add),
        Album => Icons.Album,
        Artist => Icons.Contact,
        Link => IconRef.Themed("Link", Icons.Link),
        Remove => Icons.Remove,
        Delete => IconRef.Themed("Delete", Icons.Delete),
        Open => IconRef.Themed("Open", Icons.OpenInNewWindow),
        Rename => IconRef.Themed("Rename", Icons.Edit),
        People => Icons.Friends,
        Globe => Icons.Globe,
        Credits => Icons.Document,
        Share => Icons.Share,
        CopyUri => Icons.Copy,
        OpenWeb => Icons.Globe,
        Radio => Icons.RadioTower,
        // The SAME Movie mark the row indicator and the player-bar video button use.
        Video => Icons.Movie,
        Replace => Icons.Refresh,
        Locate => Icons.Search,
        RevealFolder => Icons.FolderOpen,
        Pin => Icons.Pin,
        Unpin => Icons.UnPin,
        Folder => IconRef.Themed("Folder", Icons.Folder),
        _ => Icons.More,
    };
}

// ══ 2. THE THREE PROJECTIONS ═══════════════════════════════════════════════════════════════════════════════════════

/// <summary>The ONLY places an action becomes UI. Everything dynamic on an <see cref="AppAction"/> is a lambda over the
/// context, evaluated HERE at open time — a one-shot snapshot, because a menu closes on invoke.</summary>
public static class ActionProjections
{
    /// <summary>A menu row. A toggle renders as a checkable row with its checked-state icon; the presenter owns
    /// close-on-invoke; <paramref name="after"/> runs after the verb (the selection bar's DeselectAll).</summary>
    public static MenuFlyoutItem ToMenuItem(this AppAction action, in ActionContext ctx, Action? after = null)
    {
        var c = ctx;
        var run = action.Execute;
        Action invoke = () => { run(c); after?.Invoke(); };
        bool enabled = action.EnabledFor(in c);
        if (action.IsChecked is { } isChecked)
        {
            bool on = isChecked(c);
            return MenuFlyoutItem.Toggle(action.Label(c), on, invoke, ActionIcons.Resolve(action.IconKey, on), enabled)
                with { AcceleratorText = action.AcceleratorText };
        }
        return new MenuFlyoutItem(action.Label(c), ActionIcons.Resolve(action.IconKey), enabled, invoke)
            { AcceleratorText = action.AcceleratorText };
    }

    /// <summary>A command-bar button (the context menu's labeled strip, the selection bar). A checked toggle carries
    /// its filled icon as <c>CheckedIcon</c> — accent-tinted on a transparent plate in the strip, no pill.</summary>
    public static AppBarCommand ToBarCommand(this AppAction action, in ActionContext ctx, Action? after = null)
    {
        var c = ctx;
        var run = action.Execute;
        bool isToggle = action.IsToggle;
        bool on = isToggle && action.CheckedFor(in c);
        return new AppBarCommand(
            ActionIcons.Resolve(action.IconKey, on), action.Label(c), () => { run(c); after?.Invoke(); },
            isToggle ? AppBarCommandKind.ToggleButton : AppBarCommandKind.Button, on, action.EnabledFor(in c))
        {
            AcceleratorText = action.AcceleratorText,
            CheckedIcon = isToggle ? ActionIcons.Resolve(action.IconKey, true) : null,
        };
    }

    /// <summary>A touch swipe action (the row-swipe belt owns the capsule colour).</summary>
    public static SwipeAction ToSwipeAction(this AppAction action, in ActionContext ctx, Action? after = null)
    {
        var c = ctx;
        var run = action.Execute;
        bool on = action.CheckedFor(in c);
        return new SwipeAction(ActionIcons.Resolve(action.IconKey, on), action.Label(c))
        {
            OnInvoked = () => { run(c); after?.Invoke(); },
        };
    }

    /// <summary>A descriptor's icon (never a raw glyph — the checked/unchecked variants stay paired).</summary>
    public static IconRef Icon(this ActionDescriptor descriptor, bool isChecked = false)
        => ActionIcons.Resolve(descriptor.IconKey, isChecked);

    /// <summary>A descriptor's display label. A missing key renders loudly as "[key]" by design.</summary>
    public static string Label(this ActionDescriptor descriptor) => Loc.Get(descriptor.LabelLocKey);

    /// <summary>A BOUND action as a menu row: visible-but-disabled when it cannot run (the reason lives in the bound
    /// row's caption, not in a menu), checked when it is a toggle that is on, and it invokes through the ONE
    /// <see cref="Actions.Execute"/> path, so the confirmation gate cannot be routed around.</summary>
    public static MenuFlyoutItem ToMenuItem(this ActionDescriptor descriptor, ActionServices services, in ActionBinding binding)
    {
        var d = descriptor;
        var s = services;
        var b = binding;
        bool enabled = Actions.Resolve(d, s, in b).Available;
        Action invoke = () => Actions.Execute(d, s, in b);
        if (d.IsChecked is not null)
        {
            bool on = Actions.Checked(d, s, in b);
            return MenuFlyoutItem.Toggle(d.Label(), on, invoke, d.Icon(on), enabled);
        }
        return new MenuFlyoutItem(d.Label(), d.Icon(), enabled, invoke);
    }
}

public static partial class Actions
{
    /// <summary>THE app's one reference-stable seam bag (<see cref="ActionServices"/>'s own contract: provided once,
    /// never swapped, its delegates refreshed in place). The entity files fill the verbs, owner J the pin pair, and the
    /// shell's overlay layer (<c>+Shell.Overlays.UI.cs</c>) the confirm pair, the clipboard, the external opener and the
    /// UI-thread post — because that layer is the one place inside the overlay host that holds all four.</summary>
    public static ActionServices Services { get; } = new();

    // ══ 3. THE MENU VOCABULARY ══════════════════════════════════════════════════════════════════════════════════════

    public static class Menu
    {
        public static MenuFlyoutItem Separator => MenuFlyoutItem.Separator;

        // ── the header tile ─────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The identity strip above a context menu: a tile (`Menu.Context` draws it: a rounded square, or a circle for an
        /// artist), a title and a subtitle. <paramref name="leading"/> replaces the art when the caller has its own (the Liked Songs
        /// treatment); a null url and no leading element draw no tile at all. 0.3 subtitles are plain text by
        /// construction — there is no HTML flattening step because no producer builds markup any more.</summary>
        public static ContextMenuHeader Header(string? artUrl, string title, string? subtitle, bool circular = false,
                                               Element? leading = null)
        {
            Element? tile = leading ?? (artUrl is { Length: > 0 }
                ? ViewSlots.View(ViewKeys.MenuContext, new ContextMenuTileProps(artUrl, circular))
                : null);
            return new ContextMenuHeader(tile, title, subtitle);
        }

        /// <summary>The multi-selection header: "{n} songs selected" over "{first title}  +{n−1} more" (two spaces).</summary>
        public static ContextMenuHeader SelectionHeader(string? artUrl, int count, string firstTitle)
            => Header(artUrl, Strings.Menu.SongsSelected(count),
                count > 1 ? firstTitle + "  " + Strings.Menu.MoreCount(count - 1) : firstTitle);

        /// <summary>The kind word a card header falls back to when it has no subtitle of its own.</summary>
        public static string KindWord(TargetKind kind) => kind switch
        {
            TargetKind.Album => Loc.Get(Strings.Menu.KindAlbum),
            TargetKind.Artist => Loc.Get(Strings.Menu.KindArtist),
            TargetKind.Playlist => Loc.Get(Strings.Menu.KindPlaylist),
            _ => "",
        };

        // ── registered verbs ────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>A registered verb as a row, or null while its owning wave has not registered it — the row is then
        /// ABSENT rather than a promise that does nothing.</summary>
        public static MenuFlyoutItem? Row(ActionId id, in ActionContext ctx, Action? after = null)
            => AppActions.Find(id) is { } action ? action.ToMenuItem(in ctx, after) : null;

        /// <summary>A registered verb as a strip command, or null when unregistered.</summary>
        public static AppBarCommand? Command(ActionId id, in ActionContext ctx, Action? after = null)
            => AppActions.Find(id) is { } action ? action.ToBarCommand(in ctx, after) : null;

        /// <summary>Append the registered verbs, in the order given, skipping any not yet registered. <paramref name="after"/> runs after each.</summary>
        public static void AddRows(List<MenuFlyoutItem> rows, in ActionContext ctx, ReadOnlySpan<ActionId> ids, Action? after = null)
        {
            for (int i = 0; i < ids.Length; i++)
                if (AppActions.Find(ids[i]) is { } action) rows.Add(action.ToMenuItem(in ctx, after));
        }

        /// <summary>The labeled command strip (the Win11 Explorer body) over the given verbs, in order.</summary>
        public static AppBarCommand[] Strip(in ActionContext ctx, ReadOnlySpan<ActionId> ids)
        {
            var strip = new List<AppBarCommand>(ids.Length);
            for (int i = 0; i < ids.Length; i++)
                if (AppActions.Find(ids[i]) is { } action) strip.Add(action.ToBarCommand(in ctx));
            return strip.ToArray();
        }

        // ── grouping ────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Open a new group: a separator in front of <paramref name="lead"/> only when there are rows above and
        /// the last is not already one; nothing at all when the group is empty on this row.</summary>
        public static void Group(List<MenuFlyoutItem> rows, MenuFlyoutItem? lead)
        {
            if (lead is not { } row) return;
            OpenGroup(rows);
            rows.Add(row);
        }

        /// <summary>A separator iff the grammar needs one here.</summary>
        public static void OpenGroup(List<MenuFlyoutItem> rows)
        {
            if (MenuRules.NeedsSeparator(rows.Count, rows.Count > 0 && rows[^1].IsSeparator)) rows.Add(Separator);
        }

        /// <summary>A named submenu whose icon is a semantic key.</summary>
        public static MenuFlyoutItem SubMenu(string title, IReadOnlyList<MenuFlyoutItem> items, string iconKey,
                                             bool enabled = true)
            => MenuFlyoutItem.SubMenu(title, items, ActionIcons.Resolve(iconKey), enabled);

        // ── Share ▸ ─────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The app-wide Share submenu: Copy link(s) always; Copy Spotify URI and Open in Spotify Web only for ONE
        /// shareable Spotify entity (a multi-selection collapses to "Copy links (n)"). Null while the copy-link verb is
        /// unregistered.</summary>
        public static MenuFlyoutItem? Share(in ActionContext ctx)
        {
            if (Row(ActionId.CopyLink, in ctx) is not { } copy) return null;
            var items = new List<MenuFlyoutItem>(3) { copy };
            if (MenuRules.SingleShareableUri(ctx.Target).IsValid)
            {
                if (Row(ActionId.CopySpotifyUri, in ctx) is { } uri) items.Add(uri);
                if (Row(ActionId.OpenInSpotifyWeb, in ctx) is { } web) items.Add(web);
            }
            return SubMenu(Loc.Get(Strings.Menu.Share), items, ActionIcons.Share);
        }

        // ── the ONE playlist-deposit submenu ────────────────────────────────────────────────────────────────────────

        /// <summary>One playlist a deposit can land in.</summary>
        public readonly record struct DepositTarget(EntityUri Uri, string Name);

        /// <summary>THE deposit submenu behind Add to playlist (tracks), Add to playlist (container) and Move to
        /// playlist: "New playlist" → up to <see cref="MenuRules.MaxInlinePlaylists"/> playlists in the caller's order
        /// (most-recently-filed first, eligibility already filtered, the source already excluded) → separator →
        /// "More playlists…". Only what a pick DOES differs, so only that is a parameter. The submenu is DISABLED, not
        /// absent, when nothing can be added; "More playlists…" additionally needs somewhere to open the picker.</summary>
        public static MenuFlyoutItem Deposit(string title, IconRef icon, bool canAdd, IReadOnlyList<DepositTarget> ordered,
                                             Action<DepositTarget> deposit, Action createAndDeposit, Action? morePlaylists)
        {
            int inline = MenuRules.InlineCount(ordered.Count);
            var items = new List<MenuFlyoutItem>(inline + 3)
            {
                new(Loc.Get(Strings.Detail.NewPlaylist), ActionIcons.Resolve(ActionIcons.Add), canAdd, createAndDeposit),
            };
            for (int i = 0; i < inline; i++)
            {
                var target = ordered[i];   // fresh capture per row — each deposits into its OWN playlist
                items.Add(new MenuFlyoutItem(target.Name, default, canAdd, () => deposit(target)) { Literal = true });
            }
            items.Add(Separator);
            items.Add(new MenuFlyoutItem(Loc.Get(Strings.Menu.MorePlaylists), default,
                canAdd && morePlaylists is not null, morePlaylists));
            return MenuFlyoutItem.SubMenu(title, items, icon, enabled: canAdd);
        }

        // ── Organize ▸ / the pin pair ───────────────────────────────────────────────────────────────────────────────

        /// <summary><b>Organize ▸</b> — every verb that changes where a sidebar row LIVES in its list: the pane's positional moves,
        /// then "Move out of {parent}". The pin pair is NOT in it: "Pin to sidebar / Unpin" is a top-level row (tuned item S5).
        /// Null when none apply, so the row is absent rather than an empty cascade.</summary>
        public static MenuFlyoutItem? Organize(IReadOnlyList<MenuFlyoutItem>? moves, MenuFlyoutItem? moveOut)
        {
            var items = new List<MenuFlyoutItem>(5);
            if (moves is { Count: > 0 })
                for (int i = 0; i < moves.Count; i++) items.Add(moves[i]);
            if (moveOut is { } lift) items.Add(lift);
            return items.Count == 0 ? null : SubMenu(Loc.Get(Strings.Menu.Organize), items, ActionIcons.Folder);
        }

        /// <summary>"Move out of {parent}". The caller passes an already-clipped parent name (the sidebar's
        /// <c>MenuLabel.Clip</c>), so a long folder name cannot widen the whole flyout.</summary>
        public static MenuFlyoutItem MoveOutOf(string clippedParentName, bool enabled, Action onClick)
            => new(Strings.Menu.MoveOutOf(clippedParentName), ActionIcons.Resolve(ActionIcons.Folder), enabled, onClick);

        /// <summary>Move up / Move down, each present only when its closure is.</summary>
        public static void AddMoveRows(List<MenuFlyoutItem> rows, Action? moveUp, Action? moveDown)
        {
            if (moveUp is not null)
                rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Menu.MoveUp), Icons.ChevronUp, true, moveUp));
            if (moveDown is not null)
                rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Menu.MoveDown), Icons.ChevronDown, true, moveDown));
        }

        /// <summary>The pin pair — ABSOLUTE state, not a toggle: exactly one of "Pin to sidebar" / "Unpin from sidebar",
        /// as Spotify's own menu shows it. Whether a pin row appears at all is <c>PinRowRule</c>'s (owner J).</summary>
        public static MenuFlyoutItem Pin(bool pinned, Action pin, Action unpin)
            => pinned
                ? new MenuFlyoutItem(Loc.Get(Strings.Sidebar.Pin.Unpin), ActionIcons.Resolve(ActionIcons.Unpin), true, unpin)
                : new MenuFlyoutItem(Loc.Get(Strings.Sidebar.Pin.PinTo), ActionIcons.Resolve(ActionIcons.Pin), true, pin);

        // ── Go to artists ▸ ─────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>One artist a menu can navigate to (callers filter out name-only artists first — a uri-less artist
        /// has nowhere to go).</summary>
        public readonly record struct ArtistLink(string Name, Shell.Route Route);

        /// <summary>"Go to artist" for ONE named artist (a secondary the primary-artist verb cannot express).</summary>
        public static MenuFlyoutItem GoToArtist(in ArtistLink artist, Action<Shell.Route>? go)
        {
            var route = artist.Route;
            return new MenuFlyoutItem(Loc.Get(Strings.Detail.GoToArtist), ActionIcons.Resolve(ActionIcons.Artist),
                go is not null, () => go?.Invoke(route));
        }

        /// <summary>"Go to artists ▸" — one plain row per artist, in billing order.</summary>
        public static MenuFlyoutItem GoToArtists(IReadOnlyList<ArtistLink> artists, Action<Shell.Route>? go)
        {
            var items = new MenuFlyoutItem[artists.Count];
            for (int i = 0; i < artists.Count; i++)
            {
                var route = artists[i].Route;
                items[i] = new MenuFlyoutItem(artists[i].Name, default, go is not null, () => go?.Invoke(route)) { Literal = true };
            }
            return SubMenu(Loc.Get(Strings.Menu.GoToArtists), items, ActionIcons.Artist);
        }

        // ── layout extras ───────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>A surface's per-row LAYOUT verbs, split by where the grammar puts them: <see cref="Organize"/> are
        /// positional (they fold INTO an arm's Organize ▸), <see cref="Trailing"/> is the document-level Remove that stays
        /// at the bottom. An arm with no Organize submenu takes <see cref="Flat"/>.</summary>
        public readonly record struct Extras(IReadOnlyList<MenuFlyoutItem>? Organize = null,
                                             IReadOnlyList<MenuFlyoutItem>? Trailing = null)
        {
            public bool IsEmpty => (Organize is null || Organize.Count == 0) && (Trailing is null || Trailing.Count == 0);

            /// <summary>Both groups as one list, positional verbs first; the one non-empty group is returned unwrapped.</summary>
            public IReadOnlyList<MenuFlyoutItem>? Flat()
            {
                if (Trailing is not { Count: > 0 }) return Organize;
                if (Organize is not { Count: > 0 }) return Trailing;
                var all = new List<MenuFlyoutItem>(Organize.Count + Trailing.Count);
                for (int i = 0; i < Organize.Count; i++) all.Add(Organize[i]);
                for (int i = 0; i < Trailing.Count; i++) all.Add(Trailing[i]);
                return all;
            }
        }

        /// <summary>Splice extras after the entity verbs and IN FRONT of a trailing destructive block. A layout-only
        /// menu (no entity verbs) is just the extras; null or empty extras leave the menu unchanged — including a null
        /// menu, which still opens nothing.</summary>
        public static ContextMenuModel? WithLayoutExtras(ContextMenuModel? menu, IReadOnlyList<MenuFlyoutItem>? extras)
        {
            if (extras is not { Count: > 0 }) return menu;
            if (menu is not { } present)
            {
                var only = new List<MenuFlyoutItem>(extras.Count);
                for (int i = 0; i < extras.Count; i++) only.Add(extras[i]);
                return new ContextMenuModel(only);
            }
            var rows = new List<MenuFlyoutItem>(present.Rows.Count + extras.Count + 1);
            for (int i = 0; i < present.Rows.Count; i++) rows.Add(present.Rows[i]);
            int at = MenuRules.ExtrasInsertIndex(rows.Count, rows.Count >= 2 && rows[^2].IsSeparator);
            if (MenuRules.NeedsSeparator(at, at > 0 && rows[at - 1].IsSeparator)) rows.Insert(at++, Separator);
            for (int i = 0; i < extras.Count; i++) rows.Insert(at++, extras[i]);
            return present with { Rows = rows };
        }
    }

    // ══ 5. THE DESTINATION PICKER (a row-commit ContentDialog) ═════════════════════════════════════════════════════
    //
    // "More playlists…" and "Move to folder…" are the same dialog: a context-menu verb whose menu is GONE by invoke time,
    // so there is no anchor to place a flyout against. The dialog carries only Cancel (the default button, so Enter
    // cancels) and a ROW is the only affirmative action — a click commits and closes in one gesture.

    /// <summary>One row of a destination picker.</summary>
    /// <param name="Key">Stable identity (the row's Key and what the caller receives back).</param>
    /// <param name="Label">The row's text — also what the live filter matches.</param>
    /// <param name="Subtitle">A second line (12 TextSecondary), e.g. "Collaborator".</param>
    /// <param name="Glyph">An 18-DIP leading glyph (Top level, a folder), or null.</param>
    /// <param name="ArtUrl">A 40-DIP r6 cover (a playlist row, 44 tall), or null.</param>
    /// <param name="Depth">Tree indent: 12 DIP per level (the sidebar tree's own step).</param>
    /// <param name="Pinned">Never filtered away (Top level, New playlist).</param>
    /// <param name="Plated">Draw the glyph on a 40-DIP subtle plate (the "New playlist" row).</param>
    public readonly record struct PickerItem(string Key, string Label, string? Subtitle = null, string? Glyph = null,
                                             string? ArtUrl = null, int Depth = 0, bool Pinned = false, bool Plated = false);

    /// <summary>A destination picker, fully described at OPEN time (every field is an open-time constant, so freezing it
    /// at mount is the contract, not the trap).</summary>
    public sealed record PickerSpec(string Title, IReadOnlyList<PickerItem> Items, Action<PickerItem> Pick)
    {
        /// <summary>The one line of guidance naming WHAT is moving (13 TextSecondary, ≤ 2 lines).</summary>
        public string? Body { get; init; }
        public string Placeholder { get; init; } = "";
        /// <summary>The filtered-empty line (44 DIP, 13 TextSecondary).</summary>
        public string EmptyText { get; init; } = "";
        /// <summary>Null ⇒ the engine's own 320 floor — what both 0.2.9 pickers painted (ch 25 §9 trap: do not "fix" it
        /// into a wider rung).</summary>
        public float? DialogWidth { get; init; }
        /// <summary>The panel's inner padding (the playlist picker carried 8, the folder picker 0).</summary>
        public float PanelPadding { get; init; }
    }

    /// <summary>Open a destination picker. Returns null (and opens nothing) with no overlay host or no rows — an empty
    /// picker is a worse answer than a verb the menu did not offer.</summary>
    public static OverlayHandle? OpenPicker(IOverlayService? overlay, PickerSpec spec)
    {
        if (overlay is null || spec.Items.Count == 0) return null;
        OverlayHandle? handle = null;
        var pick = spec.Pick;
        handle = ContentDialog.Show(overlay, d =>
        {
            d.Title = spec.Title;
            d.PrimaryText = "";                       // "" HIDES the primary; null would show a stray localized "OK"
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            d.DefaultButton = ContentDialog.DefaultBtn.Close;
            OverlayFit.Dialog(d, spec.DialogWidth);
            d.Content = Embed.Comp(() => new DestinationPicker(spec, item => { pick(item); handle?.Close(); }));
        });
        return handle;
    }

    /// <summary>The picker's host: a live filter over the FROZEN row list (a pinned row is never filtered away). The panel itself —
    /// guidance, the filter field, the rows — is `Dialog.FolderPicker`.</summary>
    [CoreHost]
    sealed class DestinationPicker(PickerSpec spec, Action<PickerItem> commit) : Component
    {
        public override Element Render()
        {
            var query = UseSignal("");
            string q = query.Value;

            var rows = new List<PickerItem>(spec.Items.Count);
            for (int i = 0; i < spec.Items.Count; i++)
            {
                var item = spec.Items[i];
                if (PickRules.Matches(q, item.Label, item.Pinned)) rows.Add(item);
            }

            return ViewSlots.View(ViewKeys.DialogFolderPicker, new DestinationPickerProps
            {
                Body = spec.Body,
                Placeholder = spec.Placeholder,
                EmptyText = spec.EmptyText,
                PanelPadding = spec.PanelPadding,
                Query = () => query,
                Rows = rows,
                Commit = commit,
            });
        }
    }

    // ══ 13. THE NOW-PLAYING MENU SEAM (G-195) ══════════════════════════════════════════════════════════════════════════
    //
    // The stage's identity strip and the player bar's title cluster share ONE right-click menu — both call
    // `Stage.NowPlayingMenu` (`Shell/Stage.UI.cs`, Classic's `ClassicPlayerBar.cs`), asked at OPEN time. This file
    // owns the SEAM, not a composition: what it installs is the REAL track grammar (`Entities/Track.Menu.cs`), so the
    // bar's menu IS the row's menu — the transport strip, Add to playlist ▸ / Move ▸, the navigation rows, Share ▸,
    // View credits, Go to song radio and Video ▸. The thin eight-row duplicate that stood here until owner M's
    // grammar landed (Wave 4.5) is gone with it: every row it had, `Track.Menu` has, and it was missing the one verb
    // a now-playing right-click most obviously wants — Video ▸, the attach/replace/detach of a local file for the
    // track that is playing RIGHT NOW (ch 01 GAP 7, G-220).
    //
    // TWO OPTIONS, and the second is the only thing a static seam cannot resolve for itself:
    //   · `ShowGoToAlbum: true` — the bar belongs to no page, so both container rows belong (the album page is the
    //     one that passes false, ch 01 §6.4 row 3b);
    //   · `PickerOverlay` — the picker's overlay host comes from `UseContext(Overlay.Service)` inside a COMPONENT, and
    //     the seam is a `Func<ContextMenuModel?>` with no such context (the call sites hold an overlay but hand it to
    //     `WithContextMenu`, not to the factory). It uses the ambient overlay the last mounted page published —
    //     `Track.DrawerOverlay`, the same fallback `Playlist.Page`'s `ActionOverlay` takes — and with none the
    //     "More playlists…" row is simply disabled while the deposit submenu itself still works (`Track.Menu.cs`).

    /// <summary>Install the shell seam this file owns: the now-playing right-click, composed by the track grammar over
    /// the current playable. Null while nothing is playing or the playable is not a track (an episode's menu is the
    /// show grammar's). Called once by the composition root (<see cref="Shell.InstallUi"/>).</summary>
    public static void InstallUi() => Stage.NowPlayingMenu = static () =>
    {
        var r = Playback.Current.Peek();
        if (r.IsNone || r.Kind != EntityKind.Track) return null;
        var track = new Track(r.Slot);
        if (!track.IsValid) return null;
        var options = new Track.MenuOptions(ShowGoToAlbum: true, PickerOverlay: Track.DrawerOverlay, ShowPinHome: true);
        return Modules.IsRadioPlayable(track.Uri.Text) ? RadioNowPlayingMenu(track, options) : Track.Menu([track], in options);
    };

    static ContextMenuModel RadioNowPlayingMenu(Track stream, in Track.MenuOptions options)
    {
        var song = Modules.RadioSongFor(stream.Uri.Text);
        var route = Shell.LinkFor(stream, Shell.LinkSlot.Art);
        if (route.IsNone) route = new Shell.Route(Shell.RouteKind.LiveRadio);
        var station = new MenuFlyoutItem(Loc.Get(Strings.LiveRadio.Station), ActionIcons.Resolve(ActionIcons.Radio),
            true, () => Shell.GoTo(route));

        string? art = song?.ArtworkUrl ?? Controls.ArtUrl(stream.ImageId);
        if (song?.MatchedTrack is not { IsValid: true } track || Track.Menu([track], in options) is not { } menu)
            return new ContextMenuModel([station], Menu.Header(art, song?.Title ?? stream.Title, song?.Artist ?? song?.StationName));

        var primary = menu.Primary.ToArray();
        if (primary.Length > 0)
            primary[0] = primary[0] with { Label = Loc.Get(Strings.Sidebar.Item.PlayTrack) };
        return menu with
        {
            Primary = primary,
            Rows = [.. menu.Rows, Menu.Separator, station],
            Header = Menu.Header(art, track.Title, menu.Header?.Subtitle ?? song?.Artist),
        };
    }
}
