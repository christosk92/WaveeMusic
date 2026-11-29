// ── Themes/WinUi/Structure/Views/Dj/WinUiDjPage.cs — WinUI's DJ page (the Common DJ page in WinUI's Fluent voice) ─────────────────────

using FluentGpu.Dsl;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.WinUi;

internal static class WinUiDjPage
{
    /// <summary>The registered template of <see cref="ViewKeys.DjPage"/>.</summary>
    public static Element Template(DjPageProps p, in ViewContext ctx) => CommonDjPage.Page(p, WinUiDjRules.Of(ctx.Tier()));
}
