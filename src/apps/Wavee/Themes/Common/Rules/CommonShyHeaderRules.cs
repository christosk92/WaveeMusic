// ── Themes/Common/Rules/CommonShyHeaderRules.cs — when the pieces of a page head leave, travel and land in the pinned bar ─────────────
//
// The numbers of `CommonShyHeader` (WinUI and Classic; Zune's masthead keeps its own collapse). Every one is a SHARE of a way the scroll itself measures (the
// whole collapse, or the part of it the identity docks over), never a duration: a head stands still wherever the scroll stops and runs back the way it came.

namespace Wavee.Themes.Common;

/// <summary>The constants of a head whose own pieces travel into its pinned bar (<see cref="CommonShyHeader"/>).</summary>
internal static class CommonShyHeaderRules
{
    // ── shares of the whole collapse ─────────────────────────────────────────────────────────────

    /// <summary>What only the open head shows leaves first, gone by these shares: the line over the title, the words under it (a description, a countdown), what stands
    /// beside Play, which slides over its place, and the buttons the bar has no room for.</summary>
    public const float LeadGone = 0.22f, WordsGone = 0.16f, BesideGone = 0.09f, ExtrasGone = 0.30f;

    /// <summary>Where Play travels alone, the bar's own Play (the split's first half) has come in under it by this share; the split then goes with the other buttons, so
    /// all that is seen to leave is its menu half.</summary>
    public const float HalfIn = 0.12f;

    /// <summary>A Play as wide as the page has gone by this share, the bar's own standing in it, word on word; then that one sets off for the bar's end.</summary>
    public const float WideGone = 0.24f;

    /// <summary>A button that goes along with the bar's word in it (<see cref="ShyHead.ButtonsRide"/>) turns into the word over this much of the collapse, done by
    /// <see cref="TurnBy"/>, or sooner where its plate would come within <see cref="PlateAir"/> of the next one's; where it would have to turn before
    /// <see cref="TurnMin"/>, it does not set off. The buttons between and after them are gone by <see cref="PassedGone"/>.</summary>
    public const float TurnOver = 0.12f, TurnBy = 0.64f, TurnMin = 0.24f, PlateAir = 4f, PassedGone = 0.14f;

    /// <summary>The list's own bar under the head rides up with the page and fades between these.</summary>
    public const float ListFrom = 0.07f, ListGone = 0.35f;

    /// <summary>The buttons stand over their place in the bar by this share at the latest; the rest of their way is straight up.</summary>
    public const float Slide = 0.72f;

    /// <summary>The identity never docks sooner than this share (a head hardly taller than its bar).</summary>
    public const float DockMin = 0.30f;

    // ── shares of the identity's way into the bar ────────────────────────────────────────────────────

    /// <summary>The bar's own piece fades in with the travelling one, which then fades out: in first, so the pair never dims between them. Where the two are not one picture
    /// (the bar cuts the words, or sets them in another weight) the travelling one sets off sooner, this share into the other's range: long enough that the words do not dim,
    /// too short for them to be seen twice.</summary>
    public const float LandInFrom = 0.74f, LandInTo = 0.86f, LandOutTo = 0.97f, CrossLate = 0.5f;

    /// <summary>A title on two lines becomes one line on its way: the one line comes in first, the wrapped lines go out under it.</summary>
    public const float LineInFrom = 0.05f, LineInTo = 0.30f, WrapOutFrom = 0.10f, WrapOutTo = 0.35f;

    /// <summary>The portraits before the names are gone by this share.</summary>
    public const float FacesGone = 0.25f;

    /// <summary>In a stacked head the cover (and the words' sideways move) arrive by this share, so the words rise into a place the cover has left.</summary>
    public const float StackedCover = 0.80f;

    /// <summary>A photograph behind the head goes up with the page and fades between these: it has gone before the words dock, so they land on the page.</summary>
    public const float PhotoFrom = 0.34f, PhotoGone = 0.94f;

    /// <summary>What stood on the photograph (light words, dark plates) turns to the page's own colours here, where the fading photograph is as far from either.</summary>
    public const float InkTurn = 0.56f;

    /// <summary>A display-size title is another cut of the face than the bar's small one: its letters stand elsewhere, so the two show side by side. Where the bar's size
    /// is under <see cref="OneFace"/> of the head's they cross instead, over a few DIP of scroll, while the bar's run is drawn at these multiples of its size (from, to;
    /// all of it has docked at the third).</summary>
    public const float OneFace = 0.30f, LandSizeFrom = 1.25f, LandSizeTo = 1.12f, LandSizeOut = 1.05f;

    /// <summary>A portrait only the bar shows fades in between these.</summary>
    public const float FaceInFrom = 0.25f, FaceInTo = 0.60f;

    // ── shares of the whole collapse, under a bar that stands at the head's foot ──────────────────────────────

    /// <summary>The title comes down on the bar's own, which is there already: it goes as it nears it.</summary>
    public const float MeetFrom = 0.68f, MeetTo = 0.88f;

    /// <summary>The bar's words make room for its cover between the first two; it fades in on that between the others.</summary>
    public const float RoomFrom = 0.56f, RoomTo = 0.80f, ArrivesFrom = 0.72f, ArrivesTo = 0.92f;

    // ── DIPs ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>What only the bar has (its hairline, the insights word) fades in over the last DIPs of the collapse.</summary>
    public const float BarBand = 44f;

    /// <summary>A head that does not travel slides away whole and fades over the collapse's last DIPs.</summary>
    public const float SlideFade = 96f;

    /// <summary>The air the buttons keep under the bar's words as they pass them.</summary>
    public const float PassAir = 1f;

    /// <summary>The title keeps at least this much of the bar: where the whole button row leaves it less, only Play travels. The row comes back only once this much
    /// more room is there.</summary>
    public const float TitleRoom = 140f, RoomHold = 24f;

    /// <summary>The size a portrait only the bar shows sets off at.</summary>
    public const float FaceFrom = 24f;

    /// <summary>A portrait in the bar is decoded at this many times its size (sharp at 200 %).</summary>
    public const float FaceDecode = 2f;

    /// <summary>How much slower than its frame the picture in a leaving photograph goes (a share of the frame's way past the page's top).</summary>
    public const float PhotoDrift = 0.46f;

    /// <summary>A head's size until its first layout, on a page that knows no better.</summary>
    public const float FirstWidth = 960f, FirstHeight = 276f;

    /// <summary>A collapse shorter than this has no way to travel (the head cross-fades with its bar instead).</summary>
    public const float MinSpan = 40f;

    /// <summary>The arrow over the bar's cover under the pointer (back to the top): Segoe Fluent Icons' Up, and its size.</summary>
    public const string TopArrow = "\uE74A";

    /// <inheritdoc cref="TopArrow"/>
    public const float TopGlyph = 14f;
}
