// ── Themes/Common/CommonPlayerLyrics.cs — the lyrics of the full screen and the mini player ─────────────────────────────────
//
// `StyleKeys.PlayerLyrics`: one set of rows for both players in every theme, in the song's own colours (`ILyricsHost.Ink`); a theme sets the type
// (`CommonPlayerLyricsLook`). The document, the follow, the cascade, the blur's ramp and the word wipe are the core's (`Lyrics.ViewCore`); this
// draws a line and says where it stands.
//
// EVERY LINE READS. There is no ladder that fades a line out with its distance: what comes is the soft ink, what was the dim one, the sung line
// the full ink. So the next line can be read before it is sung, and nothing changes at the hand-off but the words.
//
// A ROW IS FROZEN AT MOUNT (its host, line and emphasis signal; a new document re-keys it). The render tracks the emphasis' SHAPE alone; the
// opacity goes to the slab from a mount-once effect, so a hand-off re-renders the two rows it concerns.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Reconciler;
using FluentGpu.Scene;
using FluentGpu.Signals;
using FluentGpu.Text;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;

using LR = Wavee.Themes.Common.CommonPlayerLyricsRules;

namespace Wavee.Themes.Common;

/// <summary>The players' lyrics style.</summary>
internal static class CommonPlayerLyrics
{
    /// <summary>The style in a theme's type.</summary>
    public static LyricsLinesStyle Style(CommonPlayerLyricsLook look) => new(
        (host, text) => Message(look, host, text), Shimmer, Skeleton, (host, doc) => Plain(look, host, doc), (host, doc) => Lines(look, host, doc))
    {
        Offline = (host, retry) => Offline(look, host, retry),
        Player = new LyricsPlayerRows(scale => LR.Metrics(look, scale), LR.Band, look.Flat ? null : LR.Sigma),
    };

    static TextEl Note(ILyricsHost host, string text, ColorF ink, ushort weight = 400)
    {
        float size = MathF.Max(LR.NoteLeast, MathF.Round(LR.BaseType * host.TypeScale * LR.NoteType));
        return new TextEl(text)
        {
            Size = size, LineHeight = MathF.Round(size * LR.NoteLeading), Weight = weight, Color = ink, Wrap = TextWrap.Wrap, MaxWidth = size * LR.NoteMeasure,
        };
    }

    /// <summary>One line in place of the lyrics ("Nothing playing"): where the first line would stand, not in the middle of the panel.</summary>
    static Element Message(CommonPlayerLyricsLook look, ILyricsHost host, string text) => new BoxEl
    {
        Grow = 1f, Shrink = 1f, MinHeight = 0f, Direction = 1, Padding = new Edges4(host.Metrics.SidePad, host.Metrics.RowPad, host.Metrics.SidePad, 0f),
        Children = [Note(host, text, host.Ink.Secondary)],
    };

    /// <summary>The lyrics are not on this PC and there is no connection: what is missing, why, and the way to try again.</summary>
    static Element Offline(CommonPlayerLyricsLook look, ILyricsHost host, Action retry) => new BoxEl
    {
        Grow = 1f, Shrink = 1f, MinHeight = 0f, Direction = 1, AlignItems = FlexAlign.Start, Gap = LR.NoteGap,
        Padding = new Edges4(host.Metrics.SidePad, host.Metrics.RowPad, host.Metrics.SidePad, 0f),
        Children =
        [
            Note(host, Loc.Get(Strings.Lyrics.Offline.Title), host.Ink.Primary, look.Weight),
            Note(host, Loc.Get(Strings.Lyrics.Offline.Body), host.Ink.Secondary),
            new BoxEl { Height = LR.NoteButtonGap },
            Button.Standard(Loc.Get(Strings.Common.Retry), retry),
        ],
    };

    /// <summary>The loading bars stand where the first lines will.</summary>
    static Element Shimmer(ILyricsHost host)
    {
        var m = host.Metrics;
        float bar = MathF.Round(m.FontSize * LR.BarHeight), gap = m.LineHeight + 2f * m.RowPad - bar;
        var rows = new Element[Lyrics.Surface.ShimmerRows];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = new BoxEl
            {
                Width = Lyrics.Surface.ShimmerBarW(host.Large, i) * host.TypeScale, Height = bar, Corners = CornerRadius4.All(LR.BarCorner),
                Fill = host.Ink.Skeleton, AlignSelf = FlexAlign.Start, Shrink = 0f,
            };
        return new BoxEl
        {
            Grow = 1f, MinHeight = 0f, Direction = 1, Gap = gap, ClipToBounds = true,
            Padding = new Edges4(m.SidePad, m.RowPad + (m.LineHeight - bar) / 2f, m.SidePad, 0f), Children = rows,
        };
    }

    static SkeletonStyle Skeleton(ILyricsHost host) => new(host.Ink.Skeleton, RowGap: host.Metrics.RowPad, BarRadius: LR.BarCorner);

    /// <summary>Lyrics without times, or beside a video, whose clock is not the song's (its first line says so): a page to read.</summary>
    static Element Plain(CommonPlayerLyricsLook look, ILyricsHost host, Lyrics.Doc doc)
    {
        var m = host.Metrics;
        float size = MathF.Round(m.FontSize * LR.PlainType), line = MathF.Round(size * look.Leading), pad = MathF.Round(size * look.Pad);
        var ink = host.Ink.Primary with { A = LR.PlainInk };
        int first = host.VideoNoteShown() ? 1 : 0;
        var rows = new Element[first + doc.Lines.Count];
        if (first > 0)
            rows[0] = new BoxEl
            {
                Direction = 1, Shrink = 0f, Padding = new Edges4(m.SidePad, pad, m.SidePad, 2f * pad),
                Children = [Note(host, Loc.Get(Strings.Player.LyricsSyncUnavailableDuringVideo), host.Ink.Secondary)],
            };
        for (int i = 0; i < doc.Lines.Count; i++)
            rows[first + i] = new BoxEl
            {
                Direction = 1, Shrink = 0f, AlignItems = FlexAlign.Stretch, Padding = new Edges4(m.SidePad, pad, m.SidePad, pad),
                Children = [Line(look, doc.Lines[i].Text, size, line, ink)],
            };
        // the page starts under the panel's upper fade and ends over its lower one
        float air = m.LineHeight + 2f * m.RowPad;
        return new ScrollEl
        {
            Grow = 1f, MinHeight = 0f, AutoEdgeFade = false, SuppressScrollBar = true, ScrollKey = "player-lyrics:plain:" + doc.TrackId,
            Content = new BoxEl { Direction = 1, Padding = new Edges4(0f, air, 0f, 2f * air), Children = rows },
        };
    }

    /// <summary>The page with "Resync" over its foot while the listener has scrolled away: the ring runs out until the lines follow by themselves. The page's own
    /// fade is under it.</summary>
    public static Element WithResync(Element page, ILyricsHost host) => new BoxEl
    {
        Grow = 1f, Shrink = 1f, MinHeight = 0f, ZStack = true,
        Children =
        [
            page,
            new BoxEl
            {
                Grow = 1f, MinHeight = 0f, HitTestPassThrough = true, Direction = 1, Justify = FlexJustify.End, AlignItems = FlexAlign.Center, Padding = new Edges4(0f, 0f, 0f, LR.PillFoot),
                Children = [Flow.Show(host.ResyncShown, Embed.Comp(new PillProps(host), static () => new Pill()) with { Enter = s_pillIn, Exit = s_pillIn })],
            },
        ],
    };

    static readonly EnterExit s_pillIn = new(Dy: LR.PillRise, Opacity: 0f, Active: true);

    sealed record PillProps(ILyricsHost Host);

    sealed class Pill : Component
    {
        public override Element Render()
        {
            var host = UseProps<PillProps>().Host;
            var k = StageLook.Of(UseContext(Stage.StageContext)!);
            var c = k.C;
            float type = k.Style.Text.Size.At(k.U);
            ColorF hot = ColorF.Lerp(c.Sheet, c.Ink, LR.PillHover);
            return new BoxEl
            {
                Key = "lyrics:resync", Direction = 0, Height = LR.LeastRow, Shrink = 0f, AlignItems = FlexAlign.Center, Gap = LR.PillGap * type, Padding = new Edges4(LR.PillPad * type, 0f, LR.PillPad * type, 0f),
                Corners = CornerRadius4.All(k.Style.ButtonCorner(LR.LeastRow)), Fill = c.Sheet, HoverFill = hot, PressedFill = hot, BorderWidth = 1f, BorderColor = c.Wash,
                BrushTransitionMs = CommonStageRules.AnswerMs, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = host.Resync,
                Children = [ProgressRing.Create(host.ResyncProgress, size: MathF.Round(LR.PillRing * type), foreground: c.Accent, track: c.Line), k.Style.Text.One(Loc.Get(Strings.Player.ResyncLyrics), k.U, c.Ink)],
            };
        }
    }

    internal static TextEl Line(CommonPlayerLyricsLook look, string text, float size, float line, ColorF ink) => R.Type.LyricsLine(text) with
    {
        Size = size, Weight = look.Weight, LineHeight = line, LineStacking = LineStacking.BlockLineHeight, CharSpacing = look.Tracking, FontFamily = R.Type.DisplayFace, MinSize = 0f,
        Color = ink, Wrap = TextWrap.Wrap, MaxLines = 0, Trim = TextTrim.None,
    };

    /// <summary>Timed lyrics: the core's measured list, one keyed row a line.</summary>
    static Element Lines(CommonPlayerLyricsLook look, ILyricsHost host, Lyrics.Doc doc)
    {
        var lines = doc.Lines;
        return Virtual.Custom(
            lines.Count,
            host.EnsureLayout(),
            i =>
            {
                int index = i;
                var line = lines[index];
                var emphasis = host.EmphasisOf(index);
                var glow = host.GlowOf(index);
                long next = index + 1 < lines.Count ? FirstSung(lines[index + 1]) : long.MaxValue;
                return Embed.Comp(() => new CommonPlayerLyricsRow(look, host, index, line, next, emphasis, glow)) with { Key = host.RowKey(index) };
            },
            keyOf: host.RowKey) with
        {
            Grow = 1f, MinHeight = 0f,
            // the whole document is realized: every row is measured before the follow trusts the geometry
            MeasureAll = lines.Count <= Lyrics.Surface.MeasureAllCap,
            AutoEdgeFade = false,   // the box around the view fades it (LyricsBox)
            SuppressScrollBar = true, Handle = host.Scroll, OnRealized = host.SetViewport,
        };
    }

    /// <summary>When a line's first word is sung (a word-synced line starts filling there, not at its own start).</summary>
    static long FirstSung(Lyrics.Line line) => line.IsWordByWord && line.Syllables.Count > 0 ? line.Syllables[0].StartMs : line.StartMs;
}

/// <summary>One line (see the file's header).</summary>
internal sealed class CommonPlayerLyricsRow : Component
{
    /// <summary>The soft light under the line being sung: a copy of it, drawn as light, not words to read (the lint's decorative intent).</summary>
    const string GlowKey = "deco:glow";

    readonly CommonPlayerLyricsLook _look;
    readonly ILyricsHost _host;
    readonly int _index;
    readonly Lyrics.Line _line;
    readonly long _next;
    readonly bool _words;
    readonly Signal<int> _emphasis;
    readonly Signal<bool> _over = new(false);
    readonly Prop<float> _glow;
    readonly Func<int> _shape;
    readonly Func<ColorF> _stillSung;
    readonly Action _retarget, _seek, _leave;
    readonly Action<Point2> _enter;
    readonly Action<NodeHandle> _onLine, _onGlow, _onContent;
    float _seed = float.NaN;   // the root's own opacity, fixed at the first render: the spring owns the channel after it

    /// <summary>Critically damped, one response both ways: the line that leaves and the one that comes trade their brightness.</summary>
    static readonly SpringParams s_fade = SpringParams.FromResponse(0.18f, 1.0f);
    static readonly SpringParams s_scale = new(100f, 2f * MathF.Sqrt(100f * 2f), 2f);

    public CommonPlayerLyricsRow(CommonPlayerLyricsLook look, ILyricsHost host, int index, Lyrics.Line line, long next, Signal<int> emphasis, FloatSignal? glow)
    {
        (_look, _host, _index, _line, _next, _emphasis) = (look, host, index, line, next, emphasis);
        _words = line.IsWordByWord && line.Syllables.Count > 0;
        float bloom = host.Ink.BloomScale;
        _glow = glow is null ? 0f : bloom >= 1f ? (Prop<float>)glow : Prop.Of(() => glow.Value * bloom);
        _shape = () => Lyrics.RowRender.ShapeOf(emphasis.Value);
        // THE LINE STILL SUNG: the emphasis hands off a little before the next line starts, so the line the singer is on would lose the accent
        // while the next one waits for its first word. It keeps it on true time.
        _stillSung = () => host.Now.Value < next ? host.Ink.Accent : host.Ink.Primary;
        _retarget = Retarget;
        _seek = () => host.SeekToLine(index);
        _enter = _ => _over.SetIfChanged(true);
        _leave = () => _over.SetIfChanged(false);
        _onLine = h => host.ReportLineNode(index, h);
        _onGlow = h => host.ReportGlowNode(index, h);
        _onContent = h => host.ReportDofNode(index, h);
    }

    /// <summary>The row's share of its own ink. A flat line is written in the full ink, so its share is the whole of its softness; else what comes
    /// is written in the soft ink already, and only what was shows less of its own: a sung word's is the full ink, a whole line's the soft.</summary>
    float Opacity(int emphasis, bool over)
    {
        if (over || Lyrics.Emphasis.DistOf(emphasis) == 0) return 1f;
        if (!IsPast(emphasis)) return _look.Flat ? PlayerColours.SoftA : 1f;
        return _look.Flat || _words ? PlayerColours.DimA : PlayerColours.DimA / PlayerColours.SoftA;
    }

    /// <summary>The line is sung. The emphasis word says so within its rings; further off, the clock does.</summary>
    bool IsPast(int emphasis) => (emphasis & Lyrics.Emphasis.PastBit) != 0
        || Lyrics.Emphasis.DistOf(emphasis) == Lyrics.Emphasis.MaxBucket && _host.Now.Peek() > _line.StartMs;

    void Retarget()
    {
        float to = Opacity(_emphasis.Value, _over.Value);
        var ctx = Context;
        if (ctx.Anim is not { } anim || ctx.HostNode.IsNull) return;   // the mount run: the seed stands
        anim.Spring(ctx.HostNode, AnimChannel.Opacity, to, s_fade);
    }

    public override Element Render()
    {
        var host = _host;
        int shape = UseComputed(_shape).Value;
        UseSignalEffect(_retarget);
        int e = _emphasis.Peek();
        bool active = Lyrics.Emphasis.DistOf(e) == 0, near = Lyrics.RowRender.IsNear(shape), podcast = host.IsPodcast, reduced = Design.Reduced;
        bool over = !active && _over.Value;
        var ink = host.Ink;
        var m = host.Metrics;
        float reserve = Lyrics.RowRender.HasReserve(shape) ? Lyrics.Interlude.ReserveDip(host.Large) : 0f;
        if (float.IsNaN(_seed)) _seed = Opacity(e, over);

        float scale = Lyrics.Surface.ScaleFor(active || _look.Flat, reduced);
        var key = DepKey.From((active ? 1 : 0) | (reduced ? 2 : 0));
        UseSpring(AnimChannel.ScaleX, scale, s_scale, key);
        UseSpring(AnimChannel.ScaleY, scale, s_scale, key);

        float split = _words ? Lyrics.Wipe.SplitOf(host, _index, _line, (long)host.Now.Peek(), lead: !podcast) : 0f;
        float soft = _words ? host.SoftnessOfLine(_index) : 0f;
        Element text;
        if (_look.Flat)
        {
            bool justLeft = !active && _next != long.MaxValue && Lyrics.Emphasis.DistOf(e) == 1 && (e & Lyrics.Emphasis.PastBit) != 0;
            var wipe = active && _words ? new GlyphWipe(Before: ink.Accent, After: ink.Primary, Split: split, Softness: soft, Lift: 0f) : (GlyphWipe?)null;
            text = Text(ink.Primary, wipe, _onLine) with
            {
                Color = justLeft ? Prop.Of(_stillSung) : active ? ink.Accent : ink.Primary, BrushTransitionMs = Design.Motion.Fast,
            };
        }
        else
        {
            // always two layers, the halo under the line: a line that leaves the voice is updated in place, never swapped for another tree
            Element glow, main;
            if (_words)
            {
                float lift = Lyrics.Wipe.LiftFor(host.Large, reduced);
                var sung = podcast && active ? ink.Accent : ink.Primary;
                main = Text(sung, new GlyphWipe(Before: sung, After: over ? ink.Primary : ink.Unsung, Split: split, Softness: soft, Lift: lift), _onLine);
                var bloom = ink.Bloom;
                glow = new BoxEl
                {
                    Key = GlowKey, Opacity = _glow, HitTestVisible = false,
                    Children = [near ? Text(bloom, new GlyphWipe(Before: bloom, After: bloom with { A = 0f }, Split: split, Softness: soft, Lift: lift), _onGlow)
                                     : new TextEl("") { OnRealized = _onGlow }],
                };
            }
            else
            {
                main = Text(active || over ? ink.Primary : ink.Secondary, null, _onLine) with { BrushTransitionMs = Design.Motion.Fast };
                glow = new BoxEl
                {
                    Key = GlowKey, Blur = active ? Lyrics.Surface.LineSyncedHaloSigma(host.Large) * host.HaloScale.Value : 0f, Opacity = _glow, HitTestVisible = false,
                    Children = near ? [Text(ink.Bloom with { A = Lyrics.Surface.LineSyncedHaloTextAlpha }, null, null)] : [],
                };
            }
            text = new BoxEl { ZStack = true, Children = [glow, main] };
        }

        string? second = host.SecondaryLine.Value switch
        {
            Lyrics.Prefs.Translation => _line.Translation,
            Lyrics.Prefs.Romanization => _line.Romanization,
            _ => null,
        };

        return new BoxEl
        {
            Direction = 1, Shrink = 0f, Justify = FlexJustify.Center, AlignItems = FlexAlign.Stretch,
            // the rest values: at settle the slab and the element agree
            ScaleX = scale, ScaleY = scale, TransformOriginX = 0f, TransformOriginY = 0.5f, Opacity = _seed,
            Padding = new Edges4(0f, reserve, 0f, 0f),   // padding, not margin: the list measures the box
            Cursor = CursorId.Hand, OnClick = _seek, OnHoverMove = _enter, OnPointerExit = _leave,
            Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false,
            Children =
            [
                // the cascade and the blur write THIS box, so the second line travels and blurs with its lyric; the air around the line is inside it, or a
                // blurred line would be cut at its own edges
                new BoxEl
                {
                    Direction = 1, Padding = new Edges4(m.SidePad, m.RowPad, m.SidePad, m.RowPad), Blur = host.Follow.Peek() == Lyrics.FollowMode.Following ? host.DofShownFor(_index) : 0f, OnRealized = _onContent,
                    Children = second is { Length: > 0 } ? [text, Second(second)] : [text],
                },
            ],
        };

        TextEl Text(ColorF color, GlyphWipe? wipe, Action<NodeHandle>? realized)
            => CommonPlayerLyrics.Line(_look, _line.Text, m.FontSize, m.LineHeight, color) with { Wipe = wipe, OnRealized = realized };

        TextEl Second(string s)
        {
            float size = MathF.Round(m.FontSize * LR.SecondType);
            return new TextEl(s)
            {
                Size = size, LineHeight = MathF.Round(size * LR.SecondLeading), Color = ink.Secondary, Wrap = TextWrap.Wrap,
                Margin = new Edges4(0f, MathF.Round(m.FontSize * LR.SecondGap), 0f, 0f),
            };
        }
    }
}
