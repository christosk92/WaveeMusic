// ── Themes/Zune/Structure/Views/Dj/ZuneDjPage.cs — Zune's DJ page (the Common DJ page in Zune's Metro voice) ─────────────────────────

using FluentGpu.Dsl;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Zune;

internal static class ZuneDjPage
{
    /// <summary>The registered template of <see cref="ViewKeys.DjPage"/>.</summary>
    public static Element Template(DjPageProps p, in ViewContext ctx) => CommonDjPage.Page(p, ZuneDjRules.Of(ctx.Tier()));
}
