// ── Themes/Classic/Structure/Rules/ClassicMixEditorRules.cs — the Mix transition editor's and chips' measures and look (Classic, #48) ─────────────

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

/// <summary>Classic's transition editor (the right panel's "Edit transition" under Classic's panel header, and the same editor full-page): the pair
/// in one card, the timeline on the control layer, the presets as a grid of tiles, the ingredients as one card of rows, the sticky foot; and the
/// transition chips in the list.</summary>
internal static class ClassicMixEditorRules
{
    public const string Key = "mix:ed";
    /// <summary>The panel's padding (the full page's), the head's height, the hairlines' stroke, the gap between sections, inside a section,
    /// between controls in a row, between glyph buttons.</summary>
    public const float Pad = 14f, PagePad = 24f, HeadH = 48f, Stroke = 1f, SectionGap = 18f, InnerGap = 10f, Gap = 12f, RowGap = 8f, LineGap = 2f;
    /// <summary>The full page's column: the panel's parts at a reading width.</summary>
    public const float PageColumn = 880f;
    /// <summary>A card's side and top padding, the gap between a card row's parts.</summary>
    public const float CardPad = 12f, CardPadY = 10f, CardRowGap = 10f;
    /// <summary>The pair card: the covers, the arrow's row and its glyph box, the pills.</summary>
    public const float PairArt = 40f, PairArrowH = 18f, ArrowW = 12f, ArrowH = 14f, GlyphStroke = 1.4f, PillPadX = 7f, PillPadY = 2f, PillGap = 4f;
    /// <summary>The compatibility banner's caution glyph and its drop onto the first line.</summary>
    public const float BannerGlyph = 16f, BannerGlyphTop = 1f;
    /// <summary>The timeline's room between its lanes (Hear it sits on its corner, not between them), Hear it's inset; the overlap stepper's
    /// glyph and value cell.</summary>
    public const float TimelineGap = 6f, HearInset = 8f, StepGlyph = 14f, StepperValue = 112f;
    /// <summary>The preset tiles: columns (the panel's, the page's), height, gap, side padding, the curves' box and stroke, More's glyph, the gap
    /// between the picture and the name; the accent plate's alphas.</summary>
    public const int TileColumns = 4, PageTileColumns = 6;
    public const float TileH = 60f, TileGap = 6f, TilePadX = 2f, TileIconW = 40f, TileIconH = 20f, TileIconStroke = 1.8f, MiterLimit = 4f, TileMoreGlyph = 16f,
        TileInnerGap = 4f, TileOnAlpha = 0.16f, TileOnHoverAlpha = 0.22f, TileOnPressedAlpha = 0.12f;
    /// <summary>A tile's name: its weight, at most two lines ("No transition" in a narrow panel).</summary>
    public const ushort TileLabelWeight = 600;
    public const int TileLabelLines = 2;
    /// <summary>The sentence card: lines reserved, the lead's weight.</summary>
    public const float LineLines = 2f;
    public const ushort LeadWeight = 700;
    /// <summary>The ingredient rows: height, end padding, the layer's dot, the chevron; Beatmatching's row.</summary>
    public const float RowH = 44f, RowPadEnd = 10f, Dot = 8f, ChevronGlyph = 10f, BeatRowH = 52f;
    /// <summary>The "Custom" pill's clear glyph.</summary>
    public const float ClearGlyph = 8f;
    /// <summary>The foot: its top and bottom padding, Save's least width (Save and Saved never move the actions).</summary>
    public const float FootPadY = 10f, SaveMin = 80f;
    /// <summary>The hyperlink button's own text inset (its words pulled back onto the column they lead).</summary>
    public const float LinkInset = 11f;
    /// <summary>The standard control height and Classic's touch target at Compact.</summary>
    public const float Target = 32f, CompactTarget = 40f;

    /// <summary>The timeline: lanes (the panel's and the page's), the room between them, the gap, corner, the curve's stroke, the handle's dot and hit
    /// box, the grip, the label inset.</summary>
    public const float LaneHeight = 56f, PageLaneHeight = 104f, CentreGap = 44f, LaneGap = 0f, LaneCorner = 6f, CurveStroke = 2f, HandleSize = 12f, HandleHit = 24f,
        GripWidth = 16f, LabelInset = 8f, LabelPadX = 4f, PlateAlpha = 0.72f;
    public const float BandAlpha = 0.2f, WaveAlpha = 0.5f, TickAlpha = 0.3f, DownbeatAlpha = 0.5f, DimAlpha = 0.6f, CutoffAlpha = 0.75f;

    /// <summary>The chip between two rows: its height, side padding, glyph and the gap after it; the connector's stroke.</summary>
    public const float ChipH = 24f, ChipPadX = 8f, ChipGlyph = 12f, ChipGlyphGap = 6f, ChipEnterRise = 4f;
    /// <summary>The list's timeline: Classic's hairline, its inks (quiet; the accent where the pair is edited).</summary>
    public const float LineStroke = 1f, LineAlpha = 0.32f, LineEditedAlpha = 0.75f;
    public static ColorF Line => Tok.TextSecondary with { A = LineAlpha };
    public static ColorF LineEdited => Tok.AccentDefault with { A = LineEditedAlpha };

    /// <summary>The lane spans the row's slot, the core's indents are the row skin's: Classic's row skin sits a row inset (8) inside the slot the lane spans, so the timeline lands on the artwork's centre
    /// and the chip on its left edge (measured in the inspector, every tier).</summary>
    public const float SeamInset = 8f;

    /// <summary>The foot's disclosures (Save's prompt, the save line): the foot sits under the scrolling body, so it grows UPWARD; a flow reveal
    /// rides only what follows it, so the body above would snap shorter. Reflow runs the eased height through the editor's layout: the body
    /// gives way in step.</summary>
    public static LayoutTransition FootReveal => Design.Reveal.Drawer with { Size = SizeMode.Reflow };

    public static float TargetFor(WidthTier window) => window == WidthTier.Compact ? CompactTarget : Target;

    /// <summary>Each ingredient's layer colour (the lesson's: colour means a layer and nothing else), in the host's order (Volume, EQ, Filter,
    /// Effects, Looping); Looping has no lesson layer and takes the quiet ink.</summary>
    public static ColorF IngredientHue(int i) => i switch
    {
        0 => R.Ink.DataDot(MixLessonRules.HueVolume), 1 => R.Ink.DataDot(MixLessonRules.HueBass), 2 => R.Ink.DataDot(MixLessonRules.HueFilter),
        3 => R.Ink.DataDot(MixLessonRules.HueEcho), _ => Tok.TextTertiary,
    };
    public static ColorF BeatmatchHue => R.Ink.DataDot(MixLessonRules.HueTempo);

    /// <summary>A preset picture's line: solid, dotted (an echo, Auto's pick), dashed (a reverb, a riser).</summary>
    public enum Dash : byte { Solid, Dotted, Dashed }
    public const float DotOn = 0.5f, DotOff = 3f, DashOn = 3f, DashOff = 2.5f;
    public static (float On, float Off) DashOf(Dash d) => d switch { Dash.Dotted => (DotOn, DotOff), Dash.Dashed => (DashOn, DashOff), _ => (0f, 0f) };

    // ── the Mix lesson: the editor's teaching mode and the lesson's page (Themes/Common/CommonMixLesson.cs; Classic = WinUI's family) ──

    /// <summary>The teaching editor's layer view: the label column (0 below Standard), song and layer lanes (wide, narrow), the gaps; the editor
    /// card's padding and head; the status chip.</summary>
    public const float TeachLabelColumn = 132f, TeachSongH = 76f, TeachLayerH = 46f, TeachNarrowSongH = 52f, TeachNarrowLayerH = 34f,
        TeachSectionGap = 24f, TeachNarrowSectionGap = 10f, TeachLayerGap = 6f, TeachNarrowLayerGap = 4f, TeachPad = 16f, TeachNarrowPad = 10f,
        TeachHeadH = 52f, TeachChipH = 28f, TeachChipPadX = 10f, TeachMutedAlpha = 0.28f;
    /// <summary>The lesson page: the gap between the editor and the guide, the guide's width beside the editor (Standard, and wider).</summary>
    public const float LessonColumnGap = 28f, LessonGuide = 340f, LessonGuideWide = 392f;

    public static bool LessonStacked(WidthTier window) => window < WidthTier.Standard;

    /// <summary>The layer view in the lesson: its form follows the CONTENT tier (the page's own stacked or side-by-side form); the handle's hit box
    /// is the touch target at every tier (it never resizes on a crossing).</summary>
    public static MixTimelineLook TeachLook(WidthTier window, WidthTier content)
    {
        bool narrow = LessonStacked(content);
        return Look(window, page: true) with
        {
            LabelColumn = narrow ? 0f : TeachLabelColumn, SongHeight = narrow ? TeachNarrowSongH : TeachSongH, LayerHeight = narrow ? TeachNarrowLayerH : TeachLayerH,
            SectionGap = narrow ? TeachNarrowSectionGap : TeachSectionGap, LayerGap = narrow ? TeachNarrowLayerGap : TeachLayerGap,
            Muted = Tok.TextPrimary with { A = TeachMutedAlpha }, TipFill = Tok.FillSolidTertiary, TipStroke = Tok.StrokeCardDefault, HandlePlate = Tok.FillControlSolid,
            HandleHit = CompactTarget,
            NameText = static t => Ui.BodyStrong(t), ReadoutText = static t => Ui.Caption(t), CaptionText = static t => Ui.Caption(t),
        };
    }

    public static MixTeachLook Teach(WidthTier content) => new()
    {
        Card = Tok.FillCardDefault, CardStroke = Tok.StrokeCardDefault, Corner = Radii.Card, Pad = LessonStacked(content) ? TeachNarrowPad : TeachPad,
        HeadHeight = TeachHeadH, HeadRule = Tok.StrokeDividerDefault, ShowPair = !LessonStacked(content),
        Title = static t => R.Type.RailHeader(t), Meta = static t => Ui.Caption(t) with { Color = Tok.TextSecondary },
        ChipFill = Tok.FillControlAltSecondary, ChipStroke = Tok.StrokeCardDefault, ChipCorner = Radii.Control, ChipHeight = TeachChipH, ChipPadX = TeachChipPadX,
    };

    public static FluentLessonParts Lesson(WidthTier window) => new(PagePad, LessonColumnGap, window >= WidthTier.Standard ? LessonGuideWide : LessonGuide, Gap,
        Tok.FillCardDefault, Tok.StrokeCardDefault, Radii.Card, Tok.FillControlAltSecondary, Tok.TextDisabled, Tok.FillControlStrong,
        ClassicTierMotion.SwapFade, ClassicTierMotion.SwapFadeMotion);

    public static MixTimelineLook Look(WidthTier window, bool page) => new()
    {
        LaneHeight = page ? PageLaneHeight : LaneHeight, LaneGap = LaneGap, CentreGap = CentreGap, Corner = LaneCorner,
        LaneFill = Tok.FillControlAltSecondary, WaveA = Tok.TextSecondary with { A = WaveAlpha }, WaveB = Tok.TextSecondary with { A = WaveAlpha },
        Tick = Tok.TextSecondary with { A = TickAlpha }, Downbeat = Tok.TextSecondary with { A = DownbeatAlpha },
        Band = Tok.AccentDefault with { A = BandAlpha }, BandEdge = Tok.AccentDefault,
        CurveOut = Tok.TextPrimary, CurveIn = Tok.AccentTextPrimary, Cutoff = Tok.TextTertiary with { A = CutoffAlpha },
        Dim = Tok.FillSolidBase with { A = DimAlpha }, Handle = Tok.FillControlSolid, HandleRing = Tok.AccentDefault, Label = Tok.TextSecondary, LabelPlate = Tok.FillSolidBase with { A = PlateAlpha },
        Stroke = CurveStroke, HandleSize = HandleSize, HandleHit = window == WidthTier.Compact ? CompactTarget : HandleHit,
        GripWidth = window == WidthTier.Compact ? CompactTarget : GripWidth, LabelInset = LabelInset, LabelPadX = LabelPadX,
    };
}
