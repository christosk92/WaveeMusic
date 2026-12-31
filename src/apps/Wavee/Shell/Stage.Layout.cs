// ── Shell/Stage.Layout.cs ──────────────────────────────────────────────────────────────────────────────────────────
// the full-screen player's allocator: Stage.Box, Stage.Layout (where the picture, the title, the panel and the controls stand), Stage.Ring
//
// Role: CORE
// Owner: K
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// ONE UNIT. Every length is a multiple of `U`, a hundredth of the content's width on a landscape stage (held by the height on a wide one), with a
// floor and a ceiling where a finger or an eye needs one. So a 4K stage is a 1440 one drawn larger: no width at which a part changes form,
// no hysteresis, no tier. The theme states only its PLAN (`StagePlan`): the picture's column, where the title runs, how tall it is.
//
//   landscape                                       upright (taller than wide)
//   ┌───────────────────────────────────────┐       ┌──────────────────────┐
//   │ picture words          panel words  ▫▫ │       │ picture words     ▫▫ │
//   │ ┌─────────┐  panel                     │       │ ┌─────┐ title        │
//   │ │ picture │                            │       │ └─────┘ artist       │
//   │ └─────────┘                            │       │ panel words          │
//   │ title                                  │       │ panel                │
//   │ artist                                 │       │                      │
//   │ ───────●─────────────────────────────  │       │ ─────●────────────── │
//   │ ♡ …        ⇄ ◁ ▶ ▷ ↻         device ▁▁ │       │ ♡   ⇄ ◁ ▶ ▷ ↻    ▁▁ │
//   └───────────────────────────────────────┘       └──────────────────────┘
//
// THE CONTROLS NEVER MOVE. `Dock` is a function of the window alone: no picture, no panel and no song is an argument to it.
// THE PICTURE NEVER CHANGES SIZE BETWEEN SONGS: the title's block is reserved at its tallest whatever the title.
//
// Rules: `System`-only and pure; a record of floats, so an equal layout re-renders nothing.

using Wavee.Theming;

namespace Wavee;

public static partial class Stage
{
    /// <summary>A rectangle in stage DIPs.</summary>
    public readonly record struct Box(float X, float Y, float W, float H)
    {
        public float Right => X + W;
        public float Bottom => Y + H;
        public bool IsEmpty => !(W > 0f) || !(H > 0f);
    }

    /// <summary>Where the title's lines stand in their block: on its foot (above the controls) or in its middle (beside a small picture).</summary>
    public enum TitleStand : byte { Foot = 0, Middle = 1 }

    /// <summary>Where everything of the stage stands (see the file's header).</summary>
    public readonly record struct Layout
    {
        // ── the numbers of the plan (units, unless DIP) ─────────────────────────────────────────────────────────────

        /// <summary>The content's width and the stage margin on each side of it: together a hundred units.</summary>
        const float ContentUnits = 90f, MarginUnits = 5f;
        /// <summary>The unit: a hundredth of the width, held by this share of the height so a wide stage keeps its proportions.</summary>
        const float UnitOfWidth = 0.010f, UnitOfHeight = 0.016f;
        const float TopUnits = 1.3f, FootUnits = 2.2f, ShortFootUnits = 1.4f;
        /// <summary>From the words to the picture and the panel; between the picture's column and the panel.</summary>
        const float CellGap = 1.7f, ColumnGap = 5.4f;
        /// <summary>A video beside a panel: its column and the gap to a narrower panel.</summary>
        const float VideoColumn = 60.6f, VideoGap = 4.4f, VideoRatio = 16f / 9f;
        /// <summary>The window's two buttons hang this far past the content's right edge (their glyphs then stand on it), and the panel's words end
        /// this far before them.</summary>
        const float WindowOverhang = 3.6f, WordsBeforeWindow = 2.2f;
        /// <summary>The upright stage: its picture beside the title, a video's or a full picture's row, and the gaps around its second row of words.</summary>
        const float UprightPicture = 18.3f, UprightVideoRow = 28.3f, UprightFullRow = 20f, UprightTitleGap = 2.4f, UprightWordsGap = 1.4f, UprightPanelGap = 0.6f;
        const float UprightPad = 3.4f, UprightPadDip = 6f, UprightTitleGapDip = 4f, UprightWindowOverhang = 10f, UprightTitleOver = 1.7f;
        /// <summary>The title's width over a full picture (the sung line stands beside it) and that line's place; over a name that runs across the stage, how far
        /// under the block's top its foot stands (level with the artists' line).</summary>
        const float FullTitleUnits = 44f, CaptionFrom = 46f, CaptionOver = 2.6f;
        /// <summary>A stage this short gives up air, continuously, down to the second height.</summary>
        const float ShortFrom = 560f, ShortTo = 420f;
        /// <summary>The least height a picture keeps on a stage too short for the plan.</summary>
        const float LeastPicture = 40f;

        /// <summary>A button of the stage: its glyph's box, also the height of the words' row.</summary>
        static readonly StageSize Button = new(3.05f, 40f, 76f);
        static readonly StageSize Play = new(4.6f, 52f, 108f);
        /// <summary>The time labels' type, and the least height of the line's row (the progress line's hit band).</summary>
        public static readonly StageSize TimeType = new(1f, 13f, 22f);
        const float LineRow = 28f, TimeLineHeight = 1.36f, LineToButtons = 0.7f;

        // ── what it was resolved for ────────────────────────────────────────────────────────────────────────────────

        public float W { get; init; }
        public float H { get; init; }
        /// <summary>The stage's unit (DIP).</summary>
        public float U { get; init; }
        /// <summary>Taller than wide: the parts stand under each other.</summary>
        public bool Upright { get; init; }
        /// <summary>A panel stands beside (upright: under) the picture.</summary>
        public bool Panelled { get; init; }
        public PictureShape Shape { get; init; }

        // ── the parts ───────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The content's two edges: the first word, the picture, the title, the progress line and the heart start on the first.</summary>
        public float Left { get; init; }
        public float Right { get; init; }
        /// <summary>A button's box, and the height of the words' row.</summary>
        public float B { get; init; }
        /// <summary>The words' row (the picture's words, the panel's on a landscape stage, the window's buttons): its top.</summary>
        public float Top { get; init; }
        /// <summary>The panel's words' own row (an upright stage); on a landscape one it is <see cref="Top"/>.</summary>
        public float PanelWordsTop { get; init; }
        /// <summary>The right edge the panel's words end on (landscape), and the one the window's buttons end on.</summary>
        public float PanelWordsRight { get; init; }
        public float WindowRight { get; init; }
        /// <summary>The picture: the square, the video's frame, or the whole stage for a full picture.</summary>
        public Box Picture { get; init; }
        /// <summary>Where a full picture's SUBJECT stands (a visualizer's middle, the photo's focus): the picture's column beside a panel, else
        /// the stage between the words and the title. For every other picture it is <see cref="Picture"/>.</summary>
        public Box Subject { get; init; }
        /// <summary>The title's block (reserved at its tallest), where its lines stand in it, and whether they are centred.</summary>
        public Box Title { get; init; }
        public TitleStand TitleStands { get; init; }
        public bool TitleCentred { get; init; }
        /// <summary>The panel; empty without one.</summary>
        public Box Panel { get; init; }
        /// <summary>The controls: the progress line's row, the gap, and the buttons' row, which is as tall as the play button.</summary>
        public Box Dock { get; init; }
        public float LineH { get; init; }
        public float LineGap { get; init; }
        public float PlaySize { get; init; }
        /// <summary>The lyrics' type (DIP) in the panel.</summary>
        public float LyricsType { get; init; }

        // ── what small stages leave out ─────────────────────────────────────────────────────────────────────────────

        /// <summary>The output device shows its picture without its name.</summary>
        public bool DeviceIconOnly => Upright || W <= 900f || H <= 530f;
        /// <summary>The controls keep the heart, previous, play, next and the dots; the rest is behind the dots.</summary>
        public bool Narrow => W <= 560f;
        /// <summary>The units a panel's lists and its reading text are set in: the stage's own, held where a small stage would squeeze them.</summary>
        public float ListU => IsMini ? U : Narrow ? 12f : H <= 520f ? 9f : U;
        public float TextU => IsMini || !Narrow && H > 520f ? U : 9f;
        /// <summary>The mini player's card (<see cref="Mini"/>): everything on it is set in its own unit.</summary>
        public bool IsMini { get; init; }
        /// <summary>The song's name runs across the stage, not in the picture's column (<c>StagePlan.TitleAcross</c>).</summary>
        public bool NameAcross { get; init; }
        /// <summary>A finger's reach around the time at the line's end stands this much higher than the time (DIP), where the buttons under it are close.</summary>
        public float TimeLift { get; init; }

        /// <summary>The lyrics' type over the 36 DIP the reading view is written at.</summary>
        public float LyricsTypeScale => LyricsType / LyricsBaseType;
        const float LyricsBaseType = 36f;

        /// <summary>The line being sung over a full picture without a panel: beside the title on a landscape stage, above it on an upright one and where the
        /// name runs across the stage. It stands on the box's foot.</summary>
        public Box Caption
        {
            get
            {
                if (Upright) return new Box(Left, MathF.Max(0f, Title.Y - Title.H - U), Right - Left, Title.H);
                float x = Left + CaptionFrom * U;
                return new Box(x, NameAcross ? MathF.Max(0f, Title.Y + CaptionOver * U - Title.H) : Title.Y, MathF.Max(1f, Right - x), Title.H);
            }
        }

        /// <summary>The sung line's type over a picture (size, line height), and its neighbours' above and below it.</summary>
        static readonly StageSize CaptionType = new(2.4f, 24f, 72f), CaptionSmall = new(2.4f, 18f, 24f);
        /// <summary>The line being sung takes this many rows at most; the air between it and the lines around it.</summary>
        public const int CaptionActiveMaxLines = 2;
        public const float CaptionLineGap = 8f;
        const float CaptionLine = 1.25f, CaptionContextOf = 0.45f, CaptionContextMin = 14f, CaptionContextLine = 1.3f, CaptionContextFrom = 600f;
        public (float Size, float Line) CaptionFont { get { float s = MathF.Round((H < CaptionContextFrom ? CaptionSmall : CaptionType).At(U)); return (s, MathF.Round(s * CaptionLine)); } }
        public (float Size, float Line) CaptionContextFont
        {
            get { float s = MathF.Max(CaptionContextMin, MathF.Round(CaptionFont.Size * CaptionContextOf)); return (s, MathF.Round(s * CaptionContextLine)); }
        }
        /// <summary>The line before and the one after stand with it; a small stage, and the narrow place over a name across the stage, keep the sung one alone.</summary>
        public bool CaptionContext => !Narrow && H >= CaptionContextFrom && (Upright || !NameAcross);
        /// <summary>The caption's block at its tallest: two rows of the sung line, and its neighbours.</summary>
        public float CaptionMaxH => CaptionActiveMaxLines * CaptionFont.Line + (CaptionContext ? 2f * (CaptionContextFont.Line + CaptionLineGap) : 0f);

        /// <summary>The form's name, for the diagnostics.</summary>
        public string Form => (Upright ? "upright" : "landscape") + (Panelled ? "+panel" : "");

        /// <summary>The mini player's card as a place, for the parts both players are made of (a button, a time, a list's rows, a visualizer): one unit
        /// whatever the window's size. <paramref name="picture"/> stands on the card, <paramref name="drawer"/> is the panel.</summary>
        public static Layout Mini(float w, float h, Box picture, Box drawer, float play) => new()
        {
            W = w, H = h, U = MiniUnit, IsMini = true, Panelled = true, Shape = PictureShape.Square, B = MiniButton, LineH = MiniLine, PlaySize = play, TimeLift = MiniTimeLift,
            Picture = picture, Subject = picture, Title = new Box(0f, picture.H, w, 0f), Panel = drawer,
        };

        /// <summary>The mini player's unit, its buttons and the row its times stand in.</summary>
        const float MiniUnit = 9f, MiniButton = 40f, MiniLine = 20f, MiniTimeLift = 4f;

        /// <summary>A stand-in before the stage knows its size.</summary>
        public static Layout Seed(float w, float h) => Resolve(w, h, StagePolicy.Default.Plan, PictureKind.Cover, PaneKind.None);

        /// <summary>The arrangement of a <paramref name="w"/> × <paramref name="h"/> stage under <paramref name="plan"/>, showing
        /// <paramref name="shown"/> beside <paramref name="pane"/>.</summary>
        public static Layout Resolve(float w, float h, StagePlan plan, PictureKind shown, PaneKind pane)
        {
            w = float.IsFinite(w) && w > 1f ? w : 1f;
            h = float.IsFinite(h) && h > 1f ? h : 1f;
            bool panel = pane != PaneKind.None;
            var shape = PictureRules.ShapeOf(shown, pane);
            bool upright = w <= h;
            float u = upright ? MathF.Min(UnitOfHeight * w, UnitOfWidth * h) : MathF.Min(UnitOfWidth * w, UnitOfHeight * h);
            float b = Button.At(u);
            // a short stage closes its gaps a little at a time, so no height is an edge
            float tight = upright ? 0f : Math.Clamp((ShortFrom - h) / (ShortFrom - ShortTo), 0f, 1f);
            float Air(float units, float least = 1f) => (units + (MathF.Min(units, least) - units) * tight) * u;

            float left, right, windowRight;
            if (upright)
            {
                float pad = UprightPad * u + UprightPadDip;
                (left, right, windowRight) = (pad, w - pad, w - pad + UprightWindowOverhang);
            }
            else
            {
                left = (w - (ContentUnits + 2f * MarginUnits) * u) / 2f + MarginUnits * u;
                right = left + ContentUnits * u;
                windowRight = right + WindowOverhang * u;
            }
            float content = right - left;

            float top = TopUnits * u, cellTop = top + b + Air(CellGap);
            float play = Play.At(u), lineH = MathF.Max(LineRow, MathF.Ceiling(TimeType.At(u) * TimeLineHeight)), lineGap = LineToButtons * u;
            float dockH = lineH + lineGap + play, dockTop = h - Air(FootUnits, ShortFootUnits) - dockH;
            var full = new Box(0f, 0f, w, h);
            float titleH = plan.TitleBlock.At(u);
            var layout = new Layout
            {
                W = w, H = h, U = u, B = b, Upright = upright, Panelled = panel, Shape = shape, Left = left, Right = right, Top = top,
                PanelWordsTop = top, PanelWordsRight = windowRight - 2f * b - WordsBeforeWindow * u, WindowRight = windowRight,
                NameAcross = plan.TitleAcross, Dock = new Box(left, dockTop, content, dockH), LineH = lineH, LineGap = lineGap, PlaySize = play,
                LyricsType = (shape == PictureShape.Wide ? plan.LyricsBesideVideo : plan.Lyrics).At(u),
            };
            return upright ? Stacked(in layout, plan, cellTop, dockTop, titleH, content, full)
                 : SideBySide(in layout, plan, cellTop, dockTop - Air(plan.DockGap), titleH, Air(plan.TitleGap), content, full);
        }

        /// <summary>The landscape arrangement: the picture on its title at the left, the panel at the right, over the controls.</summary>
        static Layout SideBySide(in Layout l, StagePlan plan, float cellTop, float titleFoot, float titleH, float titleGap, float content, Box full)
        {
            float u = l.U, left = l.Left;
            float titleTop = titleFoot - titleH, cellFoot = MathF.Max(cellTop + LeastPicture, titleTop - titleGap), cellH = cellFoot - cellTop;
            bool wide = l.Shape == PictureShape.Wide;
            float column = !l.Panelled ? content : (wide ? VideoColumn : plan.PictureColumn) * u;
            float panelX = left + column + (wide ? VideoGap : ColumnGap) * u;
            bool centred = plan.Centred && !l.Panelled && l.Shape == PictureShape.Square;
            Box picture, subject;
            switch (l.Shape)
            {
                case PictureShape.Wide:
                {
                    float fw = MathF.Min(column, cellH * VideoRatio), fh = fw / VideoRatio;
                    picture = subject = new Box(left, cellFoot - fh, fw, fh);
                    break;
                }
                case PictureShape.Full:
                    picture = full;
                    subject = l.Panelled ? new Box(left, cellTop, column, cellH) : new Box(0f, cellTop, l.W, cellH);
                    break;
                default:
                {
                    float s = MathF.Floor(MathF.Min(column, cellH));
                    picture = subject = new Box(centred ? left + (content - s) / 2f : left, cellFoot - s, s, s);
                    break;
                }
            }
            float titleW = plan.TitleAcross || centred ? content : l.Panelled ? column : l.Shape == PictureShape.Full ? FullTitleUnits * u : content;
            return l with
            {
                Picture = picture, Subject = subject,
                Title = new Box(left, titleTop, titleW, titleH), TitleStands = TitleStand.Foot, TitleCentred = centred,
                Panel = l.Panelled ? new Box(panelX, cellTop, l.Right - panelX, (plan.TitleAcross ? cellFoot : titleFoot) - cellTop) : default,
            };
        }

        /// <summary>The upright arrangement: with a panel a small picture beside its title (a video and a full picture above it), the panel's words
        /// and the panel under them; without one the picture has the height.</summary>
        static Layout Stacked(in Layout l, StagePlan plan, float cellTop, float dockTop, float titleH, float content, Box full)
        {
            float u = l.U, left = l.Left, over = UprightTitleOver * u, foot = dockTop - plan.DockGap * u;
            if (!l.Panelled)
            {
                float wordsTop = foot - l.B, titleTop = wordsTop - UprightWordsGap * u - titleH;
                float cellH = MathF.Max(LeastPicture, titleTop - over - cellTop), s = MathF.Floor(MathF.Min(content, cellH));
                bool centred = plan.Centred && l.Shape == PictureShape.Square;
                var square = new Box(centred ? left + (content - s) / 2f : left, cellTop + (cellH - s) / 2f, s, s);
                return l with
                {
                    Picture = l.Shape == PictureShape.Square ? square : full,
                    Subject = l.Shape == PictureShape.Square ? square : new Box(0f, cellTop, l.W, cellH),
                    Title = new Box(left, titleTop, content, titleH), TitleStands = TitleStand.Foot, TitleCentred = centred,
                    PanelWordsTop = wordsTop,
                };
            }
            Box picture, subject, title;
            float rowFoot;
            var stands = TitleStand.Foot;
            if (l.Shape == PictureShape.Square && !plan.TitleAcross)
            {
                float s = MathF.Floor(MathF.Min(UprightPicture * u, content / 2f)), x = left + s + UprightTitleGap * u + UprightTitleGapDip;
                picture = subject = new Box(left, cellTop, s, s);
                title = new Box(x, cellTop, MathF.Max(1f, l.Right - x), s);
                stands = TitleStand.Middle;
                rowFoot = cellTop + s;
            }
            else
            {
                float row = (l.Shape == PictureShape.Wide ? UprightVideoRow : l.Shape == PictureShape.Full ? UprightFullRow : UprightPicture) * u;
                float fw = l.Shape == PictureShape.Wide ? MathF.Min(content, row * VideoRatio) : row;
                subject = l.Shape switch
                {
                    PictureShape.Wide => new Box(left, cellTop, fw, fw / VideoRatio),
                    PictureShape.Full => new Box(0f, cellTop, l.W, row),
                    _ => new Box(left, cellTop, row, row),
                };
                picture = l.Shape == PictureShape.Full ? full : subject;
                title = new Box(left, subject.Bottom + over, content, titleH);
                rowFoot = title.Bottom;
            }
            float words = rowFoot + UprightWordsGap * u, panelTop = words + l.B + UprightPanelGap * u;
            return l with
            {
                Picture = picture, Subject = subject, Title = title, TitleStands = stands, TitleCentred = false,
                PanelWordsTop = words,
                Panel = new Box(left, panelTop, content, MathF.Max(1f, foot - panelTop)),
            };
        }
    }

    /// <summary>The ring drawn around a round cover (a spectrum style, and the Ring visualizer).</summary>
    public static class Ring
    {
        /// <summary>The ring's whole box over the cover's edge.</summary>
        public const float BoxRatio = 1.6875f;

        /// <summary>The ring for a cover of edge <paramref name="cover"/>: its radius, a tick's width, a tick's length at rest and what the
        /// loudest band adds to it.</summary>
        public static (float Radius, float Width, float Len0, float Gain) Metrics(float cover)
            => (0.725f * cover, MathF.Max(2f, 0.0125f * cover), 0.019f * cover, 0.12f * cover);
    }
}
