// ── Theming/Contracts/StageArtistPaneProps.cs ──────────────────────────────────────────────────────────────────────
// the props of the full-screen player's Artist panel: who is playing, and what is known of the song
//
// Role: CONTRACT

namespace Wavee.Theming.Contracts;

/// <summary>The props of <see cref="ViewKeys.StageArtistPane"/>. Each <c>Func</c> subscribes to the entity tables it reads, so a
/// section re-renders only when its own tables publish; a null answer is "no section" (the pane leaves no gap for it).</summary>
public sealed record StageArtistPaneProps
{
    public required Stage.StageCtx Stage { get; init; }

    /// <summary>The artist and track the pane shows (the rail's resolver); subscribes to the track key, the scope and the credits edge.</summary>
    public required Func<StageArtistTarget> Target { get; init; }

    /// <summary>What it says of a song without an artist's page (a file of your own): the line under the song's name.</summary>
    public required Func<string> Unlisted { get; init; }

    /// <summary>Ask for what the pane paints once per (artist, track, scope): the overview, the popular and related edges, the credits.</summary>
    public required Action<int, int> Demand { get; init; }

    public required Func<int, StageArtistHeaderFacts?> Header { get; init; }

    /// <summary>The About block for an artist slot; a bio link opens through <see cref="OpenLink"/>.</summary>
    public required Func<int, StageArtistAboutFacts?> About { get; init; }

    /// <summary>What is known of the playing song, one short fact each: its plays, its year, its album, its tempo and key, how it is streamed, that its
    /// lyrics are timed. Empty while nothing is known.</summary>
    public required Func<IReadOnlyList<string>> Facts { get; init; }

    /// <summary>The track's credits grouped by person, for a track slot.</summary>
    public required Func<int, IReadOnlyList<Stage.ArtistRules.CreditPerson>?> Song { get; init; }

    public required Func<int, StageArtistPopularFacts> Popular { get; init; }

    public required Func<int, IReadOnlyList<StageArtistCityRow>?> Cities { get; init; }

    public required Func<int, StageArtistFansFacts> Fans { get; init; }

    /// <summary>Ask for the top tracks' rows / the related artists' identities (run once per edge version).</summary>
    public required Action<int> EnsurePopular { get; init; }

    public required Action<int> EnsureRelated { get; init; }

    /// <summary>Open an artist page (closes the stage first); the first argument is the shared-element <c>Begin</c>.</summary>
    public required Action<Action<string>?, int> GoToArtist { get; init; }

    /// <summary>Open a bio link (closes the stage first); the second argument is the link's key.</summary>
    public required Action<Action<string>?, string> OpenLink { get; init; }
}

/// <summary>The artist the pane shows. <paramref name="Valid"/> false = the song has no artist's page (<see cref="StageArtistPaneProps.Unlisted"/>).</summary>
public readonly record struct StageArtistTarget(bool Valid, int Artist, int Track, uint Epoch);

/// <summary>The header band's facts.</summary>
/// <param name="Name">The artist's name.</param>
/// <param name="Verified">Show the verified badge.</param>
/// <param name="Meta">"listeners · rank", "" when neither is known.</param>
/// <param name="TourEyebrow">The tour line's eyebrow, "" when it has none.</param>
/// <param name="TourHeadline">The tour headline, null when there is no tour line.</param>
/// <param name="Uri">The artist's uri, "" when it has none (no Follow button).</param>
/// <param name="PhotoUrl">The header photo's url (null: the artwork's placeholder).</param>
public sealed record StageArtistHeaderFacts(string Name, bool Verified, string Meta, string TourEyebrow, string? TourHeadline, string Uri, string? PhotoUrl);

/// <summary>The About block's facts.</summary>
/// <param name="Bio">The whole biography (rich text), "" when there is none.</param>
/// <param name="BioChars">The bio's plain-text length (asked once per bio).</param>
/// <param name="GalleryUrls">The gallery strip's photo urls (at most the pane's tile count).</param>
public sealed record StageArtistAboutFacts(string Bio, int BioChars, IReadOnlyList<string?> GalleryUrls);

/// <summary>The Popular list's facts. <paramref name="Epoch"/> and <paramref name="Version"/> key the pane's one demand effect.</summary>
public sealed record StageArtistPopularFacts(uint Epoch, uint Version, bool ShowArt, IReadOnlyList<StageArtistPopularRow> Rows);

/// <summary>One Popular row.</summary>
/// <param name="Index">Its place in the chart (0-based).</param>
/// <param name="Now">It is the playing track.</param>
/// <param name="Playing">It is the playing track and playback runs.</param>
/// <param name="ImageUrl">The cover's url, null with the artwork hidden or none.</param>
/// <param name="Title">The title.</param>
/// <param name="Explicit">Show the explicit badge.</param>
/// <param name="Plays">The play-count label, "" when unknown.</param>
/// <param name="Duration">The duration clock, "" when unknown.</param>
/// <param name="Click">Play the chart from this row (the deck row toggles).</param>
public sealed record StageArtistPopularRow(int Index, bool Now, bool Playing, string? ImageUrl, string Title, bool Explicit, string Plays, string Duration, Action Click);

/// <summary>One "Where people listen" row.</summary>
/// <param name="City">The city's name.</param>
/// <param name="Listeners">The compact listener count.</param>
/// <param name="Fraction">Its share of the loudest city, 0..1.</param>
public readonly record struct StageArtistCityRow(string City, string Listeners, float Fraction);

/// <summary>The "Fans also like" facts. <paramref name="Total"/> is every related artist (the fit counts against it); <paramref name="Fans"/>
/// are the ones with a name, in order.</summary>
public sealed record StageArtistFansFacts(uint Epoch, uint Version, int Total, IReadOnlyList<StageArtistFan> Fans);

/// <summary>One related artist.</summary>
public readonly record struct StageArtistFan(int Slot, string Name, string? ImageUrl);
