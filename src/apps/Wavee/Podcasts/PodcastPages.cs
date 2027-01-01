// ── Podcasts/PodcastPages.cs — the show / episode routes of the podcast pages v2 ──────────────────────────────────────────────────────────────
//
// `Shell.RouteKind.Show` and `Shell.RouteKind.Episode` land here (`Show.Page` / `Episode.Page`). The show route mounts `PodcastShowScreen`, or
// `AudiobookScreen` once the show is known to be an audiobook (`Show.IsAudiobook`: the show flag, or a resident chapter); the episode route mounts
// `PodcastEpisodeScreen`. Every structure draws the three pages (`ViewKeys.PodcastShowPage`, `PodcastEpisodePage`, `AudiobookPage`).
//
// Each host is a `[CoreHost]` in its own file: `PodcastPages.Show.cs`, `PodcastPages.Episode.cs`, `PodcastPages.Audiobook.cs`.
//
// THE LIBRARY'S COLUMN (`LibraryPane`). A podcast picked in the library is a plain list of its episodes (owner, 2026-11-29: "its great for the detail page
// but here just a simple list"): `LibraryEpisodesScreen` (`PodcastPages.LibraryList.cs`). A book picked there is `AudiobookScreen`, as on its route, under the
// column's own key (`ViewKeys.LibraryBookChapters`): Classic and Zune draw the book's page (owner, 2026-11-18: one screen per subject), WinUI its chapters
// under a small head, as it draws a podcast (owner, 2026-12-30). The subject's own page stays its route's, reached by "Open show" / "Open book" where the
// structure heads the column and by the list row's menu (Open). Either is drawn in the tiers of the COLUMN (`PaneHost`): the content tier and the
// content-line rungs resolved from the column's own width through the active policy, the window's and the height's tiers kept.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class PodcastPages
{
    /// <summary>The show route: the podcast or audiobook page.</summary>
    public static Element ShowRoute(in Shell.Route route)
    {
        string routeKey = Shell.NameOf(route);
        return Embed.Comp(new RouteProps(route.Subject, routeKey, false), static () => new RouteHost()) with { Key = "show-page:" + routeKey };
    }

    /// <summary>The library's detail column for the show or book <paramref name="show"/>: a podcast's plain episode list, or the book, in the
    /// column's tiers. NO key: the host stays mounted across a selection change (it keeps the column's measured width, so the next list mounts in its
    /// tier at once); what it holds is keyed per subject, as a route's page is.</summary>
    public static Element LibraryPane(Show show)
    {
        if (!show.IsValid) return new BoxEl { Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f };
        EntityUri subject = show.Uri;
        return Embed.Comp(new PaneProps(subject, "library-pane:" + subject.Text), static () => new PaneHost());
    }

    /// <summary>The episode route: the episode page.</summary>
    public static Element EpisodeRoute(in Shell.Route route)
    {
        string routeKey = Shell.NameOf(route);
        return Embed.Comp(new RouteProps(route.Subject, routeKey, true), static () => new RouteHost()) with { Key = "episode-page:" + routeKey };
    }

    /// <summary>Asks again for a show or book that did not come: all its page asks as it opens (<see cref="Open(Show, bool)"/>), what failed included.</summary>
    /// <param name="trailer">See <see cref="Ask"/>.</param>
    internal static void Retry(EntityUri subject, bool trailer = false)
    {
        if (!subject.IsValid || Entities.Show(subject) is not { IsValid: true } show) return;
        Entities.Refresh(Entities.Current.Shows, [show.Slot], (uint)PageGroups);
        if (show.IsAudiobook) Entities.Refresh(Entities.Current.Shows, [show.Slot], (uint)ShowFields.Book);
        Entities.RefreshEdge(FetchEdge.ShowEpisodes, show.Slot);
        Fetch.Resume(show.Id);   // and its episodes, if Spotify refused them
        Open(show, trailer);
    }

    /// <param name="List">The library's column: a podcast is its plain episode list (<see cref="LibraryEpisodesScreen"/>), not its page.</param>
    internal sealed record RouteProps(EntityUri Subject, string RouteKey, bool Episode, bool List = false);

    internal sealed record PaneProps(EntityUri Subject, string RouteKey);

    /// <summary>The podcast pages' row drag (<c>RowDrag</c> on the show and episode props): the episode of <paramref name="id"/> (its uri) as the
    /// house's episode payload (<see cref="Episode.DragPayloadOf"/>), or null when it does not resolve.</summary>
    internal static readonly Func<string, object?> RowDrag = static id =>
    {
        if (string.IsNullOrEmpty(id)) return null;
        var uri = EntityUri.Parse(id);
        return uri.IsValid && Entities.Current.Episodes.TryGetSlot(uri.Id, out int slot) ? Episode.DragPayloadOf(new Episode(slot)) : null;
    };

    /// <summary>The hero cover's drag source of the show or book <paramref name="subject"/> (<c>CoverDrag</c> on the show and book props): ONE per
    /// page, its payload built when a drag promotes, as the older show page's cover (a9a799dac^ Show.Page.cs CoverPayload) plus the track resolver a
    /// show card carries (<c>Browse.Cards.cs</c> PayloadOf), so the cover drops where a show card does (a sidebar pin, a playlist, the queue).</summary>
    internal static DragSource CoverDrag(EntityUri subject) => Drag.Source(() => CoverPayload(subject));

    static DragPayload? CoverPayload(EntityUri subject)
    {
        if (!subject.IsValid) return null;
        var show = Entities.Show(subject);
        if (!show.IsValid) return null;
        string uri = subject.Text;
        Func<CancellationToken, Task<Track[]>>? resolver = null;
        if (Sidebar.LibraryWrites?.ResolveTracks is { } resolve) resolver = ct => resolve(uri, ct);
        return new DragPayload(DragKind.Show, uri, uri, show.Knows(ShowFields.Title) ? show.Title : "", new EntityRef(EntityKind.Show, show.Slot),
            TrackResolver: resolver, ArtUrl: show.Knows(ShowFields.Image) ? Controls.ArtUrl(show.ImageId) : null);
    }

    /// <summary>An episode's access as the rows and the episode page show it (both hosts): paywalled, preview only, and the row's lock tag. The wire
    /// sets <c>PreviewOnly</c> only on an unplayable episode that offers a preview (<c>Spotify.Decode.Podcast.cs</c> EpisodeDetail).</summary>
    internal static PodcastEpisodeVm WithAccess(PodcastEpisodeVm vm, EpisodeFlags flags)
    {
        if ((flags & (EpisodeFlags.Paywalled | EpisodeFlags.PreviewOnly | EpisodeFlags.Unplayable)) == 0) return vm;
        string lockTag = (flags & EpisodeFlags.PreviewOnly) != 0 ? Loc.Get(Strings.Podcast.Pages.LockPreview)
            : (flags & EpisodeFlags.Paywalled) != 0 ? Loc.Get(Strings.Podcast.Pages.LockSubscribers)
            : Loc.Get(Strings.Podcast.Pages.LockUnavailable);
        return vm with { Paywalled = (flags & EpisodeFlags.Paywalled) != 0, PreviewOnly = (flags & EpisodeFlags.PreviewOnly) != 0, Lock = lockTag };
    }

    /// <summary>Why an episode cannot be played, for the episode page's hero ("" = it plays): the old reader's primary (a9a799dac^ Episode.Page.cs
    /// EpisodePrimary) and its About notes, one sentence.</summary>
    internal static string BlockedOf(EpisodeFlags flags)
        => (flags & EpisodeFlags.Unplayable) == 0 ? ""
            : (flags & EpisodeFlags.PreviewOnly) != 0 ? Loc.Get(Strings.Podcast.Reader.Preview)
            : (flags & EpisodeFlags.Paywalled) != 0 ? Loc.Get(Strings.Podcast.Reader.Paywall)
            : Loc.Get(Strings.Podcast.Pages.Unplayable);

    /// <summary>The props every page host reads: the subject and the route key.</summary>
    internal sealed record HostProps(EntityUri Subject, string RouteKey);

    /// <summary>Picks the page: for a show, whether it is an audiobook; in the library's column a podcast is its plain list. When the connection comes
    /// back it asks for what the page on screen lacks.</summary>
    sealed class RouteHost : Component
    {
        GroupState _headNoted = GroupState.Unasked;
        IReadSignal<bool>? _onScreen;
        bool _online = true;
        Action? _reconnected, _ask;

        public override Element Render()
        {
            var p = UseProps<RouteProps>();
            var host = new HostProps(p.Subject, p.RouteKey);
            if (p.Episode) return Embed.Comp(host, static () => new PodcastEpisodeScreen()) with { Key = "podcast-episode" };
            _ = Entities.ScopeEpoch.Value;
            _ask ??= () => Ask(Entities.Show(p.Subject), trailer: !p.List);
            _onScreen = UseIsActive();
            UseEffect(_reconnected ??= Reconnected);
            var show = Entities.Show(p.Subject);
            NoteHead(p.RouteKey, show.IsValid ? HeadStateOf(show) : GroupState.Unasked);
            // A single-child slot ignores its child's key: the keyed page sits in a plain column so that a show turning out to be a book swaps hosts.
            Element page = show.IsValid && show.IsAudiobook
                ? Embed.Comp(host, static () => new AudiobookScreen()) with { Key = "podcast-audiobook" }
                : p.List
                    ? Embed.Comp(host, static () => new LibraryEpisodesScreen()) with { Key = "podcast-episodes" }
                    : Embed.Comp(host, static () => new PodcastShowScreen()) with { Key = "podcast-show" };
            return new BoxEl { Direction = 1, Grow = 1f, Children = [page] };
        }

        /// <summary>The session is Online again. The planner repeats what was refused or never sent, not what ran out of its tries, so the show or book on
        /// screen asks for that itself (an episode's page has its own); a kept one does as it comes back. Auto-tracked on the session alone.</summary>
        void Reconnected()
        {
            bool online = Spotify.Status.Value == Spotify.SessionPhase.Online, back = online && !_online;
            _online = online;
            if (back && _onScreen!.Peek()) Reactive.Untrack(_ask!);
        }

        /// <summary>`page.failed`, once each time the show or book stops coming (a Retry that asks again clears the note).</summary>
        void NoteHead(string route, GroupState head)
        {
            GroupState stopped = PageReadiness.Stopped(head) ? head : GroupState.Unasked;
            if (stopped == _headNoted) return;
            _headNoted = stopped;
            if (stopped != GroupState.Unasked) PageReadiness.NoteFailed(route, "show.head", stopped);
        }
    }

    /// <summary>The measured-width step of the library's column: a resize re-resolves the column's tiers once per step, never per pixel.</summary>
    const float PaneWidthQuantum = 8f;

    /// <summary>The library's detail column around a podcast's list or a book. It measures the column, resolves the tiers a column that wide is
    /// drawn in and provides them in place of the window's (<see cref="ThemeFactsContext.Signal"/>); a page's row-2 publications are dropped (the
    /// library is the route, <see cref="PageChromeSink.None"/>). What it holds mounts once the column has a width: it is never drawn a frame in the
    /// window's tiers first. Like <see cref="RouteHost"/> it builds no look: two bare boxes that hold the column's place.</summary>
    sealed class PaneHost : Component
    {
        IReadSignal<ThemeFacts> _window = ThemeHost.Facts;
        IReadSignal<float>? _width;
        ThemeFacts? _drawn, _from;
        EntityUri _subject;
        Action? _openFull;
        readonly Func<ThemeFacts> _factsOf;
        readonly Func<bool> _measured;

        public PaneHost()
        {
            _factsOf = FactsOf;
            _measured = () => (_width?.Value ?? 0f) > 0f;
        }

        public override Element Render()
        {
            var p = UseProps<PaneProps>();
            _subject = p.Subject;
            _window = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal));
            _width = UseMeasuredWidth(PaneWidthQuantum);
            var facts = UseComputed(_factsOf);
            bool measured = UseComputed(_measured).Value;
            Element[] kids = !measured
                ? []
                :
                [
                    Ctx.Provide(ThemeFactsContext.Signal, facts,
                        Ctx.Provide(PageChromeSink.Context, PageChromeSink.None, Ctx.Provide(PodcastPagePlace.Embedded, true,
                        Ctx.Provide(PodcastPagePlace.OpenFull, _openFull ??= OpenFull,
                            new BoxEl
                            {
                                Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f,
                                Children = [Embed.Comp(new RouteProps(p.Subject, p.RouteKey, false, List: true), static () => new RouteHost()) with { Key = "show-page:" + p.RouteKey }],
                            })))),
                ];
            return new BoxEl
            {
                Key = "library-show-pane", Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, AlignSelf = FlexAlign.Stretch, ClipToBounds = true,
                Children = kids,
            };
        }

        /// <summary>The shown show's or book's own page (the stable verb the column's head and its link call).</summary>
        void OpenFull()
        {
            if (_subject.IsValid) Shell.GoTo(Shell.For(_subject));
        }

        /// <summary>The facts the page is drawn in: the window's, with the content tier and the content-axis rungs of the column. The record is kept
        /// while neither the window's facts nor the column's tier or rungs move, so a resize inside a tier re-renders nothing (the widths in it are
        /// the ones published at the last crossing, as the window's are).</summary>
        ThemeFacts FactsOf()
        {
            ThemeFacts window = _window.Value;
            float width = _width?.Value ?? 0f;
            if (width <= 0f || window.Tiers.Policy is not { } policy) return window;
            TierFacts own = WindowTiers.Resolve(policy, window.Tiers.ViewportWidth, window.Tiers.ViewportHeight, width,
                _drawn is { } held ? held.Tiers : null);
            ulong rungs = window.Tiers.Rungs;
            for (int i = 0; i < policy.Rungs.Length; i++)
            {
                if (policy.Rungs[i].Axis != RungAxis.Content) continue;
                ulong bit = 1UL << i;
                rungs = (rungs & ~bit) | (own.Rungs & bit);
            }
            if (_drawn is { } d && ReferenceEquals(_from, window) && d.Tiers.Content == own.Content && d.Tiers.Rungs == rungs) return d;
            _from = window;
            return _drawn = window with { Tiers = window.Tiers with { Content = own.Content, ContentWidth = own.ContentWidth, Rungs = rungs } };
        }
    }
}
