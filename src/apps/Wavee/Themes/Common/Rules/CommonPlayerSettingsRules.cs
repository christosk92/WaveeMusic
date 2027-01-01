// ── Themes/Common/Rules/CommonPlayerSettingsRules.cs — the numbers of a player's rows of settings ─────────────────────
//
// `CommonPlayerSettings` draws them on both players: in the full screen's sheet and under its list of pictures, and in the mini player's options.

namespace Wavee.Themes.Common;

internal static class CommonPlayerSettingsRules
{
    /// <summary>In a sheet: the type, a row's least height and its air at both ends.</summary>
    public const float Text = 15f, Row = 44f, RowPad = 12f;

    /// <summary>A row's air above and below, and between its name and its control.</summary>
    public const float RowAir = 4f, Between = 20f;

    /// <summary>A line of text over its size; a note under a name (a share of the name's size).</summary>
    public const float Leading = 1.35f, NoteSize = 0.87f;

    /// <summary>A stepper's or a choice's button (never smaller than a finger), the air in it, between two, the accent foot under the chosen one, and the
    /// place of a stepper's value (em).</summary>
    public const float Button = 40f, ButtonPad = 8f, ButtonGap = 2f, Foot = 3f, FootCorner = 1.5f, StepValue = 3.6f;

    /// <summary>A slider's height, and what takes no input.</summary>
    public const float SliderBand = 32f, DisabledAlpha = 0.5f;
}
