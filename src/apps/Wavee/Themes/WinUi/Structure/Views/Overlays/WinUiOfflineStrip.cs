// ── Themes/WinUi/Structure/Views/Overlays/WinUiOfflineStrip.cs — WinUI's `Overlay.OfflineStrip` (themes plan 6.1, P6 W8a) ─────
//
// The OFFLINE STRIP (offline plan 10.2): a notice over KEPT content, not a replacement of the page. WinUI draws it as the InfoBar of W-Offline and
// OfflinePages: the severity glyph, the title semibold and the body after it on one line with an ellipsis, a standard action at the end (48 tall at
// least, r4); at Compact (W-Offline-Compact) the title stacks over the body (one line, then the body wrapping to two in the caption ramp, in the
// same reserved height), and the action is a 40-tall target. Warning for no
// network, a portal and the service down; Informational for Offline mode (the user chose it). The words, the fill, the edge, the glyph and the
// action are BINDS on the core's tracked reads, so a move between the four states swaps words and nothing else (the action's slot is as wide as
// its widest label, `CommonStripAction`). The core decides when it is up (`Shell.FrameRules.ShowsStrip`) and what the action does.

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

namespace Wavee.Themes.WinUi;

/// <summary>Wavee WinUI's offline strip.</summary>
internal static class WinUiOfflineStrip
{
    /// <summary>The registered template of <see cref="ViewKeys.OverlayOfflineStrip"/>.</summary>
    public static Element Template(OfflineStripProps props, in ViewContext ctx)
    {
        var tier = WinUiOverlayTiers.For(ctx.Tier().Window);
        var kind = props.Kind;
        Prop<string> title = props.Message is null ? Prop.Of(props.Title) : Loc.Get(Strings.Common.OfflineTitle);
        Prop<string> body = props.Message ?? Prop.Of(props.Body);

        // The severity glyph: the InfoBar's filled circle with the mark over it in the inverse ink ("!" for a fault, "i" for Offline mode).
        Element glyph = new BoxEl
        {
            ZStack = true, Width = WinUiOverlayRules.OfflineIcon, Height = WinUiOverlayRules.OfflineIcon, Shrink = 0f,
            AlignSelf = tier.StripStacked ? FlexAlign.Start : FlexAlign.Center,
            Margin = tier.StripStacked ? new Edges4(0f, WinUiOverlayRules.OfflineStackedGlyphTop, 0f, 0f) : default,
            Children =
            [
                new TextEl(WinUiOverlayRules.OfflineGlyphCircle)
                {
                    Size = WinUiOverlayRules.OfflineIcon, FontFamily = Tok.Definition.Fonts.Icon,
                    Color = Prop.Of(() => kind() == OfflineStripKind.Mode ? Tok.SystemFillSolidNeutral : Tok.SystemFillCaution),
                },
                new TextEl(WinUiOverlayRules.OfflineGlyphMark)
                {
                    Text = Prop.Of(() => kind() == OfflineStripKind.Mode ? Icons.StatusInfo : WinUiOverlayRules.OfflineGlyphMark),
                    Size = WinUiOverlayRules.OfflineIcon, FontFamily = Tok.Definition.Fonts.Icon, Color = Tok.TextInverse,
                },
            ],
        };

        Element words = tier.StripStacked
            ? Stacked(title, body)
            : new BoxEl
            {
                Direction = 0, Grow = 1f, Shrink = 1f, MinWidth = 0f, AlignItems = FlexAlign.Center, Gap = WinUiOverlayRules.OfflineWordsGap,
                Children = [OneLine(Body("").Strong(), title) with { Shrink = 0f }, OneLine(Body(""), body)],
            };

        var kids = new List<Element>(3) { glyph, words };
        if (props.OnRetry is { } retry) kids.Add(Action(Loc.Get(Strings.Common.Retry), retry, tier));
        else if (props.OnAction is { } act)
            kids.Add(CommonStripAction.Slot(props, label => Action(label, act, tier), Action("", act, tier, props.ActionLabel)));
        return new BoxEl
        {
            Key = "offline-strip", Direction = 0, AlignItems = FlexAlign.Center, Gap = WinUiOverlayRules.OfflineStripGap, MinWidth = 0f,
            MinHeight = WinUiOverlayRules.OfflineStripH, Padding = new Edges4(WinUiOverlayRules.OfflineStripPadL, 0f, WinUiOverlayRules.OfflineStripPadR, 0f),
            Fill = Prop.Of(() => kind() == OfflineStripKind.Mode ? Tok.FillCardSecondary : Tok.SystemFillCautionBackground),
            Corners = CornerRadius4.All(Radii.Control),
            BorderWidth = 1f,
            BorderColor = Prop.Of(() => kind() == OfflineStripKind.Mode ? Tok.StrokeCardDefault : WinUiOverlayRules.OfflineStripBorder),
            Children = kids.ToArray(),
        };
    }

    /// <summary>The body's lines at Compact: the longest sentence of the four states ("Wavee is using only what's saved on this PC.") takes two
    /// at 400.</summary>
    private const int StackedBodyLines = 2;

    /// <summary>Compact's words (W-Offline-Compact): the title on one line over the body, which WRAPS to <see cref="StackedBodyLines"/> in the
    /// caption ramp instead of cutting a sentence short. The block keeps the strip's reserved height (the two body lines and the pads it always
    /// had) and centres the words in it; the body's two lines are reserved in every state, so a one-line sentence moves nothing.</summary>
    private static BoxEl Stacked(Prop<string> title, Prop<string> body)
    {
        TextEl titleRung = Body("").Strong(), bodyRung = Caption("");
        return new BoxEl
        {
            Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Justify = FlexJustify.Center,
            Height = titleRung.LineHeight * StackedBodyLines + WinUiOverlayRules.OfflineStackedPadY * StackedBodyLines,
            Children =
            [
                OneLine(titleRung, title),
                new BoxEl
                {
                    Direction = 1, MinWidth = 0f, Shrink = 0f, MinHeight = bodyRung.LineHeight * StackedBodyLines,
                    Children =
                    [
                        bodyRung with
                        {
                            Text = body, Wrap = TextWrap.Wrap, MaxLines = StackedBodyLines, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
                        },
                    ],
                },
            ],
        };
    }

    /// <summary>One line of the InfoBar's words, bound, with an ellipsis.</summary>
    private static TextEl OneLine(TextEl rung, Prop<string> text)
        => rung with { Text = text, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f };

    /// <summary>The strip's standard action, a 40-tall target at Compact; <paramref name="bound"/> binds its label (the live action).</summary>
    private static BoxEl Action(string label, Action onClick, WinUiOverlayTier tier, Func<string>? bound = null)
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
