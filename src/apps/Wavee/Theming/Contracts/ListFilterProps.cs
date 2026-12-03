// ── Theming/Contracts/ListFilterProps.cs — a playlist's own filter bar (the list's chips and its Notes toggle) ──────────────────────
//
// Some lists carry their own views and their own row notes (Your Top Songs 2026: "Performances", "Discoveries", "New music", "Timeline",
// "Deep cuts", and a note per song). The core host (`ListChipBar`, Entities/Playlist.Filters.cs) keeps the chip session, the read behind a
// chip and the Notes setting; the structure draws the bar it is handed: the Notes toggle first (when the list writes notes), a divider, "All"
// and the chips, and, while a chip is on, one caption line under them that says what the chip shows.

using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class ViewKeys
{
    /// <summary>A playlist's own filter bar: [Notes toggle | ] All · the list's chips, and the selected chip's caption under them. Mounted by the
    /// core list chip host. Props: <see cref="ListFilterBarProps"/>.</summary>
    public static readonly ViewKey<ListFilterBarProps> ListFilterBar = new("List.FilterBar");
}

/// <summary>The props of <see cref="ViewKeys.ListFilterBar"/>.</summary>
public sealed record ListFilterBarProps
{
    /// <summary>The caption line's height under the rail while a chip is on: what the bar adds to its host's chrome then (the rail itself is
    /// <c>Controls.ChipRailExtent</c>).</summary>
    public const float CaptionLine = 24f;

    /// <summary>The chips' labels in the list's order (the server's localized text).</summary>
    public required string[] Titles { get; init; }

    /// <summary>Each chip's one-line description (its tooltip), "" where the list gave none. As long as <see cref="Titles"/>.</summary>
    public required string[] Descriptions { get; init; }

    /// <summary>The selected chip's label, or null for "All".</summary>
    public string? Selected { get; init; }

    /// <summary>The rail's scroll key (its offset survives a rebuild).</summary>
    public required string ScrollKey { get; init; }

    /// <summary>The bar rides the page bar between its lead and its tools instead of a row of its own (no caption line there).</summary>
    public bool Inline { get; init; }

    /// <summary>"All" was clicked: the plain list.</summary>
    public required Action SelectAll { get; init; }

    /// <summary>A chip was clicked: its label, or null when the clicked chip is the selected one (re-tapping clears it).</summary>
    public required Action<string?> Select { get; init; }

    /// <summary>The Notes toggle's state, or null when the list writes no notes (no toggle).</summary>
    public bool? NotesOn { get; init; }

    /// <summary>The Notes toggle was clicked.</summary>
    public Action? ToggleNotes { get; init; }

    /// <summary>The selected chip's caption ("Live versions of your top songs · 6 songs"): non-null exactly while a chip is on (the line's room is in the
    /// host's chrome then, "" while it has nothing to say yet); null: no line.</summary>
    public string? Caption { get; init; }

    /// <inheritdoc />
    public bool Equals(ListFilterBarProps? other)
        => other is not null && Inline == other.Inline && NotesOn == other.NotesOn
           && string.Equals(Selected, other.Selected, StringComparison.Ordinal)
           && string.Equals(Caption, other.Caption, StringComparison.Ordinal)
           && string.Equals(ScrollKey, other.ScrollKey, StringComparison.Ordinal)
           && Titles.AsSpan().SequenceEqual(other.Titles) && Descriptions.AsSpan().SequenceEqual(other.Descriptions);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Titles.Length, Selected, NotesOn, Caption, ScrollKey);
}
