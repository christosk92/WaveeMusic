// ── Themes/Common/CommonMixLessonPanels.cs — the Learn Mix chapters' panels: the songs, the overlap, the presets (#48 Mix) ────────────
//
//   songs     ┌ Tempo · BPM ⓘ ───────────┐ ┌ Key · Camelot ⓘ ─────────┐ ┌ the Camelot wheel ┐   the tempo's beats over four seconds, Sunrise's
//             │ ● Night Drive   [124 BPM] │ │ ● Night Drive  A minor 8A │ │  24 wedges, B out,  │   −/+, the relation by the app's own rules; the
//             │ ▏ ▏ ▏ ▏ ▏ ▏ ▏ ▏ ▏          │ │ ● Sunrise ⚠  C major  8B  │ │  A in; a click sets │   keys with their names and relation; the wheel
//             │ ● Sunrise ⚠ − [128 BPM] + │ │ …                         │ │  Sunrise's key      │
//   overlap   ┌ Overlap − 7.7 s · 16 beats + ┐ ┌ Longer ┐ ┌ Shorter ┐ ┌ Seconds and beats ┐
//   presets   ┌ Presets: the chips, the sentence ┐ ┌ the editor's ingredient rows, its Beatmatching toggle ┐
//
// Each in the calling theme's look (Themes/Common/CommonMixLesson.cs).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Render;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using L = Wavee.Themes.Common.CommonMixLessonRules;

namespace Wavee.Themes.Common;

public static class CommonMixLessonPanels
{
    static ColorF Hue(uint argb) => R.Ink.DataDot(argb);
    static ColorF Mul(ColorF c, float a) => c with { A = c.A * a };
    static CornerRadius4 Round(float d, MixLessonLook look) => CornerRadius4.All(look.Square ?? d / 2f);

    /// <summary>A verdict's ink: it blends (success), it works with care (the accent), it clashes (the critical ink).</summary>
    public static ColorF ToneInk(MixLessonTone tone, MixLessonLook look) => tone switch
    {
        MixLessonTone.Good => look.Success, MixLessonTone.Care => look.Accent, _ => look.Critical,
    };

    internal static BoxEl Card(string key, MixLessonLook look, params Element[] kids) => new()
    {
        Key = key, Direction = 1, Gap = L.CardInnerGap, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true, Padding = new Edges4(L.CardPadX, L.CardPadY, L.CardPadX, L.CardPadY),
        Corners = CornerRadius4.All(look.PlaneCorner), Fill = look.PanelCard, BorderColor = look.PanelStroke ?? ColorF.Transparent, BorderWidth = look.PanelStroke is null ? 0f : 1f,
        Children = kids,
    };

    static Element Dot(uint hue, MixLessonLook look) => new BoxEl { Width = L.RowDot, Height = L.RowDot, Shrink = 0f, Corners = Round(L.RowDot, look), Fill = Hue(hue) };

    static Element Pill(string text, MixLessonLook look, ColorF? fill = null, ColorF? ink = null, float minWidth = 0f) => new BoxEl
    {
        Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Shrink = 0f, MinWidth = minWidth > 0f ? minWidth : float.NaN,
        Padding = new Edges4(L.PillPadX, L.PillPadY, L.PillPadX, L.PillPadY), Corners = CornerRadius4.All(look.Square ?? L.PillPadX * 0.75f), Fill = fill ?? look.Pill,
        BrushTransitionMs = L.BrushMs,
        Children = [look.Strong(text) with { Color = ink ?? Tok.TextPrimary, MaxLines = 1 }],
    };

    static Element Warn(bool on, string tip, MixLessonLook look) => on
        ? ToolTip.Wrap(new BoxEl { Shrink = 0f, Children = [Ui.Icon(Icons.Warning, L.RowDot * 2f, look.Critical)] }, tip)
        : new BoxEl { Width = 0f, Shrink = 0f };

    /// <summary>A row of beat ticks over four seconds, each placed by its share of the row's <paramref name="w"/>; a tempo change glides them.</summary>
    static Element Ticks(string key, float[] at, uint hue, MixLessonLook look, float w)
    {
        var kids = new Element[at.Length];
        for (int i = 0; i < at.Length; i++)
            kids[i] = new BoxEl
            {
                Key = key + ":" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Stretch,
                Width = L.TickWidth, Margin = new Edges4(at[i] * MathF.Max(0f, w - L.TickWidth), 0f, 0f, 0f), Fill = Hue(hue), Corners = CornerRadius4.All(L.TickWidth / 2f),
                Layout = new LayoutTransition(TransitionChannels.Position, TransitionDynamics.Tween(L.HandleMs, Easing.FluentDecelerate)),
            };
        return new BoxEl
        {
            Key = key, Height = L.TickHeight, Shrink = 0f, ZStack = true, MinWidth = 0f, Corners = CornerRadius4.All(look.Square ?? L.TickWidth), Fill = look.Well,
            ClipToBounds = true, Children = kids,
        };
    }

    // ── the songs ────────────────────────────────────────────────────────────────────────────────────────────────────

    public static Element Songs(MixLessonSongsPanel s, MixLessonLook look, float width)
    {
        // Each card's inner width (the two cards share what the wheel leaves): the ticks are placed in it.
        // The wheel's column keeps its share of a narrow stage (the cards' words need the room more than the wheel needs its size).
        float wheelCol = MathF.Min(L.WheelColumn, width * L.WheelShare);
        float inner = MathF.Max(1f, (width - wheelCol - 2f * L.CardGap) / 2f - 2f * L.CardPadX);
        Element TitleRow(string title, Action open, string name) => new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = L.ChipRowGap, MinWidth = 0f,
            Children = [look.Meta(title) with { MaxLines = 1, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis }, look.Glyph("mix:lesson:info:" + name, Icons.Info, open, name == "tempo" ? s.TempoInfoLabel : s.KeyInfoLabel)],
        };
        BoxEl Row(params Element[] kids) => new() { Direction = 0, AlignItems = FlexAlign.Center, Gap = L.ChipRowGap, MinWidth = 0f, Children = kids };
        Element Name(string n) => look.PlaneName(n) with { Color = Tok.TextPrimary, MaxLines = 1, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis };
        Element Spacer() => new BoxEl { Grow = 1f, MinWidth = 0f };

        var tempo = Card("mix:lesson:songs:tempo", look,
            TitleRow(s.TempoTitle, s.OpenTempo, "tempo"),
            Row(Dot(s.HueA, look), Name(s.SongA), Spacer(), Pill(s.BpmA, look)),
            Ticks("mix:lesson:songs:ticks-a", s.TicksA, s.HueA, look, inner),
            Row(Dot(s.HueB, look), Name(s.SongB), Spacer(), Warn(s.TempoWarn, s.TempoWarnTip, look),
                look.SquareButton("mix:lesson:songs:slower", Icons.Remove, s.Slower, s.SlowerLabel, true),
                Pill(s.BpmB, look, minWidth: L.PillMin) with { Key = "mix:lesson:songs:bpm-b" },
                look.SquareButton("mix:lesson:songs:faster", Icons.Add, s.Faster, s.FasterLabel, true)),
            Ticks("mix:lesson:songs:ticks-b", s.TicksB, s.HueB, look, inner),
            look.Strong(s.TempoVerdict) with { Key = "mix:lesson:songs:tempo-verdict", Color = ToneInk(s.TempoTone, look), Wrap = TextWrap.Wrap, BrushTransitionMs = L.BrushMs },
            look.Caption(s.TempoBody) with { Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f }) with { Grow = 1f, Basis = 0f };
        var key = Card("mix:lesson:songs:key", look,
            TitleRow(s.KeyTitle, s.OpenKey, "key"),
            Row(Dot(s.HueA, look), Name(s.SongA), Spacer(), look.Meta(s.KeyNameA) with { MaxLines = 1, Shrink = 0f },
                Pill(s.KeyA, look, Hue(s.HueA), Tok.TextOnAccentPrimary)),
            Row(Dot(s.HueB, look), Name(s.SongB), Spacer(), Warn(s.KeyWarn, s.KeyWarnTip, look), look.Meta(s.KeyNameB) with { Key = "mix:lesson:songs:key-name-b", MaxLines = 1, Shrink = 0f },
                Pill(s.KeyB, look, Hue(s.HueB), Tok.TextOnAccentPrimary) with { Key = "mix:lesson:songs:key-b" }),
            look.Caption(s.KeyExplain) with { Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f },
            look.Strong(s.KeyVerdict) with { Key = "mix:lesson:songs:key-verdict", Color = ToneInk(s.KeyTone, look), Wrap = TextWrap.Wrap, BrushTransitionMs = L.BrushMs },
            look.Caption(s.KeyBody) with { Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f }) with { Grow = 1f, Basis = 0f };
        var wheel = Card("mix:lesson:songs:wheel", look, CommonMixWheel.Create(s, look, MathF.Min(L.WheelSize, wheelCol - 2f * L.WheelPad))) with
        {
            Width = wheelCol, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Padding = Edges4.All(L.WheelPad),
        };
        return new BoxEl { Key = "mix:lesson:songs", Direction = 0, Gap = L.CardGap, Grow = 1f, MinHeight = 0f, MinWidth = 0f, Children = [tempo, key, wheel] };
    }

    // ── the overlap ──────────────────────────────────────────────────────────────────────────────────────────────────

    public static Element Overlap(MixLessonOverlapPanel o, MixLessonLook look, float width)
    {
        var control = Card("mix:lesson:overlap:control", look,
            new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = L.OverlapGap, MinWidth = 0f,
                Children =
                [
                    look.Body(o.Label) with { Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f },
                    look.SquareButton("mix:lesson:overlap:less", Icons.Remove, o.Less, o.LessLabel, o.CanLess),
                    new BoxEl
                    {
                        MinWidth = L.OverlapValue, Shrink = 0f, Direction = 0, Justify = FlexJustify.Center,
                        Children = [look.Big(o.Value) with { Key = "mix:lesson:overlap:value", MaxLines = 1 }],
                    },
                    look.SquareButton("mix:lesson:overlap:more", Icons.Add, o.More, o.MoreLabel, o.CanMore),
                ],
            },
            look.Caption(o.Hint) with { Key = "mix:lesson:overlap:hint", Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f }) with
        {
            Width = MathF.Min(L.OverlapColumn, width * L.OverlapShare), Shrink = 0f, Justify = FlexJustify.Center,
        };
        var kids = new List<Element>(4) { control };
        for (int i = 0; i < o.Cards.Length; i++)
        {
            var c = o.Cards[i];
            kids.Add(Card("mix:lesson:overlap:card:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), look,
                look.Strong(c.Title) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                look.Caption(c.Body) with { Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f }) with { Grow = 1f, Basis = 0f });
        }
        return new BoxEl { Key = "mix:lesson:overlap", Direction = 0, Gap = L.CardGap, Grow = 1f, MinHeight = 0f, MinWidth = 0f, Children = kids.ToArray() };
    }

    // ── the presets ──────────────────────────────────────────────────────────────────────────────────────────────────

    public static Element Presets(MixLessonPresetsPanel p, MixLessonLook look)
    {
        var chips = new Element[p.Chips.Length];
        for (int i = 0; i < chips.Length; i++) chips[i] = look.Chip(p.Chips[i].Key, p.Chips[i].Label, p.Chips[i].On, p.Chips[i].Pick);
        var left = Card("mix:lesson:presets:chips", look,
            look.Meta(p.Title) with { MaxLines = 1 },
            new BoxEl { Direction = 0, Wrap = true, Gap = L.ChipRowGap, MinWidth = 0f, Children = chips },
            look.Body(p.Sentence) with { Key = "mix:lesson:presets:sentence", Color = Tok.TextPrimary, Wrap = TextWrap.Wrap, MinWidth = 0f }) with { Grow = 1f, Basis = 0f };
        var rows = new List<Element>(p.Rows.Length * 2 + 1);
        foreach (var r in p.Rows)
        {
            rows.Add(new BoxEl
            {
                Key = r.Key, Direction = 0, AlignItems = FlexAlign.Center, Gap = L.CardInnerGap, Height = L.RowHeight, Shrink = 0f, MinWidth = 0f,
                Children =
                [
                    Dot(r.Hue, look),
                    look.Body(r.Name) with { Color = Tok.TextPrimary, Width = L.RowName, Shrink = 0f, MaxLines = 1 },
                    look.Meta(r.Layer) with { Grow = 1f, Basis = 0f, Shrink = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                    look.Body(r.Value) with { Key = r.Key + ":value", Color = Tok.TextPrimary, MaxLines = 1, Shrink = 0f },
                ],
            });
            rows.Add(new BoxEl { Height = 1f, Shrink = 0f, Fill = look.Rule });
        }
        var bm = p.SetBeatmatch;
        rows.Add(new BoxEl
        {
            Key = "mix:lesson:row:beatmatch", Direction = 0, AlignItems = FlexAlign.Center, Gap = L.CardInnerGap, Height = L.LastRowHeight, Shrink = 0f, MinWidth = 0f,
            Children =
            [
                Dot(p.HueTempo, look),
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                    Children =
                    [
                        look.Body(p.BeatmatchLabel) with { Color = Tok.TextPrimary, MaxLines = 1 },
                        look.Meta(p.BeatmatchNote) with { Key = "mix:lesson:row:beatmatch:note", MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                    ],
                },
                look.Toggle("mix:lesson:row:beatmatch:toggle", p.Beatmatched, bm),
            ],
        });
        var right = Card("mix:lesson:presets:rows", look, rows.ToArray()) with { Grow = 1f, Basis = 0f, Gap = 0f, Padding = new Edges4(L.RowPadX, L.RowPadY, L.RowPadX, L.RowPadY) };
        return new BoxEl { Key = "mix:lesson:presets", Direction = 0, Gap = L.CardGap, Grow = 1f, MinHeight = 0f, MinWidth = 0f, Children = [left, right] };
    }
}

/// <summary>The Camelot wheel: 24 wedges (B outside, A inside), each the relation's tone against Night Drive, Night Drive's and Sunrise's in
/// their hues; a press picks the wedge under it.</summary>
internal static class CommonMixWheel
{
    const int ArcSteps = 8;

    static void Wedge(PathBuilder b, float c, float r1, float r2, float a0, float a1)
    {
        for (int i = 0; i <= ArcSteps; i++)
        {
            float a = a0 + (a1 - a0) * i / ArcSteps;
            float x = c + r2 * MathF.Sin(a), y = c - r2 * MathF.Cos(a);
            if (i == 0) b.MoveTo(x, y); else b.LineTo(x, y);
        }
        for (int i = ArcSteps; i >= 0; i--)
        {
            float a = a0 + (a1 - a0) * i / ArcSteps;
            b.LineTo(c + r1 * MathF.Sin(a), c - r1 * MathF.Cos(a));
        }
        b.Close();
    }

    public static Element Create(MixLessonSongsPanel s, MixLessonLook look, float size)
    {
        float k = size / L.WheelBox, c = size / 2f;
        var kids = new List<Element>(32);
        // One path per fill (Night Drive's, Sunrise's, the blends, the careful ones, the clashes), each wedge a closed sub-path, and one
        // outline over all; Sunrise's wedge is outlined in the primary ink.
        var groups = new PathBuilder[5];
        for (int g = 0; g < groups.Length; g++) groups[g] = new PathBuilder();
        var edges = new PathBuilder();
        var chosen = new PathBuilder();
        var labels = new List<Element>(24);
        foreach (var wd in s.Wedges)
        {
            var (n, major) = MixTempoKey.Split(wd.Camelot);
            float r2 = (major ? L.WheelOuter : L.WheelInner) * k, r1 = (major ? L.WheelMid : L.WheelCore) * k;
            float a0 = ((n - 1) - 0.5f) / 12f * 2f * MathF.PI + L.WedgeGap, a1 = (n - 0.5f) / 12f * 2f * MathF.PI - L.WedgeGap;
            int g = wd.IsA ? 0 : wd.IsB ? 1 : wd.Tone switch { MixLessonTone.Good => 2, MixLessonTone.Care => 3, _ => 4 };
            Wedge(groups[g], c, r1, r2, a0, a1);
            Wedge(wd.IsB ? chosen : edges, c, r1, r2, a0, a1);
            float am = (n - 1) / 12f * 2f * MathF.PI, rm = (r1 + r2) / 2f;
            labels.Add(new BoxEl
            {
                JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Width = L.SquareSize, Height = L.TickHeight, Direction = 0, Justify = FlexJustify.Center,
                AlignItems = FlexAlign.Center, Margin = new Edges4(c + rm * MathF.Sin(am) - L.SquareSize / 2f, c - rm * MathF.Cos(am) - L.TickHeight / 2f, 0f, 0f), HitTestVisible = false,
                Children = [new TextEl(wd.Label) { Size = L.WedgeLabel, Weight = 600, Color = wd.IsA || wd.IsB ? Tok.TextOnAccentPrimary : Tok.TextPrimary, MaxLines = 1 }],
            });
        }
        ColorF[] fills =
        [
            R.Ink.DataDot(s.HueA), R.Ink.DataDot(s.HueB), look.Success with { A = look.Success.A * L.WedgeTint }, look.Accent with { A = look.Accent.A * L.WedgeTint },
            Tok.TextPrimary with { A = L.WedgeClash },
        ];
        string[] names = ["a", "b", "good", "care", "clash"];
        for (int g = 0; g < groups.Length; g++)
            kids.Add(new PathEl { Key = "mix:lesson:wheel:" + names[g], Geometry = groups[g].Finish(PathContentEpoch.Mint(), FillRule.NonZero), Width = size, Height = size, Fill = fills[g] });
        kids.Add(new PathEl { Key = "mix:lesson:wheel:edges", Geometry = edges.Finish(PathContentEpoch.Mint(), FillRule.NonZero), Width = size, Height = size,
            StrokeColor = look.PanelCard, Stroke = new StrokeStyle(L.WedgeStroke) });
        kids.Add(new PathEl { Key = "mix:lesson:wheel:chosen", Geometry = chosen.Finish(PathContentEpoch.Mint(), FillRule.NonZero), Width = size, Height = size,
            StrokeColor = Tok.TextPrimary, Stroke = new StrokeStyle(L.WedgeStroke) });
        kids.AddRange(labels);
        kids.Add(new BoxEl
        {
            JustifySelf = FlexAlign.Center, AlignSelf = FlexAlign.Center, Direction = 1, AlignItems = FlexAlign.Center, HitTestVisible = false,
            Children = [look.Ruler(s.WheelInner1) with { MaxLines = 1 }, look.Ruler(s.WheelInner2) with { MaxLines = 1 }],
        });
        var pick = s.PickKey;
        return new BoxEl
        {
            Key = "mix:lesson:wheel", Width = size, Height = size, Shrink = 0f, ZStack = true, Cursor = CursorId.Hand,
            Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
            OnPointerDown = pt =>
            {
                float dx = pt.X - c, dy = pt.Y - c, r = MathF.Sqrt(dx * dx + dy * dy) / k;
                bool major;
                if (r >= L.WheelMid && r <= L.WheelOuter) major = true;
                else if (r >= L.WheelCore && r <= L.WheelInner) major = false;
                else return;
                float a = MathF.Atan2(dx, -dy);
                if (a < 0f) a += 2f * MathF.PI;
                int n = (int)MathF.Floor(a / (2f * MathF.PI) * 12f + 0.5f) % 12 + 1;
                pick(MixTempoKey.Camelot(n, major));
            },
            Children = kids.ToArray(),
        };
    }
}
