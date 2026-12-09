// ── Themes/Zune/Structure/Views/Overlays/ZuneOfflineStrip.cs — Zune's `Overlay.OfflineStrip` (themes plan 6.3, P5 Z8a) ────────────────────────────
//
// The OFFLINE STRIP (offline plan 10.2): a notice over KEPT content, not a replacement of the page. Boards Z-Overlays and OfflinePages: the slab
// (36 tall; 40 and edge to edge at Compact), the wifi-off glyph in the state's ink, the notice in one line with an ellipsis, and the action as a word
// at the strip's end (the accent ink on the neutral ground, the primary ink on the caution ground: 4.5 : 1 on both), at least the strip tall, so its whole height is the target. The full notice ("you're offline · showing what's
// on this pc") gives way to the short form at Compact ("offline"). Caution ground for no network, a portal and the service down; the neutral
// ground for Offline mode (the user chose it). The words, the ground, the ink and the action are BINDS on the core's tracked reads, so a move
// between the four states swaps words and nothing else (the action's slot is as wide as its widest word, `CommonStripAction`). The core decides
// when it is up (`Shell.FrameRules.ShowsStrip`) and what the action does.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using Wavee.Theming.Roles;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Zune;

/// <summary>Zune's offline strip.</summary>
internal static class ZuneOfflineStrip
{
    /// <summary>The registered template of <see cref="ViewKeys.OverlayOfflineStrip"/>.</summary>
    public static Element Template(OfflineStripProps props, in ViewContext ctx)
    {
        var layout = ZuneOverlayTiers.Of(ctx.Tier());
        var kind = props.Kind;
        Prop<string> notice = props.Message ?? Prop.Of(layout.StripShortNotice ? props.Short : props.Notice);
        var kids = new List<Element>(4)
        {
            Icon(ZuneOverlayRules.OfflineGlyph, ZuneOverlayRules.OfflineIcon) with
            {
                Color = Prop.Of(() => kind() == OfflineStripKind.Mode ? Tok.TextSecondary : Tok.SystemFillCaution),
            },
            ZuneText.Cased(R.Type.DenseMeta(""), LabelKind.Label) with
            {
                Text = notice, Color = Tok.TextPrimary, Grow = 1f, Basis = 0f, MinWidth = 0f, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis,
            },
        };
        float target = layout.StripHeight;
        // The action word's ink follows the ground: the accent ink on the neutral ground (Offline mode), the primary ink on the caution ground, where
        // the accent reads 3.66 : 1 (the theme's ink roles, both at 4.5 : 1 or better on their own ground).
        Prop<ColorF> ink = Prop.Of(() => kind() == OfflineStripKind.Mode ? R.Ink.AccentDecor : Tok.TextPrimary);
        if (props.OnRetry is { } retry)
        {
            var word = ZuneOverlayParts.InkWord(Loc.Get(Strings.Common.Retry), retry, Tok.TextPrimary, target);
            kids.Add(word with { Children = [ZuneText.Command(Loc.Get(Strings.Common.Retry)) with { Color = ink, HoverColor = Tok.TextPrimary }] });
        }
        else if (props.OnAction is { } act)
        {
            var live = ZuneOverlayParts.InkWord("", act, Tok.TextPrimary, target);
            var label = props.ActionLabel;
            // The word sits at the slot's end (the board's right-aligned action), so a short word ("retry") keeps the strip's right edge.
            live = live with { JustifySelf = FlexAlign.End, Children = [ZuneText.Command("") with { Text = Prop.Of(label), Color = ink, HoverColor = Tok.TextPrimary }] };
            kids.Add(CommonStripAction.Slot(props, word => ZuneOverlayParts.InkWord(word, act, Tok.TextPrimary, target), live));
        }
        return new BoxEl
        {
            Key = ZuneOverlayRules.OfflineStripKey,
            Direction = 0, AlignItems = FlexAlign.Center, Gap = ZuneOverlayRules.OfflineStripGap, MinWidth = 0f,
            Height = layout.StripHeight, Padding = new Edges4(layout.StripPadX, 0f, 0f, 0f),
            Fill = Prop.Of(() => kind() == OfflineStripKind.Mode ? Tok.FillCardSecondary : Tok.SystemFillCautionBackground),
            Corners = R.Shape.All(ShapeRole.Control),
            Children = kids.ToArray(),
        };
    }
}
