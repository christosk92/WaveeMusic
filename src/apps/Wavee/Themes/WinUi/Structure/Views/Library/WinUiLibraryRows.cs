// ── Themes/WinUi/Structure/Views/Library/WinUiLibraryRows.cs — the row of the library's podcast and book lists (owner, 2026-12-30: "album head") ──────
//
// A show's episodes, Your Episodes and a book's chapters are one row: the disc · the title over one line of words · the columns at its end · "...".
//
//   words  (`WinUiLibraryRowWords`)  what a row says of an episode: the same words in every list
//   parts  (`WinUiLibraryRow`)       the title, the narrow line, a column
//   input  (`WinUiLibraryRowInput`)  what a row does beside drawing itself: one per recycled slot, so a row that binds to another episode builds no handler
//   reach  (`WinUiLibraryRowReach`)  how far the list scrolls with the keyboard
//
// THE KEYBOARD: the list has one tab stop, the row it stands on; the arrow keys move it from row to row (the engine's roving stop is the slot's ROOT, so
// the keys are heard there and the ring is drawn on the plate). Enter opens the episode as a click does, the menu key its menu; Tab goes on to the
// row's own buttons.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using P = Wavee.Themes.WinUi.WinUiLibraryPaneRules;

namespace Wavee.Themes.WinUi;

/// <summary>What a row says of an episode.</summary>
internal static class WinUiLibraryRowWords
{
    public static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + P.Dot + b;

    /// <summary>"New" for an episode out since the show was last opened, in the accent.</summary>
    public static string Fresh(PodcastEpisodeVm vm) => vm.State == PodcastRowState.New ? Loc.Get(Strings.Podcast.Pages.Fresh) : "";

    /// <summary>"2 hr 22 min left" while it is in progress, in the accent.</summary>
    public static string Left(PodcastEpisodeVm vm) => vm.State == PodcastRowState.InProgress ? vm.Left : "";

    static string Length(PodcastEpisodeVm vm) => vm.State == PodcastRowState.Played ? Loc.Get(Strings.Podcast.Pages.Played) : vm.Length;

    /// <summary>What sets the episode apart: its number, that it is a bonus, a trailer or a video, why it cannot be played.</summary>
    public static string Marks(PodcastEpisodeVm vm) => Join(vm.Numeral.Length > 0 ? P.NumberSign + vm.Numeral : "", Kind(vm));

    static string Kind(PodcastEpisodeVm vm)
        => Join(Join(vm.Trailer ? Loc.Get(Strings.Podcast.Pages.Trailer) : vm.Bonus ? Loc.Get(Strings.Podcast.Pages.Bonus) : "",
            vm.Video ? Loc.Get(Strings.Podcast.Pages.Video) : ""), vm.Lock);

    // ── a wide row's columns ──

    /// <summary>The date, or "New".</summary>
    public static string When(PodcastEpisodeVm vm) => Fresh(vm) is { Length: > 0 } fresh ? fresh : vm.Date;

    /// <summary>The time left, the length, or "Played".</summary>
    public static string HowLong(PodcastEpisodeVm vm) => Left(vm) is { Length: > 0 } left ? left : Length(vm);

    // ── a narrow row's line: "New" · <these> · the time left ──

    /// <summary>In a show's own list: the marks, the date, the length or "Played".</summary>
    public static string Between(PodcastEpisodeVm vm) => After(vm, Join(Marks(vm), DateAndLength(vm)));

    /// <summary>Among the episodes of many shows: the show's name, and after it the date, the length and what kind of episode it is. No number: beside the
    /// name of a show there is no room for it, and it says little outside that show's own list.</summary>
    public static string NameOf(string show, PodcastEpisodeVm vm) => After(vm, show);

    public static string AfterName(PodcastEpisodeVm vm) => Facts(vm) is { Length: > 0 } facts ? P.Dot + facts : "";

    /// <summary>The same line with no name in it.</summary>
    public static string WithoutName(PodcastEpisodeVm vm) => After(vm, Facts(vm));

    /// <summary>What stands on the line beside the name, all of it: the name gets what this leaves.</summary>
    public static string BesideName(PodcastEpisodeVm vm) => Fresh(vm) + AfterName(vm) + AndLeft(vm);

    static string Facts(PodcastEpisodeVm vm) => Join(DateAndLength(vm), Kind(vm));

    static string DateAndLength(PodcastEpisodeVm vm) => Join(vm.Date, Left(vm).Length > 0 ? "" : Length(vm));

    /// <summary>The line starts on its joint after a "New".</summary>
    static string After(PodcastEpisodeVm vm, string line) => vm.State == PodcastRowState.New && line.Length > 0 ? P.Dot + line : line;

    public static string AndLeft(PodcastEpisodeVm vm) => Left(vm) is { Length: > 0 } left ? P.Dot + left : "";
}

/// <summary>The parts of a row. Their words are binds.</summary>
internal static class WinUiLibraryRow
{
    public static TextEl Line(TextEl text) => text with { MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };

    /// <summary>The title: semibold until the episode is played, the accent while it plays.</summary>
    public static TextEl Title(Func<string> text, bool played, bool playing) => Line(Body("")) with
    {
        Key = "lib-ep:title", Text = Prop.Of(text), Weight = played ? P.Quiet : P.Strong,
        Color = playing ? Tok.AccentTextPrimary : played ? Tok.TextSecondary : Tok.TextPrimary,
    };

    /// <summary>A wide row's date or length, in a column of its own.</summary>
    public static Element Column(string key, Func<string> text, float width, bool accent) => new BoxEl
    {
        Key = key, Direction = 1, Width = width, Shrink = 0f, MinWidth = 0f, AlignItems = FlexAlign.End,
        Children = [Line(Caption("")) with { Text = Prop.Of(text), Color = accent ? Tok.AccentTextPrimary : Tok.TextSecondary }],
    };

    /// <summary>A narrow row's line: "New" and the time left stand in the accent and keep their width, the words between them give way.</summary>
    public static Element[] Meta(Func<string> fresh, Func<string> between, Func<string> left)
        => [Words(fresh, Tok.AccentTextPrimary, 0f), Words(between, Tok.TextSecondary, 1f), Words(left, Tok.AccentTextPrimary, 0f)];

    /// <summary>The same with a show's name: the name gives way (its cover stands beside it), the date and the length never do.</summary>
    public static Element[] Meta(Func<string> fresh, Func<string> name, Func<string> facts, Func<string> left)
        => [Words(fresh, Tok.AccentTextPrimary, 0f), Words(name, Tok.TextSecondary, 1f), Words(facts, Tok.TextSecondary, 0f), Words(left, Tok.AccentTextPrimary, 0f)];

    /// <summary>A chapter's: its length or "Played", or in the accent the time left.</summary>
    public static Element[] Meta(Func<string> length, Func<string> left) => [Words(length, Tok.TextSecondary, 1f), Words(left, Tok.AccentTextPrimary, 0f)];

    static TextEl Words(Func<string> text, ColorF color, float shrink) => Line(Caption("")) with { Text = Prop.Of(text), Color = color, Shrink = shrink };

    /// <summary>The line under a title: the "E" before its words, the transcript mark after them; the words give way, the marks never.</summary>
    public static BoxEl Under(bool isExplicit, bool transcript, params Element[] words)
    {
        var kids = new List<Element>(words.Length + 2);
        if (isExplicit) kids.Add(WinUiRowCells.ExplicitMark() with { Margin = new Edges4(0f, 0f, P.MarkGap, 0f) });
        kids.AddRange(words);
        if (transcript)
            kids.Add(Controls.Named(new BoxEl
            {
                Shrink = 0f, Margin = new Edges4(P.MarkGap, 0f, 0f, 0f), Children = [Icon(Icons.Document, P.MarkGlyph, Tok.TextTertiary)],
            }, Loc.Get(Strings.Podcast.Pages.TranscriptMark)));
        return new BoxEl { Key = "lib-ep:under", Direction = 0, MinWidth = 0f, AlignItems = FlexAlign.Center, Children = kids.ToArray() };
    }
}

/// <summary>What a row does beside drawing itself. One per recycled slot; its delegates are stable and read the row's episode when they run.</summary>
internal sealed class WinUiLibraryRowInput
{
    readonly Func<string> _id;
    readonly Action<KeyEventArgs> _key;
    readonly Action<ContextRequestEventArgs> _asked;
    readonly Action<Point2> _move;
    readonly Action _exit;
    readonly DragSource? _drag;
    Action<ContextRequestEventArgs>? _openMenu;
    IOverlayService? _overlay;
    string? _shown;

    /// <param name="id">The episode or chapter the slot shows now ("" while it shows none): what the verbs are handed.</param>
    /// <param name="drag">What the row drags as, by its episode; null: it does not drag.</param>
    public WinUiLibraryRowInput(Func<string> id, Action<string> open, Action<string> play, Func<string, ContextMenuModel?> menu, Func<string, object?>? drag)
    {
        _id = id;
        Open = () => { if (_id() is { Length: > 0 } at) open(at); };
        Play = () => { if (_id() is { Length: > 0 } at) play(at); };
        Menu = () => _id() is { Length: > 0 } at ? menu(at) : null;
        _key = e =>
        {
            if (e.KeyCode != Keys.Enter || e.IsRepeat) return;
            Open();
            e.Handled = true;
        };
        _asked = e => _openMenu?.Invoke(e);
        _move = _ => Hover.SetIfChanged(true);
        _exit = () => Hover.SetIfChanged(false);
        _drag = drag is null ? null : Wavee.Drag.Source(() => drag(_id()));
    }

    /// <summary>The pointer is on the row (a played row's disc offers to play it again).</summary>
    public Signal<bool> Hover { get; } = new(false);
    public Action Open { get; }
    public Action Play { get; }
    /// <summary>The row's menu, built at open: its "..." and a right-click open the one.</summary>
    public Func<ContextMenuModel?> Menu { get; }

    /// <summary>The slot's root, built once with it, around the row that re-renders. <paramref name="reached"/>: the focus came to the row at this index, or
    /// to a button of it.</summary>
    public Element Root(in RowScope scope, Element row, Action<int> reached)
    {
        var (index, focused) = (scope.Index, scope.OnFocusChanged);
        return new BoxEl
        {
            Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Role = AutomationRole.Button, Focusable = false, FocusVisualMargin = Design.FocusInsetRow,
            OnFocusChanged = got => { focused(got); if (got) reached(index.Peek()); }, OnKeyDown = _key, OnContextRequested = _asked, Children = [row],
        };
    }

    /// <summary>The row's plate between the column's lines, reaching Hang past both. <paramref name="inert"/>: a press on it would do nothing, and it does not
    /// look as if it did (its menu stands).</summary>
    public Element Plate(string key, float lead, float trail, IOverlayService? overlay, Element[] cells, bool inert = false)
    {
        if (!ReferenceEquals(overlay, _overlay))
        {
            _overlay = overlay;
            _openMenu = overlay is null || Controls.IsNullOverlay(overlay) ? null : ContextSheets.Attach(new BoxEl(), overlay, Menu).OnContextRequested;
        }
        // A slot that binds to another episode shows that one's state at once; the same episode played or paused fades.
        string id = _id();
        bool rebound = _shown is not null && _shown != id;
        _shown = id;
        BoxEl plate = new()
        {
            Key = key, Direction = 0, Gap = P.RowGap, AlignItems = FlexAlign.Center, Height = P.RowH, MinWidth = 0f, Shrink = 0f,
            Padding = new Edges4(P.Hang, 0f, P.Hang, 0f), Corners = Radii.ControlAll, FocusRingHost = true,
            Fill = Tok.FillSubtleTransparent, HoverFill = inert ? Tok.FillSubtleTransparent : Tok.FillSubtleSecondary,
            PressedFill = inert ? Tok.FillSubtleTransparent : Tok.FillSubtleTertiary, BrushTransitionMs = rebound ? 0f : Design.Motion.Faster,
            Cursor = inert ? CursorId.Arrow : CursorId.Hand, TabStop = false, OnClick = inert ? null : Open,
            OnHoverMove = _move, OnPointerExit = _exit, Draggable = _drag, Children = cells,
        };
        return WinUiLibraryPaneKit.Guttered(key, lead, trail, plate, P.RowAir, hang: true) with { Grow = 1f, Basis = 0f };
    }
}

/// <summary>The keyboard in a list of rows under heads. The list itself stops at the edge of the row it moves to: that row would stand in the faded edge, with
/// the head above it or the air below it out of sight.</summary>
internal sealed class WinUiLibraryRowReach(ScrollHandle scroll)
{
    /// <summary>Written by the render of the page the list is in.</summary>
    public SceneStore? Scene;
    public InputHooks? Input;

    /// <summary>The focus is where it is by a key, not by a press (the engine's focus visual is on the node that has it).</summary>
    public bool ByKey => Scene is { } scene && Input?.GetFocus?.Invoke() is { IsNull: false } node && scene.IsLive(node) && (scene.Flags(node) & NodeFlags.FocusVisual) != 0;

    /// <summary>A key reached a row: the least scroll that shows the list from <paramref name="top"/> to <paramref name="bottom"/>, or as much above the bottom
    /// as fits.</summary>
    public void Show(float top, float bottom)
    {
        if (!ByKey) return;
        double at = scroll.OffsetNow, to = Math.Clamp(Math.Max(Math.Min(at, top), bottom - scroll.Viewport), 0d, scroll.MaxOffset);
        if (to != at) scroll.ScrollTo(to, ScrollMove.Immediate);
    }

    /// <summary>A key that would go past the first or the last row shows the rest of that end.</summary>
    public void End(int way) => scroll.ScrollTo(way < 0 ? 0d : scroll.MaxOffset, ScrollMove.Immediate);
}
