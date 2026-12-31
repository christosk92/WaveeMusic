// ── Themes/WinUi/Structure/Lists/WinUiLyricsLines.cs — WinUI's lyrics lines style (themes plan 6.2; P6 W3) ───────────────
//
// From `Shell/Lyrics.UI.cs`: the `LyricsLinesStyle` the structure registers under `StyleKeys.LyricsLines`. The core host (`Lyrics.ViewCore`)
// decides which face the document gets and calls these pictures, handing itself as the `ILyricsHost`:
//
//   Message    a centred one-line state ("No lyrics available", "Nothing playing", "No transcript")
//   Shimmer    the loading bars, at the exact side pad the first lines will take (flat: nothing on them moves)
//   Skeleton   the skeleton region's style
//   Unsynced   an untimed (or suppressed) document: a reading block at reading type, left-aligned, wrapped, never ellipsised - no
//              highlight, no follow, no wipe, no blur ladder
//   Lines      a timed document: the measured virtual list and its rows (`WinUiPaneLyrics`)

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Reconciler;
using FluentGpu.Scene;
using FluentGpu.Signals;
using FluentGpu.Text;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's lyrics lines: the state line, the loading bars, the unsynced block and the synced list with its rows.</summary>
internal static class WinUiLyricsLines
{
    /// <summary>The style WinUI registers under <c>StyleKeys.LyricsLines</c>: the side pane's lines. Stateless.</summary>
    public static LyricsLinesStyle Style { get; } = new(Message, Shimmer, Skeleton, Unsynced, WinUiPaneLyrics.Lines) { Offline = Offline, Rail = WinUiPaneLyricsRules.Form };

    // ── the state line and the loading bars ─────────────────────────────────────────────────────────────────────────

    /// <summary>A centred one-line state ("No lyrics available", "Nothing playing").</summary>
    static Element Message(ILyricsHost host, string text) => new BoxEl
    {
        // Shrink: the view's other root, in the same row slot (G-254).
        Grow = 1f, Shrink = 1f, MinHeight = 0f, Direction = 1, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Padding = new Edges4(Spacing.XXL, 0f, Spacing.XXL, 0f),
        Children =
        [
            new TextEl(text)
            {
                Size = WinUiLyricsRules.MessageSize, LineHeight = WinUiLyricsRules.MessageLineHeight,
                Color = host.Ink.Secondary, Wrap = TextWrap.Wrap,
            },
        ],
    };

    /// <summary>The OFFLINE voice (tuned R2, board C-Rail state=offline): "Lyrics need a connection", the one-sentence reason and a quiet
    /// Retry, centred in the reading surface on the surface's own ink (the theme's rungs). The vacancy grammar:
    /// headline, caption, at most one Standard action.</summary>
    static Element Offline(ILyricsHost host, Action retry) => new BoxEl
    {
        Grow = 1f, Shrink = 1f, MinHeight = 0f, Direction = 1, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Gap = Spacing.XS, Padding = Edges4.All(Spacing.XXL),
        Children =
        [
            Ui.Subtitle(Loc.Get(Strings.Lyrics.Offline.Title)) with { Color = host.Ink.Primary, Wrap = TextWrap.Wrap },
            R.Type.TrackMeta(Loc.Get(Strings.Lyrics.Offline.Body)) with
            {
                Color = host.Ink.Secondary, Wrap = TextWrap.Wrap, MaxWidth = WinUiLyricsRules.OfflineCaptionMaxW,
            },
            new BoxEl { Height = Spacing.L },
            Button.Standard(Loc.Get(Strings.Common.Retry), retry),
        ],
    };

    /// <summary>The loading bars, at the exact side pad the first lines will take. They are flat: nothing on them
    /// animates, and the engine adds no motion to a placeholder.</summary>
    static Element Shimmer(ILyricsHost host)
    {
        bool large = host.Large;
        var rows = new Element[Lyrics.Surface.ShimmerRows];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = new BoxEl
            {
                Width = Lyrics.Surface.ShimmerBarW(large, i), Height = Lyrics.Surface.ShimmerRowH(large),
                Corners = CornerRadius4.All(Lyrics.Surface.ShimmerRadius),
                Fill = host.Ink.Skeleton,
                AlignSelf = FlexAlign.Start,
            };
        }
        return new BoxEl
        {
            Grow = 1f, MinHeight = 0f, Direction = 1, Gap = Lyrics.Surface.ShimmerGap(large),
            Padding = new Edges4(host.Metrics.SidePad, Lyrics.Surface.ShimmerPadTop(large), host.Metrics.SidePad, 0f),
            Children = rows,
        };
    }

    /// <summary>The derived-shimmer style is INERT under a custom shimmer source - the visible gap is <see cref="Shimmer"/>'s own.</summary>
    static SkeletonStyle Skeleton(ILyricsHost host)
        => new(host.Ink.Skeleton, RowGap: Lyrics.Surface.ShimmerGap(host.Large), BarRadius: Lyrics.Surface.ShimmerRadius,
            TextRatio: WinUiLyricsRules.SkeletonTextRatio);

    // ── the unsynced block ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>An untimed (or suppressed) document: a reading block at reading type, left-aligned, wrapped, never ellipsised - no
    /// highlight, no follow, no wipe, no blur ladder.</summary>
    static Element Unsynced(ILyricsHost host, Lyrics.Doc doc)
    {
        var m = Lyrics.Surface.Unsynced(host.Large, host.IsPodcast);
        var ink = host.Ink.Primary with { A = Lyrics.Surface.UnsyncedAlpha };   // an ABSOLUTE alpha, as 0.2.9 set it
        var rows = new Element[doc.Lines.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = new BoxEl
            {
                Direction = 1, Shrink = 0f, AlignItems = FlexAlign.Stretch,
                Padding = new Edges4(m.SidePad, m.RowPad, m.SidePad, m.RowPad),
                Children =
                [
                    new TextEl(doc.Lines[i].Text)
                    {
                        Size = m.FontSize, Weight = m.Weight, Wrap = TextWrap.Wrap, LineHeight = m.LineHeight,
                        Color = ink, MaxLines = 0, Trim = TextTrim.None,
                    },
                ],
            };
        }
        float pad = Lyrics.Surface.UnsyncedBlockPad(host.Large);
        return new ScrollEl
        {
            Grow = 1f, MinHeight = 0f, AutoEdgeFade = true, SuppressScrollBar = true,
            ScrollKey = "lyrics:unsynced:" + doc.TrackId,
            Content = new BoxEl { Direction = 1, Padding = new Edges4(0f, pad, 0f, pad), Children = rows },
        };
    }
}
