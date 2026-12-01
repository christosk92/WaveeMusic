// ── Home/Model.cs — CORE (owner A1, wave 1) ─────────────────────────────────────────────────────────────────────────
//
// Role: CORE
// Owner: A1
// Wave: 1
// Budget: n/a
// Spec: docs/plans/wavee/home-redesign-implementation.md "Workstream H", Appendix A/B;
//        docs/plans/wavee/home-redesign/06-facet-design.md
//
// Ground-up rebuild of the Home presentation model (plan: no reference to the old HomeComposer / HomeFeedView /
// HomeGroup / HomeSectionView / … types — read only to learn data contracts). This file is the pure data shape every
// other Wavee.HomeUi file builds on:
//   • SectionInput — one server band, read straight off SectionTable/HomeTable through SectionReader.
//   • Zone         — one rendered chapter of the screen (ZonePlanner's / PodcastPlanner's output).
//   • ScreenModel  — the whole screen for one facet.
// SectionReader is the ONLY code in this namespace that touches the entity tables directly; ZonePlanner,
// PodcastPlanner and the UI layer consume SectionInput/Zone/HomeCard and never read a table column themselves.

using Wavee;

namespace Wavee.HomeUi;

/// <summary>What a rendered chapter of the Home screen is. One member per template on the zone→controls sheet
/// (plan "Zone → controls → metrics").</summary>
public enum ZoneKind : byte
{
    Daylist, RecentGrid, CoverShelf, WideTiles, ReleaseList, SpineShelf, MixedCovers, RadioShelf,
    BrowseTiles, EpisodeLead, ContinueEpisodes, ShowGrid, VideoTiles, EpisodeRows, PodcastGroups, EmptyFacet,
    /// <summary>Colour-plate mixes ("Soundtrack your Monday afternoon", format <c>descripto</c>): flat plates with the mix name (home-gap P6).</summary>
    MoodPlates,
    /// <summary>Audiobooks as books: author, rating, length and what the plan covers under each cover (home-gap P8).</summary>
    BookShelf,
    /// <summary>A personal set ("Made For"): one lead card (its header art, name, line and Play) beside a small grid of the rest (Home rhythm A).</summary>
    LeadGrid,
    /// <summary>Small tiles with the cover beside the text, two to five columns by width (Home rhythm A: top mixes, station lists).</summary>
    CompactGrid,
    /// <summary>A row of round covers, the name centred under each (Home rhythm A: artist sets and artist stations).</summary>
    ArtistCircles,
    /// <summary>One capped row of cards, two title lines, "See all N" instead of a sideways scroll (Home rhythm A: long mixed lists, shows).</summary>
    CappedShelf,
    /// <summary>A followed artist's new release as one spotlight card (cover, words, canvas, song previews), a run of them as its pages
    /// (Home/ReleaseSpotlight). <see cref="Zone.Clusters"/> carries one cluster per release: its album card and its preview songs.</summary>
    ReleaseSpotlight,
}

/// <summary>One server band, read straight off <see cref="SectionTable"/> by <see cref="SectionReader"/>. Never
/// mutated after it is built — a new server answer is a new array from <see cref="SectionReader.Read"/>.
/// <para><see cref="Preview"/> is D2's <c>feedBaselineLookup</c> enrichment: up to five thin Track cards for a
/// <see cref="SectionKind.HomeBaseline"/> band (<c>Edges.SectionPreviewTracks</c>), empty until the lookup answers
/// and empty forever for every other band kind. <see cref="ZonePlanner"/>'s <c>ClusterFold</c> is the one reader.</para></summary>
public sealed record SectionInput(int Slot, string Uri, string? Title, string? Subtitle, SectionKind Kind,
    IReadOnlyList<HomeCard> Cards, int TotalCount, IReadOnlyList<HomeCard> Preview)
{
    /// <summary>The wire's <c>data.__typename</c> as sent ("HomeGenericSectionData"), "" when no Home fold wrote it.
    /// <see cref="Kind"/> is the folded form; this keeps an unknown typename visible (pinned-home design 2.1).</summary>
    public string TypeName { get; init; } = "";
    /// <summary>The title template (<c>translatedBaseText</c>, "More like {0}"). An opaque identity token
    /// (<c>SectionIdentity</c>): hashed, never matched against words, never displayed.</summary>
    public string? TitleBase { get; init; }
    /// <summary>The server's <c>iconName</c> ("" in every capture so far).</summary>
    public string? Icon { get; init; }
    /// <summary>The header entity: an artist ("For fans of {0}"), a show or book ("More like {0}"), a genre.</summary>
    public string? HeaderUri { get; init; }
    public string? HeaderName { get; init; }
    public string? HeaderImage { get; init; }
    /// <summary>The header entity's dark colour (ARGB), 0 for none.</summary>
    public uint HeaderAccent { get; init; }
}

/// <summary>One rendered chapter of the Home screen. <see cref="Lead"/> is the wide/2-cell lead item (Discover
/// Weekly, the first radio station with a header image, a podcast's newest video episode); <see cref="Clusters"/> is
/// only set for <see cref="ZoneKind.SpineShelf"/>/<see cref="ZoneKind.PodcastGroups"/>.</summary>
public sealed record Zone(ZoneKind Kind, string Key, string? Title, string? Subtitle, IReadOnlyList<HomeCard> Items,
    HomeCard? Lead = null, IReadOnlyList<ZoneCluster>? Clusters = null, int SectionSlot = -1, int TotalCount = 0)
{
    /// <summary>The thing the section hangs off ("Popular with listeners of {show}", "More like {book}"): its uri, name and
    /// cover, from the section's <c>headerEntity</c>. Null when the section has none; the header then draws the plain title.</summary>
    public HeaderEntity? Header { get; init; }
}

/// <summary>A section's header entity as a chapter header draws it: the lead words of the title (the title with the entity's
/// name taken off its end: "More like"), the name as a link, the cover.</summary>
public sealed record HeaderEntity(string Uri, string Name, string? Image, string Lead)
{
    /// <summary>The entity of <paramref name="s"/> when its title ends with the entity's name (the template filled with it), else
    /// null: a title that does not name the entity keeps its plain form.</summary>
    public static HeaderEntity? Of(SectionInput s)
    {
        if (s.HeaderUri is not { Length: > 0 } uri || s.HeaderName is not { Length: > 0 } name || s.Title is not { Length: > 0 } title) return null;
        if (!title.EndsWith(name, StringComparison.Ordinal) || title.Length == name.Length) return null;
        string lead = title[..^name.Length].TrimEnd();
        return lead.Length == 0 ? null : new HeaderEntity(uri, name, s.HeaderImage, lead);
    }
}

/// <summary>One item of a <see cref="ZoneKind.SpineShelf"/> (a card and its preview songs) or a <see cref="ZoneKind.PodcastGroups"/> card
/// zone — "More like {Name}" / "For fans of {Name}" / "Popular with listeners of {Name}". Named <c>ZoneCluster</c>,
/// not <c>Cluster</c>: a protobuf <c>Cluster</c> type already exists in this codebase.
/// <para><see cref="Header"/> (D2) is the card the cluster itself opens to — the baseline section's own card (a
/// playlist or an album); <see cref="Rows"/> is what plays FROM that context (D2's preview tracks for a
/// <see cref="SectionKind.HomeBaseline"/> band, a show's episodes for a podcast group). Null for the pre-D2 rows a
/// singleton/untitled fold produced, which open nothing of their own.</para></summary>
public sealed record ZoneCluster(string Over, string Name, IReadOnlyList<HomeCard> Rows,
    IReadOnlyList<HomeCard>? FooterShows = null, int FooterSectionSlot = -1, int FooterTotal = 0, HomeCard? Header = null)
{
    /// <summary>Why the cluster is here as an entity ("For fans of {artist}"): the artist's uri, name and picture from the section's
    /// <c>headerEntity</c>, the reason line's lead words before the name. Null for a reason with no entity ("Based on your recent listening").</summary>
    public HeaderEntity? Reason { get; init; }
}

/// <summary>One facet-pivot word (or its Following sub-chip), read off <see cref="Home.ChipIds"/>/etc.</summary>
public sealed record ChipInput(string Id, string Label, string? SubId, string? SubLabel);

/// <summary>The whole Home screen for one facet — <see cref="ZonePlanner.Plan"/>'s (or PodcastPlanner's) output plus
/// the chrome the facet row needs.</summary>
public sealed record ScreenModel(string Facet, IReadOnlyList<Zone> Zones, string Greeting, IReadOnlyList<ChipInput> Chips);

/// <summary>Every zone chapter title / caption the plan's copy sheet names, so <see cref="ZonePlanner"/> and
/// PodcastPlanner never hardcode an English string (locale-ready; the loc catalog hands one of these in).</summary>
public sealed record ZoneTitles(
    string MadeForYou, string BecauseYouLike, string MoreForYou, string RadioAndMixes, string Browse,
    string JumpBackIn, string RecentlyPlayed, string NewEpisodes, string ContinueListening,
    string VideosYouMightLike, string EpisodesYouMightLike, string BecauseYouListenTo, string FromArtistsYouFollow,
    string YourShows, string ShowsYouMightLike);

/// <summary>Reads <see cref="SectionInput"/>/<see cref="ChipInput"/> off the live tables. The only file in
/// Wavee.HomeUi that touches <c>HomeTable</c>/<c>SectionTable</c> columns; everything downstream is pure.</summary>
public static class SectionReader
{
    static readonly SectionInput[] s_none = [];
    static readonly ChipInput[] s_noChips = [];

    sealed class RowCache
    {
        public uint HomeVersion = uint.MaxValue;
        public uint SectionEdgeVersion = uint.MaxValue;
        public uint CardFold = uint.MaxValue;
        public SectionInput[] Sections = [];
    }

    sealed class SectionCache
    {
        public uint CardVersion = uint.MaxValue;
        public HomeCard[] Cards = [];
    }

    // Keyed by row slot: one Home row per facet, one Section row per band. Small (≤ a handful of facets, ≤ ~40
    // sections each), so a dictionary miss is the cold path and a hit allocates nothing.
    static readonly Dictionary<int, RowCache> s_rows = new();
    static readonly Dictionary<int, SectionCache> s_sections = new();
    static Scope? s_scope;

    // Slots and versions restart with every Entities.Boot (sign-out/in, a test's fresh scope), so a memo from the
    // previous scope would hand back the old store's cards under a matching (slot, version).
    static void EnsureScope()
    {
        if (ReferenceEquals(s_scope, Entities.Current)) return;
        s_rows.Clear();
        s_sections.Clear();
        s_scope = Entities.Current;
    }

    /// <summary>This facet's bands, in server order. Memoized per (row slot, <see cref="Home.Version"/>,
    /// <see cref="Home.SectionVersion"/>): a render that hits between two feed answers gets the same array back with
    /// no rebuild, and a feed refresh that touches nothing (a duplicate poll) is a no-op past the version check.</summary>
    public static IReadOnlyList<SectionInput> Read(Home h)
    {
        if (!h.IsValid) return s_none;
        EnsureScope();
        if (!s_rows.TryGetValue(h.Slot, out var cache)) s_rows[h.Slot] = cache = new RowCache();

        uint hv = h.Version, sv = h.SectionVersion;
        var slots = h.SectionSlots;
        // A band's cards land on the SectionCards edge after the Home row itself publishes, without bumping either
        // Home version — so the memo key folds every band's card version in too. D2's previews land later still,
        // off a SEPARATE request (FetchEdge.HomePreviews) — folded in the same way, or a baseline band that answered
        // before its lookup would hand out a stale, preview-less SectionInput forever.
        uint fold = 17;
        for (int i = 0; i < slots.Length; i++)
        {
            var section = new Section(slots[i]);
            fold = fold * 31 + section.CardVersion;
            fold = fold * 31 + section.PreviewVersion;
        }
        // Presentation mode redacts the account's name from Spotify's own titles ("Made For <name>"): a SUBSCRIBING read, so
        // the bands re-read when a recording or a listing shot turns it on or off.
        fold = fold * 31 + (Diagnostics.StoreShot.Presenting.Value ? 1u : 0u);
        if (cache.HomeVersion == hv && cache.SectionEdgeVersion == sv && cache.CardFold == fold) return cache.Sections;

        // Always a fresh array: a published ScreenModel may still hold the previous one.
        var result = new SectionInput[slots.Length];
        for (int i = 0; i < slots.Length; i++) result[i] = Of(new Section(slots[i]));

        cache.Sections = result;
        // Phase 0's identity log (Home/Board/HomeIdentLog.cs): every answer read is noted; it upserts per (day, facet,
        // section), so the reads a landing card or preview causes refine the line instead of adding one.
        HomeIdentLog.Note(h.FacetId.IsEmpty ? "" : Entities.Strings.Resolve(h.FacetId), result, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cache.HomeVersion = hv;
        cache.SectionEdgeVersion = sv;
        cache.CardFold = fold;
        return result;
    }

    /// <summary>One band, read fresh off the tables (no memo — <see cref="Read"/> is the memoized entry point; this
    /// is also what test fixtures call to turn a committed <see cref="Section"/> into a <see cref="SectionInput"/>
    /// without staging a whole Home row).</summary>
    public static SectionInput Of(Section s)
    {
        // A facet's band row is `<uri>#<facet>` (Home.FacetSectionMark): the input speaks for the section, so its uri is the bare one.
        string uri = s.Id is { IsEmpty: false } id ? Home.SectionUriOf(id.Text) : "";
        string? title = s.TitleId.IsEmpty ? null : Entities.Strings.Resolve(s.TitleId);
        string? subtitle = s.SubtitleId.IsEmpty ? null : Entities.Strings.Resolve(s.SubtitleId);
        var cards = CardsOf(s);
        string? headerName = TextOrNull(s.HeaderNameId);
        title = FillTemplate(title, headerName, cards);
        if (Diagnostics.StoreShot.Presenting.Peek()) { title = Diagnostics.StoreShot.RedactAccount(title); subtitle = Diagnostics.StoreShot.RedactAccount(subtitle); }
        return new SectionInput(s.Slot, uri, title, subtitle, s.Kind, cards, s.Total, PreviewOf(s))
        {
            TypeName = s.TypeNameId.IsEmpty ? "" : Entities.Strings.Resolve(s.TypeNameId),
            TitleBase = TextOrNull(s.TitleBaseId),
            Icon = TextOrNull(s.IconId),
            HeaderUri = TextOrNull(s.HeaderUriId),
            HeaderName = headerName,
            HeaderImage = TextOrNull(s.HeaderImageId),
            HeaderAccent = s.HeaderAccent,
        };

        static string? TextOrNull(FluentGpu.Foundation.StringId id) => id.IsEmpty ? null : Entities.Strings.Resolve(id);
    }

    /// <summary>A title the server sent as its bare template (<c>transformedLabel: null</c>: "New episode from {0}") filled the
    /// way the server fills the rest: the header entity's name, or, when the header is an <c>UnknownType</c> (the live
    /// episode spotlight), the name the lead card hangs off (an episode's show, else the card's owner). With nothing to fill
    /// it, the placeholder and the words that lead into it are kept out of sight: the template's own text up to the slot.
    /// Structure only; no words are matched.</summary>
    internal static string? FillTemplate(string? title, string? headerName, IReadOnlyList<HomeCard> cards)
    {
        if (title is null) return null;
        int placeholder = title.IndexOf("{0}", StringComparison.Ordinal);
        if (placeholder < 0) return title;
        string? fill = headerName;
        for (int i = 0; string.IsNullOrWhiteSpace(fill) && i < cards.Count; i++)
        {
            var c = cards[i];
            if (c.IsBlank) continue;
            fill = c.ShowName ?? c.OwnerName;
        }
        if (!string.IsNullOrWhiteSpace(fill)) return title.Replace("{0}", fill, StringComparison.Ordinal);
        string head = title[..placeholder].TrimEnd();
        return head.Length > 0 ? head : null;
    }

    static IReadOnlyList<HomeCard> CardsOf(Section s)
    {
        EnsureScope();
        if (!s_sections.TryGetValue(s.Slot, out var cache)) s_sections[s.Slot] = cache = new SectionCache();
        uint cv = s.CardVersion;
        if (cache.CardVersion == cv) return cache.Cards;

        var targets = s.CardSlots;
        var kinds = s.CardKinds;
        int n = Math.Min(targets.Length, kinds.Length);
        var cards = new HomeCard[n];   // fresh: an earlier SectionInput may still hold the previous array
        for (int i = 0; i < n; i++) cards[i] = new HomeCard(new EntityRef(kinds[i].Kind, targets[i]), s.Slot);

        cache.Cards = cards;
        cache.CardVersion = cv;
        return cards;
    }

    /// <summary>D2's preview rows (<c>Edges.SectionPreviewTracks</c>): up to five thin Track cards, rank order. Not
    /// memoized on its own — <see cref="Read"/>'s fold already keys on <see cref="Section.PreviewVersion"/>, so a
    /// section object built between two lookup answers gets a fresh read here for free.</summary>
    static IReadOnlyList<HomeCard> PreviewOf(Section s)
    {
        var targets = s.PreviewSlots;
        if (targets.Length == 0) return [];
        var cards = new HomeCard[targets.Length];
        for (int i = 0; i < targets.Length; i++) cards[i] = new HomeCard(new EntityRef(EntityKind.Track, targets[i]), s.Slot);
        return cards;
    }

    /// <summary>This facet's chip strip, top-level words paired with their Following sub-chip when one hangs under
    /// them (06-facet-design.md §2.3: at most one sub-chip per word today, but the walk tolerates more and keeps the
    /// first). Not memoized — the chip strip changes only on a facet switch, which already rebuilds the whole
    /// screen.</summary>
    public static IReadOnlyList<ChipInput> Chips(Home h)
    {
        if (!h.IsValid) return s_noChips;
        var ids = h.ChipIds;
        var labels = h.ChipLabels;
        var parents = h.ChipParents;
        int n = Math.Min(ids.Length, Math.Min(labels.Length, parents.Length));
        if (n == 0) return s_noChips;

        var list = new List<ChipInput>(n);
        for (int i = 0; i < n; i++)
        {
            if (parents[i] != -1) continue;                       // a sub-chip: folded into its parent below
            string id = Entities.Strings.Resolve(ids[i]);
            string label = Entities.Strings.Resolve(labels[i]);
            string? subId = null, subLabel = null;
            for (int j = 0; j < n; j++)
            {
                if (parents[j] != i) continue;
                subId = Entities.Strings.Resolve(ids[j]);
                subLabel = Entities.Strings.Resolve(labels[j]);
                break;
            }
            list.Add(new ChipInput(id, label, subId, subLabel));
        }
        return list;
    }

    /// <summary>The server's transformed greeting, else a local-clock fallback ("Good morning/afternoon/evening") so
    /// the hero eyebrow is always renderable even before the first answer lands (parity with the old
    /// <c>HomeFeedReadiness</c> rule that a placeholder must never be a blank string).</summary>
    public static string Greeting(Home h)
    {
        if (h.IsValid && !h.GreetingId.IsEmpty) return Entities.Strings.Resolve(h.GreetingId);
        int hour = DateTime.Now.Hour;
        return hour switch
        {
            >= 4 and < 12 => "Good morning",
            >= 12 and < 17 => "Good afternoon",
            _ => "Good evening",
        };
    }
}
