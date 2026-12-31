// ── Themes/WinUi/Structure/Rules/WinUiTuneRules.cs — Tune's colour and the Tune strip's measures (WinUI) ────────────────────────────────────────────────
//
// The owner, 2026-12-31: "can we also adjust the tune button so it looks less annoying". Tune is a command like the ones beside it, told apart by its sparkle alone, which wears the
// accent (it wore a blue → violet → pink outline and wash before). While the mix is tuned, or the strip is open, its plate is softly filled and its word takes the accent too.

using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Themes.WinUi;

/// <summary>Tune in WinUI (the button in the list bar and the hero, the strip): its colour and the strip's measures.</summary>
internal static class WinUiTuneRules
{
    /// <summary>The sparkle's ink: the accent of the buttons, brighter than the one words wear.</summary>
    public static ColorF Sparkle => Tok.AccentDefault;

    /// <summary>The strip: its padding, the gap between its head and its chips, the head's gaps, the gap between chips (and wrapped lines).</summary>
    public const float StripPad = 16f, StripGap = 12f, HeadGap = 12f, ChipGap = 8f;

    /// <summary>The head's sparkle tile and its glyph.</summary>
    public const float TileEdge = 32f, TileGlyph = 16f;

    /// <summary>The close button's edge, the working ring beside the line, and the gap between the title and its line.</summary>
    public const float CloseEdge = 32f, RingSize = 14f, RingGap = 6f, LineGap = 2f;
}
