// ── Themes/Classic/Structure/Views/Overlays/ClassicOfflineStrip.cs — Classic's `Overlay.OfflineStrip` (themes plan 6.1, T11a) ─────
//
// The OFFLINE STRIP (offline plan 10.2): a notice over KEPT content, not a replacement of the page. Tuned Classic X1 (board C-Offline, OfflinePages):
// a 36-tall bar, r4, 12 either side, 10 between the glyph and the body-rung notice, one line with an ellipsis, a spacer and the standard action; at
// Compact (board C-Offline-Compact) it is 40 tall and edge to edge, 16 either side, its action a 40-tall target. The fill is caution for no network,
// a portal and the service down, and neutral for Offline mode (the user chose it); the glyph's ink follows. The words, the fill, the ink and the
// action are BINDS on the core's tracked reads, so a move between the four states swaps words and nothing else (the action's slot is as wide as its
// widest label, `CommonStripAction`). The core decides when it is up (`Shell.FrameRules.ShowsStrip`) and what the action does.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's offline strip.</summary>
internal static class ClassicOfflineStrip
{
    /// <summary>The registered template of <see cref="ViewKeys.OverlayOfflineStrip"/>.</summary>
    public static Element Template(OfflineStripProps props, in ViewContext ctx)
    {
        var tier = ClassicOverlayTiers.For(ctx.Tier().Window);
        var kind = props.Kind;
        var kids = new List<Element>(4)
        {
            Icon(ClassicOverlayRules.OfflineGlyph, ClassicOverlayRules.OfflineIcon) with
            {
                Color = Prop.Of(() => kind() == OfflineStripKind.Mode ? Tok.TextSecondary : Tok.SystemFillCaution),
            },
            Body("") with
            {
                Text = props.Message ?? Prop.Of(props.Line),
                Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
            },
            new BoxEl { Grow = 1 },
        };
        if (props.OnRetry is { } retry) kids.Add(Action(Loc.Get(Strings.Common.Retry), retry, tier));
        else if (props.OnAction is { } act)
            kids.Add(CommonStripAction.Slot(props, label => Action(label, act, tier), Action("", act, tier, props.ActionLabel)));
        return new BoxEl
        {
            Key = "offline-strip",
            Direction = 0, AlignItems = FlexAlign.Center, Gap = ClassicOverlayRules.OfflineStripGap, MinWidth = 0f,
            Height = tier.StripHeight, Padding = new Edges4(tier.StripPadX, 0f, tier.StripPadX, 0f),
            Fill = Prop.Of(() => kind() == OfflineStripKind.Mode ? Tok.FillCardSecondary : Tok.SystemFillCautionBackground),
            Corners = CornerRadius4.All(tier.StripCorner ?? Radii.Control),
            Children = kids.ToArray(),
        };
    }

    /// <summary>The strip's standard action, a 40-tall target at Compact; <paramref name="bound"/> binds its label (the live action).</summary>
    private static BoxEl Action(string label, Action onClick, ClassicOverlayTier tier, Func<string>? bound = null)
    {
        TemplateParts? parts = null;
        if (bound is not null)
        {
            parts = new TemplateParts();
            parts.Set<TextEl>(Button.PartLabel, t => t with { Text = Prop.Of(bound) });
        }
        var button = Button.Standard(label, onClick, parts: parts) with { Shrink = 0f };
        return tier.StripRetryHeight > 0f ? button with { Height = tier.StripRetryHeight, MinHeight = tier.StripRetryHeight } : button;
    }
}
