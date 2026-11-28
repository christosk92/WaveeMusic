// ── Themes/Zune/Structure/Rules/ZuneMixLessonRules.cs — Zune's measures for Learn Mix and its tempo and key sheet (#48 Mix) ───────────
//
// Zune's look (Structure/Views/Playlist/ZuneMixLesson.cs): flat on the ground, square corners, the planes a faint lift of the primary ink,
// lowercase words as commands. Its display type is large (never shrunk): the foot keeps more room under the stage for it.

namespace Wavee.Themes.Zune;

public static class ZuneMixLessonRules
{
    /// <summary>The room the foot takes under the stage (Zune's larger words).</summary>
    public const float FootReserve = 262f;
    /// <summary>The planes' lifts of the primary ink: a plane, the focused one, the mix's, a card, a pill, a well; the hairlines.</summary>
    public const float PlaneAlpha = 0.05f, FocusAlpha = 0.08f, MixAlpha = 0.04f, CardAlpha = 0.05f, PillAlpha = 0.1f, WellAlpha = 0.06f, LineAlpha = 0.16f,
        TrackAlpha = 0.18f, QuietAlpha = 0.4f;
    /// <summary>A square command's side and a toggle's track.</summary>
    public const float Square = 32f;
}
