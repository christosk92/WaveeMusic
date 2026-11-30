namespace Wavee;

public enum CatalogSuggestionKind : byte { Track, Artist, Album, Playlist, Genre, Episode, Podcast, Audiobook, User }

public sealed record CatalogSuggestion(CatalogSuggestionKind Kind, EntityUri Uri, string Title,
    string? Subtitle = null, string? ImageUrl = null, AlbumKind? ReleaseKind = null);

public sealed record CatalogSuggestions(IReadOnlyList<string> Queries, IReadOnlyList<CatalogSuggestion> Items)
{
    public static CatalogSuggestions Empty { get; } = new([], []);
}
