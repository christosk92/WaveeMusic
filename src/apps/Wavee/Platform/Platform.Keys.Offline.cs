// ── Platform/Platform.Keys.Offline.cs ─────────────────────────────────────────────────────────────────────────────────
// the Offline mode key (plan offline-app-behaviour-implementation.md §4.5, §10.8, Q16)
//
// Role: CORE
//
// Read once at boot (`App.cs`, into `Connectivity.Install`'s `forced`). After that the two toggles (Settings › Account and the
// profile menu, both through `Shell.RequestOfflineMode`) write it and then call `Connectivity.SetOfflineMode`, whose
// `OfflineModeOn` signal both toggles show.

namespace Wavee;

public static partial class Platform
{
    public static partial class Keys
    {
        // ── offline ──
        /// <summary>Offline mode: nothing is sent; the app works from what is on this PC (offline plan §4.5). Read once at boot by
        /// <c>Connectivity.Install</c>; the toggles write it and then call <c>Connectivity.SetOfflineMode</c>.</summary>
        public static readonly SettingKey<bool> OfflineMode = new("network.offlineMode", false);
    }
}
