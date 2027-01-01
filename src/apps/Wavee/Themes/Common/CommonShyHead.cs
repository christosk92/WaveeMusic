// ── Themes/Common/CommonShyHead.cs — the pinned head of a page: its host, and the boxes its pieces go in (WinUI and Classic) ─────────────
//
// A page that wants a travelling head writes three things: the head as it always was, with each piece in the box that says what becomes of it (`ShyStage.Title`, `.Play`,
// `.Words`, ...), its bar, and what the head brings to that bar (`ShyHead`). The rest is here:
//
//   CommonShyHead.Pin   the box in the page's own column that pins to the page's top (a component's own root never does)
//   ShyHeadHost         the component in it: collapses with the scroll, the bar under the head (and over the photograph behind both, where the page has one)
//   ShyStage            measures the pieces, plans their ways (`ShyTravel`), hands the input over between the head's pieces and the bar's as the one stands in for the
//                       other, and has the boxes the page wraps the pieces of both with; `ShyStage.AtRest` for a head that never moves (a loading shimmer)
//
// The bar lies UNDER the head and draws nothing until the page has moved. Without a plan (motion is reduced, or the first layout has not run) the head slides away
// whole and the bar fades in over it.
//
// ENTRANCE: the host's root is a unit of the page's entrance only while the head is there. Once it stands in the bar its pose is the scroll's, so a fade of what the
// page shows (a far tab's) leaves it alone. A head the loading state already showed in its place (`ShyPlace.Stood`) takes no part in it either: the entrance, if it
// still runs when the data lands, would take the head away and bring it in a second time.
//
// The detail pages' heads (album, playlist) live in the core's list, which pins and collapses them itself: they drive a stage of their own, without this host.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Scene;
using FluentGpu.Scroll.Effects;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Shy = Wavee.Themes.Common.CommonShyHeader;
using Rules = Wavee.Themes.Common.CommonShyHeaderRules;

namespace Wavee.Themes.Common;

/// <summary>Where a head lives: the prefix of its boxes' keys, the page's scroller, the way back to its top (null: a glide), its size until its first layout, and
/// whether the loading state already showed it there (the file header: ENTRANCE).</summary>
internal readonly record struct ShyPlace(string Key, ScrollHandle Scroll, Action? ToTop = null, float Width = Rules.FirstWidth, float Height = Rules.FirstHeight,
    bool Stood = false);

/// <summary>The pinned head's box.</summary>
internal static class CommonShyHead
{
    /// <summary><paramref name="host"/> (a <see cref="ShyHeadHost"/>) pinned to the page's top: a child of the page's own column, or a list's slot. It keeps the head's
    /// whole height in the layout, so it lets the pointer through to what has scrolled under it. In a box of its own within the page it names the page
    /// (<paramref name="scope"/>, the <c>ScrollScope</c> it stays pinned for): without one it lets go at the end of the box it stands in.</summary>
    public static BoxEl Pin(string key, Element host, string? scope = null)
        => new BoxEl { Key = key, Direction = 1, MinWidth = 0f, EntranceGroup = true, HitTestPassThrough = true, Children = [host] }.Sticky(0f, scope);
}

/// <summary>A head's plan, its input and the boxes its pieces go in: each on its way into the bar, measured where the plan reads it, with the input it has while it can be
/// seen. The component that hosts the head has one, and drives it first in every render (<see cref="Drive"/>).</summary>
internal sealed class ShyStage
{
    // Before `AtRest`: statics are made in the order they are written, and a stage starts with this signal.
    static readonly Signal<bool> s_never = new(false);

    /// <summary>A head that never moves: the same boxes, standing still.</summary>
    public static readonly ShyStage AtRest = new(null);

    readonly ShyShrink _title = new(), _facts = new();
    readonly Signal<int> _edits = new(0);
    readonly Action _opens;
    readonly Action<bool> _reopenLeft, _reopenDocked, _reopenTurned;
    ShyInput? _leaving, _docking, _turning;
    ShyTakes? _docked, _turned, _barred;
    Prop<bool> _yields = true;
    InputHooks? _hooks;
    SceneStore? _scene;
    ScrollHandle? _scroll;
    Action? _pageTop;
    bool _whole = true, _still;
    float _height, _span;
    // The offsets past which what leaves has gone, the bar's own buttons have taken over, the words have docked, what only the bar has comes in, and what stood on a
    // photograph stands on the page.
    double _goneAt = double.MaxValue, _turnedAt = double.MaxValue, _dockedAt = double.MaxValue, _barAt = double.MaxValue, _paperAt = double.MaxValue;

    public ShyStage() : this(new ShyLedger(ShyPiece.Count)) { }

    ShyStage(ShyLedger? at)
    {
        At = at;
        ToTop = () => { if (_pageTop is { } own) own(); else _scroll?.ScrollTo(0.0, ScrollMove.Glide); };
        _opens = () => { if (_edits.Peek() > 0 && _scroll?.OffsetNow > 0.0) ToTop(); };
        _reopenLeft = Shy.Reopen(() => _scroll?.Offset.Peek() >= _goneAt, () => _scene, () => _hooks, ToTop);
        _reopenDocked = Shy.Reopen(() => _scroll?.Offset.Peek() >= _dockedAt, () => _scene, () => _hooks, ToTop);
        _reopenTurned = Shy.Reopen(() => _scroll?.Offset.Peek() >= _turnedAt, () => _scene, () => _hooks, ToTop);
    }

    /// <summary>Where the pieces are measured; null at rest.</summary>
    public ShyLedger? At { get; }

    /// <summary>The plan of this render; null: the pieces stand where they are laid out.</summary>
    public ShyTravel? Travel { get; private set; }

    /// <summary>The bar at the page's width.</summary>
    public ShyBar Bar { get; private set; }

    /// <summary>The page back to its top.</summary>
    public Action ToTop { get; }

    /// <summary>The page has left its top: the bar may be seen.</summary>
    public IReadSignal<bool> Moved { get; private set; } = s_never;

    /// <summary>What leaves has gone.</summary>
    public IReadSignal<bool> Gone { get; private set; } = s_never;

    /// <summary>What only the bar has can be seen.</summary>
    public IReadSignal<bool> Barred { get; private set; } = s_never;

    /// <summary>A photograph has gone from under the words and the buttons on it: they take the page's own colours.</summary>
    public bool Paper { get; private set; }

    /// <summary>The page has left its top, so the pieces are on their ways, outside the boxes they are laid out in: a box that eases to another size may not clip to it
    /// meanwhile, or it cuts them away. As of this render: a head that goes over to another form is drawn anew, and leaving the top alone draws nothing.</summary>
    public bool UnderWay { get; private set; }

    /// <summary>The head stands in the bar, or opens for an edit begun on the way there: its rows do not glide to another arrangement (that would carry the pieces off their
    /// ways), nor clip what has left them.</summary>
    public bool Pinned { get; private set; }

    /// <summary>First in every render of the component that hosts the head: its plan at this size, and which pieces take input at which offset.</summary>
    /// <param name="scroll">The scroller that takes the head along; <paramref name="pageTop"/> is the page's own way back to its top (null: a glide).</param>
    /// <param name="span">How far the head collapses into <paramref name="bar"/>.</param>
    /// <param name="brings">What the head brings to the bar; null: nothing travels now (its page is not read yet, or stands in a form without a bar), and the head
    /// slides away whole.</param>
    public void Drive(Component host, ScrollHandle? scroll, Action? pageTop, in ShyBar bar, float span, Func<ShyStage, ShyHead>? brings)
    {
        RenderContext hooks = host.Context;
        (_hooks, _scene, _scroll, _pageTop, Bar, _span) = (hooks.UseContext(InputHooks.Current), hooks.Scene, scroll, pageTop, bar, span);
        if (brings is not null) At!.Track();
        var moved = hooks.UseComputed(() => _scroll?.Offset.Value > 0.0);
        // While its own words are edited (Edits) the head stands as it is laid out, and only goes up with the page. It gives its travel up, and takes it again, at the
        // page's top, where both are the same picture: editing begun on the way opens the head first.
        bool edits = _edits.Value > 0;
        if (edits != _still && !moved.Value) _still = edits;
        ShyTravel? travel = Design.Reduced || brings is null || _still ? null : ShyTravel.Plan(At!, _scene, span, in bar, brings(this), ref _whole);
        hooks.UseEffect(_opens, DepKey.From(edits && travel is not null));
        _goneAt = travel is { } leaves ? leaves.Times.Of(Rules.ListGone) : Math.Max(1.0, span);
        _turnedAt = travel is { Rides: true } rides ? rides.TurnMid : _goneAt;
        _dockedAt = travel?.Docked ?? _goneAt;
        _barAt = travel?.Times.BarFrom ?? _goneAt;
        _paperAt = travel?.InkTurn ?? double.MaxValue;
        var gone = hooks.UseComputed(() => _scroll?.Offset.Value >= _goneAt);
        var turned = hooks.UseComputed(() => _scroll?.Offset.Value >= _turnedAt);
        var docked = hooks.UseComputed(() => _scroll?.Offset.Value >= _dockedAt);
        var barred = hooks.UseComputed(() => _scroll?.Offset.Value >= _barAt);
        var paper = hooks.UseComputed(() => _scroll?.Offset.Value >= _paperAt);
        // What has faded takes no clicks, and a Tab onto it opens the head again. The bar's own pieces take over where the head's let go, for the pointer and for Tab: its
        // cover and its title once docked, its buttons once the head's have turned into them (or gone), and what only the bar has when it can be seen.
        _leaving = new ShyInput(Prop.Of(() => !gone.Value), _reopenLeft);
        _turning = new ShyInput(Prop.Of(() => !turned.Value), _reopenTurned);
        _docking = new ShyInput(Prop.Of(() => !docked.Value), _reopenDocked);
        (_docked, _turned, _barred, _yields) = (ShyTakes.From(docked), ShyTakes.From(turned), ShyTakes.From(barred), Prop.Of(() => !barred.Value));
        (Travel, Moved, Gone, Barred, Paper, UnderWay, Pinned) = (travel, moved, gone, barred, paper.Value, travel is not null && moved.Peek(), travel is not null && (gone.Value || edits));
    }

    /// <summary>The head is <paramref name="height"/> tall now. A list keeps its rows in place when what stands over them grows, and takes that from the page's offset: the
    /// head would run on along its way. The room a field opened on the way takes comes from the rows instead.</summary>
    public void Grows(float height)
    {
        float grown = height - _height;
        _height = height;
        if (grown > 0f && Travel is not null && _edits.Peek() > 0 && _scroll?.OffsetNow > 0.0) _scroll.ShiftFrame(-grown);
    }

    // ── what the head brings ──

    /// <summary>The head's title as the bar's. <paramref name="fitted"/>: it stands on one line that shrinks to its column.</summary>
    public ShyRun WeighTitle(string words, TextEl head, TextEl bar, bool fitted = false) => Weigh(_title, ShyPiece.Title, words, head, bar, fitted);

    /// <summary>The head's facts as the bar's byline.</summary>
    public ShyRun WeighFacts(string words, TextEl head, TextEl bar, bool fitted = false) => Weigh(_facts, ShyPiece.Facts, words, head, bar, fitted);

    ShyRun Weigh(ShyShrink run, int piece, string words, TextEl head, TextEl bar, bool fitted)
        => fitted && At is { } at ? run.OfDrawn(_hooks, _scene, at, piece, words, head, bar) : run.Of(_hooks, words, head, bar);

    /// <summary>A piece's rest box in the head; null before its first layout.</summary>
    public RectF? RestOf(int piece) => At is { } at && at.Find(_scene, piece, out RectF rest) ? rest : null;

    /// <summary>Where a portrait only the bar shows sets off (<see cref="ShyHead.CoverFrom"/>): on the line over the title, <paramref name="line"/> tall and
    /// <paramref name="gap"/> above it, whether the page shows one or not. Null before the title's first layout.</summary>
    public RectF? FaceFrom(float gap, float line)
        => RestOf(ShyPiece.Title) is { } name ? new RectF(name.X, name.Y - gap - (line + Rules.FaceFrom) * 0.5f, Rules.FaceFrom, Rules.FaceFrom) : null;

    // ── the pieces ──

    /// <summary>The cover: it shrinks into the bar's, or goes up with the page where the bar has none. It fades as one picture: the tile it loads on lies under it, and
    /// would show through.</summary>
    public BoxEl Cover(string key, Element cover)
        => On(_docking, Part(key, Shy.Scaler(cover, Bar.Cover > 0f ? Travel?.Cover.Shrink : null),
            Travel is not { } t ? null : Bar.Cover > 0f ? t.Cover.Move(t.Out()) : t.Photo, ShyPiece.Cover)) with { Shrink = 0f, OpacityGroup = true };

    /// <summary>The title, on one line or more: it shrinks into the bar's first line. <paramref name="run"/> is the title's own; <paramref name="drawn"/> what the head
    /// draws, where that is more than the run (a trimmed title's tooltip).</summary>
    public BoxEl Title(string key, TextEl run, Element? drawn = null)
        => On(_docking, Part(key, Shy.Scaler(Shy.TitleLines(key, drawn ?? run, run, _edits.Peek() > 0 ? null : Travel), Travel?.Title.Shrink),
            Travel is { } t ? t.Title.Move(t.Out(t.TitleCut)) : null, ShyPiece.Title));

    /// <summary>Words of the head that are edited in place (a playlist's title, its description): the head stands still while their field is open.</summary>
    public Element Edits(Element words) => At is null ? words : Ctx.Provide(Playlist.OpenEditors, _edits, words);

    /// <summary>The facts under the title: they become the byline, or leave with the words where the bar's says something else (<paramref name="passed"/>: as those right
    /// over the buttons).</summary>
    public BoxEl Facts(string key, Element line, bool passed = false) => On(Travel is { Facts: null } ? _leaving : _docking, Part(key, Shy.Scaler(line, Travel?.Facts?.Shrink),
        Travel is not { } t ? null : t.Facts is { } way ? way.Move(t.Out(t.FactsCut)) : passed ? t.Passed : t.Words, ShyPiece.Facts));

    /// <summary>The names in the facts line, after the portraits: the point of it that docks.</summary>
    public BoxEl Names(BoxEl names) => At is { } at ? names with { OnRealized = at.At(ShyPiece.Names), OnBoundsChanged = at.Moved } : names;

    /// <summary>The line over the title: it leaves ahead of it.</summary>
    public BoxEl Lead(string key, Element line) => On(_leaving, Part(key, line, Travel?.Lead));

    /// <summary>Words under the title that the bar does not carry: they leave at its pace; the ones right over the buttons (<paramref name="passed"/>) before those stand on
    /// them.</summary>
    public BoxEl Words(string key, Element words, bool passed = false) => On(_leaving, Part(key, words, passed ? Travel?.Passed : Travel?.Words));

    /// <summary>What stands beside Play and is not a button (what it plays, how far): it goes before Play passes.</summary>
    public BoxEl Beside(string key, Element piece) => On(_leaving, Part(key, piece, Travel?.Beside));

    /// <summary>Anything else that only leaves: up with the page.</summary>
    public BoxEl Leaves(string key, Element piece) => On(_leaving, Part(key, piece, Travel?.List));

    /// <summary>What lies behind the head (a photograph, a wash): up with the page, and gone before the words have docked.</summary>
    public BoxEl Photo(string key, Element photo) => Part(key, photo, Travel?.Photo);

    /// <summary>Play: it slides to the bar's end; where the bar has a Play of its own, it turns into that one on the way, or leaves it behind and goes.</summary>
    public BoxEl Play(string key, Element button)
        => Kept(Part(key, button, Travel?.Buttons, ShyPiece.Play) with { Shrink = 0f }, Travel is { Half: false });

    /// <summary>Follow, on a page whose bar has buttons of its own (<see cref="ShyHead.OwnButtons"/>): as Play.</summary>
    public BoxEl Follow(string key, Element button) => On(_turning, Part(key, button, Travel is { } t ? t.Goes(t.OwnFollow) : null, ShyPiece.Follow)) with { Shrink = 0f };

    /// <summary>One more button of such a page: the bar has no place for it.</summary>
    public BoxEl Other(string key, Element button) => On(_leaving, Part(key, button, Travel?.Extras)) with { Shrink = 0f };

    /// <summary>The buttons beside Play, in their own <paramref name="row"/>: with it to the bar's end, or gone early where the bar has no room for them.</summary>
    public BoxEl Others(BoxEl row)
    {
        if (At is not { } at) return row;
        BoxEl others = Kept(row with { OnRealized = at.At(ShyPiece.Actions), OnBoundsChanged = at.Moved }, Travel is { Whole: true });
        return Travel is { } way ? others.OnScroll(way.Extras) : others;
    }

    // A button that goes on into the bar keeps its input there, unless a selection's bar takes the place; one that turns into the bar's own, until it has.
    BoxEl Kept(BoxEl button, bool docks) => !docks ? On(Travel is { Rides: true } ? _turning : _leaving, button) : Travel is { Selecting: true } ? button with { HitTestVisible = _yields } : button;

    /// <summary>A box between the head (or its bar) and the pieces: when it moves them, their ways start from there.</summary>
    public BoxEl Holds(BoxEl box) => At is { } at ? box with { OnBoundsChanged = at.Moved } : box;

    // ── the bar's own ──

    // Of a bar that stands at the head's foot (ShyBar.Stands) every piece rides up with that for itself. They are there from the start, but for the cover, and take input so.
    ScrollEffect Foot => ScrollEffect.Parallax(0.0, _span, _span, 0f);
    ScrollEffect[] Standing(bool words)
        => words && Bar.TextX > Bar.Inset ? [Foot, Shy.Across(_span * Rules.RoomFrom, _span * Rules.RoomTo, Bar.Inset - Bar.TextX, 0f)] : [Foot];
    ShyTakes? Takes(ShyTakes? over) => Bar.Stands ? ShyTakes.Always : over;

    /// <summary>The bar's cover, at its corner <paramref name="radius"/>: it takes over from the head's; one the head does not show (<paramref name="hidden"/>) fades in on
    /// its way. A click glides the page back to its top.</summary>
    public BoxEl BarCover(Element cover, float radius, bool hidden = false) => On(_docked, Shy.Mover("bar:cover",
        Shy.Scaler(Shy.BackToTop(cover, Bar.CoverWidth, Bar.Cover, radius, ToTop), Bar.Stands ? null : Travel?.Cover.Grow),
        Bar.Stands ? [Foot, ScrollEffect.Fade(_span * Rules.ArrivesFrom, _span * Rules.ArrivesTo, 0f, 1f)]
            : Travel is { } t ? t.Cover.Twin(Bar.Inset, Bar.CoverTop, Bar.Cover * 0.5f, hidden ? t.Face : t.In) : null)) with { Shrink = 0f, OpacityGroup = true };

    /// <summary>The bar's title, over a <paramref name="byline"/> or alone: it takes over from the head's.</summary>
    public BoxEl BarTitle(Element run, bool byline) => On(Takes(_docked), Shy.Mover("bar:title", Shy.Scaler(run, Bar.Stands ? null : Travel?.Title.Grow),
        Bar.Stands ? Standing(words: true) : Travel is { } t ? t.Title.Twin(Bar.TextX, Bar.TitleTop(byline), Bar.TitleLine * 0.5f, t.In) : null));

    /// <summary>The bar's byline: it takes over from the head's facts, or comes in under the title where it says something else.</summary>
    public BoxEl BarByline(Element run) => Shy.Mover("bar:byline", Shy.Scaler(run, Bar.Stands ? null : Travel?.Facts?.Grow), Bar.Stands ? Standing(words: true) : Travel is not { } t ? null
        : t.Facts is { } way ? way.Twin(Bar.TextX, Bar.TitleTop(true) + Bar.TitleLine, Bar.BylineLine * 0.5f, t.In) : t.Byline);

    /// <summary>The bar's own Play, on its way from the head's (one the head does not show comes in with what only the bar has).</summary>
    public BoxEl BarPlay(Element button) => Own("bar:own-play", button, Travel?.OwnPlay, ShyPiece.BarPlay);

    /// <summary>The bar's own Follow, on its way from the head's.</summary>
    public BoxEl BarFollow(Element button) => Own("bar:own-follow", button, Travel?.OwnFollow, ShyPiece.BarFollow);

    BoxEl Own(string key, Element button, ShyOwn? own, int piece) => On(Takes(own is null ? _barred : _turned), Part(key, button,
        Bar.Stands ? Standing(words: false) : Travel is not { } t ? null : own is { } way ? t.Own(in way) : [t.Bar], piece)) with { Shrink = 0f };

    /// <summary>What only the bar has: it comes in over the last DIPs. Between the words and the buttons (<paramref name="between"/>) it takes room from the title
    /// (<see cref="ShyHead.HasExtra"/>).</summary>
    public BoxEl BarOnly(string key, Element piece, bool between = false)
        => On(Takes(_barred), Part(key, piece, Bar.Stands ? Standing(words: !between) : Travel is { } t ? [t.Bar] : null, between ? ShyPiece.Extra : -1)) with { Shrink = 0f };

    /// <summary>The bar's hairline: it rides the head's foot, and comes in with what only the bar has. A bar that stands there from the start is a row of the page, with an
    /// <paramref name="edge"/> over it: that one goes as the bar comes to the page's top.</summary>
    public Element BarLine(Element line, Element? edge = null)
    {
        BoxEl foot = Shy.Mover("bar:line", line, Bar.Stands ? [Foot] : Travel is { } t ? [Foot, t.Bar] : null);
        return new BoxEl
        {
            Width = Bar.Width, Height = Bar.Height, Direction = 1, Justify = edge is null ? FlexJustify.End : FlexJustify.SpaceBetween, HitTestVisible = false,
            Children = edge is null ? [foot] : [Shy.Mover("bar:edge", edge, [Foot, ScrollEffect.Fade(Math.Max(0.0, _span - Rules.BarBand), _span, 1f, 0f)]), foot],
        };
    }

    BoxEl Part(string key, Element child, ScrollEffect[]? rows, int piece = -1)
    {
        BoxEl box = Shy.Mover(key, child, rows);
        return At is not { } at ? box : piece < 0 ? box with { OnBoundsChanged = at.Moved } : box with { OnRealized = at.At(piece), OnBoundsChanged = at.Moved };
    }

    static BoxEl On(ShyInput? input, BoxEl piece) => input is { } live ? live.On(piece) : piece;

    static BoxEl On(ShyTakes? takes, BoxEl piece) => takes is { } live ? live.On(piece) : piece;
}

/// <summary>The component of a pinned head (the file header). A page's own is this one with its props: where it lives, its bar, its head, and what the head brings.</summary>
internal abstract class ShyHeadHost : Component
{
    readonly ShyStage _stage = new();
    readonly Func<ShyStage, ShyHead> _brings;
    bool? _stands;
    int _swaps;

    protected ShyHeadHost() => _brings = Brings;

    /// <summary>The ways are planned from where the pieces are laid out: a panel that docks beside the page moves them as it eases.</summary>
    protected override bool FollowsLayout => true;

    /// <summary>First in every render: where the head lives. The place for the page's hooks (its props).</summary>
    protected abstract ShyPlace Place();

    /// <summary>The bar on a page of this width.</summary>
    protected abstract ShyBar BarAt(float width);

    /// <summary>What the head brings to the bar.</summary>
    protected abstract ShyHead Brings(ShyStage stage);

    /// <summary>What lies behind the head and the bar, from the head's top (a photograph the words of both stand on), in the stage's <see cref="ShyStage.Photo"/>; null: a
    /// head that has none, or keeps it to itself.</summary>
    protected virtual Element? Behind(ShyStage stage) => null;

    /// <summary>The fill of a layer the head stands on, which what follows the head goes on with; null: it stands on the page. The layer goes up with the page and on under the
    /// bar, which paints nothing: it stands on whatever the page has there.</summary>
    protected virtual ColorF? Layer => null;

    /// <summary>The open head, its pieces in the stage's boxes, over the room of a bar that stands at its foot (<see cref="ShyBar.Stands"/>).</summary>
    protected abstract Element Open(ShyStage stage);

    /// <summary>A <paramref name="bar"/> that stands at the head's foot on one tier and not on the next: how it comes (<paramref name="enters"/>) and goes at a crossing.</summary>
    protected virtual BoxEl Swapped(BoxEl bar, bool enters) => bar;

    /// <summary>The bar.</summary>
    protected abstract Element Bar(ShyStage stage);

    public sealed override Element Render()
    {
        ShyPlace place = Place();
        // The head as it is laid out now (a crossing eases its height): what follows it meets the bar after all of it but the bar has passed.
        Size2 size = _stage.At!.Size(Context.Scene);
        float width = size.Width > 0f ? size.Width : place.Width;
        ShyBar bar = BarAt(width);
        float span = MathF.Max(1f, (size.Height > 0f ? size.Height : place.Height) - bar.Height);
        _stage.Drive(this, place.Scroll, place.ToTop, in bar, span, _brings);
        bool travels = _stage.Travel is not null;
        IReadSignal<bool> moved = _stage.Moved, gone = _stage.Gone;

        // A bar that stands at the head's foot is another picture than one that is not there yet: a crossing swaps them. Once the bar is there it is one bar.
        if (_stands is { } stood && stood != bar.Stands && !_stage.Barred.Peek()) _swaps++;
        _stands = bar.Stands;
        BoxEl under = new()
        {
            Key = place.Key + ":bar" + (_swaps == 0 ? "" : _swaps.ToString(System.Globalization.CultureInfo.InvariantCulture)), ZStack = true, Width = width, Height = bar.Height,
            HitTestPassThrough = true, Children = [Bar(_stage)],
        };
        BoxEl? behind = Behind(_stage) is { } photo ? new BoxEl { Key = place.Key + ":behind", Direction = 1, MinWidth = 0f, HitTestVisible = false, Children = [photo] } : null;
        BoxEl open = new() { Key = place.Key + ":open", Direction = 1, MinWidth = 0f, OnBoundsChanged = _stage.At.Moved, Children = [Open(_stage)] };
        if (bar.Stands) under = Swapped(under, enters: _swaps > 0);
        else if (travels) under = under with { Opacity = Prop.Of(() => moved.Value ? 1f : 0f) };
        if (!travels)
        {
            // No plan: the head slides away whole and the bar fades in over it.
            float barFrom = MathF.Max(0f, span - Rules.BarBand);
            if (!bar.Stands) under = under.Reveal(barFrom, span - barFrom, 0f);
            open = Slides(open with { HitTestVisible = Prop.Of(() => !gone.Value) }, span);
            if (behind is not null) behind = Slides(behind, span);
        }
        var layers = new List<Element>(4);
        if (Layer is { } fill)
        {
            float foot = span + bar.Height;
            layers.Add(new BoxEl { Key = place.Key + ":layer", MinWidth = 0f, Fill = fill, HitTestVisible = false }.Parallax(0.0, foot, 0f, -foot));
        }
        if (behind is not null) layers.Add(behind);
        // The bar lies under the head: what has come down to it is the head's. One that stands at its foot is the next thing after it, for Tab as for the eye.
        layers.Add(bar.Stands ? open : under);
        layers.Add(bar.Stands ? under : open);
        return new BoxEl
        {
            Key = place.Key + ":root", ZStack = true, MinWidth = 0f, OnRealized = _stage.At.Head, OnBoundsChanged = _stage.At.Moved,
            EntranceGroup = !gone.Value && !place.Stood, Children = layers.ToArray(),
        }.Collapse(span, bar.Height, CollapseAnchor.Leading);
    }

    static BoxEl Slides(BoxEl head, float span) => head.Parallax(0.0, span, 0f, -span).Fade(MathF.Max(0f, span - Rules.SlideFade), span, 1f, 0f);
}
