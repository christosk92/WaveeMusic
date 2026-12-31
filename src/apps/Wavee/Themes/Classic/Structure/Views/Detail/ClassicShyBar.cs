// ── Themes/Classic/Structure/Views/Detail/ClassicShyBar.cs — Classic's pinned bar: the band every page head travels into ──────────────────
//
// 56 tall and unpainted (no fill, one hairline), its words on one 20 line: a 32 cover, the title, what gives way (a page's pivot), and Play and Follow as WORDS at its
// end. The page's head brings the cover and the title (`CommonShyHead`); its Play and Follow come along and turn into the bar's words; the rest of the bar comes in over the
// last DIPs. The bar lies UNDER the head: what has come down to it is the head's until the bar's own takes over.
//
//   ┌──┐ Title      Popular  Albums  Singles  ...                    Play   Follow      an artist, a profile
//   └──┘            ‾‾‾‾‾‾‾
//   ┌──┐ Title                                          Find   Filter   Insights   Play   an album, a list: what only the bar has stands before Play
//   └──┘ 12 songs · 45 min
//
// Under a Huge artist hero the bar is on show from the start: it stands at the hero's foot as the page's section row, and rides up with it (`ShyBar.Stands`).

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Themes.Common;
using BandLayout = Wavee.Detail.BandLayout;
using Rules = Wavee.Themes.Classic.ClassicShyBarRules;

namespace Wavee.Themes.Classic;

/// <summary>Classic's pinned bar.</summary>
internal static class ClassicShyBar
{
    /// <summary>The bar of a <paramref name="width"/>-wide page, its words <paramref name="inset"/> from either edge, with a <paramref name="cover"/> at its start or
    /// without; <paramref name="pivot"/>: it has a part that gives way between the title and the words at its end; <paramref name="stands"/>: it is on show from the
    /// start, at the head's foot.</summary>
    public static ShyBar Geometry(float width, float inset, bool cover, bool pivot, bool stands = false)
        => new(width, BandLayout.Height, inset, cover ? Rules.Cover : 0f, BandLayout.ClusterGap, BandLayout.TextLine, Rules.BylineLine)
        {
            CoverGap = Rules.CoverGap, Between = pivot ? BandLayout.ClusterGap : 0f, TitleCap = pivot ? BandLayout.TitleCap : float.PositiveInfinity,
            Stands = stands,
        };

    /// <summary>What a page puts in the bar.</summary>
    /// <param name="Title">Its title: a click on it takes the page back to its top (<paramref name="ToTop"/>).</param>
    public readonly record struct Content(string Title, Action ToTop)
    {
        /// <summary>The line under the title; null: the title stands alone.</summary>
        public string? Byline { get; init; }

        /// <summary>The cover, <see cref="Rules.Cover"/> square at the corner <see cref="Radius"/>, where the bar has one (<see cref="Geometry"/>).</summary>
        public Element? Cover { get; init; }

        /// <inheritdoc cref="Cover"/>
        public float Radius { get; init; }

        /// <summary>The head shows no cover of its own: the bar's fades in on its way.</summary>
        public bool CoverHidden { get; init; }

        /// <summary>The part that gives way between the title and the words at the end.</summary>
        public Element? Pivot { get; init; }

        /// <summary>Words only the bar has, before Play (a list's Find and Filter).</summary>
        public Element? Verbs { get; init; }

        /// <summary>The list's search field: it has the place of the cover and the title while <see cref="Searching"/>.</summary>
        public Element? Search { get; init; }

        /// <inheritdoc cref="Search"/>
        public IReadSignal<bool>? Searching { get; init; }

        /// <summary>Play as a word (<see cref="PlayWord(string, Action)"/>); null: the page plays nothing.</summary>
        public Element? Play { get; init; }

        /// <summary>Follow as a word (<see cref="FollowWord"/>); null: there is nobody to follow.</summary>
        public Element? Follow { get; init; }
    }

    /// <summary>The bar: its row over the ONE hairline, which is inside the 56 so the collapse arithmetic stays exact.</summary>
    public static Element Of(ShyStage stage, in Content page) => new BoxEl
    {
        Width = stage.Bar.Width, Height = stage.Bar.Height, ZStack = true, HitTestPassThrough = true,
        Children = [Row(stage, stage.Bar, in page), stage.BarLine(ClassicDetailBand.BandHairline(), stage.Bar.Stands ? ClassicDetailBand.BandHairline() : null)],
    };

    /// <summary>The bar's row alone. The pivot is the only part that gives way; the title and the words at the end never drop.</summary>
    public static BoxEl Row(ShyStage stage, in ShyBar bar, in Content page)
    {
        bool byline = page.Byline is not null, gives = page.Pivot is not null;
        var words = new List<Element>(2)
        {
            stage.BarTitle(new BoxEl
            {
                Direction = 1, MinWidth = 0f, Cursor = CursorId.Hand, OnClick = page.ToTop,
                TabStop = bar.Cover <= 0f,   // the cover beside it is the same way back
                Children = [ClassicDetailBand.BandTitle(page.Title)],
            }, byline),
        };
        if (page.Byline is { } line) words.Add(stage.BarByline(ClassicDetailBand.BandByline(line)));
        var lead = new List<Element>(2);
        if (bar.Cover > 0f && page.Cover is { } cover) lead.Add(stage.BarCover(cover, page.Radius, page.CoverHidden));
        lead.Add(new BoxEl { Direction = 1, Shrink = 1f, MinWidth = 0f, MaxWidth = bar.TitleCap, Children = words.ToArray() });
        Element identity = new BoxEl { Direction = 0, Gap = bar.CoverGap, AlignItems = FlexAlign.Center, Shrink = 1f, MinWidth = 0f, Children = lead.ToArray() };

        var kids = new List<Element>(3)
        {
            new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Shrink = 1f, MinWidth = 0f, Grow = gives ? 0f : 1f, Basis = gives ? float.NaN : 0f,
                Children = page.Search is { } field && page.Searching is { } searching
                    ? [Flow.Show(() => !searching.Value, identity), Flow.Show(() => searching.Value, new BoxEl { Shrink = 0f, Children = [field] })]
                    : [identity],
            },
        };
        if (page.Pivot is { } pivot)
            kids.Add(stage.BarOnly("bar:pivot", new BoxEl { Direction = 0, MinWidth = 0f, Height = bar.Height, AlignItems = FlexAlign.Center, Children = [pivot] })
                with { Grow = 1f, Shrink = 1f, Basis = 0f });
        var ends = new List<Element>(3);
        if (page.Verbs is { } verbs) ends.Add(stage.BarOnly("bar:verbs", verbs, between: true));
        if (page.Play is { } play) ends.Add(stage.BarPlay(play));
        if (page.Follow is { } follow) ends.Add(stage.BarFollow(follow));
        if (ends.Count > 0) kids.Add(stage.Holds(new BoxEl { Direction = 0, Gap = BandLayout.ActionGap, AlignItems = FlexAlign.Center, Shrink = 0f, Children = ends.ToArray() }));
        return new BoxEl
        {
            Direction = 0, Width = bar.Width, Height = bar.Height, Padding = new Edges4(bar.Inset, 0f, bar.Inset, 0f), Gap = bar.Gap, AlignItems = FlexAlign.Center,
            Children = kids.ToArray(),
        };
    }

    /// <summary>Play as a word.</summary>
    public static Element PlayWord(string label, Action play)
        => Controls.TextAction(label, play, primary: true, height: BandLayout.ItemHeight, padX: BandLayout.ActionPadX);

    /// <summary>The Play of <paramref name="subject"/> as a word: it says and does what the head's split does (Pause while the page's list plays).</summary>
    public static Element PlayWord(EntityUri subject, Action play)
        => Embed.Comp(new PlayWordProps(subject, play), static () => new PlayWordHost()) with { Key = "band:play" };

    /// <summary>Follow as a word, keyed on the person: it carries their uri as a mount-frozen field.</summary>
    public static Element FollowWord(string uri, string name)
        => Embed.Comp(() => new Controls.FollowTextAction { Uri = uri, Name = name, Height = BandLayout.ItemHeight, PadX = BandLayout.ActionPadX }) with { Key = "bar-follow:" + uri };

    sealed record PlayWordProps(EntityUri Subject, Action Play);

    sealed class PlayWordHost : Component
    {
        public override Element Render()
        {
            var p = UseProps<PlayWordProps>();
            return PlayWord(Loc.Get(PlayRelation.ShowsPause(p.Subject.Text) ? Strings.Home.Pause : Strings.Detail.Play), p.Play);
        }
    }
}
