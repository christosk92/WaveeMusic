// ── Themes/Classic/Structure/Views/Frame/ClassicContentState.cs — Classic's `Shell.ContentState` (themes plan 6.1, T4a) ────
//
// From `Shell.UI.cs`: `PageBody`'s body box, `OfflineLane`. The core content host decides WHICH state the
// content region is in (`Shell.FrameRules.ContentBodyFor` / `ShowsStrip`: a page, an empty body, the not-found page, the offline lane) and builds
// the page; this template DRAWS the state it was handed. The elements, keys and numbers are what the shell built before the move:
//
//   Page / EmptyBody   one body box keyed `props.Key` (`page:<route>` / `page-empty:<route>`) that fills the card; a page stands in
//                      it under the page's loading bar (`Themes\Common\CommonPageBusy`, 3 px on the card's top edge, clipped to its corners).
//   NotFound           the Common not-found page (`Themes\Common\CommonNotFound`, T11c): a centred column keyed
//                      `page-notfound:<route>|<arg>` with the destination's own glyph, the not-found line and Go home.
//   OfflineLane        the strip in the flow ABOVE the kept content (tuned Classic X1, board C-Offline; offline plan 10.2): the core stacks the
//                      lane over the page column inside its reveal (a clip box on the disclosure motion), so the page opens under the strip and
//                      rides its height in and out; the strip is the one loud layer (caution, or neutral in Offline mode).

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

/// <summary>Wavee Classic's content states.</summary>
internal static class ClassicContentState
{
    /// <summary>The registered template of <see cref="ViewKeys.ShellContentState"/>.</summary>
    public static Element Template(ContentStateProps props, in ViewContext ctx)
    {
        float gutter = ClassicTiers.PageOf(ctx.Tier()).Gutter;   // read unconditionally: the facts read is a hook
        return props.Kind switch
        {
            ContentStateKind.NotFound => CommonNotFound.Block(props.Key, props.Glyph, props.GoHome),
            ContentStateKind.OfflineLane => OfflineLane(props, gutter),
            _ => CommonPageBusy.PageBox(props.Key, props.Page, props.Busy, ClassicFrameRules.PageBusyH),
        };
    }

    /// <summary>The page-scale offline strip (ch 29 W9 C / W10) in the flow above the kept content: the page gutter either side, 16 from the
    /// card's top (tuned Classic X1).</summary>
    private static BoxEl OfflineLane(ContentStateProps props, float gutter) => new()
    {
        Key = "offline-lane",
        Direction = 1, AlignItems = FlexAlign.Stretch, MinWidth = 0f, Shrink = 0f,
        Padding = ClassicFrameRules.OfflineLanePadding(gutter),
        Children = [Slots.View(ViewKeys.OverlayOfflineStrip, props.Strip)],
    };
}
