// ── Themes/Common/Rules/CommonBookBandRules.cs — when an audiobook's band "The whole book" stops drawing its chapters apart ───────────────────────────

using FluentGpu.Animation;
using FluentGpu.Foundation;

namespace Wavee.Themes.Common;

/// <summary>The numbers of <see cref="BookBand"/>. The segments' own (their gap and smallest width) are each theme's.</summary>
internal static class CommonBookBandRules
{
    /// <summary>A chapter keeps a segment of its own as long as the segments are, on average, this share of the smallest one the theme asks for. Under that the
    /// gaps are most of what is drawn (WinUI's segment is then as wide as the gap beside it), and soon nothing else is left.</summary>
    public const float LeastShare = 0.5f;

    /// <summary>The two forms, and the fade between them (a declared swap: two different trees).</summary>
    public const string SegmentsKey = "book-band:segments", LineKey = "book-band:line";
    public static readonly EnterExit FormSwap = SwapFamilies.Declare("Common.BookBand.FormSwap", new EnterExit(Opacity: 0f, Active: true));
    public static MotionTokenDef FormSwapMotion => MotionTok.ControlFast;
}
