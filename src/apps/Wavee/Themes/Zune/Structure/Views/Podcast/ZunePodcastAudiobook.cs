// ── Themes/Zune/Structure/Views/Podcast/ZunePodcastAudiobook.cs — Zune's audiobook page (podcast pages v2, concept `bookZune`) ────────────────────────
//
//   ZunePodcastKit.Page (one scroller over the page column)
//   └─ the book's name (120 light, lowercase, bleeding under the fade; 80 wrapping at Compact) and its subtitle (28/36 light, tertiary)
//      the pivots: chapters N · about · more by the author
//      the hero: the flat square cover · [the accent label (the kind word, a link to Browse › Audiobooks · "included in premium") · THE BIG NUMBER (the
//                whole book's percentage at 72, with the time left and the chapter beside it, the live line under it; the length before you start;
//                "finished" after) · continue / start / listen again (+ the sample before you start) · the speed · the sleep timer · "by … narrated by …" ·
//                in your library / download / share / ... · the premium line (check hours left, top up) or the price and buy]
//      the pivot's body:
//        chapters  the book line (the whole book cut by chapter length, filled to your place) over the contents page (number, name, dot leaders, the
//                  time the chapter starts; a 2-DIP margin line: brighter once read, the accent on the current one, which carries its time left)
//        about     About this book (the house rich text, "read more"), the sample, the facts, the rating (or "you finished this book · how was it?")
//        more      the house cards
//
// The live place binds only in the leaves that move. Loading: the name as far as the page already knows it, over the same column of
// `AudiobookView.Placeholder`, derived flat. Numbers: `ZunePodcastRules`.

using System.Collections.Immutable;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using static FluentGpu.Dsl.Ui;
using K = Wavee.Themes.Zune.ZunePodcastKit;
using Z = Wavee.Themes.Zune.ZunePodcastRules;

namespace Wavee.Themes.Zune;

/// <summary>Zune's audiobook page.</summary>
internal static class ZunePodcastAudiobook
{
    public static Element Template(AudiobookPageProps p, in ViewContext ctx)
        => new BoxEl { Direction = 1, Grow = 1f, MinHeight = 0f, MinWidth = 0f, Children = [Embed.Comp(p, static () => new PageHost()) with { Key = "zune-podcast-audiobook" }] };

    enum Pivot { Chapters, About, More }

    /// <summary>What the loading page is derived from. No subtitle: many books have none, and only the book can say.</summary>
    static readonly AudiobookView s_seed = AudiobookView.Placeholder with { Subtitle = "" };

    sealed class PageHost : Component
    {
        readonly Signal<int> _pivot = new(0);
        Action<int>? _select;

        /// <summary>How many lines of the name (the title, then the subtitle) stand over the loading region: the ones the page could say when it began to
        /// load, because a card or the library's list had. They are the same elements once the book lands, so they stay put. A line that only the
        /// book's own answer brings comes in with the rest, inside the region: over it, it would push down the placeholder that is fading out.</summary>
        int _standing = 2;
        bool _loading;

        public override Element Render()
        {
            var p = UseProps<AudiobookPageProps>();
            var facts = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal)).Value.Tiers;
            bool embedded = UseContext(PodcastPagePlace.Embedded);
            // The library supplies the measured pane's content tier and already owns its gutters.
            var lay = embedded ? ZunePodcastTiers.For(facts.Content) : ZunePodcastTiers.Of(in facts);
            float gutter = embedded ? 0f : ZuneTiers.GutterOf(in facts);
            _select ??= i => _pivot.Value = i;
            var v = p.View.Value;
            bool loading = v.Load == PodcastLoad.Pending;
            if (loading && !_loading) _standing = v.Title.Length == 0 ? 0 : v.Subtitle.Length == 0 ? 1 : 2;
            _loading = loading;
            // Nothing of the book is here to stand beside the error: it has the whole page (the library's column), where the podcast's stands.
            if (v.Load == PodcastLoad.Failed)
                return embedded ? Controls.Vacancy(Controls.VacancyVoice.Error, Controls.VacancyScale.Compact, onAction: p.Retry)
                    : ZuneDetailKit.PageVacancy(Controls.Vacancy(Controls.VacancyVoice.Error, onAction: p.Retry), gutter);
            bool playing = p.Playing.Value;
            int pivot = _pivot.Value;
            if (pivot == (int)Pivot.More && v.Similar.IsDefaultOrEmpty) pivot = (int)Pivot.Chapters;

            Element[] Name(AudiobookView of) => of.Subtitle.Length == 0
                ? [K.Title(of.Title, lay, gutter, embedded)]
                : [K.Title(of.Title, lay, gutter, embedded), K.Sub(of.Subtitle, gutter, embedded)];
            // What comes in with the book: the lines of the name nobody had said yet, the pivots, the hero and the pivot's body.
            Element Rest(AudiobookView of, int lit, Element column)
            {
                var name = Name(of);
                return new BoxEl
                {
                    Direction = 1, MinWidth = 0f,
                    Children = [.. name[Math.Min(_standing, name.Length)..], K.Pivots("zb-pivots", PivotsOf(of), lit, _select, lay, gutter, embedded), column],
                };
            }

            Action? openFull = UseContext(PodcastPagePlace.OpenFull);   // in another page's column (the library's): the way to the book's own page
            Element real = Rest(v, pivot, Column(v, p, lay, playing, pivot, openFull));
            var region = new SkelRegionEl(
                Pending: () => p.View.Value.Load == PodcastLoad.Pending, Failed: static () => false,
                Content: () => real, ShimmerSource: () => Rest(s_seed, (int)Pivot.Chapters, Column(s_seed, p, lay, false, (int)Pivot.Chapters)),
                OnFailed: null, Reveal: SkelReveal.Soft, Style: SkeletonStyle.Default with { DeriveComponents = true }, Group: null, SmoothResize: false);
            var said = Name(v);
            return K.Page(p.RouteKey, new BoxEl
            {
                Key = "zune-book-column", Direction = 1, MinWidth = 0f, Children = [.. said[..Math.Min(_standing, said.Length)], region],
            }, gutter);
        }

        static ImmutableArray<K.PivotItem> PivotsOf(AudiobookView v)
        {
            var items = ImmutableArray.CreateBuilder<K.PivotItem>(3);
            // The count is the book's own as soon as something states it (before the chapters themselves are here), never the placeholder's. While it is on
            // its way it keeps the room of two figures, what most books take: the chapters land a moment after the book, and "about" stays where it is.
            int chapterCount = v.Load == PodcastLoad.Pending ? 0 : Math.Max(v.ChapterCount, v.Chapters.Length);
            items.Add(new K.PivotItem(Loc.Get(Strings.Podcast.Pages.Chapters),
                chapterCount > 0 ? chapterCount.ToString(System.Globalization.CultureInfo.CurrentCulture) : v.ChaptersUnsized ? "\u2007\u2007" : ""));
            items.Add(new K.PivotItem(Loc.Get(Strings.Podcast.Pages.About), ""));
            if (!v.Similar.IsDefaultOrEmpty) items.Add(new K.PivotItem(Loc.Get(Strings.Podcast.Pages.MoreByTheAuthor), ""));
            return items.ToImmutable();
        }
    }

    static Element Column(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay, bool playing, int pivot, Action? openFull = null)
    {
        Element body = (Pivot)pivot switch
        {
            Pivot.About => K.Body("zb-body:about", About(v, p, lay)),
            Pivot.More => K.Body("zb-body:more", K.Cards("zb-more", v.Similar, p.OpenUri, lay.Stacked, p.SimilarMenu, p.PlaySimilar)),
            _ => K.Body("zb-body:chapters", new BoxEl { Direction = 1, Gap = Z.SectionGap, MinWidth = 0f, Children = [BookLine(v, p, lay), Contents(v, p, lay)] }),
        };
        return new BoxEl { Direction = 1, MinWidth = 0f, Children = [Hero(v, p, lay, playing, openFull), body] };
    }

    // ══ THE HERO ════════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element Hero(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay, bool playing, Action? openFull)
    {
        Element art = new BoxEl
        {
            Key = "zb-art", Width = lay.Art, Height = lay.Art, Shrink = 0f, AlignSelf = FlexAlign.Start, Layout = ZuneMotion.GroupResize, Draggable = p.CoverDrag,
            Children = [Controls.Artwork(v.ArtUrl, lay.Art, lay.Art, 0f, decodePx: (int)(lay.Art * 2f))],
        };
        var main = new List<Element>(7) { Label(v, p, lay.Target), Big(v, p), Up(v, p, lay, playing) };
        if (v.Authors.Length + v.Narrators.Length > 0) main.Add(Byline(v, p.OpenUri));
        // The hero's last line (the plan's, or the price) can leave when a late price answer lands. Its slot, the gap above it included, eases to the new
        // height on the buttons' clock: where the line goes as the sample comes, the body moves once, by the difference.
        var premium = Premium(v, p, lay);
        main.Add(new BoxEl
        {
            Key = "zb-foot", Direction = 1, MinWidth = 0f,
            Children =
            [
                Commands(v, p, lay, openFull),
                new BoxEl
                {
                    Key = "zb-offer", Direction = 1, MinWidth = 0f, Padding = new Edges4(0f, premium is null ? 0f : Z.HeroLineGap, 0f, 0f),
                    Layout = ZuneMotion.AnswerResize, Children = premium is null ? [] : [premium],
                },
            ],
        });
        return new BoxEl
        {
            Key = "zb-hero", Direction = (byte)(lay.Stacked ? 1 : 0), Gap = lay.Stacked ? Z.HeroRowGap : Z.HeroColGap, MinWidth = 0f,
            AlignItems = lay.Stacked ? FlexAlign.Stretch : FlexAlign.Start, Margin = new Edges4(0f, 0f, 0f, Z.HeroBottom), Layout = ZuneMotion.GroupResize,
            Children = [art, new BoxEl { Direction = 1, Gap = Z.HeroLineGap, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Children = main.ToArray() }],
        };
    }

    /// <summary>"audiobook · included in premium · Self-Help · …": the kind word links to Browse › Audiobooks where Wavee routes it; each genre is a
    /// link that searches its words (the genre ids name no page Wavee opens).</summary>
    static Element Label(AudiobookView v, AudiobookPageProps p, float target)
    {
        var parts = new List<Element>(3);
        if (v.Kind.Length > 0)
            parts.Add(v.KindRoute is { Length: > 0 } route ? K.Link("zb-kind", v.Kind, () => p.OpenRoute(route), 0f) : K.Label(v.Kind));
        if (v.Included && v.IncludedTag.Length > 0) parts.Add(K.Label(v.IncludedTag));
        if (v.Genres.Length > 0) parts.Add(K.WordLinks("zb-genre", v.Genres, p.OpenGenre, target, leadDot: parts.Count > 0));
        return K.Meta("zb-label", parts);
    }

    /// <summary>The words beside the big number, or under it where the row breaks. The numbers land after the words, and are seldom exactly as wide as the
    /// place held for them: the words then slide to their new place, and what is pushed aside is revealed there.</summary>
    static BoxEl Beside(params Element[] said) => new()
    {
        Key = "zb-beside", Direction = 0, MinWidth = 0f, Shrink = 1f, Margin = new Edges4(0f, 0f, 0f, Z.BigGap / 2f), Layout = ZuneMotion.GroupResize, Children = said,
    };

    /// <summary>The big number: the percentage (72) with the time left and the chapter beside it and the live line under it; the length before you
    /// start; "finished" after.</summary>
    static Element Big(AudiobookView v, AudiobookPageProps p)
    {
        var place = p.Place;
        TextEl big = new("")
        {
            FontFamily = R.Type.Panorama("").FontFamily, Size = Z.BigSize, LineHeight = Z.BigLine, Weight = Z.BigWeight,
            Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f,
        };
        TextEl words = new("")
        {
            Size = Z.BigWordsSize, LineHeight = Z.BigWordsLine, Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), Wrap = TextWrap.Wrap,
            MinWidth = 0f, Shrink = 1f,
        };
        var kids = new List<Element>(2);
        switch (v.State)
        {
            case AudiobookState.InProgress:
                string chapterN = K.Glue(v.UpTitle), chapterName = v.UpName;
                kids.Add(new BoxEl
                {
                    Key = "zb-big", Direction = 0, Gap = Z.BigGap, AlignItems = FlexAlign.End, Wrap = true, MinWidth = 0f,
                    Children =
                    [
                        big with { Text = Prop.Of(() => place.Value.Percent ?? "") },
                        // The theme's words ("3 hr left · chapter 4 of 12 ·", lowered) and the chapter's name (as written) on ONE line, the name ellipsised.
                        // While the time left is on its way its place stands empty, without the dot, and the chapter where it will stay.
                        Beside(
                            words with
                            {
                                Text = Prop.Of(() =>
                                {
                                    string left = place.Value.Left;
                                    return (string.IsNullOrWhiteSpace(left) ? left : left + K.Dot) + chapterN;
                                }),
                                Wrap = TextWrap.NoWrap, MaxLines = 1, Shrink = 0f,
                            },
                            words with { Text = chapterName, Case = TextCase.AsWritten, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f }),
                    ],
                });
                kids.Add(new BoxEl { Direction = 0, MaxWidth = Z.BookBarMax, MinWidth = 0f, Children = [K.Line(() => place.Value.Fraction) with { Grow = 1f }] });
                break;
            case AudiobookState.Finished:
                kids.Add(new BoxEl
                {
                    Key = "zb-big", Direction = 0, Gap = Z.BigGap, AlignItems = FlexAlign.End, Wrap = true, MinWidth = 0f,
                    Children = [big with { Text = Loc.Get(Strings.Podcast.Pages.Finished) }, words with { Text = K.Glue(v.UpSub), Margin = new Edges4(0f, 0f, 0f, Z.BigGap / 2f) }],
                });
                break;
            default:
                // The number of chapters joins the length once it is known. A blank held for it could take a second line, which the listener's place gives back
                // when it lands: what stands under the number would go up and then down again.
                TextEl length = big with { Text = v.UpTitle };
                kids.Add(new BoxEl
                {
                    Key = "zb-big", Direction = 0, Gap = Z.BigGap, AlignItems = FlexAlign.End, Wrap = true, MinWidth = 0f,
                    Children = string.IsNullOrWhiteSpace(v.UpSub) ? [length] : [length, Beside(words with { Text = K.Glue(v.UpSub) })],
                });
                break;
        }
        // The block changes form when the listener's place lands after the page (the length, then the percentage over the book's bar): its height
        // eases and what stands under it rides the re-solve, instead of stepping down.
        return new BoxEl { Key = "zb-where", Direction = 1, Gap = Z.UpSubGap, MinWidth = 0f, Layout = ZuneMotion.AnswerResize, Children = kids.ToArray() };
    }

    static Element Up(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay, bool playing)
    {
        float h = lay.Target;
        string glyph = playing ? ZunePlayerLayout.PauseSolid : v.State == AudiobookState.Finished ? Icons.Refresh : ZunePlayerLayout.PlaySolid;
        string word = playing ? Loc.Get(Strings.Podcast.Pages.Pause) : v.PrimaryLabel;
        // The primary's word follows the listener's place, and the sample stands beside it only until the book is started: both can land after the page.
        // Each button glides to its new box and shoves its neighbours along; where they take a second line, the block's height eases as the place's does,
        // unclipped: a button on its way between the lines would lose its edge.
        var primary = K.Button("zb-primary", word, glyph, p.Play, h, v.PrimaryAccent, fill: lay.PrimaryFills) with { Layout = Design.Reveal.Shift };
        var first = new List<Element>(2) { primary };
        if (v.State == AudiobookState.NotStarted && v.SampleId is not null)
            first.Add(K.Button("zb-sample", v.SampleButton, Icons.Play, p.PlaySample, h) with { Layout = Design.Reveal.Join });
        var tools = new List<Element>(2)
        {
            K.Menu("zb-speed", p.SpeedLabel, null, null, p.SpeedMenu, h, true, Loc.Get(Strings.Podcast.Pages.Speed)),
            K.Menu("zb-sleep", p.SleepLabel, p.SleepOn, Icons.Moon, p.SleepMenu, h, lay.Words, Loc.Get(Strings.Podcast.Pages.SleepTimer)),
        };
        // ONE tree at every tier (a crossing keeps the buttons): the primary's line and the tools' line, side by side or stacked.
        return new BoxEl
        {
            Key = "zb-up", Direction = (byte)(lay.Stacked ? 1 : 0), Gap = Z.CommandGap, Wrap = !lay.Stacked, AlignItems = lay.Stacked ? FlexAlign.Stretch : FlexAlign.Center,
            MinWidth = 0f, Layout = ZuneMotion.AnswerResize with { ReflowUnclipped = true },
            Children =
            [
                new BoxEl { Key = "zb-up:play", Direction = 0, Gap = Z.CommandGap, MinWidth = 0f, Children = first.ToArray() },
                new BoxEl { Key = "zb-up:tools", Direction = 0, Gap = Z.CommandGap, MinWidth = 0f, Layout = Design.Reveal.Shift, Children = tools.ToArray() },
            ],
        };
    }

    /// <summary>"by imogen hartley   narrated by daniel osei": the words lowercase and tertiary, the names in the primary ink, links where they have a page.</summary>
    static Element Byline(AudiobookView v, Action<string> open)
    {
        var kids = new List<Element>(2);
        if (v.Authors.Length > 0) kids.Add(Credit(v.ByLabel, v.Authors, open));
        if (v.Narrators.Length > 0) kids.Add(Credit(v.NarratedByLabel, v.Narrators, open));
        return new BoxEl { Key = "zb-byline", Direction = 0, Wrap = true, Gap = Z.BylineGap, MinWidth = 0f, Children = kids.ToArray() };
    }

    static Element Credit(string label, ImmutableArray<AudiobookPersonVm> people, Action<string> open)
    {
        var kids = new List<Element>(people.Length + 1) { Byword(label) with { Color = Tok.TextTertiary } };
        for (int i = 0; i < people.Length; i++)
        {
            var person = people[i];
            string uri = person.Uri;
            var name = Byword(i < people.Length - 1 ? person.Name + "," : person.Name) with { Case = TextCase.AsWritten };   // a name, as written
            kids.Add(uri.Length == 0 ? name : new BoxEl
            {
                Key = "zb-credit:" + uri, Shrink = 0f, Cursor = CursorId.Hand, Role = AutomationRole.Hyperlink, Focusable = true, AllowFocusOnInteraction = false,
                OnClick = () => open(uri), Children = [name with { HoverColor = Tok.TextSecondary, PressedColor = Tok.TextTertiary }],
            });
        }
        return new BoxEl { Direction = 0, Gap = Z.MetaGap, AlignItems = FlexAlign.Center, Shrink = 0f, Children = kids.ToArray() };
    }

    static TextEl Byword(string text) => new(text)
    {
        Size = Z.BylineSize, LineHeight = Z.BylineLine, Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label), Wrap = TextWrap.NoWrap, MaxLines = 1, Shrink = 0f,
    };

    static Element Commands(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay, Action? openFull)
    {
        float h = lay.Target;
        string download = Loc.Get(Strings.Podcast.Pages.Download);
        var kids = new List<Element>(4)
        {
            K.Button("zb-library", v.LibraryLabel, v.InLibrary ? Icons.Check : Icons.Add, p.ToggleLibrary, h, on: v.InLibrary),
            K.Named(K.Button("zb-download", null, Icons.Download, p.Download, h), download, false),
        };
        if (p.Share is { } share) kids.Add(K.Named(K.Button("zb-share", null, Icons.Share, share, h), Loc.Get(Strings.Podcast.Pages.Share), false));
        kids.Add(K.More("zb-more-cmd", p.Menu, h));
        if (openFull is not null) kids.Add(K.Button("cmd:view-details", Loc.Get(Strings.Library.ViewDetails), Icons.OpenInNewWindow, openFull, h));
        return new BoxEl { Key = "zb-cmds", Direction = 0, Gap = Z.CommandGap, Wrap = true, AlignItems = FlexAlign.Center, MinWidth = 0f, Children = kids.ToArray() };
    }

    /// <summary>The premium line (the allowance: what it includes, "check hours left" and "top up hours", both in the browser), or the price, the list
    /// price struck through and "buy audiobook".</summary>
    static Element? Premium(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay)
    {
        var kids = new List<Element>(4);
        if (v.Included)
        {
            if (v.PremiumLine.Length == 0) return null;
            kids.Add(R.Type.TrackMeta(K.Glue(v.PremiumLine)) with { Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), Wrap = TextWrap.Wrap, Shrink = 1f, MinWidth = 0f });
            kids.Add(K.Link("zb-hours", v.CheckHoursLabel, p.CheckHours, lay.Target));
            kids.Add(K.Link("zb-topup", v.TopUpLabel, p.TopUp, lay.Target));
        }
        else
        {
            if (v.Price.Length > 0) kids.Add(R.Type.TrackTitle(v.Price) with { Weight = Z.Strong });
            if (v.ListPrice.Length > 0) kids.Add(R.Type.TrackMeta(v.ListPrice) with { Color = Tok.TextTertiary, Strikethrough = true });
            if (v.BuyLabel.Length > 0 && p.Buy is { } buy) kids.Add(K.Button("zb-buy", v.BuyLabel, null, buy, lay.Target));
            if (kids.Count == 0) return null;
        }
        return new BoxEl { Key = "zb-premium", Direction = 0, Wrap = true, Gap = Z.PremiumGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Children = kids.ToArray() };
    }

    // ══ THE BOOK LINE ═══════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element BookLine(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay)
    {
        var place = p.Place;
        bool progress = v.State == AudiobookState.InProgress;
        TextEl right = progress
            ? new TextEl("") { Text = Prop.Of(() => place.Value.InLeft), Size = Z.CountSize, LineHeight = Z.CountLine, Color = Tok.TextSecondary, Shrink = 0f, Case = R.Case.For(LabelKind.Label) }
            : new TextEl(v.LineRight) { Size = Z.CountSize, LineHeight = Z.CountLine, Color = Tok.TextSecondary, Shrink = 0f, Case = R.Case.For(LabelKind.Label) };
        var head = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Z.LineGap, MinWidth = 0f,
            Children =
            [
                // "the whole book · 12 chapters, drawn to length": the theme's words, lowered by the label role.
                new BoxEl
                {
                    Direction = 0, Grow = 1f, Shrink = 1f, MinWidth = 0f, AlignItems = FlexAlign.Center,
                    Children =
                    [
                        LineWord(v.LineTitle) with { Color = Tok.TextPrimary, Shrink = 0f },
                        LineWord(" " + v.LineSub) with { Color = Tok.TextTertiary, Shrink = 1f, Trim = TextTrim.CharacterEllipsis },
                    ],
                },
                right,
            ],
        };
        var view = p.View;
        // Drawn to length once no length is still to come (the chapters land before their lengths: segments cut evenly would be re-cut under the eye).
        // Until then the band stands empty, and the segments fade in where they belong. After a refusal or a server fault it stays empty, and the page
        // stops saying that it loads. A region's own run can come before the page's re-render hands it new closures, so what it mounts reads the view as it
        // is NOW.
        Element segments = new SkelRegionEl(
            Pending: () => !view.Value.LineKnown, Failed: () => view.Value.LineStopped,
            Content: () => SegmentsOf(view.Value, p, lay), ShimmerSource: static () => new BoxEl { Height = Z.MapBand },
            OnFailed: static () => new BoxEl { Height = Z.MapBand },
            Reveal: SkelReveal.FadeOnly, Style: SkeletonStyle.Default, Group: null, SmoothResize: false);
        return new BoxEl { Key = "zb-line", Direction = 1, Gap = Z.LineGap, MinWidth = 0f, Children = [head, segments] };
    }

    static Element SegmentsOf(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay)
    {
        var place = p.Place;
        var chapters = v.Chapters;
        var play = p.PlayChapter;
        bool finished = v.State == AudiobookState.Finished;
        bool seek = !lay.Stacked;
        return Responsive.Of(w => Segments(w, chapters, place, play, finished, seek));
    }

    static TextEl LineWord(string text) => new(text)
    {
        FontFamily = R.Type.Pivot("").FontFamily, Size = Z.MapHeadSize, LineHeight = Z.MapHeadLine, Weight = Z.Light, Case = R.Case.For(LabelKind.Label),
        Wrap = TextWrap.NoWrap, MaxLines = 1, MinWidth = 0f,
    };

    static Element Segments(float width, ImmutableArray<AudiobookChapterVm> chapters, IReadSignal<AudiobookPlace> place, Action<int> play, bool finished, bool seek)
    {
        // A chapter that has no length is left out, as the book's length and its percentage leave it out.
        int n = chapters.Length, drawn = 0;
        long total = 0;
        foreach (var c in chapters) if (c.LengthMs > 0) { drawn++; total += c.LengthMs; }
        if (drawn == 0 || width <= 0f) return new BoxEl { Height = Z.MapBand };
        float avail = Math.Max(0f, width - Z.SegGap * (drawn - 1));
        var widths = new float[n];
        float sum = 0f;
        for (int i = 0; i < n; i++) if (chapters[i].LengthMs > 0) { widths[i] = Math.Max(Z.SegMin, avail * chapters[i].LengthMs / total); sum += widths[i]; }
        float scale = sum > avail && sum > 0f ? avail / sum : 1f;
        var kids = new List<Element>(drawn);
        for (int i = 0; i < n; i++)
        {
            if (chapters[i].LengthMs <= 0) continue;
            float segW = widths[i] * scale;
            int index = i;
            bool done = chapters[i].Done;
            var fill = new BoxEl
            {
                Width = Prop.Of(() =>
                {
                    var pl = place.Value;
                    return segW * (finished || done ? 1f : pl.Current == index ? pl.CurrentFill : 0f);
                }),
                Height = Z.SegH, Fill = finished ? Prop.Of(static () => Tok.TextTertiary) : Prop.Of(static () => Tok.AccentDefault),
            };
            var seg = new BoxEl
            {
                Key = "zb-seg:" + i, Width = segW, Height = Z.MapBand, Shrink = 0f, Direction = 1, Justify = FlexJustify.Center,
                Children = [new BoxEl { Width = segW, Height = Z.SegH, ClipToBounds = true, Fill = Prop.Of(static () => Tok.TextPrimary with { A = Z.SegTrackAlpha }), Children = [fill] }],
            };
            kids.Add(ToolTip.Wrap(seek
                ? seg with
                {
                    Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true, OnClick = () => play(index),
                    Fill = ColorF.Transparent, HoverFill = Prop.Of(static () => Tok.TextPrimary with { A = Z.RowHoverAlpha }),
                }
                : seg with { HitTestVisible = false }, chapters[i].Label));
        }
        return new BoxEl { Direction = 0, Gap = Z.SegGap, Height = Z.MapBand, Children = kids.ToArray() };
    }

    // ══ THE CONTENTS PAGE ═══════════════════════════════════════════════════════════════════════════════════════════════════

    static Element Contents(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay)
    {
        var head = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.End, Gap = Z.LineGap, MinWidth = 0f, Padding = new Edges4(0f, 0f, 0f, Z.FactsRowGap),
            Children =
            [
                K.Heading(v.ContentsTitle) with { Shrink = 0f },
                R.Type.TrackMeta(v.ContentsSub) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), Grow = 1f, Shrink = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                R.Type.TrackMeta(v.StartsAtLabel) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), Shrink = 0f },
            ],
        };
        var view = p.View;
        // The rows do not hold the page. While they are on their way their place is held by as many placeholder rows as the book has chapters (the
        // loading page's twelve until something says how many), and they arrive in it one behind the other.
        // A region's own run can come before the page's re-render hands it new closures, so what it mounts reads the view as it is NOW: rows that
        // arrive are there when the reveal looks for them.
        Element rows = new SkelRegionEl(
            Pending: () => view.Value.ChaptersPending, Failed: static () => false,
            Content: () => Rows(view.Value.Chapters, view.Value, p), ShimmerSource: () => Rows(view.Value.HeldChapters(), view.Value, p), OnFailed: null,
            Reveal: SkelReveal.StaggerRows, Style: SkeletonStyle.Default, Group: null, SmoothResize: true);
        return new BoxEl { Key = "zb-contents", Direction = 1, MinWidth = 0f, Children = [head, rows] };
    }

    static Element Rows(ImmutableArray<AudiobookChapterVm> chapters, AudiobookView v, AudiobookPageProps p)
    {
        var kids = new Element[chapters.Length];
        for (int i = 0; i < kids.Length; i++) kids[i] = Row(chapters[i], v, p);
        return new BoxEl { Key = "zb-rows", Direction = 1, MinWidth = 0f, Children = kids };
    }

    static Element Row(AudiobookChapterVm c, AudiobookView v, AudiobookPageProps p)
    {
        bool cur = v.Current == c.Index && v.State == AudiobookState.InProgress;
        bool done = c.Done || v.State == AudiobookState.Finished;
        var place = p.Place;
        int index = c.Index;
        Prop<ColorF> margin = cur ? Prop.Of(static () => Tok.AccentDefault)
            : done ? Prop.Of(static () => Tok.TextPrimary with { A = Z.MarginDoneAlpha }) : Prop.Of(static () => Tok.TextPrimary with { A = Z.MarginRestAlpha });
        var name = new TextEl(c.Name)
        {
            FontFamily = R.Type.Pivot("").FontFamily, Size = c.Matter ? Z.MatterSize : Z.ContentsNameSize, LineHeight = Z.ContentsNameLine, Weight = Z.Light,
            Color = cur ? Prop.Of(static () => R.Ink.AccentDecor) : done || c.Matter ? (Prop<ColorF>)Tok.TextTertiary : Tok.TextPrimary,
            Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
        };
        // The dots lead to the chapter's start: there are none until it is known (a chapter's name lands before its place in the book).
        var leader = new BoxEl
        {
            Height = Z.LeaderH, Grow = 1f, MinWidth = Z.LeaderMin, AlignSelf = FlexAlign.Center, OffsetY = Z.LeaderLift,
            BorderWidth = c.StartsAt.Length > 0 ? Z.LeaderH : 0f, BorderDashOn = Z.LeaderDot, BorderDashOff = Z.LeaderGapDash,
            BorderColor = Prop.Of(() => Tok.TextPrimary with { A = done ? Z.LeaderDoneAlpha : Z.LeaderAlpha }),
        };
        var left = new TextEl("")
        {
            Text = cur ? Prop.Of(() => place.Value.Current == index ? place.Value.CurrentLeft : "") : "",
            Size = Z.CountSize, LineHeight = Z.CountLine, Color = Prop.Of(static () => R.Ink.AccentDecor), Shrink = 0f, Wrap = TextWrap.NoWrap, Case = R.Case.For(LabelKind.Label),
        };
        var starts = new TextEl(c.StartsAt)
        {
            Size = R.Type.TrackTitle("").Size, LineHeight = R.Type.TrackTitle("").LineHeight, Width = Z.StartsW, Shrink = 0f, Wrap = TextWrap.NoWrap, TextAlign = TextAlign.End,
            Color = cur ? Tok.TextPrimary : done ? Tok.TextTertiary : Tok.TextSecondary,
        };
        var number = new TextEl(c.Number)
        {
            FontFamily = R.Type.Pivot("").FontFamily, Size = Z.ChNumSize, LineHeight = Z.ChNumLine, Weight = Z.Light, Width = Z.ContentsNumW, Shrink = 0f,
            Wrap = TextWrap.NoWrap, TextAlign = TextAlign.End, Color = cur ? Prop.Of(static () => R.Ink.AccentDecor) : (Prop<ColorF>)Tok.TextTertiary,
        };
        return new BoxEl
        {
            Key = "zb-row:" + c.Index, Direction = 0, MinHeight = Z.ContentsRowMin, MinWidth = 0f,
            Fill = ColorF.Transparent, HoverFill = Prop.Of(static () => Tok.TextPrimary with { A = Z.RowHoverAlpha }),
            PressedFill = Prop.Of(static () => Tok.TextPrimary with { A = Z.RowPressedAlpha }),
            Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true, OnClick = () => p.PlayChapter(index),
            Children =
            [
                new BoxEl { Width = Z.MarginW, AlignSelf = FlexAlign.Stretch, Fill = margin, Shrink = 0f },
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center, Gap = Z.ContentsGap, Grow = 1f, MinWidth = 0f, Padding = new Edges4(Z.ContentsPadL, 0f, 0f, 0f),
                    Children = [number, name, leader, left, starts],
                },
            ],
        };
    }

    // ══ ABOUT ═══════════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element About(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay)
    {
        var kids = new List<Element>(5);
        if (v.AboutHtml.Length > 0)
            kids.Add(Controls.ExpandableRichTextFlex(v.AboutHtml, Z.BodySize, Tok.TextSecondary, R.Ink.AccentDecor, Z.AboutLines, "zb-about-text", p.OpenRoute));
        if (v.SampleId is not null)
            kids.Add(new BoxEl
            {
                Key = "zb-sample-row", Direction = 0, AlignItems = FlexAlign.Center, Gap = Z.SampleGap, MinWidth = 0f,
                Children =
                [
                    K.Named(K.Button("zb-sample-play", null, ZunePlayerLayout.PlaySolid, p.PlaySample, lay.Target), v.SampleButton, false),
                    new BoxEl
                    {
                        Direction = 1, Grow = 1f, MinWidth = 0f,
                        Children =
                        [
                            R.Type.TrackTitle(v.SampleTitle) with { Case = R.Case.For(LabelKind.Label) },
                            R.Type.TrackMeta(v.SampleSub) with { Case = R.Case.For(LabelKind.Label), Wrap = TextWrap.Wrap, MinWidth = 0f },
                        ],
                    },
                ],
            });
        if (v.Facts.Length > 0) kids.Add(K.Facts("zb-facts", v.Facts));
        if (Rating(v, p, lay) is { } rating) kids.Add(rating);
        return new BoxEl { Key = "zb-about", Direction = 1, Gap = Z.SectionGap, MinWidth = 0f, MaxWidth = Z.AboutMax, Children = kids.ToArray() };
    }

    static Element? Rating(AudiobookView v, AudiobookPageProps p, ZunePodcastLayout lay)
    {
        var state = p.RateState;
        if (v.State == AudiobookState.Finished)
        {
            // "How was it?": the stars inline, holding the listener's own rating; the note says why they are off, the write in flight or its failure.
            var rs = state.Value;
            var lines = new List<Element>(3) { K.Heading(v.FinishedTitle) };
            if (v.FinishedSub.Length > 0) lines.Add(R.Type.TrackMeta(v.FinishedSub) with { Case = R.Case.For(LabelKind.Label) });
            if (rs.Note.Length > 0)
                lines.Add(R.Type.TrackMeta(rs.Note) with
                {
                    Case = R.Case.For(LabelKind.Label), Wrap = TextWrap.Wrap, MinWidth = 0f, Color = rs.Failed ? Tok.SystemFillCritical : Tok.TextSecondary,
                });
            return new BoxEl
            {
                Key = "zb-rate", Direction = 1, Gap = Z.FactsRowGap, MinWidth = 0f,
                Children = [.. lines, Controls.StarRow(rs.Mine, rs.Enabled ? p.Rate : null, Z.RatingStar, static () => R.Ink.AccentDecor)],
            };
        }
        if (v.Rating.Length == 0) return null;
        var column = new List<Element>(2) { Controls.StarRow((int)MathF.Round(float.TryParse(v.Rating, out float r) ? r : 0f), null, Z.RatingStar) };
        if (v.RatingsLine.Length > 0 || v.MyRating > 0) column.Add(K.MetaWord(v.RatingsLine) with { Text = Prop.Of(() => state.Value.Line) });
        Element rate = v.State == AudiobookState.InProgress
            ? Controls.RateFlyout("zb-rate-flyout", K.Button("zb-rate-btn", v.RateLabel, null, static () => { }, lay.Target), state, p.Rate, Z.RatingStar,
                static () => R.Ink.AccentDecor, PopupChrome.Flyout)
            : K.Button("zb-rate-btn", v.RateLabel, null, null, lay.Target);
        return new BoxEl
        {
            Key = "zb-rate", Direction = 0, Gap = Z.SectionHeadGap, AlignItems = FlexAlign.Center, Wrap = true, MinWidth = 0f,
            Children = [R.Type.Heading(v.Rating) with { Shrink = 0f }, new BoxEl { Direction = 1, Shrink = 0f, Children = column.ToArray() }, rate],
        };
    }
}
