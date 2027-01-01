// ── Themes/Classic/Structure/Views/Podcast/ClassicPodcastHead.cs — the pinned head of a narrow podcast page (the show, the episode, the audiobook) ──────
//
// From Small up the cover column stands beside the list and stays: nothing collapses there (`ClassicPodcastKit.ListPage`). At Compact, and for a book in a narrow
// library column, it stands over the list, and its first parts, down to the primary, are the page's pinned head (`CommonShyHead`): the cover, the title and the line
// under it travel into Classic's 56 band (`ClassicShyBar`), and the primary, as wide as the page, goes up with it and leaves its word in the band. The rest of the
// column scrolls under the band, as the list does.
//
//   ┌───────┐
//   │ cover │                               the band's cover
//   └───────┘
//   Podcast [Serial]                        leaves
//   Title                                   the band's title
//   Publisher                               its second line (an episode's and a book's: their facts)
//   4.8 ★ · 12 ratings / the listened bar   leave
//   [ ▷ Resume                    │ ⌄ ]     the band's word sets off from it: the head ends here
//   ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─ ─
//   Up next · ...   Following   About ...   under the band, then the list
//
// The band paints nothing: the column's layer fill goes up behind it with the page, and the list's ground after it.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Theming;
using Wavee.Themes.Common;
using BandLayout = Wavee.Detail.BandLayout;
using P = Wavee.Themes.Classic.ClassicPodcastRules;

namespace Wavee.Themes.Classic;

/// <summary>The pinned head of a podcast page whose cover column stands over its list.</summary>
internal static class ClassicPodcastHead
{
    /// <summary>What a page's head brings to the band, and what the band says.</summary>
    /// <param name="Title">The page's title; <paramref name="Run"/>: as the head sets it.</param>
    /// <param name="Facts">The line under it that becomes the band's second (empty: the title stands alone); <paramref name="FactsRun"/>: as the head sets it.</param>
    public readonly record struct Says(string Title, TextEl Run, string Facts, TextEl FactsRun)
    {
        /// <summary>The picture: a cover, or an episode's <see cref="Still"/> (16:9).</summary>
        public string? ArtUrl { get; init; }

        /// <inheritdoc cref="ArtUrl"/>
        public bool Still { get; init; }

        /// <summary>The head sets the facts in more than one weight (a strong rating): the band's plain line is not the picture of them.</summary>
        public bool FactsStyled { get; init; }

        /// <summary>The primary as a word of the band: what it says and does. Null: nothing plays.</summary>
        public (string Word, Action Press)? Play { get; init; }

        /// <summary>Why nothing plays, in a word.</summary>
        public string? Locked { get; init; }
    }

    /// <summary>The head, for the page's pinned box (<see cref="CommonShyHead.Pin"/>); empty where the column stands beside the list. The box stays through a crossing, so
    /// the head fades in and out in it.</summary>
    /// <param name="open">The open head in the stage's boxes (<see cref="Column"/>), and <paramref name="says"/> what the band says: both are read in the head's own render,
    /// so what they read renders the head alone.</param>
    public static BoxEl Of(ClassicPodcastLayout lay, ScrollHandle scroll, Func<ShyStage, Element> open, Func<Says> says) => new()
    {
        Direction = 1, MinWidth = 0f,
        Children = !lay.Stacked ? [] :
        [
            Embed.Comp(new Props(scroll, lay, open, says), static () => new Host()) with { Key = "cp-head", Enter = ClassicTierMotion.SwapFade, Exit = ClassicTierMotion.SwapFade },
        ],
    };

    /// <summary>The open head: the column's first <paramref name="parts"/>, down to the primary, on the column's own padding. <paramref name="under"/>: what follows belongs
    /// to the primary (what it plays) and stands closer to it than the column's parts to one another.</summary>
    public static BoxEl Column(ShyStage stage, bool under, params Element[] parts) => stage.Holds(new BoxEl
    {
        Direction = 1, Gap = P.ColumnGap, MinWidth = 0f, Children = parts,
        Padding = new Edges4(P.ColumnPadStacked, P.ColumnPadStacked, P.ColumnPadStacked, under ? P.UpGap : P.ColumnGap),
    });

    /// <summary>The cover in the stage's box. The box around it glides at a crossing (never once the head stands in the band).</summary>
    public static Element Cover(string key, ShyStage stage, Element cover) => stage.Holds(new BoxEl
    {
        Key = key, Shrink = 0f, AlignSelf = FlexAlign.Start, Layout = stage.Pinned ? null : ClassicTierMotion.Reflow, Children = [stage.Cover("cp-head:cover", cover)],
    });

    sealed record Props(ScrollHandle Scroll, ClassicPodcastLayout Lay, Func<ShyStage, Element> Open, Func<Says> Says);

    sealed class Host : ShyHeadHost
    {
        Props _p = null!;
        Says _says;

        protected override ShyPlace Place()
        {
            _p = UseProps<Props>();
            _says = _p.Says();
            return new ShyPlace("cp-head", _p.Scroll);
        }

        protected override ShyBar BarAt(float width)
            => ClassicShyBar.Geometry(width, _p.Lay.MainPad, cover: true, pivot: false) with { CoverAspect = _says.Still ? P.StillAspect : 1f };

        protected override ShyHead Brings(ShyStage stage)
        {
            Says s = _says;
            bool facts = s.Facts.Length > 0;
            return new ShyHead(stage.WeighTitle(s.Title, s.Run, ClassicDetailBand.BandTitle(s.Title)), s.Run.LineHeight,
                facts ? stage.WeighFacts(s.Facts, s.FactsRun, ClassicDetailBand.BandByline(s.Facts)) with { OtherFace = s.FactsStyled } : default)
            {
                HasFacts = facts, HasExtra = s.Locked is { Length: > 0 }, OwnButtons = true, CoverFirst = true,
            };
        }

        protected override ColorF? Layer => Tok.FillLayerDefault;

        protected override Element Open(ShyStage stage) => _p.Open(stage);

        protected override Element Bar(ShyStage stage)
        {
            Says s = _says;
            ShyBar bar = stage.Bar;
            return ClassicShyBar.Of(stage, new ClassicShyBar.Content(s.Title, stage.ToTop)
            {
                Byline = s.Facts.Length > 0 ? s.Facts : null, Radius = ClassicShyBarRules.CoverRadius,
                Cover = Controls.Artwork(s.ArtUrl, bar.CoverWidth, bar.Cover, ClassicShyBarRules.CoverRadius, decodePx: (int)(ClassicShyBarRules.CoverDecode * bar.CoverAspect)),
                Verbs = s.Locked is { Length: > 0 } locked ? ClassicPodcastKit.Blocked("bar:locked", locked, BandLayout.ItemHeight) : null,
                Play = s.Play is { } play ? ClassicShyBar.PlayWord(play.Word, play.Press) : null,
            });
        }
    }
}
