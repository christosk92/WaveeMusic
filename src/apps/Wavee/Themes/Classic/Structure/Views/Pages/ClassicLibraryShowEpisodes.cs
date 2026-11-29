// ── Themes/Classic/Structure/Views/Pages/ClassicLibraryShowEpisodes.cs — Classic's `Library.ShowEpisodes` (a picked show's plain episode list) ──────
//
// Library > Podcasts with a show picked: the show's episodes as a plain list (owner, 2026-11-29; `Themes/Common/CommonShowEpisodes.cs` draws it). Its
// rows are the navigator's rows' kin: the same 56 plate in the same 60 extent, the play lane where a row's 40 art stands with the row's 12 gap after it,
// the row's title (14/20/600) over its line (12/16), the same plate corners and hover. The list stands on the panes' insets: the album pane's left inset
// and its trail, which a borrowing structure (WinUI) moves onto its page trail (contract 1.109).

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's plain episode list of a picked show.</summary>
internal static class ClassicLibraryShowEpisodes
{
    static readonly Func<string, TextEl> s_title = static s => new TextEl(s)
    {
        Size = ClassicLibraryRules.RowTitleSize, LineHeight = ClassicLibraryRules.RowTitleLine, Weight = 600,
    };

    static readonly Func<string, TextEl> s_meta = static s => new TextEl(s)
    {
        Size = ClassicLibraryRules.RowSubtitleSize, LineHeight = ClassicLibraryRules.RowSubtitleLine,
    };

    /// <summary>The registered template of <see cref="ViewKeys.LibraryShowEpisodes"/>.</summary>
    public static Element Template(LibraryShowEpisodesProps props, in ViewContext ctx)
    {
        var tiers = ctx.Tier();
        var layout = ClassicLibraryPaneKit.Trailed(ClassicLibraryTiers.Of(tiers, single: false), ctx);
        float pad = Spacing.S;
        var look = new ShowEpisodesLook
        {
            ListPad = new Edges4(layout.PaneInsetLeft - pad, Spacing.S, layout.PaneTrail - pad, 0f), Air = ClassicTierMotion.SizeReflow,
            PadStart = pad, PadEnd = pad, Lane = ClassicLibraryRules.RowArt, Gap = Spacing.M,
            Act = ClassicLibraryRules.EpisodeActFor(tiers.Window),
            Corners = Radii.ControlAll, Hover = Tok.FillSubtleTertiary, Pressed = Tok.FillSubtleSecondary,
            Title = s_title, Meta = s_meta,
        };
        return CommonShowEpisodes.View(props, look);
    }
}
