// ── Themes/Common/CommonChipBadge.cs — the profile chip's offline badge, shared by the three chips (offline plan 10.3) ──────────────────────
//
// While the shell's strip is up the title bar's chip keeps the profile and wears a badge: an 8 DIP dot on the avatar's lower right corner, inside
// the avatar's box, so the chip adds no width and the chrome budget is untouched. Caution for no network, a portal or the service down; neutral in
// Offline mode. The dot's presence and its fill are BINDS on the core's tracked read (`ProfileChipProps.Badge`), as is the avatar's tooltip that
// names the state, so the state at rest is visible without a re-render of the chip.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

/// <summary>The profile chip's offline badge.</summary>
internal static class CommonChipBadge
{
    /// <summary><paramref name="picture"/> (the <paramref name="avatar"/>-square avatar) with the badge over its lower right corner, and the
    /// badge's tooltip over both.</summary>
    public static Element Over(Element picture, float avatar, ProfileChipProps props)
    {
        var badge = props.Badge;
        var tip = props.BadgeTip;
        Element stack = new BoxEl
        {
            ZStack = true, Width = avatar, Height = avatar, Shrink = 0f,
            Children =
            [
                picture,
                new BoxEl
                {
                    Key = "chip-badge",
                    Width = Spacing.S, Height = Spacing.S, AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.End,
                    Corners = CornerRadius4.All(Spacing.S), BorderWidth = Spacing.XXS, BorderColor = Tok.FillSolidBase,
                    HitTestVisible = false,
                    Visible = Prop.Of(() => badge() != ChipBadge.None),
                    Fill = Prop.Of(() => badge() == ChipBadge.Neutral ? Tok.SystemFillSolidNeutral : Tok.SystemFillCaution),
                },
            ],
        };
        return ToolTip.Wrap(stack, Prop.Of<string?>(() => tip() is { Length: > 0 } words ? words : null));
    }
}
