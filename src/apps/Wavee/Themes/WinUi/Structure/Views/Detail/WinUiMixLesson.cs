// ── Themes/WinUi/Structure/Views/Detail/WinUiMixLesson.cs — WinUI's Learn Mix dialog and its tempo and key sheet (#48 Mix) ─────────────
//
// WinUI's voice for the lesson (Themes/Common/CommonMixLesson.cs, CommonMixTempoKey.cs): the Fluent family's look
// (Themes/Common/CommonMixLessonFluent.cs): the dialog's solid plate with the overlay corner, cards for the planes, Button and AccentButton,
// a SegmentedControl for the comparison and the sheet's tabs, a ToggleSwitch for Beatmatching.

using FluentGpu.Dsl;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.WinUi;

internal static class WinUiMixLesson
{
    /// <summary>The registered template of <see cref="ViewKeys.MixLesson"/>.</summary>
    public static Element Template(MixLessonProps p, in ViewContext ctx) => CommonMixLesson.Dialog(p, CommonMixLessonFluent.Look(), in ctx);

    /// <summary>The registered template of <see cref="ViewKeys.MixTempoKeySheet"/>.</summary>
    public static Element Sheet(MixTempoKeyProps p, in ViewContext ctx) => CommonMixTempoKey.Sheet(p, CommonMixLessonFluent.Look(), in ctx);
}
