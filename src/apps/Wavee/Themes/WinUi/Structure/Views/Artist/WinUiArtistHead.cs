// ── Themes/WinUi/Structure/Views/Artist/WinUiArtistHead.cs — WinUI's artist head: the hero card and the bar it travels into ───────────────
//
// The head is pinned to the page's top (`CommonShyHead`) and collapses with the scroll from the hero (`WinUiArtistHero`: the card, and at Compact the buttons' row under
// it) to WinUI's one 48 bar (`WinUiShyBar`), over the pivot, which pins under it. The hero's own pieces make the way (owner, 2026-12-30: the Record Room's shy header):
//
//   · the photograph goes up with the page, its picture falling a little behind, and has faded before the words arrive;
//   · the name and the meta become the bar's two lines, and the buttons slide to its end (the whole row, or Play alone where the bar has no room for it);
//   · the bar's portrait fades in from where the Verified line stood. A click on it takes the page back to its top.
//
// What stands on the photograph is white on dark plates. Once the photograph has mostly gone the same words and buttons turn to the page's own colours, all at one
// offset (`ShyStage.Paper`): one set of controls in both places, so neither a click nor the keyboard meets a copy.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's artist head.</summary>
internal static class WinUiArtistHead
{
    /// <summary>The head of the loaded page <paramref name="p"/>: the first box of the page's column.</summary>
    public static Element Of(ArtistPageProps p, WinUiArtistLatch latch, WidthTier tier, float inset)
    {
        Artist a = p.Artist;
        var acts = new WinUiArtistHero.Acts(p.Play, p.Shuffle, p.Radio, latch.ArtistMenu(a));
        return CommonShyHead.Pin("artist-head", Embed.Comp(new HeadProps(a.Uri.Text, Artist.HeroText.For(a), p.HeroUrl, Controls.ArtUrl(a.ImageId), p.Width, tier, inset, acts,
            latch, p.Scroll, p.ScrollToTop, p.Opening), static () => new HeadHost()));
    }

    sealed record HeadProps(string Uri, Artist.HeroText Text, string? Photo, string? Portrait, float Width, WidthTier Tier, float Inset, WinUiArtistHero.Acts Acts,
        WinUiArtistLatch Latch, ScrollHandle Scroll, Action ToTop, int Opening);

    sealed class HeadHost : ShyHeadHost
    {
        HeadProps _p = null!;
        WinUiArtistHeroForm _form = null!;
        string _meta = "";

        protected override ShyPlace Place()
        {
            _p = UseProps<HeadProps>();
            _form = WinUiArtistRules.HeroOf(_p.Tier);
            _meta = WinUiArtistHero.MetaOf(_p.Text, _form);
            return new ShyPlace("artist-head", _p.Scroll, _p.ToTop, _p.Width, WinUiArtistRules.HeadHeightOf(_p.Tier));
        }

        protected override ShyBar BarAt(float width) => WinUiShyBar.Geometry(width, _p.Inset);

        protected override ShyHead Brings(ShyStage stage)
        {
            string name = _p.Text.Name;
            return new ShyHead(stage.WeighTitle(name, WinUiArtistHero.NameRun(name, _form), WinUiShyBar.TitleRun(name), fitted: true), _form.NameLine,
                _meta.Length == 0 ? default : stage.WeighFacts(_meta, WinUiArtistHero.MetaRun(_meta, _form), WinUiShyBar.BylineRun(_meta), fitted: true))
            {
                HasActions = true, HasFacts = _meta.Length > 0, CoverFirst = true, CoverFrom = stage.FaceFrom(WinUiArtistRules.CopyGap, WinUiArtistRules.VerifiedLine),
                PhotoFoot = WinUiDetailRules.InsetTopOf(_p.Tier) + _form.Height,
            };
        }

        /// <summary>The hero. The insets are spacers that ease (a crossing changes them: padding stepped the card, the pivot and every section sideways at once); the card
        /// stretches between them, and the Compact actions' slot is in the head at every tier.</summary>
        protected override Element Open(ShyStage stage) => stage.Holds(new BoxEl
        {
            Key = "artist-head:hero", Direction = 1, MinWidth = 0f, Padding = new Edges4(0f, 0f, 0f, WinUiArtistRules.HeroToPivot),
            Children =
            [
                WinUiDiscoveryMotion.AirV("artist-head:top", WinUiDetailRules.InsetTopOf(_p.Tier)),
                WinUiArtistPage.Inset("artist-head", _p.Inset, stage.Holds(new BoxEl
                {
                    Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
                    Children =
                    [
                        WinUiArtistHero.Card(_p.Text, _p.Uri, _p.Photo, MathF.Max(1f, _p.Width - 2f * _p.Inset), _p.Tier, _p.Acts, stage, _p.Latch, _p.Opening),
                        WinUiArtistHero.CompactActionsSlot(_p.Text.Name, _p.Uri, _p.Acts, _p.Tier == WidthTier.Compact, stage, _p.Latch),
                    ],
                })),
            ],
        });

        protected override Element Bar(ShyStage stage)
        {
            Action play = _p.Acts.Play ?? s_noop;
            return WinUiShyBar.Of(stage, new WinUiShyBar.Content(_p.Text.Name, _meta.Length > 0 ? _meta : null,
                CommonShyHeader.Portrait(_p.Portrait, _p.Text.Name, WinUiDetailRules.BandCover), WinUiDetailRules.BandCover * 0.5f,
                () => Controls.PlayButton(Tok.AccentDefault, play, ControlSize.Medium, Loc.Get(Strings.Artist.Play)))
            {
                CoverHidden = true, NoLine = true,   // the pivot under it draws its own hairline
            });
        }

        static readonly Action s_noop = static () => { };
    }
}
