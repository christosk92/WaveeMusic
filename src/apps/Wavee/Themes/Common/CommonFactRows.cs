// ── Themes/Common/CommonFactRows.cs — a podcast's label / value list ("Publisher", "Schedule", "Order") while its facts still come ──────────────────
//
// What Spotify says of the show lands with the page. Its schedule does not: it is told by the episodes' dates, which land after it, and its row stands between two that
// are there. Each row has its own place, the others make room, and the one that joins fades in there. What the list is first drawn with is simply there.
// How a row looks is the structure's (`cells`); this holds what is common to WinUI's and Zune's.

using System.Collections.Immutable;
using FluentGpu.Dsl;
using FluentGpu.Hooks;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

/// <summary>The label / value list of a podcast (see the file header).</summary>
internal static class CommonFactRows
{
    /// <param name="cells">A row's label and value (a static method: the list compares it by reference).</param>
    /// <param name="rowGap">The gap between the rows; <paramref name="colGap"/>: between a label and its value.</param>
    public static Element Of(string key, ImmutableArray<PodcastFact> facts, float rowGap, float colGap, Func<PodcastFact, Element[]> cells)
        => Embed.Comp(new Props(facts, rowGap, colGap, cells), static () => new Host()) with { Key = key };

    sealed record Props(ImmutableArray<PodcastFact> Facts, float RowGap, float ColGap, Func<PodcastFact, Element[]> Cells)
    {
        public bool Equals(Props? o) => o is not null && RowGap == o.RowGap && ColGap == o.ColGap && ReferenceEquals(Cells, o.Cells) && Facts.AsSpan().SequenceEqual(o.Facts.AsSpan());
        public override int GetHashCode() => HashCode.Combine(Facts.Length, RowGap, ColGap);
    }

    sealed class Host : Component
    {
        /// <summary>The labels the list was first drawn with.</summary>
        string[]? _stood;

        public override Element Render()
        {
            var p = UseProps<Props>();
            _stood ??= [.. p.Facts.Select(static f => f.Label)];
            var rows = new Element[p.Facts.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var fact = p.Facts[i];
                rows[i] = new BoxEl
                {
                    Key = "fact:" + fact.Label, Direction = 0, Gap = p.ColGap, MinWidth = 0f,
                    Layout = Array.IndexOf(_stood, fact.Label) >= 0 ? Design.Reveal.Shift : Design.Reveal.Join, Children = p.Cells(fact),
                };
            }
            return new BoxEl { Direction = 1, Gap = p.RowGap, MinWidth = 0f, Children = rows };
        }
    }
}
