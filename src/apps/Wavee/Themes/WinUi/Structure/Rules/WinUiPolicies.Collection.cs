// ── Themes/WinUi/Structure/Rules/WinUiPolicies.Collection.cs — what WinUI decides for the library ──────────────────────────
//
// The collection hook of `WinUiPolicies` (see its header). The picked design ("album head", owner 2026-12-30) marks the library's lists: a dot on a podcast
// with a new episode, how far each book is (`Views\Library\WinUiLibraryMarks.cs`). The core asks for what the marks are made of only because this says so.

using Wavee.Theming;

namespace Wavee.Themes.WinUi;

public static partial class WinUiPolicies
{
    static partial void CollectionPolicy(WinUiParameters parameters, ref LibraryTierPolicy libraryTiers)
        => libraryTiers = libraryTiers with { NewEpisodeMarks = true, BookProgressMarks = true };
}
