// ── Themes/Classic/Structure/Views/Pages/ClassicLibraryPaneKit.cs — what the library's panes share (themes plan 6.1, T10c1) ───────────────────
//
// From `Entities\Album.UI.cs` §4 (the library pane statics, library rework §5.5, wave L1) and the `s_paneSwap` of `Album.Pane`: the pane's header and its loading twin, its command
// row, and the selection swap. Every one is a VALUE over its arguments — no hooks, no signals, nothing read but what it is handed — so a selection change re-skins the pane in place
// and it never remounts. (One exception: `Fitted`, which draws the title to the line it stands in, reads that line's size.) Accent-NEUTRAL: nothing here reads a palette (ch 15 §0.8).
// The numbers are `Rules\ClassicLibraryPaneRules.cs`.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Classic;

/// <summary>Classic's library pane pieces.</summary>
internal static class ClassicLibraryPaneKit
{
    /// <summary><paramref name="layout"/> with the panes' right inset on a borrowing structure's page trail (contract 1.109, <c>LibraryControlsStyle.Nav</c>); Classic registers none and
    /// keeps its 16.</summary>
    public static ClassicLibraryLayout Trailed(ClassicLibraryLayout layout, in ViewContext ctx)
    {
        var registry = ctx.Hooks.UseContext(ViewRegistry.Context);
        return registry is not null && registry.TryGetStyle(StyleKeys.LibraryControls, out var controls) && controls.Nav is { } nav
            ? layout with { PaneTrail = nav(ctx.Tier()).PaneTrail }
            : layout;
    }

    /// <summary>The selection swap: the leaving pane fades out as an exit orphan (drawn UNDER the live tree) while the entering one rises 6 DIP into place. Opacity only — a page-sized
    /// subtree is the blur-group perf cliff, and the fade alone reads as the dissolve. Faster out than in, so the new album never waits for the old one.</summary>
    public static readonly LayoutTransition PaneSwap = new(
        TransitionChannels.Opacity, TransitionDynamics.Tween(ClassicLibraryPaneRules.SwapInMs, Easing.SmoothOut),
        Enter: new EnterExit(Dy: ClassicLibraryPaneRules.SwapDy, Opacity: 0f, Active: true), Exit: new EnterExit(Opacity: 0f, Active: true),
        ExitDynamics: TransitionDynamics.Tween(ClassicLibraryPaneRules.SwapOutMs, Easing.SmoothOut));

    /// <summary>Cover 128 (r 6, <c>Elevation.Card</c>) · eyebrow · the title LINK in the pane title's one style (<c>R.Type.PageHero</c>, 28/36/600; one line, accent on hover) · the
    /// attribution (<c>ClassicDetailKit.ArtistLine(id.Artists)</c>, or a show's publisher line) · meta 12.5/16. <c>AlignItems End</c>: the text block sits on the cover's baseline, the
    /// prototype's stance.
    /// <para>The block is <see cref="ClassicLibraryPaneRules.PaneHeaderHeight"/> tall, ALWAYS, and the text column is budgeted to fit inside the 128 the cover leaves: 16 eyebrow + 36 title
    /// + 20 attribution + 16 meta + three 3-DIP gaps = 97. A second 36-DIP title line would put the column at 133 and push the whole tracklist down, so the title ellipsizes on its one line.
    /// The <c>MinHeight 0</c> / <c>ClipToBounds</c> on the column and on the block are the BACKSTOP for a locale whose metrics overrun the budget anyway: it clips, it never reflows.</para>
    /// <para><paramref name="layout"/> is the library tier's record: its cover, stated height and gap (C-Library-Huge: a 160 cover in a 200 band, 24 from the words;
    /// 128 / 156 / 18 at Standard; C-Library-Small: a 96 cover in a 120 band, 146 stated, 16 from the words). A tier crossing glides from one to the other, every size of it
    /// (<see cref="ClassicLibraryPaneRules.HeaderHeightGlide"/>), and the rows under it ride along.</para></summary>
    /// <para><paramref name="connect"/>: the cover's flight key (<c>Design.MorphKeys.ForUri</c>), for a structure that flies it (WinUI shows this pane); inert under Classic.</para>
    /// <para><paramref name="open"/> null: the subject has no page (an artist of "On this PC"), so the block is no target at all (#240).</para>
    public static Element PaneHeader(string? cover, string eyebrow, string title, Action? open, Element attribution, string meta, ClassicLibraryLayout layout,
                                     string? connect = null)
    {
        var block = PaneHeaderBlock(cover, eyebrow, title, open, attribution, meta, layout, connect);
        return open is null ? block : block.Interactive(Interaction.Subtle);
    }

    static BoxEl PaneHeaderBlock(string? cover, string eyebrow, string title, Action? open, Element attribution, string meta, ClassicLibraryLayout layout,
                                 string? connect)
    {
        // The picture is a layer with no size of its own: it fills the box on every frame of its glide, and its corners and shadow are the box's.
        var picture = Controls.Artwork(cover, float.NaN, float.NaN, Radii.Card, decodePx: ClassicLibraryPaneRules.CoverDecodePx, connect: connect);
        var art = new BoxEl
        {
            ZStack = true, Corners = Radii.CardAll, ClipToBounds = true, Shadow = Elevation.Card,
            Children = cover is null or "" && Controls.NoArtMark(layout.PaneCover, layout.PaneCover) is { } note
                ? [picture, Fit(new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinHeight = 0f }, note)]
                : [picture],
        };
        var words = new BoxEl
        {
            Direction = 1, Grow = 1f, Basis = 0f, Gap = ClassicLibraryPaneRules.PaneHeaderGap, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true,
            Children =
            [
                R.Type.Eyebrow(eyebrow) with { Color = Tok.TextTertiary },
                TitleLine(TitleOf(title, layout) with
                {
                    Color = Tok.TextPrimary, HoverColor = open is null ? Tok.TextPrimary : Tok.AccentTextPrimary,
                    BrushTransitionMs = Design.Motion.Faster, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                }),
                attribution,
                // The pane's own meta rung (12.5/16 tertiary): a typography alias here made the meta 13/18 secondary and put the header's text arithmetic 2 DIP out.
                new TextEl(meta)
                {
                    Size = ClassicLibraryPaneRules.PaneHeaderMetaSize, LineHeight = ClassicLibraryPaneRules.PaneHeaderMetaLine, Color = Tok.TextTertiary,
                    MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                },
            ],
        };
        // ONE target: cover + eyebrow + title + attribution + meta open the album. A title-only hyperlink left the cover inert in the library pane.
        return HeaderBand(layout, art, words) with
        {
            Corners = Radii.CardAll, Cursor = open is null ? default : CursorId.Hand, Focusable = open is not null,
            Role = open is null ? default : AutomationRole.Button, OnClick = open,
        };
    }

    /// <summary>The header's band, the real one's and its loading twin's: the cover and the words behind the tier's inset, their feet on one line over the tier's air. Every size a tier changes
    /// has a box of its own here, and they all glide on one clock; a padding or a gap would land in one frame.</summary>
    static BoxEl HeaderBand(ClassicLibraryLayout layout, BoxEl cover, BoxEl words) => new()
    {
        Direction = 1, Shrink = 0f, Height = layout.PaneHeaderHeight, ClipToBounds = true, Layout = ClassicLibraryPaneRules.HeaderHeightGlide,
        Children =
        [
            new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.End, Shrink = 0f, Height = layout.PaneHeaderHeight - layout.PaneHeaderPadBottom,
                Layout = ClassicLibraryPaneRules.HeaderHeightGlide,
                Padding = new Edges4(0f, ClassicTiers.PaneInset, layout.PaneTrail, 0f),
                Children =
                [
                    Air(layout.PaneInsetLeft),
                    cover with { Width = layout.PaneCover, Height = layout.PaneCover, Shrink = 0f, Layout = ClassicLibraryPaneRules.HeaderCoverGlide },
                    Air(layout.PaneHeaderGap),
                    words,
                ],
            },
        ],
    };

    /// <summary>Air beside a piece of the pane that differs per tier: a box, so it glides with the rest.</summary>
    static BoxEl Air(float width) => new() { Width = width, Shrink = 0f, HitTestVisible = false, Layout = ClassicLibraryPaneRules.HeaderWidthGlide };

    /// <summary>The pane title: the page-hero rung, or the record's own size and line where it states them (C-Library-Small: 24 / 30).</summary>
    static TextEl TitleOf(string title, ClassicLibraryLayout layout)
    {
        var hero = R.Type.PageHero(title);
        return float.IsFinite(layout.PaneTitleSize) && float.IsFinite(layout.PaneTitleLine) ? hero with { Size = layout.PaneTitleSize, LineHeight = layout.PaneTitleLine } : hero;
    }

    /// <summary>The title in its line. A tier changes its type size, which nothing can ease, so the LINE glides to its new height and the one run is drawn to fit it, from the left
    /// (<see cref="Fitted"/>): the words grow or shrink with the cover beside them and always fill the line, where two runs cross-fading would show double.</summary>
    static Element TitleLine(TextEl title) => Fit(
        new BoxEl { Direction = 1, MinWidth = 0f, Layout = ClassicLibraryPaneRules.HeaderHeightGlide },
        new BoxEl { Direction = 1, MinWidth = 0f, Children = [title] });

    static Element Fit(BoxEl box, BoxEl piece) => Embed.Comp(new FitProps(box, piece), static () => new Fitted());

    /// <summary>A box, and the piece in it that has a size of its own (type, a glyph).</summary>
    sealed record FitProps(BoxEl Box, BoxEl Piece);

    /// <summary>Draws the piece at its box's height: laid out at its own size and scaled, from the box's top left corner, by what the box has of it, which at rest is all. Its width is the box's
    /// before that scale, so words too long for the box end in their ellipsis at its edge on the way too. It reads the sizes from the layout of the frame it draws
    /// (<see cref="Component.FollowsLayout"/>), so the piece keeps with the box however that gets to its height: gliding, turned back half way, or at once.</summary>
    sealed class Fitted : Component
    {
        readonly Signal<Size2> _box = new(default);
        readonly Signal<float> _piece = new(0f);
        readonly Action<RectF> _onBox, _onPiece;

        public Fitted()
        {
            _onBox = r => _box.SetIfChanged(new Size2(r.W, r.H));
            _onPiece = r => _piece.SetIfChanged(r.H);
        }

        protected override bool FollowsLayout => true;

        public override Element Render()
        {
            var p = UseProps<FitProps>();
            var box = _box.Value;
            float own = _piece.Value, scale = own > 0f && box.Height > 0f ? box.Height / own : 1f;
            return p.Box with
            {
                OnBoundsChanged = _onBox,
                Children =
                [
                    p.Piece with
                    {
                        Width = scale == 1f ? p.Piece.Width : box.Width / scale, Shrink = 0f, OnBoundsChanged = _onPiece,
                        ScaleX = scale, ScaleY = scale, TransformOriginX = 0f, TransformOriginY = 0f,
                    },
                ],
            };
        }
    }

    /// <summary><see cref="PaneHeader"/>'s loading twin, rung for rung: the cover square and four stand-in
    /// bars — eyebrow, title, attribution, meta — each centred in its real line's slot at the real 3-DIP gap (tuned Classic X2: the three bars at an 8 gap stood 33 DIP below the
    /// words and the meta had none), in the SAME stated <see cref="ClassicLibraryPaneRules.PaneHeaderHeight"/>, padding, gap and bottom alignment, so the crossfade into the real
    /// header is a dissolve and never a reflow. The header's STATED height, not this tree's content height, is the point: the two must occupy the same band. Inert — no click, no role, no
    /// focus (a header that cannot say what it opens offers nothing).</summary>
    public static BoxEl HeaderSkeleton(ClassicLibraryLayout layout) => HeaderBand(layout,
        new BoxEl { Corners = Radii.CardAll, Fill = Tok.FillSubtleSecondary },
        new BoxEl
        {
            Direction = 1, Gap = ClassicLibraryPaneRules.PaneHeaderGap, Grow = 1f, Basis = 0f, MinWidth = 0f,
            Children =
            [
                SkeletonLine(ClassicLibraryPaneRules.SkeletonEyebrowLine, ClassicLibraryPaneRules.SkeletonEyebrowW, ClassicLibraryPaneRules.SkeletonSmallBarH),
                SkeletonLine(ClassicLibraryPaneRules.SkeletonTitleLine, ClassicLibraryPaneRules.SkeletonTitleW, ClassicLibraryPaneRules.SkeletonTitleBarH),
                SkeletonLine(ClassicLibraryPaneRules.SkeletonAttributionLine, ClassicLibraryPaneRules.SkeletonAttributionW, ClassicLibraryPaneRules.SkeletonSmallBarH),
                SkeletonLine(ClassicLibraryPaneRules.PaneHeaderMetaLine, ClassicLibraryPaneRules.SkeletonMetaW, ClassicLibraryPaneRules.SkeletonSmallBarH),
            ],
        });

    /// <summary>One header line's slot with its bar centred in it.</summary>
    static BoxEl SkeletonLine(float line, float width, float bar) => new()
    {
        Height = line, Direction = 1, Justify = FlexJustify.Center, AlignItems = FlexAlign.Start,
        Children = [Controls.PendingBar(width, bar)],
    };

    /// <summary>Play (the SYSTEM accent — the one stated exception) · shuffle · save · more (32/r4 icon actions each) · spacer · "Open album ↗" (a 13-px accent text link with the
    /// OpenInNewWindow glyph — a hyperlink, not a capsule). Never a second accent CTA (ch 15 §0.8). <paramref name="save"/> and <paramref name="more"/> are the caller's hosts (the
    /// SaveButton is keyed per uri, the ⋯ needs the overlay), so this row stays a pure value.
    /// <para>The link is the row's one SHRINKING child (#158): the verbs before it are ~300 DIP that never shrink, and with the link `Shrink 0` too a pane under ~400 DIP clipped it off
    /// the edge. Now the spacer gives way first, then the label ellipsizes, and a trimmed label — only a trimmed one — gets its whole text as a tooltip (<c>Controls.TrimTip</c>). The
    /// tooltip wraps the LABEL, in a column slot of its own, rather than the whole link: that slot is exactly the text's box, so the trim test compares like with like (around the link it
    /// would measure a box 36 DIP wider than the text — padding, gap and glyph), and a ToolTip wrapper is `Shrink 0`, so it can only be sized as a COLUMN child (the engine's rule 11).</para></summary>
    /// <para><paramref name="open"/> null: no page to open, no link (an artist of "On this PC", #240).</para>
    public static Element PaneCommands(Action play, Action shuffle, Element save, Element more, Action? open, float box = 0f, float insetLeft = float.NaN, float insetRight = ClassicTiers.PaneInset)
    {
        string openLabel = Loc.Get(Strings.Library.OpenAlbum);
        TextEl label = R.Type.DenseMeta(openLabel) with
        {
            Color = Tok.AccentTextPrimary, HoverColor = Tok.AccentTextSecondary,
            MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
        };
        var row = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = ClassicLibraryPaneRules.CommandsGap, Grow = 1f, Basis = 0f, MinWidth = 0f,
            Padding = new Edges4(0f, Spacing.M, insetRight, Spacing.S),
            Children =
            [
                box > 0f ? Controls.PlayButton(Tok.AccentDefault, play) with { MinHeight = box } : Controls.PlayButton(Tok.AccentDefault, play),
                Verb(ClassicDetailKit.CommandCircle(Icons.Shuffle, Loc.Get(Strings.Detail.Shuffle), shuffle, box)),
                Verb(save), Verb(more),
                new BoxEl { Grow = 1f },
                open is null ? new BoxEl() : new BoxEl
                {
                    Direction = 0, Gap = ClassicLibraryPaneRules.OpenLinkGap, AlignItems = FlexAlign.Center, Corners = Radii.ControlAll, Shrink = 1f, MinWidth = 0f,
                    Padding = new Edges4(Spacing.S, ClassicLibraryPaneRules.OpenLinkPadY, Spacing.S, ClassicLibraryPaneRules.OpenLinkPadY),
                    Fill = Tok.FillSubtleTransparent, HoverFill = Tok.FillSubtleSecondary, BrushTransitionMs = Design.Motion.Faster,
                    Role = AutomationRole.Hyperlink, Focusable = true, Cursor = CursorId.Hand, OnClick = open,
                    Children =
                    [
                        new BoxEl { Direction = 1, Shrink = 1f, MinWidth = 0f, Children = [Controls.TrimTip(label, openLabel, label)] },
                        Icon(Icons.OpenInNewWindow, ClassicLibraryPaneRules.OpenGlyph, Tok.AccentTextPrimary),
                    ],
                },
            ],
        };
        // The inset stands beside the row, not in its padding: it glides with the header's. So does the row's height, where the verbs grow to Compact's targets.
        return new BoxEl
        {
            Direction = 0, Shrink = 0f, Layout = ClassicLibraryPaneRules.HeaderHeightGlide,
            Children = [Air(float.IsNaN(insetLeft) ? ClassicTiers.PaneInset : insetLeft), row],
        };
    }

    /// <summary>A round verb of the command row: its target's size glides too, and what stands after it rides along.</summary>
    static Element Verb(Element verb) => verb with { Layout = ClassicLibraryPaneRules.HeaderCoverGlide };
}
