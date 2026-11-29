// ── Themes/Common/Rules/CommonMixTempoKeyRules.cs — the tempo and key sheet's measures (#48 Mix) ─────────────────────────────────
//
// The concept's numbers (learn-mix-v4/concept.dc.html, "the info sheet"): the card, its sections, the pulses, the rulers, the chart, the
// octave. The piano's keys are a piano's in every theme (ivory and black), not the theme's plates.

using FluentGpu.Foundation;

namespace Wavee.Themes.Common;

public static class CommonMixTempoKeyRules
{
    /// <summary>The card at most, its paddings, the head's gap, the charts' width at most, the scroll bar's room.</summary>
    public const float Width = 900f, Height = 640f, PadX = 28f, PadB = 20f, HeadPadT = 14f, HeadPadR = 16f, HeadPadB = 12f, HeadGap = 12f, Chart = 800f,
        ScrollGutter = 16f, Measure = 760f;
    /// <summary>A section: its vertical padding and the gap between its parts.</summary>
    public const float SectionPadY = 18f, SectionGap = 10f;
    /// <summary>The pulses: a disc, the gap to its words, the gap between the two, their row's padding; the pulse's scale and opacity.</summary>
    public const float Pulse = 44f, PulseGap = 14f, PulseRowGap = 48f, PulsePadY = 6f, PulseBig = 1.25f, PulseSmall = 0.85f, PulseDim = 0.55f;
    /// <summary>The four-second ruler: its height, its rows' tops, a tick's size, the labels' room, the drift's bar.</summary>
    public const float RulerH = 74f, RowA = 6f, RowB = 32f, TickH = 20f, TickW = 3f, Label = 24f, TickLabelX = 4f, DriftY = 56f, DriftH = 3f;
    /// <summary>The typical tempos: the chart's height, a range's row and height, the marks' width, the scale's row.</summary>
    public const float RangesH = 150f, RangeTop = 6f, RangeRow = 28f, RangeH = 22f, MarkW = 2f, ScaleH = 18f;
    /// <summary>Half and double time: the chart's height, a tick's height, the second row's top.</summary>
    public const float HalfH = 46f, HalfTickH = 18f, HalfRowB = 24f;
    /// <summary>The octave: its box, a white key's step, size and corner, a black key's size, the dots, the labels.</summary>
    public const float PianoW = 420f, PianoH = 160f, WhiteStep = 60f, WhiteW = 58f, WhiteH = 156f, BlackW = 36f, BlackH = 94f, KeyCorner = 5f, NoteDot = 16f,
        DotGap = 4f, KeyLabel = 12f, KeyLabelB = 6f, BlackDotB = 10f, Dot = 10f, HomeGap = 28f, ButtonGap = 8f, RuleGap = 4f;
    /// <summary>The piano's ivory, its ink, the black keys and their edge.</summary>
    public static readonly ColorF WhiteKey = ColorF.FromRgba(0xE8, 0xEA, 0xF0), WhiteInk = ColorF.FromRgba(0x3A, 0x42, 0x54),
        BlackKey = ColorF.FromRgba(0x1B, 0x21, 0x30), BlackEdge = ColorF.FromRgba(0x0E, 0x11, 0x18);
}
