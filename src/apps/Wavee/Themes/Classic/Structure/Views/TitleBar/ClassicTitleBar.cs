// ── Themes/Classic/Structure/Views/TitleBar/ClassicTitleBar.cs — Classic's `Shell.TitleBar` (themes plan 6.1, T4b) ─────────────
//
// From `Shell.UI.cs`: `ChromeRow`, `TabsIsland`, `BuildTabStrip`, `CaptionLeadingIsland`, `TrailingIsland`, `ChromeButton`,
// `AuthChip`, `PinButton`, `NavHistoryButton` and `BellButton`. The core owns the allocation of the row (`Shell.Chrome`, the pressure
// allocator that takes `ChromePolicy`), the tab workspace's items and verbs, the auth fold, the history stacks and the pin; it hands
// this template one frozen props record (`ShellTitleBarProps`). The elements, keys, transitions and bound channels are what the shell
// built before the move, so Classic renders and behaves as it always did.
//
//   ONE 48-DIP engine TitleBar in merged mode:
//     [pane toggle][tabs island: back · forward · text-first tab strip][drag band][CENTRE: the omnibar field][drag band]
//     [trailing island: downloads · identity chip · bell · friends · pin][48 drag strip][caption-leading: the search icon][min/max/close]
//
//   PER WINDOW TIER (TC1, board C-TitleBar) the core allocates the row by the structure's tier budget (`ClassicPolicies.Chrome`):
//   at Compact the tab strip folds into ONE tab-count button that opens the open tabs as a menu (≡, Back, the search icon, the
//   count; the account chip lives in the drawer's account row, TC2), at Huge the search seats up to 480 and the tabs grow to 240;
//   forward hides below 520 at every tier.
//
//   No theme toggle (tuned F13): light and dark live in Settings › App mode and the profile menu, and its width left the budget.
//
//   The drag regions and the three caption buttons are the engine control's: it reports the interactive islands as Client regions
//   (first match wins), the caption buttons as HTMIN / HTMAX / HTCLOSE and the whole bar as the Caption catch-all to the Win32 hit
//   test. The island builders below run INSIDE the bar's render (no hooks there; hook-owned behaviour lives in the child
//   components), and `ContentVersion` is the bar's memo key: every term an island reads is folded into it by the core, so an island
//   that changes size or shape re-pushes the regions in the same frame (dead drag space otherwise).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's merged title bar.</summary>
internal static class ClassicTitleBar
{
    /// <summary>The registered template of <see cref="ViewKeys.ShellTitleBar"/>.</summary>
    public static Element Template(ShellTitleBarProps props, in ViewContext ctx)
    {
        // The row's spacers follow the window tier (a live reader: the bar renders once, the thunk re-renders it on a crossing).
        var tiers = ctx.TierReader();
        return Embed.Comp(() => Bar(props, tiers));
    }

    private static TitleBar Bar(ShellTitleBarProps props, Func<TierFacts> tiers)
    {
        var bar = new TitleBar
        {
            IconGlyph = "", ShowBackButton = false, ShowCaptionButtons = true,
            ShowPaneToggle = true, OnPaneToggle = props.OnPaneToggle,
            PaneToggleEnabledSignal = props.PaneToggleEnabled, PaneToggleToolTip = props.PaneToggleTip,
            ShowRailBaseline = false,          // the seam below is the content region's own stroke
            Tabs = () => TabsIsland(props), TabsVersion = props.TabsVersion,
            TabsElasticLane = true,
            TabsFill = static () => true,
            TabsHugClientRegion = true,
            Trailing = () => TrailingIsland(props), CaptionLeading = () => CaptionLeadingIsland(props),
            ContentVersion = props.ContentVersion,
            RowSpacing = () => ClassicChromeLayout.SpacingFor(tiers().Window),
        };
        bar.CenterContent = _ => CenterIsland(props);
        return bar;
    }

    // ── the strip instance ───────────────────────────────────────────────────────────────────────────────────────────

    private static readonly RootState<TabStrip?> s_stripState = new("Shell.TabStrip");
    /// <summary>The mounted tab strip (root-lifetime: the new root's strip is a new instance). The tabs island pokes its "+" slot
    /// from the allocation.</summary>
    private static TabStrip? s_strip { get => s_stripState.Value; set => s_stripState.Value = value; }

    // ── the metrics ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The island-button footprint: 40×44, the bar's own nav metric. A property: the default style captures theme brushes.</summary>
    private static IconButton.Style ChromeButtonStyle
        => IconButton.DefaultStyle with { Size = ClassicChromeLayout.ButtonSize, Height = ClassicChromeLayout.ButtonHeight };

    // ── the centre column ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The bar's flexible centre column: the field in Field mode, nothing in Icon mode (the icon sits in the
    /// caption-leading island).
    /// <para>This is the ONE mount/unmount decision for the field, and it reads the same search form the allocator used to decide
    /// the FORM (the form-vs-width split, #88), never a width. It is, however, only re-evaluated when the engine's
    /// <c>TitleBar</c> re-invokes the bar's centre content, which is gated on <c>ContentVersion</c>, not on every allocation publish;
    /// a mode flip can therefore be visible to the already-mounted field's own <c>Render()</c> a frame before it reaches here. That
    /// is why the field asks only for a FIELD width (<see cref="ShellSearchProps.FieldWidth"/>) and never for "whichever form is
    /// current": the still-mounted field can never be laid out at the icon's 44.</para></summary>
    private static Element CenterIsland(ShellTitleBarProps props)
        => props.Layout().Search == SearchForm.Field
            ? ViewSlots.View(ViewKeys.ShellSearch, props.Search with { Form = SearchForm.Field }) with { Key = "chrome-search-host" }
            : new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };

    // ── the tabs island ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The title bar reserves the lane. The occupied part hugs the tabs and carries the client hit region.</summary>
    private static Element TabsIsland(ShellTitleBarProps props)
    {
        var l = props.Layout();
        var kids = new List<Element>(3);
        if (l.ShowBack)
        {
            kids.Add(Embed.Comp(() => new NavHistoryButton(props, forward: false)) with { Key = "chrome-back" });
        }
        if (l.ShowForward)
        {
            kids.Add(Embed.Comp(() => new NavHistoryButton(props, forward: true)) with { Key = "chrome-forward" });
        }
        if (l.TabCount)
        {
            // Compact: the open tabs are one count button (its menu switches tabs); the strip is not mounted. Where the row cannot seat it whole beside the
            // search and the captions it drops whole (as Back does) instead of clipping (TC2); with the Compact spacers that is below Classic's 300 floor.
            if (!l.TabsHidden) kids.Add(Embed.Comp(() => new TabCountButton(props)) with { Key = "chrome-tab-count" });
        }
        else
        {
            if (s_strip is { } strip)
            {
                strip.IsAddTabButtonVisible = l.ShowNewTab;
                strip.MaxTabWidth = TabMaxWidth(l);   // the tier's cap (Huge grows tabs to 240)
            }
            kids.Add(Embed.Comp(() => BuildTabStrip(props)) with { Key = "chrome-tab-strip" });
        }
        return new BoxEl
        {
            Key = "chrome-tabs-lane",
            DropTarget = props.NewTabDrop,   // the tab lane: what is dropped on it opens in a new tab
            Direction = 0, AlignItems = FlexAlign.Center, Height = TitleBar.ExpandedHeight, MinWidth = 0f,
            Shrink = 1f, ClipToBounds = true, Children = kids.ToArray(),
        };
    }

    /// <summary>The widest a tab grows: the allocation's tier cap, the base budget's where the allocation carries none.</summary>
    private static float TabMaxWidth(in ChromeRowState l) => l.TabMaxWidth > 0f ? l.TabMaxWidth : ShellPolicy.Now.Chrome.Budget.TabMaxW;

    private static TabStrip BuildTabStrip(ShellTitleBarProps props)
    {
        var strip = new TabStrip
        {
            // Text-first tabs pair the selected label with its own underline.
            Appearance = TabStripAppearance.Text,
            OverflowMode = TabStripOverflowMode.Scroll,
            TextFontSize = ClassicChromeLayout.TabTextSize,
            TabWidthMotion = ClassicChromeLayout.TabWidthMotion,
            IsAddTabButtonVisible = props.PeekLayout().ShowNewTab,
            AddButtonVisibility = TabStripAddButtonVisibility.Always,
            OnAddTabButtonClick = () => { props.OnNewTab(); return null; },
            IndicatorFill = Prop.Of(static () => Tok.AccentDefault),
            MinTabWidth = ShellPolicy.Now.Chrome.Budget.TabMinW,
            MaxTabWidth = TabMaxWidth(props.PeekLayout()),
            ItemsSource = props.TabItems,
            ItemsVersion = props.TabItemsVersion,
            // CONTRACT: the strip WRITES this cell before raising OnSelectionChanged, so it is never evidence of a change —
            // ActivateTab asks the workspace, and the host re-asserts the cell from the model afterwards.
            SelectedIndex = props.TabSelection(),
            OnSelectionChanged = props.OnActivateTab,
            OnTabCloseRequested = props.OnCloseTab,
        };
        s_strip = strip;   // the factory runs once per mount, so the newest instance IS the mounted one
        return strip;
    }

    // ── the caption-leading and trailing islands ─────────────────────────────────────────────────────────────────────

    private static Element ChromeButton(string glyph, Action onClick, string tooltip, string key)
        => ToolTip.Wrap(IconButton.Create(glyph, onClick, ChromeButtonStyle) with { Key = key, Margin = ClassicChromeLayout.ButtonMargin }, tooltip);

    /// <summary>The magnifier in the icon form; nothing otherwise.</summary>
    private static Element CaptionLeadingIsland(ShellTitleBarProps props)
        => new BoxEl
        {
            Direction = 0, Height = TitleBar.ExpandedHeight, Shrink = 0f, AlignItems = FlexAlign.Center,
            Children = props.Layout().Search == SearchForm.Icon ? [SearchFlyoutButton(props)] : [],
        };

    private static Element SearchFlyoutButton(ShellTitleBarProps props)
        => ViewSlots.View(ViewKeys.ShellSearch, props.Search with { Form = SearchForm.Icon }) with { Key = "chrome-search-button-host" };

    private static Element TrailingIsland(ShellTitleBarProps props)
    {
        var l = props.Layout();
        // The downloads indicator (visuals concept 4b) leads the right group on every route, left of the profile: where the account lives in
        // the drawer (Compact) it stands alone. The allocator charges its nav button at every stage, so it never moves the row.
        Element? downloads = DownloadsSlot(props);
        if (!l.ShowTrailing)
            return downloads is null
                ? new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false }
                : new BoxEl { Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Height = TitleBar.ExpandedHeight, Children = [downloads] };
        var kids = new List<Element>(6);
        if (downloads is not null) kids.Add(downloads);
        kids.Add(AuthChip(props, l.Chip));
        // The ONE "actions in row" stage: bell, friends, pin and full screen enter together (the budget's RowActions). Below it they
        // fold into the profile menu (pin simply drops, the tab menu still offers it; full screen stays in the player bar's menus).
        // Full screen is the island's last: a window-level verb, it sits right beside the caption's minimise (the owner, 2026-11-10).
        if (l.ShowActions)
        {
            kids.Add(Embed.Comp(() => new BellButton(props)) with { Key = "chrome-bell" });
            kids.Add(ChromeButton(Icons.Friends, props.ToggleFriends, Loc.Get(Strings.Shell.Friends), "chrome-friends"));
            kids.Add(PinButton(props));
            if (props.OpenFullScreen is not null) kids.Add(Embed.Comp(() => new FullScreenButton(props)) with { Key = "chrome-fullscreen-host" });
        }
        return new BoxEl
        {
            Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Height = TitleBar.ExpandedHeight,
            Children = kids.ToArray(),
        };
    }

    /// <summary>The downloads indicator's square in a nav button's slot (the budget's width, so the tree is the row the allocator priced), or
    /// null on a host that offers none.</summary>
    private static Element? DownloadsSlot(ShellTitleBarProps props)
        => props.Downloads is not { } indicator ? null : new BoxEl
        {
            Key = "chrome-downloads", Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Shrink = 0f,
            Width = ShellPolicy.Now.Chrome.Budget.NavButtonW, Height = TitleBar.ExpandedHeight,
            Children = [indicator(DownloadsIndicatorForm.Button)],
        };

    /// <summary>The identity form from the AUTH FOLD, never raw session status: a silent resume behind the cache-first
    /// shell is Connecting, and an actionable "Sign in" there would race it (ch 18 W17).
    /// <para>The form comes from the RESOLVED row (<c>ChromeRowState.Chip</c>), not from the session directly, for the same
    /// reason <see cref="PinButton"/> reserves its 44 DIP unconditionally: the element tree must never be a form the
    /// budget did not price. The allocator reads the same fold, so the two can only ever agree. (#88)</para></summary>
    private static Element AuthChip(ShellTitleBarProps props, ChromeChipForm chip) => chip switch
    {
        ChromeChipForm.Profile => props.ProfileChip() with { Key = "chrome-profile" },
        ChromeChipForm.Connecting => new BoxEl
        {
            Key = "chrome-connecting", Height = ClassicChromeLayout.ChipHeight, AlignItems = FlexAlign.Center,
            Padding = ClassicChromeLayout.ConnectingChipPadding,
            Children = [Caption(Loc.Get(Strings.Shell.Connecting)).Secondary()],
        },
        // Offline = a credential is on disk but the resume failed: the verb is "try again", not "sign in".
        var form => Button.Accent(Loc.Get(form == ChromeChipForm.Reconnect ? Strings.Shell.Reconnect : Strings.Shell.SignIn),
            props.SignIn) with { Key = "chrome-sign-in" },
    };

    /// <summary>The direct Pin/Unpin for the destination on screen. Its 44 DIP are budgeted unconditionally (issue #88), so
    /// an unpinnable destination gets an invisible placeholder of the same width — the tree stays honest to the budget.</summary>
    private static Element PinButton(ShellTitleBarProps props)
    {
        var pin = props.Pin();
        var home = props.HomePin?.Invoke();
        if (pin is null && home is null)
            return new BoxEl
            {
                Key = "chrome-pin-placeholder", Width = ShellPolicy.Now.Chrome.Budget.NavButtonW, Height = TitleBar.ExpandedHeight,
                Shrink = 0f, HitTestVisible = false, Opacity = 0f,
            };
        if (home is null) return ChromeButton(pin!.Glyph, pin.Invoke, pin.Label, "chrome-pin");
        if (pin is null) return ChromeButton(home.Glyph, home.Invoke, home.Label, "chrome-pin");
        // Both Home and the sidebar can hold the destination (pinned Home, design 1.6): the one Pin opens the two toggles, Home first.
        return Embed.Comp(() => new PinMenuButton(props)) with { Key = "chrome-pin-host" };
    }

    /// <summary>The Pin that opens the two toggles ("Pin to Home" / "Unpin from Home", then the sidebar's), read at open.</summary>
    private sealed class PinMenuButton(ShellTitleBarProps props) : Component
    {
        public override Element Render()
        {
            var overlay = UseContext(Overlay.Service);
            var anchor = UseRef<NodeHandle>(default);
            var handle = UseRef<OverlayHandle?>(null);

            void Open()
            {
                if (handle.Value is { IsOpen: true } open) { open.Close(); return; }
                var rows = new List<MenuFlyoutItem>(2);
                if (props.HomePin?.Invoke() is { } h) rows.Add(new MenuFlyoutItem(h.Label, h.Glyph, true, h.Invoke));
                if (props.Pin() is { } p) rows.Add(new MenuFlyoutItem(p.Label, p.Glyph, true, p.Invoke));
                ToolTip.CloseOpen();
                var o = overlay.Open(() => anchor.Value, () => MenuFlyout.Create(rows, () => handle.Value?.Close()), FlyoutPlacement.BottomEdgeAlignedRight,
                    new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss));
                handle.Value = o;
                o.ClosedAction = () => handle.Value = null;
            }

            return ToolTip.Wrap(IconButton.Create(Icons.Pin, Open, ChromeButtonStyle)
                with { Key = "chrome-pin", Margin = ClassicChromeLayout.ButtonMargin, OnRealized = h => anchor.Value = h },
                Loc.Get(Strings.Theme.Classic.Home.Board.PinMenu));
        }
    }

    /// <summary>The Compact title bar's tab count (board C-TitleBar: "N tabs open, switch tabs"): a chrome button whose face is the open
    /// tab count in a small outlined box; a click opens the open tabs as a menu, the active one checked, and picking one switches to it.
    /// The menu is read at OPEN, never at mount.</summary>
    private sealed class TabCountButton(ShellTitleBarProps props) : Component
    {
        public override Element Render()
        {
            _ = props.TabsVersion();   // the count follows the workspace
            var overlay = UseContext(Overlay.Service);
            var anchor = UseRef<NodeHandle>(default);
            var handle = UseRef<OverlayHandle?>(null);
            int count = props.TabItems().Count;

            void Open()
            {
                if (handle.Value is { IsOpen: true } open) { open.Close(); return; }
                var tabs = props.TabItems();
                int selected = props.TabSelection().Peek();
                var rows = new MenuFlyoutItem[tabs.Count];
                for (int i = 0; i < rows.Length; i++)
                {
                    int index = i;
                    rows[i] = MenuFlyoutItem.RadioItem(tabs[i].Header, i == selected, () => props.OnActivateTab(index), tabs[i].Icon);
                }
                var h = overlay.Open(() => anchor.Value,
                    () => ViewSlots.View(ViewKeys.ShellHistoryMenu, new HistoryMenuProps { Items = rows, Close = () => handle.Value?.Close() }),
                    FlyoutPlacement.BottomEdgeAlignedLeft,
                    new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss) { ConstrainToRootBounds = false });
                handle.Value = h;
                h.ClosedAction = () => handle.Value = null;
            }

            var style = ChromeButtonStyle;
            var face = new BoxEl
            {
                MinWidth = ClassicChromeLayout.TabCountBox, Height = ClassicChromeLayout.TabCountBox, Padding = ClassicChromeLayout.TabCountPadding,
                Corners = CornerRadius4.All(ClassicChromeLayout.TabCountRadius), BorderWidth = ClassicChromeLayout.TabCountStroke,
                BorderColor = style.Foreground, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
                Children =
                [
                    new TextEl(FormatCache.Int(count))
                    {
                        Size = ClassicChromeLayout.TabCountTextSize, Weight = ClassicChromeLayout.TabCountWeight, Color = style.Foreground,
                    },
                ],
            };
            var button = IconButton.Create("", Open, style) with
            {
                Margin = ClassicChromeLayout.ButtonMargin, OnRealized = h => anchor.Value = h, Children = [face],
            };
            return ToolTip.Wrap(button, Loc.Format("shell.switchTabs", ("count", count)));
        }
    }

    /// <summary>Back or Forward: the primary on click, the history flyout on right-click / touch-hold.</summary>
    private sealed class NavHistoryButton(ShellTitleBarProps props, bool forward) : Component
    {
        public override Element Render()
        {
            bool canDo = (forward ? props.CanForward : props.CanBack)();
            var anchor = UseRef<NodeHandle>(default);
            var handle = UseRef<OverlayHandle?>(null);
            var overlay = UseContext(Overlay.Service);

            void OpenHistory(ContextRequestEventArgs _)
            {
                if (handle.Value is { IsOpen: true } open) { open.Close(); return; }
                var items = props.HistoryMenu(forward);   // read at OPEN, never at mount
                if (items.Count == 0) return;             // an empty stack opens nothing at all
                var h = overlay.Open(() => anchor.Value, () => ViewSlots.View(ViewKeys.ShellHistoryMenu, new HistoryMenuProps { Items = items, Close = () => handle.Value?.Close() }),
                    FlyoutPlacement.BottomEdgeAlignedLeft,
                    new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss) { ConstrainToRootBounds = false });
                handle.Value = h;
                h.ClosedAction = () => handle.Value = null;
            }

            return IconButton.Create(forward ? Icons.Forward : Icons.Back, forward ? props.GoForward : props.GoBack,
                    ChromeButtonStyle, isEnabled: canDo)
                with { Margin = ClassicChromeLayout.ButtonMargin, OnRealized = h => anchor.Value = h, OnContextRequested = OpenHistory };
        }
    }

    /// <summary>The trailing island's bell: the unread pill over the button's own box (never its footprint).</summary>
    /// <summary>The app's full screen (the stage): a window-level verb, so its button ends the island, beside the caption's minimise,
    /// in the regular full-screen glyph.</summary>
    private sealed class FullScreenButton(ShellTitleBarProps props) : Component
    {
        public override Element Render()
        {
            var begin = UseContext(SharedTransition.Begin);   // the art's flight is captured before the stage mounts (null headless)
            return ChromeButton(Icons.FullScreen, () => props.OpenFullScreen?.Invoke(begin), Loc.Get(Strings.Player.Fullscreen), "chrome-fullscreen");
        }
    }

    private sealed class BellButton(ShellTitleBarProps props) : Component
    {
        public override Element Render()
        {
            var overlay = UseContext(Overlay.Service);
            var anchor = UseRef<NodeHandle>(default);
            var handle = UseRef<OverlayHandle?>(null);
            // presentation mode (the Store shot): the account's unread count is account data, so no badge
            int unread = props.BellUnread();

            void Toggle() => props.ToggleNotifications(overlay, () => anchor.Value, handle);

            var style = ChromeButtonStyle;
            var button = IconButton.Create(Icons.Bell, Toggle, style) with { OnRealized = h => anchor.Value = h };
            float w = style.Size, hgt = style.Height ?? style.Size;
            BoxEl content = unread <= 0 ? button : new BoxEl
            {
                ZStack = true, Width = w, Height = hgt, Shrink = 0f,
                Children =
                [
                    button,
                    new BoxEl
                    {
                        Width = w, Height = hgt, Direction = 1, Justify = FlexJustify.Start, HitTestVisible = false,
                        Children = [new BoxEl { Direction = 0, Justify = FlexJustify.End, Children = [InfoBadge.Count(unread)] }],
                    },
                ],
            };
            return ToolTip.Wrap(content with { Margin = ClassicChromeLayout.ButtonMargin }, Loc.Get(Strings.Notifications.Title));
        }
    }
}
