// ── Shell/MiniPlayer.Frame.cs ───────────────────────────────────────────────────────────────────────────────────────────
// where everything of the mini player's window stands, the drawer's share of the window, and the one glide that resizes it
//
// Role: SHELL
//
// A SHARED WINDOW. A strip and a wide card are too low for a page of lyrics, so their drawer has room of its own: the window grows by it, under the card. Where
// the screen ends there the window moves up by what is missing, and back down as the drawer closes (`s_home`). It never grows upward over a card that stands
// still: a window whose origin moves shows its last frame in the new place until the next one is drawn, and the card would shake. The square and the tall column
// have a picture as large as a page: their drawer stands over it and the window keeps its size.
//
// WHO RESIZES THE WINDOW. The user, at its edges: the card keeps its height (`s_card`) and the drawer takes the rest; a window that gets too low for both
// closes its drawer. And one glide (`s_move`): to a shape picked in the options, and to a drawer that opens or closes. The rect that is saved is the
// card's, so the window comes back to its place with or without its drawer.
//
// THE PAGE IS LAID OUT ONCE. A drawer's page has its full height from the first step of the glide on (`MiniPlace.Page`): the window uncovers it.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Pal.Windows;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class MiniPlayer
{
    // ══ 1. THE RULES (pure) ══════════════════════════════════════════════════════════════════════════════════════════

    public static partial class Rules
    {
        /// <summary>The glide of a picked shape and of a drawer that opens or closes, and the most of it one step can be: a frame of a slow screen.</summary>
        public const float GlideMs = 300f, LongestStepMs = 17f;

        /// <summary>The room a drawer opens with under a low card, and the least it keeps in a window the user makes smaller.</summary>
        public const float DrawerH = 216f, DrawerLeast = 120f;
        /// <summary>The least a card takes of a window that has to be shared only now (its drawer stood over a picture, and the user dragged the window low).</summary>
        public const float CardLeast = 140f;

        /// <summary>A strip's picture: the air around it, its least side, the share of the width it may take, and the width under which there is none.</summary>
        const float StripInset = 8f, StripPictureLeast = 40f, StripPictureShare = 0.25f, StripPictureFrom = 300f;
        /// <summary>A wide card's: the air around it, the air to its column and what the column's six buttons need; its least side.</summary>
        const float WideInset = 14f, WideGap = 16f, WideColumn = 224f, WidePictureLeast = 96f;
        /// <summary>What the rows under a tall column's picture take, and how tall that picture gets for its width.</summary>
        const float TallRows = 192f, TallPicture = 1.25f;

        /// <summary>The drawer of this shape has room of its own.</summary>
        public static bool Splits(MiniShape s) => s is MiniShape.Strip or MiniShape.Wide;

        /// <summary>The play button.</summary>
        public static float PlaySize(MiniShape s) => s == MiniShape.Tall ? 48f : 44f;

        /// <summary>What a card of height <paramref name="card"/> keeps of a window <paramref name="h"/> high while its drawer is open; 0 = there is no room
        /// for both.</summary>
        public static float CardIn(float h, float card) => h - DrawerLeast < MinH ? 0f : MathF.Min(card, h - DrawerLeast);

        /// <summary>A window with a drawer of <paramref name="room"/> under its <paramref name="card"/>, moved up where the work area ends before it.</summary>
        public static RectF WithDrawer(RectF card, float room, RectF work)
        {
            var r = card with { H = card.H + room };
            return work.IsInfinite || work.H <= 0f ? r : r with { Y = MathF.Max(MathF.Min(r.Y, work.Y), MathF.Min(r.Y, work.Y + work.H - r.H)) };
        }

        /// <summary>Everything's place in a window of <paramref name="w"/> x <paramref name="h"/> whose card is <paramref name="card"/> high and whose
        /// drawer's page is laid out <paramref name="page"/> high.</summary>
        public static MiniPlace Arranged(MiniShape shape, float w, float h, float card, float page, MiniPlayerStyle? look)
        {
            bool split = Splits(shape);
            float room = split ? MathF.Max(0f, h - card) : 0f;
            if (!split) card = h;
            var picture = PictureIn(shape, w, card, look?.Flush ?? false);
            var over = new Stage.Box(0f, 0f, w, MathF.Max(0f, shape == MiniShape.Square ? h - (look?.Foot ?? 0f) : picture.H));
            return new MiniPlace
            {
                Shape = shape, Split = split, Card = new Stage.Box(0f, 0f, w, card), Picture = picture,
                Drawer = split ? new Stage.Box(0f, card, w, room) : over, Page = split ? MathF.Max(page, room) : over.H,
            };
        }

        /// <summary>The picture on a card, from the card's corner. In the square it lies under the foot too.</summary>
        static Stage.Box PictureIn(MiniShape shape, float w, float h, bool flush)
        {
            switch (shape)
            {
                case MiniShape.Strip:
                {
                    if (w < StripPictureFrom) return default;
                    float inset = flush ? 0f : StripInset, side = MathF.Floor(MathF.Min(h - 2f * inset, MathF.Max(StripPictureLeast, StripPictureShare * w)));
                    return flush ? new Stage.Box(0f, 0f, side, h) : new Stage.Box(inset, MathF.Floor((h - side) / 2f), side, side);
                }
                case MiniShape.Wide:
                {
                    float room = w - WideInset - WideColumn - WideGap;
                    if (flush) return new Stage.Box(0f, 0f, MathF.Floor(MathF.Max(WidePictureLeast, MathF.Min(h, room))), h);
                    float side = MathF.Floor(MathF.Max(WidePictureLeast, MathF.Min(h - 2f * WideInset, room - WideInset)));
                    return new Stage.Box(WideInset, MathF.Floor((h - side) / 2f), side, side);
                }
                case MiniShape.Square:
                    return new Stage.Box(0f, 0f, w, h);
                default:
                    return new Stage.Box(0f, 0f, w, MathF.Floor(MathF.Max(0f, MathF.Min(h - TallRows, TallPicture * w))));
            }
        }

        /// <summary>One step of the glide: the outer rect between its two ends, slowing toward the second.</summary>
        public static RectF Lerp(RectF a, RectF b, float t)
        {
            float e = 1f - (1f - t) * (1f - t) * (1f - t);
            return new RectF(a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e, a.W + (b.W - a.W) * e, a.H + (b.H - a.H) * e);
        }
    }

    // ══ 2. THE WINDOW'S SHARES ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The window as the glide moves it: the real one, or the inspector's. Its rects are the outer ones.</summary>
    interface IFrame
    {
        /// <summary>Its rects' units to a DIP.</summary>
        float Scale { get; }
        RectF Bounds { get; }
        /// <summary>The screen it may use.</summary>
        RectF Work { get; }
        void Move(RectF outer);
        /// <summary>It rests; <paramref name="card"/> is where it comes back to.</summary>
        void Rest(RectF card);
    }

    sealed class WindowFrame(IDetachedVideoWindow window) : IFrame
    {
        public float Scale => s_scale;
        public RectF Bounds => window.BoundsPx;
        public RectF Work => Win32App.WorkAreaAt(new Point2(window.BoundsPx.X + window.BoundsPx.W * 0.5f, window.BoundsPx.Y + window.BoundsPx.H * 0.5f));
        public void Move(RectF outer) { if (window.IsOpen) window.SetBounds(outer); }
        public void Rest(RectF card) => Persist(card);
    }

    static void Persist(RectF card) => Platform.Settings.Set(Platform.Keys.MiniPlayerRect, Video.PlacementPersistence.SaveRect(card.X, card.Y, card.W, card.H));

    static readonly Signal<MiniPlace> s_place = new(Rules.Arranged(Rules.Default, Rules.SizeOf(Rules.Default).Width, Rules.SizeOf(Rules.Default).Height, Rules.SizeOf(Rules.Default).Height, 0f, null));
    /// <summary>The page that is open, and the page the drawer draws: kept while it closes.</summary>
    static readonly Signal<MiniDrawer> s_drawer = new(MiniDrawer.None), s_drawn = new(MiniDrawer.None);
    static readonly Func<bool> s_lyricsSeen = static () => s_windowUp.Value && s_drawer.Value == MiniDrawer.Lyrics;

    static IFrame? s_frame;
    static Size2 s_clientDip;   // the window's client, as last laid out
    static float s_scale = 1f;
    static float s_card;        // the card's height while it shares the window; 0 = the window is the card
    static bool s_fresh;        // the window has just been made: the drawer that was left open takes its room with the first size
    static RectF? s_home;       // where the card was before the window moved up for its drawer
    static RectF s_left;        // where the last glide left the window: while it stands there, the card's place is its home

    /// <summary>What the window is: nothing yet (<paramref name="frame"/> null), or the one that can be moved.</summary>
    static void ResetFrame(IFrame? frame, bool fresh)
    {
        (s_frame, s_fresh, s_clientDip, s_card, s_home, s_goal) = (frame, fresh, default, 0f, null, null);
        s_gliding.SetIfChanged(false);
    }

    /// <summary>The window's size, from the content's own viewport: at every step of an edge drag and of a glide.</summary>
    static void Track(Size2 client, float scale)
    {
        if (!(client.Width > 0f) || !(client.Height > 0f)) return;
        s_clientDip = client;
        s_scale = scale > 0f && float.IsFinite(scale) ? scale : 1f;
        if (s_fresh)
        {
            // it opened at the card's rect; a drawer that was left open takes its room at once, before the window is seen
            Place(Rules.Live(client.Width, client.Height, s_place.Peek().Shape), client.Height, 0f);
            if (s_frame is null) return;
            s_fresh = false;
            if (s_drawer.Peek() != MiniDrawer.None && s_place.Peek().Split)
            {
                s_card = client.Height;
                BeginGlide(atOnce: true);
                return;
            }
        }
        Arrange();
    }

    static void Place(MiniShape shape, float card, float page)
        => s_place.SetIfChanged(Rules.Arranged(shape, s_clientDip.Width, s_clientDip.Height, card, page,
            Theming.ThemeHost.Registry.TryGetStyle(StyleKeys.MiniPlayer, out var look) ? look : null));

    /// <summary>Works out where everything stands in the window as it is now.</summary>
    static void Arrange()
    {
        float w = s_clientDip.Width, h = s_clientDip.Height;
        if (!(w > 0f) || !(h > 0f)) return;
        var shape = s_place.Peek().Shape;
        float card = h;
        if (s_gliding.Peek())
        {
            // on its way the window has odd sizes: what is drawn is the shape it goes to
            if (s_card > 0f) card = MathF.Min(s_card, h);
            Place(s_goal ?? shape, card, s_page);
            return;
        }
        bool open = s_drawer.Peek() != MiniDrawer.None;
        if (open && s_card > 0f && (card = Rules.CardIn(h, s_card)) <= 0f) (open, card) = (Give(), h);
        shape = Rules.Live(w, card, shape);
        if (card < h && !Rules.Splits(shape))   // its card has grown into a shape whose drawer stands over the picture
        {
            (s_card, card) = (0f, h);
            shape = Rules.Live(w, h, shape);
        }
        if (open && card >= h && Rules.Splits(shape))   // and the other way: the drawer needs room of its own now
        {
            card = Rules.CardIn(h, MathF.Max(Rules.CardLeast, h - Rules.DrawerH));
            if (card <= 0f) (open, card) = (Give(), h);
            else shape = Rules.Live(w, s_card = card, shape);
        }
        if (!open) s_card = 0f;
        Place(shape, card, 0f);
    }

    /// <summary>The window has no room for a drawer: it closes.</summary>
    static bool Give()
    {
        s_card = 0f;
        s_drawer.Value = MiniDrawer.None;
        Platform.Settings.Set(Platform.Keys.MiniPlayerDrawer, (int)MiniDrawer.None);
        return false;
    }

    // ── the verbs ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Open a page of the drawer, or close it when it is the one that is open.</summary>
    static void ToggleDrawer(MiniDrawer page)
    {
        EnsurePrefs();
        bool was = s_drawer.Peek() != MiniDrawer.None;
        if (s_drawer.Peek() == page) page = MiniDrawer.None;
        bool open = page != MiniDrawer.None;
        s_drawer.Value = page;
        if (open) s_drawn.Value = page;
        Platform.Settings.Set(Platform.Keys.MiniPlayerDrawer, (int)page);
        if (open == was || s_place.Peek() is not { Split: true } place) return;   // another page in the same room, or a place over the picture
        if (open) s_card = s_goal is { } goal ? Rules.SizeOf(goal).Height : place.Card.H;
        s_move.Value = s_move.Peek() + 1;
    }

    /// <summary>The drawer on <paramref name="page"/>, or closed, whatever it is now.</summary>
    static void ShowDrawer(MiniDrawer page)
    {
        if (s_drawer.Peek() is var now && now != page) ToggleDrawer(page == MiniDrawer.None ? now : page);
    }

    /// <summary>Glide the window to a shape's own size.</summary>
    static void PickShape(MiniShape shape)
    {
        s_goal = shape;
        s_card = s_drawer.Peek() != MiniDrawer.None && Rules.Splits(shape) ? Rules.SizeOf(shape).Height : 0f;
        s_move.Value = s_move.Peek() + 1;
    }

    // ══ 3. THE GLIDE ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Bumps when the window has somewhere to go, and holds while it is on its way: the window's content steps it (<see cref="Body"/>), one step a
    /// frame, at the frame's own time.</summary>
    static readonly Signal<int> s_move = new(0);
    static readonly Signal<bool> s_gliding = new(false);
    static readonly Action s_beginGlide = static () => BeginGlide(atOnce: false), s_stepGlide = StepGlide;

    static MiniShape? s_goal;   // the picked shape it goes to
    static RectF s_from, s_to, s_rest;   // the window's two ends, and the card in the second
    static Size2 s_chrome;
    static float s_page;
    static long s_steppedMs;   // the last step's time
    static float s_time;       // and how far the glide was then

    static void BeginGlide(bool atOnce)
    {
        bool open = s_drawer.Peek() != MiniDrawer.None, moving = s_gliding.Peek();
        if (s_frame is not { } frame)
        {
            s_goal = null;   // nothing can move this window (the inspector's): the content keeps to what there is
            Arrange();
            return;
        }
        float scale = frame.Scale;
        var outer = frame.Bounds;
        if (!moving) s_chrome = new Size2(MathF.Max(0f, outer.W - s_clientDip.Width * scale), MathF.Max(0f, outer.H - s_clientDip.Height * scale));
        var card = moving ? s_rest : CardOf(outer, scale);
        var work = frame.Work;
        if (s_goal is { } goal)
        {
            var size = Rules.SizeOf(goal);
            card = Rules.Place(card, new Size2(size.Width * scale + s_chrome.Width, size.Height * scale + s_chrome.Height), work);
        }
        bool shared = open && Rules.Splits(s_goal ?? s_place.Peek().Shape);
        s_page = shared ? Rules.DrawerH : s_place.Peek().Page;
        (s_from, s_to, s_rest) = (outer, shared ? Rules.WithDrawer(card, Rules.DrawerH * scale, work) : card, card);
        s_home = s_to.Y != card.Y ? card : null;
        (s_steppedMs, s_time) = (FrameTime.NowMs, 0f);
        s_gliding.Value = true;
        if (atOnce || Motion.ReducedMotion) Land(frame);
        else Arrange();
    }

    /// <summary>One step, at the present time of the window's frame: its progress is time, never a count of steps. But what the glide uncovers takes longer than a
    /// frame to build, and the window would leap by that much, so a late step counts for one frame.</summary>
    static void StepGlide()
    {
        if (s_frame is not { } frame) { s_gliding.Value = false; return; }
        long now = FrameTime.NowMs;
        s_time += MathF.Min(now - s_steppedMs, Rules.LongestStepMs);
        s_steppedMs = now;
        float t = Math.Clamp(s_time / Rules.GlideMs, 0f, 1f);
        if (t < 1f) frame.Move(Rules.Lerp(s_from, s_to, t));
        else Land(frame);
    }

    static void Land(IFrame frame)
    {
        frame.Move(s_to);
        float scale = frame.Scale;
        s_clientDip = new Size2((s_to.W - s_chrome.Width) / scale, (s_to.H - s_chrome.Height) / scale);
        if (s_goal is { } goal) Place(goal, s_card > 0f ? s_card : s_clientDip.Height, s_page);
        (s_goal, s_left) = (null, s_to);
        s_gliding.Value = false;
        Arrange();
        frame.Rest(s_rest);
    }

    /// <summary>The card's own place, for a window at <paramref name="outer"/>: the window without its drawer; or where the card was before the window moved up for
    /// it, as long as the user has left the window there.</summary>
    static RectF CardOf(RectF outer, float scale)
    {
        if (s_home is { } home)
        {
            if (Same(outer, s_left)) return home;
            s_home = null;
        }
        var place = s_place.Peek();
        return place.Split ? outer with { H = outer.H - place.Drawer.H * scale } : outer;
    }

    /// <summary>The same rect, but for what a window rounds to whole pixels.</summary>
    static bool Same(RectF a, RectF b) => MathF.Abs(a.X - b.X) < 2f && MathF.Abs(a.Y - b.Y) < 2f && MathF.Abs(a.W - b.W) < 2f && MathF.Abs(a.H - b.H) < 2f;
}
