// ── Themes/Classic/Structure/Views/Pages/ClassicProfileHead.cs — the profile page's pinned head: the hero and the band it travels into ──────
//
// (WinUI shows this page too.) The head is pinned to the page's top (`CommonShyHead`) and collapses with the scroll from the hero (`ClassicProfileHero`) into the 56 band
// (`ClassicShyBar`). The avatar and the name travel into it, Follow comes along and turns into the band's word, the stats and the other buttons leave, and the sections'
// pivot comes in.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

/// <summary>The profile page's head.</summary>
internal static class ClassicProfileHead
{
    /// <summary>The head of the loaded page <paramref name="p"/> (the first box of the page's column), with the sections' <paramref name="pivot"/>.</summary>
    public static Element Of(ProfilePageProps p, ClassicProfileLatch latch, (string Label, Action OnClick)[] pivot)
        => CommonShyHead.Pin("profile-head", Embed.Comp(new HeadProps(p, latch.Form, latch.Metrics, latch.Layout, pivot), static () => new HeadHost()));

    sealed record HeadProps(ProfilePageProps Page, ClassicProfileHeroForm Form, ProfileHeroMetrics Metrics, ClassicProfileLayout Layout, (string Label, Action OnClick)[] Pivot);

    sealed class HeadHost : ShyHeadHost
    {
        HeadProps _p = null!;

        protected override ShyPlace Place()
        {
            _p = UseProps<HeadProps>();
            ProfilePageProps page = _p.Page;
            return new ShyPlace("profile-head", page.Scroll, page.ScrollToTop, page.Width, _p.Metrics.Height);
        }

        /// <summary>The band's words stand on the magazine's column; its hairline runs the page's width.</summary>
        protected override ShyBar BarAt(float width)
            => ClassicShyBar.Geometry(width, _p.Metrics.Gutter + MathF.Max(0f, (width - _p.Layout.PageMaxWidth) * 0.5f), cover: true, pivot: true);

        protected override ShyHead Brings(ShyStage stage)
        {
            string name = _p.Page.Hero.Name;
            return new ShyHead(stage.WeighTitle(name, ClassicProfileHero.NameRun(name, _p.Form), ClassicDetailBand.BandTitle(name), fitted: true), _p.Form.NameLine, default)
            {
                OwnButtons = true, ButtonsRide = true, CoverFirst = _p.Form.Arm != ClassicProfileHeroArm.Row, Centred = _p.Form.Arm == ClassicProfileHeroArm.Centred,
            };
        }

        protected override Element Open(ShyStage stage)
        {
            ProfilePageProps page = _p.Page;
            return ClassicProfileHero.Build(page.Hero, page.Uri, _p.Metrics, _p.Form, _p.Layout.PageMaxWidth, page.HeroActs, stage);
        }

        protected override Element Bar(ShyStage stage)
        {
            ProfilePageProps page = _p.Page;
            const float Edge = ClassicShyBarRules.Cover;
            return ClassicShyBar.Of(stage, new ClassicShyBar.Content(page.Hero.Name, page.ScrollToTop)
            {
                Cover = CommonShyHeader.Portrait(page.Hero.AvatarUrl, page.Hero.Name, Edge, ClassicProfileHero.PersonFill(page.Hero)), Radius = Edge * 0.5f,
                // The words are the record's target tall: 40 at Compact (C-Profile-Compact's 48 row), the band's 32 elsewhere.
                Pivot = ClassicDetailBand.Pivot(_p.Pivot, page.Active, page.AccentFn, _p.Layout.Target),
                Follow = page.Own ? null : ClassicShyBar.FollowWord(page.Uri, page.Name),
            });
        }
    }
}
