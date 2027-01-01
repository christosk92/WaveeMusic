// ── Themes/Classic/Structure/Rules/ClassicLibraryReaderRules.cs — the numbers of Classic's library artist reader (themes plan 6.1, T10c1; P22) ──
//
// What `Entities\Artist.Reader.cs` held beside the picture it draws: the spine's dot and its pitch, the block rows' lane set and options, and the sizes of the
// head's shimmer bars. They are data, not decisions (WVTH003 allows literals only in `Rules\**`). The band, block and head METRICS that the extent estimator also
// reads (`Artist.ReaderShape`: the avatar, the circles, the paddings, the stated heights, the two width arms) stay core and the view reads them: renderer ==
// estimator by identity. How the reader's parts go from one arm to the next is `ClassicReaderGlide`, below the numbers.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Themes.Classic;

/// <summary>The constants of Classic's library artist reader.</summary>
internal static class ClassicLibraryReaderRules
{
    // ── the spine ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One spine cover's edge, its accent ring's width and its corner radius (the art inside is a notch smaller).</summary>
    public const float DotEdge = 36f, DotRing = 2f, DotRadius = 4f, DotArtRadius = 3f;

    /// <summary>The dot's resting opacities: the current block, a block in your library, a catalogue block; and its hover.</summary>
    public const float DotOpacityCurrent = 1f, DotOpacitySaved = 0.5f, DotOpacityCatalogue = 0.3f, DotOpacityHover = 0.9f;

    /// <summary>The spine's row pitch. <c>RepeatLayout.Stack</c> carries NO gap of its own, so the item extent IS the pitch and the gap under the cover is part of the item.</summary>
    public static float DotPitch => DotEdge + Spacing.S;

    // ── the block rows ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The prototype's block row, exactly: <c>28 | 1fr | 32 | 52</c> — number, title, the TRAILING heart, duration. No per-row "…" (the head owns the album's menu
    /// and the row's own context menu is the right button), and the heart moved OUT of the leading lane pair: in a reader the only thing a row needs to say about itself is
    /// that you hold it, which belongs beside the duration, not between the number and the title.
    /// <para>The lane width is <c>Track.Lane.HeartTrailing</c> (32), not <c>Track.Lane.Heart</c> (28): the latter is the INLINE heart's slot inside the full table's lane
    /// ladder, and the trailing slot is the wider one. The two are mutually exclusive by construction (<c>Track.RowMetrics.ShowHeartTrailing</c>), which is why
    /// <c>Heart</c> is explicitly false here rather than merely omitted.</para></summary>
    public static readonly Track.ColumnSet Cols = new(Album: false, By: false, Date: false, Plays: false,
                                                      Heart: false, Thumb: false, Actions: false, HeartTrailing: true);

    /// <summary>The lane widths of <see cref="Cols"/>: the number, the title, the trailing heart and the duration.</summary>
    public static readonly TrackSize[] Tracks =
        [TrackSize.Px(28f), TrackSize.Star(1f), TrackSize.Px(Track.Lane.HeartTrailing), TrackSize.Px(52f)];

    /// <summary>The row's options, hoisted: the reader never prints a track's artist (the block IS the credit). The trailing heart is painted at rest, as on every
    /// Classic row (<see cref="ClassicRowCells.HeartLane"/>).</summary>
    public static readonly Track.EagerRowOptions RowOptions = new(ShowTrackArtist: false);

    // ── the album head ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The head's title link type size (20 over the 26 line <c>ReaderShape.HeadTitleLine</c> states).</summary>
    public const float HeadTitleSize = 20f;

    // ── the head's shimmer face ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>The meta bar and the title bar of the counted skeleton's head: sized boxes (the deriver needs a measurable shape).</summary>
    public const float ShimmerMetaW = 90f, ShimmerMetaH = 16f, ShimmerTitleW = 180f;
}

/// <summary>How Classic's artist reader goes from one of its forms to the next (wide, medium, narrow): its parts keep their nodes and glide. All on the docked panel's own slide
/// (<see cref="ClassicFrameRules.PanelReserveAnim"/>): opening the queue beside the reader is the crossing a user sees most, and page and panel then move as one.</summary>
internal static class ClassicReaderGlide
{
    /// <summary>A width that differs between two forms (a cover's column, Play all folded) eases through real layout, so the songs' right edge stays with the page's on every frame. Nothing is
    /// cut meanwhile: a cover's shadow reaches outside its box.</summary>
    public static readonly LayoutTransition Width = ClassicFrameRules.PanelReserveAnim with { ReflowUnclipped = true };

    /// <summary><see cref="Width"/> for a height (an album's head), and for the artist's picture, which changes both and its place.</summary>
    public static readonly LayoutTransition Height = Width with { Axes = SizeAxes.Height }, Picture = Width with { Axes = SizeAxes.Both, Channels = TransitionChannels.Bounds };

    /// <summary>The same for a slot that cuts what it has no room for yet: the spine's, the one beside an album's title, and the band, whose lower row comes out from behind the word rail.</summary>
    public static readonly LayoutTransition SlotWidth = ClassicFrameRules.PanelReserveAnim, SlotHeight = SlotWidth with { Axes = SizeAxes.Height };

    /// <summary>A part that only stands elsewhere in the next form (the names, a title, an album's buttons).</summary>
    public static readonly LayoutTransition Move = new(TransitionChannels.Position, Width.Dynamics);

    static readonly TransitionDynamics s_quick = Width.Dynamics with { DurationMs = ClassicPanelLayout.SlideMs / 2f };

    /// <summary>In half the time, where two parts trade places and the first must be out of the way: an album's buttons that leave a long title's line (and the height that opens for them), the
    /// title's tail that gives the line back to them, the line under an artist's name that takes a second one.</summary>
    public static readonly LayoutTransition QuickMove = Move with { Dynamics = s_quick }, QuickHeight = Height with { Dynamics = s_quick }, QuickSlotWidth = SlotWidth with { Dynamics = s_quick };

    /// <summary>The band's verbs stand in two places, so the row of one form gives way to the other's: it comes in on the arms' fade and goes in half of it, so a long name that takes the place
    /// is not read through it. <paramref name="enters"/> is false on the slot's first render, where the band comes in as one.</summary>
    public static LayoutTransition VerbsSwap(bool enters) => enters ? s_swap : s_leave;
    static readonly LayoutTransition s_leave = new(TransitionChannels.None, ClassicArtistTiers.ArmFadeMotion.ToDynamics(), Exit: ClassicTierMotion.SwapFade,
        ExitDynamics: MotionTok.ControlFaster.ToDynamics());
    static readonly LayoutTransition s_swap = s_leave with { Enter = ClassicTierMotion.SwapFade };

    /// <summary>The room the artist's name is laid out in while a docked panel's slide changes its own (<paramref name="width"/>). STACKED, where it may take two lines, that is the room it
    /// <paramref name="lands"/> in: it wraps and takes its size once, on the slide's first frame, instead of at every width on the way (the engine does that only for a text of one size). On one
    /// line its trim follows the box. NaN: its own.</summary>
    public static float NameRoom(float lands, float width, bool stacked) => stacked && MathF.Abs(lands - width) > RoomSlack ? lands : float.NaN;
    const float RoomSlack = 0.5f;
}
