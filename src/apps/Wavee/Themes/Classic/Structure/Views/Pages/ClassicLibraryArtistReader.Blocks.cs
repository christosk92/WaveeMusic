// ── Themes/Classic/Structure/Views/Pages/ClassicLibraryArtistReader.Blocks.cs — the reader's block faces (themes plan 6.1, T10c1) ───────────────────────────
//
// From `Entities\Artist.Reader.cs` (`BlockCell.Build` / `Head` / `TitleSlot` / `ShimmerHead`): one block — cover + "2022 · Album" caption | head (title link · meta · ▶ ♥ ⋯) + rows — in
// its REAL face and its COUNTED skeleton, which is the same geometry with placeholder boxes and `ReaderBlock.Rows` placeholder rows, so `ReaderShape.ExtentOf` stays exact across the reveal.
// The cell (`IArtistReaderBlock`) is the core's: its readiness `Loadable`, its record, its liked rows, its verbs. The view builds the finished region ONCE per cell and caches it on the cell
// (`Face`), so a re-realize allocates nothing.

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Effects;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Classic;

internal static partial class ClassicLibraryArtistReader
{
    /// <summary>The block body for one cell: its CACHED region element, so a re-realize allocates nothing at all. The region cross-dissolves the counted skeleton into the real block as the cell's
    /// <c>Load</c> flips (a plain opacity fade — `SkelReveal.FadeOnly`; the blur-rise `Soft` stacked on a remount storm read as flicker), and re-diffs its content in place when the cell's version
    /// moves. `smoothResize` is OFF: the region sits inside a MEASURED virtualized item whose extent the shape already states exactly, and a Reflow size track there clips the region and fights
    /// the table.</summary>
    static Element BlockBody(IArtistReaderBlock cell)
        => cell.Face ??= Skel.Region(cell.Load, () => Build(cell, real: false), _ => Build(cell, real: true), SkelReveal.FadeOnly, smoothResize: false)
            with { Key = "blk:" + cell.AlbumSlot.ToString(CultureInfo.InvariantCulture) };

    /// <summary>One block: cover + "2022 · Album" caption | head (title link · meta · ▶ ♥ ⋯) + rows. <paramref name="real"/> false is the COUNTED skeleton — the same geometry with placeholder boxes and
    /// <see cref="Artist.ReaderBlock.Rows"/> placeholder rows, which is what keeps <see cref="Artist.ReaderShape.ExtentOf"/> exact across the reveal. A failed tracklist replaces the rows with the Error
    /// voice's own Retry strip.</summary>
    static Element Build(IArtistReaderBlock cell, bool real)
    {
        var b = cell.Block;
        int slot = cell.AlbumSlot;
        var a = new Album(slot);
        bool narrow = cell.Narrow;                                // the reader's arm now (a flip rebuilds the block in place: the cell's face follows it)
        float cover = Artist.ReaderShape.CoverOf(narrow);
        bool valid = a.IsValid;
        Action go = cell.Open;
        string uri = valid ? a.Uri.Text : "";
        string title = valid && a.Knows(AlbumFields.Title) ? a.Title : "";
        string caption = (valid && a.Knows(AlbumFields.Year) && a.Year > 0
                            ? a.Year.ToString(CultureInfo.InvariantCulture) + " · " : "")
                       + Detail.Text.KindLabel(valid && a.Knows(AlbumFields.Kind) ? a.Kind : AlbumKind.Album);

        Element rows;
        if (real && b.Failed)
        {
            rows = Controls.Vacancy(Controls.VacancyVoice.Error, Controls.VacancyScale.Compact,
                title: Loc.Get(Strings.Library.SongsFailed),
                onAction: cell.Retry);
        }
        else
        {
            // A LIKED-ONLY block lists the liked rows and nothing else — you did not save this record, so the rest of it is not yours to show. The row NUMBER is the position in that list, not the
            // album's track number; the play action is still the track in the ALBUM's context, which is what makes the rest of the record reachable from the queue.
            var tracks = b.LikedOnly ? cell.LikedRows() : valid ? a.TrackSlots : default;
            int n = real ? tracks.Length : Math.Max(1, b.Rows);
            var kids = new Element[n];
            for (int r = 0; r < n; r++)
            {
                if (!real)
                {
                    kids[r] = ClassicTrackChrome.Placeholder(in ClassicLibraryReaderRules.Cols, ClassicLibraryReaderRules.Tracks, Artist.ReaderShape.RowH, 0f)
                        with { Key = "sh:" + r.ToString(CultureInfo.InvariantCulture) };
                    continue;
                }
                int trackSlot = tracks[r];
                // ZERO-based: `Track.NumberCell` prints `displayIndex + 1`. Passing r + 1 here numbered every block from 2.
                kids[r] = Track.EagerRow(new Track(trackSlot), r, in ClassicLibraryReaderRules.Cols, ClassicLibraryReaderRules.Tracks, Artist.ReaderShape.RowH,
                    () => cell.PlayTrack(trackSlot),
                    in ClassicLibraryReaderRules.RowOptions)
                    with { Key = "t:" + trackSlot.ToString(CultureInfo.InvariantCulture) };
            }
            rows = new BoxEl
            {
                Direction = 1, MinWidth = 0f, Padding = new Edges4(0f, 0f, 0f, Artist.ReaderShape.RowsPadBottom),
                Children = kids,
            };
        }

        // A plain stretched column: on the BOUND path the block hangs under the scroller's content node (through the slot's layout-transparent anchors), and that is a column with
        // `AlignItems.Stretch` — the full width comes for free. A `Grow 1 / Basis 0` on a column would aim at the HEIGHT and zero the block.
        return new BoxEl
        {
            Direction = 1, Shrink = 0f, MinWidth = 0f,
            Children =
            [
                new BoxEl
                {
                    // `ReaderShape`'s own fields, so `ExtentOf` describes THIS row by identity.
                    Direction = 0, Gap = Artist.ReaderShape.BlockCoverGap, AlignItems = FlexAlign.Start, MinWidth = 0f,
                    Padding = new Edges4(Artist.ReaderShape.BlockPadLeft, Artist.ReaderShape.BlockPadTop, Artist.ReaderShape.BlockPadRight, Artist.ReaderShape.BlockPadBottom),
                    Children =
                    [
                        new BoxEl
                        {
                            // The column's width eases between the arms and the body beside it takes what is left, so the rows' right edge never leaves the reader's.
                            Direction = 1, Gap = Artist.ReaderShape.CoverCaptionGap, Shrink = 0f, Width = cover, Layout = ClassicReaderGlide.Width,
                            // STICKY COVER (prototype `.block .side{position:sticky; top:64px}`): the art and its caption ride down the block while its tracks scroll past, and stop at the block's own
                            // bottom edge. The sticky clamps to the containing block — here the row above (its immediate parent), which is `AlignItems.Start` so this column keeps its content height and
                            // the clamp has real room. The inset is the pinned rail plus the block's top pad, so the cover comes to rest exactly where an unscrolled block draws it. The column carries no
                            // static `Transform`: a transform-owning scroll effect and a static matrix on one node is a hard reconciler error, not a silent fight. It is declared on BOTH faces because
                            // `Build` is one function, and the SHIMMER face harmlessly loses it: `SkeletonDeriver`'s container arm rewrites a box with children as `ScrollEffects = []`.
                            ScrollEffects = [new ScrollEffectSpec(ScrollEffect.Sticky(Artist.ReaderShape.SubRailH + Artist.ReaderShape.BlockPadTop))],
                            Children =
                            [
                                new BoxEl
                                {
                                    AspectRatio = 1f, ZStack = true, Corners = Radii.CardAll, ClipToBounds = true,   // the column's width, both ways
                                    Shadow = Elevation.Card, Cursor = valid ? CursorId.Hand : CursorId.Arrow,
                                    Role = valid ? AutomationRole.Button : AutomationRole.None,
                                    OnClick = valid ? go : null,
                                    Children = [Art(valid ? Controls.ArtUrl(a.ImageId) : null, cover, Radii.Card, decodePx: 256, connect: Design.MorphKeys.ForUri(uri, cover))],
                                },
                                Ui.Caption(caption) with
                                {
                                    Color = Tok.TextTertiary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
                                    LineHeight = Artist.ReaderShape.CaptionLine,
                                },
                            ],
                        },
                        new BoxEl
                        {
                            Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                            Children = [real ? Head(cell, uri, title, go, narrow) : ShimmerHead(cell, narrow), rows],
                        },
                    ],
                },
                new BoxEl
                {
                    Height = Artist.ReaderShape.Divider, MinWidth = 0f, Shrink = 0f, Fill = Tok.StrokeDividerDefault,
                    Margin = new Edges4(ClassicTiers.PaneInset, 0f, ClassicTiers.PaneInset, 0f),
                },
            ],
        };
    }

    /// <summary>The album head, in its arm (#158). INLINE (≥ 640): one row — the title slot is the row's flexible filler, floored at <see cref="Artist.ReaderShape.TitleFloorW"/>, then the meta beside the three
    /// circles; the meta shrinks before the title would go under its floor, and the circles never do. STACKED (narrow): the title on a row of its own, over the meta and the circles right-aligned
    /// beneath it, so the title gets the whole body — the inline row left it 3 DIP at a 391-DIP reader ("P…") and overflowed outright at 360, clipping the ⋯ off the pane. The meta sits beside the
    /// circles in BOTH arms: the title is the flexible filler, which is what lets its tooltip wrapper live in a slot the flex algorithm sizes (<see cref="TitleSlot"/>).
    /// <para>Its frame (<see cref="HeadFrame"/>) DECLARES <see cref="Artist.ReaderShape.HeadHeight"/> as its <c>Height</c> — the number <see cref="Artist.ReaderShape.ExtentOf"/> adds — not as a
    /// <c>MinHeight</c>: a locale whose metrics overrun keeps the stated box, it never reflows the block. It does NOT clip: the title link's hover plate overhangs the root by its −4 margin and its
    /// focus ring outsets past the stacked root's top edge, and with stated heights and a width budget that cannot overflow a clip would only shear those.</para></summary>
    static Element Head(IArtistReaderBlock cell, string uri, string title, Action go, bool narrow)
    {
        TextEl metaEl = Ui.Caption(cell.Meta()) with
        {
            Color = Tok.TextTertiary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
        };
        Element play = Controls.Named(Controls.PlayFab(cell.PlayAlbum, Icons.Play, Artist.ReaderShape.HeadCircle),
                                      Strings.Library.PlayAlbum(title));
        Element save = Embed.Comp(() => new Controls.SaveButton { Uri = uri, Name = title, Glyph = Artist.ReaderShape.HeadGlyph, Box = Artist.ReaderShape.HeadCircle })
                       with { Key = "save:" + uri };
        Element more = ClassicDetailKit.MoreButton(cell.Menu, Artist.ReaderShape.HeadCircle);
        // The title ends where the verbs begin. INLINE that room is a box as wide as they are (their meta line, unseen, and the three circles) that gives way, as they do, before the title goes
        // under its floor; STACKED it is none. It eases between the two with the cover's column, so on the way a long title is neither cut shorter for a moment nor laid out under the verbs.
        Element room = new BoxEl
        {
            Direction = 0, Shrink = 1f, MinWidth = 0f, Width = narrow ? 0f : float.NaN, ClipToBounds = true, Opacity = 0f, HitTestVisible = false, IsEnabled = false,
            Layout = narrow ? ClassicReaderGlide.SlotWidth : ClassicReaderGlide.QuickSlotWidth,
            Children = narrow ? [] : [metaEl with { Shrink = 0f }, new BoxEl { Width = Artist.ReaderShape.HeadCirclesW, Shrink = 0f }],
        };
        return HeadFrame(cell, narrow, [TitleSlot(title, go, narrow), room], [metaEl, play, save, more]);
    }

    /// <summary>The head's two rows at their places in <paramref name="narrow"/>'s arm: the title's from the top, the verbs' flush right, beside it INLINE and under it STACKED. ONE tree in both (audit
    /// FU2: the reader re-arms in place, the narrow arm is no list mount input), so a flip moves the two rows and never re-parents them (a re-parent rebuilt the save, play and "…" circles on the
    /// 1008 crossing). The outer box is the height the songs below ride, easing between the arms; what it holds stands at the arm's own height at once.</summary>
    static Element HeadFrame(IArtistReaderBlock cell, bool narrow, Element[] title, Element[] verbs)
    {
        float height = Artist.ReaderShape.HeadHeight(narrow);
        float titleY = narrow ? 0f : Artist.ReaderShape.HeadTitleInsetY;
        float verbsY = narrow ? Artist.ReaderShape.HeadTitleRowH + Artist.ReaderShape.HeadStackGap : Artist.ReaderShape.HeadCircleInsetY;
        float verbsFrom = narrow ? 0f : Artist.ReaderShape.TitleFloorW + Artist.ReaderShape.HeadGap;   // inline they never come nearer than this: a long meta line shrinks first
        return new BoxEl
        {
            Direction = 1, Shrink = 0f, MinWidth = 0f, Height = height, Layout = narrow ? ClassicReaderGlide.QuickHeight : ClassicReaderGlide.Height,
            Children =
            [
                new BoxEl
                {
                    ZStack = true, Shrink = 0f, MinWidth = 0f, Height = height, OnBoundsChanged = cell.OnHeadBounds,
                    Children =
                    [
                        new BoxEl
                        {
                            // The title's line is a little taller than its row: inline it stands on the row's middle, stacked it starts with the row.
                            Direction = 0, AlignItems = narrow ? FlexAlign.Start : FlexAlign.Center, MinWidth = 0f, Height = Artist.ReaderShape.HeadTitleRowH,
                            Margin = new Edges4(0f, titleY, 0f, 0f), Layout = ClassicReaderGlide.Move, Children = title,
                        },
                        new BoxEl
                        {
                            Direction = 0, Gap = Artist.ReaderShape.HeadGap, AlignItems = FlexAlign.Center, JustifySelf = FlexAlign.End, MinWidth = 0f,
                            Height = Artist.ReaderShape.HeadCircle, Margin = new Edges4(verbsFrom, verbsY, 0f, 0f), Children = verbs,
                            Layout = narrow ? ClassicReaderGlide.QuickMove : ClassicReaderGlide.Move,
                        },
                    ],
                },
            ],
        };
    }

    /// <summary>The title link inside its tooltip, inside a slot the FLEX algorithm sizes: the title row's `Grow 1 / Basis 0` filler, floored inline at <see cref="Artist.ReaderShape.TitleFloorW"/>. In both
    /// arms the ToolTip wrapper is a COLUMN child — stretched to the slot's width; a wrapper is `Shrink 0` and can never be a shrinking ROW child (the engine's rule 11) — and the link inside it is
    /// `Shrink 1 / MinWidth 0`, so a short title keeps a content-hugging hover plate, a long one ellipsizes, and only a trimmed one gets a tooltip (<c>Controls.TrimTip</c>).</summary>
    static Element TitleSlot(string title, Action go, bool narrow)
    {
        TextEl text = new TextEl(title)
        {
            Size = ClassicLibraryReaderRules.HeadTitleSize, LineHeight = Artist.ReaderShape.HeadTitleLine, Weight = 600, Color = Tok.TextPrimary,
            HoverColor = Tok.AccentTextPrimary, BrushTransitionMs = Design.Motion.Faster,
            MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        };
        // 4 DIP of padding each side, the LEFT one cancelled by a −4 margin: the hover plate overhangs and the text stays flush with the rows below; 2 + 26 + 2 is the 30-DIP title row.
        Element link = new BoxEl
        {
            Corners = Radii.ControlAll, MinWidth = 0f, Shrink = 1f,
            Padding = new Edges4(Artist.ReaderShape.HeadLinkInsetX, Artist.ReaderShape.HeadLinkInsetY / 2f,
                                 Artist.ReaderShape.HeadLinkInsetX, Artist.ReaderShape.HeadLinkInsetY / 2f),
            Margin = new Edges4(-Artist.ReaderShape.HeadLinkInsetX, 0f, 0f, 0f),
            Cursor = CursorId.Hand, Focusable = true, Role = AutomationRole.Button, OnClick = go,
            Children = [text],
        }.Interactive(Interaction.Subtle);
        return new BoxEl
        {
            Direction = 1, Justify = FlexJustify.Center, Grow = 1f, Basis = 0f, MinWidth = narrow ? 0f : Artist.ReaderShape.TitleFloorW,
            Children = [Controls.TrimTip(link, title, text)],
        };
    }

    /// <summary>The head's SHIMMER face, per arm: <see cref="Head"/>'s geometry with sized boxes for the title, the meta and the three circles (the deriver needs a measurable shape, and `Skel.Region` forbids
    /// mounting stateful components, the tooltip host included, during load). Same stated heights, so the reveal moves nothing. The title and meta bars ride in clipping CONTAINER slots shaped like the real
    /// ones: `SkeletonDeriver` keeps a container's layout but turns a childless box into a bar that keeps its <c>Width</c> and drops its <c>Shrink</c> — and a childless `Grow` spacer into a visible 14-px
    /// pill.</summary>
    static Element ShimmerHead(IArtistReaderBlock cell, bool narrow)
    {
        static Element Circle() => new BoxEl
        {
            Width = Artist.ReaderShape.HeadCircle, Height = Artist.ReaderShape.HeadCircle, Shrink = 0f,
            Corners = Radii.Circle(Artist.ReaderShape.HeadCircle),
        };
        Element metaSlot = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Shrink = 1f, MinWidth = 0f, ClipToBounds = true,
            Children = [new BoxEl { Width = ClassicLibraryReaderRules.ShimmerMetaW, Height = ClassicLibraryReaderRules.ShimmerMetaH, Corners = Radii.ControlAll }],
        };
        Element titleBar = new BoxEl { Width = ClassicLibraryReaderRules.ShimmerTitleW, Height = Artist.ReaderShape.HeadTitleLine, Corners = Radii.ControlAll };
        Element titleSlot = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Grow = 1f, Basis = 0f, MinWidth = 0f, Height = Artist.ReaderShape.HeadTitleRowH, ClipToBounds = true, Children = [titleBar],
        };
        return HeadFrame(cell, narrow, [titleSlot], [metaSlot, Circle(), Circle(), Circle()]);
    }
}
