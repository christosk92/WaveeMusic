// ── Themes/Zune/Structure/Views/Library/ZuneLibraryShowEpisodes.cs — Zune's `Library.ShowEpisodes` (a picked show's plain episode list) ────────────
//
// Library > Podcasts with a show picked: the column beside the shows is the show's episodes as a plain list (owner, 2026-11-29;
// `Themes/Common/CommonShowEpisodes.cs` draws it). Its rows are the navigator's rows' kin: the 56 plate in the 60 extent, flush at the column's lead
// as the boards' plates are, the play lane where a row's 40 art stands and the row's 12 gap after it, the track-title voice over the micro meta line,
// the cover role's corners and the chrome hover.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using Wavee.Themes.Common;
using LR = Wavee.Themes.Zune.ZuneLibraryRules;

namespace Wavee.Themes.Zune;

/// <summary>Zune's plain episode list of a picked show.</summary>
internal static class ZuneLibraryShowEpisodes
{
    static readonly Func<string, TextEl> s_title = static s => R.Type.TrackTitle(s);
    static readonly Func<string, TextEl> s_meta = static s => R.Type.MicroMeta(s);

    /// <summary>The registered template of <see cref="ViewKeys.LibraryShowEpisodes"/>.</summary>
    public static Element Template(LibraryShowEpisodesProps props, in ViewContext ctx)
    {
        var tiers = ctx.Tier();
        var look = new ShowEpisodesLook
        {
            ListPad = default, Air = ZuneMotion.HeightResize with { Axes = SizeAxes.Width }, PadStart = 0f, PadEnd = LR.RowPadX, Lane = LR.RowArt, Gap = LR.RowGap,
            Act = tiers.Window == WidthTier.Compact ? LR.EpisodeActCompact : LR.EpisodeAct,
            Corners = R.Shape.All(ShapeRole.Cover), Hover = R.Layer.ChromeHover, Pressed = R.Layer.ChromePressed,
            Title = s_title, Meta = s_meta,
        };
        return CommonShowEpisodes.View(props, look);
    }
}
