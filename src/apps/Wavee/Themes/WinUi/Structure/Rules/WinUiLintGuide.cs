// ── Themes/WinUi/Structure/Rules/WinUiLintGuide.cs — where WinUI's edges belong, for the `--inspect` lint (P6 W0) ────────────────────
//
// The numbers are the frame record's (`WinUiTiers.Frame(window)`): every page's content starts at the content card's left edge plus the
// tier's inset (16 / 24 / 36 / 48) and ends at its mirror. The guide only DESCRIBES those edges as `LintEdge` data (core resolves them
// against the scene by key); it measures nothing and lays nothing out. An edge whose key no node carries is skipped, so the guide is inert
// over the Classic stand-in and starts checking as the family lanes key their WinUI views (`WinUiFrameLayout.PageTitleKey`).
//
// THE POLICIES say what WinUI means where a rule would guess: Home's facet words are a stock SelectorBar, whose items pad their words 12 in
// from the page column (W-Home draws "All" one item padding right of the greeting), so `align.inset` there is intended (`Allow`). Search's
// hit rows (a ListView) and its facet SelectorBar pad their items' content inside the item's plate, which starts on the column (`ItemPlate`,
// W-Search). Card grids are NOT declared: W-Search and W-Artist draw the cards' art flush with the heading above them.

using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's edge expectations for the lint.</summary>
public sealed class WinUiLintGuide : IThemeLintGuide
{
    /// <summary>The lint rule names the edges report under.</summary>
    private const string Gutter = "gutter";

    /// <summary>How far an edge may be off: a DIP, the audit's measuring precision.</summary>
    private const float Tolerance = 1f;

    /// <inheritdoc />
    public IReadOnlyList<LintEdge> Edges(LintContext context)
    {
        float inset = WinUiTiers.Frame(context.Window).InsetX;
        RectF content = context.RectOf(WinUiFrameLayout.ContentKey) ?? new RectF(0f, 0f, context.WindowW, context.WindowH);

        // The page title sits on the content inset (W-Tiers "Content inset": 16 / 24 / 36 / 48 left and right): the page column's ink line.
        // The library's column stands on the same line (W-LibraryList, the owner's 2026-11-15 "not aligning"): the navigator's sort and count, and a
        // list row's art, whose plate hangs left of it.
        return
        [
            new LintEdge(Gutter, "page.title", "the page title", LintSide.Left, content.X + inset, Tolerance,
                Keys: [WinUiFrameLayout.PageTitleKey], Column: true),
            new LintEdge(Gutter, "library.sort", "the library's sort", LintSide.Left, content.X + inset, Tolerance, Keys: [LibrarySortKey], Column: true),
            new LintEdge(Gutter, "library.count", "the library's count", LintSide.Left, content.X + inset, Tolerance, Keys: [LibraryCountKey], Column: true),
            new LintEdge(Gutter, "library.row", "a library row's art", LintSide.Left, content.X + inset, Tolerance, Keys: [LibraryRowKey], Column: true),
        ];
    }

    /// <summary>The library navigator's sort (`WinUiLibraryControls`), its count and a list row's content (`ClassicLibraryPage` under WinUI's leads).</summary>
    private const string LibrarySortKey = "lib:sort", LibraryCountKey = "lib:count", LibraryRowKey = "lib:row";

    /// <summary>Home's facet words (the key `WinUiHomeFacetRow` gives the SelectorBar's box).</summary>
    private const string FacetWordsKey = "home:facet:words";

    /// <summary>The search page's hit rows (`WinUiSearchBody`) and its facet SelectorBar (`WinUiSearchPage`).</summary>
    private const string SearchHitKey = "hit:", SearchFacetsKey = "facets";

    /// <summary>The intents, built once: none depends on the window.</summary>
    private static readonly LintPolicy[] s_policies =
    [
        new(LintIntent.Allow, Wavee.HomeUi.SpineShelfView.SpineKey, Wavee.HomeUi.SpineShelfView.SpineLintReason, Rule: "text.clip"),
        new(LintIntent.Allow, FacetWordsKey,
            "the facet words are a stock SelectorBar: each item pads its words in from the column (W-Home draws 'All' one item padding right of the greeting)",
            Rule: "align.inset"),
        new(LintIntent.ItemPlate, SearchHitKey,
            "search hits are ListView rows: the row's hover plate starts on the column and pads the art in (W-Search draws the song rows' art 8 right of 'Songs')"),
        new(LintIntent.ItemPlate, SearchFacetsKey,
            "the search facets are a stock SelectorBar: each item pads its words in from the column (W-Search draws 'All' one item padding right of 'Results for')"),
        new(LintIntent.Allow, ListPillKey,
            "a ListView row's selection pill stands in its plate's margin, 8 left of the column the row's art stands on, as the pivot's pill hangs (W-LibraryList)",
            Rule: "align.inset"),
        new(LintIntent.Allow, CardRingKey,
            "a grid card's selection ring is the card's plate: it hangs the card's padding left of the column its cover stands on, as a row's plate hangs (W-Library)",
            Rule: "align.inset"),
        new(LintIntent.Allow, HeaderRuleKey,
            "a list's column header draws its rule across the row plates under it, so where the plates hang left of the column (the library's Your Episodes, as a ListView row's) the rule hangs with them",
            Rule: "align.inset"),
        new(LintIntent.RepeatOk, GoOnlineKey,
            "offline plan 10.7 and the OfflineVacancies board: in Offline mode the vacancy's first action is Go online, beside the strip's own Go online (10.2)"),
    ];

    /// <summary>The offline vacancy's Go online (`WinUiOfflineVacancy`), shown only in Offline mode.</summary>
    private const string GoOnlineKey = "offline-vacancy:go-online";

    /// <summary>The stock ListView row's selection pill (`SelectorVisualsBound.AccentPill`) and a bound grid card's selection ring (its plate).</summary>
    private const string ListPillKey = "lv-pill", CardRingKey = "ic-ring";

    /// <summary>The track table's column-header rule (`WinUiTrackChrome`'s header band).</summary>
    private const string HeaderRuleKey = "winui.list.header-rule";

    /// <inheritdoc />
    public IReadOnlyList<LintPolicy> Policies(LintContext context) => s_policies;
}
