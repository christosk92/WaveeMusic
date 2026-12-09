// ── Screens/DownloadsPage.Host.cs ──────────────────────────────────────────────────────────────────────────────────────
// Downloads: Page, Indicator, InstallPages, the projection of the transfer board into rows, chips, the banner and the
// indicator's words, the countdown words, and the verbs
//
// Role: CORE host (the picture is the Common `Pages.Downloads` and `Shell.DownloadsIndicator` views:
// `Themes\Common\CommonDownloads.cs`, `Themes\Common\CommonDownloadsIndicator.cs`; transfer plan 12.1-12.3, visuals 4b)
//
// Two paths, as the engine has them (transfer plan 11.2). STRUCTURE: one effect in this file's own runtime reads the
// board's version, the page's view and the connectivity state, and rebuilds the rows, the totals and the issue lines
// (words included) on events only. FIGURES: the props hand the board's fixed live slots straight through, so a tick is a
// signal write the templates bind, never a projection. Every word is chosen here; the templates only draw.
//
// NEW EPISODES (offline plan 14.4). The episodes the new-episode policy downloaded are single-episode collections, one transfer
// group each; the page shows them as ONE group per show, "New episodes · {show}" (its count over every such episode, its Pause /
// Resume over every such collection), and, once nothing moves, one downloaded line per show. A downloaded line (and a show's
// line) opens its page on click: the collection's own uri, the page a developer link stands it in for, an episode's page, the
// show's page.

using System.Globalization;
using FluentGpu.Dsl;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

/// <summary>The Downloads page and the global downloads indicator.</summary>
public static partial class Downloads
{
    // ══ mount points ═════════════════════════════════════════════════════════════════════════════════════════════════

    static DownloadsPageProps? s_props;
    static readonly DownloadsIndicatorProps?[] s_indicators = new DownloadsIndicatorProps?[4];

    /// <summary>The page. The props are one cached object, so an unchanged mount skips the template.</summary>
    public static Element Page() => Slots.View(ViewKeys.DownloadsPage, s_props ??= BuildPage());

    /// <summary>The global indicator in <paramref name="form"/>: the shell places it per theme (WinUI's sidebar footer row or titlebar button,
    /// Classic's titlebar button, Zune's band word line or disc). One cached props object per form.</summary>
    public static Element Indicator(DownloadsIndicatorForm form)
    {
        int i = Math.Clamp((int)form, 0, s_indicators.Length - 1);
        return Slots.View(ViewKeys.DownloadsIndicator, s_indicators[i] ??= BuildIndicator(form));
    }

    /// <summary>Called once at boot beside the other page installs. The kind is the route table's own row for the `downloads` key.</summary>
    public static void InstallPages()
    {
        Shell.RouteKind kind = Shell.Parse(RouteKey).Kind;
        if (kind != Shell.RouteKind.NotFound) Shell.SetPage(kind, static (in Shell.Route _) => Page());
    }

    /// <summary>The route's key in the route table.</summary>
    public const string RouteKey = "downloads";

    /// <summary>The sign-in verb of a provider whose rows wait for the user (the SignIn banner's action), set by the composition root; null: the
    /// banner has no action.</summary>
    public static Action<string>? SignIn { get; set; }

    /// <summary>A provider's display name for the SignIn words; null: the provider's id.</summary>
    public static Func<string, string>? ProviderName { get; set; }

    // ══ the props ════════════════════════════════════════════════════════════════════════════════════════════════════

    static DownloadsLive[]? s_live;
    static DownloadsLive? s_total;

    static DownloadsPageProps BuildPage()
    {
        EnsureWatch();
        return new DownloadsPageProps
        {
            Rows = s_rows, Issues = s_issues, Totals = s_totals, View = s_view,
            Total = s_total!, Live = s_live!,
            SpeedText = TransferText.Speed, EtaText = TransferText.Eta, BytesText = TransferText.Bytes, RetryText = RetryWords,
            SetView = static v => s_view.Value = Math.Clamp(v, 0, 2),
            PauseAll = static on => SettingsVerbs.SetDownloadsPaused(on),
            PauseGroup = static (g, on) => PauseGroup(g, on),
            Cancel = static id => Transfers.Cancel(new TransferId(id)),
            Act = static (id, a) => Act(id, a),
            Open = static link => OpenLink(link),
            ClearIssues = static () => Transfers.ClearIssues(),
            BannerAct = static () => BannerAct(),
            Watching = static on => Transfers.SetWatching(on),
        };
    }

    static DownloadsIndicatorProps BuildIndicator(DownloadsIndicatorForm form)
    {
        EnsureWatch();
        return new DownloadsIndicatorProps
        {
            Form = form, Totals = s_totals, Active = s_active, Total = s_total!, Live = s_live!,
            SpeedText = TransferText.Speed, EtaText = TransferText.Eta, BytesText = TransferText.Bytes, PercentText = PercentWords,
            PauseAll = static on => SettingsVerbs.SetDownloadsPaused(on),
            Open = static () => Shell.GoTo(Shell.Parse(RouteKey)),
            BannerAct = static () => BannerAct(),
            Watching = static on => Transfers.SetWatching(on),
        };
    }

    // ══ the projection: events only ══════════════════════════════════════════════════════════════════════════════════

    static readonly Signal<IReadOnlyList<DownloadsRow>> s_rows = new(Array.Empty<DownloadsRow>());
    static readonly Signal<IReadOnlyList<DownloadsRow>> s_active = new(Array.Empty<DownloadsRow>());
    static readonly Signal<IReadOnlyList<DownloadsIssue>> s_issues = new(Array.Empty<DownloadsIssue>());
    static readonly Signal<DownloadsTotals> s_totals = new(EmptyTotals());
    static readonly Signal<int> s_view = new(0);

    static ReactiveRuntime? s_runtime;
    // Never read on purpose: the field holds the app-lifetime watch (the effect's owner reference).
    static Effect? s_watch;
    // Never read on purpose: the note's app-lifetime watch.
    static Effect? s_finishedWatch;
    static bool s_flushPosted;
    static readonly Action s_flush = static () => { s_flushPosted = false; s_runtime?.Flush(); };

    /// <summary>The words of the banner on screen, for its action; and the row facts by id, for the row verbs.</summary>
    static BlockReason s_bannerReason;
    static IReadOnlyList<TransferRowFacts> s_facts = Array.Empty<TransferRowFacts>();

    /// <summary>Start the one watch. Idempotent; UI thread.</summary>
    static void EnsureWatch()
    {
        if (s_runtime is not null) return;
        TransferBoard b = Transfers.Board;
        var live = new DownloadsLive[TransferBoard.Slots];
        for (int i = 0; i < live.Length; i++)
            live[i] = new DownloadsLive { Fraction = b.Live[i].Fraction, SpeedKey = b.Live[i].SpeedKey, EtaKey = b.Live[i].EtaKey, DoneKey = b.Live[i].DoneKey };
        s_live = live;
        s_total = new DownloadsLive { Fraction = b.TotalFraction, SpeedKey = b.TotalSpeedKey, EtaKey = b.TotalEtaKey, DoneKey = b.TotalDoneKey };
        s_runtime = new ReactiveRuntime { FrameRequested = RequestFlush };
        s_watch = new Effect(s_runtime, static () =>
        {
            _ = Transfers.Board.Version.Value;
            int view = s_view.Value;
            bool strip = ConnectivityRules.ShowsStrip(Connectivity.State.Value, Connectivity.Account.Value);
            // M5: the offline manager's inventory (the collections the page lists) and the indicator's "just finished" note.
            OfflineInventory inventory = Offline.Inventory.Value;
            string finished = OfflineUi.Finished.Value;
            _ = Offline.Episodes.Version.Value;                                   // M6: which collections are a show's new episodes
            Reproject(view, strip, inventory, finished);
        });
        // The note's own watch: a collection that turned Downloaded posts "Downloaded · 12 songs" (a write the projection above reads).
        s_finishedWatch = new Effect(s_runtime, static () => OfflineUi.NoteInventory(Offline.Inventory.Value));
    }

    static void RequestFlush()
    {
        if (s_flushPosted) return;
        s_flushPosted = true;
        Playback.ToUi(s_flush);
    }

    /// <summary>Map the board to the page: rows (filtered by <paramref name="view"/>), the indicator's running items, the totals with their words
    /// and the banner, and the issue lines; then the inventory's collections with nothing left to move (M5), and the indicator's "just finished"
    /// <paramref name="finished"/> note. Allocates; runs on structure events only.</summary>
    static void Reproject(int view, bool offlineStrip, OfflineInventory inventory, string finished)
    {
        TransferBoard board = Transfers.Board;
        IReadOnlyList<TransferRowFacts> facts = board.Rows.Peek();
        TransferTotals t = board.Totals.Peek();
        s_facts = facts;

        Span<int> waitingBy = stackalloc int[TransferRules.ReasonCount];
        int running = 0, waiting = 0, failed = 0, items = 0;
        var rows = new List<DownloadsRow>(facts.Count + 8);
        var active = new List<DownloadsRow>(3);
        BlockReason topReason = BlockReason.None;
        int topCount = 0;
        var shownGroups = new HashSet<string>(StringComparer.Ordinal);

        // The groups in the board's order; a show's new episodes (one group per episode) gather under their show's group.
        var runs = new List<(string Shown, int Start, int End)>();
        var order = new List<string>();
        var byShown = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < facts.Count;)
        {
            string groupId = facts[i].GroupId;
            int start = i;
            while (i < facts.Count && string.Equals(facts[i].GroupId, groupId, StringComparison.Ordinal)) i++;
            string shown = ShowGroupOf(groupId) ?? groupId;
            if (!byShown.TryGetValue(shown, out List<int>? list)) { byShown[shown] = list = []; order.Add(shown); }
            list.Add(runs.Count);
            runs.Add((shown, start, i));
        }

        foreach (string shown in order)
        {
            int done = 0, total = 0;
            bool paused = false, anyShown = false;
            int headerAt = rows.Count;
            string label = "";
            foreach (int r in byShown[shown])
            {
                (_, int start, int end) = runs[r];
                if (label.Length == 0) label = facts[start].GroupLabel;
                for (int k = start; k < end; k++)
                {
                    TransferRowFacts f = facts[k];
                    total++;
                    if (f.State == TransferState.Done) { done++; continue; }
                    paused |= f.GroupPaused;
                    items++;
                    DownloadsRow row = ItemRow(in f, t);
                    switch (row.State)
                    {
                        case DownloadsRowState.Running:
                        case DownloadsRowState.Finishing:
                            running++;
                            if (active.Count < 3 && f.LiveSlot >= 0) active.Add(row);
                            break;
                        case DownloadsRowState.Failed:
                            failed++;
                            break;
                        default:
                            waiting++;
                            if ((int)f.Reason < waitingBy.Length) waitingBy[(int)f.Reason]++;
                            break;
                    }
                    // Problems: what ended an item and what waits for something the user must fix or wait out.
                    bool problem = row.State == DownloadsRowState.Failed || row.Tone != DownloadsTone.Neutral;
                    if (view == 1 && !problem) continue;
                    if (!anyShown) { rows.Add(default); anyShown = true; }   // the header's place, filled below
                    rows.Add(row);
                }
            }
            if (!anyShown) continue;
            string count, link;
            if (ShowOfGroup(shown) is { } show)
            {
                // "New episodes · The Wavee Debrief", "1 of 2": the show's episodes on this PC of those the policy took.
                (int ready, int all, _) = EpisodeCounts(inventory, show);
                label = Strings.Downloads.Page.NewEpisodes(ShowTitle(show));
                count = Strings.Downloads.GroupCount(ready, all);
                link = ShowLink(show);
                foreach (int r in byShown[shown]) shownGroups.Add(facts[runs[r].Start].GroupId);
                shownGroups.Add(shown);
            }
            else
            {
                // An offline collection's group counts its songs as the inventory does ("5 of 12": what is on this PC), not the board's transfers.
                count = OfflineCount(inventory, shown) ?? Strings.Downloads.GroupCount(done, total);
                link = OfflineUi.CollectionOfGroup(shown) is { } key ? CollectionLink(key) : "";
                shownGroups.Add(shown);
            }
            rows[headerAt] = new DownloadsRow(DownloadsRowKind.Group, shown, label, "", DownloadsRowState.Waiting, "", DownloadsTone.Neutral, -1,
                paused ? DownloadsRowAction.Resume : DownloadsRowAction.None, count, paused, "", 0f, 0, "", link);
        }

        // M5: what is downloaded and has nothing left to move (every collection of the inventory without a group above), newest saved first.
        // A show's new episodes stand as one line for the show, where its newest one stands.
        if (view == 0)
        {
            HashSet<string>? showsListed = null;
            for (int c = inventory.Collections.Count - 1; c >= 0; c--)
            {
                OfflineCollection col = inventory.Collections[c];
                string groupId = Offline.GroupOf(col.Key);
                if (shownGroups.Contains(groupId) || col.Ready == 0) continue;
                if (Offline.Episodes.AutoShowOf(col.Key) is { } show)
                {
                    if (!(showsListed ??= new HashSet<string>(StringComparer.Ordinal)).Add(show) || shownGroups.Contains(EpisodesGroupPrefix + show)) continue;
                    (int ready, int all, long bytes) = EpisodeCounts(inventory, show);
                    string words = ready == all
                        ? Strings.Downloads.Page.EpisodeCount(ready, TransferText.Bytes(TransferRules.BytesKey(bytes)))
                        : Strings.Downloads.GroupCount(ready, all);
                    rows.Add(new DownloadsRow(DownloadsRowKind.Collection, EpisodesGroupPrefix + show, Strings.Downloads.Page.NewEpisodes(ShowTitle(show)), "",
                        DownloadsRowState.Waiting, Loc.Get(Strings.Downloads.Page.Downloaded), DownloadsTone.Neutral, -1, DownloadsRowAction.None, words, false, "", 1f, 0, "",
                        ShowLink(show)));
                    continue;
                }
                int songs = col.Ready + col.Pending;
                // A single episode downloaded by hand counts as an episode ("1 episode · 33 MB"), never a song.
                string stored = TransferText.Bytes(TransferRules.BytesKey(col.StoredBytes));
                string countText = col.Pending != 0 ? Strings.Downloads.GroupCount(col.Ready, songs)
                    : col.Kind == "episode" ? Strings.Downloads.Page.EpisodeCount(col.Ready, stored)
                    : Strings.Downloads.Page.CollectionCount(col.Ready, stored);
                rows.Add(new DownloadsRow(DownloadsRowKind.Collection, groupId, col.Title.Length > 0 ? col.Title : col.Key.Value, "", DownloadsRowState.Waiting,
                    Loc.Get(Strings.Downloads.Page.Downloaded), DownloadsTone.Neutral, -1, DownloadsRowAction.None, countText, col.Paused, "", 1f, 0, "",
                    CollectionLink(col.Key)));
            }
        }

        for (int r = 0; r < waitingBy.Length; r++)
            if (waitingBy[r] > topCount && (BlockReason)r is not (BlockReason.None or BlockReason.Queued)) { topCount = waitingBy[r]; topReason = (BlockReason)r; }

        // The banner: only for a reason some row waits for (ReadOnly is the process's own lock).
        if (t.ReadOnly && waitingBy[(int)BlockReason.ReadOnly] == 0 && items > 0) waitingBy[(int)BlockReason.ReadOnly] = 1;
        BlockReason banner = TransferRules.Banner(waitingBy, offlineStrip);
        s_bannerReason = banner;

        s_rows.Value = rows;
        s_active.Value = active;
        s_totals.Value = Totals(t, running, waiting, failed, items, banner, waitingBy, topReason, finished);
        s_issues.Value = Issues(board.Issues.Peek());
    }

    /// <summary>One item: its state, its chip and tone (transfer plan 12.2), its row verb.</summary>
    static DownloadsRow ItemRow(in TransferRowFacts f, in TransferTotals t)
    {
        string totalText = f.Length > 0 ? Strings.Downloads.DoneOf(TransferText.Bytes(TransferRules.BytesKey(f.Length))) : "";
        string doneText = TransferText.Bytes(TransferRules.BytesKey(f.DurableBytes));
        float fraction = f.Length > 0 ? (float)Math.Clamp((double)f.DurableBytes / f.Length, 0, 1) : 0f;

        DownloadsRowState state;
        string chip = "";
        DownloadsTone tone = DownloadsTone.Neutral;
        DownloadsRowAction action = DownloadsRowAction.None;
        long retryAt = 0;

        if (f.State == TransferState.Failed)
        {
            state = DownloadsRowState.Failed;
            chip = FaultWords(f.LastFault);
            tone = DownloadsTone.Critical;
            action = DownloadsRowAction.Retry;
        }
        else if (f.State == TransferState.Committing)
        {
            state = DownloadsRowState.Finishing;
            chip = Loc.Get(Strings.Downloads.Chip.Finishing);
        }
        else if (f.LiveSlot >= 0 && f.Reason == BlockReason.None)
        {
            state = DownloadsRowState.Running;
        }
        else
        {
            state = f.Reason == BlockReason.Queued || f.Reason == BlockReason.None ? DownloadsRowState.Waiting : DownloadsRowState.Blocked;
            (chip, tone) = ReasonWords(f.Reason, t);
            if (f.Reason == BlockReason.RetryAt) retryAt = f.RetryAtUtcMs;
            if (TransferRules.OverrideFor(f.Reason) != GateOverride.None) action = DownloadsRowAction.DownloadNow;
        }
        return new DownloadsRow(DownloadsRowKind.Item, f.Id, f.Label, totalText, state, chip, tone, state == DownloadsRowState.Running ? f.LiveSlot : -1,
            action, "", f.GroupPaused, doneText, fraction, retryAt, f.GroupLabel);
    }

    /// <summary>A reason's chip words and tone (transfer plan 12.2).</summary>
    static (string Words, DownloadsTone Tone) ReasonWords(BlockReason reason, in TransferTotals t) => reason switch
    {
        BlockReason.PausedAll or BlockReason.PausedGroup => (Loc.Get(Strings.Downloads.Chip.Paused), DownloadsTone.Neutral),
        BlockReason.Storage => (Loc.Get(Strings.Downloads.Chip.Storage), DownloadsTone.Critical),
        BlockReason.Auth => (Loc.Get(Strings.Downloads.Chip.Auth), DownloadsTone.Critical),
        BlockReason.Offline => (Loc.Get(Strings.Downloads.Chip.Offline), DownloadsTone.Caution),
        BlockReason.CaptivePortal => (Loc.Get(Strings.Downloads.Chip.Portal), DownloadsTone.Caution),
        BlockReason.HostDown => (Loc.Get(Strings.Downloads.Chip.HostDown), DownloadsTone.Caution),
        BlockReason.Metered => (Loc.Get(Strings.Downloads.Chip.Metered), DownloadsTone.Neutral),
        BlockReason.BatterySaver => (Loc.Get(Strings.Downloads.Chip.Saver), DownloadsTone.Neutral),
        BlockReason.OnBattery => (Loc.Get(Strings.Downloads.Chip.Battery), DownloadsTone.Neutral),
        BlockReason.ScheduleWindow => (Strings.Downloads.Chip.Schedule(HourWords(t.WindowStart)), DownloadsTone.Neutral),
        BlockReason.RetryAt => (Loc.Get(Strings.Downloads.Chip.Waiting), DownloadsTone.Caution),
        BlockReason.Playback => (Loc.Get(Strings.Downloads.Chip.Playback), DownloadsTone.Neutral),
        BlockReason.Moving => (Loc.Get(Strings.Downloads.Chip.Moving), DownloadsTone.Neutral),
        BlockReason.ReadOnly => (Loc.Get(Strings.Downloads.Chip.ReadOnly), DownloadsTone.Neutral),
        _ => (Loc.Get(Strings.Downloads.Chip.Waiting), DownloadsTone.Neutral),
    };

    /// <summary>A fault's short words (the Failed chip).</summary>
    internal static string FaultWords(TransferFault fault) => fault switch
    {
        TransferFault.HashMismatch or TransferFault.PartHashMismatch or TransferFault.CommitCorrupt => Loc.Get(Strings.Downloads.Fault.Hash),
        TransferFault.Gone => Loc.Get(Strings.Downloads.Fault.Gone),
        TransferFault.VolumeGone => Loc.Get(Strings.Downloads.Fault.Volume),
        TransferFault.PathTooLong => Loc.Get(Strings.Downloads.Fault.Path),
        TransferFault.AccessDenied => Loc.Get(Strings.Downloads.Fault.Denied),
        TransferFault.ClientError or TransferFault.ServerError or TransferFault.Auth or TransferFault.CommitRejected => Loc.Get(Strings.Downloads.Fault.Server),
        TransferFault.Dns or TransferFault.Connect or TransferFault.Tls or TransferFault.Reset or TransferFault.EarlyEnd or TransferFault.Stall
            or TransferFault.CaptivePortal => Loc.Get(Strings.Downloads.Fault.Network),
        _ => Loc.Get(Strings.Downloads.Fault.Unknown),
    };

    /// <summary>An hour of the schedule window in the system's short time pattern ("01:00").</summary>
    static string HourWords(int minutes) => TransferText.Hours[Math.Clamp(minutes, 0, 24 * 60 - 1) / 60];

    // ══ new episodes and links (M6, G7) ══════════════════════════════════════════════════════════════════════════════

    /// <summary>The prefix of a show's gathered new-episode group ("episodes:" + the show's uri).</summary>
    const string EpisodesGroupPrefix = "episodes:";

    /// <summary>The gathered group a transfer group belongs to: a show's new episodes; null for any other group.</summary>
    static string? ShowGroupOf(string groupId)
        => OfflineUi.CollectionOfGroup(groupId) is { } key && Offline.Episodes.AutoShowOf(key) is { } show ? EpisodesGroupPrefix + show : null;

    /// <summary>The show of a gathered group's id, or null.</summary>
    static string? ShowOfGroup(string id) => id.StartsWith(EpisodesGroupPrefix, StringComparison.Ordinal) ? id[EpisodesGroupPrefix.Length..] : null;

    /// <summary>A show's new episodes: on this PC, taken (on their way or stored), and their stored bytes.</summary>
    static (int Ready, int All, long Bytes) EpisodeCounts(OfflineInventory inventory, string show)
    {
        int ready = 0, all = 0;
        long bytes = 0;
        foreach (OfflineCollection c in inventory.Collections)
        {
            if (!string.Equals(Offline.Episodes.AutoShowOf(c.Key), show, StringComparison.Ordinal)) continue;
            all += c.Ready + c.Pending;
            ready += c.Ready;
            bytes += c.StoredBytes;
        }
        return (ready, all, bytes);
    }

    /// <summary>A show's name for its group: the show page's title (a developer link names the page it stands in for), else the
    /// show's uri (a fixture show has no page).</summary>
    static string ShowTitle(string show)
    {
        EntityUri page = EntityUri.Parse(Offline.Episodes.PageShowOf(show));
        if (page.IsValid && page.Kind == EntityKind.Show)
        {
            Show s = Entities.Show(page);
            if (s.IsValid && s.Knows(ShowFields.Title) && s.Title.Length > 0) return s.Title;
        }
        return show;
    }

    /// <summary>The show page a show's lines open, or "" when it has none.</summary>
    static string ShowLink(string show)
    {
        string page = Offline.Episodes.PageShowOf(show);
        EntityUri uri = EntityUri.Parse(page);
        return uri.IsValid && uri.Kind == EntityKind.Show ? page : "";
    }

    /// <summary>The page a saved collection opens: the page a developer link stands it in for, else its own uri when that is a page
    /// (a playlist, an album, Liked Songs, an episode); "" for none.</summary>
    static string CollectionLink(CollectionKey key)
    {
        string uri = Offline.LinkedUriOf(key.Value) ?? key.Value;
        EntityUri page = EntityUri.Parse(uri);
        return page.IsValid && OfflineUi.CarriesControl(page.Kind) ? uri : "";
    }

    /// <summary>A line's click: its page.</summary>
    static void OpenLink(string link)
    {
        EntityUri page = EntityUri.Parse(link);
        if (page.IsValid) Shell.GoTo(Shell.For(page));
    }

    /// <summary>An offline collection's group "5 of 12" from the inventory; null for any other group.</summary>
    static string? OfflineCount(OfflineInventory inventory, string groupId)
    {
        foreach (OfflineCollection c in inventory.Collections)
            if (string.Equals(Offline.GroupOf(c.Key), groupId, StringComparison.Ordinal))
                return Strings.Downloads.GroupCount(c.Ready, c.Ready + c.Pending);
        return null;
    }

    static DownloadsTotals Totals(in TransferTotals t, int running, int waiting, int failed, int items, BlockReason banner, ReadOnlySpan<int> waitingBy,
        BlockReason topReason, string finished)
    {
        string totalText = t.TotalBytes > 0 ? Strings.Downloads.DoneOf(TransferText.Bytes(TransferRules.BytesKey(t.TotalBytes))) : "";
        string drive = t.Volume ?? "";
        (DownloadsBanner kind, string title, string text, string action) = BannerWords(banner, t, waitingBy);

        DownloadsActivity activity;
        string activityText;
        if (items == 0 && finished.Length > 0) { activity = DownloadsActivity.Finished; activityText = finished; }   // "Downloaded · 12 songs", 4 s
        else if (items == 0) { activity = DownloadsActivity.Idle; activityText = ""; }
        else if (running > 0) { activity = DownloadsActivity.Active; activityText = Strings.Downloads.Indicator.Progress(running, items); }
        else if (failed > 0) { activity = DownloadsActivity.Attention; activityText = Strings.Downloads.Indicator.Attention(failed); }
        else if (topReason is BlockReason.Offline or BlockReason.CaptivePortal) { activity = DownloadsActivity.Offline; activityText = Strings.Downloads.Indicator.Offline(waiting); }
        else
        {
            activity = DownloadsActivity.Blocked;
            // A user's pause (all, or one group such as the AI-lyrics pack) reads "Paused" once; a gate reads "Paused · Metered network".
            activityText = t.PausedAll || topReason is BlockReason.None or BlockReason.PausedAll or BlockReason.PausedGroup
                ? Loc.Get(Strings.Downloads.Chip.Paused)
                : Strings.Downloads.Indicator.Blocked(ReasonWords(topReason, t).Words);
        }
        int listed = Math.Min(running, 3);
        return new DownloadsTotals(
            running, waiting, failed, items, t.PausedAll, totalText,
            TransferText.Bytes(TransferRules.BytesKey(Math.Max(0, t.FreeBytes))),
            Strings.Downloads.Figure.Free(drive),
            Strings.Downloads.Stat.Running(running), Strings.Downloads.Stat.Waiting(waiting), failed > 0 ? Strings.Downloads.Stat.Problems(failed) : "",
            kind, title, text, action,
            activity, activityText, Strings.Downloads.Indicator.Title(running, items),
            items > listed ? Strings.Downloads.Indicator.More(items - listed) : "");
    }

    static DownloadsTotals EmptyTotals() => new(0, 0, 0, 0, false, "", "", "", "", "", "", DownloadsBanner.None, "", "", "", DownloadsActivity.Idle, "", "", "");

    /// <summary>The banner's kind and words (transfer plan 12.3).</summary>
    static (DownloadsBanner Kind, string Title, string Text, string Action) BannerWords(BlockReason reason, in TransferTotals t, ReadOnlySpan<int> waitingBy)
    {
        int count = (int)reason < waitingBy.Length ? waitingBy[(int)reason] : 0;
        return reason switch
        {
            BlockReason.ReadOnly => (DownloadsBanner.ReadOnly, Loc.Get(Strings.Downloads.Banner.ReadOnly), "", ""),
            BlockReason.Storage => (DownloadsBanner.Storage, Strings.Downloads.Banner.StorageTitle(t.Volume ?? ""),
                Strings.Downloads.Banner.StorageText(TransferText.Bytes(TransferRules.BytesKey(Math.Max(0, t.ShortBy)))), Loc.Get(Strings.Downloads.Banner.StorageAction)),
            BlockReason.Auth => (DownloadsBanner.SignIn, Loc.Get(Strings.Downloads.Banner.SignInTitle),
                Strings.Downloads.Banner.SignInText(ProviderName?.Invoke(t.AuthProviderId ?? "") ?? t.AuthProviderId ?? ""),
                SignIn is null ? "" : Loc.Get(Strings.Downloads.Banner.SignInAction)),
            BlockReason.CaptivePortal => (DownloadsBanner.Portal, Loc.Get(Strings.Downloads.Banner.Portal), "", Loc.Get(Strings.Downloads.Banner.PortalAction)),
            BlockReason.Offline => (DownloadsBanner.Offline, Loc.Get(Strings.Downloads.Banner.OfflineTitle), Loc.Get(Strings.Downloads.Banner.OfflineText), ""),
            BlockReason.Metered => (DownloadsBanner.Metered, Loc.Get(Strings.Downloads.Banner.Metered), Strings.Downloads.Banner.Waiting(count), Loc.Get(Strings.Downloads.Banner.Anyway)),
            BlockReason.BatterySaver => (DownloadsBanner.BatterySaver, Loc.Get(Strings.Downloads.Banner.Saver), Strings.Downloads.Banner.Waiting(count), Loc.Get(Strings.Downloads.Banner.Anyway)),
            BlockReason.OnBattery => (DownloadsBanner.OnBattery, Loc.Get(Strings.Downloads.Banner.Battery), Strings.Downloads.Banner.Waiting(count), Loc.Get(Strings.Downloads.Banner.Anyway)),
            BlockReason.ScheduleWindow => (DownloadsBanner.Schedule, Strings.Downloads.Banner.Schedule(HourWords(t.WindowStart)), Strings.Downloads.Banner.Waiting(count),
                Loc.Get(Strings.Downloads.DownloadNow)),
            // No action: Resume all is the head's (and the flyout foot's) one verb; the banner only says why nothing moves.
            BlockReason.PausedAll => (DownloadsBanner.Paused, Loc.Get(Strings.Downloads.Banner.Paused), "", ""),
            _ => (DownloadsBanner.None, "", "", ""),
        };
    }

    /// <summary>The issue log's lines, newest first (transfer plan 12.1, Recent issues).</summary>
    static IReadOnlyList<DownloadsIssue> Issues(IReadOnlyList<TransferIssue> log)
    {
        if (log.Count == 0) return Array.Empty<DownloadsIssue>();
        string pattern = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
        var lines = new DownloadsIssue[log.Count];
        for (int k = 0; k < lines.Length; k++)
        {
            TransferIssue e = log[k];
            string time = DateTimeOffset.FromUnixTimeMilliseconds(e.AtUtcMs).ToLocalTime().ToString(pattern, CultureInfo.CurrentCulture);
            bool ended = e.Event == TransferEvent.Failed;
            lines[k] = new DownloadsIssue(time, e.Label, IssueWords(in e), ended ? e.Id : "", ended);
        }
        return lines;
    }

    static string IssueWords(in TransferIssue e)
    {
        int seconds = Math.Max(1, (e.Ms + 999) / 1000);
        if (e.Event == TransferEvent.Failed)
            return e.Fault switch
            {
                TransferFault.HashMismatch or TransferFault.PartHashMismatch => Loc.Get(Strings.Downloads.Issue.HashStopped),
                TransferFault.Gone => Loc.Get(Strings.Downloads.Issue.Gone),
                _ => FaultWords(e.Fault),
            };
        return e.Fault switch
        {
            TransferFault.ServerBusy or TransferFault.Throttled => Strings.Downloads.Issue.Busy(e.Status, seconds),
            TransferFault.Reset or TransferFault.EarlyEnd => Strings.Downloads.Issue.Reset(TransferText.Bytes(TransferRules.BytesKey(e.Bytes))),
            TransferFault.Stall => Strings.Downloads.Issue.Stall(seconds),
            TransferFault.HashMismatch or TransferFault.PartHashMismatch => Loc.Get(Strings.Downloads.Issue.Hash),
            TransferFault.ValidatorChanged or TransferFault.PlanChanged => Loc.Get(Strings.Downloads.Issue.Changed),
            TransferFault.Gone => Loc.Get(Strings.Downloads.Issue.Gone),
            TransferFault.DiskFull => Loc.Get(Strings.Downloads.Issue.DiskFull),
            TransferFault.Sharing => Loc.Get(Strings.Downloads.Issue.Sharing),
            _ => FaultWords(e.Fault),
        };
    }

    // ══ cached words for live figures (UI thread) ════════════════════════════════════════════════════════════════════

    static readonly Dictionary<int, string> s_retry = [];
    static readonly string?[] s_percent = new string?[101];

    /// <summary>"Retrying in 12 s" for a deadline, now. A second seen before costs nothing.</summary>
    static string RetryWords(long retryAtUtcMs)
    {
        long left = retryAtUtcMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int seconds = left <= 0 ? 0 : (int)Math.Min(int.MaxValue, (left + 999) / 1000);
        if (s_retry.TryGetValue(seconds, out string? text)) return text;
        text = Strings.Downloads.Chip.Retry(seconds);
        s_retry[seconds] = text;
        return text;
    }

    /// <summary>"34%": the 101 strings are made once each.</summary>
    static string PercentWords(int percent)
    {
        int p = Math.Clamp(percent, 0, 100);
        return s_percent[p] ??= string.Create(CultureInfo.CurrentCulture, $"{p}%");
    }

    // ══ verbs ════════════════════════════════════════════════════════════════════════════════════════════════════════

    static void Act(string id, DownloadsRowAction action)
    {
        var tid = new TransferId(id);
        switch (action)
        {
            case DownloadsRowAction.DownloadNow:
                Transfers.Boost(tid, GateOverride.All);
                break;
            case DownloadsRowAction.Retry:
                Transfers.Retry(tid);
                break;
            case DownloadsRowAction.Resume:
                for (int i = 0; i < s_facts.Count; i++)
                    if (string.Equals(s_facts[i].Id, id, StringComparison.Ordinal)) { PauseGroup(s_facts[i].GroupId, false); break; }
                break;
        }
    }

    /// <summary>A group's Pause or Resume. An offline collection's group pauses the COLLECTION (M5: the inventory's own pause, which holds its
    /// transfers, so the page, the header control and the marks say Paused together); any other group pauses on the board.</summary>
    static void PauseGroup(string groupId, bool on)
    {
        if (ShowOfGroup(groupId) is { } show)
        {
            foreach (OfflineCollection c in Offline.Current.Collections)
                if (string.Equals(Offline.Episodes.AutoShowOf(c.Key), show, StringComparison.Ordinal)) OfflineUi.SetPaused(c.Key, on);
            return;
        }
        if (OfflineUi.CollectionOfGroup(groupId) is { } key) OfflineUi.SetPaused(key, on);
        else Transfers.PauseGroup(groupId, on);
    }

    /// <summary>The banner's action. "Download anyway" boosts every row waiting for that reason once; the setting stays as it is.</summary>
    static void BannerAct()
    {
        BlockReason reason = s_bannerReason;
        switch (reason)
        {
            case BlockReason.Storage:
                Settings.Open("storage");
                break;
            case BlockReason.Auth:
                SignIn?.Invoke(Transfers.Board.Totals.Peek().AuthProviderId ?? "");
                break;
            case BlockReason.CaptivePortal:
                Shell.OpenBrowser(PortalProbe);
                break;
            case BlockReason.Metered or BlockReason.BatterySaver or BlockReason.OnBattery or BlockReason.ScheduleWindow:
                GateOverride gates = TransferRules.OverrideFor(reason);
                for (int i = 0; i < s_facts.Count; i++)
                    if (s_facts[i].Reason == reason) Transfers.Boost(new TransferId(s_facts[i].Id), gates);
                break;
        }
    }

    /// <summary>The page a captive portal redirects (the system's own connectivity probe, which a portal intercepts).</summary>
    const string PortalProbe = "http://www.msftconnecttest.com/redirect";
}
