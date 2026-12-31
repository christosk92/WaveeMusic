// ── Podcasts/PodcastPages.LibraryList.cs — the library's episode list of a picked podcast (owner, 2026-11-29 and 2026-12-30) ──────────────────────
//
// Library > Podcasts, a show picked in the list: the column beside it is the show's episodes as a list ("can we literally just show a list of episodes
// as a list ... its great for the detail page but here just a simple list"). No hero, no About, no filter, no month groups and no cards: those stay on
// the show's own page (`PodcastShowScreen`).
//
// The bare list said nothing about whose episodes it held, offered nothing to play at rest and hid the show's page behind a right-click ("i would expect
// also a clear way to go to the Podcast show page"). So the host also hands over what a small head needs: the show itself (`PodcastShowView.Head`), what
// is next (`Smart` with `PlaySmart`), the show's menu and its cover's drag; `PodcastPagePlace.OpenFull` is the way to its page. Whether a head is drawn
// is the structure's: WinUI heads the list as it heads a library album, Classic and Zune keep the rows alone.
//
//   LibraryEpisodesScreen (keyed per show by `PodcastPages.RouteHost`, inside the column's `PaneHost`)
//   ├─ the show page's model in its plain form (`ShowModel(subject, plain: true)`): every loaded episode, newest first, whatever the show's page
//   │  remembers (its filter and its order are that page's); the same rows (`PodcastEpisodeVm`), the same verbs, the same demand
//   ├─ demand   the show and its first page of episodes (both again when the column comes back), the rows' facts; the next page as the list's end shows
//   └─ Slots.View(ViewKeys.LibraryShowEpisodes, props built ONCE)
//
// What it does not do that the page does: "More like this", the chapter lease of a selection, the rate control and the title publication (the library
// is the route): nothing here draws them.
//
// Your Episodes, the page's other list, writes an episode as its show's list does (`PodcastPages.SavedEpisodeOf`; its host is `User.SavedEpisodes.cs`).

using FluentGpu.Dsl;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class PodcastPages
{
    /// <summary>A saved episode as its show's own list writes it: "New" when it came out after <paramref name="lastVisitMs"/> (the show page's last visit), its number apart
    /// from its title.</summary>
    internal static PodcastEpisodeVm SavedEpisodeOf(Episode e, string showTitle, long lastVisitMs)
    {
        var row = RowOf(e, lastVisitMs);
        return ShowModel.RowOf(e, 0, 0, serial: false, ShowModel.StateOf(row), row.Pct, saved: true, showTitle, description: "", sharedLead: "", numbered: true);
    }
}

/// <summary>The library's episode list of one podcast: the show page's model, unfiltered, the row verbs and what a small head needs.</summary>
[CoreHost]
public sealed class LibraryEpisodesScreen : Component
{
    ShowModel? _m;
    LibraryShowEpisodesProps? _props;
    Action? _leave;
    Func<Action>? _cleanup;

    public override Element Render()
    {
        var hp = UseProps<PodcastPages.HostProps>();
        var m = _m ??= new ShowModel(hp.Subject, plain: true);
        uint epoch = Entities.ScopeEpoch.Value;
        Controls.Library ??= User.LibrarySeam;
        m.View = UseComputed(m.ComputeView);
        m.Playing = UseComputed(m.ComputePlaying);
        UseEffect(m.Demand, DepKey.From((int)epoch));
        UseEffect(m.DemandRows);
        UseActivation(onActivated: m.Demand);
        _leave ??= () =>
        {
            if (_m is { Subject.IsValid: true } model) PodcastPages.Leave(Entities.Show(model.Subject));
        };
        _cleanup ??= () => _leave;
        UseEffect(_cleanup, DepKey.Empty);

        _props ??= new LibraryShowEpisodesProps
        {
            RouteKey = hp.RouteKey,
            View = m.View,
            Playing = m.Playing,
            Play = m.Play,
            Open = m.Open,
            RowMenu = m.RowMenu,
            LoadMore = m.LoadMore,
            RowDrag = PodcastPages.RowDrag,
            PlaySmart = m.PlaySmart,
            ShowMenu = m.ShowMenu,
            CoverDrag = PodcastPages.CoverDrag(hp.Subject),
            Retry = () => PodcastPages.Retry(hp.Subject),
        };
        return Slots.View(ViewKeys.LibraryShowEpisodes, _props);
    }
}
