// ── Entities/User.UI.cs ────────────────────────────────────────────────────────────────────────────────────────────
// the library's CORE facts and the shared small pieces its pictures read: the persisted view / sort codes, the navigator row's extents, bound subtitle texts, art url and drag payloads, the drag a search hit carries, and the library
// mutation seam (`LibrarySeam`) the shared save/follow affordances read
//
// Role: CORE
// Owner: O
// Wave: 5 (the rails/letters: the 2026-09-17 library rework, waves L1-L2)
// Spec: ch 15 §1-§6, §9 (0.2.9 LibrarySortView.cs, LibraryPage.cs row/card/grip/search-row builders); contract §2.6;
//       library-rework-implementation.md §5.2 (the rails, the letters, the strip, the two subtitle caches)
//
// T10c1 (themes plan 6.1): the PICTURES that lived here are Classic's (`Themes\Classic\Structure\Views\Pages\ClassicLibraryPage*.cs`,
// `ClassicLibraryRails.cs`): the word rails and the view toggle with its trimmed panel, the letter header, the crumb bar, the column grip, the bound
// navigator rows and cards with their grid selection chrome, and the search-row shapes. What stays is what a decision or another page reads.
//
// DELETED IN WAVE L2 (no legacy paths — their consumers went with them): `SortViewPill` / `SortPanel` and their two
// hosts (the word rail replaced the sort pill outright), `DiscoRow` / `DiscoCard` / `DiscoSubtitle` / `AlbumCode` (the
// discography grid pane is gone; `Artist.Reader` stacks art + tracks blocks instead) and `GoToArtistLink` (the reader's
// doorway is a `Controls.Named` icon button). `ViewGlyph` / `IsGridView` / `IsCompactView` STAY: the sidebar's Library
// V3 shares the codes and the view panel still draws the view glyphs.
//
// MOVED IN PODCAST WAVE P1 (podcast-show-rework-implementation.md §5.5): the rail itself — `RailBar`, `RailWord`,
// `RailInk`, `WordRailHost` and the RailWord* metrics — is `Controls.Words` now, shared with the podcast reader.
//
// ZERO ALLOCATION ON A SCROLL FRAME. Every navigator row is an `ItemsView.CreateBound` slot: the template runs ONCE per
// slot and every per-item value is a bind over `BoundItemScope<LibraryNavItem>` (a slot + its row version), so a
// recycle rewrites the slot's item signal and re-fires only those binds — no `List<Element>` per row, no remount.
// Handlers resolve the CURRENT item at invocation (`Peek`), never a mount-time capture.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using static FluentGpu.Dsl.Ui;

namespace Wavee;

/// <summary>One navigator / discography slot: the row's kind and slot plus its row VERSION, so a fact landing on the row
/// changes the item (and re-fires the slot's binds) even though the slot did not move.
/// <para><b>The version is the row's whole re-render trigger.</b> The bound item signal is equality-gated (engine
/// <c>BoundItemsSource.BindItem</c>), so a bind only re-fires when this record CHANGES: whatever a row's text or art
/// reads has to be inside <see cref="Version"/>. <see cref="Of"/> is the plain case — the entity's own row version —
/// and a caller whose row displays a fact off ANOTHER table folds that in itself (the navigator's
/// <c>LibraryPage.FillRowVersions</c>: the album row's billed-artist name, the artist row's release/song counts). The
/// list must NOT be remounted to refresh a row; that was the 0.2.10 remount storm.</para></summary>
public readonly record struct LibraryNavItem(EntityKind Kind, int Slot, uint Version)
{
    public static LibraryNavItem Of(EntityKind kind, int slot)
    {
        Table? table = Entities.TableFor(kind);
        return new(kind, slot, table is null || slot <= Table.None || slot >= table.Count ? 0u : table.Version[slot]);
    }
}

public readonly partial struct User
{
    // ══ 1. THE PERSISTED CODES (shared with the sidebar's Library V3 — never renumber) ═══════════════════════════════

    /// <summary>View code (0 CompactList · 1 List · 2 CompactGrid · 3 Grid) → its glyph (the view toggle's and the view
    /// panel's four cells; the sidebar's own switch reads the same codes).</summary>
    public static string ViewGlyph(int view) => view >= 2 ? Icons.ViewGrid : Icons.ViewList;

    public static bool IsGridView(int view) => view >= 2;
    public static bool IsCompactView(int view) => view is 0 or 2;

    // ══ 2. THE LETTERS' SHARED INK FADE ══════════════════════════════════════════════════════════════════════════════
    //
    // The word rails (the navigator's sort rail, the reader's scope and sort rails) and the view toggle with its trimmed panel are Classic's
    // (`Themes\Classic\Structure\Views\Pages\ClassicLibraryRails.cs`, `ClassicLibraryPage.Toolbar.cs`); the rail itself is `Controls.Words`.

    // ══ 4. THE NAVIGATOR ROW'S FACTS (W1-W5, W19, W22) ═══════════════════════════════════════════════════════════════

    /// <summary>The navigator LIST row's PLATE height (W1): the selected backplate itself — 56, 40 compact — which is the
    /// prototype's row rhythm and the number Classic's navigator row (`ClassicLibraryPage.NavRow`) sets as its explicit height.</summary>
    public const float NavRowPlate = 56f, NavRowCompactPlate = 40f;

    /// <summary>The margin the engine's bound list chrome puts around every plate (<c>SelectorVisualsBound</c>'s
    /// <c>s_backplateMargin {4,2,4,2}</c>) — the vertical half, because the main axis is the only one the list's extents
    /// add up. It is part of the row and NOT of the plate: the 2-DIP gap between plates is the ListView language.</summary>
    public const float NavRowMarginY = 2f;

    /// <summary>The navigator LIST row's OUTER extents — the analytic seed the page hands <c>RepeatLayout.Extents</c>,
    /// which MUST agree with what the row MEASURES: the measured list corrects a row to its measurement, so a seed that
    /// counted the plate and forgot its 2+2 margin was 4 DIP short PER ROW, and the pinned letter, the jump strip, the
    /// scrollbar thumb and every bring-into-view drifted by a whole row every fourteen. The plate + its margin is the
    /// one number both halves read, and <see cref="LibraryLetters"/>' offsets are summed at it.</summary>
    public const float NavRowExtent = NavRowPlate + 2f * NavRowMarginY,
                       NavRowCompactExtent = NavRowCompactPlate + 2f * NavRowMarginY;

    static readonly FormatCache<int> s_artistCounts = new();
    static readonly FormatCache<long> s_albumSubtitles = new();

    /// <summary>The navigator row's second line as a BOUND text. An ARTIST row says what the library HOLDS of them — "3 albums · 34 songs"
    /// (ch 15 §7 gap 10: it used to say the literal word "Artist") — an ALBUM row "artist · year", and a SHOW row keeps its
    /// publisher. Every one of them is a bind through a HOISTED cache, so a recycle looks a string up and never formats. The line's type is
    /// Classic's (`ClassicLibraryPage.NavSubtitle`).</summary>
    internal static Prop<string> NavSubtitleText(in BoundItemScope<LibraryNavItem> scope, EntityKind kind) => kind switch
    {
        EntityKind.Artist => scope.Text(static it => ArtistCountCode(it.Slot), s_artistCounts, static code => ArtistCountText(code)),
        EntityKind.Album => scope.Text(static it => AlbumSubtitleKey(it.Slot), s_albumSubtitles, static key => AlbumSubtitleText(key)),
        _ => scope.Text(static it => LibraryRows.SubtitleOf(it.Kind, it.Slot)),
    };

    // The counts packed into one int key (albums << 12 | songs, each clamped to 12 bits): two numbers, so the cache holds
    // one string per distinct pair rather than one per artist.
    static int ArtistCountCode(int slot)
        => (Math.Min(LibraryAlbumCountOf(slot), 4095) << 12) | Math.Min(LibrarySongCountOf(slot), 4095);

    static string ArtistCountText(int code) => ArtistCountLine(code >> 12, code & 4095);

    /// <summary>"3 albums · 34 songs" — and, for an artist whose whole presence in your library is liked TRACKS (§11's
    /// group 2: nothing of theirs saved, one liked feature), "12 songs" on its own. The bare word "Artist" survives for
    /// 0/0 ONLY, which is a followed artist nothing of whose library has answered yet — before the rework it was what an
    /// artist with fifty liked songs and no saved album read as. (<c>nSongs</c> carries its own " · " because it is the
    /// continuation of the albums clause; <c>nSongsOnly</c> is the standalone line and does not.)
    /// <para>THREE branches, no counting. <c>nAlbums</c> / <c>nSongs</c> / <c>nSongsOnly</c> are ICU plurals and pick
    /// their own singular, so the <c>== 1</c> arms that used to reach for <c>oneAlbum</c> / <c>oneSong</c> are gone. They
    /// were also wrong the moment only ONE half was singular: an artist with one album and one song composed the
    /// hand-picked "1 album" with a <c>nSongs</c> that had no singular branch yet and read "1 album · 1 songs". A
    /// plural rule belongs to the message, never to the caller — and a language whose "one" category is not the number
    /// 1 (Russian's 21, Welsh's 2) can only be spelled inside the ICU entry.</para>
    /// <para>Public, not private: this assembly has no <c>InternalsVisibleTo</c> (see <c>Playlist.UI.cs</c>), and the
    /// rule is pinned by a fact rather than by reading this source.</para></summary>
    public static string ArtistCountLine(int albums, int songs)
        => albums <= 0
            ? (songs <= 0 ? Loc.Get(Strings.Search.TypeArtist) : Strings.Library.NSongsOnly(songs))
            : Strings.Library.NAlbums(albums) + (songs > 0 ? Strings.Library.NSongs(songs) : "");

    // "artist · year" keyed by (the billed artist's NAME id, the year): the album slot would have done for the CACHE, but
    // keying on the name's id means a name that lands after the year re-keys instead of serving the stale line forever.
    static long AlbumSubtitleKey(int slot)
    {
        var scope = Entities.Current;
        var billed = scope.Edges.AlbumArtists.Targets(slot);
        int name = billed.Length > 0 && billed[0] > Table.None ? scope.Artists.Name[billed[0]].Value : 0;
        int year = LibraryRows.YearOf(EntityKind.Album, slot);
        return ((long)(uint)name << 16) | (uint)Math.Clamp(year, 0, 0xFFFF);
    }

    static string AlbumSubtitleText(long key)
    {
        string artist = Entities.Strings.Resolve(new StringId((int)(uint)(key >> 16)));
        int year = (int)(key & 0xFFFF);
        if (year <= 0) return artist;
        return artist.Length > 0 ? artist + " · " + FormatCache.Int(year) : FormatCache.Int(year);
    }

    internal static string? ArtOf(in LibraryNavItem it) => Controls.ArtUrl(LibraryRows.ImageOf(it.Kind, it.Slot));

    /// <summary>A library row is a drag SOURCE only, click-primary (×2 drag box); the payload is built at promotion from
    /// the slot's CURRENT item. Tracks resolve lazily through the sidebar's library seam.</summary>
    internal static DragSource DragOf(in BoundItemScope<LibraryNavItem> scope)
    {
        var item = scope.Item;
        return Drag.Source(() => PayloadOf(item.Peek()), clickPrimary: true);
    }

    /// <summary>A show row's menu in the library navigator (Library > Podcasts, Audiobooks): the house show menu a show card carries (Play, Save, Open,
    /// Pin, Share), on a right-click or the context key. Its Open is the way to the show's own page, now that the column beside the list is the show's
    /// plain episode list (owner, 2026-11-29). The factory reads the item the slot holds when the menu opens, so a recycled slot needs no rebuild. A
    /// row of another kind, or no overlay host: the row as it is.</summary>
    internal static BoxEl WithShowMenu(BoxEl row, in BoundItemScope<LibraryNavItem> scope, IOverlayService? overlay)
    {
        if (overlay is null || Controls.IsNullOverlay(overlay)) return row;
        var item = scope.Item;
        return ContextSheets.Attach(row, overlay, () => ShowMenuOf(item.Peek()));
    }

    static ContextMenuModel? ShowMenuOf(in LibraryNavItem it)
    {
        if (it.Kind != EntityKind.Show || it.Slot <= Table.None) return null;
        var show = new Show(it.Slot);
        if (!show.IsValid) return null;
        var target = ActionTarget.ForShow(show.Uri, show.Knows(ShowFields.Title) ? show.Title : "");
        // The Open row carries where the reader came from (the library tab), as a card's carries Home: the show page's masthead says so.
        var origin = show.IsAudiobook
            ? new Shell.NavOrigin(Loc.Get(Strings.Nav.Audiobooks), new Shell.Route(Shell.RouteKind.LibraryAudiobooks))
            : new Shell.NavOrigin(Loc.Get(Strings.Nav.Podcasts), new Shell.Route(Shell.RouteKind.LibraryPodcasts));
        return Menus.Container(in target, show.Knows(ShowFields.Image) ? Controls.ArtUrl(show.ImageId) : null, null,
            new ContainerExtras { OpenOrigin = origin });
    }

    internal static DragPayload PayloadOf(in LibraryNavItem it)
    {
        var id = LibraryRows.IdOf(it.Kind, it.Slot);
        string uri = id.Text;
        var kind = Drag.KindOf(it.Kind);
        string prefix = it.Kind switch
        {
            EntityKind.Artist => SidebarPinId.ArtistPrefix,
            EntityKind.Show => SidebarPinId.ShowPrefix,
            _ => SidebarPinId.AlbumPrefix,
        };
        Func<CancellationToken, Task<Track[]>>? resolver = null;
        if (uri.Length > 0 && kind is DragKind.Album or DragKind.Show && Sidebar.LibraryWrites?.ResolveTracks is { } resolve)
            resolver = ct => resolve(uri, ct);
        return new DragPayload(kind, prefix + uri, uri, LibraryRows.TitleOf(it.Kind, it.Slot), new EntityRef(it.Kind, it.Slot),
                               TrackResolver: resolver, ArtUrl: ArtOf(it));
    }

    // ══ 5. THE DRAG A SEARCH HIT CARRIES ═════════════════════════════════════════════════════════════════════════════
    //
    // The search rows themselves (the artist / album hit on the shared media surface, the track hit, the facet header, the zero-hit message) and the
    // navigator's grid selection chrome are Classic's (`ClassicLibraryPage.Search.cs`, `.Nav.cs`).

    /// <summary>An artist / album hit drags exactly what its navigator row does (<see cref="PayloadOf"/>: the entity, with
    /// an album's tracks resolved lazily) — click-primary, because selecting is the common intent on a hit.</summary>
    internal static DragSource HitDrag(EntityKind kind, int slot)
        => Drag.Source(() => PayloadOf(new LibraryNavItem(kind, slot, 0u)), clickPrimary: true);

    // ══ 6. THE LIBRARY SEAM (contract §2.6 → Controls.Library) ═══════════════════════════════════════════════════════

    /// <summary>The save/follow affordances' one seam. <c>IsSaved</c> SUBSCRIBES (the scope epoch + the relation's
    /// <c>Changed</c>) so a heart re-skins the frame the optimistic edge lands; a pending remove reads unsaved. Tracks,
    /// albums, artists and shows go through <see cref="Add"/>/<see cref="Remove"/>; a playlist follows through the
    /// rootlist (<c>Spotify.Library.FollowPlaylist</c>); a user follows through <c>Spotify.Library.FollowUser</c> (read off
    /// <c>User.IsFollowedByViewer</c>, subscribed through the users table's <c>Changed</c>); the liked collection reads
    /// saved and is not toggled.
    /// <para>An album is read and written at its SAVE ADDRESS (<see cref="SaveAddressOf"/>): one that is not out yet is the
    /// <c>spotify:prerelease:</c> entity the album page's heart pre-saves, so every heart and Save on an album (the search top
    /// result and rows, cards, the "…" menus, the player's) reads and writes the same thing the page does.</para></summary>
    public static Controls.LibrarySeam LibrarySeam { get; } = new(IsSavedUri, ToggleSavedUri);

    /// <summary>The container menu's Save / Follow (<see cref="ActionId.SaveContext"/>, every "…" on a card, row, hero, search hit,
    /// the sidebar and the band) and the bound descriptors' saved pair (<see cref="ActionServices.IsSaved"/> /
    /// <see cref="ActionServices.SetSaved"/>). Both run the hearts' and Follow buttons' own seam, <see cref="Controls.Library"/>, read
    /// when the menu opens and written on the click, so the optimistic edge, its rollback on a failed write and the rootlist
    /// follow are theirs: there is no second write path (an album not out yet included: the seam pre-saves it). Called once by
    /// <c>Playlist.InstallPages</c> after it connects the seam.</summary>
    internal static void InstallSaveVerb()
    {
        Actions.Services.IsSaved ??= static uri => uri.IsValid && Controls.Library is { } lib && lib.IsSaved(uri.Text);
        Actions.Services.SetSaved ??= static (uri, saved) =>
        {
            if (uri.IsValid && Controls.Library is { } lib && lib.IsSaved(uri.Text) != saved) lib.ToggleSaved(uri.Text, null);
        };
        AppActions.Register(new AppAction
        {
            Id = ActionId.SaveContext, IconKey = ActionIcons.Save,
            Label = static c => Loc.Get(SaveWordOf(c.Target.Kind, c.Target.Uri, c.S.IsSaved?.Invoke(c.Target.Uri) ?? false)),
            IsEnabled = static c => c.S.SetSaved is not null && Controls.Library is not null && CanSave(c.Target),
            IsChecked = static c => c.S.IsSaved?.Invoke(c.Target.Uri) ?? false,
            Execute = static c => c.S.SetSaved?.Invoke(c.Target.Uri, !(c.S.IsSaved?.Invoke(c.Target.Uri) ?? false)),
        });
    }

    /// <summary>The word the kind's own button says, as the strip's other toggle (the track menu's Save / Saved) does: an album or
    /// playlist is Save / Saved (its heart and Save button), an artist or show Follow / Following (its Follow toggle). The strip's
    /// four labels share one row, where "Remove from Your Library" trimmed to "Remove ..." (WinUI, 1440). An AUDIOBOOK is a show the user does not
    /// follow but keeps (owner 2026-11-18: a book's card said "Follow"): Save / Saved, the album's words. The book page's own "Add to Your Library"
    /// trimmed to "Add to Y..." in the strip's cell, as the long remove label did.</summary>
    static string SaveWordOf(TargetKind kind, EntityUri uri, bool saved)
    {
        if (kind == TargetKind.Show && IsAudiobook(uri))
            return saved ? Strings.Menu.Saved : Strings.Menu.Save;
        return kind is TargetKind.Artist or TargetKind.Show
            ? (saved ? Strings.Artist.Following : Strings.Artist.Follow)
            : (saved ? Strings.Menu.Saved : Strings.Menu.Save);
    }

    /// <summary>Is this show uri a book (the show flag, or a resident chapter: <see cref="Show.IsAudiobook"/>)? A peek: a menu label, not a render.</summary>
    internal static bool IsAudiobook(EntityUri uri)
    {
        var scope = Entities.Current;
        return scope is not null && uri.IsValid && scope.Shows.TryGetSlot(uri.Id, out int slot) && new Show(slot).IsAudiobook;
    }

    /// <summary>Can the library seam save or follow this container? Its own collections cannot (<see cref="Entities.IsOwnCollection"/>:
    /// Liked Songs, Your Episodes, a playlist the account owns), nor the imported files (Local Files) or a playback module's
    /// stream, which have no library relation; an artist, album, playlist or show of any other source can.</summary>
    static bool CanSave(in ActionTarget t)
    {
        var uri = t.Uri;
        if (!uri.IsValid || uri.Provider is EntityProvider.None or EntityProvider.Local or EntityProvider.Module) return false;
        bool kindOk = t.Kind switch
        {
            TargetKind.Album => uri.Kind == EntityKind.Album,
            TargetKind.Artist => uri.Kind == EntityKind.Artist,
            TargetKind.Playlist => uri.Kind == EntityKind.Playlist,
            TargetKind.Show => uri.Kind == EntityKind.Show,
            _ => false,
        };
        return kindOk && !Entities.IsOwnCollection(uri);
    }

    static bool IsSavedUri(string uri)
    {
        _ = Entities.ScopeEpoch.Value;
        var scope = Entities.Current;
        if (scope is null || string.IsNullOrEmpty(uri) || scope.MeSlot <= Table.None) return false;
        if (EntityUri.IsLikedCollection(uri)) return true;
        uri = SaveAddressOf(uri, scope, track: true, out _);
        var id = EntityUri.Parse(uri).Id;
        var table = RelationOf(id.Kind, scope);
        if (id.Kind == EntityKind.Playlist)
        {
            _ = scope.Edges.Rootlist.Changed.Value;
            return scope.Playlists.TryGetSlot(id, out int p) && scope.Edges.Rootlist.Contains(scope.MeSlot, p);
        }
        if (id.Kind == EntityKind.User)
        {
            _ = scope.Users.Changed.Value;
            return scope.Users.TryGetSlot(id, out int u) && new User(u).IsFollowedByViewer;
        }
        if (table is null || Entities.TableFor(id.Kind) is not { } rows) return false;
        _ = table.Changed.Value;
        return rows.TryGetSlot(id, out int slot) && table.Contains(scope.MeSlot, slot)
               && table.PendingOf(scope.MeSlot, slot) != EdgePending.Remove;
    }

    static void ToggleSavedUri(string uri, string? name)
    {
        var scope = Entities.Current;
        if (scope is null || string.IsNullOrEmpty(uri) || EntityUri.IsLikedCollection(uri)) return;
        if (uri.StartsWith(Spotify.DjTts.UriPrefix, StringComparison.Ordinal)) return;   // an AI DJ narration clip is no library item
        string address = SaveAddressOf(uri, scope, track: false, out bool needsLink);
        // An album the page never opened has not asked kind 138 (a card, a search hit): resolve it first, as PreSaveButton does,
        // and toggle what it answers on the UI thread; a release that is out, or no answer, toggles the album, as the page's heart
        // does while it has no link.
        if (needsLink && Controls.PreSave is { } resolve)
        {
            resolve(uri, System.Threading.CancellationToken.None).ContinueWith(t =>
            {
                string resolved = t.IsCompletedSuccessfully && t.Result is { Length: > 0 } r ? r : uri;
                Store.Post(() => ToggleAt(resolved, name));
            }, System.Threading.Tasks.TaskScheduler.Default);
            return;
        }
        ToggleAt(address, name);
    }

    /// <summary>THE save address: what a heart, a Save or a menu on <paramref name="uri"/> reads and writes. An album whose
    /// kind-138 link is still upcoming is its <c>spotify:prerelease:</c> entity (<see cref="Album.Upcoming.SaveTarget"/>, the
    /// target the album page keys its heart on, with <see cref="Album.Upcoming.PreSaveTarget"/>'s polarity); every other uri,
    /// a released album and a prerelease uri included, is its own. <paramref name="needsLink"/>: an album that is or may be
    /// upcoming with no link known yet (the page's own gate for asking kind 138, <see cref="Album.Upcoming.NeedsLink"/>).
    /// <paramref name="track"/> subscribes the albums table for such a row, so a heart re-reads when its link lands; a released
    /// album's heart never subscribes it. One hash lookup; a non-album uri returns at the kind test.</summary>
    static string SaveAddressOf(string uri, Scope scope, bool track, out bool needsLink)
    {
        needsLink = false;
        var span = uri.AsSpan();
        if (EntityUri.KindOf(span) != EntityKind.Album || EntityUri.IsPrerelease(span)) return uri;
        if (!scope.Albums.TryGetSlot(EntityUri.Parse(span).Id, out int slot)) return uri;
        var a = new Album(slot);
        long now = Store.ToUnix(Entities.Now);
        if (!Album.Upcoming.NeedsLink(a, now) && a.PreReleaseUriId.IsEmpty) return uri;
        if (track) _ = scope.Albums.Changed.Value;
        var target = Album.Upcoming.SaveTarget(a, now);
        if (target.Id.IsPrerelease || EntityUri.IsPrerelease(target.Text.AsSpan())) return target.Text;
        needsLink = a.PreReleaseUriId.IsEmpty && Album.Upcoming.NeedsLink(a, now);
        return uri;
    }

    /// <summary>The toggle itself, on an address <see cref="SaveAddressOf"/> already chose.</summary>
    static void ToggleAt(string uri, string? name)
    {
        var scope = Entities.Current;
        if (scope is null || string.IsNullOrEmpty(uri)) return;
        var me = Me;
        if (!me.IsValid) return;
        var id = EntityUri.Parse(uri).Id;
        if (id.Kind == EntityKind.Playlist)
        {
            bool following = scope.Playlists.TryGetSlot(id, out int p) && scope.Edges.Rootlist.Contains(me.Slot, p);
            Spotify.Library.FollowPlaylist(uri, !following);
            return;
        }
        if (id.Kind == EntityKind.User)
        {
            bool following = scope.Users.TryGetSlot(id, out int u) && new User(u).IsFollowedByViewer;
            Spotify.Library.FollowUser(uri, !following);                    // a no-op on your own profile
            return;
        }
        if (Entities.TableFor(id.Kind) is not { } rows) return;
        LibraryEdgeKind kind = id.Kind switch
        {
            EntityKind.Album => LibraryEdgeKind.SavedAlbums,
            EntityKind.Artist => LibraryEdgeKind.FollowedArtists,
            EntityKind.Show => LibraryEdgeKind.SavedShows,
            EntityKind.Track => LibraryEdgeKind.Liked,
            _ => LibraryEdgeKind.Pins,
        };
        if (kind == LibraryEdgeKind.Pins) return;   // an episode / user / concert has no library relation
        int slot = rows.Slot(id);
        if (me.Has(kind, slot) && me.PendingOf(kind, slot) != EdgePending.Remove) me.Remove(kind, slot, id);
        else me.Add(kind, slot, id);
        Entities.Publish();
    }

    static EdgeTable<LibraryEdge>? RelationOf(EntityKind kind, Scope scope) => kind switch
    {
        EntityKind.Track => scope.Edges.Liked,
        EntityKind.Album => scope.Edges.SavedAlbums,
        EntityKind.Artist => scope.Edges.FollowedArtists,
        EntityKind.Show => scope.Edges.SavedShows,
        _ => null,
    };
}
