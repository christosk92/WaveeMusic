// ── Themes/WinUi/Structure/Views/Detail/WinUiLikedChipBar.cs — WinUI's Liked chip rail (`Liked.ChipBar`; P6 playlist-load lane) ─────────────────────────
//
// The core's chip rail (`LikedChipBarProps`: "All" first, exclusive selection, the un-evidenced tail disabled, re-tapping the active chip clears it), drawn with the
// stock toggle chips, the stock 32 plates at every tier: at Compact each is a 40 TARGET (the owner's Compact rule) through its hit slop, not a 40 plate (the owner,
// 2026-12-15: the 40 plates under the pinned band were too big). The line's air is centred (`WinUiDetailRules.ChipRailAir`).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

internal static class WinUiLikedChipBar
{
    static readonly TemplateParts s_compact = new()
    {
        [ToggleButton.PartRoot] = static e => e with { Shrink = 0f, MinWidth = WinUiDetailRules.CompactTarget, HitSlop = WinUiDetailRules.CompactChipSlop },
    };

    /// <summary>The registered template of <see cref="ViewKeys.LikedChipBar"/>.</summary>
    public static Element Template(LikedChipBarProps p, in ViewContext ctx)
    {
        if (p.Titles.Length == 0) return new BoxEl { Key = "chips:off", HitTestVisible = false };

        TemplateParts? parts = WinUiDetailTiers.ColumnOf(ctx.Tier()) == WidthTier.Compact ? s_compact : null;
        var selectAll = p.SelectAll;
        var select = p.Select;
        string? selected = p.Selected;
        // A crossing to or from Compact moves the chips with the line's gutter: each keeps its node and reflows to its new box (audit B9).
        LayoutTransition? arrange = Design.Reduced ? null : WinUiDiscoveryMotion.Reflow;
        var kids = new Element[p.Titles.Length + 1];
        kids[0] = Controls.Chip(Loc.Get(Strings.Detail.Filter.AllChip), selected is null, true, selectAll, parts) with { Key = "chip:all", Layout = arrange };
        for (int i = 0; i < p.Titles.Length; i++)
        {
            string tag = p.Titles[i];
            bool on = string.Equals(tag, selected, StringComparison.OrdinalIgnoreCase);
            bool available = i < p.Evidenced;
            kids[i + 1] = Controls.Chip(tag, on, available, available ? () => select(on ? null : tag) : null, parts) with { Key = "chip:" + tag, Layout = arrange };
        }
        if (!p.Inline) return Controls.ChipRail(kids, p.ScrollKey, WinUiDetailRules.ChipRailAir) with { Key = "chips" };

        // INLINE: the same scrolling line inside the page bar, its end fading where more chips wait.
        return Ui.ScrollView(new BoxEl
        {
            Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, MinWidth = 0f,
            Padding = new Edges4(Controls.ChipRailInsetX, 0f, Controls.ChipRailInsetX, 0f),
            Children = kids,
        }, horizontal: true) with
        {
            Key = "chips", Grow = 1f, MinWidth = 0f, AutoEdgeFade = true, AutoEdgeFadeBand = WinUiDetailRules.ChipRailFade,
            SuppressScrollBar = true, ScrollKey = p.ScrollKey,
        };
    }
}
