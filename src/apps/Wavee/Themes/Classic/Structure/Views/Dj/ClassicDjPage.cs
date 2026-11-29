// ── Themes/Classic/Structure/Views/Dj/ClassicDjPage.cs — Classic's DJ page: the Common DJ page in Classic's tokens (ClassicDjRules) ─────

using FluentGpu.Dsl;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

internal static class ClassicDjPage
{
    /// <summary>The registered template of <see cref="ViewKeys.DjPage"/>.</summary>
    public static Element Template(DjPageProps p, in ViewContext ctx) => CommonDjPage.Page(p, ClassicDjRules.Of(ctx.Tier()));
}
