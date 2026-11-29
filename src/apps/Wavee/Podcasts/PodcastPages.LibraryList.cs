// ── Podcasts/PodcastPages.LibraryList.cs — the library's plain episode list of a picked podcast (owner, 2026-11-29) ───────────────────────────────
//
// Library > Podcasts, a show picked in the list: the column beside it is the show's episodes and nothing more ("can we literally just show a list of
// episodes as a list ... its great for the detail page but here just a simple list"). No hero, no smart action, no Up next, no commands, no About, no
// filter, no month groups and no cards: those stay on the show's own page (`PodcastShowScreen`), which the show row's menu opens (Open).
//
//   LibraryEpisodesScreen (keyed per show by `PodcastPages.RouteHost`, inside the column's `PaneHost`)
//   ├─ the show page's model in its plain form (`ShowModel(subject, plain: true)`): every loaded episode, newest first, whatever the show's page
//   │  remembers (its filter and its order are that page's); the same rows (`PodcastEpisodeVm`), the same verbs, the same demand
//   ├─ demand   the show and its first page of episodes (Reopen revalidates on a return), the rows' facts; the next page as the list's end shows
//   └─ Slots.View(ViewKeys.LibraryShowEpisodes, props built ONCE)
//
// What it does not do that the page does: "More like this", the chapter lease of a selection, the rate control and the title publication (the library
// is the route): nothing here draws them.

using FluentGpu.Dsl;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

/// <summary>The library's plain episode list of one podcast: the show page's model, unfiltered, and the row verbs.</summary>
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
        UseActivation(onActivated: m.Reopen);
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
        };
        return Slots.View(ViewKeys.LibraryShowEpisodes, _props);
    }
}
