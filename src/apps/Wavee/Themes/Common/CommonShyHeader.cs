// ── Themes/Common/CommonShyHeader.cs — a page head whose own pieces travel into the pinned bar (WinUI and Classic) ─────────────────────
//
// A pinned head used to be two pictures of one page: the open head slid away under the page's top and a bar faded in over it. Here the head's OWN pieces go to the
// bar: the cover shrinks into the bar's cover, the title and the names become its two lines, and the page's real buttons (one set, never a copy) slide to its far end.
//
//   rest                                            pinned
//   ┌────────┐  EYEBROW                             ┌──┐ Title                 [Play|v] [Shuffle] [Save] ...
//   │        │  Title                      --->     └──┘ Names · facts
//   │ cover  │  Names · facts                       ─────────────────────────────────────────────────────────
//   └────────┘  [Play|v] [Shuffle] [Save] ...
//
// Everything is a scroll effect (`ScrollEffect`: offset in, translation / scale / opacity out), so it follows the wheel, a touch and a scroll bar alike, stops where
// the scroll stops and runs back the way it came. Nothing here runs per frame on the UI thread and nothing is laid out again.
//
//   · WHERE FROM. The head is an ordinary flex layout, so a piece's rest place is read from the layout (`ShyLedger`), not computed again beside it.
//   · WHERE TO. `ShyPath`: one point of the piece (a cover's corner, a text line's leading edge and middle) and the bar's point it docks on, at the bar's size.
//   · SHARP TEXT. A run is rasterised at the size it is laid out at, so a 40 title scaled to 14 would stay soft for as long as the bar is pinned. The bar's own run
//     (its twin, at its real size) rides the SAME path under the inverse scale and takes over just before the piece docks.
//   · ONE NODE, ONE OWNER. A scroll effect and a FLIP both write a node's transform. The pieces therefore sit in boxes of their own INSIDE the head's FLIP rows.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Scene;
using FluentGpu.Scroll.Effects;
using FluentGpu.Signals;
using Rules = Wavee.Themes.Common.CommonShyHeaderRules;

namespace Wavee.Themes.Common;

/// <summary>The clock of one head's collapse, in DIP of scroll: the whole way (<see cref="Span"/>), where the identity has docked (<see cref="Dock"/>) and where the
/// buttons stand over their place in the bar (<see cref="Slide"/>).</summary>
internal readonly record struct ShyTimes(double Span, double Dock, double Slide)
{
    /// <summary>The buttons are the head's lowest row and travel the whole collapse. The identity docks as their top passes the foot of the bar's words, so the two
    /// never share a line; by then the buttons already stand at the bar's far end, and rise beside the words.</summary>
    public static ShyTimes Of(float span, float buttonsTop, float buttonsBarTop, float barWordsFoot)
    {
        float way = buttonsTop - buttonsBarTop;
        float dock = way > 1f ? Math.Clamp((buttonsTop - barWordsFoot - Rules.PassAir) / way, Rules.DockMin, 1f) : 1f;
        return new(span, span * dock, span * MathF.Min(Rules.Slide, dock));
    }

    /// <summary>No button docks: the identity has docked when what only the bar has comes in beside it.</summary>
    public static ShyTimes Alone(float span)
    {
        double dock = Math.Max(span - Rules.BarBand, span * Rules.DockMin);
        return new(span, dock, Math.Min(span * Rules.Slide, dock));
    }

    /// <summary>A share of the whole collapse.</summary>
    public double Of(float share) => Span * share;

    /// <summary>A share of the identity's way into the bar.</summary>
    public double Way(float share) => Dock * share;

    /// <summary>The offset from which what only the bar has fades in.</summary>
    public double BarFrom => Math.Max(0.0, Span - Rules.BarBand);
}

/// <summary>One piece's way into the bar, in the head's own coordinates: the piece's corner at rest (<see cref="X"/>, <see cref="Y"/>: the pivot it shrinks about),
/// the point of it that docks (<see cref="Ox"/>, <see cref="Oy"/> from that corner), the point it docks on (<see cref="ToX"/>, <see cref="ToY"/>), the size it docks at,
/// and where in the scroll its sideways move, its rise and its size arrive.</summary>
internal readonly record struct ShyPath(float X, float Y, float Ox, float Oy, float ToX, float ToY, float Scale, double EndX, double EndY)
{
    float Dx => ToX - X - Scale * Ox;
    float Dy => ToY - Y - Scale * Oy;

    /// <summary>The travelling piece: its box moves (this), its content shrinks about its corner (<see cref="Shrink"/>).</summary>
    public ScrollEffect[] Move(ScrollEffect? fade = null) => CommonShyHeader.Rows(
        CommonShyHeader.Across(0.0, EndX, 0f, Dx), ScrollEffect.Parallax(0.0, EndY, 0f, Dy), fade);

    /// <inheritdoc cref="Move"/>
    public ScrollEffect Shrink => ScrollEffect.Scale(0.0, EndY, 1f, Scale);

    /// <summary>How far the docking point has moved up or down (negative: up) after <paramref name="offset"/> of scroll: the pace a neighbour that only leaves keeps.</summary>
    public float RiseBy(double offset) => (float)(Math.Min(offset, EndY) / Math.Max(1.0, EndY)) * (ToY - Y - Oy);

    /// <summary>How long a line from the piece's corner may be, at its own size, to end at <paramref name="right"/> while the scroll stands at <paramref name="offset"/>.</summary>
    public float LineRoom(double offset, float right)
        => (right - X - Dx * (float)(Math.Min(offset, EndX) / Math.Max(1.0, EndX))) / (1f + (Scale - 1f) * (float)(Math.Min(offset, EndY) / Math.Max(1.0, EndY)));

    /// <summary>The bar's own piece on the same way: laid out in the bar at (<paramref name="x"/>, <paramref name="y"/>), its docking point <paramref name="oy"/> under
    /// that corner. It covers the travelling piece at every offset (the same point, the same drawn size: <see cref="Grow"/>) and rests, untouched, once docked.</summary>
    public ScrollEffect[] Twin(float x, float y, float oy, ScrollEffect fade)
    {
        float fromX = X + Ox - x, fromY = Y + Oy - y - oy / Scale;
        return CommonShyHeader.Rows(
            CommonShyHeader.Across(0.0, EndX, fromX, fromX + Dx), CommonShyHeader.Across(0.0, EndY, 0f, (Scale - 1f) * Ox),
            ScrollEffect.Parallax(0.0, EndY, fromY, fromY + Dy + (Scale - 1f) * (Oy - oy / Scale)), fade);
    }

    /// <summary>A piece only the bar has, which keeps its place beside this one's: it goes along with the docking point.</summary>
    public ScrollEffect[] Follow(ScrollEffect fade) => CommonShyHeader.Rows(
        CommonShyHeader.Across(0.0, EndX, X + Ox - ToX, 0f), ScrollEffect.Parallax(0.0, EndY, Y + Oy - ToY, 0f), fade);

    /// <inheritdoc cref="Twin"/>
    public ScrollEffect Grow => ScrollEffect.Scale(0.0, EndY, 1f / Scale, 1f);
}

/// <summary>Where a head's pieces stand at rest, in the head's own coordinates, read from the layout: a piece on its way keeps its rest place (a scroll effect moves
/// paint, never layout). The head's boxes report every move through <see cref="Moved"/>; a render that called <see cref="Track"/> runs again in the same frame, so
/// the ways it bakes always start where the pieces are laid out now.</summary>
internal sealed class ShyLedger
{
    readonly Signal<int> _moves = new(0);
    readonly NodeHandle[] _nodes;
    readonly RectF[] _rest;
    readonly float[] _words;
    readonly Action<NodeHandle>[] _at;
    NodeHandle _head;

    public ShyLedger(int pieces)
    {
        _nodes = new NodeHandle[pieces];
        _rest = new RectF[pieces];
        _words = new float[pieces];
        _at = new Action<NodeHandle>[pieces];
        for (int i = 0; i < pieces; i++) { int piece = i; _at[i] = node => _nodes[piece] = node; }
        Head = node => _head = node;
        Moved = _ => _moves.Value = _moves.Peek() + 1;
    }

    /// <summary>The head's own box (<c>OnRealized</c>).</summary>
    public Action<NodeHandle> Head { get; }

    /// <summary>A piece's box (<c>OnRealized</c>).</summary>
    public Action<NodeHandle> At(int piece) => _at[piece];

    /// <summary>For every box between the head and its pieces (<c>OnBoundsChanged</c>).</summary>
    public Action<RectF> Moved { get; }

    /// <summary>Subscribe the running render to the pieces' moves.</summary>
    public void Track() => _ = _moves.Value;

    /// <summary>The head's size as it is laid out now; empty before its first layout.</summary>
    public Size2 Size(SceneStore? scene)
    {
        if (scene is null || _head.IsNull || !scene.IsLive(_head)) return default;
        RectF head = scene.AbsoluteLayoutRect(_head);
        return new Size2(head.W, head.H);
    }

    /// <summary>The piece's rest box; the last one it had while its page is drawn anew. False before its first layout, and while the head has put it away (a form that
    /// shows no such piece).</summary>
    public bool Find(SceneStore? scene, int piece, out RectF rest)
    {
        if (scene is not null && !_head.IsNull && scene.IsLive(_head) && !_nodes[piece].IsNull && scene.IsLive(_nodes[piece]))
        {
            for (NodeHandle node = _nodes[piece]; !node.IsNull && node != _head; node = scene.Parent(node))
                if ((scene.Flags(node) & NodeFlags.Visible) == 0) { rest = default; return false; }
            RectF head = scene.AbsoluteLayoutRect(_head), at = scene.AbsoluteLayoutRect(_nodes[piece]);
            if (at.W > 0f && at.H > 0f) _rest[piece] = new RectF(at.X - head.X, at.Y - head.Y, at.W, at.H);
        }
        rest = _rest[piece];
        return rest.W > 0f;
    }

    /// <summary>How far a button's words stand in it: the leading edge of its widest run (the label, not the glyph before it); 0 without any. With <paramref name="other"/>
    /// (the button of the bar's own it becomes, which may be the glyph alone): of the run that one shows, where this has it too.</summary>
    public float WordsX(SceneStore? scene, int piece, int other = -1)
    {
        if (scene is null || _nodes[piece].IsNull || !scene.IsLive(_nodes[piece])) return _words[piece];
        NodeHandle run = default, theirs = default;
        float widest = 0f;
        if (other >= 0 && !_nodes[other].IsNull && scene.IsLive(_nodes[other])) Widest(scene, _nodes[other], ref theirs, ref widest);
        if (!theirs.IsNull)
        {
            var says = scene.Paint(theirs).Text;
            Last(scene, _nodes[piece], node => scene.Paint(node).Text == says, ref run);
        }
        widest = 0f;
        if (run.IsNull) Widest(scene, _nodes[piece], ref run, ref widest);
        return _words[piece] = run.IsNull ? 0f : scene.AbsoluteLayoutRect(run).X - scene.AbsoluteLayoutRect(_nodes[piece]).X;
    }

    static void Widest(SceneStore scene, NodeHandle node, ref NodeHandle run, ref float widest)
    {
        if (scene.Paint(node).VisualKind == VisualKind.Text && scene.Bounds(node).W > widest) (run, widest) = (node, scene.Bounds(node).W);
        for (NodeHandle child = scene.FirstChild(node); !child.IsNull; child = scene.NextSibling(child)) Widest(scene, child, ref run, ref widest);
    }

    /// <summary>A piece's <paramref name="words"/> as they are drawn now (their width, and whether the draw cuts them); not text before their first layout at
    /// <paramref name="size"/>.</summary>
    public TextOverflow Drawn(SceneStore? scene, InputHooks? hooks, int piece, string words, float size)
    {
        if (scene is null || hooks?.Fonts is not { } fonts || hooks.Strings is not { } strings || _nodes[piece].IsNull || !scene.IsLive(_nodes[piece])) return TextOverflow.NotText;
        NodeHandle run = default;
        Last(scene, _nodes[piece], node => string.Equals(strings.Resolve(scene.Paint(node).Text), words, StringComparison.Ordinal), ref run);
        return run.IsNull || MathF.Abs(scene.Layout(run).TextStyle.SizeDip - size) > 0.01f ? TextOverflow.NotText : TextOverflowQuery.Query(scene, fonts, run);
    }

    // The last one: a title that wraps has the one line it becomes before it (CommonShyHeader.TitleLines).
    static void Last(SceneStore scene, NodeHandle node, Func<NodeHandle, bool> says, ref NodeHandle run)
    {
        if (scene.Paint(node).VisualKind == VisualKind.Text && says(node)) run = node;
        for (NodeHandle child = scene.FirstChild(node); !child.IsNull; child = scene.NextSibling(child)) Last(scene, child, says, ref run);
    }
}

/// <summary>The size a run of the head docks at: the bar's own run over it, by WIDTH. A ramp's large and small steps are different cuts of the face (Segoe UI Variable:
/// Display, Text, Small), so the same words are not as wide as their sizes say; matched by width, the two runs lie on each other while one takes over from the other.
/// Probed once per words and size.</summary>
internal sealed class ShyShrink
{
    string? _words;
    float _size, _column;
    ShyRun _run;

    /// <summary><paramref name="words"/> as the head's run and as the bar's.</summary>
    public ShyRun Of(InputHooks? hooks, string words, TextEl head, TextEl bar)
    {
        if (Holds(words, head.Size, float.PositiveInfinity)) return _run;
        return words.Length > 0 && TextProbe.TryMeasure(hooks, head, words, float.PositiveInfinity, out _, out float wide)
            ? Keep(hooks, words, head, bar, float.PositiveInfinity, wide, cut: false)
            : Guess(head.Size, head, bar);
    }

    /// <summary>As <see cref="Of"/>, for a run that shrinks to its column (<see cref="TextEl.MinSize"/>) before it is cut or wraps, or is cut: its real width is read
    /// where it is drawn (<paramref name="piece"/> of <paramref name="at"/>), once per words, size and column. One that wraps is weighed as the one line it becomes; where
    /// it tries for one line first (<see cref="TextFitMode.OneLineFirst"/>), it wraps at its least size.</summary>
    public ShyRun OfDrawn(InputHooks? hooks, SceneStore? scene, ShyLedger at, int piece, string words, TextEl head, TextEl bar)
    {
        if (!at.Find(scene, piece, out RectF box)) return Guess(head.Size, head, bar);
        float column = box.W;
        if (Holds(words, head.Size, column)) return _run;
        var drawn = words.Length > 0 ? at.Drawn(scene, hooks, piece, words, head.Size) : TextOverflow.NotText;
        if (!drawn.IsText) return Guess(head.Size, head, bar);
        int lines = Math.Max(1, drawn.DrawnLines);
        if (lines == 1) return Keep(hooks, words, head, bar, column, drawn.NaturalSize.Width, drawn.DrawnCut, lines);
        float size = head.FitMode == TextFitMode.OneLineFirst && head.MinSize > 0f ? head.MinSize : head.Size;
        return TextProbe.TryMeasure(hooks, head with { Size = size }, words, float.PositiveInfinity, out _, out float wide)
            ? Keep(hooks, words, head, bar, column, wide, drawn.DrawnCut, lines, size) : Guess(size, head, bar);
    }

    bool Holds(string words, float size, float column) => _run.Shrink > 0f && _size == size && _column == column && string.Equals(_words, words, StringComparison.Ordinal);

    ShyRun Keep(InputHooks? hooks, string words, TextEl head, TextEl bar, float column, float wide, bool cut, int lines = 0, float size = 0f)
    {
        if (wide < 1f || !TextProbe.TryMeasure(hooks, bar, words, float.PositiveInfinity, out _, out float narrow) || narrow < 1f) return Guess(head.Size, head, bar);
        (_words, _size, _column) = (words, head.Size, column);
        return _run = new ShyRun(narrow / wide, narrow, cut) { OtherFace = TwoFaces(head, bar), Lines = lines, Size = size };
    }

    // Before the words can be measured: by the two sizes.
    static ShyRun Guess(float size, TextEl head, TextEl bar) => new(bar.Size / size, 0f) { OtherFace = TwoFaces(head, bar) };

    static bool TwoFaces(TextEl head, TextEl bar) => head.Weight != bar.Weight || !string.Equals(head.FontFamily, bar.FontFamily, StringComparison.Ordinal);
}

/// <summary>The input of a piece that is not there all the way: it takes the pointer only while it can be seen (<paramref name="Seen"/>), and keyboard focus that lands
/// on it later opens the head again (<paramref name="Focused"/>, <see cref="CommonShyHeader.Reopen"/>).</summary>
internal readonly record struct ShyInput(Prop<bool> Seen, Action<bool> Focused)
{
    /// <summary><paramref name="piece"/> with this input.</summary>
    public BoxEl On(BoxEl piece) => piece with { HitTestVisible = Seen, OnFocusChanged = Focused };
}

/// <summary>The input of a piece of the bar's own: the pointer finds it (<paramref name="There"/>) and Tab stops at it (<paramref name="Away"/>: passes it by) from the
/// offset on where it stands in for the head's, or can be seen.</summary>
internal readonly record struct ShyTakes(Prop<bool> There, Prop<bool> Away)
{
    /// <summary>A piece that is there from the start.</summary>
    public static readonly ShyTakes Always = new(true, false);

    /// <summary>From where <paramref name="there"/> says.</summary>
    public static ShyTakes From(IReadSignal<bool> there) => new(Prop.Of(() => there.Value), Prop.Of(() => !there.Value));

    /// <summary><paramref name="piece"/> with this input.</summary>
    public BoxEl On(BoxEl piece) => piece with { HitTestVisible = There, TabSkip = Away };
}

/// <summary>The boxes and rows of a travelling head (the file header).</summary>
internal static class CommonShyHeader
{
    /// <summary>A piece's answer to keyboard focus: a Tab onto one that has faded (<paramref name="away"/>) glides the page to its top, where it can be seen. Focus the
    /// pointer gave, or a closing menu gave back, moves nothing.</summary>
    public static Action<bool> Reopen(Func<bool> away, Func<SceneStore?> scene, Func<InputHooks?> hooks, Action toTop) => on =>
    {
        if (on && away() && scene() is { } live && hooks()?.GetFocus?.Invoke() is { IsNull: false } focused && live.IsLive(focused)
            && (live.Flags(focused) & NodeFlags.FocusVisual) != 0)
            toTop();
    };

    /// <summary>A piece the bar has no place for: it fades by <paramref name="by"/> (an offset), moved by <paramref name="rise"/> meanwhile (its neighbour's pace, so
    /// nothing overtakes it while it can be seen).</summary>
    public static ScrollEffect[] Leave(double by, float rise) => [ScrollEffect.Parallax(0.0, by, 0f, rise), ScrollEffect.Fade(0.0, by, 1f, 0f)];

    /// <summary>A sideways way: as the offset runs <paramref name="from"/>..<paramref name="to"/>, the box moves <paramref name="x0"/>..<paramref name="x1"/>.</summary>
    public static ScrollEffect Across(double from, double to, float x0, float x1)
        => ScrollEffect.Parallax(from, to, x0, x1) with { Channel = EffectChannel.TransX };

    /// <summary>Several effects of one box; the null ones are not there.</summary>
    public static ScrollEffect[] Rows(params ScrollEffect?[] rows)
    {
        int n = 0;
        for (int i = 0; i < rows.Length; i++) if (rows[i] is not null) n++;
        var live = new ScrollEffect[n];
        n = 0;
        for (int i = 0; i < rows.Length; i++) if (rows[i] is { } row) live[n++] = row;
        return live;
    }

    /// <summary>A box that travels: no size, plate or motion of its own, so the head lays out as if it were not there. No rows: it stands still.</summary>
    public static BoxEl Mover(string? key, Element child, ScrollEffect[]? rows) => rows is { Length: > 0 }
        ? Still(key, child).OnScroll(rows)
        : Still(key, child);

    /// <summary>The content of a <see cref="Mover"/>, shrinking (or, for the bar's own piece, growing back) about its corner. A box apart: a box that only moves is
    /// composited as it was drawn, one that scales is drawn again at each size.</summary>
    public static BoxEl Scaler(Element child, ScrollEffect? scale)
    {
        BoxEl box = Still(null, child) with { TransformOriginX = 0f, TransformOriginY = 0f };
        return scale is { } row ? box.OnScroll(row) : box;
    }

    /// <summary>A title as it travels: its <paramref name="lines"/>, and over a title that wraps the one line it becomes on its way (<paramref name="run"/>, the title's own):
    /// it comes in as the wrapped lines go, from the same corner, so the first line never moves. That line is longer than the column and takes no room in the head.</summary>
    public static Element TitleLines(string key, Element lines, TextEl run, ShyTravel? travel)
    {
        if (travel is not { OneLine: > 0f } joins) return new BoxEl { Direction = 1, MinWidth = 0f, Children = [Mover(key + ":lines", lines, null)] };
        TextEl line = run with { Key = null, MaxLines = 1, Wrap = TextWrap.NoWrap };
        if (joins.OneSize > 0f) line = line with { Size = joins.OneSize, LineHeight = line.LineHeight * joins.OneSize / line.Size, MinSize = float.NaN };
        Element one = Mover(key + ":one", line,
            [ScrollEffect.Fade(joins.Times.Way(Rules.LineInFrom), joins.Times.Way(Rules.LineInTo), 0f, 1f)]) with { Width = joins.OneLine, Shrink = 0f };
        return new BoxEl
        {
            Direction = 1, MinWidth = 0f,
            Children =
            [
                new BoxEl { Key = key + ":one-place", Direction = 1, Width = 0f, Height = 0f, Shrink = 0f, HitTestVisible = false, Children = [one] },
                Mover(key + ":lines", lines, [ScrollEffect.Fade(joins.Times.Way(Rules.WrapOutFrom), joins.Times.Way(Rules.WrapOutTo), 1f, 0f)]),
            ],
        };
    }

    static BoxEl Still(string? key, Element child) => new() { Key = key, Direction = 1, MinWidth = 0f, Children = [child] };

    /// <summary>A person in the bar: their picture in a circle, or their initials (on <paramref name="fill"/>, their own colour) without one.</summary>
    public static Element Portrait(string? url, string name, float edge, ColorF? fill = null) => url is { Length: > 0 }
        ? new BoxEl
        {
            Width = edge, Height = edge, Shrink = 0f, ZStack = true, ClipToBounds = true, Corners = Radii.Circle(edge), BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault,
            Children = [Controls.Artwork(url, edge, edge, edge * 0.5f, decodePx: (int)(edge * Rules.FaceDecode))],
        }
        : PersonPicture.Create("", edge, displayName: name, fill: fill) with { BorderColor = Tok.StrokeCardDefault, Shrink = 0f };

    /// <summary>The bar's cover as the way back up (the prototype's): under the pointer it darkens and shows an arrow, a click glides the page to its top.</summary>
    public static Element BackToTop(Element cover, float width, float height, float radius, Action toTop) => Controls.Named(new BoxEl
    {
        Key = "bar:top", ZStack = true, Width = width, Height = height, Shrink = 0f, Corners = CornerRadius4.All(radius), ClipToBounds = true,
        Role = AutomationRole.Button, Cursor = CursorId.Hand, OnClick = toTop,
        Children =
        [
            cover,
            new BoxEl
            {
                Width = width, Height = height, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
                Fill = R.OnMedia.ScrimHover, Opacity = 0f, HoverOpacity = 1f,
                Children = [Ui.Icon(Rules.TopArrow, Rules.TopGlyph, R.OnMedia.Ink)],
            },
        ],
    }, FluentGpu.Localization.Loc.Get(Strings.Detail.BackToTop));
}
