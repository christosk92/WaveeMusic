// ── Themes/Classic/Structure/Views/Detail/ClassicMixLesson.cs — Classic's Learn Mix dialog and its tempo and key sheet (#48 Mix) ───────
//
// Classic speaks the lesson in the Fluent family's look (Themes/Common/CommonMixLessonFluent.cs), on its own definition's radii and
// materials: the dialog's solid plate with Classic's overlay corner, Classic's controls.

using FluentGpu.Dsl;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

internal static class ClassicMixLesson
{
    /// <summary>The registered template of <see cref="ViewKeys.MixLesson"/>.</summary>
    public static Element Template(MixLessonProps p, in ViewContext ctx) => CommonMixLesson.Dialog(p, CommonMixLessonFluent.Look(), in ctx);

    /// <summary>The registered template of <see cref="ViewKeys.MixTempoKeySheet"/>.</summary>
    public static Element Sheet(MixTempoKeyProps p, in ViewContext ctx) => CommonMixTempoKey.Sheet(p, CommonMixLessonFluent.Look(), in ctx);
}
