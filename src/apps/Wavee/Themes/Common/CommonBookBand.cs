// ── Themes/Common/CommonBookBand.cs — the band "The whole book" on an audiobook's page: where its chapters stand, and its form for a very long book ────
//
// The band draws a book's chapters as segments, each to its length, with the theme's gap beside it. A book of hundreds has no room for that: with 350 chapters
// the gaps alone are 698 DIP wide (Classic, Zune) or 1047 (WinUI), as wide as the band, and every segment got the width 0. So the band has two forms, and its
// width decides:
//
//   segments    a segment a chapter, drawn by the theme (`WinUiAudiobookParts`, `ClassicPodcastAudiobook`, `ZunePodcastAudiobook`)
//   one line    no gaps: a chapter has its share of the time, so a place on the line is the time before it (`CommonBookLine`, below)
//
// The round marker is the theme's in both. It and the line's fill follow the listener as transforms: a tick of the clock lays nothing out.

using System.Collections.Immutable;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Rules = Wavee.Themes.Common.CommonBookBandRules;

namespace Wavee.Themes.Common;

/// <summary>Where a book's chapters stand in its band at one width. A chapter that has no length is left out, as the book's length and its percentage leave it
/// out: it has the width 0, and its start is where it would stand.</summary>
internal sealed class BookBand
{
    BookBand(float width, int drawn, bool oneLine, float[] starts, float[] widths)
        => (Width, Drawn, OneLine, Starts, Widths) = (width, drawn, oneLine, starts, widths);

    public float Width { get; }
    /// <summary>How many chapters have a length. None: there is nothing to draw.</summary>
    public int Drawn { get; }
    /// <summary>There are too many chapters to draw them apart at this width.</summary>
    public bool OneLine { get; }
    /// <summary>Each chapter's start and width, in DIP from the band's start.</summary>
    public float[] Starts { get; }
    public float[] Widths { get; }

    /// <summary>The band at <paramref name="width"/>. <paramref name="gap"/> and <paramref name="least"/> are the theme's: the gap between two segments and the
    /// smallest segment. <paramref name="lands"/> is the width the band is on its way to while a panel slides in or out beside the page (else the same): the form
    /// is chosen by it, so a slide changes it once.</summary>
    public static BookBand Of(ImmutableArray<AudiobookChapterVm> chapters, float lands, float width, float gap, float least)
    {
        int n = chapters.Length, drawn = 0;
        long total = 0;
        foreach (var c in chapters) if (c.LengthMs > 0) { drawn++; total += c.LengthMs; }
        float gaps = gap * (drawn - 1), avail = Math.Max(0f, width - gaps);
        bool oneLine = avail <= 0f || lands - gaps < drawn * least * Rules.LeastShare;
        if (oneLine) (avail, gap, least) = (width, 0f, 0f);
        float[] starts = new float[n], widths = new float[n];
        float sum = 0f, x = 0f;
        for (int i = 0; i < n; i++) if (chapters[i].LengthMs > 0) { widths[i] = Math.Max(least, avail * chapters[i].LengthMs / total); sum += widths[i]; }
        float scale = sum > avail && sum > 0f ? avail / sum : 1f;
        for (int i = 0; i < n; i++)
        {
            starts[i] = Math.Min(x, width);
            if (chapters[i].LengthMs <= 0) continue;
            widths[i] *= scale;
            x += widths[i] + gap;
        }
        return new BookBand(width, drawn, oneLine, starts, widths);
    }

    /// <summary>Where the listener is: in the chapter being read, as far as they got in it.</summary>
    public float PlaceOf(AudiobookPlace place)
    {
        int at = Math.Clamp(place.Current, 0, Starts.Length - 1);
        return Starts[at] + Widths[at] * place.CurrentFill;
    }

    /// <summary>The chapter at <paramref name="x"/>.</summary>
    public int At(float x)
    {
        int at = -1;
        for (int i = 0; i < Widths.Length && (at < 0 || Starts[i] <= x); i++) if (Widths[i] > 0f) at = i;
        return at;
    }
}

/// <summary>The band at the width it gets, in the form it has there. When the window, or a panel beside the page, makes it change its form, one fades into the other: the
/// marker does not stand in quite the same place in both (the gaps and the smallest width push the segments apart), and would leap there.</summary>
internal static class CommonBookBand
{
    /// <param name="key">Remembers the band's width for the page: it comes back at its width in one pass.</param>
    /// <param name="gap">The gap between two segments.</param>
    /// <param name="least">The smallest segment.</param>
    /// <param name="room">The band's height.</param>
    /// <param name="draw">The theme's band: its segments or its one line, with its marker.</param>
    public static Element Of(string key, ImmutableArray<AudiobookChapterVm> chapters, float gap, float least, float room, Func<BookBand, Element> draw)
        => Responsive.Of(key, (lands, width) => BookBand.Of(chapters, lands, width, gap, least),
            band => band.Drawn == 0 || band.Width <= 0f ? new BoxEl { Height = room } : Embed.Comp(new Args(band.OneLine, room, draw(band)), static () => new Host()),
            sameStructure: static (_, _) => true);   // the band's height never changes

    /// <summary>A class, not a record: two bands are never compared (their segments would be, one by one, at every push).</summary>
    sealed class Args(bool oneLine, float room, Element form)
    {
        public readonly bool OneLine = oneLine;
        public readonly float Room = room;
        public readonly Element Form = form;
    }

    sealed class Host : Component
    {
        bool? _was;

        public override Element Render()
        {
            var a = UseProps<Args>();
            EnterExit? enter = _was is { } was && was != a.OneLine ? Rules.FormSwap : null;   // the page's own entrance brings the first one
            _was = a.OneLine;
            return new BoxEl
            {
                ZStack = true, Height = a.Room,
                Children =
                [
                    new BoxEl
                    {
                        Key = a.OneLine ? Rules.LineKey : Rules.SegmentsKey, ZStack = true, Height = a.Room, Children = [a.Form],
                        Enter = enter, Exit = Rules.FormSwap, Transition = Rules.FormSwapMotion,
                    },
                ],
            };
        }
    }
}

/// <summary>The band as one line: what it shows, and how the theme draws it.</summary>
internal sealed record BookLine
{
    public required string Key { get; init; }
    public required BookBand Band { get; init; }
    public required ImmutableArray<AudiobookChapterVm> Chapters { get; init; }
    public required IReadSignal<AudiobookPlace> Place { get; init; }
    public required bool Finished { get; init; }
    /// <summary>What a click on a chapter does. Null: the band takes no clicks (the narrow layout, where the contents' rows are the targets).</summary>
    public required Action<int>? Play { get; init; }
    /// <summary>The band's height and, in the middle of it, the line's; the line's corners.</summary>
    public required float Room { get; init; }
    public required float Height { get; init; }
    public required float Radius { get; init; }
    public required Prop<ColorF> Track { get; init; }
    public required Prop<ColorF> Heard { get; init; }
}

/// <summary>The one line: its track, the stretches that are heard, and over them the stretch that ends where the listener is.</summary>
internal static class CommonBookLine
{
    public static Element Of(BookLine line) => Embed.Comp(line, static () => new Host());

    sealed class Host : Component
    {
        /// <summary>The chapter under the pointer; -1: none.</summary>
        readonly Signal<int> _hover = new(-1);
        int _pressed = -1;
        BookLine? _line;
        IOverlayService? _overlay;
        OverlayHandle? _name;
        NodeHandle _over;

        public override Element Render()
        {
            var a = _line = UseProps<BookLine>();
            _overlay = UseContext(Overlay.Service);
            UseSignalEffect(Name);
            UseActivation(onDeactivated: Leave);   // the page is left under a still pointer: no exit comes
            UseEffect(() => (Action?)Close, DepKey.Empty);

            var (band, chapters, place) = (a.Band, a.Chapters, a.Place);
            int n = chapters.Length;
            var parts = new List<Element>();
            // Where the stretch heard up to each chapter begins: at the chapter itself when the one before it is not heard.
            var since = new float[n];
            float from = 0f, to = 0f;
            bool heard = false;
            for (int i = 0; i < n; i++)
            {
                since[i] = heard ? from : band.Starts[i];
                if (band.Widths[i] <= 0f) continue;
                if (a.Finished || chapters[i].Done)
                {
                    if (!heard) (heard, from) = (true, band.Starts[i]);
                    to = band.Starts[i] + band.Widths[i];
                }
                else if (heard) { parts.Add(Stretch(a, from, to)); heard = false; }
            }
            if (heard) parts.Add(Stretch(a, from, to));
            // From there to the listener's place in one piece, so no seam shows where the chapter being read begins.
            parts.Add(new BoxEl
            {
                Width = band.Width, Height = a.Height, Fill = a.Heard, TransformOriginX = 0f, HitTestVisible = false,
                Visible = Prop.Of(() => place.Value.Current >= 0),
                Transform = Prop.Of(() =>
                {
                    var at = place.Value;
                    float start = since[Math.Clamp(at.Current, 0, n - 1)];
                    return new Affine2D(MathF.Max(0.001f, (band.PlaceOf(at) - start) / band.Width), 0f, 0f, 1f, start, 0f);
                }),
            });
            return new BoxEl
            {
                Key = a.Key, ZStack = true, Height = a.Room, MinWidth = 0f, Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Cursor = a.Play is null ? null : CursorId.Hand, Role = a.Play is null ? AutomationRole.None : AutomationRole.Button,
                OnHoverMove = at => _hover.SetIfChanged(band.At(at.X)), OnPointerExit = Leave,
                OnPointerDown = a.Play is null ? null : at => _pressed = band.At(at.X),
                OnClick = a.Play is { } play ? () => { if (_pressed >= 0) play(_pressed); } : null,
                Children =
                [
                    new BoxEl
                    {
                        Width = band.Width, Height = a.Height, ZStack = true, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Start, HitTestVisible = false,
                        Corners = CornerRadius4.All(a.Radius), ClipToBounds = true, Fill = a.Track, Children = parts.ToArray(),
                    },
                    // Nothing to see: what the name hangs on, over the chapter under the pointer.
                    new BoxEl
                    {
                        Width = 1f, Height = a.Room, JustifySelf = FlexAlign.Start, HitTestVisible = false, OnRealized = node => _over = node,
                        Transform = Prop.Of(() => _hover.Value is >= 0 and var at && at < n ? Affine2D.Translation(band.Starts[at] + band.Widths[at] / 2f, 0f) : Affine2D.Identity),
                    },
                ],
            };
        }

        static BoxEl Stretch(BookLine a, float from, float to)
            => new() { Width = to - from, Height = a.Height, OffsetX = from, JustifySelf = FlexAlign.Start, HitTestVisible = false, Fill = a.Heard };

        void Leave() => _hover.SetIfChanged(-1);

        /// <summary>The name of the chapter under the pointer, in a tooltip's bubble. A tooltip on the line would close at every other chapter, and a chapter is a
        /// few pixels wide: this one stays while the pointer is on the line, and moves and changes its words with it.</summary>
        void Name()
        {
            if (_hover.Value < 0) { Close(); return; }
            if (_name is not { IsOpen: true })
                _name = _overlay?.Open(() => _over, Bubble, FlyoutPlacement.Top, new PopupOptions(DismissBehavior: DismissBehavior.None, Chrome: PopupChrome.Static));
        }

        void Close() { _name?.Close(); _name = null; }

        Element Bubble()
        {
            var look = ToolTip.DefaultStyle;
            return new BoxEl
            {
                Fill = look.Fill, Acrylic = look.Acrylic, BorderColor = look.Border, BorderWidth = look.BorderWidth, Corners = CornerRadius4.All(look.Radius),
                Shadow = look.Shadow, MaxWidth = look.MaxWidth, Padding = look.Padding, HitTestVisible = false,
                Children =
                [
                    new TextEl("")
                    {
                        Text = Prop.Of(() => _hover.Value is >= 0 and var at && _line is { } a && at < a.Chapters.Length ? a.Chapters[at].Label : ""),
                        Size = look.TextSize, Color = look.TextColor, Wrap = TextWrap.Wrap, MaxWidth = look.MaxWidth - look.Padding.Left - look.Padding.Right,
                    },
                ],
            };
        }
    }
}
