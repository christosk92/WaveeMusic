// ── Themes/Zune/Structure/Views/Palette/ZunePlaylistJump.cs — the jump layer: the palette's playlists scope in Zune (concept 4, 2026-11-29) ──────
//
// Board C4-Jump (scratch/zuneplaylists). One home per verb: this is the command palette's playlists scope (Ctrl+P, and the playlists pivot's
// "all"), drawn as Zune's layer over the whole window (`PaletteProps.Layer`; the core's `IPlaylistJumpSession` lists, filters and opens):
//
//   VEIL      the page stays where it was under an opaque veil, the shell's ground (it fades in and out with the layer; the page never shows
//             between the names). The layer is the whole window: a press anywhere in it keeps it open. Esc, Ctrl+P again, the close word or
//             opening a playlist closes it, and the page comes back exactly as it was.
//   HEAD      "playlists · ctrl p" (the key from its binding), "playlists · 4 of 214" while filtered, at the page gutter; then the field in 40-DIP
//             display type, its caret the accent.
//   LIST      the names at 44 / 52 at the panorama's light weight, pinned first then by when they last played, the playing one in the accent, the
//             query's match in the accent; each row bleeds off its column under an edge fade (never shrunk). Virtualized: 200 playlists cost a screen.
//             The names rise into place one after another as the layer opens. ONE highlight, the selection plate: the pointer moving over a name
//             moves it there (no hover plate of its own), Up / Down move it, Enter opens what it is on; the empty space between moves nothing.
//             The keys win over a resting pointer: names sliding under it (a scroll, a re-filter, any relayout) never move the highlight; the
//             pointer takes it back with its first real move.
//   A-Z       the WP7 letter grid: lit letters have playlists; a letter lists its names A to Z. Beside the list from Standard up; at Compact and Small
//             the "a-z" word swaps the list for the grid (86 tiles, the touch size). Wide (Huge and up) lays the room out as columns: pinned,
//             recent, a-z.
//   KEYS      type to filter (the list starts over at its top); Up / Down move, Home / End go to the ends, the list gliding to keep the
//             selection clear of its fades and the legend; Enter opens, Shift+Enter plays, Ctrl+Enter queues; Tab reaches the grid; Esc closes. The legend
//             stands at the foot from Small up (Compact is the touch tier: a close word instead).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Input;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using P = Wavee.Themes.Zune.ZunePlaylistsRules;

namespace Wavee.Themes.Zune;

/// <summary>The jump layer's body: the popup mounts it fresh per open, so the query, the letter and the selection reset for free.</summary>
internal sealed class ZunePlaylistJump : Component
{
    IPlaylistJumpSession? _session;
    readonly Ref<NodeHandle> _fieldNode = new(default);
    bool _opened;
    Func<KeyEventArgs, bool>? _preview;
    // Where the pointer stood the last time the selection answered to the keys or to the pointer (window DIP). The engine re-delivers a row's
    // pointer move at the SAME point whenever content moves under a still pointer (a relayout anywhere, the playing time ticking under the veil,
    // a scroll, a re-filter), so a move only counts when the pointer has really left this point.
    Point2? _still;
    // The list's scroller (and, in the Wide room, the recent column's): the keys keep the selection in view through them.
    readonly ScrollHandle _list = new(), _recent = new();

    public override Element Render()
    {
        var props = UseProps<PaletteProps>();
        var query = UseSignal("");
        var letter = UseSignal('\0');
        var sel = UseSignal(0);
        var gridPage = UseSignal(false);
        var s = _session ??= props.NewJump!();
        var facts = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal)).Value.Tiers;
        var window = facts.Policy is null ? WidthTier.Standard : facts.Window;
        float gutter = ZuneTiers.GutterOf(in facts);
        // The layer covers the window: the popup's "fill the container" placement centres what it is given, so the body takes the viewport's size (bound).
        var viewport = UseContextSignal(Viewport.Size);
        var hooks = UseContext(InputHooks.Current);

        string q = query.Value;
        char l = letter.Value;
        int count = s.Filter(q, l);
        // The one highlight. The rows bind it (a move repaints two plates, never this render); the keys and the pointer write it.
        int Selected() => count == 0 ? 0 : Math.Clamp(sel.Peek(), 0, count - 1);
        Func<int, bool> isSelected = i => count > 0 && Math.Clamp(sel.Value, 0, count - 1) == i;
        // Keys versus pointer (VS Code's quick open, the Start menu): the pointer takes the highlight only by moving. A key press pins the pointer's
        // spot, so the rows sliding or re-rendering under a resting pointer leave the keys' selection alone; its first real move hands it back.
        Point2? PointerAt() => hooks.GetPointerPosition?.Invoke();
        Action<int> point = i =>
        {
            if (PointerAt() is not { } p || _still == p) return;
            _still = p;
            if (Selected() != i) sel.Value = i;
        };
        bool wide = window >= WidthTier.Huge;
        bool beside = window >= WidthTier.Standard;
        bool compact = window == WidthTier.Compact;
        bool filtered = q.Trim().Length > 0 || l != '\0';
        bool columns = wide && !filtered && s.PinnedCount > 0;
        bool showGrid = !beside && gridPage.Value;
        int pinned = columns ? Math.Min(s.PinnedCount, count) : 0;

        // The keys keep the selected name in view: past the list's edge fade (at the foot it is the legend's), never flush with the edge. A minimal move
        // (nothing when it already stands clear), gliding; a long one (wrapping, Home, End) glides the whole way, so no frame cuts.
        void Reveal(int i)
        {
            var (h, at) = i >= pinned && pinned > 0 ? (_recent, i - pinned) : (_list, i);
            double vp = h.Viewport;
            double margin = Math.Min(P.ListFade, Math.Max(0.0, (vp - P.RowH) / 2.0));
            h.BringIntoView(at * (double)P.RowH, P.RowH, move: ScrollMove.Glide, margin: margin);
        }
        void Select(int i)
        {
            sel.Value = i;
            Reveal(i);
        }
        // A new filter or letter starts the list over at its top (new content: no glide through the old names).
        void ToTop()
        {
            sel.Value = 0;
            _list.ScrollTo(0.0, ScrollMove.Immediate);
            _recent.ScrollTo(0.0, ScrollMove.Immediate);
        }

        // The names rise in on the first frames only: a row realized later by a scroll arrives in place.
        UseEffect(() => { _opened = true; _still = PointerAt(); }, DepKey.Empty);
        bool rise = !_opened && !Design.Reduced;

        void Close() => props.Close();

        void Run(int i, KeyModifiers mods)
        {
            if (count == 0) return;
            if ((mods & KeyModifiers.Shift) != 0) s.Play(i);
            else if ((mods & KeyModifiers.Ctrl) != 0) s.Queue(i);
            else s.Open(i);
        }

        // The field's keys run first (it would take Enter as its own commit): Enter and its two chords, Up / Down, Escape.
        _preview = e =>
        {
            _still = PointerAt();   // typing and the arrows are the keys' turn: the resting pointer waits for its own move
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    Run(Selected(), e.Mods);
                    return true;
                case Keys.Down:
                    if (count > 0) Select((Selected() + 1) % count);
                    return true;
                case Keys.Up:
                    if (count > 0) Select((Selected() - 1 + count) % count);
                    return true;
                // Home / End go to the first / last name; with a query typed, plain Home / End stay the caret's and Ctrl takes the list.
                case Keys.Home when count > 0 && (e.Ctrl || query.Peek().Length == 0):
                    Select(0);
                    return true;
                case Keys.End when count > 0 && (e.Ctrl || query.Peek().Length == 0):
                    Select(count - 1);
                    return true;
                case Keys.Escape:
                    Close();
                    return true;
            }
            return false;
        };
        var preview = _preview;

        void OnKey(KeyEventArgs e)
        {
            if (e.Handled) return;
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
        }

        void PickLetter(char c)
        {
            letter.Value = c;
            query.Value = "";
            ToTop();
            gridPage.Value = false;
        }

        // ── the head ─────────────────────────────────────────────────────────────────────────────────────────────────
        string keyWords = props.JumpKey?.Invoke() is { Length: > 0 } k ? k : "";
        string label = showGrid ? Loc.Get(Strings.Theme.Zune.Jump.LetterTitle)
            : filtered ? Strings.Theme.Zune.Jump.Count(count, s.Total)
            : keyWords.Length > 0 ? Strings.Theme.Zune.Jump.Title(keyWords) : Loc.Get(Strings.Theme.Zune.Band.Playlists);
        var headKids = new List<Element>(3)
        {
            new BoxEl
            {
                Key = P.LayerTitleKey, Grow = 1f, Shrink = 1f, MinWidth = 0f,
                Children = [R.Type.DenseMeta(label) with { Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f }],
            },
        };
        if (!beside)
            headKids.Add(Word(P.LayerGridKey, Loc.Get(Strings.Theme.Zune.Jump.Letters), gridPage.Value, () => gridPage.Value = !gridPage.Peek()));
        if (compact)
            headKids.Add(Word(P.LayerCloseKey, Loc.Get(Strings.Theme.Zune.Jump.Close), false, Close));
        Element head = new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = P.HeadWordGap, MinHeight = compact ? P.PinHit : 0f, Shrink = 0f, Children = headKids.ToArray() };

        // The field takes the focus as the layer opens (Ctrl+P lands the caret in it): the popup focuses the first stop, and the head's words at Compact come
        // before it, so the layer asks for its own.
        var fieldNode = _fieldNode;
        UseLayoutEffect(() =>
        {
            if (fieldNode.Value.IsNull) return;
            var stop = hooks.FirstFocusableIn?.Invoke(fieldNode.Value) ?? NodeHandle.Null;
            if (!stop.IsNull) hooks.FocusNode?.Invoke(stop, false);
        }, DepKey.Empty);
        Element field = new BoxEl
        {
            Key = P.LayerFieldKey, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, MinWidth = 0f, Height = P.FieldH,
            OnRealized = h => fieldNode.Value = h,
            Margin = new Edges4(0f, P.LabelGap, 0f, P.FieldGap),
            Children =
            [
                Embed.Comp(() => new EditableText
                {
                    Text = query, Placeholder = Prop.Of(static () => Loc.Get(Strings.Theme.Zune.Jump.Placeholder).ToLowerInvariant()),
                    Width = float.NaN, Height = P.FieldH, FontSize = P.FieldSize, Chromeless = true, CaretColor = Tok.AccentDefault,
                    PreviewKeyDown = e => preview(e),
                    OnTextChanged = _ => { letter.Value = '\0'; ToTop(); },
                }),
            ],
        };

        // ── the body ─────────────────────────────────────────────────────────────────────────────────────────────────
        Element body;
        if (count == 0)
        {
            body = new BoxEl
            {
                Direction = 1, Grow = 1f,
                Children = [R.Type.PageHero(Loc.Get(s.Total == 0 ? Strings.Theme.Zune.Jump.None : Strings.Theme.Zune.Jump.NoMatches)) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), Weight = P.NameWeight }],
            };
        }
        else if (showGrid)
        {
            body = Grid(s, window, PickLetter, fill: true);
        }
        else if (columns)
        {
            body = new BoxEl
            {
                Direction = 0, Grow = 1f, Shrink = 1f, MinHeight = 0f, Gap = P.ColumnGap, AlignItems = FlexAlign.Stretch,
                Children =
                [
                    Column(Loc.Get(Strings.Theme.Zune.Jump.Pinned), List(s, 0, pinned, isSelected, point, rise, Run, _list)),
                    Column(Loc.Get(Strings.Theme.Zune.Jump.Recent), List(s, pinned, count - pinned, isSelected, point, rise, Run, _recent)),
                    new BoxEl
                    {
                        Direction = 1, Shrink = 0f,
                        Children = [Head(Loc.Get(Strings.Theme.Zune.Jump.Letters)), Grid(s, window, PickLetter, fill: false)],
                    },
                ],
            };
        }
        else
        {
            var kids = new List<Element>(2)
            {
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, MaxWidth = P.ListMaxW,
                    Children = [List(s, 0, count, isSelected, point, rise, Run, _list)],
                },
            };
            if (beside)
                kids.Add(new BoxEl
                {
                    Direction = 1, Shrink = 0f, Margin = new Edges4(P.GridGap, 0f, 0f, 0f),
                    Children = [R.Type.DenseMeta(Loc.Get(Strings.Theme.Zune.Jump.Letters)) with { Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), Margin = new Edges4(0f, 0f, 0f, P.LabelGap) }, Grid(s, window, PickLetter, fill: false)],
                });
            body = new BoxEl { Direction = 0, Grow = 1f, Shrink = 1f, MinHeight = 0f, AlignItems = FlexAlign.Stretch, Children = kids.ToArray() };
        }

        // The body runs to the layer's foot: the list fades out under the keys' legend (the board's foot fade), so the names scroll under it.
        var bodyKids = new List<Element>(2) { body };
        if (!compact)
        {
            bodyKids.Add(new BoxEl
            {
                Key = P.LayerLegendKey, Direction = 0, Gap = P.LegendGap, Shrink = 0f, AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Start,
                Margin = new Edges4(0f, 0f, 0f, P.LegendFoot), HitTestVisible = false,
                Children =
                [
                    Legend(Strings.Theme.Zune.Jump.KeyOpen), Legend(Strings.Theme.Zune.Jump.KeyPlay),
                    Legend(Strings.Theme.Zune.Jump.KeyQueue), Legend(Strings.Theme.Zune.Jump.KeyClose),
                ],
            });
        }
        var column = new List<Element>(3)
        {
            head, field,
            new BoxEl { Direction = 1, ZStack = true, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, Children = bodyKids.ToArray() },
        };

        return new BoxEl
        {
            Key = P.LayerKey, Direction = 1, ZStack = true, Shrink = 0f,
            Width = Prop.Of(() => viewport.Value.Width), Height = Prop.Of(() => viewport.Value.Height), Focusable = false,
            OnKeyDown = OnKey,
            Children =
            [
                // The veil: the page under it stays put, hidden. Paint only: a press anywhere in the layer keeps it open.
                Veil.Of(Prop.Of(static () => R.Layer.ShellGround)),
                new BoxEl
                {
                    Direction = 1, Grow = 1f, MinWidth = 0f, MinHeight = 0f, HitTestPassThrough = true,
                    Padding = new Edges4(gutter, P.LayerTop, gutter, 0f),
                    Children = column.ToArray(),
                },
            ],
        };
    }

    /// <summary>A small word of the head ("a-z", "close"): a 40 target at Compact.</summary>
    static Element Word(string key, string text, bool lit, Action go) => new BoxEl
    {
        Key = key, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, MinHeight = P.PinHit, MinWidth = P.PinHit, Shrink = 0f,
        Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = go,
        Children = [R.Type.SubPivot(text) with { Color = lit ? R.Ink.AccentDecor : Tok.TextSecondary, HoverColor = Tok.TextPrimary, Case = R.Case.For(LabelKind.Command), MaxLines = 1 }],
    };

    static readonly BoxEl s_air = new() { Height = P.RowH, Shrink = 0f, HitTestVisible = false };

    static Element Legend(string key) => R.Type.DenseMeta(Loc.Get(key)) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Shrink = 0f };

    static Element Head(string text) => R.Type.Heading(text) with
    {
        Size = P.HeadSize, LineHeight = P.HeadLine, Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), MaxLines = 1,
        Margin = new Edges4(0f, 0f, 0f, P.HeadGap),
    };

    static Element Column(string head, Element list) => new BoxEl
    {
        Direction = 1, Shrink = 1f, Basis = 0f, Grow = 1f, MinWidth = 0f, MinHeight = 0f, MaxWidth = P.WideColumnW,
        Children = [Head(head), list],
    };

    /// <summary>Rows <paramref name="from"/> .. <paramref name="from"/> + <paramref name="n"/> of the session as a virtualized list.</summary>
    static Element List(IPlaylistJumpSession s, int from, int n, Func<int, bool> isSelected, Action<int> point, bool rise, Action<int, KeyModifiers> run,
        ScrollHandle handle)
    {
        string playing = Loc.Get(Strings.Theme.Zune.Jump.Playing);
        // One row of air after the last name, so the end of the list scrolls clear of the legend over the faded foot.
        return Virtual.List(n + 1, P.RowH, i => i < n ? Row(s, from + i, isSelected, point, rise && i < P.RiseRows ? i : -1, playing, run) : s_air,
            i => i < n ? P.LayerRowKeyPrefix + (from + i) : P.LayerListKey + ":air") with
        {
            Key = P.LayerListKey + ":" + from, AutoEdgeFade = true, AutoEdgeFadeBand = P.ListFade, SuppressScrollBar = false, Handle = handle,
        };
    }

    /// <summary>One name: the name (its match in the accent; the playing one wholly in the accent), the meta after it, the row bleeding off its column
    /// under an edge fade. The selected row stands on the selection plate, the one highlight: the pointer moving over the row moves it here, and
    /// the row draws no hover or press state of its own (a second plate under the pointer read as a grey thing coming and going).</summary>
    static Element Row(IPlaylistJumpSession s, int i, Func<int, bool> isSelected, Action<int> point, int riseAt, string playing, Action<int, KeyModifiers> run)
    {
        string name = s.NameAt(i);
        int at = s.MatchAt(i);
        int len = at >= 0 ? Math.Clamp(s.MatchLength, 0, name.Length - at) : 0;
        TextEl Part(string text, bool accent) => R.Type.PageHero(text) with
        {
            Size = P.NameSize, LineHeight = P.NameLine, Weight = P.NameWeight, Case = TextCase.AsWritten, MaxLines = 1, Shrink = 0f,
            Color = accent ? R.Ink.AccentDecor : Prop.Of(() => s.PlayingAt(i) ? R.Ink.AccentDecor : Tok.TextPrimary),
        };
        var parts = new List<Element>(4);
        if (at >= 0 && len > 0)
        {
            if (at > 0) parts.Add(Part(name[..at], false));
            parts.Add(Part(name.Substring(at, len), true));
            if (at + len < name.Length) parts.Add(Part(name[(at + len)..], false));
        }
        else parts.Add(Part(name, false));
        string meta = MetaOf(s, i);
        parts.Add(new TextEl("")
        {
            Text = Prop.Of(() => s.PlayingAt(i) ? playing : meta),
            Size = R.Type.DenseMeta("").Size, Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f, Margin = new Edges4(P.MetaGap, 0f, 0f, 0f),
        });
        var plate = Prop.Of(() => isSelected(i) ? R.Layer.ChromeHover : ColorF.Transparent);
        var row = new BoxEl
        {
            Key = P.LayerRowKeyPrefix + i, Direction = 0, AlignItems = FlexAlign.Center, Height = P.RowH, Shrink = 0f, MinWidth = 0f,
            Fill = plate, HoverFill = plate, PressedFill = plate,
            Role = AutomationRole.Button, Cursor = CursorId.Hand,
            OnClick = () => run(i, KeyModifiers.None),
            OnPointerMoveWithin = _ => point(i),
            Enter = riseAt >= 0 ? P.RiseOf(riseAt) : null,
            Transition = riseAt >= 0 ? P.RiseMotion : null,
            Children =
            [
                new ScrollEl
                {
                    Horizontal = true, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Height = P.RowH, AutoEdgeFade = true, SuppressScrollBar = true,
                    Content = new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Height = P.RowH, Shrink = 0f, Children = parts.ToArray() },
                },
            ],
        };
        return row;
    }

    /// <summary>"pinned · Spotify · 50 songs", "you · 41 songs": the words in Zune's case, the owner's name as written.</summary>
    static string MetaOf(IPlaylistJumpSession s, int i)
    {
        var sb = new System.Text.StringBuilder(48);
        if (s.PinnedAt(i)) sb.Append(ZuneText.Word(Loc.Get(Strings.Theme.Zune.Jump.Pinned)));
        string owner = s.OwnerAt(i) ?? ZuneText.Word(Loc.Get(Strings.Theme.Zune.Jump.You));
        if (sb.Length > 0) sb.Append(" · ");
        sb.Append(owner);
        if (s.CountAt(i) is { Length: > 0 } count) sb.Append(" · ").Append(ZuneText.Word(count));
        return sb.ToString();
    }

    /// <summary>The WP7 letter grid: '#' and a to z, lit where a playlist starts with the letter; a lit tile lists its names.</summary>
    static Element Grid(IPlaylistJumpSession s, WidthTier window, Action<char> pick, bool fill)
    {
        bool large = window == WidthTier.Compact || window >= WidthTier.Huge || fill;
        int cols = window == WidthTier.Compact ? P.GridColsCompact : window >= WidthTier.Huge ? P.GridColsWide : fill ? P.GridColsWide : P.GridColsStandard;
        float tile = large ? P.TileLarge : P.TileSmall, gap = large ? P.TileGapLarge : P.TileGapSmall;
        var rows = new List<Element>(8);
        var current = new List<Element>(cols);
        for (int i = 0; i < P.Letters.Length; i++)
        {
            char c = P.Letters[i];
            bool lit = s.HasLetter(c);
            current.Add(new BoxEl
            {
                Key = P.LayerLetterKeyPrefix + c, Width = tile, Height = tile, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.End,
                Padding = large ? P.LetterPadLarge : P.LetterPadSmall,
                Fill = lit ? Tok.AccentDefault : R.Layer.ChromeHover,
                HoverFill = lit ? Tok.AccentDefault : R.Layer.ChromeHover, PressedFill = lit ? Tok.AccentDefault : R.Layer.ChromeHover,
                Role = AutomationRole.Button, Focusable = lit, Cursor = lit ? CursorId.Hand : null,   // an unlit tile takes no press (a press there keeps the field's caret)
                OnClick = lit ? () => pick(c) : null,
                Children =
                [
                    R.Type.PageHero(c.ToString()) with
                    {
                        Size = large ? P.LetterLarge : P.LetterSmall, LineHeight = large ? P.LetterLineLarge : P.LetterLineSmall, Weight = P.NameWeight,
                        Case = TextCase.AsWritten, MaxLines = 1,
                        Color = lit ? ColorContrast.PickContrast(Tok.AccentDefault) : Tok.TextTertiary,
                    },
                ],
            });
            if (current.Count == cols || i == P.Letters.Length - 1)
            {
                rows.Add(new BoxEl { Direction = 0, Gap = gap, Shrink = 0f, Children = current.ToArray() });
                current = new List<Element>(cols);
            }
        }
        return new BoxEl { Direction = 1, Gap = gap, Shrink = 0f, Children = rows.ToArray() };
    }
}
