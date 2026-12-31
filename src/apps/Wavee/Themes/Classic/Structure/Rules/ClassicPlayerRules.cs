// ── Themes/Classic/Structure/Rules/ClassicPlayerRules.cs — Wavee Classic's hand on the full-screen and the mini player ─────────────
//
// Both players are WinUI's (`CommonPlayerLook`) with Classic's corners, round buttons and its progress wave.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

/// <summary>The progress wave in one of its places (DIP, ms). The played part is a calm wave with a rounded pill at its head; what is still to come is a
/// plain track after a small gap.</summary>
internal sealed record ClassicWaveLook
{
    /// <summary>The track's thickness and the wave's stroke.</summary>
    public required float Track { get; init; }
    public required float Stroke { get; init; }

    /// <summary>The wave's box, its swing from the middle line, its wavelength, and how far apart it is sampled.</summary>
    public required float Height { get; init; }
    public required float Swing { get; init; }
    public required float Period { get; init; }
    public required float Step { get; init; }

    /// <summary>The air between the wave and the head, and between the head and the track.</summary>
    public required float WaveGap { get; init; }
    public required float TrackGap { get; init; }

    /// <summary>The head.</summary>
    public required float HeadW { get; init; }
    public required float HeadH { get; init; }

    /// <summary>The wave drifts one wavelength in this time, a step at a time.</summary>
    public required float DriftMs { get; init; }
    public required float TickMs { get; init; }
    public float DriftStep => Period * TickMs / DriftMs;
}

internal static class ClassicPlayerRules
{
    /// <summary>A slider's handle: the wave's head, an upright pill of the accent, in place of the stock ring and its dot. (Before the looks that are made with it:
    /// static fields are filled in the order they stand in.)</summary>
    static readonly TemplateParts s_handle = new()
    {
        [FluentGpu.Controls.Slider.PartThumb] = static ring => ring with { Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent },
        [FluentGpu.Controls.Slider.PartInnerDot] = static dot => dot with { Width = 4f, Height = 16f, Corners = CornerRadius4.All(2f) },
    };

    /// <summary>The full screen: a picture's corners, a round button, a list row's plate, a menu's; a list hides its covers with the theme's option.</summary>
    public static readonly StageStyle Stage = CommonPlayerLook.Fluent(picture: 16f, button: static side => 0.5f * side, row: 10f, sheet: 12f, ClassicWaveRail.Draw, Slider) with
    {
        RowArt = static () => !ClassicOptions.HideTrackArt(),
    };

    public static readonly MiniPlayerStyle Mini = CommonPlayerLook.FluentMini(picture: 10f, slot: 0);

    /// <summary>The sliders' track and handle.</summary>
    static PlayerRailLook Slider => new() { Track = 4f, Corner = 2f, Thumb = 14f, ThumbFill = static colours => colours.Accent, Handle = s_handle };

    /// <summary>Between the mini player's times.</summary>
    public static readonly ClassicWaveLook MiniWave = new()
    {
        Track = 3f, Stroke = 3f, Height = 10f, Swing = 1.5f, Period = 18f, Step = 0.5f, WaveGap = 3.5f, TrackGap = 3f, HeadW = 4f, HeadH = 12f, DriftMs = 1100f, TickMs = 66f,
    };

    /// <summary>Across the full screen: the same line for a hand and an eye further away.</summary>
    public static readonly ClassicWaveLook StageWave = new()
    {
        Track = 4f, Stroke = 3.6f, Height = 16f, Swing = 3.4f, Period = 28f, Step = 2f, WaveGap = 5f, TrackGap = 5f, HeadW = 4f, HeadH = 18f, DriftMs = 1400f, TickMs = 33f,
    };

    /// <summary>The head under the pointer, and how long it takes to answer; the swing's ease between playing and paused, and its step.</summary>
    public const float HeadHot = 1.25f, HeadMs = 150f, EaseMs = 250f, EaseTickMs = 16f;
}
