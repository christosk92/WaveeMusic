// ── Themes/WinUi/Structure/Rules/WinUiCoverBleed.cs — the cover that bleeds into the small detail page: its sizes, its colour, its zoom ──────────────────
//
// The owner, 2026-12-31, over the Compact album ("i meant the album image bleed"): the cover is no card in the middle of the page any more. It fills the page's top from edge
// to edge, melts into its own colour under the words, and the colour melts into the page. What the page keeps where it was: the buttons, the list bar, the rows.
//
//   0 ┌───────────────────┐   the cover, as wide as the page
//     │                   │
//     │                   │   whole down to Band over its foot, then eased away
//     │▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓│
//  room Title              │   the words start here, over what is left of the picture
//     │░░░░░░░░░░░░░░░░░░░│   room + Under: the picture has gone, its colour lies under the words
//     Play  Shuffle …
//  foot ─ the list bar ────    room + Ease: the colour has gone: the page
//
// THE COLOUR takes the cover's hue and nothing else: its lightness is the page's (light in light, dark in dark), so the page's own ink reads on every cover. A cover with no hue
// (black and white) melts into the page straight.
//
// THE ZOOM. A border printed round a cover (a white frame, the paper's edge) would stand as a stripe along the page's edges: the cover is drawn as much larger as takes it out.
//
// Pure arithmetic (no scene, no signal): the picture is `Views\Detail\WinUiDetailBleed.cs`.

using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Themes.WinUi;

/// <summary>The bleeding cover of WinUI's Compact detail pages: the picture's box, the colour it melts into and the zoom that hides a printed border.</summary>
public static class WinUiCoverBleed
{
    // ── the picture's box ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The room: where the words start, from the page's top. The list then starts about where it did under the 160 cover.</summary>
    public const float Room = 236f;

    /// <summary>How far the picture goes on under the words.</summary>
    public const float Under = 72f;

    /// <summary>The widest a small page is. While a panel docks beside a wide one, the page has its small head already and is still on its way to this.</summary>
    public const float Widest = 640f;

    /// <summary>A window shorter than this gives the picture less room, down to <see cref="RoomMin"/>: the list keeps its place in it.</summary>
    public const float FullFrom = 704f, RoomMin = 120f;

    /// <summary>The room goes by this much, whole device pixels at every usual scale (125, 150, 175 %): the picture is cut in two where the words start, and a cut through a pixel
    /// would show.</summary>
    const float RoomStep = 4f;

    /// <summary>The page's own covers are squares (a list's picture, a mosaic, Liked Songs' treatments): their middle is what they show, so the square stands this share of its edge
    /// higher than its top. An album's cover keeps its top: its lettering is often printed along it.</summary>
    public const float Lift = 0.113f;

    /// <summary>The least air between a square's middle and the words: what the cover is about is never under them, however little room there is.</summary>
    public const float MiddleAir = 30f;

    /// <summary>What a window <paramref name="height"/> tall (0: not known yet, a tall one) lacks of <see cref="FullFrom"/>, in the room's steps.</summary>
    public static float ShortBy(float height) => height > 0f ? MathF.Ceiling(MathF.Max(0f, FullFrom - height) / RoomStep) * RoomStep : 0f;

    /// <summary>The room on a page <paramref name="width"/> wide in a window that is short by <paramref name="shortBy"/>. On a wide Compact page the picture is at least half as tall
    /// as it is wide, or it would be a strip; on a narrow one a lifted square still reaches its foot.</summary>
    public static float RoomOf(float width, float shortBy)
    {
        float full = MathF.Max(Room, MathF.Min(width, Widest) * 0.5f - Under);
        float room = MathF.Max(full - shortBy, RoomMin);
        return MathF.Floor(MathF.Min(room, width * (1f - Lift) - Under) / RoomStep) * RoomStep;
    }

    /// <summary>The picture's height over a <paramref name="room"/>.</summary>
    public static float HeightOf(float room) => room + Under;

    /// <summary>How far above the page's top a square cover starts.</summary>
    public static float LiftOf(float width, float room)
        => MathF.Floor(Math.Clamp(MathF.Max(width * Lift, width * 0.5f + MiddleAir - room), 0f, MathF.Max(0f, width - HeightOf(room))));

    /// <summary>The same rows for a cover that is drawn into a box of another shape: the square's <paramref name="lift"/> at the box's top.</summary>
    public static MediaScrim.Crop CropOf(float width, float lift) => new(0.5f, lift / width, 0.5f, 0f);

    // ── the melt ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>How long the picture takes to go, up from its foot.</summary>
    public const float Band = 176f;

    /// <summary>The colour under it is whole down to this far above the words, and has gone <see cref="Ease"/> under where they start: at the foot of a head with one line of
    /// title, its facts, its buttons and the list bar.</summary>
    public const float HoldAir = 10f, Ease = 176f;

    /// <summary>Where the colour has gone, over a <paramref name="room"/>: the cover's foot.</summary>
    public static float FootOf(float room) => room + Ease;

    /// <summary>The picture's fade.</summary>
    public static EdgeFadeSpec FadeOf(float height) => new(EdgeMask.Bottom, 0f, 0f, 0f, MathF.Min(Band, height));

    /// <summary>The colour's way into the page, eased at both ends (a straight ramp shows where it starts).</summary>
    public static GradientSpec EaseOf(ColorF tint) => new(GradientShape.Linear, 90f,
    [
        new GradientStop(0f, tint), new GradientStop(1f / 3f, tint with { A = 0.741f }), new GradientStop(2f / 3f, tint with { A = 0.259f }), new GradientStop(1f, tint with { A = 0f }),
    ]);

    /// <summary>The seam between two boxes of the melt: they overlap by this much, so no hairline of the page shows between them on a scaled screen.</summary>
    public const float Seam = 1f;

    /// <summary>How much of the colour the pinned bar keeps over the page.</summary>
    public const float BarAlpha = 0.60f;

    // ── the colour ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The colour's lightness for a cover of little colour, how much a full one takes off it, and the most saturation it keeps: light, then dark.</summary>
    const float LightL = 0.84f, LightFall = 0.02f, LightSMax = 0.70f, DarkL = 0.30f, DarkFall = 0.07f, DarkSMax = 0.55f;

    /// <summary>The step a colour is moved toward the page's lightness by while an ink does not read on it yet, and the most steps.</summary>
    const float LStep = 0.01f;
    const int LSteps = 14;

    /// <summary>The ink of the quiet words over the melt (a list's description, the facts). The page's second ink is mixed for the page; here the picture is not quite gone.</summary>
    public static ColorF Ink(bool light) => Tok.TextPrimary with { A = light ? 0.75f : 0.86f };

    /// <summary>What a cover whose graded colour is <paramref name="hue"/> melts into; null for one without a hue. Both inks that stand on it (<paramref name="quiet"/>, over the
    /// colour as it is drawn, and <paramref name="link"/>) read at 4.5 : 1.</summary>
    public static ColorF? TintOf(ColorF hue, bool light, ColorF quiet, ColorF link)
    {
        if (hue.ToHsv().S < ColorScience.PageToneChromaFloor) return null;
        var (h, s, _) = ColorScience.ToHsl(hue);
        float most = light ? LightSMax : DarkSMax;
        s = MathF.Min(s, most);
        float l = light ? LightL - LightFall * (s / most) : DarkL - DarkFall * (s / most);
        ColorF tint = ColorScience.FromHsl(h, s, l);
        for (int i = 0; i < LSteps && !(Reads(quiet, tint) && Reads(link, tint)); i++)
        {
            l += light ? LStep : -LStep;
            tint = ColorScience.FromHsl(h, s, l);
        }
        return tint;
    }

    static bool Reads(ColorF ink, ColorF ground) => ColorContrast.MeetsAaText(ColorContrast.Flatten(ink, ground), ground);

    // ── the zoom ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A line of the measured cover belongs to a printed border while this share of it is the edge's own grey, give or take <see cref="SameGrey"/>.</summary>
    const float LineShare = 0.92f, SameGrey = 0.10f;

    /// <summary>A border is this wide at least and at most (shares of the edge; wider, and it is the cover's ground), and of one grey on all four sides.</summary>
    const float BorderMin = 0.01f, BorderMax = 0.12f, SidesAlike = 0.12f;

    /// <summary>What the zoom takes off beyond the border (its soft inner edge), and the most it zooms.</summary>
    const float ZoomAir = 0.006f, ZoomMax = 1.25f;

    /// <summary>How long the zoom takes on a cover that is only measured once it is on the page (the first visit).</summary>
    public const float ZoomMs = 400f;

    /// <summary>How much larger than the page's width a cover is drawn: 1, or enough to take the border printed round it out of the picture.</summary>
    public static float ZoomOf(MediaScrim.LumaMap map)
    {
        float widest = 0f, darkest = 1f, lightest = 0f;
        for (int side = 0; side < 4; side++)
        {
            float share = BorderOf(map, side, out float grey);
            if (share < BorderMin || share > BorderMax) return 1f;
            (widest, darkest, lightest) = (MathF.Max(widest, share), MathF.Min(darkest, grey), MathF.Max(lightest, grey));
        }
        return lightest - darkest > SidesAlike ? 1f : MathF.Min(ZoomMax, 1f / (1f - 2f * (widest + ZoomAir)));
    }

    /// <summary>The border along one side (0 top, 1 bottom, 2 left, 3 right) as a share of the cover, and its <paramref name="grey"/>. Counted from the second line in: the outermost
    /// one is often the scan's own edge.</summary>
    static float BorderOf(MediaScrim.LumaMap map, int side, out float grey)
    {
        bool rows = side < 2;
        int across = rows ? map.Width : map.Height, deep = rows ? map.Height : map.Width, most = (int)(deep * (BorderMax + BorderMin)) + 1;
        grey = 0f;
        if (across < 2 || deep <= most) return 0f;
        for (int i = 0; i < across; i++) grey += Grey(1, i);
        grey /= across;
        int lines = 0;
        for (int line = 1; line <= most; line++)
        {
            int same = 0;
            for (int i = 0; i < across; i++) if (MathF.Abs(Grey(line, i) - grey) <= SameGrey) same++;
            if (same < across * LineShare) break;
            lines = line + 1;
        }
        return lines / (float)deep;

        float Grey(int line, int i)
        {
            int at = side is 1 or 3 ? deep - 1 - line : line;
            return map.Grey[rows ? at * map.Width + i : i * map.Width + at];
        }
    }
}
