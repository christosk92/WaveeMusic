// ── Themes/Common/CommonReasonLane.cs — a dimmed row's reason in the time lane, shared by the three themes (offline visuals Q1 outcome B) ─────────
//
// An offline row a provider cannot play states why in its time lane ("Not downloaded", "Needs a connection", "Go online to renew", "Download needs
// repair", "No longer available"). The reason is two lines at most, end-aligned, and never shrinks its type. Two pieces keep it whole:
//   Break   a two-line reason breaks BALANCED, never one word alone ("Go online / to renew", not "Go online to / renew"): each half's words are
//           joined by no-break spaces, so the lane breaks only between the halves; the widest half is then the reason's longest line.
//   Bleed   the reason's box is the lane plus the column gap before it, less Spacing.XS, which the gap keeps as the reason's air to the lane before
//           (a left lane's text is ellipsised inside its own lane). The box is fixed at rest: a row going offline moves nothing.
// The time cell that holds it (`TimeCell`) is the core's end cell without the clip, so the bleed is not cut.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Themes.Common;

/// <summary>The reason in a dimmed row's time lane: its balanced two-line break, its bleed into the column gap, and the unclipped time cell.</summary>
internal static class CommonReasonLane
{
    /// <summary>The balanced form of <paramref name="text"/> drawn in <paramref name="style"/> (its size and weight): the break that makes the wider half
    /// narrowest, the words of each half joined by no-break spaces. A one-word reason is returned as it is. Measured once per text and style (the
    /// cache).</summary>
    internal static string Break(string text, TextEl style)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf(' ') < 0) return text;
        var key = (text, style.Size, style.Weight);
        if (s_breaks.TryGetValue(key, out string? done)) return done;
        string[] words = text.Split(' ');
        int best = -1;
        float bestWidth = float.MaxValue;
        for (int k = 1; k < words.Length; k++)
        {
            float a = Controls.NaturalWidth(string.Join(' ', words, 0, k), style), b = Controls.NaturalWidth(string.Join(' ', words, k, words.Length - k), style);
            if (float.IsNaN(a) || float.IsNaN(b)) { best = -1; break; }
            float widest = MathF.Max(a, b);
            if (widest < bestWidth) { bestWidth = widest; best = k; }
        }
        string broken = best < 0 ? text
            : string.Join(NoBreak, words, 0, best) + " " + string.Join(NoBreak, words, best, words.Length - best);
        s_breaks[key] = broken;
        return broken;
    }

    const char NoBreak = '\u00A0';

    static readonly Dictionary<(string Text, float Size, ushort Weight), string> s_breaks = new();   // UI thread: a reason in a style -> its balanced form

    /// <summary>The reason's box: the lane plus the column gap before it (<paramref name="colGap"/>, the row grid's), less <see cref="Spacing.XS"/>,
    /// end-aligned. Wrap the time lane's content in it inside <see cref="TimeCell"/>.</summary>
    internal static BoxEl Bleed(Element content, float colGap) => new()
    {
        Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Grow = 1f, MinWidth = 0f,
        Margin = new Edges4(-MathF.Max(0f, colGap - Spacing.XS), 0f, 0f, 0f),
        Children = [content],
    };

    /// <summary>The time lane's cell when it may hold a reason: <c>Track.RowEndCell</c> without the clip, so <see cref="Bleed"/> reaches the gap.</summary>
    internal static BoxEl TimeCell(Element content) => new()
    {
        Key = Track.CellKey.Duration, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, MinWidth = 0f,
        Children = [content],
    };
}
