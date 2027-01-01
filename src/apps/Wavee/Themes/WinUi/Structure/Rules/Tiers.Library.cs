// ── Themes/WinUi/Structure/Rules/Tiers.Library.cs — the library's podcast and book column per tier (owner, 2026-12-30: "album head") ───────────────
//
// Two things decide its form: whether the WINDOW is Compact (a phone-narrow page: 40 targets, the smaller name) and whether the COLUMN is (its own
// width, `PodcastPages.PaneHost` resolves it: 510 of a 914 window is Compact, 790 of a 1440 one is Small):
//
//   form     cover   name    a row
//   touch    96      20/28   the title over one line of meta; 36 discs, 40 targets
//   narrow   96      24/32   the title over one line of meta
//   wide     128     32/44   the title over one line of description, then the date and the length in their own columns
//
// Under `RoomFrom` of column (a 400 window, a 700 one, a 1024 one with its pane open) the play button, the "..." and the link leave what is next no
// room: it takes a line of its own under them, the "..." at its end. The button and the link keep their place.
//
// The bar the head goes into has its own steps (`BarEnd`), by what the buttons leave of it for the name.
//
// Every height is stated, so a list lands where it was seeded and a long name never pushes the rows.

using System.Collections.Immutable;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.WinUi;

/// <summary>The library's podcast and book column in one form.</summary>
public sealed record WinUiLibraryPaneLayout
{
    /// <summary>A Compact window: 40 targets.</summary>
    public required bool Touch { get; init; }
    /// <summary>The rows carry a line of description, and their date and length in columns of their own.</summary>
    public required bool Wide { get; init; }
    public required float Cover { get; init; }
    public required float CoverGap { get; init; }
    public required float NameSize { get; init; }
    public required float NameLine { get; init; }
    /// <summary>The air over the head's plate, the command row's height and the air under it.</summary>
    public required float Top { get; init; }
    public required float CommandH { get; init; }
    public required float CommandBottom { get; init; }
    /// <summary>What is next stands on a line of its own under the play button (a column too narrow for one line).</summary>
    public bool Stacked { get; init; }
    /// <summary>A control's height, a row's play disc and what its hit rect reaches past it (the 40 target at Compact).</summary>
    public required float Target { get; init; }
    public required float Disc { get; init; }
    public required float DiscSlop { get; init; }

    /// <summary>The head's plate; the commands (their row, and the line under it when stacked); the whole head.</summary>
    public float PlateH => Cover + 2f * WinUiLibraryPaneRules.HeadPadY;
    public float CommandsH => Stacked ? CommandH + WinUiLibraryPaneRules.NextLineH : CommandH;
    public float HeadH => Top + PlateH + CommandsH + CommandBottom;
}

public static partial class WinUiTiers
{
    static partial void RungsCollection(ImmutableArray<NamedRung>.Builder rungs)
        => rungs.Add(new NamedRung(WinUiLibraryPaneTiers.RoomRung, new TierEdge(WinUiLibraryPaneTiers.RoomFrom, NarrowHold: Hold, WidenHold: 0f), RungAxis.Content));
}

/// <summary>What stands at the end of the bar the column's head goes into: the whole command row, a play disc and the link, or a disc and the link's
/// glyph.</summary>
public enum WinUiLibraryBarEnd : byte { Row, Link, Glyph }

/// <summary>The library column's forms.</summary>
public static class WinUiLibraryPaneTiers
{
    /// <summary>The column has room for the play button, what it plays, the "..." and the link on one line: from 480 of its own width, held 24 on
    /// narrowing.</summary>
    public const string RoomRung = "winui.library.pane.room";
    public const float RoomFrom = 480f;

    static readonly WinUiLibraryPaneLayout s_touch = new()
    {
        Touch = true, Wide = false, Cover = 96f, CoverGap = 16f, NameSize = 20f, NameLine = 28f, Top = 8f, CommandH = 56f, CommandBottom = 8f,
        Target = WinUiDetailRules.CompactTarget, Disc = 36f, DiscSlop = 2f,
    };
    static readonly WinUiLibraryPaneLayout s_narrow = new()
    {
        Touch = false, Wide = false, Cover = 96f, CoverGap = 16f, NameSize = 24f, NameLine = 32f, Top = 16f, CommandH = 48f, CommandBottom = 8f,
        Target = WinUiDetailRules.Target, Disc = 32f, DiscSlop = 0f,
    };
    static readonly WinUiLibraryPaneLayout s_wide = new()
    {
        Touch = false, Wide = true, Cover = 128f, CoverGap = 18f, NameSize = 32f, NameLine = 44f, Top = 8f, CommandH = 56f, CommandBottom = 12f,
        Target = WinUiDetailRules.Target, Disc = 32f, DiscSlop = 0f,
    };
    static readonly WinUiLibraryPaneLayout s_touchStacked = s_touch with { Stacked = true }, s_narrowStacked = s_narrow with { Stacked = true };

    /// <summary>The form for <paramref name="facts"/> (the column's: its content tier, the window's window tier); the wide one where no frame resolved the
    /// tiers.</summary>
    public static WinUiLibraryPaneLayout Of(in TierFacts facts)
    {
        if (facts.Policy is not { } policy) return s_wide;
        bool stacked = policy.IndexOfRung(RoomRung) >= 0 && !facts.Rung(RoomRung);
        if (facts.Window == WidthTier.Compact) return stacked ? s_touchStacked : s_touch;
        return facts.Content != WidthTier.Compact ? s_wide : stacked ? s_narrowStacked : s_narrow;
    }

    /// <summary>What of the head's buttons the bar has <paramref name="room"/> for beside the name: the play button and the link (<paramref name="row"/>, what a head asks
    /// for that takes them along; a DIP more than its plan does, so it never gets the other answer), or a disc for the one (<paramref name="disc"/>) and the link, or that
    /// with no word on the link. A form comes back once the hold is there too; <paramref name="now"/> is the form before.</summary>
    public static WinUiLibraryBarEnd BarEnd(float room, float row, float disc, WinUiLibraryBarEnd now)
        => room - row >= CommonShyHeaderRules.TitleRoom + 1f + (now == WinUiLibraryBarEnd.Row ? 0f : CommonShyHeaderRules.RoomHold) ? WinUiLibraryBarEnd.Row
            : room - disc >= WinUiLibraryPaneRules.BarName + (now == WinUiLibraryBarEnd.Glyph ? CommonShyHeaderRules.RoomHold : 0f) ? WinUiLibraryBarEnd.Link
            : WinUiLibraryBarEnd.Glyph;

    /// <summary>The column's line: the album pane's lead for the window's tier.</summary>
    public static float LeadOf(in TierFacts facts)
        => facts.Policy is not null && facts.Window == WidthTier.Small ? WinUiLibraryPaneRules.SmallLead : WinUiLibraryPaneRules.Lead;
}
