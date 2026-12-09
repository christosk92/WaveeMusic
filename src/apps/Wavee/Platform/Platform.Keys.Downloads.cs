// ── Platform/Platform.Keys.Downloads.cs ───────────────────────────────────────────────────────────────────────────────
// the download settings keys (plan offline-transfer-engine-implementation.md §12.4; the per-show episode cap is
// offline-app-behaviour-implementation.md §14.4)
//
// Role: CORE
//
// Written by the Storage verbs (`SettingsSpec.Storage.cs`, SettingsVerbs.SetDownloads*), which hand the whole policy to
// `Transfers.SetPolicy` after each write. `DownloadsBasePath` is written by the root move once its swap has committed
// (§8.4), never before; `DownloadsPaused` by the Downloads page's Pause all.

namespace Wavee;

public static partial class Platform
{
    public static partial class Keys
    {
        // ── offline downloads ──
        /// <summary>The download root's folder; "" = <c>&lt;LocalFolder&gt;\Offline\media</c> (Settings.DownloadsDefaultFolder).</summary>
        public static readonly SettingKey<string> DownloadsBasePath = new("downloads.basePath", "");
        /// <summary>The most space downloads may use, in bytes; 0 = no limit (TransferRules.QuotaChoices).</summary>
        public static readonly SettingKey<long> DownloadsQuotaBytes = new("downloads.quotaBytes", 0L);
        public static readonly SettingKey<bool> DownloadsOnMetered = new("downloads.onMetered", false);
        public static readonly SettingKey<bool> DownloadsOnBattery = new("downloads.onBattery", true);
        /// <summary>Only download between <see cref="DownloadsWindowStart"/> and <see cref="DownloadsWindowEnd"/>.</summary>
        public static readonly SettingKey<bool> DownloadsWindowOn = new("downloads.window.on", false);
        /// <summary>Minutes after local midnight (the dial writes whole hours).</summary>
        public static readonly SettingKey<int> DownloadsWindowStart = new("downloads.window.start", 60);
        /// <summary>Minutes after local midnight (the dial writes whole hours).</summary>
        public static readonly SettingKey<int> DownloadsWindowEnd = new("downloads.window.end", 420);
        /// <summary>KiB per second; 0 = no limit (TransferRules.CapChoices).</summary>
        public static readonly SettingKey<int> DownloadsCapKiB = new("downloads.capKiB", 0);
        /// <summary>The Downloads page's Pause all, kept across a restart.</summary>
        public static readonly SettingKey<bool> DownloadsPaused = new("downloads.paused", false);
        /// <summary>New episodes to keep per show: 1, 3, 5 or 10 (SettingsVerbs.EpisodesKeepChoices).</summary>
        public static readonly SettingKey<int> DownloadsEpisodesKeep = new("downloads.episodes.keep", 3);
    }
}
