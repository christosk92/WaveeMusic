// ── Themes/Classic/Structure/Views/Video/ClassicVideoPip.cs — Classic's `Video.Pip` (themes plan 6.1, T7c) ──────────────────────
//
// From `Shell/Video.UI.cs` (`PipSurface`'s box, `Chrome`, `ResizeBands`, `DockedOverlayChrome`, `ChromeGlyph`): the in-window overlay of
// the ONE stay-mounted presenter, whose picture the docked card, the mini player and fullscreen are GEOMETRY modes of. The core keeps the
// presenter (the engine element and its keys, the placement binds, the make-before-break mount, the reservation it follows) and the mini
// player's gestures (`IVideoPipGestures`: the drag, the eight zones, the clamp and the persistence over `PipGesture` and the panel
// policy's bounds); this template draws the box those binds are put on and the chrome over the picture.
//
//   box        a ZStack [ the picture (core), the chrome of the placement ]. FLOATING gives it a card's corners, a one-DIP ring and a flyout
//              shadow; docked and fullscreen draw none of them. Visible is BOUND, so covering or releasing the picture re-renders and remounts
//              nothing; the three geometry binds and `FollowRect` are the engine's (docked: the box is placed over the reservation).
//   docked     a hover strip (mini player, full screen, off), right-aligned, no label.
//   staged     the picture alone: the full-screen stage shows it (Video mode) and draws its own chrome over it.
//   floating   a hover strip: the drag surface and the close button, inset by the corner width and the edge band so neither sits under a
//              resize zone; and the eight resize zones, a 3-row skeleton whose every non-zone cell is pass-through, topmost so a zone always
//              wins over the chrome. Corner rows are 12 tall, edge bands 6 thin; the south-east zone carries the one painted pixel of the layer.
//              ONE skeleton at every tier: on a Compact window the 14 x 12 corners (under the 40 touch floor) go inert, same size, and a press on
//              a band within the tier's target of either end grips that corner's other edge too, so no gesture is lost (as WinUI's, audit C0).
//
// Hover chrome costs no signal and no re-render: `Opacity 0 / HoverOpacity 1` under a container that earns hover with a no-op
// `OnPointerExit`. The strips are siblings of the picture, never ancestors (the hole rule).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's in-window video overlay and its chrome.</summary>
internal static class ClassicVideoPip
{
    /// <summary>The registered template of <see cref="ViewKeys.VideoPip"/>.</summary>
    public static Element Template(VideoPipProps props, in ViewContext ctx)
    {
        // Staged in the full-screen stage (its Video mode): the picture alone, following the stage's reservation; the stage draws its chrome.
        bool staged = props.Staged;
        bool floating = !staged && props.Placement == Video.SurfacePlacement.Floating;
        // The chrome's targets are the window tier's: a Compact window (C-Video-Compact) shows 40 x 40 buttons at rest on a 40 strip.
        var tier = ClassicPanelContentTiers.Of(ctx.Tier());
        var kids = new List<Element>(4) { props.Area() };
        if (!staged && props.Placement == Video.SurfacePlacement.Docked) kids.Add(DockedStrip(props, tier));
        if (floating) { kids.Add(Chrome(props, tier)); kids.Add(ResizeBands(props.Gestures, tier)); }

        return new BoxEl
        {
            // the presenter's box: where the picture is (the core reads its painted rect for the glide to and from the full-screen stage)
            Key = "video:presenter", OnRealized = props.Realized,
            Direction = 1, ClipToBounds = true, ZStack = true,
            // A BOUND Visible, so covering or releasing the picture re-renders and remounts nothing: the subtree goes inactive, the element
            // hides its DComp visual and pumps with an inert binding (nothing is placed or shown from this slot; the player's own state pump
            // never depended on this element, F132), and uncovering re-places the same visual with no new slot.
            Visible = props.Visible,
            // Docked: the engine places this box over the reservation's painted rect in the same frame (F169) and the three binds below
            // stand down; every other placement is driven by them as before.
            FollowRect = props.FollowRect,
            Width = props.Width,
            Height = props.Height,
            Transform = props.Transform,
            Fill = ColorF.Transparent,
            Corners = floating ? CornerRadius4.All(Radii.Card) : CornerRadius4.All(props.StagedCorner),
            BorderWidth = floating ? 1f : 0f,
            BorderColor = floating ? Prop.Of(static () => Tok.StrokeCardDefault) : ColorF.Transparent,
            Shadow = floating ? Elevation.Flyout : default,
            OnPointerExit = static () => { },
            Children = kids.ToArray(),
        };
    }

    // ── the docked strip ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The hover-revealed top strip: mini player, full screen, off, right-aligned, no label (shown at rest on a Compact window).</summary>
    static Element DockedStrip(VideoPipProps props, ClassicPanelContentLayout tier) => new BoxEl
    {
        Grow = 1f, Direction = 1, HitTestPassThrough = true,
        Children =
        [
            new BoxEl
            {
                Height = MathF.Max(tier.MediaStripH, tier.MediaGlyphBox), Shrink = 0f, Direction = 0,
                AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Gap = Spacing.XXS,
                Padding = new Edges4(Spacing.S, 0f, Spacing.S, 0f),
                Gradient = Tok.ScrimTop,
                Opacity = tier.MediaChromeAtRest ? 1f : 0f, HoverOpacity = 1f,
                HoverDurationMs = Design.Motion.Fast, HoverEasing = Easing.FluentDecelerate,
                Children =
                [
                    Glyph(SegoeGlyphs.PictureInPicture, Loc.Get(Strings.Player.VideoMiniPlayer), props.ToMiniPlayer, tier),
                    Glyph(SegoeGlyphs.VideoFullScreen, Loc.Get(Strings.Player.VideoFullScreen), props.ToFullscreen, tier),
                    Glyph(Icons.Cancel, Loc.Get(Strings.Player.TurnOffVideo), props.TurnOffDocked, tier),
                ],
            },
        ],
    };

    /// <summary>A hover-revealed chrome glyph on the on-media ladder (24 x 24, 40 x 40 on a Compact window; 11-DIP icon). Its tooltip is its
    /// name, and names the DESTINATION.</summary>
    static Element Glyph(string glyph, string tip, Action onClick, ClassicPanelContentLayout tier) => ToolTip.Wrap(new BoxEl
    {
        Width = tier.MediaGlyphBox, Height = tier.MediaGlyphBox, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Corners = CornerRadius4.All(Radii.Control),
        Fill = ColorF.Transparent,
        HoverFill = Tok.OnMediaPrimary with { A = ClassicVideoRules.GlyphHoverAlpha },
        PressedFill = Tok.OnMediaPrimary with { A = ClassicVideoRules.GlyphPressedAlpha },
        Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false,
        Cursor = CursorId.Hand, OnClick = onClick,
        Children = [new TextEl(glyph) { Size = ClassicVideoRules.GlyphSize, FontFamily = Tok.Definition.Fonts.Icon, Color = Tok.OnMediaSecondary, HoverColor = Tok.OnMediaPrimary }],
    }, tip);

    // ── the mini player's chrome ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The hover strip: a drag surface and the close button, inset by the corner width and the edge band so neither sits under a
    /// resize zone. On a Compact window (C-Video-Compact) it shows at rest, 40 x 40 targets, with full screen at its leading end.</summary>
    static Element Chrome(VideoPipProps props, ClassicPanelContentLayout tier)
    {
        var gestures = props.Gestures;
        var dragSurface = new BoxEl
        {
            Grow = 1f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center,
            Cursor = CursorId.SizeAll,
            OnRealized = gestures.DragRealized,
            OnPointerDown = gestures.DragDown,
            OnDrag = gestures.DragMove,
            OnClick = gestures.Commit,          // an OnDrag node's click IS its release edge
            OnDragCanceled = gestures.Commit,
        };
        var close = Glyph(Icons.Cancel, Loc.Get(Strings.Player.TurnOffVideo), props.ClosePip, tier);
        var strip = new BoxEl
        {
            Height = MathF.Max(tier.MediaStripH, tier.MediaGlyphBox + Video.Pip.EdgeBand), Shrink = 0f, Direction = 0,
            Padding = new Edges4(Video.Pip.CornerW, Video.Pip.EdgeBand, Video.Pip.CornerW, 0f),
            Gradient = Tok.ScrimTop,
            Corners = new CornerRadius4(Radii.Card, Radii.Card, 0f, 0f),
            Opacity = tier.MediaChromeAtRest ? 1f : 0f, HoverOpacity = 1f,
            HoverDurationMs = Design.Motion.Fast, HoverEasing = Easing.FluentDecelerate,
            Children = tier.MediaChromeAtRest
                ? [Glyph(SegoeGlyphs.VideoFullScreen, Loc.Get(Strings.Player.VideoFullScreen), props.ToFullscreen, tier), dragSurface, close]
                : [dragSurface, close],
        };
        return new BoxEl { Grow = 1f, Direction = 1, HitTestPassThrough = true, Children = [strip] };
    }

    /// <summary>The eight resize zones: a 3-row skeleton whose every non-zone cell is pass-through, topmost so a zone always wins over the
    /// chrome. Corner rows are 12 tall, edge bands 6 thin. Where the tier has a least target (Compact's 40) a corner cell is under it: the
    /// corners go inert (the same cell, pass-through) and each band grips the corner's other edge too when a press lands within that target of
    /// either of its ends.</summary>
    static Element ResizeBands(IVideoPipGestures gestures, ClassicPanelContentLayout tier)
    {
        bool corners = tier.Target <= 0f;
        float reach = tier.Target;

        BoxEl Band(int slot, Video.PipEdge edge, CursorId cursor) => new BoxEl
        {
            Cursor = cursor,
            OnRealized = h => gestures.ZoneRealized(slot, h),
            OnPointerDown = p => gestures.ZoneDown(slot, p),
            OnDrag = p => gestures.ZoneMove(slot, edge, p),
            OnClick = gestures.Commit,
            OnDragCanceled = gestures.Commit,
        };

        // An edge band: its own edge, plus the corner's other edge for a press within `reach` of either end (none above Compact).
        BoxEl EdgeBand(int slot, Video.PipEdge edge, CursorId cursor, bool horizontal)
        {
            var grip = new EdgeReach(edge, horizontal, reach);
            return new BoxEl
            {
                Cursor = cursor,
                OnBoundsChanged = grip.Measure,
                OnRealized = h => gestures.ZoneRealized(slot, h),
                OnPointerDown = p => { grip.Press(p); gestures.ZoneDown(slot, p); },
                OnDrag = p => gestures.ZoneMove(slot, grip.Edge, p),
                OnClick = gestures.Commit,
                OnDragCanceled = gestures.Commit,
            };
        }

        // A corner cell: it grips its two edges, or (Compact) it is an inert pass-through cell of the same size, so the tree never changes shape.
        BoxEl Corner(int slot, Video.PipEdge edge, CursorId cursor) => (corners
            ? Band(slot, edge, cursor)
            : new BoxEl { HitTestPassThrough = true }) with { Width = Video.Pip.CornerW, Height = Video.Pip.CornerH };

        return new BoxEl
        {
            Grow = 1f, Direction = 1, HitTestPassThrough = true,
            Children =
            [
                new BoxEl
                {
                    Height = Video.Pip.CornerH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Start, HitTestPassThrough = true,
                    Children =
                    [
                        Corner(0, Video.PipEdge.Left | Video.PipEdge.Top, CursorId.SizeNWSE),
                        EdgeBand(1, Video.PipEdge.Top, CursorId.SizeNS, horizontal: true) with { Grow = 1f, Height = Video.Pip.EdgeBand },
                        Corner(2, Video.PipEdge.Right | Video.PipEdge.Top, CursorId.SizeNESW),
                    ],
                },
                new BoxEl
                {
                    Grow = 1f, MinHeight = 0f, Direction = 0, HitTestPassThrough = true,
                    Children =
                    [
                        EdgeBand(3, Video.PipEdge.Left, CursorId.SizeWE, horizontal: false) with { Width = Video.Pip.EdgeBand },
                        new BoxEl { Grow = 1f, MinWidth = 0f, HitTestPassThrough = true },
                        EdgeBand(4, Video.PipEdge.Right, CursorId.SizeWE, horizontal: false) with { Width = Video.Pip.EdgeBand },
                    ],
                },
                new BoxEl
                {
                    Height = Video.Pip.CornerH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.End, HitTestPassThrough = true,
                    Children =
                    [
                        Corner(5, Video.PipEdge.Left | Video.PipEdge.Bottom, CursorId.SizeNESW),
                        EdgeBand(6, Video.PipEdge.Bottom, CursorId.SizeNS, horizontal: true) with { Grow = 1f, Height = Video.Pip.EdgeBand },
                        // The SE zone carries the one painted pixel of this layer, revealed with the chrome.
                        Corner(7, Video.PipEdge.Right | Video.PipEdge.Bottom, CursorId.SizeNWSE) with
                        {
                            Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.End,
                            Opacity = 0f, HoverOpacity = 1f,
                            HoverDurationMs = Design.Motion.Fast, HoverEasing = Easing.FluentDecelerate,
                            Children =
                            [
                                new BoxEl
                                {
                                    Width = ClassicVideoRules.GripMark, Height = ClassicVideoRules.GripMark,
                                    Margin = new Edges4(0f, 0f, ClassicVideoRules.GripMarkInset, ClassicVideoRules.GripMarkInset), HitTestVisible = false,
                                    Corners = new CornerRadius4(0f, 0f, Radii.Control, 0f),
                                    Fill = Tok.OnMediaTertiary,
                                },
                            ],
                        },
                    ],
                },
            ],
        };
    }

    /// <summary>An edge band's grip: its own edge, plus the corner's other edge when the press lands within <c>reach</c> of either end.</summary>
    sealed class EdgeReach(Video.PipEdge own, bool horizontal, float reach)
    {
        float _length;
        Video.PipEdge _near;

        /// <summary>The edges the current press grips.</summary>
        public Video.PipEdge Edge => own | _near;

        public void Measure(RectF r) => _length = horizontal ? r.W : r.H;

        public void Press(Point2 local)
        {
            float at = horizontal ? local.X : local.Y;
            _near = reach <= 0f ? Video.PipEdge.None
                : at <= reach ? (horizontal ? Video.PipEdge.Left : Video.PipEdge.Top)
                : at >= _length - reach ? (horizontal ? Video.PipEdge.Right : Video.PipEdge.Bottom)
                : Video.PipEdge.None;
        }
    }
}
