// ── Themes/Common/CommonPlayerRail.cs — the progress line of the full-screen and the mini player, in a theme's look ──────────
//
// The gesture, the pixel dwell, the one seek per drag, the tips over the line and the keyboard's ladder are the player bar's own (`SeekRailProps`,
// `ISeekRailHost`); this draws the line over it: a track, the played part (a compositor scale, never a re-render) and a thumb. A theme states its
// look (`PlayerRailLook`): WinUI's ring with the accent in it, Zune's hairline whose thumb comes under the pointer. Classic draws its own wave
// (`ClassicWaveRail`) in the same band (`PlayerRailPointer.Band`).
//
// Three places (`PlayerSeekForm`): along a window's foot it is one flat line in every theme, a hairline that thickens under the pointer; between the
// times and across the full screen it is the theme's. A stream with nothing to rewind is a plain line that takes no input.
//
// A line answers a right-click with nothing (the player's own right-click opens its menu).

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Input;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

using R0 = Wavee.Themes.Common.CommonPlayerRailRules;

namespace Wavee.Themes.Common;

/// <summary>How a theme draws the line in one of its places.</summary>
internal sealed record PlayerRailLook
{
    /// <summary>The track's and the played part's thickness, and their corner.</summary>
    public required float Track { get; init; }
    public required float Corner { get; init; }

    /// <summary>The thumb's diameter, the accent dot in its middle (0: a solid thumb) and its fill.</summary>
    public required float Thumb { get; init; }
    public float ThumbDot { get; init; }
    public required Func<PlayerColours, ColorF> ThumbFill { get; init; }

    /// <summary>The thumb is there only under the pointer, while it is dragged and with the keyboard's focus.</summary>
    public bool ThumbOnHot { get; init; }

    /// <summary>A slider's handle where it is no disc (the parts of the stock <c>Slider</c>).</summary>
    public TemplateParts? Handle { get; init; }

    /// <summary>The thumb's hairline ring and its shadow.</summary>
    public float ThumbRing { get; init; }
    public ColorF ThumbRingInk { get; init; }
    public ShadowSpec? ThumbShadow { get; init; }
}

/// <summary>The pointer's side of one mounted line: is it over the line or holding it. The handlers are built once, so a re-render of the line
/// re-wires nothing.</summary>
internal sealed class PlayerRailPointer
{
    /// <summary>A line's answer to a right-click: nothing.</summary>
    internal static readonly Action<ContextRequestEventArgs> NoContext = static _ => { };

    readonly Signal<bool> _hot = new(false);
    readonly Action<Point2> _press, _move;
    readonly Action _commit, _cancel, _exit;
    readonly Action<bool> _focus;
    readonly Action<RectF> _bounds;
    ISeekRailHost? _host;
    bool _tip, _over, _held, _focused;

    /// <param name="onWidth">Told the band's width as it is laid out.</param>
    public PlayerRailPointer(Action<float>? onWidth = null)
    {
        _press = p => { _held = true; Tell(); _host?.PointerDown(p); };
        _commit = () => { _held = false; Tell(); _host?.Commit(); };
        _cancel = () => { _held = false; Tell(); _host?.Cancel(); };
        _move = p => { _over = true; Tell(); if (_tip) _host?.HoverMove(p); };
        _exit = () => { _over = false; Tell(); if (_tip) _host?.PointerExit(); };
        _focus = on => { _focused = on; Tell(); };
        _bounds = b => { _host?.BoundsChanged(b); onWidth?.Invoke(b.W); };
    }

    void Tell() => _hot.SetIfChanged(_over || _held || _focused);

    /// <summary>The pointer is on the line, or holds it, or the keyboard is there (subscribes).</summary>
    public IReadSignal<bool> Hot => _hot;

    /// <summary>The band a line's <paramref name="parts"/> stand in: it takes the press, the drag and the pointer, and places the chapters' ticks and
    /// the keyboard's clock over them.</summary>
    public BoxEl Band(SeekRailProps rail, float height, List<Element> parts)
    {
        var host = _host = rail.Host;
        bool enabled = rail.Enabled;
        _tip = rail.HoverTip;
        if (rail.Chapters is { } chapters) parts.Add(chapters);
        parts.Add(host.KeyLadderTick());
        return new BoxEl
        {
            Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = height, ZStack = true, Role = AutomationRole.Slider,
            IsEnabled = enabled, Cursor = enabled ? CursorId.Hand : null, OnBoundsChanged = _bounds, OnContextRequested = NoContext,
            AllowFocusOnInteraction = false, OnFocusChanged = _focus,   // a press leaves the focus where it was, so only the keyboard's holds the thumb
            OnPointerDown = enabled ? _press : null, OnDrag = enabled ? host.DragMove : null, OnClick = enabled ? _commit : null, OnDragCanceled = enabled ? _cancel : null,
            OnHoverMove = enabled ? _move : null, OnPointerExit = _exit,
            Children = parts.ToArray(),
        };
    }
}

internal static class CommonPlayerRail
{
    /// <summary>The line of <paramref name="request"/> in <paramref name="look"/>.</summary>
    public static Element Draw(PlayerSeekRequest request, PlayerRailLook look)
        => request.Form == PlayerSeekForm.Edge ? Edge(request)
         : request.Rail.Line ? Live(request, look.Track, look.Corner)
         : Embed.Comp(new Props(request, look), static () => new Line());

    /// <summary>The line along a window's foot, the same in every theme.</summary>
    public static Element Edge(PlayerSeekRequest request) => Embed.Comp(new Props(request, null), static () => new Foot());

    /// <summary>A stream with nothing to rewind: a line, not a slider.</summary>
    public static Element Live(PlayerSeekRequest request, float track, float corner) => new BoxEl
    {
        Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = R0.BandOf(request.Form), Direction = 0, AlignItems = FlexAlign.Center, HitTestVisible = false,
        Children = [new BoxEl { Grow = 1f, Height = track, Corners = CornerRadius4.All(corner), Fill = request.Colours.Accent, HitTestVisible = false }],
    };

    /// <summary>The accent, faint on a line that takes no input (one that is only waiting for its song keeps its strength).</summary>
    public static ColorF Played(in PlayerColours colours, SeekRailProps rail)
        => rail.Enabled || rail.Pending ? colours.Accent : colours.Accent with { A = colours.Accent.A * R0.DisabledAlpha };

    sealed record Props(PlayerSeekRequest Request, PlayerRailLook? Look);

    sealed class Line : Component
    {
        readonly PlayerRailPointer _pointer = new();

        public override Element Render()
        {
            var p = UseProps<Props>();
            var (rail, colours, look) = (p.Request.Rail, p.Request.Colours, p.Look!);
            var host = rail.Host;
            var played = Played(in colours, rail);
            var corners = CornerRadius4.All(look.Corner);
            var parts = new List<Element>(5)
            {
                new BoxEl { Grow = 1f, AlignSelf = FlexAlign.Center, Height = look.Track, Corners = corners, Fill = colours.Line, HitTestVisible = false },
                new BoxEl
                {
                    Grow = 1f, AlignSelf = FlexAlign.Center, Height = look.Track, Corners = corners, Fill = played,
                    TransformOriginX = 0f, Transform = host.FillTransform, HitTestVisible = false,
                },
            };
            if (rail.Enabled || rail.Pending)
                parts.Add(new BoxEl
                {
                    Width = look.Thumb, Height = look.Thumb, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Start, HitTestVisible = false,
                    Transform = host.ThumbTransform(look.Thumb), OnRealized = host.ThumbRealized,
                    Children = [Embed.Comp(new Thumb.Props(look, colours, _pointer.Hot.Value), static () => new Thumb())],
                });
            return _pointer.Band(rail, R0.BandOf(p.Request.Form), parts);
        }
    }

    /// <summary>The thumb: a little larger under the pointer, or there only then.</summary>
    sealed class Thumb : Component
    {
        public sealed record Props(PlayerRailLook Look, PlayerColours Colours, bool Hot);

        bool _seen;

        public override Element Render()
        {
            var p = UseProps<Props>();
            var look = p.Look;
            float rest = look.ThumbOnHot ? 0f : 1f, hot = look.ThumbOnHot ? 1f : R0.ThumbHot;
            float to = p.Hot ? hot : rest, from = _seen ? (p.Hot ? rest : hot) : to;
            _seen = true;
            var key = DepKey.From(p.Hot);
            UseTransition(AnimChannel.ScaleX, from, to, R0.ThumbMs, Easing.FluentDecelerate, key);
            UseTransition(AnimChannel.ScaleY, from, to, R0.ThumbMs, Easing.FluentDecelerate, key);
            return new BoxEl
            {
                Width = look.Thumb, Height = look.Thumb, Corners = Radii.Circle(look.Thumb), Fill = look.ThumbFill(p.Colours),
                BorderWidth = look.ThumbRing, BorderColor = look.ThumbRingInk, Shadow = look.ThumbShadow, HitTestVisible = false,
                AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, TransformOriginX = 0.5f, TransformOriginY = 0.5f,
                ScaleX = to, ScaleY = to,   // the rest values: the next song's colours draw it again
                Children = look.ThumbDot > 0f
                    ? [new BoxEl { Width = look.ThumbDot, Height = look.ThumbDot, Corners = Radii.Circle(look.ThumbDot), Fill = p.Colours.Accent, HitTestVisible = false }]
                    : [],
            };
        }
    }

    /// <summary>The line along a window's foot: it thickens upward under the pointer.</summary>
    sealed class Foot : Component
    {
        readonly PlayerRailPointer _pointer = new();

        public override Element Render()
        {
            var request = UseProps<Props>().Request;
            var (rail, colours) = (request.Rail, request.Colours);
            var line = new BoxEl
            {
                Grow = 1f, AlignSelf = FlexAlign.End, Height = _pointer.Hot.Value && rail.Enabled ? R0.EdgeHot : R0.EdgeRest, ZStack = true, ClipToBounds = true,
                Fill = colours.Line, HitTestVisible = false, Animate = LayoutTransition.BoundsT(SizeMode.ScaleCorrect),
                Children =
                [
                    new BoxEl
                    {
                        Grow = 1f, AlignSelf = FlexAlign.Stretch, Fill = Played(in colours, rail), HitTestVisible = false,
                        TransformOriginX = 0f, Transform = rail.Line ? Affine2D.Identity : rail.Host.FillTransform,
                    },
                ],
            };
            return _pointer.Band(rail, R0.EdgeBand, [line]);
        }
    }
}
