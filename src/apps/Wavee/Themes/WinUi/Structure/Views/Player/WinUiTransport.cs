// ── Themes/WinUi/Structure/Views/Player/WinUiTransport.cs — WinUI's seek rail, chapter ticks, readout and time labels (P6 W4a) ──────────
//
// Board Shell-Player: the seek row is the WinUI Slider's look over the core's scrub host: a 4-px rail (the strong control fill) under the
// accent value, the 18 thumb (the solid control fill, its ring the control stroke, the 12 accent dot) shown at rest as the board draws it,
// in a 24 hit box; the times either side in 40 slots (Caption 12, the secondary ink, centred). The Mini bar's progress edge is the 2-px
// accent line alone (no rail under it). Derived from Classic's pieces (a theme may not name another, WVTH001): the same keys, roles, binds
// and handlers; the core hosts keep the scrub controller, every hook and overlay, the chapter lease and the time formatting.
//
//   THE COST MODEL (ch 20 §9). Everything hot is a compositor bind (the fill's scale, the thumb's translate, the ticks' and the anchor's
//   translates) or a bound text channel (the digits, the readout, the tip's lines): a template runs only when its host re-renders on an
//   enablement / mode / advancing / live edge.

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

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's transport pieces: the seek rail, the chapter ticks and tip, the scrub readout, the time labels.</summary>
internal static class WinUiTransport
{
    // ══ THE SEEK RAIL ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.SeekRail"/>: the bespoke media rail (not a Slider) over the host's binds,
    /// or the live line when there is nothing to rewind.</summary>
    public static Element SeekRail(SeekRailProps props, in ViewContext ctx)
    {
        // NOTHING TO REWIND: the rail stops pretending to be one.
        if (props.Line)
        {
            var playing = props.Host.Playing;
            return Embed.Comp(() => new LiveLine(playing));
        }

        var host = props.Host;
        bool enabled = props.Enabled;
        // How it LOOKS: enabled, or refused only while the row loads (a skip): the fills and the thumb hold, only the input waits.
        bool drawn = enabled || props.Pending;
        // The mini bar's hairline (TC2, board C-PlayerBar mini): the played fraction as a 2-DIP line. Where it seeks (the bar's edge), a band under it
        // takes the pointer (ScrubHairline); elsewhere nothing to grab.
        if (props.Hairline && props.Scrubs) return ScrubHairline(host, enabled, drawn);
        if (props.Hairline)
            return new BoxEl
            {
                Height = WinUiTransportLayout.MiniProgressH, Grow = 1f, ZStack = true, ClipToBounds = true, HitTestVisible = false,
                Fill = ColorF.Transparent, OnBoundsChanged = host.BoundsChanged,
                Children =
                [
                    new BoxEl
                    {
                        Grow = 1f, Fill = drawn ? Tok.AccentDefault : Tok.FillControlStrong, HitTestVisible = false,
                        TransformOriginX = 0f, Transform = host.FillTransform,
                    },
                ],
            };
        Element chapters = props.Chapters ?? new BoxEl { HitTestVisible = false };
        var fill = new BoxEl
        {
            Grow = 1f, Height = WinUiTransportLayout.SeekTrack, AlignSelf = FlexAlign.Center,
            Fill = drawn ? Tok.AccentDefault : Tok.AccentDisabled,
            // Square: a scaled rounded rect shows cap slivers at the value edge.
            Corners = CornerRadius4.All(0f), HitTestVisible = false,
            TransformOriginX = 0f, Transform = host.FillTransform,
        };
        // The DVR rail's right end IS the live edge, so it is marked.
        Element[] railKids = props.Dvr
            ? new Element[]
            {
                fill,
                new BoxEl
                {
                    Grow = 1f, Height = WinUiTransportLayout.SeekTrack, Direction = 0, Justify = FlexJustify.End, HitTestVisible = false,
                    Children = [new BoxEl { Width = WinUiTransportLayout.LiveEdgeWidth, Height = WinUiTransportLayout.SeekTrack, Shrink = 0f, Fill = Tok.AccentDefault, HitTestVisible = false }],
                },
            }
            : new Element[] { fill };

        const float ring = WinUiTransportLayout.SeekRingDiameter;
        var stack = new BoxEl
        {
            // Shrink + MinWidth 0 on every layer: the engine's flex items do not shrink by default, and a ZStack can
            // measure its available width as its own size, so without them the rail keeps that width and paints under the
            // right cluster to the window edge.
            ZStack = true, Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = WinUiTransportLayout.SeekHitHeight, AlignItems = FlexAlign.Center, HitTestVisible = false,
            Children =
            [
                new BoxEl
                {
                    Height = WinUiTransportLayout.SeekTrack, Grow = 1f, Shrink = 1f, MinWidth = 0f, AlignSelf = FlexAlign.Center,
                    Fill = drawn ? Tok.FillControlStrong : Tok.FillControlStrongDisabled,
                    Corners = CornerRadius4.All(WinUiTransportLayout.SeekTrack / 2f), ClipToBounds = true, ZStack = true,
                    HitTestVisible = false, Children = railKids,
                },
                chapters,
                new BoxEl
                {
                    // The thumb: shown at rest (Shell-Player), the solid control fill in the control stroke, the 12 accent dot that grows on
                    // hover and shrinks on press (the WinUI Slider's own steps).
                    Width = ring, Height = ring,
                    AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Corners = CornerRadius4.All(ring / 2f),
                    Fill = Tok.FillControlSolid, BorderColor = Tok.StrokeControlDefault, BorderWidth = 1f,
                    Opacity = drawn ? 1f : 0f,
                    HitTestVisible = false, Transform = host.ThumbTransform(ring), OnRealized = host.ThumbRealized,
                    Children =
                    [
                        new BoxEl
                        {
                            Width = WinUiTransportLayout.SeekDot, Height = WinUiTransportLayout.SeekDot,
                            Corners = CornerRadius4.All(WinUiTransportLayout.SeekDot * 0.5f),
                            Fill = drawn ? Tok.AccentDefault : Tok.AccentDisabled,
                            HoverFill = enabled ? Tok.AccentSecondary : Tok.AccentDisabled,
                            PressedFill = enabled ? Tok.AccentTertiary : Tok.AccentDisabled,
                            HoverScale = enabled ? WinUiTransportLayout.SeekDotHover : 1f,
                            PressScale = enabled ? WinUiTransportLayout.SeekDotPress : 1f,
                            HoverDurationMs = Design.Motion.Standard, PressDurationMs = Design.Motion.Standard,
                            HitTestVisible = false,
                        },
                    ],
                },
                // The keyboard ladder's commit clock (zero-size; the rail never re-renders for it): placed wherever a rail is, so the bar,
                // the fullscreen stage and the on-media transport all commit their Left/Right steps.
                host.KeyLadderTick(),
            ],
        };

        // Click-anywhere + drag scrub; OnClick is the drag-END commit edge. Chapter decoration never owns input.
        return new BoxEl
        {
            Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = WinUiTransportLayout.SeekHitHeight, Direction = 0, AlignItems = FlexAlign.Center,
            Role = AutomationRole.Slider, IsEnabled = enabled,
            Cursor = enabled ? CursorId.Hand : null,
            OnBoundsChanged = host.BoundsChanged,
            OnPointerDown = enabled ? host.PointerDown : null,
            OnDrag = enabled ? host.DragMove : null,
            OnClick = enabled ? host.Commit : null,
            OnDragCanceled = enabled ? host.Cancel : null,
            OnHoverMove = props.HoverTip && enabled ? host.HoverMove : null,
            OnPointerExit = props.HoverTip ? host.PointerExit : null,
            Children = [stack],
        };
    }

    /// <summary>The Mini bar's progress edge that seeks (<see cref="SeekRailProps.Scrubs"/>): a <see cref="WinUiTransportLayout.MiniScrubBand"/>-tall
    /// band from the bar's top edge is the rail's hit box (press, drag, commit, cancel, as the full rail). At rest it draws the 2-DIP played line
    /// alone; while the pointer hovers or scrubs it the line is the rail's 4 with the strong rail behind it (eased, bound: no re-render). The
    /// readout rises from a zero-size anchor at the playhead.</summary>
    private static Element ScrubHairline(ISeekRailHost host, bool enabled, bool drawn)
    {
        var on = host.PointerOn;
        ColorF ink = drawn ? Tok.AccentDefault : Tok.FillControlStrong, rail = drawn ? Tok.FillControlStrong : Tok.FillControlStrongDisabled;
        float ease = Design.Reduced ? 0f : Design.Motion.Faster;
        return new BoxEl
        {
            Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = WinUiTransportLayout.MiniScrubBand, Direction = 1,
            Role = AutomationRole.Slider, IsEnabled = enabled, Cursor = enabled ? CursorId.Hand : null,
            OnBoundsChanged = host.BoundsChanged,
            OnPointerDown = enabled ? host.PointerDown : null,
            OnDrag = enabled ? host.DragMove : null,
            OnClick = enabled ? host.Commit : null,
            OnDragCanceled = enabled ? host.Cancel : null,
            OnHoverMove = enabled ? host.HoverMove : null,
            OnPointerExit = host.PointerExit,
            Children =
            [
                new BoxEl
                {
                    Height = WinUiTransportLayout.SeekTrack, Shrink = 0f, ZStack = true, ClipToBounds = true, HitTestVisible = false,
                    Children =
                    [
                        new BoxEl { Grow = 1f, HitTestVisible = false, BrushTransitionMs = ease, Fill = Prop.Of(() => on() ? rail : rail with { A = 0f }) },
                        new BoxEl
                        {
                            AlignSelf = FlexAlign.Start, Height = WinUiTransportLayout.MiniProgressH, Fill = ink, HitTestVisible = false,
                            TransformOriginX = 0f, Transform = host.FillTransform,
                        },
                        new BoxEl
                        {
                            Grow = 1f, HitTestVisible = false, BrushTransitionMs = ease, Fill = Prop.Of(() => on() ? ink : ink with { A = 0f }),
                            TransformOriginX = 0f, Transform = host.FillTransform,
                        },
                    ],
                },
                new BoxEl
                {
                    Width = 0f, Height = 0f, Shrink = 0f, HitTestVisible = false, Transform = host.ThumbTransform(0f), OnRealized = host.ThumbRealized,
                },
            ],
        };
    }

    /// <summary>The rail for a broadcast with NOTHING TO REWIND: a 2-DIP accent line that breathes 0.55 ↔ 1 over 3 s —
    /// only while playing, the window is active and motion is not reduced; otherwise the loop is REPLACED IN PLACE by a
    /// finite flat track so the frame loop quiesces. Not a slider: no hit test, no role.</summary>
    private sealed class LiveLine(IReadSignal<bool> playing) : Component
    {
        readonly IReadSignal<bool> _playing = playing;

        public override Element Render()
        {
            bool isPlaying = _playing.Value;
            bool windowActive = UseIsActive().Value;
            bool breathe = isPlaying && windowActive && !Design.Reduced;   // reduced motion is a VALUE, never a hook branch
            UseKeyframes(AnimChannel.Opacity, breathe ? WinUiTransportLayout.LiveLineBreathe : WinUiTransportLayout.LiveLineFlat,
                breathe ? WinUiTransportLayout.LiveLineBreatheMs : WinUiTransportLayout.LiveLineFlatMs, breathe, DepKey.From(breathe));

            // Shrink on both, like the rail (G-254): a grown line keeps its last arranged width across a narrowing
            // resize unless it may shrink, and pushes the right cluster off the bar.
            return new BoxEl
            {
                Grow = 1f, Shrink = 1f, Height = WinUiTransportLayout.SeekHitHeight, Direction = 0, AlignItems = FlexAlign.Center,
                HitTestVisible = false, Role = AutomationRole.None,
                Children =
                [
                    new BoxEl
                    {
                        Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = WinUiTransportLayout.LiveLineThickness,
                        Corners = CornerRadius4.All(WinUiTransportLayout.LiveLineCorner),
                        Fill = Tok.AccentDefault, HitTestVisible = false,
                    },
                ],
            };
        }
    }

    // ══ THE CHAPTER TICKS AND TIP ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.SeekChapters"/>: pure decoration over the scrub surface. Neither the ticks
    /// nor the moving anchor receive input.</summary>
    public static Element SeekChapters(SeekChaptersProps props, in ViewContext ctx)
    {
        var width = props.Width;
        var fractions = props.Fractions;
        var marks = new Element[fractions.Length + 1];
        for (int i = 0; i < fractions.Length; i++)
        {
            float fraction = fractions[i];
            marks[i] = new BoxEl
            {
                Key = "chapter-tick:" + i, Width = 1f, Height = WinUiTransportLayout.ChapterTickHeight, Shrink = 0, AlignSelf = FlexAlign.Center,
                Fill = Tok.TextSecondary, HitTestVisible = false,
                Transform = Prop.Of(() => Affine2D.Translation(fraction * width.Value, 0)),
            };
        }
        // A live node anchor lets the stock overlay positioner follow the composited pointer position and
        // clamp the bubble to the window. It is invisible and cannot steal the rail's capture/keyboard focus.
        var tipFraction = props.TipFraction;
        marks[^1] = new BoxEl
        {
            Key = "chapter-tip-anchor", Width = 1, Height = WinUiTransportLayout.ChapterTickHeight, Shrink = 0, AlignSelf = FlexAlign.Center,
            HitTestVisible = false, OnRealized = props.TipAnchorRealized,
            Transform = Prop.Of(() => Affine2D.Translation(Math.Clamp(tipFraction(), 0, 1) * width.Value, 0)),
        };
        return new BoxEl
        {
            ZStack = true, Grow = 1, Shrink = 1, MinWidth = 0, Height = WinUiTransportLayout.SeekHitHeight,
            AlignItems = FlexAlign.Center, HitTestVisible = false, Children = marks,
        };
    }

    /// <summary>The registered template of <see cref="ViewKeys.ChapterTip"/>: the time, the chapter's title and its range.</summary>
    public static Element ChapterTip(ChapterTipProps props, in ViewContext ctx)
    {
        var has = props.HasChapter;
        return new BoxEl
        {
            Direction = 1, Gap = WinUiTransportLayout.ChapterTipGap, Width = WinUiTransportLayout.ChapterTipWidth, MaxWidth = WinUiTransportLayout.ChapterTipMaxWidth,
            Acrylic = Tok.AcrylicFlyout, BorderColor = Tok.StrokeFlyoutDefault, BorderWidth = 1,
            Corners = Radii.ControlAll, Shadow = Elevation.Tooltip, Padding = WinUiTransportLayout.ChapterTipPadding,
            HitTestVisible = false,
            Children =
            [
                new TextEl(Prop.Of(props.Time))
                { Size = WinUiTransportLayout.ChapterTipTimeSize, Weight = WinUiTransportLayout.ChapterTipWeight, Color = Tok.TextPrimary },
                new TextEl(Prop.Of(props.Title))
                {
                    Size = WinUiTransportLayout.ChapterTipTitleSize, Weight = WinUiTransportLayout.ChapterTipWeight,
                    MaxLines = WinUiTransportLayout.ChapterTipTitleLines, Wrap = TextWrap.Wrap, Trim = TextTrim.CharacterEllipsis,
                    Color = Tok.TextPrimary, MinWidth = 0,
                    Visible = Prop.Of(has),
                },
                new TextEl(Prop.Of(props.Range))
                {
                    Size = WinUiTransportLayout.ChapterTipTimeSize, Color = Tok.TextSecondary,
                    Visible = Prop.Of(has),
                },
            ],
        };
    }

    // ══ THE SCRUB READOUT ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.SeekReadout"/>: the time under the pointer, in the Slider's own kind of
    /// bubble over the thumb (signal-bound, so the bubble never re-renders per move).</summary>
    public static Element SeekReadout(SeekReadoutProps props, in ViewContext ctx) => new BoxEl
    {
        Fill = ColorF.Transparent, Acrylic = Tok.AcrylicFlyout,
        BorderColor = Tok.StrokeFlyoutDefault, BorderWidth = 1f,
        Corners = Radii.ControlAll, Shadow = Elevation.Flyout,
        Padding = WinUiTransportLayout.ReadoutPadding,
        Children = [new TextEl(Prop.Of(props.Text)) { Size = WinUiTransportLayout.ReadoutSize, Color = Tok.TextPrimary }],
    };

    // ══ THE SEEK PREVIEW ════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.SeekPreview"/>: a thumbnail flyout. The acrylic card of every WinUI
    /// flyout (the overlay radius, the flyout ring and elevation), the picture inset by 4 so its control radius sits concentric in the
    /// card's, and one caption line: the time, and on an episode the chapter beside it. The picture is the core host's; the plate under
    /// it is what shows until its sheet decodes.</summary>
    public static Element SeekPreview(SeekPreviewProps props, in ViewContext ctx)
    {
        float width = WinUiTransportLayout.PreviewWidth;
        var has = props.HasLabel;
        var card = new BoxEl
        {
            Direction = 1, Gap = WinUiTransportLayout.PreviewGap, Padding = WinUiTransportLayout.PreviewPadding, AlignItems = FlexAlign.Center,
            Acrylic = Tok.AcrylicFlyout, BorderColor = Tok.StrokeFlyoutDefault, BorderWidth = 1,
            Corners = Radii.OverlayAll, Shadow = Elevation.Flyout, HitTestVisible = false,
            Enter = WinUiTransportLayout.PreviewEnter,
            Children =
            [
                new BoxEl
                {
                    Key = "winui-seek-preview-picture", Width = width, Height = width / props.Aspect, Shrink = 0,
                    Fill = Tok.MediaLetterbox, Corners = Radii.ControlAll, HitTestVisible = false,
                    Children = [props.Frame(width, Radii.ControlAll)],
                },
                new BoxEl
                {
                    Direction = 0, Gap = WinUiTransportLayout.PreviewCaptionGap, AlignItems = FlexAlign.Center, MaxWidth = width, HitTestVisible = false,
                    Children =
                    [
                        new TextEl(Prop.Of(props.Time))
                        {
                            Size = WinUiTransportLayout.PreviewTimeSize, Weight = WinUiTransportLayout.PreviewTimeWeight, Color = Tok.TextPrimary,
                            FontFeatures = FontFeatures.TabularFigures,
                        },
                        new TextEl(Prop.Of(props.Label))
                        {
                            Size = WinUiTransportLayout.PreviewLabelSize, Color = Tok.TextSecondary, Shrink = 1, MinWidth = 0,
                            MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Visible = Prop.Of(has),
                        },
                    ],
                },
            ],
        };
        bool overButtons = props.Surface == SeekRailSurface.Bar;
        return new BoxEl
        {
            Padding = overButtons ? WinUiTransportLayout.PreviewLiftBar : WinUiTransportLayout.PreviewLift, HitTestVisible = false,
            Children = [card],
        };
    }

    // ══ THE LYRIC TIP ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.SeekLyric"/>: the chapter tip's acrylic card (the ToolTip's padding and
    /// ring) with the time over the lyric line, the line wrapped to two lines at most. The card keeps the seek preview's air: clear of the
    /// thumb, and on the player bar above the whole bar so the transport buttons stay in view.</summary>
    public static Element SeekLyric(SeekLyricProps props, in ViewContext ctx)
    {
        var card = new BoxEl
        {
            Direction = 1, Gap = WinUiTransportLayout.ChapterTipGap, Width = WinUiTransportLayout.ChapterTipWidth,
            // A SOLID card, as the engine's teaching tip is: a frosted body cannot be carried into the turned pointer, and a pointer of
            // another colour than its card reads as a separate thing.
            Fill = Tok.FillSolidTertiary, BorderColor = Tok.StrokeSurfaceDefault, BorderWidth = 1,
            Corners = Radii.ControlAll, Shadow = Elevation.Tooltip, Padding = WinUiTransportLayout.ChapterTipPadding,
            HitTestVisible = false,
            Children =
            [
                new TextEl(Prop.Of(props.Time))
                {
                    Size = WinUiTransportLayout.ChapterTipTimeSize, Weight = WinUiTransportLayout.ChapterTipWeight, Color = Tok.TextSecondary,
                    FontFeatures = FontFeatures.TabularFigures,
                },
                new TextEl(Prop.Of(props.Line))
                {
                    Size = WinUiTransportLayout.ChapterTipTitleSize, Weight = WinUiTransportLayout.ChapterTipWeight,
                    MaxLines = WinUiTransportLayout.ChapterTipTitleLines, Wrap = TextWrap.Wrap, Trim = TextTrim.CharacterEllipsis,
                    Color = Tok.TextPrimary, MinWidth = 0, Visible = Prop.Of(props.HasLine),
                },
            ],
        };
        // Close to the rail, and tied to the pointer: a small wedge on the card's foot that stays on the POINTER (the core host moves it when
        // the window pushes the card sideways). It paints after the card and laps its edge by one pixel, so the edge does not cut its base.
        return new BoxEl
        {
            Direction = 1, HitTestVisible = false, Enter = WinUiTransportLayout.PreviewEnter,
            Children =
            [
                new BoxEl
                {
                    ZStack = true, HitTestVisible = false,
                    Children =
                    [
                        new BoxEl
                        {
                            Direction = 1, Padding = WinUiTransportLayout.LyricTipSides, HitTestVisible = false,
                            Children = [card, new BoxEl { Height = WinUiTransportLayout.LyricBeakShort, HitTestVisible = false }],
                        },
                        new BoxEl
                        {
                            Key = "seek-lyric-pointer", AlignSelf = FlexAlign.End, Height = WinUiTransportLayout.LyricBeakBand, ClipToBounds = true, ZStack = true,
                            HitTestVisible = false,
                            Children =
                            [
                                new BoxEl
                                {
                                    OffsetY = WinUiTransportLayout.LyricBeakRise, HitTestVisible = false,
                                    Children =
                                    [
                                        props.Pointer(WinUiTransportLayout.LyricBeakHalf, WinUiTransportLayout.LyricBeakKeepClear, static at => new BoxEl
                                        {
                                            Width = WinUiTransportLayout.LyricBeakLong, Height = WinUiTransportLayout.LyricBeakLong, Shrink = 0, ZStack = true,
                                            Transform = at, HitTestVisible = false,
                                            Children =
                                            [
                                                new BoxEl
                                                {
                                                    Width = WinUiTransportLayout.LyricBeakFill, Height = WinUiTransportLayout.LyricBeakFill,
                                                    OffsetX = WinUiTransportLayout.LyricBeakFillInset, OffsetY = WinUiTransportLayout.LyricBeakFillInset,
                                                    Rotation = WinUiTransportLayout.LyricBeakTurn, Fill = Tok.FillSolidTertiary, HitTestVisible = false,
                                                },
                                                new PolylineStrokeEl
                                                {
                                                    Width = WinUiTransportLayout.LyricBeakLong, Height = WinUiTransportLayout.LyricBeakLong,
                                                    P0 = WinUiTransportLayout.LyricBeakP0, P1 = WinUiTransportLayout.LyricBeakP1, P2 = WinUiTransportLayout.LyricBeakP2,
                                                    PointCount = WinUiTransportLayout.LyricBeakPoints, Color = Tok.StrokeSurfaceDefault, Thickness = 1, RoundCaps = false,
                                                },
                                            ],
                                        }),
                                    ],
                                },
                            ],
                        },
                    ],
                },
                new BoxEl { Height = WinUiTransportLayout.LyricTipGap, HitTestVisible = false },
            ],
        };
    }

    // ══ THE TIME LABELS ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.TimeLabel"/>: the digits' slot, or the live slot.</summary>
    public static Element TimeLabel(TimeLabelProps props, in ViewContext ctx)
    {
        if (props.LiveSlot) return Embed.Comp(() => new LiveSlot(props));

        bool right = props.Remaining;
        var ink = props.Ink;
        var caption = FluentGpu.Dsl.Ui.Caption("");
        Prop<string> label = Prop.Of(props.Label);
        // The remaining slot is a toggle: at Compact (the touch tier: the sheet's transport) its box is the 40 floor.
        var tiers = ctx.Tier();
        bool touch = right && tiers.Policy is not null && tiers.Window == WidthTier.Compact;
        return new BoxEl
        {
            // The slot is a reservation at rest (0:09 → 0:10 moves nothing) and a FLOOR while live (h:mm:ss).
            Width = props.IsLive ? float.NaN : WinUiTransportLayout.TimeSlotWidth, MinWidth = WinUiTransportLayout.TimeSlotWidth, Shrink = 0f,
            Height = touch ? WinUiTransportLayout.TouchSlotH : right ? WinUiTransportLayout.ToggleSlotH : float.NaN,
            Direction = 0, AlignItems = FlexAlign.Center,
            Justify = FlexJustify.Center,   // Shell-Player: the digits centred in their 40 slot
            HoverFill = right ? (ink is null ? Tok.FillSubtleSecondary : R.OnMedia.GlassHover) : ColorF.Transparent,
            PressedFill = right ? (ink is null ? Tok.FillSubtleTertiary : R.OnMedia.GlassPressed) : ColorF.Transparent,
            Corners = Radii.ControlAll,
            OnClick = right ? props.ToggleRemaining : null,
            // The flip is a control: reachable by keyboard (and the Settings "Also in: Player bar" door lands focus here).
            Role = right ? AutomationRole.Button : AutomationRole.None, Focusable = right, AllowFocusOnInteraction = false,
            Cursor = right ? CursorId.Hand : null,
            Children =
            [
                ink is { } inkColor
                    ? caption with { Text = label, Color = inkColor, Wrap = TextWrap.NoWrap }
                    : caption with { Text = label, Wrap = TextWrap.NoWrap },
            ],
        };
    }

    /// <summary>The right slot while live: ONE 104-DIP reservation, right-aligned, holding the LIVE word-mark or —
    /// behind a rewindable window — the GO LIVE action. The swap moves nothing (parity 65); which of the two is the
    /// model's DECIDED edge state, never a threshold here.</summary>
    private sealed class LiveSlot(TimeLabelProps props) : Component
    {
        readonly TimeLabelProps _props = props;
        readonly Prop<string> _goLive = Prop.Of(props.GoLiveText);

        public override Element Render()
        {
            var props = _props;
            bool offer = UseComputed(props.OffersGoLive).Value;
            ColorF fg = props.Ink ?? R.Ink.AccentDecor;
            bool media = props.Ink is not null;
            Element face = offer
                ? new BoxEl
                {
                    // A TEXT button, not a plate — a filled accent here would outrank the transport itself.
                    MinWidth = WinUiTransportLayout.GoLiveMinWidth, Shrink = 0f, Height = WinUiTransportLayout.GoLiveHeight,
                    Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Padding = new Edges4(Spacing.XS, 0f, Spacing.XS, 0f), Corners = Radii.ControlAll,
                    HoverFill = media ? R.OnMedia.GlassHover : Tok.FillSubtleSecondary,
                    PressedFill = media ? R.OnMedia.GlassPressed : Tok.FillSubtleTertiary,
                    HoverScale = R.Motion.ScaleSubtle.Hover, PressScale = R.Motion.ScaleSubtle.Press,
                    Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand,
                    OnClick = props.GoLive,
                    Children =
                    [
                        new TextEl(_goLive)
                        {
                            Size = WinUiTransportLayout.LiveTextSize, LineHeight = WinUiTransportLayout.LiveTextLineHeight,
                            Weight = WinUiTransportLayout.LiveTextWeight, Color = fg, Wrap = TextWrap.NoWrap,
                        },
                    ],
                }
                : new BoxEl
                {
                    Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Gap = Spacing.XXS,
                    Children =
                    [
                        // STATIC red: a blinking dot would keep the frame loop awake for its whole life.
                        new BoxEl
                        {
                            Width = WinUiTransportLayout.LiveDotSize, Height = WinUiTransportLayout.LiveDotSize, Shrink = 0f,
                            Corners = CornerRadius4.All(WinUiTransportLayout.LiveDotCorner), Fill = Tok.SystemFillCritical,
                        },
                        new BoxEl
                        {
                            Height = WinUiTransportLayout.LiveBadgeHeight, Padding = new Edges4(Spacing.XXS, 0f, Spacing.XXS, 0f), Shrink = 0f,
                            Corners = CornerRadius4.All(WinUiTransportLayout.LiveBadgeCorner), BorderWidth = 1f, BorderColor = fg,
                            AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                            Children =
                            [
                                new TextEl(Loc.Get(Strings.Play.Live))
                                {
                                    Size = WinUiTransportLayout.LiveTextSize, LineHeight = WinUiTransportLayout.LiveTextLineHeight,
                                    Weight = WinUiTransportLayout.LiveTextWeight, Color = fg, Wrap = TextWrap.NoWrap,
                                },
                            ],
                        },
                    ],
                };

            return new BoxEl
            {
                Width = WinUiTransportLayout.LiveSlotWidth, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End,
                Children = [face],
            };
        }
    }
}
