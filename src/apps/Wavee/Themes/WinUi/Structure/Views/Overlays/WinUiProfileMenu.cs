// ── Themes/WinUi/Structure/Views/Overlays/WinUiProfileMenu.cs — WinUI's `Overlay.ProfileMenu` (themes plan 6.1, T11a) ───────
//
// The account flyout (ch 19 W4-W7), moved from `Shell.Overlays.UI.cs`: the header over stock WinUI menu rows. The header is a 40-DIP avatar
// beside the name (14/600) and a tier line (a 10-DIP star and the badge at 12, in the premium ink for Premium; an invisible 10-DIP spacer for
// Free, so both badges share one baseline); the email line is omitted (0.3 carries no email column, which is also what 0.2.9 did when it had
// none). An unknown identity keeps the header's height with quiet bars; an unknown tier hides its row rather than printing "Spotify Free"
// speculatively. The rows (which exist, their labels and what each does: every row closes the menu FIRST, then acts) are the core's.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Theming;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.WinUi;

/// <summary>Wavee WinUI's account menu.</summary>
internal static class WinUiProfileMenu
{
    /// <summary>The registered template of <see cref="ViewKeys.OverlayProfileMenu"/>.</summary>
    public static Element Template(ProfileMenuProps props, in ViewContext ctx)
    {
        // Never wider than the window less the band's margin (a 300-DIP window): the menu's own 304 otherwise.
        float width = WinUiOverlayTiers.For(ctx.Tier().Window).PanelWidth(WinUiOverlayRules.ProfileMenuWidth, ctx.Hooks.UseContextSignal(Viewport.Size).Value.Width);
        if (props.Parts is { } parts)
        {
            // MOCKUP: Friends only where the title bar has no home for it (Compact: no Friends button, no ⋯); Notifications never (the bell is in
            // the title bar at every WinUI tier).
            var bar = WinUiTiers.TitleBar(ctx.Tier().Window);
            bool friends = !bar.PinAndFriends && !bar.More;
            var appMode = ctx.Hooks.UseSignal(parts.AppMode);
            var privateOn = ctx.Hooks.UseSignal(parts.PrivateSession);
            return WinUiOverlayRules.MockDirection switch
            {
                1 => MockA(props, parts, friends, width),
                3 => MockC(props, parts, friends, width, appMode, privateOn),
                _ => MockB(props, parts, friends, width, appMode, privateOn),
            };
        }
        return new BoxEl
        {
            Direction = 1, MinWidth = width, MaxWidth = width,
            Padding = WinUiOverlayRules.ProfileMenuPadding,
            Children =
            [
                AccountHeader(props),
                new BoxEl { Height = 1f, Margin = WinUiOverlayRules.ProfileMenuDividerMargin, Fill = Tok.StrokeDividerDefault },
                MenuFlyout.Create(props.Items, props.Close, width, size: OverlayFit.MenuSize),
            ],
        };
    }

    // ══ MOCKUPS (design/account-flyout, never shipped) ══════════════════════════════════════════════════════════════════

    static float RowH => OverlayFit.MenuSize == ControlSize.Large ? ControlMetrics.For(ControlSize.Large).MinHeight : WinUiOverlayRules.MockRowH;

    static Element Divider() => new BoxEl { Height = 1f, Margin = WinUiOverlayRules.ProfileMenuDividerMargin, Fill = Tok.StrokeDividerDefault };

    static Element Menu(List<MenuFlyoutItem> items, ProfileMenuProps props, float width)
        => MenuFlyout.Create(items, props.Close, width, size: OverlayFit.MenuSize);

    /// <summary>A: the stock menu, tidied. Plan pill; Notifications gone; Friends only at Compact; App mode one submenu row (its value as the
    /// trailing text); Private session a toggle row; the support door a footer link.</summary>
    static Element MockA(ProfileMenuProps props, ProfileMenuParts p, bool friends, float width)
    {
        var items = new List<MenuFlyoutItem>(10);
        if (p.Profile is { } profile) items.Add(new MenuFlyoutItem(Loc.Get(Strings.Person.List.Menu.Profile), Icons.Contact, Invoke: profile));
        items.Add(new MenuFlyoutItem(Loc.Get(Strings.Auth.Settings), Icons.Settings, Invoke: p.Settings));
        if (p.Play is { } play) items.Add(play);
        if (friends) items.Add(new MenuFlyoutItem(Loc.Get(Strings.Shell.Friends), Icons.Friends, Invoke: p.Friends));
        items.Add(MenuFlyoutItem.Separator);
        IconRef[] glyphs = [Icons.ThisPc, Icons.Sun, Icons.Moon];
        var modes = new MenuFlyoutItem[p.AppModeChoices.Count];
        for (int i = 0; i < modes.Length; i++)
        {
            int index = i;
            modes[i] = MenuFlyoutItem.RadioItem(p.AppModeChoices[i], i == p.AppMode, () => p.SetAppMode(index), i < glyphs.Length ? glyphs[i] : default);
        }
        items.Add(MenuFlyoutItem.SubMenu(p.AppModeTitle, modes, p.AppMode < glyphs.Length ? glyphs[p.AppMode] : default)
            with { AcceleratorText = p.AppModeChoices[p.AppMode] });
        items.Add(MenuFlyoutItem.Toggle(p.PrivateSessionLabel, p.PrivateSession, () => p.SetPrivateSession(!p.PrivateSession), Icons.RevealPassword));
        items.Add(MenuFlyoutItem.Separator);
        items.Add(new MenuFlyoutItem(p.LogOutLabel, Icons.SignOut, Invoke: p.LogOut));
        return Plate(width, [MockHeader(props, null, small: false), Divider(), Menu(items, props, width), Divider(), FooterLink(p)]);
    }

    /// <summary>B: the account card. The header opens the profile (a chevron says so); App mode a three-way segmented control; Private session
    /// a switch row; then Settings, Play, (Friends), Log out; the support door a footer link.</summary>
    static Element MockB(ProfileMenuProps props, ProfileMenuParts p, bool friends, float width, Signal<int> appMode, Signal<bool> privateOn)
    {
        var items = new List<MenuFlyoutItem>(6)
        {
            new(Loc.Get(Strings.Auth.Settings), Icons.Settings, Invoke: p.Settings),
        };
        if (p.Play is { } play) items.Add(play);
        if (friends) items.Add(new MenuFlyoutItem(Loc.Get(Strings.Shell.Friends), Icons.Friends, Invoke: p.Friends));
        items.Add(MenuFlyoutItem.Separator);
        items.Add(new MenuFlyoutItem(p.LogOutLabel, Icons.SignOut, Invoke: p.LogOut));
        return Plate(width,
        [
            MockHeader(props, p.Profile, small: false),
            Divider(),
            QuickRow(ModeSwitch(p, appMode, labels: true)),
            SwitchRow(p, privateOn),
            Divider(),
            Menu(items, props, width),
            Divider(),
            FooterLink(p),
        ]);
    }

    /// <summary>C: header actions. A smaller header with Settings and Log out as its icon buttons (the name opens the profile); one quick row of
    /// an icon-only App mode control and the Private session switch; then Play, (Friends); the support door a footer link.</summary>
    static Element MockC(ProfileMenuProps props, ProfileMenuParts p, bool friends, float width, Signal<int> appMode, Signal<bool> privateOn)
    {
        var items = new List<MenuFlyoutItem>(3);
        if (p.Play is { } play) items.Add(play);
        if (friends) items.Add(new MenuFlyoutItem(Loc.Get(Strings.Shell.Friends), Icons.Friends, Invoke: p.Friends));
        float t = RowH;
        Element trailing = new BoxEl
        {
            Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center,
            Children =
            [
                ToolTip.Wrap(IconButton.Create(Icons.Settings, p.Settings) with { MinWidth = t, MinHeight = t }, Loc.Get(Strings.Auth.Settings)),
                ToolTip.Wrap(IconButton.Create(Icons.SignOut, p.LogOut) with { MinWidth = t, MinHeight = t }, p.LogOutLabel),
            ],
        };
        var kids = new List<Element>
        {
            MockHeader(props, p.Profile, small: true, trailing),
            Divider(),
            QuickRow(new BoxEl
            {
                Direction = 0, Grow = 1f, AlignItems = FlexAlign.Center, Gap = WinUiOverlayRules.MockQuickGap,
                Children =
                [
                    ModeSwitch(p, appMode, labels: false),
                    new BoxEl { Grow = 1f },
                    Icon(Icons.RevealPassword, WinUiOverlayRules.MockGlyph, Tok.TextPrimary),
                    ToolTip.Wrap(ToggleSwitch.Create(privateOn, p.SetPrivateSession, onContent: "", offContent: "", style: SwitchStyle), p.PrivateSessionLabel),
                ],
            }),
        };
        if (items.Count > 0) { kids.Add(Divider()); kids.Add(Menu(items, props, width)); }
        kids.Add(Divider());
        kids.Add(FooterLink(p));
        return Plate(width, kids.ToArray());
    }

    static Element Plate(float width, Element[] children) => new BoxEl
    {
        Direction = 1, MinWidth = width, MaxWidth = width, Padding = WinUiOverlayRules.ProfileMenuPadding, Children = children,
    };

    /// <summary>The header: avatar, the name over the plan pill; a button to the profile when <paramref name="open"/> is given (a chevron at its end
    /// unless <paramref name="trailing"/> takes the end).</summary>
    static Element MockHeader(ProfileMenuProps props, Action? open, bool small, Element? trailing = null)
    {
        float avatar = small ? WinUiOverlayRules.MockHeaderAvatarSmall : WinUiOverlayRules.HeaderAvatar;
        var lines = new List<Element>(2)
        {
            new TextEl(props.Name)
            {
                Size = WinUiOverlayRules.HeaderNameSize, LineHeight = WinUiOverlayRules.HeaderNameLine, Weight = 600, Color = Tok.TextPrimary,
                MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
            },
        };
        if (props.ShowsTier) lines.Add(PlanCaption(props.Premium));
        Element who = new BoxEl
        {
            Direction = 0, Gap = WinUiOverlayRules.HeaderGap, AlignItems = FlexAlign.Center, Grow = 1f, Basis = 0f, MinWidth = 0f,
            Padding = open is null ? default : new Edges4(WinUiOverlayRules.MockRowPad, WinUiOverlayRules.MockRowInset, WinUiOverlayRules.MockRowPad, WinUiOverlayRules.MockRowInset),
            Corners = CornerRadius4.All(WinUiOverlayRules.MockRowRadius),
            Children =
            [
                PersonPicture.Create("", avatar, displayName: props.Name, imageSourcePath: props.AvatarUrl),
                new BoxEl { Direction = 1, Gap = WinUiOverlayRules.HeaderLinesGap, Grow = 1f, Basis = 0f, MinWidth = 0f, AlignItems = FlexAlign.Start, Children = lines.ToArray() },
                open is not null && trailing is null ? Icon(Icons.ChevronRight, WinUiOverlayRules.MockChevron, Tok.TextSecondary) : new BoxEl(),
            ],
        };
        if (open is not null)
            who = (BoxEl)who with
            {
                OnClick = open, Focusable = true, Role = AutomationRole.Button, Cursor = CursorId.Hand,
                Fill = ColorF.Transparent, HoverFill = Tok.FillSubtleSecondary, PressedFill = Tok.FillSubtleTertiary,
            };
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center,
            Padding = open is null ? WinUiOverlayRules.HeaderPadding : new Edges4(WinUiOverlayRules.MockRowInset, WinUiOverlayRules.MockRowInset, WinUiOverlayRules.MockRowInset, WinUiOverlayRules.MockRowInset),
            Children = trailing is null ? [who] : [who, trailing],
        };
    }

    /// <summary>The plan as W-Profile draws it: a plain caption in the secondary ink, no star, no colour of its own (Free the same).</summary>
    static Element PlanCaption(bool premium) => new TextEl(Loc.Get(premium ? Strings.Auth.PremiumBadge : Strings.Auth.FreeBadge))
    {
        Size = WinUiOverlayRules.TierTextSize, LineHeight = WinUiOverlayRules.TierTextLine, Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
    };

    /// <summary>The plan as a small pill: the star and the badge in the premium ink over its wash (Free: the secondary ink on a subtle fill).</summary>
    static Element PlanPill(bool premium)
    {
        ColorF ink = premium ? WinUiOverlayRules.PremiumInk : Tok.TextSecondary;
        var kids = new List<Element>(2);
        if (premium) kids.Add(Icon(Icons.FavoriteStar, WinUiOverlayRules.TierStar, ink));
        kids.Add(new TextEl(Loc.Get(premium ? Strings.Auth.PremiumBadge : Strings.Auth.FreeBadge))
            { Size = WinUiOverlayRules.TierTextSize, LineHeight = WinUiOverlayRules.TierTextLine, Color = ink });
        return new BoxEl
        {
            Direction = 0, Gap = WinUiOverlayRules.MockPillGap, AlignItems = FlexAlign.Center, Padding = WinUiOverlayRules.MockPillPadding,
            Corners = CornerRadius4.All(WinUiOverlayRules.MockPillRadius), Fill = premium ? WinUiOverlayRules.MockPremiumWash : Tok.FillSubtleSecondary,
            Children = kids.ToArray(),
        };
    }

    static Element QuickRow(Element child) => new BoxEl
    {
        Direction = 0, AlignItems = FlexAlign.Center, MinHeight = RowH, Padding = WinUiOverlayRules.MockQuickPadding, Children = [child],
    };

    /// <summary>App mode as the stock Fluent segmented control (System · Light · Dark, the dial's own writer).</summary>
    static Element ModeSwitch(ProfileMenuParts p, Signal<int> appMode, bool labels)
    {
        IconRef[] glyphs = [Icons.ThisPc, Icons.Sun, Icons.Moon];
        var segs = new SegmentedItem[p.AppModeChoices.Count];
        for (int i = 0; i < segs.Length; i++) segs[i] = new SegmentedItem(labels ? p.AppModeChoices[i] : "", i < glyphs.Length ? glyphs[i] : default);
        var style = Segmented.FluentStyle() with
        {
            Height = RowH, ItemMinWidth = RowH, IconGap = WinUiOverlayRules.MockSegIconGap,
            ItemPadding = new Edges4(WinUiOverlayRules.MockSegPad, 0f, WinUiOverlayRules.MockSegPad, 0f),
        };
        return new BoxEl
        {
            Direction = 1, Grow = labels ? 1f : 0f, Shrink = 0f, MinWidth = 0f,
            Children = [Segmented.Create(segs, appMode, p.SetAppMode, new Segmented.SegmentedOptions { Style = style })],
        };
    }

    /// <summary>Private session as a row with a trailing switch (the switch's own writer; its state at rest).</summary>
    static Element SwitchRow(ProfileMenuParts p, Signal<bool> privateOn) => new BoxEl
    {
        Direction = 0, AlignItems = FlexAlign.Center, MinHeight = RowH, Gap = WinUiOverlayRules.MockGlyphGap, Padding = WinUiOverlayRules.MockQuickPadding,
        Children =
        [
            Icon(Icons.RevealPassword, WinUiOverlayRules.MockGlyph, Tok.TextPrimary),
            new TextEl(p.PrivateSessionLabel) { Size = WinUiOverlayRules.HeaderNameSize, LineHeight = WinUiOverlayRules.HeaderNameLine, Color = Tok.TextPrimary, Grow = 1f, Shrink = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
            ToggleSwitch.Create(privateOn, p.SetPrivateSession, onContent: "", offContent: "", style: SwitchStyle),
        ],
    };

    /// <summary>The bare switch: no 154-DIP minimum, no content column (the row's label names it).</summary>
    static ToggleSwitch.Style SwitchStyle => ToggleSwitch.DefaultStyle with { MinWidth = 0f, ContentGap = 0f };

    /// <summary>The support door as a quiet footer link.</summary>
    static Element FooterLink(ProfileMenuParts p) => new BoxEl
    {
        Direction = 0, Padding = WinUiOverlayRules.MockFooterPadding,
        Children = [HyperlinkButton.Create(p.SupportLabel, p.Support, size: ControlSize.Small)],
    };

    /// <summary>A 40-DIP avatar beside name · tier line.</summary>
    static Element AccountHeader(ProfileMenuProps props)
    {
        var lines = new List<Element>(2)
        {
            props.Known
                ? new TextEl(props.Name)
                {
                    Size = WinUiOverlayRules.HeaderNameSize, LineHeight = WinUiOverlayRules.HeaderNameLine, Weight = 600, Color = Tok.TextPrimary,
                    MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
                }
                : new BoxEl
                {
                    Width = WinUiOverlayRules.HeaderNameBarWidth, Height = WinUiOverlayRules.HeaderNameBarHeight,
                    Margin = WinUiOverlayRules.HeaderNameBarMargin, Corners = CornerRadius4.All(WinUiOverlayRules.SkeletonBarRadius),
                    Fill = Tok.FillSubtleSecondary,
                },
        };
        if (props.ShowsTier) lines.Add(TierLine(props.Premium));

        float avatar = WinUiOverlayRules.HeaderAvatar;
        return new BoxEl
        {
            Direction = 0, Gap = WinUiOverlayRules.HeaderGap, AlignItems = FlexAlign.Center, Padding = WinUiOverlayRules.HeaderPadding,
            Children =
            [
                props.Known
                    ? PersonPicture.Create("", avatar, displayName: props.Name, imageSourcePath: props.AvatarUrl)
                    : new BoxEl { Width = avatar, Height = avatar, Shrink = 0f, Corners = CornerRadius4.All(WinUiOverlayRules.HeaderAvatarRadius), Fill = Tok.FillSubtleSecondary },
                new BoxEl
                {
                    Direction = 1, Gap = WinUiOverlayRules.HeaderLinesGap, Grow = 1f, Basis = 0f, MinWidth = 0f, ClipToBounds = true,
                    Children = lines.ToArray(),
                },
            ],
        };
    }

    /// <summary>A 10-DIP star (or an invisible 10-DIP spacer for Free, so both badges share one baseline) + the badge at 12.</summary>
    static Element TierLine(bool premium)
    {
        ColorF ink = premium ? WinUiOverlayRules.PremiumInk : Tok.TextSecondary;
        return new BoxEl
        {
            Direction = 0, Gap = WinUiOverlayRules.TierGap, AlignItems = FlexAlign.Center,
            Children =
            [
                premium ? Icon(Icons.FavoriteStar, WinUiOverlayRules.TierStar, ink) : new BoxEl { Width = WinUiOverlayRules.TierStar, Shrink = 0f },
                new TextEl(Loc.Get(premium ? Strings.Auth.PremiumBadge : Strings.Auth.FreeBadge))
                    { Size = WinUiOverlayRules.TierTextSize, LineHeight = WinUiOverlayRules.TierTextLine, Color = ink },
            ],
        };
    }
}
