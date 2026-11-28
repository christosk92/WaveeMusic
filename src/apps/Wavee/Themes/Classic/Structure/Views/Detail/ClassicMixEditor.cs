// ── Themes/Classic/Structure/Views/Detail/ClassicMixEditor.cs — Classic's transition editor and chips (#48 Mix, owner 2026-11-26, 11-28) ──────
//
// THE EDITOR. Classic's idiom, in the right panel under Classic's own panel header (the title in the rail header's voice, Learn, expand, close),
// and the same parts full-page (one centred column):
//
//   ┌ the pair ───────────────────────┐   one card: OUT (art, "OUT · at 3:49.7", title, artist, tempo and key pills) ↓ IN ("IN · from 0:00.0"),
//   │ OUT · at 3:49.7  title   104 BPM│   then the compatibility line: a caution banner (⚠, the words, ⓘ) when the pair warns, else the quiet
//   │ ↓                               │   line; ⓘ opens what tempo and key mean (shown only while the host wires it)
//   │ IN · from 0:00.0 title    73 BPM│
//   │ ⚠ 104 → 73 BPM — tempos …     ⓘ │
//   └─────────────────────────────────┘
//   the timeline (Hear it over its bottom-right corner), then Overlap   (−) 5.0 s · 9 beats (+)
//   Presets: a grid of tiles (each preset's two curves, the outgoing song's hue and the incoming's), More last (the internal thirteen); under it
//            one card: "Auto chose Fade." and the preset's sentence
//   Ingredients [Custom] [use the preset's own styles]: one card of rows (the layer's dot, the name, what plays, a chevron; each opens its
//            menu), Beatmatching a switch row with why it is unavailable; "Each ingredient is one layer of the mix." · Learn Mix
//   the foot (sticky, under a hairline): Save's prompt, the save line and Retry, then Undo · Redo · Reset to auto ········· Save
//
// THE CHIP. Between two rows of a mixed playlist, on a hairline connector from the row's artwork to the next one's: the stock toggle's off plate
// (Classic's control layer, its hairline) at caption size, its glyph on the connector; the accent plate with a pencil while its editor is open.

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Render;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using E = Wavee.Themes.Classic.ClassicMixEditorRules;

namespace Wavee.Themes.Classic;

internal static class ClassicMixEditor
{
    /// <summary>The registered template of <see cref="ViewKeys.MixEditor"/>.</summary>
    public static Element Template(MixEditorProps p, in ViewContext ctx)
    {
        var window = ctx.Tier().Window;
        // The Mix lesson's editor: the same editor in its teaching mode (its head and the timeline's layer view; the guide holds the rest).
        if (p.Teach is { } teach) return CommonMixTeach.Editor(p, teach, E.TeachLook(window, ctx.Tier().Content), E.Teach(ctx.Tier().Content));
        float target = E.TargetFor(window);
        bool page = p.Expanded;
        var rows = new List<Element>(5);
        if (p.Presets.IsDefaultOrEmpty)
            rows.Add(Caption(p.Compat) with { Key = "mix:ed:compat", Color = Tok.TextSecondary, Wrap = TextWrap.Wrap });
        else
        {
            rows.Add(Pair(p, target));
            rows.Add(Timeline(p, window, page, target));
            rows.Add(Presets(p, page));
            rows.Add(Ingredients(p, target));
        }
        float pad = page ? E.PagePad : E.Pad;
        var body = new BoxEl
        {
            Key = "mix:ed:body", Direction = 1, Gap = E.SectionGap, MinWidth = 0f, Padding = new Edges4(pad, 0f, pad, pad), Children = rows.ToArray(),
        };
        return new BoxEl
        {
            Key = E.Key, Direction = 1, Grow = 1f, MinHeight = 0f, MinWidth = 0f,
            Children =
            [
                Column(Head(p, target, page, pad), page, pad),
                ScrollView(Column(body, page, pad)) with { Key = "mix:ed:scroll", Grow = 1f, MinHeight = 0f },
                new BoxEl { Key = "mix:ed:rule", Height = E.Stroke, Shrink = 0f, Fill = Tok.StrokeDividerDefault },
                Column(Foot(p, target, pad), page, pad),
            ],
        };
    }

    /// <summary>Full-page, each band (the head, the body, the foot) is one column at a reading width, centred: the panel's parts, not stretched
    /// across the page.</summary>
    static Element Column(BoxEl band, bool page, float pad) => !page ? band : new BoxEl
    {
        Direction = 0, Justify = FlexJustify.Center, MinWidth = 0f, Shrink = 0f,
        Children = [band with { Grow = 1f, Shrink = 1f, MaxWidth = E.PageColumn + 2f * pad }],
    };

    /// <summary>The head in Classic's panel header form: the title, Learn ("?"), expand or collapse, close.</summary>
    static BoxEl Head(MixEditorProps p, float target, bool page, float pad)
    {
        var kids = new List<Element>(4)
        {
            R.Type.RailHeader(p.Title) with { Key = "mix:ed:title", Grow = 1f, MinWidth = 0f, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
        };
        if (p.Learn is { } learn) kids.Add(ToolTip.Wrap(Controls.IconAction(Icons.Help, learn, size: target) with { Key = "mix:ed:learn" }, p.LearnLabel));
        kids.Add(ToolTip.Wrap(Controls.IconAction(page ? Icons.BackToWindow : Icons.FullScreen, p.ToggleExpand, size: target) with { Key = "mix:ed:expand" }, p.ExpandLabel));
        kids.Add(ToolTip.Wrap(Controls.IconAction(Icons.ChromeClose, p.Close, size: target) with { Key = "mix:ed:close" }, p.CloseLabel));
        return new BoxEl
        {
            Key = "mix:ed:head", Direction = 0, AlignItems = FlexAlign.Center, MinHeight = E.HeadH, Shrink = 0f, MinWidth = 0f, Gap = E.LineGap,
            Padding = new Edges4(pad, 0f, E.RowGap, 0f),
            Children = kids.ToArray(),
        };
    }

    // ══ THE PAIR ═════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>One card: the outgoing song, an arrow, the incoming one, then the compatibility line.</summary>
    static Element Pair(MixEditorProps p, float target)
    {
        var read = p.Readout;
        var kids = new List<Element>(5)
        {
            Song(p.A, "mix:ed:a", Prop.Of(() => Strings.Mix.Editor.OutAt(read().OutClock ?? ""))),
            new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Height = E.PairArrowH, Gap = E.RowGap, Padding = new Edges4(E.CardPad, 0f, E.CardPad, 0f),
                Children =
                [
                    new BoxEl
                    {
                        Width = E.PairArt, Shrink = 0f, AlignItems = FlexAlign.Center,
                        Children = [new PathEl { Geometry = Arrow, Width = E.ArrowW, Height = E.ArrowH, ViewBoxW = E.ArrowW, ViewBoxH = E.ArrowH, StrokeColor = Tok.TextTertiary, Stroke = new StrokeStyle(E.GlyphStroke) }],
                    },
                    new BoxEl { Height = E.Stroke, Grow = 1f, Fill = Tok.StrokeDividerDefault },
                ],
            },
            Song(p.B, "mix:ed:b", Prop.Of(() => Strings.Mix.Editor.InFrom(read().InClock ?? ""))),
        };
        if (p.Compat.Length > 0) { kids.Add(Hairline()); kids.Add(Compat(p, target)); }
        return new BoxEl
        {
            Key = "mix:ed:pair", Direction = 1, MinWidth = 0f, Corners = Radii.CardAll, ClipToBounds = true,
            Fill = Tok.FillCardDefault, BorderColor = Tok.StrokeCardDefault, BorderWidth = E.Stroke,
            Children = kids.ToArray(),
        };
    }

    static readonly PathData Arrow = PathDataParser.Parse("M6 1v11M2 8l4 4 4-4", PathContentEpoch.Mint());

    /// <summary>One song: its cover, its point ("OUT · at 3:49.7", live), title and artists, its tempo (the caution ink when the two are far apart)
    /// and key.</summary>
    static Element Song(MixTrackFacts t, string key, Prop<string> at)
    {
        var pills = new List<Element>(2);
        if (t.Tempo.Length > 0) pills.Add(Pill(t.Tempo, t.TempoApart ? Tok.SystemFillCaution : Tok.TextSecondary) with { Key = key + ":tempo" });
        if (t.Key.Length > 0) pills.Add(Pill(t.Key, Tok.TextSecondary) with { Key = key + ":key" });
        return new BoxEl
        {
            Key = key, Direction = 0, AlignItems = FlexAlign.Center, Gap = E.CardRowGap, MinWidth = 0f, Padding = new Edges4(E.CardPad, E.CardPadY, E.CardPad, E.CardPadY),
            Children =
            [
                Controls.Artwork(t.CoverUrl, E.PairArt, E.PairArt, Radii.Control),
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
                    Children =
                    [
                        R.Type.Eyebrow("") with { Key = key + ":at", Text = at, Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                        BodyStrong(t.Title) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                        Caption(t.Artist) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                    ],
                },
                new BoxEl { Direction = 1, AlignItems = FlexAlign.End, Gap = E.PillGap, Shrink = 0f, Children = pills.ToArray() },
            ],
        };
    }

    static BoxEl Pill(string text, ColorF ink) => new()
    {
        Shrink = 0f, Padding = new Edges4(E.PillPadX, E.PillPadY, E.PillPadX, E.PillPadY), Corners = Radii.ControlAll, Fill = Tok.FillControlAltSecondary,
        BorderColor = Tok.StrokeCardDefault, BorderWidth = E.Stroke,
        Children = [R.Type.Eyebrow(text) with { Color = ink, MaxLines = 1 }],
    };

    /// <summary>The compatibility line under the songs: the caution banner when the pair warns (⚠, the words), else the quiet line; ⓘ at its end
    /// while the host wires what tempo and key mean.</summary>
    static Element Compat(MixEditorProps p, float target)
    {
        bool warn = p.CompatWarning;
        var kids = new List<Element>(3);
        if (warn) kids.Add(new BoxEl { Shrink = 0f, Padding = new Edges4(0f, E.BannerGlyphTop, 0f, 0f), Children = [Icon(Icons.Warning, E.BannerGlyph, Tok.SystemFillCaution)] });
        kids.Add(R.Type.DenseMeta(p.Compat) with
        {
            Key = "mix:ed:compat", Color = warn ? Tok.TextPrimary : Tok.TextSecondary, Wrap = TextWrap.Wrap, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
        });
        if (p.TempoKeyInfo is { } info)
        {
            string name = Loc.Get(Strings.Mix.Editor.TempoKeyInfo);
            kids.Add(ToolTip.Wrap(Controls.IconAction(Icons.Info, info, size: target) with { Key = "mix:ed:compat:info" }, name));
        }
        return new BoxEl
        {
            Key = "mix:ed:compat:line", Direction = 0, AlignItems = FlexAlign.Start, Gap = E.RowGap, MinWidth = 0f,
            Padding = new Edges4(E.CardPad, E.CardPadY, E.CardPad, E.CardPadY),
            Fill = warn ? Tok.SystemFillCautionBackground : ColorF.Transparent,
            Children = kids.ToArray(),
        };
    }

    // ══ THE TIMELINE AND THE OVERLAP ═════════════════════════════════════════════════════════════════════════════════

    /// <summary>The timeline with Hear it over its bottom-right corner, then the overlap stepper (read live: a drag moves it).</summary>
    static Element Timeline(MixEditorProps p, WidthTier window, bool page, float target)
    {
        var len = p.Length;
        var read = p.Readout;
        // On an opaque plate: the lane's waveform never shows through the control layer's translucent fill.
        var hear = new BoxEl
        {
            AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.End, Margin = Edges4.All(E.HearInset), Corners = Radii.ControlAll, Fill = Tok.FillSolidBase,
            Children =
            [
                Button.Create(p.PreviewLabel, p.TogglePreview, ButtonAppearance.Standard, glyph: p.Previewing ? Icons.Stop : Icons.Play,
                    isEnabled: p.PreviewAvailable) with { Key = "mix:ed:preview", MinHeight = target },
            ],
        };
        return new BoxEl
        {
            Key = "mix:ed:timeline", Direction = 1, Gap = E.InnerGap, MinWidth = 0f,
            Children =
            [
                new BoxEl
                {
                    Key = "mix:ed:timeline:stack", ZStack = true, MinWidth = 0f,
                    Children = [MixTimelineView.Create(p.Timeline, E.Look(window, page) with { CentreGap = E.TimelineGap }, overview: page), hear],
                },
                new BoxEl
                {
                    Key = "mix:ed:length", Direction = 0, AlignItems = FlexAlign.Center, Gap = E.CardRowGap, MinWidth = 0f,
                    Children =
                    [
                        Body(len.Label) with { MaxLines = 1, Wrap = TextWrap.NoWrap, Grow = 1f, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis },
                        Step(Icons.Remove, len.Less, len.CanLess, target) with { Key = "mix:ed:less" },
                        new BoxEl
                        {
                            MinWidth = E.StepperValue, Shrink = 0f, AlignItems = FlexAlign.Center,
                            Children = [BodyStrong("") with { Key = "mix:ed:length:value", Text = Prop.Of(() => read().Length), MaxLines = 1, FontFeatures = FontFeatures.TabularFigures }],
                        },
                        Step(Icons.Add, len.More, len.CanMore, target) with { Key = "mix:ed:more-length" },
                    ],
                },
            ],
        };
    }

    /// <summary>The overlap stepper's round button on Classic's control layer (its hairline).</summary>
    static BoxEl Step(string glyph, Action onClick, bool enabled, float target)
    {
        var s = IconButton.DefaultStyle;
        return IconButton.Create(glyph, onClick, s with
        {
            Size = target, CornerRadius = target * 0.5f, GlyphSize = E.StepGlyph,
            Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary, DisabledFill = Tok.FillControlDisabled,
        }, isEnabled: enabled) with
        {
            BorderColor = Tok.StrokeControlDefault, BorderWidth = E.Stroke, Cursor = CursorId.Hand, Shrink = 0f,
        };
    }

    // ══ THE PRESETS ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>"Presets", the tiles (More last, opening the internal thirteen), then the card that says what plays.</summary>
    static Element Presets(MixEditorProps p, bool page)
    {
        var tiles = new List<Element>(p.Presets.Length + 1);
        var pick = p.PickPreset;
        foreach (var c in p.Presets)
        {
            int id = c.Id;
            tiles.Add(Tile(c.Label, Glyph(id), c.On && !p.Custom, () => pick(id)) with { Key = "mix:ed:preset:" + id.ToString(CultureInfo.InvariantCulture) });
        }
        int internalOn = -1;
        foreach (var c in p.MorePresets) if (c.On) internalOn = c.Id;
        string more = Loc.Get(Strings.Mix.Editor.More);
        var moreGlyph = internalOn < 0 ? null : Glyph(internalOn);
        bool moreOn = p.MoreOn && !p.Custom;
        tiles.Add(MixChoiceMenu.Create("mix:ed:more", new MixMenuProps(p.MoreLabel, p.MorePresets, p.PickPreset, ButtonAppearance.Standard)
        {
            Face = toggle => Tile(more, moreGlyph, moreOn, toggle),
        }));
        int columns = page ? E.PageTileColumns : E.TileColumns;
        var tracks = new TrackSize[columns];
        for (int i = 0; i < columns; i++) tracks[i] = TrackSize.Star();
        return new BoxEl
        {
            Key = "mix:ed:presets:section", Direction = 1, Gap = E.InnerGap, MinWidth = 0f,
            Children =
            [
                SectionHead(p.PresetsLabel, "mix:ed:section", []),
                new GridEl { Key = "mix:ed:presets", Columns = tracks, ColGap = E.TileGap, RowGap = E.TileGap, RowHeight = E.TileH, Children = tiles.ToArray() },
                Sentence(p, internalOn),
            ],
        };
    }

    /// <summary>One preset tile: its two curves over its name; the accent plate while it plays.</summary>
    static BoxEl Tile(string label, PresetGlyph? glyph, bool on, Action pick)
    {
        var s = ToggleButton.DefaultStyle;
        Element art = glyph is null
            ? new BoxEl { Width = E.TileIconW, Height = E.TileIconH, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Children = [Icon(Icons.More, E.TileMoreGlyph, Tok.TextSecondary)] }
            : glyph.Draw();
        ColorF rest = on ? Tok.AccentDefault with { A = E.TileOnAlpha } : Tok.FillControlDefault;
        return new BoxEl
        {
            Direction = 1, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Gap = E.TileInnerGap, MinWidth = 0f, Height = E.TileH,
            Padding = new Edges4(E.TilePadX, 0f, E.TilePadX, 0f), Corners = Radii.ControlAll,
            Fill = rest, HoverFill = on ? Tok.AccentDefault with { A = E.TileOnHoverAlpha } : Tok.FillControlSecondary,
            PressedFill = on ? Tok.AccentDefault with { A = E.TileOnPressedAlpha } : Tok.FillControlTertiary,
            BorderColor = on ? Tok.AccentDefault : Tok.StrokeControlDefault, BorderWidth = E.Stroke, BrushTransitionMs = s.BrushTransitionMs,
            Role = AutomationRole.RadioButton, Focusable = true, Cursor = CursorId.Hand, OnClick = pick,
            Children =
            [
                art,
                Caption(label) with
                {
                    Weight = E.TileLabelWeight, Color = on ? Tok.AccentTextPrimary : Tok.TextPrimary, MaxLines = E.TileLabelLines, Wrap = TextWrap.Wrap,
                    Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f, TextAlign = TextAlign.Center,
                },
            ],
        };
    }

    /// <summary>What plays, in one card: "Auto chose Fade." (the accent) and the preset's sentence; "Custom." and what to do about it after an
    /// ingredient changed. Two lines reserved, so a shorter sentence never lifts what is under it.</summary>
    static Element Sentence(MixEditorProps p, int internalOn)
    {
        string head, body;
        if (p.Custom) { head = Loc.Get(Strings.Mix.Editor.Custom); body = Loc.Get(Strings.Mix.Editor.CustomBody); }
        else
        {
            head = p.State;
            if (head.Length == 0)
                foreach (var c in internalOn < 0 ? p.Presets : p.MorePresets) if (c.On) head = c.Label;
            body = p.Sentence;
        }
        var role = R.Type.DenseMeta("");
        TextSpan[] spans = head.Length == 0
            ? [new TextSpan(body, Color: Tok.TextSecondary)]
            : [new TextSpan(Strings.Mix.Editor.Lead(head) + " ", Weight: E.LeadWeight, Color: Tok.AccentTextPrimary), new TextSpan(body, Color: Tok.TextSecondary)];
        return new BoxEl
        {
            Key = "mix:ed:line", Direction = 0, MinWidth = 0f, MinHeight = E.LineLines * role.LineHeight + 2f * E.CardPadY,
            Padding = new Edges4(E.CardPad, E.CardPadY, E.CardPad, E.CardPadY), Corners = Radii.ControlAll, Fill = Tok.FillCardDefault,
            Children =
            [
                new SpanTextEl(spans)
                {
                    Key = "mix:ed:sentence", Size = role.Size, LineHeight = role.LineHeight, Weight = role.Weight, Wrap = TextWrap.Wrap,
                    Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
                },
            ],
        };
    }

    // ══ THE INGREDIENTS ══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>"Ingredients" (with "Custom" and the way back to the preset's own styles while custom), one card of rows each opening its menu,
    /// Beatmatching's switch row, and the foot line with Learn Mix.</summary>
    static Element Ingredients(MixEditorProps p, float target)
    {
        var card = new List<Element>(p.Ingredients.Length * 2 + 1);
        for (int i = 0; i < p.Ingredients.Length; i++)
        {
            card.Add(Ingredient(p.Ingredients[i], E.IngredientHue(i)));
            card.Add(Hairline());
        }
        card.Add(Beatmatch(p));
        Element[] tail = p.Custom ? [ClearCustom(p, target)] : [];
        var foot = new List<Element>(2)
        {
            Caption(Loc.Get(Strings.Mix.Editor.IngredientsNote)) with { Color = Tok.TextTertiary, Wrap = TextWrap.Wrap, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f },
        };
        if (p.Learn is { } learn)
            foot.Add(HyperlinkButton.Create(Loc.Get(Strings.Mix.Editor.LearnMix), learn) with { Key = "mix:ed:learn-link", MinHeight = target, Margin = new Edges4(0f, 0f, -E.LinkInset, 0f), Shrink = 0f });
        return new BoxEl
        {
            Key = "mix:ed:ingredients", Direction = 1, Gap = E.InnerGap, MinWidth = 0f,
            Children =
            [
                SectionHead(Loc.Get(Strings.Mix.Editor.Ingredients), "mix:ed:ingredients:head", tail, target),
                new BoxEl
                {
                    Key = "mix:ed:rows", Direction = 1, MinWidth = 0f, Corners = Radii.CardAll, ClipToBounds = true,
                    Fill = Tok.FillCardDefault, BorderColor = Tok.StrokeCardDefault, BorderWidth = E.Stroke, Children = card.ToArray(),
                },
                new BoxEl { Key = "mix:ed:ingredients:foot", Direction = 0, AlignItems = FlexAlign.Center, Gap = E.RowGap, MinWidth = 0f, Children = foot.ToArray() },
            ],
        };
    }

    /// <summary>The "Custom" pill on the section's head, and the way back: its ✕ clears every override (the preset's own styles again).</summary>
    static Element ClearCustom(MixEditorProps p, float target) => ToolTip.Wrap(new BoxEl
    {
        Key = "mix:ed:clear", Direction = 0, AlignItems = FlexAlign.Center, Gap = E.RowGap, MinHeight = target, Shrink = 0f,
        Padding = new Edges4(E.CardPad, 0f, E.RowPadEnd, 0f), Corners = Radii.ControlAll,
        Fill = Tok.FillControlAltSecondary, HoverFill = Tok.FillControlAltTertiary, PressedFill = Tok.FillControlAltSecondary,
        BorderColor = Tok.StrokeCardDefault, BorderWidth = E.Stroke,
        Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = p.ClearCustom,
        Children =
        [
            R.Type.Eyebrow(Loc.Get(Strings.Mix.Editor.Custom)) with { Key = "mix:ed:custom", Color = Tok.AccentTextPrimary, MaxLines = 1 },
            Icon(Icons.ChromeClose, E.ClearGlyph, Tok.TextSecondary),
        ],
    }, p.ClearCustomLabel);

    static BoxEl Hairline() => new() { Height = E.Stroke, Shrink = 0f, Fill = Tok.StrokeDividerDefault };

    static BoxEl Dot(ColorF hue) => new() { Width = E.Dot, Height = E.Dot, Shrink = 0f, Corners = Radii.Circle(E.Dot), Fill = hue };

    /// <summary>One ingredient row: the layer's dot, its name, what plays (the accent when it overrides the preset, quiet when nothing plays), the
    /// chevron; the row opens the ingredient's menu.</summary>
    static Element Ingredient(MixIngredientModel ing, ColorF hue)
    {
        int playing = -1;
        foreach (var c in ing.Choices) if (c.On) playing = c.Id;
        ColorF ink = ing.Overridden ? Tok.AccentTextPrimary : playing == 0 ? Tok.TextSecondary : Tok.TextPrimary;
        string name = ing.Label, value = ing.Value;
        return MixChoiceMenu.Create(ing.Key, new MixMenuProps(ing.Value, ing.Choices, ing.Pick, ButtonAppearance.Standard)
        {
            Face = toggle => new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = E.CardRowGap, Height = E.RowH, MinWidth = 0f, Padding = new Edges4(E.CardPad, 0f, E.RowPadEnd, 0f),
                Fill = ColorF.Transparent, HoverFill = Tok.FillSubtleSecondary, PressedFill = Tok.FillSubtleTertiary,
                Role = AutomationRole.ComboBox, Focusable = true, Cursor = CursorId.Hand, OnClick = toggle,
                Children =
                [
                    Dot(hue),
                    Body(name) with { MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
                    new BoxEl { Grow = 1f, MinWidth = 0f },
                    Body(value) with { Color = ink, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                    Icon(Icons.ChevronDownSmall, E.ChevronGlyph, Tok.TextSecondary),
                ],
            },
        });
    }

    /// <summary>Beatmatching as a switch row, with why it is unavailable under its name.</summary>
    static Element Beatmatch(MixEditorProps p)
    {
        bool can = p.BeatmatchAvailable;
        var words = new List<Element>(2) { Body(p.BeatmatchLabel) with { Color = can ? Tok.TextPrimary : Tok.TextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap } };
        if (p.BeatmatchReason.Length > 0)
            words.Add(Caption(p.BeatmatchReason) with { Key = "mix:ed:beatmatch:why", Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f });
        return new BoxEl
        {
            Key = "mix:ed:beatmatch:row", Direction = 0, AlignItems = FlexAlign.Center, Gap = E.CardRowGap, MinHeight = E.BeatRowH, MinWidth = 0f,
            Padding = new Edges4(E.CardPad, E.CardPadY, E.RowPadEnd, E.CardPadY),
            Children =
            [
                Dot(E.BeatmatchHue),
                new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Children = words.ToArray() },
                Embed.Comp(new BeatSwitchProps(p.Beatmatched, can, p.SetBeatmatch), static () => new BeatSwitch()) with { Key = "mix:ed:beatmatch" },
            ],
        };
    }

    /// <summary>A section's head: its name in Classic's eyebrow voice, then what the section says about itself (at the end), on one line that
    /// keeps the target's height whether that is there or not.</summary>
    static Element SectionHead(string label, string key, Element[] tail, float minHeight = 0f)
    {
        var kids = new List<Element>(tail.Length + 2)
        {
            R.Type.Eyebrow(label) with { Key = key, Color = Tok.TextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
            new BoxEl { Grow = 1f, MinWidth = 0f },
        };
        kids.AddRange(tail);
        return new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = E.RowGap, MinHeight = minHeight, MinWidth = 0f, Children = kids.ToArray() };
    }

    // ══ THE FOOT ═════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Under the hairline, always in view: Save's prompt and the save line with Retry (each eases open and shut), then Undo, Redo and
    /// Reset to auto, and Save (the accent) at the end: resting while clean ("Saved" once the pair's edit is saved) or while the prompt asks.</summary>
    static BoxEl Foot(MixEditorProps p, float target, float pad)
    {
        bool saved = !p.Dirty && !p.Saving && !p.ShowRetry && p.CanReset && p.PromptTitle.Length == 0;
        var line = new List<Element>(2);
        if (p.SaveLine.Length > 0 || p.ShowRetry)
        {
            var kids = new List<Element>(2)
            {
                Caption(p.SaveLine) with
                {
                    Key = "mix:ed:saved", Color = Tok.TextSecondary, MaxLines = 2, Wrap = TextWrap.Wrap, Trim = TextTrim.CharacterEllipsis,
                    Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
                },
            };
            if (p.ShowRetry) kids.Add(Button.Create(p.RetryLabel, p.Retry, ButtonAppearance.Standard) with { Key = "mix:ed:retry", MinHeight = target, Shrink = 0f });
            line.Add(new BoxEl
            {
                Key = "mix:ed:saveline", Direction = 0, AlignItems = FlexAlign.Center, Gap = E.RowGap, MinWidth = 0f, Margin = new Edges4(0f, 0f, 0f, E.RowGap),
                Children = kids.ToArray(),
            });
        }
        var actions = new List<Element>(5)
        {
            ToolTip.Wrap(Controls.IconAction(Icons.Undo, p.Undo, size: target, isEnabled: p.CanUndo) with { Key = "mix:ed:undo" }, p.UndoLabel),
            ToolTip.Wrap(Controls.IconAction(Icons.Redo, p.Redo, size: target, isEnabled: p.CanRedo) with { Key = "mix:ed:redo" }, p.RedoLabel),
        };
        if (p.ResetLabel.Length > 0)
            actions.Add(Button.Create(p.ResetLabel, p.Reset, ButtonAppearance.Subtle, isEnabled: p.CanReset) with { Key = "mix:ed:reset", MinHeight = target, Shrink = 1f, MinWidth = 0f });
        actions.Add(new BoxEl { Grow = 1f, MinWidth = 0f });
        if (p.SaveLabel.Length > 0)
            actions.Add(Button.Create(saved ? Loc.Get(Strings.Mix.Editor.Saved) : p.SaveLabel, p.Save, ButtonAppearance.Accent,
                isEnabled: p.Dirty && !p.Saving && p.PromptTitle.Length == 0) with { Key = "mix:ed:save", MinHeight = target, MinWidth = E.SaveMin, Shrink = 0f });
        return new BoxEl
        {
            Key = "mix:ed:foot", Direction = 1, Shrink = 0f, MinWidth = 0f, Padding = new Edges4(pad, E.FootPadY, pad, E.FootPadY),
            Children =
            [
                Prompt(p, target),
                new BoxEl { Key = "mix:ed:saveline:host", Direction = 1, MinWidth = 0f, ClipToBounds = true, Layout = E.FootReveal, Children = line.ToArray() },
                new BoxEl { Key = "mix:ed:actions", Direction = 0, AlignItems = FlexAlign.Center, Gap = E.LineGap, MinWidth = 0f, Children = actions.ToArray() },
            ],
        };
    }

    /// <summary>Save's prompt on a list the user can't edit: the notice on the plate's card layer, Duplicate Mix (the accent) and Save on this PC.
    /// Its host eases open and shut, so the foot's actions slide.</summary>
    static Element Prompt(MixEditorProps p, float target)
    {
        Element[] kids = p.PromptTitle.Length == 0 ? [] :
        [
            new BoxEl
            {
                Key = "mix:ed:prompt", Direction = 1, Gap = E.RowGap, MinWidth = 0f, Margin = new Edges4(0f, 0f, 0f, E.RowGap),
                Padding = Edges4.All(E.Pad), Corners = Radii.ControlAll, Fill = Tok.FillCardDefault, BorderColor = Tok.StrokeCardDefault, BorderWidth = E.Stroke,
                Children =
                [
                    BodyStrong(p.PromptTitle) with { Wrap = TextWrap.Wrap },
                    Caption(p.PromptBody) with { Color = Tok.TextSecondary, Wrap = TextWrap.Wrap },
                    new BoxEl
                    {
                        Direction = 0, Wrap = true, Gap = E.RowGap, AlignItems = FlexAlign.Center,
                        Children =
                        [
                            Button.Create(p.DuplicateLabel, p.Duplicate ?? Nothing, ButtonAppearance.Accent, isEnabled: p.CanDuplicate) with { Key = "mix:ed:duplicate", MinHeight = target },
                            Button.Create(p.SaveHereLabel, p.SaveHere ?? Nothing, ButtonAppearance.Standard, isEnabled: !p.Saving) with { Key = "mix:ed:save-here", MinHeight = target },
                        ],
                    },
                ],
            },
        ];
        return new BoxEl { Key = "mix:ed:prompt:host", Direction = 1, MinWidth = 0f, ClipToBounds = true, Layout = E.FootReveal, Children = kids };
    }

    static readonly Action Nothing = static () => { };

    // ══ THE PRESETS' CURVES ══════════════════════════════════════════════════════════════════════════════════════════
    //
    // Each preset drawn by what it does (mix.sentence.*), in a 40 × 20 box: the outgoing song's volume in its hue (top = full, bottom = silent)
    // falling, the incoming song's rising in its hue. A filter sweep is a ripple on the line, a bass swap a step at the swap, a cut a vertical
    // drop, an echo dotted, a reverb dashed, a riser a dashed run-up. Auto is Fade's shape with its outgoing line dashed (Auto picks).

    /// <summary>One line of a preset's picture: its path, whose it is (the incoming song's or the outgoing), its dash.</summary>
    readonly record struct Curve(PathData Path, bool Incoming, E.Dash Dash);

    sealed class PresetGlyph(Curve[] lines)
    {
        public Element Draw()
        {
            var kids = new Element[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                var l = lines[i];
                var (on, off) = E.DashOf(l.Dash);
                kids[i] = new PathEl
                {
                    Geometry = l.Path, Width = E.TileIconW, Height = E.TileIconH, ViewBoxW = E.TileIconW, ViewBoxH = E.TileIconH,
                    StrokeColor = R.Ink.DataDot(l.Incoming ? MixLessonRules.HueB : MixLessonRules.HueA),
                    Stroke = new StrokeStyle(E.TileIconStroke, LineCap.Round, LineJoin.Round, E.MiterLimit, on, off),
                };
            }
            return new BoxEl { Width = E.TileIconW, Height = E.TileIconH, Shrink = 0f, ZStack = true, HitTestVisible = false, Children = kids };
        }
    }

    static Curve Out(string d, E.Dash dash = E.Dash.Solid) => new(PathDataParser.Parse(d, PathContentEpoch.Mint()), false, dash);
    static Curve In(string d, E.Dash dash = E.Dash.Solid) => new(PathDataParser.Parse(d, PathContentEpoch.Mint()), true, dash);

    // The shapes the pictures share.
    const string FadeOut = "M2 4 C14 4 26 16 38 16", FadeIn = "M2 16 C14 16 26 4 38 4";
    const string RippleOut = "M2 4 Q8 2 14 7 T26 13 T38 16", RippleIn = "M2 16 Q8 14 14 9 T26 7 T38 4";
    const string CutOut = "M2 4 L20 4 L20 16", CutIn = "M20 16 L20 4 L38 4";

    static readonly Dictionary<int, PresetGlyph> Glyphs = new()
    {
        [-1] = new([Out(FadeOut, E.Dash.Dotted), In(FadeIn)]),                                                       // Auto
        [(int)MixPresetId.None] = new([Out("M2 4 L18 4"), In("M22 4 L38 4")]),                                       // straight on
        [(int)MixPresetId.Fade] = new([Out(FadeOut), In(FadeIn)]),
        [(int)MixPresetId.Blend] = new([Out("M2 3 L38 12 M2 6 L38 15 M2 9 L38 18"), In("M2 17 L38 7")]),             // three bands across
        [(int)MixPresetId.Rise] = new([Out("M2 4 L30 4 L38 16"), In("M2 16 C20 16 26 6 38 4")]),                     // full volume, bass at the end
        [(int)MixPresetId.Melt] = new([Out(FadeOut), In(RippleIn)]),                                                 // high-pass sweep in
        [(int)MixPresetId.Wave] = new([Out("M2 4 Q8 1 14 4 T26 4 T38 6"), In(FadeIn)]),                              // low-pass over an overlap
        [(int)MixPresetId.Slam] = new([Out(CutOut), In(CutIn)]),
        [(int)MixPresetId.Dissolve] = new([Out("M2 4 L22 10 L38 16", E.Dash.Dotted), In(FadeIn)]),                   // thins into an echo
        [(int)MixPresetId.Surge] = new([Out("M2 4 C10 4 16 6 22 12 C28 18 34 16 38 17", E.Dash.Dashed), In(FadeIn)]), // washes into reverb
        [(int)MixPresetId.Afterglow] = new([Out("M2 4 C14 4 22 14 30 15 L38 16"), Out("M30 15 L38 13", E.Dash.Dashed), In(FadeIn)]), // a reverb tail
        // The internal thirteen (Auto picks them; under More).
        [(int)MixPresetId.BassSwapFilterOut] = new([Out(RippleOut), In("M2 16 L20 16 L20 7 L38 4")]),
        [(int)MixPresetId.BassSwapEcho] = new([Out("M2 4 L20 4 L20 12 L38 16", E.Dash.Dotted), In("M2 16 L20 16 L20 4 L38 4")]),
        [(int)MixPresetId.BassAndMidSwap] = new([Out("M2 4 L15 4 L15 10 L25 10 L25 16 L38 16"), In("M2 16 L15 16 L15 11 L25 11 L25 4 L38 4")]),
        [(int)MixPresetId.FilterFadeOut] = new([Out(RippleOut), In(FadeIn)]),
        [(int)MixPresetId.FilterFadeIn] = new([Out(FadeOut), In(RippleIn)]),
        [(int)MixPresetId.FilterFadeInOut] = new([Out(RippleOut), In(RippleIn)]),
        [(int)MixPresetId.ReverbCut] = new([Out("M2 4 L20 4"), Out("M20 4 C26 8 32 14 38 16", E.Dash.Dashed), In(CutIn)]),
        [(int)MixPresetId.RiserCut] = new([Out(CutOut), In("M2 16 L19 6", E.Dash.Dashed), In("M20 4 L38 4")]),
        [(int)MixPresetId.ReverbRiserCut] = new([Out("M2 4 L20 4"), Out("M20 4 C26 8 32 14 38 16", E.Dash.Dashed), In("M2 16 L19 6", E.Dash.Dashed), In("M20 4 L38 4")]),
        [(int)MixPresetId.EchoCut] = new([Out("M2 4 L20 4"), Out("M20 4 L38 16", E.Dash.Dotted), In(CutIn)]),
        [(int)MixPresetId.BassSwapAtEnd] = new([Out("M2 4 C14 4 24 8 30 8 L30 16 L38 16"), In("M2 16 C14 16 24 12 30 12 L30 4 L38 4")]),
        [(int)MixPresetId.BassSwapLowPassFilterOut] = new([Out("M2 4 Q6 2 10 4 T18 6 L20 12 L38 16"), In("M2 16 L20 16 L20 6 L38 4")]),
        [(int)MixPresetId.LowPassFilterFadeInOut] = new([Out(RippleOut, E.Dash.Solid), In(RippleIn)]),
    };

    /// <summary>A preset's picture; Fade's for one this build does not know.</summary>
    static PresetGlyph Glyph(int id) => Glyphs.TryGetValue(id, out var g) ? g : Glyphs[(int)MixPresetId.Fade];

    // ══ THE BEATMATCH SWITCH ═════════════════════════════════════════════════════════════════════════════════════════

    internal sealed record BeatSwitchProps(bool On, bool Enabled, Action<bool> Set);

    /// <summary>The stock switch over the host's flag: the switch's own signal follows the draft (undo, a preset, reset), a flip asks the host.</summary>
    sealed class BeatSwitch : Component
    {
        public override Element Render()
        {
            var p = UseProps<BeatSwitchProps>();
            var on = UseSignal(p.On);
            bool want = p.On;
            UseEffect(() => { if (on.Peek() != want) on.Value = want; }, DepKey.From(want ? 1 : 0));
            var set = p.Set;
            return ToggleSwitch.Create(on, v => set(v), isEnabled: p.Enabled, style: ToggleSwitch.DefaultStyle with { MinWidth = 0f });
        }
    }

    // ══ THE CHIP ═════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.MixSeam"/>: the hairline connector at the artwork's centre, the chip on it.</summary>
    public static Element Seam(MixSeamProps p, in ViewContext ctx)
    {
        bool on = p.Selected;
        var s = ToggleButton.DefaultStyle;
        string glyph = on ? Icons.Edit : p.Kind switch { MixSeamKind.Auto => Icons.RefineSparkle, MixSeamKind.None => "", _ => Icons.Equalizer };
        ColorF ink = on ? Tok.TextOnAccentPrimary : p.Kind == MixSeamKind.Auto ? Tok.TextSecondary : Tok.TextPrimary;
        var words = new List<Element>(3);
        if (glyph.Length > 0)
            words.Add(Icon(glyph, E.ChipGlyph, on ? ink : p.Kind == MixSeamKind.Auto ? Tok.AccentTextPrimary : Tok.TextSecondary) with { Margin = new Edges4(0f, 0f, E.ChipGlyphGap, 0f) });
        words.Add(Caption(p.Label) with { Color = ink, MaxLines = 1, Wrap = TextWrap.NoWrap });
        if (p.Note.Length > 0) words.Add(Caption(" · " + p.Note) with { Color = on ? ink : Tok.TextTertiary, MaxLines = 1, Wrap = TextWrap.NoWrap });
        var chip = new BoxEl
        {
            Key = "mix:chip", Direction = 0, AlignItems = FlexAlign.Center, Height = p.Touch ? E.CompactTarget : E.ChipH, Shrink = 0f,
            Padding = new Edges4(E.ChipPadX, 0f, E.ChipPadX, 0f), Corners = CornerRadius4.All(s.CornerRadius),
            Fill = on ? Tok.AccentDefault : s.OffBackground, HoverFill = on ? Tok.AccentSecondary : s.OffHover, PressedFill = on ? Tok.AccentTertiary : s.OffPressed,
            BorderWidth = s.BorderWidth, BorderBrush = on ? null : s.OffBorder, BrushTransitionMs = s.BrushTransitionMs,
            Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = p.Open,
            Children = words.ToArray(),
        };
        // The timeline's two segments, joined at the chip's edges (Themes/Common/CommonMixSeam.cs): the theme's quiet ink, the accent where
        // the pair is edited; broken at "No transition".
        var layers = new List<Element>(3);
        p = p with { Indent = p.Indent + E.SeamInset, Lead = p.Lead + E.SeamInset };
        layers.AddRange(MixSeamTimeline.Segments(p, p.Touch ? E.CompactTarget : E.ChipH, p.Kind is MixSeamKind.Preset or MixSeamKind.Custom ? E.LineEdited : E.Line, E.LineStroke));
        layers.Add(new BoxEl
                {
                    Direction = 0, AlignSelf = FlexAlign.Center, MinWidth = 0f,
                    Padding = new Edges4(p.Lead, 0f, 0f, 0f),
                    Children = [ToolTip.Wrap(chip with { Animate = MixSeamTimeline.ChipEnter(p, new EnterExit(Dy: E.ChipEnterRise, Opacity: 0f)) }, p.Name)],
                });
        return new BoxEl { Key = "mix:seam", ZStack = true, Height = p.LaneHeight, Shrink = 0f, MinWidth = 0f, Children = layers.ToArray() };
    }
}
