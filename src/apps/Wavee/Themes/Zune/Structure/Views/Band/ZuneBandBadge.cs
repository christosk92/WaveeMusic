// ── Themes/Zune/Structure/Views/Band/ZuneBandBadge.cs — a band pin's download badge (visuals concept 4.6; the Zune canvas "pinned tile badges") ──
//
// A pinned playlist, album or Liked Songs that is saved for offline listening carries a 12 DIP square on its art's bottom right corner, in Zune's
// 0-radius language (the canvas). The canvas stands it 3 past the corner; here it sits flush on it, because the pins' strip clips (its
// width animates as pins come and go) and a badge past the last pin's edge would be cut:
//   Downloading   the ground square, outlined, the arrow inside, and a 2 DIP line across its foot that fills with the share stored (accent over a track)
//   Waiting       the ground square, outlined, the arrow inside, the line's track empty
//   Downloaded    an accent square with the arrow in the on-accent ink
//   Paused        the ground square, outlined, with the two pause bars in the secondary ink
//   Attention     a critical square with "!" in the ground's ink
//   Off, cached   no badge
// The badge is a ZStack layer over the tile (no layout of its own: the pins never move when it comes or goes), it takes no clicks (the tile's click,
// tooltip and menu stay whole), and it is a small component that reads the inventory TRACKED, so a download's progress re-renders the badge alone,
// once per ring step (`CommonDownloadsRules.MarkSteps`). With no provider bound, or a pin the manager does not hold, it draws nothing.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using DlRules = Wavee.Themes.Common.CommonDownloadsRules;

namespace Wavee.Themes.Zune;

/// <summary>A band pin's download badge (see the file header).</summary>
internal static class ZuneBandBadge
{
    /// <summary>The badge layer for the pin <paramref name="pinId"/> (a sidebar pin id; a route pin has no collection and gets none). Null when the
    /// pin names no collection.</summary>
    public static Element? Layer(string pinId)
    {
        string uri = SidebarPinId.UriOf(pinId);
        if (uri.Length == 0) return null;
        return new BoxEl
        {
            Key = ZuneBandRules.PinBadgeKeyPrefix + pinId, AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.End, Shrink = 0f,
            HitTestVisible = false,
            Visible = Prop.Of(() => Shows(OfflineUi.CollectionMark(uri))),
            Children = [Embed.Comp(new Props(uri), static () => new Badge())],
        };
    }

    /// <summary>Off and the cache's ring draw no badge (the canvas: "off and cached: no badge").</summary>
    static bool Shows(DownloadMark m) => m is not (DownloadMark.None or DownloadMark.Cached);

    sealed record Props(string Uri);

    sealed class Badge : Component
    {
        public override Element Render()
        {
            var p = UseProps<Props>();
            var state = UseComputed(() =>
            {
                DownloadMark m = OfflineUi.CollectionMark(p.Uri);
                int step = m == DownloadMark.Downloading ? (int)(OfflineUi.CollectionFraction(p.Uri, DlRules.MarkSteps) * DlRules.MarkSteps) : 0;
                return (m, step);
            });
            (DownloadMark mark, int s) = state.Value;
            if (!Shows(mark)) return new BoxEl { Visible = false };
            return mark switch
            {
                DownloadMark.Downloaded => Plate(Prop.Of(static () => Tok.AccentDefault), outlined: false,
                    Glyph(ZuneListRules.OnPcArrow, Prop.Of(static () => Tok.TextOnAccentPrimary))),
                DownloadMark.Attention => Plate(Prop.Of(static () => Tok.SystemFillCritical), outlined: false,
                    Glyph(Icons.Important, Prop.Of(static () => R.Layer.ShellGround))),
                DownloadMark.Paused => Plate(Prop.Of(static () => R.Layer.ShellGround), outlined: true,
                    Glyph(ZunePlayerLayout.PauseSolid, Prop.Of(static () => Tok.TextSecondary))),
                _ => Plate(Prop.Of(static () => R.Layer.ShellGround), outlined: true,
                    Glyph(ZuneListRules.OnPcArrow, Prop.Of(static () => Tok.TextPrimary)),
                    Line(mark == DownloadMark.Downloading ? s / (float)DlRules.MarkSteps : 0f)),
            };
        }

        static Element Glyph(string glyph, Prop<ColorF> ink) => new BoxEl
        {
            Width = ZuneBandRules.PinBadge, Height = ZuneBandRules.PinBadge, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Children = [Ui.Icon(glyph, ZuneBandRules.PinBadgeGlyph) with { Color = ink }],
        };

        /// <summary>The downloading line across the badge's foot: its track, and the accent run of the share stored.</summary>
        static Element Line(float fraction)
        {
            float track = ZuneBandRules.PinBadgeTrack;
            return new BoxEl
            {
                AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Center, Width = track, Height = ZuneBandRules.PinBadgeLine,
                Margin = new Edges4(0f, 0f, 0f, ZuneBandRules.PinBadgeInset), Direction = 0,
                Fill = Prop.Of(static () => Tok.TextPrimary with { A = Tok.TextPrimary.A * ZuneBandRules.PinBadgeTrackAlpha }),
                Children = [new BoxEl { Width = track * Math.Clamp(fraction, 0f, 1f), Height = ZuneBandRules.PinBadgeLine, Fill = Prop.Of(static () => Tok.AccentDefault) }],
            };
        }

        static BoxEl Plate(Prop<ColorF> fill, bool outlined, params Element[] layers) => new()
        {
            ZStack = true, Width = ZuneBandRules.PinBadge, Height = ZuneBandRules.PinBadge, Shrink = 0f, Fill = fill,
            BorderWidth = outlined ? ZuneBandRules.PinBadgeOutline : 0f,
            BorderColor = Prop.Of(static () => Tok.TextPrimary with { A = Tok.TextPrimary.A * ZuneBandRules.PinBadgeOutlineAlpha }),
            Children = layers,
        };
    }
}
