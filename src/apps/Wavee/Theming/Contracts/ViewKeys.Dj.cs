// ── Theming/Contracts/ViewKeys.Dj.cs — the AI DJ's own page ──────────────────────────────────────────────────────────────────────────
//
// The DJ list's route draws this page instead of a playlist page (`Entities/Dj.Page.cs`, `DjScreen`, the core host): the DJ as a living
// station (its presence orb, the set's aurora, the caption of what it says, This set, After this set, Earlier in this set) and its states
// (getting ready, talking, playing, switching, not available, offline). Every other playlist keeps the playlist page.

using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class ViewKeys
{
    /// <summary>The DJ's page. Mounted by `DjScreen` (Entities/Dj.Page.cs) for a list whose attributes say it is the DJ. Props:
    /// <see cref="DjPageProps"/>.</summary>
    public static readonly ViewKey<DjPageProps> DjPage = new("Pages.Dj");
}
