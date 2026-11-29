// ── Themes/WinUi/Structure/Rules/WinUiDjRules.cs — WinUI's DJ page, per tier (the DJ page concept: Main, States) ─────────────────────
//
// The Fluent voice of the Common DJ page (Themes/Common/CommonDjPage.cs). Standard is the concept's 1440 x 900 (a 1160-wide content card):
// the 300 slot of the 200 orb on the gutter, the hero's text from x 372, This set (700) beside Earlier in this set (340) from y 372. Small
// keeps the hero side by side over one column; Compact (400) stacks the hero (the 88 orb beside the title, the caption and a full-width
// "Let DJ pick" under them) over one column of rows. Huge is Standard on its wider gutter.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using Wavee.Themes.Common;

namespace Wavee.Themes.WinUi;

public static class WinUiDjRules
{
    /// <summary>The look at the tier <paramref name="f"/> states (Standard for a view mounted bare).</summary>
    public static CommonDjLook Of(in TierFacts f)
    {
        WidthTier t = f.Policy is null ? WidthTier.Standard : f.Content;
        float inset = f.Policy is null ? 36f : WinUiTiers.InsetOf(in f);
        return t switch
        {
            WidthTier.Compact => Compact(inset),
            WidthTier.Small => Small(inset),
            _ => Wide(inset, t == WidthTier.Standard ? 1160f : 2280f),
        };
    }

    static CommonDjLook Wide(float inset, float width) => new()
    {
        Voice = DjVoice.Fluent, Gutter = inset, Top = 40f, Bottom = 48f, TitleKey = WinUiFrameLayout.PageTitleKey,
        Orb = 200f, OrbSlot = 300f, HeroGap = 36f, StateHeight = 24f, TitleGap = 8f, CaptionGap = 12f, CaptionHeight = 136f, CaptionChars = 240,
        ActionsGap = 16f, ActionsHeight = 40f, PickWidth = 176f, PickCorner = 4f,
        Columns = DjColumns.Two, LowerGap = 32f, ColumnGap = 48f, SideWidth = 340f, NowWidth = 0f, NextWidth = 0f, BlockGap = 20f,
        HeadingHeight = 28f, HeadingGap = 12f, NowHeight = 112f, NowArt = 80f, NowPad = 16f, RailWidth = 420f, RailThickness = 4f, CardCorner = 8f, ArtCorner = 4f,
        NextTiles = true, NextItemWidth = 170f, NextItemHeight = 56f, NextArt = 48f, NextGap = 6f, NextCount = 4,
        EarlierRow = 76f, EarlierNow = 40f, EarlierArt = 16f, AuroraHeight = 460f, AuroraWidth = width, Lamp = true, LampWidth = 440f, LampThrow = 104f,
        Title = s => R.Type.PageHero(s) with { Size = 40f, LineHeight = 52f, Weight = 600 },
        Caption = s => R.Type.PageHero(s) with { Size = 24f, LineHeight = 34f, Weight = 400 },
        Heading = s => R.Type.PageHero(s) with { Size = 20f, LineHeight = 28f, Weight = 600 },
        Label = s => Ui.Body(s) with { Size = 14f, LineHeight = 20f, Wrap = TextWrap.NoWrap },
        Body = s => Ui.Body(s) with { Size = 14f, LineHeight = 20f, Wrap = TextWrap.NoWrap },
        Small = s => Ui.Caption(s) with { Size = 12f, LineHeight = 16f },
        SongTitle = s => Ui.Body(s) with { Size = 14f, LineHeight = 20f, Wrap = TextWrap.NoWrap },
        NowTitle = s => R.Type.PageHero(s) with { Size = 20f, LineHeight = 28f, Weight = 600 },
        Numeral = s => Ui.Body(s) with { Size = 14f, LineHeight = 20f, Wrap = TextWrap.NoWrap },
        MessageTitle = s => R.Type.PageHero(s) with { Size = 20f, LineHeight = 28f, Weight = 600 },
    };

    static CommonDjLook Small(float inset) => Wide(inset, 800f) with
    {
        Top = 24f, Orb = 120f, OrbSlot = 180f, HeroGap = 24f, CaptionHeight = 112f, CaptionChars = 170, Columns = DjColumns.One, LowerGap = 28f,
        AuroraHeight = 380f,
        Caption = s => R.Type.PageHero(s) with { Size = 20f, LineHeight = 28f, Weight = 400 },
        Title = s => R.Type.PageHero(s) with { Size = 32f, LineHeight = 40f, Weight = 600 },
    };

    static CommonDjLook Compact(float inset) => Wide(inset, 400f) with
    {
        Top = 16f, Bottom = 32f, Orb = 88f, OrbSlot = 88f, HeroStacked = true, StateChips = false, HeroGap = 16f, TitleGap = 6f, CaptionGap = 16f, CaptionHeight = 104f,
        CaptionChars = 130, ActionsGap = 12f, PickWidth = 0f, Columns = DjColumns.One, LowerGap = 16f, BlockGap = 16f, HeadingHeight = 24f, HeadingGap = 8f,
        NowHeight = 72f, NowArt = 48f, NowPad = 12f, RailWidth = 160f, NextTiles = false, NextItemWidth = 0f, NextItemHeight = 40f, NextArt = 32f,
        NextGap = 0f, AuroraHeight = 260f, LampWidth = 240f, LampThrow = 64f,
        Title = s => R.Type.PageHero(s) with { Size = 28f, LineHeight = 36f, Weight = 600 },
        Caption = s => R.Type.PageHero(s) with { Size = 18f, LineHeight = 26f, Weight = 400 },
        Heading = s => R.Type.PageHero(s) with { Size = 16f, LineHeight = 22f, Weight = 600 },
        NowTitle = s => Ui.Body(s) with { Size = 14f, LineHeight = 20f, Weight = 600, Wrap = TextWrap.NoWrap },
    };
}
