// ── Themes/Zune/Structure/Rules/ZuneDjRules.cs — Zune's DJ page, per tier (the DJ page concept: Zune, States 5) ───────────────────────
//
// The Metro voice of the Common DJ page (Themes/Common/CommonDjPage.cs). Standard is the concept's 1440 x 900: "your dj" in 120 light on the
// gutter, the 240 orb floating at the top end (its 300 slot 120 in from the edge), the state line in the accent, the caption in 30 light over
// 900, the "let dj pick" disc, then now playing (420), up next (400, numbered) and earlier today (the rest) side by side. Compact keeps the
// display title (72: never shrunk to fit, it bleeds), the 100 orb floating beside it, one column under the hero.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using Wavee.Themes.Common;

namespace Wavee.Themes.Zune;

public static class ZuneDjRules
{
    /// <summary>The look at the tier <paramref name="f"/> states (Standard for a view mounted bare).</summary>
    public static CommonDjLook Of(in TierFacts f)
    {
        WidthTier t = f.Policy is null ? WidthTier.Standard : f.Content;
        float gutter = f.Policy is null ? 48f : ZuneTiers.GutterOf(in f);
        return t switch
        {
            WidthTier.Compact => Compact(gutter),
            WidthTier.Small => Small(gutter),
            WidthTier.Standard => Wide(gutter, 1440f),
            _ => Wide(gutter, 2560f),
        };
    }

    static CommonDjLook Wide(float gutter, float width) => new()
    {
        Voice = DjVoice.Metro, Gutter = gutter, Top = 0f, Bottom = 48f, TitleKey = ZuneFrameRules.PageTitleKey, TitleAbove = true, TitleRow = 0f, TitleBelow = 0f,
        Orb = 240f, OrbSlot = 300f, OrbTrails = true, OrbTop = 40f, OrbEnd = 120f, TextMaxWidth = 900f,
        HeroGap = 24f, StateHeight = 20f, TitleGap = 0f, CaptionGap = 8f, CaptionHeight = 160f, CaptionChars = 220, ActionsGap = 12f, ActionsHeight = 40f,
        PickWidth = 0f, PickCorner = 20f,
        Columns = DjColumns.Three, LowerGap = 32f, ColumnGap = 50f, SideWidth = 0f, NowWidth = 420f, NextWidth = 400f, BlockGap = 32f,
        HeadingHeight = 40f, HeadingGap = 4f, NowHeight = 120f, NowArt = 120f, NowPad = 0f, RailWidth = 240f, RailThickness = 2f, CardCorner = 0f, ArtCorner = 2f,
        NextTiles = false, NextItemWidth = 360f, NextItemHeight = 40f, NextArt = 40f, NextGap = 0f, NextCount = 4,
        EarlierRow = 52f, EarlierNow = 32f, EarlierArt = 16f, AuroraHeight = 620f, AuroraWidth = width, AuroraAlpha = 0.2f,
        Title = s => R.Type.PageHero(s) with { Size = 120f, LineHeight = 130f, Weight = 200 },
        Caption = s => R.Type.PageHero(s) with { Size = 30f, LineHeight = 40f, Weight = 300 },
        Heading = s => R.Type.PageHero(s) with { Size = 26f, LineHeight = 34f, Weight = 300 },
        Label = s => Ui.Body(s) with { Size = 15f, LineHeight = 20f, Wrap = TextWrap.NoWrap },
        Body = s => Ui.Body(s) with { Size = 15f, LineHeight = 22f, Wrap = TextWrap.NoWrap },
        Small = s => Ui.Caption(s) with { Size = 13f, LineHeight = 18f },
        SongTitle = s => Ui.Body(s) with { Size = 15f, LineHeight = 20f, Wrap = TextWrap.NoWrap },
        NowTitle = s => Ui.Body(s) with { Size = 20f, LineHeight = 26f, Wrap = TextWrap.NoWrap },
        Numeral = s => R.Type.PageHero(s) with { Size = 22f, LineHeight = 28f, Weight = 300 },
        MessageTitle = s => R.Type.PageHero(s) with { Size = 26f, LineHeight = 34f, Weight = 300 },
    };

    static CommonDjLook Small(float gutter) => Wide(gutter, 800f) with
    {
        Orb = 160f, OrbSlot = 200f, OrbTop = 20f, OrbEnd = 24f, TextMaxWidth = 520f, CaptionHeight = 128f, CaptionChars = 150, Columns = DjColumns.One,
        AuroraHeight = 460f, NextItemWidth = 0f,
        Title = s => R.Type.PageHero(s) with { Size = 96f, LineHeight = 104f, Weight = 200 },
        Caption = s => R.Type.PageHero(s) with { Size = 24f, LineHeight = 32f, Weight = 300 },
    };

    static CommonDjLook Compact(float gutter) => Wide(gutter, 400f) with
    {
        Top = 0f, Bottom = 32f, TitleRow = 0f, TitleBelow = 0f, Orb = 100f, OrbSlot = 100f, OrbTop = 8f, OrbEnd = 0f, TextMaxWidth = 0f,
        StateHeight = 20f, CaptionGap = 4f, CaptionHeight = 112f, CaptionChars = 120, ActionsGap = 12f, Columns = DjColumns.One, LowerGap = 20f, BlockGap = 20f,
        HeadingHeight = 32f, NowHeight = 112f, NowArt = 88f, RailWidth = 160f, NextItemWidth = 0f, NextItemHeight = 36f, NextArt = 24f, AuroraHeight = 360f,
        Title = s => R.Type.PageHero(s) with { Size = 72f, LineHeight = 80f, Weight = 200 },
        Caption = s => R.Type.PageHero(s) with { Size = 20f, LineHeight = 28f, Weight = 300 },
        Heading = s => R.Type.PageHero(s) with { Size = 22f, LineHeight = 30f, Weight = 300 },
        NowTitle = s => Ui.Body(s) with { Size = 18f, LineHeight = 24f, Wrap = TextWrap.NoWrap },
        Numeral = s => R.Type.PageHero(s) with { Size = 20f, LineHeight = 26f, Weight = 300 },
    };
}
