// ── Themes/WinUi/Structure/Views/Podcast/WinUiPodcastAudiobook.cs — WinUI's audiobook page (podcast pages v2, concept page "Audiobook") ─────────────
//
// The concept's WinUI variant, "Chapters as: Line + contents":
//
//   WinUiPodcastKit.Page (the scroller over the cover-tone wash)
//   └─ column on the frame's gutter
//      ├─ THE HERO   (the page's pinned head: its cover, title and button travel into WinUI's 48 bar) the 200 / 152 / 104 book cover · "Audiobook · genres" + the "Included in Premium" tag · the title (Title Large; 28 Small, 20 Compact) ·
//      │             the subtitle on its own line (18/24 secondary) · "By … Narrated by …" · ★ rating (count) · length · N chapters · year;
//      │             top right: In Your Library / Download / Share / More; the up row: Start / Continue / Listen again (accent unless finished) + Sample ·
//      │             5 min (not started) + the label (Chapter N of M · name / the bar + "% · time left in the book" / Finished) + the speed and sleep timer.
//      ├─ THE PREMIUM LINE   the headphones glyph · "Included in Premium · 12 h a month, renews 12 Dec" · Check hours left · Top up hours
//      │                     (or, for a book for sale: the price, the list price struck through, Buy audiobook)
//      ├─ THE COLUMNS  ≥ 1008: [the book line over the contents page] beside the 380 About card; narrower: one column, About first until started
//      └─ "More by <author> and similar books" (the kit's cards)
//
// Loading: one SkelRegionEl over the same column built from `AudiobookView.Placeholder` (flat fills at the loaded geometry).
// Numbers: `WinUiPodcastAudiobookRules` and the tier record `WinUiAudiobookLayout`.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using AB = Wavee.Themes.WinUi.WinUiPodcastAudiobookRules;
using K = Wavee.Themes.WinUi.WinUiPodcastKitRules;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's audiobook page.</summary>
internal static class WinUiPodcastAudiobook
{
    public static Element Template(AudiobookPageProps p, in ViewContext ctx)
        => new BoxEl { Direction = 1, Grow = 1f, MinWidth = 0f, Children = [Embed.Comp(p, static () => new PageHost())] };

    sealed class PageHost : Component
    {
        /// <summary>The page scroller's handle: the contents page windows its rows on it (only the rows near the viewport mount).</summary>
        readonly ScrollHandle _scroll = new();

        /// <summary>The single column's order (About first for a book not started), decided once per book when the page first shows it. A
        /// listener's place can land after the page (a cold open) or change on it (pressing Start): re-ordering then took the card being read
        /// away to the foot of the contents.</summary>
        string _orderFor = "";
        bool _aboutFirst = true;

        /// <summary>The free sample stood beside the play button when the page was last drawn. One that comes to a page already up joins that row.</summary>
        bool _sampled;

        public override Element Render()
        {
            var p = UseProps<AudiobookPageProps>();
            var facts = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal)).Value.Tiers;
            var lay = WinUiAudiobookLayout.Of(facts.Content);
            float inset = WinUiTiers.InsetOf(facts);
            var v = p.View.Value;
            // Nothing of the book is here to stand beside the error: it has the whole page, as the podcast page's does.
            if (v.Load == PodcastLoad.Failed)
                return new BoxEl { Key = "podcast-page-failed", Direction = 1, Grow = 1f, MinWidth = 0f, Children = [Controls.Vacancy(Controls.VacancyVoice.Error, onAction: p.Retry)] };
            bool stands = _orderFor == v.Uri;   // the book is on the page: what lands now joins it
            if (v.Load != PodcastLoad.Pending && !stands)
            {
                _orderFor = v.Uri;
                _aboutFirst = v.State == AudiobookState.NotStarted;
            }
            bool sampled = SampleBeside(v), sampleJoins = stands && sampled && !_sampled;
            _sampled = sampled;
            Element real = Column(v, p, lay, inset, _scroll, _aboutFirst, stands ? AB.Late : AB.Block, sampleJoins);
            var region = new SkelRegionEl(
                Pending: () => p.View.Value.Load == PodcastLoad.Pending, Failed: static () => false,
                Content: () => real, ShimmerSource: () => Column(AudiobookView.Placeholder, p, lay, inset, null, true, AB.Block, known: v),
                OnFailed: null, Reveal: SkelReveal.Soft, Style: SkeletonStyle.Default, Group: null, SmoothResize: false);
            Element content = new BoxEl { Direction = 1, MinWidth = 0f, Children = [region] };
            return WinUiPodcastKit.Page(p.RouteKey, v.Tone, Ctx.Provide(WinUiAudiobookParts.PageScroll, (ScrollHandle?)_scroll, content), _scroll);
        }
    }

    // ══ THE COLUMN ══════════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The page's column over <paramref name="v"/>. <paramref name="scroll"/>: the live page's scroller, whose top its head is pinned to. The loading
    /// shimmer's column (over the placeholder) has none, its hero stands still, and it gets the view the page holds while it loads as
    /// <paramref name="known"/>: what that already names stands in the shimmer as itself. <paramref name="part"/>: how a part of the card about the book moves
    /// and comes; <paramref name="sampleJoins"/>: the free sample lands now, beside a play button that is there already.</summary>
    static Element Column(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay, float inset, ScrollHandle? scroll, bool aboutFirst,
        LayoutTransition part, bool sampleJoins = false, AudiobookView? known = null)
    {
        var kids = new List<Element>(3) { Premium(v, p), Columns(v, p, lay, aboutFirst, part) };
        // The similar books stand under the contents: they are drawn once something says how many chapters there are, where they will stay.
        if (v.Similar.Length > 0 && !v.ChaptersUnsized)
        {
            kids.Add(new BoxEl
            {
                Key = AB.MoreKey, Layout = AB.Block, Direction = 1, Gap = AB.SectionBottom, Margin = new Edges4(0f, AB.SectionTop, 0f, 0f), MinWidth = 0f,
                Children = [WinUiPodcastKit.SectionHeader(v.SimilarTitle), WinUiPodcastKit.MoreLikeThis(v.Similar, p.OpenUri, rows: lay.Stacked, p.SimilarMenu, p.PlaySimilar)],
            });
        }
        Element head = scroll is null ? Hero(v, p, lay, inset, known, ShyStage.AtRest)
            : CommonShyHead.Pin("ab-head", Embed.Comp(new HeadProps(v, p, lay, inset, scroll, sampleJoins), static () => new Head()));
        return WinUiPodcastKit.Column(head, inset, K.PageFoot, AB.Block, [.. kids]);
    }

    sealed record HeadProps(AudiobookView V, AudiobookPageProps P, WinUiAudiobookLayout Lay, float Inset, ScrollHandle Scroll, bool SampleJoins);

    /// <summary>The live page's head, pinned to its top: the cover, the title and the button travel into WinUI's bar (<see cref="WinUiShyBar"/>), where the title stands
    /// over "48% · 9 hr left" (it follows the place by the minute).</summary>
    sealed class Head : ShyHeadHost
    {
        HeadProps _h = null!;
        string _caption = "";

        protected override ShyPlace Place()
        {
            _h = UseProps<HeadProps>();
            var left = UseComputed(() => _h.P.Place.Value.BookLeft);
            _caption = _h.V.State == AudiobookState.InProgress ? left.Value : _h.V.BarTitle;
            return new ShyPlace("ab-head", _h.Scroll);
        }

        protected override ShyBar BarAt(float width) => WinUiShyBar.Geometry(width, _h.Inset);

        protected override ShyHead Brings(ShyStage stage)
        {
            string title = _h.V.Title;
            // At Compact the button is as wide as the page: the bar has its own.
            return new ShyHead(stage.WeighTitle(title, TitleOf(title, _h.Lay), WinUiShyBar.TitleRun(title)), _h.Lay.TitleLine, _caption.Length > 0 ? ShyRun.BarOnly : default)
            {
                OwnButtons = _h.Lay.Stacked,
            };
        }

        protected override Element Open(ShyStage stage) => Hero(_h.V, _h.P, _h.Lay, _h.Inset, null, stage, _h.SampleJoins);

        protected override Element Bar(ShyStage stage)
        {
            var (v, p) = (_h.V, _h.P);
            return WinUiShyBar.Of(stage, WinUiPodcastKit.BarContent(stage.Bar, v.ArtUrl, v.Title, _caption, () => Primary(v, p, AB.Control, "bar:play")));
        }
    }

    // ══ THE HERO ════════════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The hero between the gutters, its pieces in <paramref name="stage"/>'s boxes.</summary>
    static Element Hero(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay, float inset, AudiobookView? known, ShyStage stage, bool sampleJoins = false)
    {
        Element cover = Cover(v, lay, p.CoverDrag);
        // Loading, a cover the page already knows (a card's) is no bar: it stands in the shimmer as itself from the first frame and stays put
        // through the reveal, as an album's does, so a card's cover has its landing on the click frame (WinUI flies only to one that is there then).
        if (known is { ArtUrl: not null }) cover = cover.SkelHeld(Cover(known, lay, null));
        cover = stage.Cover("ab-hero:cover", cover) with { AlignSelf = FlexAlign.Start };
        Element eyebrow = stage.Lead("ab-hero:eyebrow", Eyebrow(v, p, lay));
        BoxEl id = Identity(v, p, lay, stage);
        Element cmds = stage.Leaves("ab-hero:commands", Commands(v, p, lay)) with { Shrink = 0f };
        Element up = Up(v, p, lay, stage, sampleJoins);
        BoxEl form;
        if (lay.Stacked)
        {
            form = stage.Holds(new BoxEl
            {
                Key = AB.HeroKey + ":stack", Direction = 1, Gap = lay.RowGap, MinWidth = 0f, Padding = new Edges4(0f, lay.HeroTop, 0f, lay.HeroBottom),
                Children =
                [
                    stage.Holds(new BoxEl
                    {
                        Direction = 0, Gap = lay.ColGap, MinWidth = 0f,
                        Children = [cover, stage.Holds(new BoxEl { Direction = 1, Gap = AB.IdGap, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Children = [eyebrow, id] })],
                    }),
                    up, Glides(cmds, stage),
                ],
            });
        }
        else
        {
        var right = stage.Holds(new BoxEl
        {
            Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, MinHeight = lay.Cover, Gap = lay.RowGap, Justify = FlexJustify.SpaceBetween,
            // The commands share the eyebrow's line only: the title and everything under it take the column's whole width (a title squeezed
            // into a narrow column beside the buttons, owner 2026-11-18).
            Children =
            [
                stage.Holds(new BoxEl
                {
                    Direction = 1, Gap = AB.IdGap, MinWidth = 0f,
                    Children =
                    [
                        stage.Holds(new BoxEl
                        {
                            Direction = 0, Gap = AB.HeroColGap, AlignItems = FlexAlign.Start, MinWidth = 0f,
                            Children = [new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Children = [eyebrow] }, cmds],
                        }),
                        id,
                    ],
                }),
                up,
            ],
        });
        form = stage.Holds(new BoxEl
        {
            Key = AB.HeroKey + ":row", Direction = 0, Gap = lay.ColGap, MinWidth = 0f, Padding = new Edges4(0f, lay.HeroTop, 0f, lay.HeroBottom),
            Children = [cover, right],
        });
        }
        // The two arrangements are different trees: keyed per form under a plain anchor (a slot's lone child ignores its key), they cross-fade on a
        // declared swap family while the anchor eases its height. The gutter stands outside the anchor, so a crossing glides that too.
        return stage.Holds(new BoxEl
        {
            Key = AB.HeroKey, Direction = 1, MinWidth = 0f, Layout = stage.Pinned ? null : AB.Block, Margin = new Edges4(inset, 0f, inset, 0f),
            Children = [form with { Enter = AB.HeroSwap, Exit = AB.HeroSwap, Transition = AB.HeroSwapMotion }],
        });
    }

    /// <summary>The book's cover, the connected flight's landing. The frame's lint guide reads the page's leading edge from the page-title key: the
    /// book's leading edge is its cover (the title sits beside it, as on every detail page), so the cover carries the key.</summary>
    static Element Cover(AudiobookView v, WinUiAudiobookLayout lay, DragSource? drag) => new BoxEl
    {
        Key = WinUiFrameLayout.PageTitleKey, Width = lay.Cover, Height = lay.Cover, Shrink = 0f, AlignSelf = FlexAlign.Start,
        Corners = CornerRadius4.All(AB.CoverRadius), ClipToBounds = true,
        Draggable = drag,
        Children = [Controls.Artwork(v.ArtUrl, lay.Cover, lay.Cover, AB.CoverRadius, decodePx: AB.CoverDecode, connect: Design.MorphKeys.ForUri(v.Uri))],
    };

    /// <summary>The title's run: the one the hero draws and the one the head weighs the bar's title against.</summary>
    static TextEl TitleOf(string title, WinUiAudiobookLayout lay) => TitleLarge(title) with
    {
        Size = lay.TitleSize, LineHeight = lay.TitleLine, Wrap = TextWrap.Wrap, MinWidth = 0f,
    };

    static BoxEl Identity(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay, ShyStage stage)
    {
        TextEl title = TitleOf(v.Title, lay);
        var kids = new List<Element>(4)
        {
            stage.Title("ab-hero:title", title),
        };
        if (v.Subtitle.Length > 0)
            kids.Add(stage.Words("ab-hero:subtitle",
                new TextEl(v.Subtitle) { Size = lay.SubtitleSize, LineHeight = lay.SubtitleLine, Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f }));
        if (v.Authors.Length + v.Narrators.Length > 0) kids.Add(stage.Words("ab-hero:byline", WinUiAudiobookParts.Byline(v, p.OpenUri, Under(stage))));
        kids.Add(Glides(stage.Words("ab-hero:meta", Meta(v)), stage));
        return stage.Holds(new BoxEl { Direction = 1, Gap = AB.IdGap, MinWidth = 0f, Children = [.. kids] });
    }

    /// <summary>How a part of the hero moves when the byline over it takes another line (the narrator's, in a narrow column) or the sample joins beside it: as the
    /// page's blocks do. The parts of a pinned head stand where the scroll puts them.</summary>
    static LayoutTransition? Under(ShyStage stage) => stage.Pinned ? null : AB.Block;

    /// <summary><paramref name="piece"/> in a box that moves so: the piece's own place is the scroll's.</summary>
    static BoxEl Glides(Element piece, ShyStage stage)
        => stage.Holds(new BoxEl { Key = piece.Key + ":place", Direction = 1, Shrink = 0f, MinWidth = 0f, Layout = Under(stage), Children = [piece] });

    /// <summary>"Audiobook · Nonfiction · Business &amp; Careers [Included in Premium]" on ONE line: the kind word opens the Browse category of
    /// audiobooks (a house HyperlinkButton: rest, hover, pressed, focus); each genre is a link that searches its words (AUDIOBOOK_GENRE ids are not
    /// Browse pages), and the genres that do not fit leave the line whole (<see cref="WinUiPodcastKit.WordLinks"/>; the facts list them all); the tag
    /// stays whole at the end. A wrapped eyebrow put a separator at a line's edge and the tag on a line of its own (owner 2026-11-18).</summary>
    static Element Eyebrow(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay)
    {
        var kids = new List<Element>(3);
        kids.Add(v.KindRoute is { Length: > 0 } route
            ? HyperlinkButton.Create(v.Kind, () => p.OpenRoute(route), size: ControlSize.Small) with { Key = AB.KindKey, Shrink = 0f, Padding = default }
            : Caption(v.Kind) with { Color = Tok.TextSecondary, Wrap = TextWrap.NoWrap, Shrink = 0f });
        Element? tag = v.Included && v.IncludedTag.Length > 0 ? new BoxEl
            {
                Height = AB.TagHeight, Padding = new Edges4(AB.TagPadX, 0f, AB.TagPadX, 0f), Corners = CornerRadius4.All(AB.TagRadius), Direction = 0,
                AlignItems = FlexAlign.Center, BorderWidth = 1f, BorderColor = Tok.AccentTextPrimary, Shrink = 0f,
                Children = [new TextEl(v.IncludedTag) { Size = AB.TagSize, LineHeight = AB.TagLine, Weight = AB.Strong, Color = Tok.AccentTextPrimary, Wrap = TextWrap.NoWrap }],
            } : null;
        // The genres give way a whole word at a time; the tag rides with them, right after the last genre that shows.
        if (v.Genres.Length > 0) kids.Add(WinUiPodcastKit.WordLinks("ab-genre", v.Genres, p.OpenGenre, lay.Control, tag is null ? [] : [tag]));
        else if (tag is not null) kids.Add(tag);
        return new BoxEl { Direction = 0, Gap = AB.EyebrowGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Children = [.. kids] };
    }

    /// <summary>The separator in front of a part (a middle dot and a space).</summary>
    const string Sep = "\u00B7 ";

    /// <summary>★ 4.4 (4,952) · 5 hr 17 min · 12 chapters · 2016 on ONE line: the star and the rating stay whole, the rest is one caption run that ends
    /// in an ellipsis where the line is short, so no line starts or ends on a separator.</summary>
    static Element Meta(AudiobookView v)
    {
        var kids = new List<Element>(4);
        if (v.Rating.Length > 0)
        {
            kids.Add(Icon(Icons.FavoriteStarFill, AB.StarGlyph, Tok.TextSecondary));
            kids.Add(Body(v.Rating) with { Color = Tok.TextSecondary, Shrink = 0f });
            if (v.RatingCount.Length > 0) kids.Add(Body(v.RatingCount) with { Color = Tok.TextTertiary, Shrink = 0f });
        }
        if (v.Meta.Length > 0)
            kids.Add(Body((kids.Count > 0 ? Sep : "") + string.Join(" " + Sep, v.Meta)) with
            {
                Color = Tok.TextSecondary, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
            });
        return new BoxEl { Direction = 0, Gap = AB.MetaGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Children = [.. kids] };
    }

    static Element Commands(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay)
    {
        float h = lay.Control;
        var library = Button.Create(v.LibraryLabel, p.ToggleLibrary, ButtonAppearance.Standard, glyph: v.InLibrary ? Icons.Check : Icons.Add) with
        {
            Key = AB.LibraryKey, Height = h, Shrink = 0f, MinWidth = 0f,
        };
        string downloadWord = Loc.Get(Strings.Podcast.Pages.Download);
        var download = Bordered(Controls.IconAction(Icons.Download, p.Download, size: h, isEnabled: p.Download is not null), p.Download is not null);
        var kids = new List<Element>(4) { library, ToolTip.Wrap(Controls.Named(download, downloadWord), downloadWord) };
        if (p.Share is { } share)
        {
            string shareWord = Loc.Get(Strings.Podcast.Pages.Share);
            kids.Add(ToolTip.Wrap(Controls.Named(Bordered(Controls.IconAction(Icons.Share, share, size: h), true), shareWord), shareWord));
        }
        kids.Add(WinUiDetailKit.MoreButton(p.Menu, h, WinUiDetailKit.MoreLook.Bordered));
        return new BoxEl { Key = AB.CmdsKey, Direction = 0, Gap = AB.CmdGap, AlignItems = FlexAlign.Start, Shrink = 0f, Children = [.. kids] };
    }

    static BoxEl Bordered(BoxEl b, bool enabled) => b with
    {
        Fill = enabled ? Tok.FillControlDefault : Tok.FillControlDisabled, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
        BorderWidth = 1f, BorderBrush = Tok.ControlElevationBorder,
    };

    // ── the up row ──

    /// <summary>Continue / Start listening / Listen again, or Pause while the book plays: a play leaf, so a press re-renders the button alone.</summary>
    static Element Primary(AudiobookView v, AudiobookPageProps p, float h, string key, float minWidth = 0f, bool start = false, bool grow = false,
        LayoutTransition? resizes = null)
        => WinUiPodcastPlayLeaf.Of(key + ":leaf", () => p.Playing.Value, playing =>
        {
            string glyph = playing ? WinUiDetailRules.PauseSolid : v.State == AudiobookState.Finished ? Icons.Refresh : WinUiDetailRules.PlaySolid;
            return Button.Create(playing ? Loc.Get(Strings.Podcast.Pages.Pause) : v.PrimaryLabel, p.Play,
                v.PrimaryAccent ? ButtonAppearance.Accent : ButtonAppearance.Standard, glyph: glyph) with
            {
                Key = key, Height = h, Shrink = 0f, MinWidth = minWidth, Justify = start ? FlexJustify.Start : FlexJustify.Center, Grow = grow ? 1f : 0f, Layout = resizes,
            };
        });

    /// <summary>A book nobody started offers its free sample beside the play button.</summary>
    static bool SampleBeside(AudiobookView v) => v.State == AudiobookState.NotStarted && v.SampleId is not null;

    /// <summary>The play button, the sample, where the listener is, and the tools. The sample comes in an answer of its own, often after the page
    /// (<paramref name="sampleJoins"/>), and goes when the listener's place turns up: what stands beside it glides aside and back (at Compact the play button
    /// gives it room), and it fades in once there is some.</summary>
    static Element Up(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay, ShyStage stage, bool sampleJoins)
    {
        float h = lay.Control, grow = lay.Stacked ? 1f : 0f;
        BoxEl primary = stage.Play("ab-hero:play", Primary(v, p, h, AB.PrimaryKey, AB.PrimaryMinWidth, start: true, grow: lay.Stacked,
            resizes: lay.Stacked ? Under(stage) : null)) with { Grow = grow };
        // The sample's own length comes last and makes its button wider, and the words change their width as they glide: each is cut at its moving edge,
        // so neither lies over its neighbour on the way.
        Element? sample = SampleBeside(v)
            ? Button.Create(v.SampleButton, p.PlaySample, ButtonAppearance.Standard, glyph: Icons.Play) with
            {
                Key = AB.SampleKey + ":up", Height = h, Shrink = 0f, MinWidth = 0f, ClipToBounds = true, Layout = Under(stage),
            }
            : null;
        if (sample is not null) sample = Glides(stage.Beside("ab-hero:sample", sample), stage) with { Layout = stage.Pinned ? null : sampleJoins ? AB.Late : AB.Stood };
        BoxEl label = stage.Beside("ab-hero:label", Label(v, p, lay, stage.Pinned));
        // The words' edge stands at the tools (the margin takes the room back): beside a sample they can have less room than the "5…" they end in.
        if (!lay.Stacked)
            label = Glides(label, stage) with { ClipToBounds = true, Padding = new Edges4(0f, 0f, AB.UpGap, 0f), Margin = new Edges4(0f, 0f, -AB.UpGap, 0f) };
        label = label with { Grow = 1f, Shrink = 1f, Basis = 0f };
        Element tools = stage.Beside("ab-hero:tools", new BoxEl
        {
            Direction = 0, Gap = AB.CmdGap, Shrink = 0f, AlignItems = FlexAlign.Center,
            Children =
            [
                Embed.Comp(new ToolProps(p, lay.ToolWords), static () => new SpeedHost()) with { Key = AB.SpeedKey },
                Embed.Comp(new ToolProps(p, lay.ToolWords), static () => new SleepHost()) with { Key = AB.SleepKey },
            ],
        }) with { Shrink = 0f };
        if (lay.Stacked)
        {
            var buttons = sample is null ? new Element[] { primary } : [primary, sample];
            return stage.Holds(new BoxEl
            {
                Key = AB.UpKey, Direction = 1, Gap = AB.UpGapCompact, MinWidth = 0f, Layout = Under(stage),
                Children = [stage.Holds(new BoxEl { Direction = 0, Gap = AB.CmdGap, MinWidth = 0f, Children = buttons }), label, tools],
            });
        }
        // A place that lands on a page already up gives the words a third line. The row grows, and what is centred in it glides to the new middle.
        Element play = Glides(primary, stage), beside = Glides(tools, stage);
        var kids = sample is null ? new[] { play, label, beside } : [play, sample, label, beside];
        return stage.Holds(new BoxEl
        {
            Key = AB.UpKey, Direction = 0, Gap = AB.UpGap, AlignItems = FlexAlign.Center, MinHeight = AB.UpMinHeight, MinWidth = 0f, Layout = Under(stage), Children = kids,
        });
    }

    static Element Label(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay, bool pinned)
    {
        Element top;
        Element sub;
        if (v.State == AudiobookState.InProgress)
        {
            var spans = v.UpName.Length > 0
                ? new TextSpan[] { new(v.UpTitle, Color: Tok.TextSecondary), new(v.UpName, Weight: AB.Strong, Color: Tok.TextPrimary) }
                : new TextSpan[] { new(v.UpTitle, Weight: AB.Strong, Color: Tok.TextPrimary) };
            top = new SpanTextEl(spans) { Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f };
            var place = p.Place;
            bool longLeft = lay.LongLeft;
            var caption = Caption("");
            sub = new BoxEl
            {
                // Where the label is narrow the words go under the bar rather than being cut ("6% · 9 ...", owner 2026-11-18). The words are live:
                // when they take that second line or give it back, the label eases to its height and the bar to its place.
                Direction = 0, Wrap = true, Gap = AB.LabelBarGap, AlignItems = FlexAlign.Center, MinWidth = 0f,
                Layout = pinned ? null : WinUiDiscoveryMotion.HeightReflow,
                Children =
                [
                    Bar(place, lay.BarWidth) with { Layout = pinned ? null : WinUiDiscoveryMotion.Shove },
                    caption with
                    {
                        Text = Prop.Of(() => longLeft ? place.Value.BookLeftLong : place.Value.BookLeft), Color = Tok.TextSecondary,
                        Wrap = TextWrap.NoWrap, Shrink = 0f,
                    },
                ],
            };
        }
        else
        {
            top = BodyStrong(v.UpTitle) with { Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };
            sub = Caption(v.UpSub) with { Color = Tok.TextSecondary, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };
        }
        return new BoxEl
        {
            Direction = 1, Gap = AB.LabelGap, MinWidth = 0f, Children = [top, sub],
        };
    }

    /// <summary>The whole book's bar: WinUI's 3-DIP bar on its 1-DIP track, the fill bound to the live place.</summary>
    static Element Bar(IReadSignal<AudiobookPlace> place, float width) => new BoxEl
    {
        ZStack = true, Width = width, Height = AB.BarHeight, Shrink = 0f,
        Children =
        [
            new BoxEl { Width = width, Height = AB.BarTrack, OffsetY = (AB.BarHeight - AB.BarTrack) / 2f, Fill = Tok.StrokeControlStrongDefault },
            new BoxEl
            {
                Width = Prop.Of(() => Math.Max(AB.BarHeight, place.Value.Fraction * width)), Height = AB.BarHeight,
                Corners = CornerRadius4.All(AB.BarRadius), Fill = Tok.AccentDefault,
            },
        ],
    };

    // ── the speed and the sleep timer ──

    sealed record ToolProps(AudiobookPageProps P, bool Words);

    sealed class SpeedHost : Component
    {
        public override Element Render()
        {
            var t = UseProps<ToolProps>();
            string label = t.P.SpeedLabel.Value;
            var items = new List<MenuFlyoutItem>();
            foreach (var m in t.P.SpeedMenu()) items.Add(MenuFlyoutItem.RadioItem(m.Label, m.Checked, m.Invoke));
            return ToolTip.Wrap(DropDownButton.Create(label, items), Loc.Get(Strings.Podcast.Pages.Speed));
        }
    }

    sealed class SleepHost : Component
    {
        public override Element Render()
        {
            var t = UseProps<ToolProps>();
            string label = t.P.SleepLabel.Value;
            bool on = t.P.SleepOn.Value;
            var items = new List<MenuFlyoutItem>();
            foreach (var m in t.P.SleepMenu()) items.Add(MenuFlyoutItem.RadioItem(m.Label, m.Checked, m.Invoke));
            return ToolTip.Wrap(DropDownButton.Create(t.Words || on ? label : "", items, glyph: Icons.Moon), Loc.Get(Strings.Podcast.Pages.SleepTimer));
        }
    }

    // ══ THE PREMIUM LINE / THE PRICE ═══════════════════════════════════════════════════════════════════════════════════════════

    static Element Premium(AudiobookView v, AudiobookPageProps p)
    {
        var kids = new List<Element>(5);
        if (v.Included)
        {
            if (v.PremiumLine.Length > 0)
            {
                kids.Add(Icon(Icons.Headphones, AB.PremiumGlyph, Tok.TextTertiary));
                kids.Add(Caption(v.PremiumLine) with { Color = Tok.TextSecondary, Shrink = 1f, MinWidth = 0f });
                kids.Add(HyperlinkButton.Create(v.CheckHoursLabel, p.CheckHours, size: ControlSize.Small));
                kids.Add(HyperlinkButton.Create(v.TopUpLabel, p.TopUp, size: ControlSize.Small));
            }
        }
        else
        {
            if (v.Price.Length > 0) kids.Add(BodyStrong(v.Price));
            if (v.ListPrice.Length > 0) kids.Add(Caption(v.ListPrice) with { Color = Tok.TextTertiary, Strikethrough = true });
            if (v.BuyLabel.Length > 0 && p.Buy is { } buy) kids.Add(Button.Create(v.BuyLabel, buy, ButtonAppearance.Standard) with { Shrink = 0f });
        }
        return new BoxEl
        {
            Key = AB.PremiumKey, Layout = AB.Block, Direction = 0, Wrap = true, Gap = AB.PremiumGap, AlignItems = FlexAlign.Center, MinWidth = 0f,
            Margin = new Edges4(0f, 0f, 0f, kids.Count > 0 ? AB.PremiumBottom : 0f), Children = [.. kids],
        };
    }

    // ══ THE COLUMNS ═════════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element Columns(AudiobookView v, AudiobookPageProps p, WinUiAudiobookLayout lay, bool aboutFirst, LayoutTransition part)
    {
        Element chapters = new BoxEl
        {
            Key = AB.ChaptersKey, Layout = AB.Block, Direction = 1, Gap = AB.CardGap, Grow = lay.TwoColumns ? 1f : 0f, Shrink = 1f, Basis = lay.TwoColumns ? 0f : float.NaN,
            MinWidth = 0f,
            Children = [WinUiAudiobookParts.Line(v, p, lay), WinUiAudiobookParts.Contents(v, p, lay)],
        };
        Element about = WinUiAudiobookParts.About(v, p, lay, part) with { Layout = AB.Block };
        aboutFirst &= !lay.TwoColumns;
        return new BoxEl
        {
            Key = AB.ColumnsKey, Layout = AB.Block, Direction = (byte)(lay.TwoColumns ? 0 : 1), Gap = lay.ColumnGap, MinWidth = 0f,
            AlignItems = lay.TwoColumns ? FlexAlign.Start : FlexAlign.Stretch,
            Children = aboutFirst ? [about, chapters] : [chapters, about],
        };
    }
}
