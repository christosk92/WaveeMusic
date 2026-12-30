// ── Themes/WinUi/Structure/Views/Overlays/WinUiProfileMenu.cs — WinUI's `Overlay.ProfileMenu` (themes plan 6.1, T11a) ───────
//
// The account flyout as an account card (owner pick, 2026-12-16: "so busy now and ugly"). Top to bottom:
//   · the header: the 40-DIP avatar beside the name (14/600) over the plan as W-Profile writes it (a plain 12/16 caption in the secondary ink;
//     no star, no colour of its own). With a profile to open the whole header is that button (a chevron at its end), so there is no Profile row.
//     An unknown identity keeps the header's height with quiet bars; an unknown tier prints no plan rather than "Spotify Free" speculatively.
//   · App mode as one three-way segmented control (System · Light · Dark), and Private session as a row with a trailing switch: the two settings
//     this menu offers are controls with their state at rest, not lists of rows.
//   · stock menu rows: Settings, Play ▸, Friends (only where the title bar has no home for it: Compact has neither the Friends button nor ⋯),
//     then Log out. Notifications never: the bell is in the title bar at every WinUI tier.
//   · the rate-or-star door as a quiet footer link.
// No check column (no radio or toggle rows), so every glyph, the avatar and the link sit on one 15-DIP column. Every action is the core's
// (`ProfileMenuParts`): each closes the menu first, then acts; App mode and Private session write their Settings dials.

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

namespace Wavee.Themes.WinUi;

/// <summary>Wavee WinUI's account menu.</summary>
internal static class WinUiProfileMenu
{
    /// <summary>The registered template of <see cref="ViewKeys.OverlayProfileMenu"/>.</summary>
    public static Element Template(ProfileMenuProps props, in ViewContext ctx)
    {
        // Never wider than the window less the band's margin (a 300-DIP window): the menu's own 304 otherwise.
        float width = WinUiOverlayTiers.For(ctx.Tier().Window).PanelWidth(WinUiOverlayRules.ProfileMenuWidth, ctx.Hooks.UseContextSignal(Viewport.Size).Value.Width);
        if (props.Parts is not { } parts)
            return Plate(width, [Header(props, null), Divider(), MenuFlyout.Create(props.Items, props.Close, width, size: OverlayFit.MenuSize)]);

        var bar = WinUiTiers.TitleBar(ctx.Tier().Window);
        var appMode = ctx.Hooks.UseSignal(parts.AppMode);
        var privateOn = ctx.Hooks.UseSignal(parts.PrivateSession);

        var rows = new List<MenuFlyoutItem>(5) { new(Loc.Get(Strings.Auth.Settings), Icons.Settings, Invoke: parts.Settings) };
        if (parts.Play is { } play) rows.Add(play);
        if (!bar.PinAndFriends && !bar.More) rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Shell.Friends), Icons.Friends, Invoke: parts.Friends));
        rows.Add(MenuFlyoutItem.Separator);
        rows.Add(new MenuFlyoutItem(parts.LogOutLabel, Icons.SignOut, Invoke: parts.LogOut));

        return Plate(width,
        [
            Header(props, parts.Profile),
            Divider(),
            AppModeRow(parts, appMode),
            PrivateSessionRow(parts, privateOn),
            Divider(),
            MenuFlyout.Create(rows, props.Close, width, size: OverlayFit.MenuSize),
            Divider(),
            Footer(parts),
        ]);
    }

    /// <summary>The header, App mode and the switch take the menu rows' first tab index (the stock rows number themselves 1..n and positive indexes
    /// go first), so Tab walks the card top to bottom: ties keep document order, and the footer link (unset) comes last.</summary>
    const int FirstStops = 1;

    static Element Plate(float width, Element[] children) => new BoxEl
    {
        Direction = 1, MinWidth = width, MaxWidth = width, Padding = WinUiOverlayRules.ProfileMenuPadding, Children = children,
    };

    static Element Divider() => new BoxEl { Height = 1f, Margin = WinUiOverlayRules.ProfileMenuDividerMargin, Fill = Tok.StrokeDividerDefault };

    /// <summary>A row's height: the stock 36, or the Large control height where the menus take Large rows (Compact's 40-DIP targets).</summary>
    static float RowHeight => OverlayFit.MenuSize == ControlSize.Large ? ControlMetrics.For(ControlSize.Large).MinHeight : WinUiOverlayRules.MenuRowHeight;

    /// <summary>The avatar beside the name over the plan caption; the button to the profile when <paramref name="open"/> is given and the identity
    /// is known.</summary>
    static Element Header(ProfileMenuProps props, Action? open)
    {
        float avatar = WinUiOverlayRules.HeaderAvatar;
        var lines = new List<Element>(2)
        {
            props.Known
                ? new TextEl(props.Name)
                {
                    Size = WinUiOverlayRules.HeaderNameSize, LineHeight = WinUiOverlayRules.HeaderNameLine, Weight = 600, Color = Tok.TextPrimary,
                    MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
                }
                : new BoxEl
                {
                    Width = WinUiOverlayRules.HeaderNameBarWidth, Height = WinUiOverlayRules.HeaderNameBarHeight,
                    Margin = WinUiOverlayRules.HeaderNameBarMargin, Corners = CornerRadius4.All(WinUiOverlayRules.SkeletonBarRadius),
                    Fill = Tok.FillSubtleSecondary,
                },
        };
        if (props.ShowsTier)
            lines.Add(new TextEl(Loc.Get(props.Premium ? Strings.Auth.PremiumBadge : Strings.Auth.FreeBadge))
            {
                Size = WinUiOverlayRules.PlanTextSize, LineHeight = WinUiOverlayRules.PlanTextLine, Color = Tok.TextSecondary,
                MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
            });

        bool button = open is not null && props.Known;
        var kids = new List<Element>(3)
        {
            props.Known
                ? PersonPicture.Create("", avatar, displayName: props.Name, imageSourcePath: props.AvatarUrl)
                : new BoxEl { Width = avatar, Height = avatar, Shrink = 0f, Corners = CornerRadius4.All(WinUiOverlayRules.HeaderAvatarRadius), Fill = Tok.FillSubtleSecondary },
            new BoxEl
            {
                Direction = 1, Gap = WinUiOverlayRules.HeaderLinesGap, Grow = 1f, Basis = 0f, MinWidth = 0f, ClipToBounds = true,
                Children = lines.ToArray(),
            },
        };
        if (button) kids.Add(Icon(Icons.ChevronRight, WinUiOverlayRules.HeaderChevron, Tok.TextSecondary));

        var plate = new BoxEl
        {
            Key = "winui.profile.header", Direction = 0, Gap = WinUiOverlayRules.HeaderGap, AlignItems = FlexAlign.Center, Grow = 1f, MinWidth = 0f,
            Padding = WinUiOverlayRules.HeaderInset, Corners = CornerRadius4.All(WinUiOverlayRules.HeaderRadius),
            Children = kids.ToArray(),
        };
        if (button)
            plate = plate with
            {
                OnClick = open, Focusable = true, TabIndex = FirstStops, Role = AutomationRole.Button, AutomationName = Loc.Get(Strings.Person.List.Menu.Profile),
                Cursor = CursorId.Hand, Fill = ColorF.Transparent, HoverFill = Tok.FillSubtleSecondary, PressedFill = Tok.FillSubtleTertiary,
            };
        return new BoxEl { Direction = 0, Padding = WinUiOverlayRules.HeaderPadding, Children = [plate] };
    }

    /// <summary>App mode as the stock Fluent segmented control, the row's full height (System · Light · Dark, the dial's own choices and writer).</summary>
    static Element AppModeRow(ProfileMenuParts parts, Signal<int> appMode)
    {
        IconRef[] glyphs = [Icons.ThisPc, Icons.Sun, Icons.Moon];
        var segments = new SegmentedItem[parts.AppModeChoices.Count];
        for (int i = 0; i < segments.Length; i++) segments[i] = new SegmentedItem(parts.AppModeChoices[i], i < glyphs.Length ? glyphs[i] : default);
        float height = RowHeight;
        var style = Segmented.FluentStyle() with
        {
            Height = height, ItemMinWidth = height, IconGap = WinUiOverlayRules.ModeIconGap,
            ItemPadding = new Edges4(WinUiOverlayRules.ModeSegmentPad, 0f, WinUiOverlayRules.ModeSegmentPad, 0f),
        };
        // A column stretches the control across the row, so its three segments share the width.
        return new BoxEl
        {
            Key = "winui.profile.app-mode", Direction = 1, Padding = WinUiOverlayRules.QuickRowPadding,
            Children = [Segmented.Create(segments, appMode, parts.SetAppMode, new Segmented.SegmentedOptions
            {
                Style = style, Parts = new TemplateParts { [Segmented.PartItem] = b => b with { TabIndex = FirstStops } },
            })],
        };
    }

    /// <summary>Private session: the glyph and the label, the switch at the row's end (its Settings dial's writer; its state at rest).</summary>
    static Element PrivateSessionRow(ProfileMenuParts parts, Signal<bool> on) => new BoxEl
    {
        Key = "winui.profile.private-session", Direction = 0, AlignItems = FlexAlign.Center, MinHeight = RowHeight,
        Gap = WinUiOverlayRules.QuickGlyphGap, Padding = WinUiOverlayRules.QuickRowPadding,
        Children =
        [
            Icon(Icons.RevealPassword, WinUiOverlayRules.QuickGlyph, Tok.TextPrimary),
            new TextEl(parts.PrivateSessionLabel)
            {
                Size = WinUiOverlayRules.HeaderNameSize, LineHeight = WinUiOverlayRules.HeaderNameLine, Color = Tok.TextPrimary,
                Grow = 1f, Shrink = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
            },
            ToggleSwitch.Create(on, parts.SetPrivateSession, onContent: "", offContent: "", style: BareSwitch,
                parts: new TemplateParts { [ToggleSwitch.PartRoot] = b => b with { AutomationName = parts.PrivateSessionLabel, TabIndex = FirstStops } }),
        ],
    };

    /// <summary>The switch alone: no 154-DIP minimum and no content column (the row's label names it).</summary>
    static ToggleSwitch.Style BareSwitch => ToggleSwitch.DefaultStyle with { MinWidth = 0f, ContentGap = 0f };

    /// <summary>The rate-or-star door as a quiet footer link.</summary>
    static Element Footer(ProfileMenuParts parts) => new BoxEl
    {
        Key = "winui.profile.footer", Direction = 0, Padding = WinUiOverlayRules.FooterPadding,
        Children = [HyperlinkButton.Create(parts.SupportLabel, parts.Support, size: ControlSize.Small)],
    };
}
