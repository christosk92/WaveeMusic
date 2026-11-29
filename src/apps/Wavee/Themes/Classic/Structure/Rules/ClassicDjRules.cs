// ── Themes/Classic/Structure/Rules/ClassicDjRules.cs — the Common DJ page in Classic's tokens (a registration, not a redesign) ──────────
//
// Classic was verified and is not redesigned: the DJ list's route draws the Common DJ page (Themes/Common/CommonDjPage.cs) in the Fluent voice
// on Classic's own page gutter, tokens and type roles, instead of an empty playlist page. Its numbers are WinUI's concept numbers, a size down.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

public static class ClassicDjRules
{
    /// <summary>The look at the tier <paramref name="f"/> states (Standard for a view mounted bare).</summary>
    public static CommonDjLook Of(in TierFacts f)
    {
        WidthTier t = f.Policy is null ? WidthTier.Standard : f.Content;
        float gutter = ClassicTiers.PageOf(in f).Gutter;
        bool wide = t >= WidthTier.Standard, small = t >= WidthTier.Small;
        var look = new CommonDjLook
        {
            Voice = DjVoice.Fluent, Gutter = gutter, Top = 32f, Bottom = 48f,
            Orb = 160f, OrbSlot = 240f, HeroGap = 24f, StateHeight = 24f, TitleGap = 8f, CaptionGap = 12f, CaptionHeight = 128f, CaptionChars = 165,
            ActionsGap = 16f, ActionsHeight = 36f, PickWidth = 168f, PickCorner = 4f,
            Columns = wide ? DjColumns.Two : DjColumns.One, LowerGap = 32f, ColumnGap = 40f, SideWidth = 320f, NowWidth = 0f, NextWidth = 0f,
            BlockGap = 20f, HeadingHeight = 28f, HeadingGap = 12f, NowHeight = 104f, NowArt = 72f, NowPad = 16f, RailWidth = 360f, RailThickness = 4f,
            CardCorner = 8f, ArtCorner = 4f, NextTiles = small, NextItemWidth = small ? 160f : 0f, NextItemHeight = small ? 56f : 40f,
            NextArt = small ? 48f : 32f, NextGap = 6f, NextCount = 4, EarlierRow = 72f, EarlierNow = 40f, EarlierArt = 16f,
            AuroraHeight = 420f, AuroraWidth = wide ? 1200f : 800f, Lamp = true, LampWidth = 400f, LampThrow = 96f,
            Title = s => R.Type.PageHero(s),
            Caption = s => R.Type.Heading(s) with { Weight = 400 },
            Heading = s => R.Type.ModuleHeader(s),
            Label = s => Ui.Body(s) with { Wrap = TextWrap.NoWrap },
            Body = s => Ui.Body(s) with { Wrap = TextWrap.NoWrap },
            Small = s => Ui.Caption(s),
            SongTitle = s => Ui.Body(s) with { Wrap = TextWrap.NoWrap },
            NowTitle = s => R.Type.Heading(s),
            Numeral = s => Ui.Body(s) with { Wrap = TextWrap.NoWrap },
            MessageTitle = s => R.Type.Heading(s),
        };
        return t == WidthTier.Compact
            ? look with
            {
                Top = 16f, Orb = 88f, OrbSlot = 88f, HeroStacked = true, StateChips = false, HeroGap = 16f, CaptionHeight = 104f, CaptionChars = 90, PickWidth = 0f, LowerGap = 16f,
                NowHeight = 72f, NowArt = 48f, NowPad = 12f, RailWidth = 160f, AuroraHeight = 260f, AuroraWidth = 400f, LampWidth = 240f, LampThrow = 64f,
                // Compact: the actions and the heart at the 40 DIP touch floor; the song's title in the body size, so its three lines and the
                // rail fit the 72 DIP card (WinUI's Compact card).
                ActionsHeight = 40f, NowTitle = s => Ui.Body(s) with { Weight = 600, Wrap = TextWrap.NoWrap },
            }
            : look;
    }
}
