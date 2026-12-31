// ── Themes/Classic/Structure/Views/Pages/ClassicArtistHead.cs — Classic's artist head: the hero and the band it travels into ───────────────
//
// The head is pinned to the page's top (`CommonShyHead`) and collapses with the scroll from the hero (`ClassicArtistHero`) into the 56 band (`ClassicShyBar`):
//
//   · the photograph goes up with the page and has faded before the words dock. It lies BEHIND the band, so what of the band is on its way stands on it;
//   · the name becomes the band's title, and the artist's portrait fades in beside it from where the Verified line stood (not at Compact: the pivot needs the room);
//   · Play and Follow come along and turn into the band's words on the way; Shuffle, Radio and More leave; the pivot comes in over the last DIPs.
//
// At Huge the band is on show from the start (C-Artist-Huge, C-Artist-Huge4K): it stands under the hero as the page's section row (the name, the pivot and Play · Follow as
// words between two hairlines) and rides up with it. The name, Play and Follow come down on its words, which are there already, and the portrait comes in at its start.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's artist head.</summary>
internal static class ClassicArtistHead
{
    /// <summary>The head of the loaded page <paramref name="p"/>: the first box of the page's column.</summary>
    public static Element Of(ArtistPageProps p, ClassicArtistLatch latch, ClassicArtistLayout layout, ClassicArtistHeroForm form)
        => CommonShyHead.Pin("artist-head", Embed.Comp(new HeadProps(p, latch, layout, form), static () => new HeadHost()));

    sealed record HeadProps(ArtistPageProps Page, ClassicArtistLatch Latch, ClassicArtistLayout Layout, ClassicArtistHeroForm Form);

    sealed class HeadHost : ShyHeadHost
    {
        HeadProps _p = null!;
        ClassicArtistHero.Page _hero;

        protected override ShyPlace Place()
        {
            _p = UseProps<HeadProps>();
            ArtistPageProps page = _p.Page;
            Artist a = page.Artist;
            _hero = new ClassicArtistHero.Page(Artist.HeroText.For(a), a.Uri.Text, page.HeroUrl, page.PaletteUrl, a.HeaderAccent, page.Width, page.Metrics, _p.Form, page.Accent,
                _p.Layout.PageMaxWidth, new ClassicArtistHero.Acts(page.Play, page.Shuffle, page.Radio, _p.Latch.ArtistMenu(a)));
            return new ShyPlace("artist-head", page.Scroll, page.ScrollToTop, page.Width, page.Metrics.MinHeight + (_p.Layout.SectionRow ? ClassicArtistTiers.SectionRowHeight : 0f));
        }

        /// <summary>The band's words stand on the page's column; its hairline runs the page's width. The portrait has no room on a phone, and without motion the Huge section
        /// row stays as it stands: its words do not move aside for one.</summary>
        protected override ShyBar BarAt(float width)
            => ClassicShyBar.Geometry(width, _p.Layout.ColumnInset(width, _p.Page.Metrics.Gutter),
                cover: _p.Layout.Tier > WidthTier.Compact && !(_p.Layout.SectionRow && Design.Reduced), pivot: true, stands: _p.Layout.SectionRow);

        protected override ShyHead Brings(ShyStage stage)
        {
            string name = _hero.Text.Name;
            TextEl run = ClassicArtistHero.NameRun(name, _p.Form, stage.Bar.Width);
            return new ShyHead(stage.WeighTitle(name, run, ClassicDetailBand.BandTitle(name), fitted: true), run.LineHeight, default)
            {
                OwnButtons = true, ButtonsRide = true, CoverFirst = true, CoverFrom = stage.Bar.Cover > 0f ? stage.FaceFrom(_p.Form.CopyGap, ClassicArtistTiers.VerifiedLine) : null,
            };
        }

        protected override Element? Behind(ShyStage stage) => ClassicArtistHero.Photograph(in _hero, stage);

        protected override Element Open(ShyStage stage) => new BoxEl
        {
            Direction = 1, MinWidth = 0f,
            Children =
            [
                ClassicArtistHero.Copy(in _hero, stage),
                new BoxEl { Key = "artist-section-row", Height = stage.Bar.Stands ? ClassicArtistTiers.SectionRowHeight : 0f, HitTestVisible = false },
            ],
        };

        protected override Element Bar(ShyStage stage)
        {
            ArtistPageProps page = _p.Page;
            const float Edge = ClassicShyBarRules.Cover;
            string name = _hero.Text.Name;
            var items = new (string Label, Action OnClick)[page.Pivot.Count];
            for (int i = 0; i < items.Length; i++) items[i] = (page.Pivot[i].Label, page.Pivot[i].OnClick);
            return ClassicShyBar.Of(stage, new ClassicShyBar.Content(name, page.ScrollToTop)
            {
                Cover = CommonShyHeader.Portrait(Controls.ArtUrl(page.Artist.ImageId), name, Edge), Radius = Edge * 0.5f, CoverHidden = true,
                // No "Overview" tab: the title itself is the way back to the top of the page.
                Pivot = ClassicDetailBand.Pivot(items, page.Active, page.AccentFn, _p.Layout.Target),
                Play = ClassicShyBar.PlayWord(Loc.Get(Strings.Artist.Play), page.Play),
                Follow = ClassicShyBar.FollowWord(page.Artist.Uri.Text, page.Artist.Name),
            });
        }

        protected override BoxEl Swapped(BoxEl bar, bool enters)
            => bar with { Enter = enters ? ClassicArtistTiers.ArmFade : null, Exit = ClassicArtistTiers.ArmFade, Transition = ClassicArtistTiers.ArmFadeMotion };
    }
}
