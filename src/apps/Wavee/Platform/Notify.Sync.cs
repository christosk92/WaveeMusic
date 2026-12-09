// ── Platform/Notify.Sync.cs ─────────────────────────────────────────────────────────────────────────────────────────
// The Sync UI's core (offline-app-behaviour 10.4-10.6, 7.6.1, 7.7; package O12): the notification centre's Sync group, the detail status
// line's sync segments, the row marks of the 14 DIP mark slot, the bell's attention, and the two outbox toasts.
//
// Role: CORE
// Owner: O12
//
// WHAT THIS READS. The outbox host's published index (`Outbox.Rows`, `Version`, `FailedCount`; UI thread) and the connection
// (`Connectivity.State`, `OfflineModeOn`). Its verbs are the outbox's own (`Outbox.Retry`, `Outbox.Discard`, `Outbox.EnqueueAsync`). Every
// word is built here; a theme draws the group (`Theming/Contracts/NotificationsProps.cs`, `SyncGroup`) and the marks (`SyncUi.MarkOf`).
//
// QUIET WHILE IT WAITS (10.1). Waiting is the row mark and the status line's count, never the bell. Online, a change is sent at once, so
// nothing waiting shows until it has waited 2 s (`Lingering`): a normal online like never flashes a "Syncing…". A failure raises the bell's
// attention and, once per outage of failures, a toast with "Review".

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using FluentGpu.Controls;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee;

/// <summary>What a row's mark slot says about the row's own actions (10.5): a failed sync outranks a pending one, and either outranks the
/// download marks.</summary>
public enum SyncMark : byte { None, Pending, Failed }

/// <summary>The Sync UI's decisions and words (O12). UI thread.</summary>
internal static class SyncUi
{
    /// <summary>A waiting action shows online only after it has waited this long (10.4: "shown only after 2 s").</summary>
    public const int LingerMs = 2_000;

    static bool s_installed;

    /// <summary>Register the status line's three sync readings (10.4 priorities 1-3). Once, at startup (UI thread).</summary>
    public static void Install()
    {
        if (s_installed) return;
        s_installed = true;
        Detail.AddStatusSource(FailedReading);
        Detail.AddStatusSource(NotSyncedReading);
        Detail.AddStatusSource(WaitingReading);
    }

    /// <summary>Open the notification centre at its Sync group (the status line's and the failure toast's "Review"). Set by the shell; null
    /// before it mounts.</summary>
    public static Action? OpenPanel { get; set; }

    static readonly Action s_review = Review;

    /// <summary>"Review": the panel on the All filter, so the Sync group shows.</summary>
    public static void Review()
    {
        Notify.Filter.Value = NotifyFilter.All;
        OpenPanel?.Invoke();
    }

    /// <summary>Does the panel's filter show the Sync group? All and Activity (a sync is the user's own activity).</summary>
    public static bool ShowsGroup(NotifyFilter filter) => filter is NotifyFilter.All or NotifyFilter.Activity;

    // ══ 1. THE BELL ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The bell's count: the feed's unread rows, plus one while anything failed to sync (10.6: "The bell shows its attention while
    /// anything has failed. Waiting actions alone do not raise it."). Tracked.</summary>
    public static int BellCount() => Notify.Unread.Value + (Outbox.FailedCount.Value > 0 ? 1 : 0);

    // ══ 2. LINGERING (the 2 s rule) ══════════════════════════════════════════════════════════════════════════════════

    /// <summary>Has some waiting action of the live account waited <see cref="LingerMs"/> or more? Re-checked by a one-shot timer, so the
    /// readings follow without a frame tick.</summary>
    static readonly Signal<bool> s_lingering = new(false);
    static Timer? s_timer;
    static readonly Action s_recheck = Recheck;

    static void Recheck()
    {
        long now = NowMs();
        bool lingering = false;
        long nextDue = long.MaxValue;
        foreach (PendingAction r in Outbox.Rows)
        {
            if (r.State == ActionState.Failed) continue;
            long since = Since(r);
            if (now - since >= LingerMs) { lingering = true; break; }
            nextDue = Math.Min(nextDue, since + LingerMs - now);
        }
        s_lingering.Value = lingering;
        if (!lingering && nextDue != long.MaxValue)
        {
            s_timer ??= new Timer(static _ => Outbox.Post(s_recheck), null, Timeout.Infinite, Timeout.Infinite);
            s_timer.Change(Math.Max(1L, nextDue), Timeout.Infinite);
        }
    }

    /// <summary>When the row began to wait in its present state: its send for a Sending row, else its last change.</summary>
    static long Since(PendingAction r) => r.State == ActionState.Sending && r.SentAtUtcMs > 0 ? r.SentAtUtcMs : Math.Max(r.CreatedAtUtcMs, r.UpdatedAtUtcMs);

    // ══ 3. THE WATCHER: the lingering timer and the two toasts ═══════════════════════════════════════════════════════

    static readonly long s_sessionStartMs = NowMs();
    static long s_maxSeenId = -1;
    static bool s_queuedSaid, s_failedSaid;

    /// <summary>The frame's effect (tracked): the outbox's index and the connection. Says, each once (10.6): the first action queued in an
    /// outage ("You're offline — this change will sync when you're back.", key <c>outbox.queued</c>, re-armed online), and the first failure
    /// ("{n} changes didn't sync." with "Review", key <c>outbox.failed</c>, re-armed when nothing has failed). Rows read from offline.db at a
    /// start are not news: only rows made or failed in this session say anything.</summary>
    public static void Watch()
    {
        _ = Outbox.Version.Value;
        int failedNow = Outbox.FailedCount.Value;
        NetState state = Connectivity.State.Value;
        PendingAction[] rows = Outbox.Rows;
        Recheck();

        long maxId = s_maxSeenId;
        bool queued = false;
        int failedHere = 0;
        foreach (PendingAction r in rows)
        {
            if (r.State == ActionState.Failed) { if (r.UpdatedAtUtcMs >= s_sessionStartMs) failedHere++; }
            else if (s_maxSeenId >= 0 && r.Id > s_maxSeenId && r.CreatedAtUtcMs >= s_sessionStartMs) queued = true;
            if (r.Id > maxId) maxId = r.Id;
        }
        s_maxSeenId = Math.Max(maxId, 0);

        if (state == NetState.Online) s_queuedSaid = false;
        else if (queued && !s_queuedSaid && state != NetState.Connecting)
        {
            s_queuedSaid = true;
            Notify.Say(Loc.Get(Strings.Detail.Edit.QueuedOffline), InfoBarSeverity.Informational, dedupeKey: "outbox.queued");
        }

        if (failedNow == 0) s_failedSaid = false;
        else if (failedHere > 0 && !s_failedSaid)
        {
            s_failedSaid = true;
            Notify.Say(Strings.Sync.FailedToast(failedNow), InfoBarSeverity.Warning,
                actionLabel: Loc.Get(Strings.Sync.Review), onAction: s_review, dedupeKey: "outbox.failed");
        }
    }

    // ══ 4. THE ROW MARKS (10.5) ══════════════════════════════════════════════════════════════════════════════════════

    static int s_marksVersion = -1;
    static Dictionary<EntityId, SyncMark> s_marks = [];
    static Dictionary<EntityId, string> s_whys = [];

    /// <summary>The mark a row of <paramref name="t"/> wears: Failed when an action on it failed, Pending when one waits, else None (the
    /// download marks then). Keyed by the item an action acts on, whatever list it acts in. Tracked (the outbox's version); no allocation
    /// on a read.</summary>
    public static SyncMark MarkOf(Track t)
    {
        int v = Outbox.Version.Value;
        if (v != s_marksVersion) RebuildMarks(v);
        if (s_marks.Count == 0 || t.Slot <= 0) return SyncMark.None;
        return s_marks.TryGetValue(t.Id, out SyncMark m) ? m : SyncMark.None;
    }

    /// <summary>The mark's tooltip: "Waiting to sync", or "Didn't sync · {reason}". Tracked.</summary>
    public static string MarkTip(Track t) => MarkOf(t) switch
    {
        SyncMark.Failed => Strings.Sync.FailedMark(s_whys.TryGetValue(t.Id, out string? why) ? why : Loc.Get(Strings.Sync.Why.Invalid)),
        SyncMark.Pending => Loc.Get(Strings.Sync.PendingMark),
        _ => "",
    };

    static void RebuildMarks(int version)
    {
        s_marksVersion = version;
        PendingAction[] rows = Outbox.Rows;
        if (rows.Length == 0)
        {
            if (s_marks.Count > 0) { s_marks = []; s_whys = []; }
            return;
        }
        var marks = new Dictionary<EntityId, SyncMark>();
        var whys = new Dictionary<EntityId, string>();
        foreach (PendingAction r in rows)
        {
            if (r.Subject is not { Length: > 0 } subject || !EntityId.TryParse(subject, out EntityId id) || !id.IsValid) continue;
            if (r.State == ActionState.Failed)
            {
                marks[id] = SyncMark.Failed;
                whys.TryAdd(id, Why(r));
            }
            else if (!marks.ContainsKey(id)) marks[id] = SyncMark.Pending;
        }
        s_marks = marks;
        s_whys = whys;
    }

    // ══ 5. THE STATUS LINE (10.4, priorities 1-3) ════════════════════════════════════════════════════════════════════

    /// <summary>Priority 1: "{n} changes didn't sync" with "Review". A create of a playlist made on this PC is priority 2's, not counted here.</summary>
    static bool FailedReading(EntityUri subject, Track.TableSource? rows, out Detail.StatusSegment segment)
    {
        segment = default;
        _ = Outbox.Version.Value;
        if (!subject.IsValid || Outbox.Rows.Length == 0) return false;
        string uri = subject.Text;
        int n = 0;
        foreach (PendingAction r in Outbox.Rows)
            if (r.State == ActionState.Failed && r.Target == uri && !OutboxRules.IsCreate(r.Kind)) n++;
        if (n == 0) return false;
        segment = new Detail.StatusSegment(Detail.StatusPriority.SyncFailed, Strings.Sync.FailedHeading(n), Icons.Warning, Detail.StatusTone.Attention,
            Loc.Get(Strings.Sync.Review), s_review);
        return true;
    }

    /// <summary>Priority 2: a playlist made on this PC whose create failed: "Not synced" with "Try again".</summary>
    static bool NotSyncedReading(EntityUri subject, Track.TableSource? rows, out Detail.StatusSegment segment)
    {
        segment = default;
        _ = Outbox.Version.Value;
        if (!subject.IsValid || Outbox.Rows.Length == 0) return false;
        string uri = subject.Text;
        foreach (PendingAction r in Outbox.Rows)
        {
            if (r.State != ActionState.Failed || !OutboxRules.IsCreate(r.Kind) || r.Target != uri) continue;
            long id = r.Id;
            segment = new Detail.StatusSegment(Detail.StatusPriority.NotSynced, Loc.Get(Strings.Sync.NotSynced), Icons.Warning, Detail.StatusTone.Attention,
                Loc.Get(Strings.Sync.TryAgain), () => _ = Outbox.Retry(id));
            return true;
        }
        return false;
    }

    /// <summary>Priority 3: "{n} changes waiting to sync" while not online; online, "Syncing…" for a send that has run 2 s, or the count for
    /// actions held back that long (a retry's wait).</summary>
    static bool WaitingReading(EntityUri subject, Track.TableSource? rows, out Detail.StatusSegment segment)
    {
        segment = default;
        _ = Outbox.Version.Value;
        if (!subject.IsValid || Outbox.Rows.Length == 0) return false;
        string uri = subject.Text;
        int waiting = 0;
        bool sending = false;
        foreach (PendingAction r in Outbox.Rows)
        {
            if (r.State == ActionState.Failed || r.Target != uri) continue;
            waiting++;
            sending |= r.State == ActionState.Sending;
        }
        if (waiting == 0) return false;
        bool online = Connectivity.State.Value == NetState.Online;
        if (online && !s_lingering.Value) return false;
        string text = online && sending ? Loc.Get(Strings.Sync.Syncing) : Strings.Sync.Waiting(waiting);
        segment = new Detail.StatusSegment(Detail.StatusPriority.Sync, text, Icons.Refresh);
        return true;
    }

    // ══ 6. THE SYNC GROUP (10.6) ═════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The group as it stands (tracked: the outbox's version, the connection, Offline mode, the 2 s rule). <paramref name="overlay"/> is
    /// where "Discard all" asks first.</summary>
    public static SyncGroup Group(IOverlayService? overlay)
    {
        _ = Outbox.Version.Value;
        NetState state = Connectivity.State.Value;
        bool mode = Connectivity.OfflineModeOn.Value || state == NetState.OfflineMode;
        bool lingering = s_lingering.Value;
        PendingAction[] rows = Outbox.Rows;
        if (rows.Length == 0) return SyncGroup.Empty;

        long now = NowMs();
        int waiting = 0, sending = 0;
        List<PendingAction>? failed = null;
        List<SyncCard>? old = null;
        foreach (PendingAction r in rows)
        {
            if (r.State == ActionState.Failed) { (failed ??= []).Add(r); continue; }
            waiting++;
            if (r.State == ActionState.Sending) sending++;
            if (now - r.CreatedAtUtcMs >= OutboxRules.LongWaitMs && r.State != ActionState.Sending)
            {
                long id = r.Id;
                (old ??= []).Add(new SyncCard("sync:old:" + id.ToString(CultureInfo.InvariantCulture), OldWhat(r, rows),
                    Strings.Sync.Since(ShortDate(r.CreatedAtUtcMs)), new SyncVerb(Loc.Get(Strings.Sync.Discard), () => _ = Outbox.Discard(id)), null));
            }
        }

        SyncHeadState head = SyncHeadState.None;
        string headTitle = "", headBody = "";
        SyncVerb? headVerb = null;
        if (waiting > 0 && (state != NetState.Online || lingering))
        {
            if (sending > 0 && !mode)
            {
                head = SyncHeadState.Sending;
                headTitle = Strings.Sync.Sending(waiting);
            }
            else if (mode)
            {
                head = SyncHeadState.WaitingMode;
                headTitle = Strings.Sync.Waiting(waiting);
                headBody = Loc.Get(Strings.Sync.WaitingMode);
                // "Go online" through the toggles' one door: it writes the setting too, so the next start is not in Offline mode again.
                headVerb = new SyncVerb(Loc.Get(Strings.Net.Strip.ModeAction), static () => Shell.RequestOfflineMode(false, null));
            }
            else
            {
                head = SyncHeadState.Waiting;
                headTitle = Strings.Sync.Waiting(waiting);
                headBody = state == NetState.Online ? "" : Loc.Get(Strings.Sync.WaitingBody);
            }
        }

        string failedHeading = "";
        SyncVerb? discardAll = null;
        IReadOnlyList<SyncCard> cards = [];
        if (failed is { Count: > 0 })
        {
            failedHeading = Strings.Sync.FailedHeading(failed.Count);
            long[] ids = new long[failed.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = failed[i].Id;
            int count = ids.Length;
            discardAll = new SyncVerb(Loc.Get(Strings.Sync.DiscardAll), () => Controls.Confirm(overlay, Strings.Sync.DiscardAllConfirm(count),
                Loc.Get(Strings.Sync.DiscardAllBody), Loc.Get(Strings.Sync.DiscardAll), () => DiscardEach(ids)));
            cards = FailedCards(failed, rows);
        }

        return new SyncGroup
        {
            Head = head, HeadTitle = headTitle, HeadBody = headBody, HeadVerb = headVerb,
            Old = old ?? (IReadOnlyList<SyncCard>)[],
            FailedHeading = failedHeading, DiscardAll = discardAll, Failed = cards,
        };
    }

    /// <summary>The failed rows as cards (7.6.1, 7.7, 10.6), oldest first:
    /// <list type="bullet">
    /// <item>an unconfirmed create: "Wavee couldn't confirm that {name} was created." [Create it] [Discard]; an unconfirmed add: "1 song may not
    /// have been added to {name}." [Add again] [Dismiss]. Both resend with a new key only on that click;</item>
    /// <item>a rename refused because the name changed elsewhere: "{name} was renamed on another device. Your name “{mine}” wasn't applied."
    /// [Use mine] [Dismiss];</item>
    /// <item>a playlist's lost permission or its deletion, one card per playlist: "You can no longer edit {name}. {n} changes weren't applied." /
    /// "{name} no longer exists. …" [Save to a new playlist] (when the failures include adds) [Discard];</item>
    /// <item>anything else, one card per list, kind and reason: "{what} · {why}" [Try again] [Discard].</item>
    /// </list></summary>
    static List<SyncCard> FailedCards(List<PendingAction> failed, PendingAction[] all)
    {
        var cards = new List<SyncCard>(failed.Count);
        var groups = new Dictionary<string, List<PendingAction>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (PendingAction r in failed)
        {
            string id = r.Id.ToString(CultureInfo.InvariantCulture);
            if (r.Error == ActionError.Unconfirmed && r.Kind is ActionKind.ListCreate or ActionKind.FolderCreate or ActionKind.ListAdd)
            {
                cards.Add(Unconfirmed(r, all, id));
                continue;
            }
            if (r.Kind == ActionKind.ListRename && r.Error == ActionError.Conflict)
            {
                long rid = r.Id;
                string mine = r.Read().Name ?? "";
                cards.Add(new SyncCard("sync:fail:" + id, Strings.Sync.RenamedElsewhere(NameOf(r.Target, all), mine), "",
                    new SyncVerb(Loc.Get(Strings.Sync.UseMine), () => _ = Outbox.Retry(rid)),
                    new SyncVerb(Loc.Get(Strings.Sync.Dismiss), () => _ = Outbox.Discard(rid))));
                continue;
            }
            string key = r.Error is ActionError.Forbidden or ActionError.Gone && IsListKind(r.Kind)
                ? "lost|" + r.Target
                : "what|" + r.Target + "|" + (int)Family(r.Kind) + "|" + (int)r.Error;
            if (!groups.TryGetValue(key, out List<PendingAction>? list))
            {
                groups[key] = list = [];
                order.Add(key);
            }
            list.Add(r);
        }

        foreach (string key in order)
        {
            List<PendingAction> list = groups[key];
            PendingAction first = list[0];
            string cardKey = "sync:fail:" + first.Id.ToString(CultureInfo.InvariantCulture);
            long[] ids = new long[list.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = list[i].Id;
            string name = NameOf(first.Target, all);
            if (key.StartsWith("lost|", StringComparison.Ordinal))
            {
                string text = first.Error == ActionError.Gone ? Loc.Format(Strings.Sync.GoneKey, ("name", (object)name), ("count", (object)list.Count))
                    : Loc.Format(Strings.Sync.ForbiddenKey, ("name", (object)name), ("count", (object)list.Count));
                var discard = new SyncVerb(Loc.Get(Strings.Sync.Discard), () => DiscardEach(ids));
                bool adds = list.Exists(static r => r.Kind == ActionKind.ListAdd);
                PendingAction[] copy = [.. list];
                cards.Add(adds
                    ? new SyncCard(cardKey, text, "", new SyncVerb(Loc.Get(Strings.Sync.SaveToNew), () => _ = SaveToNewAsync(name, copy)), discard)
                    : new SyncCard(cardKey, text, "", discard, null));
                continue;
            }
            string sentence = What(first.Kind, list, name) + Detail.StatusJoin + Why(first);
            cards.Add(new SyncCard(cardKey, sentence, "",
                new SyncVerb(Loc.Get(Strings.Sync.TryAgain), () => RetryEach(ids)),
                new SyncVerb(Loc.Get(Strings.Sync.Discard), () => DiscardEach(ids))));
        }

        cards.Sort(static (a, b) => IdOf(a.Key).CompareTo(IdOf(b.Key)));
        return cards;
    }

    static long IdOf(string cardKey)
    {
        int at = cardKey.LastIndexOf(':');
        return at >= 0 && long.TryParse(cardKey.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? id : 0;
    }

    static SyncCard Unconfirmed(PendingAction r, PendingAction[] all, string id)
    {
        long rid = r.Id;
        var discard = new SyncVerb(Loc.Get(r.Kind == ActionKind.ListAdd ? Strings.Sync.Dismiss : Strings.Sync.Discard), () => _ = Outbox.Discard(rid));
        if (r.Kind == ActionKind.ListAdd)
        {
            int count = r.Read().CountOrOne;
            return new SyncCard("sync:fail:" + id, Loc.Format(Strings.Sync.AddUnconfirmedKey, ("count", (object)count), ("name", (object)NameOf(r.Target, all))), "",
                new SyncVerb(Loc.Get(Strings.Sync.AddAgain), () => _ = Outbox.Retry(rid)), discard);
        }
        string name = r.Read().Name is { Length: > 0 } n ? n : NameOf(r.Target, all);
        return new SyncCard("sync:fail:" + id, Strings.Sync.CreateUnconfirmed(name), "",
            new SyncVerb(Loc.Get(Strings.Sync.CreateIt), () => _ = Outbox.Retry(rid)), discard);
    }

    /// <summary>"Save to a new playlist" (7.7): a new playlist on this PC with the name of the lost one, the failed adds put in it, then the
    /// failed rows go. The outbox sends the create and the adds as any other offline create.</summary>
    static async Task SaveToNewAsync(string name, PendingAction[] rows)
    {
        string local = OutboxRules.NewLocalUri(ActionKind.ListCreate);
        EnqueueResult created = await Outbox.EnqueueAsync(new ActionDraft(ActionKind.ListCreate, local, null, new ActionPayload { Name = name }));
        if (!created.Recorded) return;
        foreach (PendingAction r in rows)
        {
            if (r.Kind != ActionKind.ListAdd || r.Subject is null) continue;
            ActionPayload p = r.Read() with { Anchor = null, Position = null, Occurrences = null };
            await Outbox.EnqueueAsync(new ActionDraft(ActionKind.ListAdd, local, r.Subject, p));
        }
        foreach (PendingAction r in rows) await Outbox.Discard(r.Id);
    }

    static void RetryEach(long[] ids)
    {
        foreach (long id in ids) _ = Outbox.Retry(id);
    }

    static void DiscardEach(long[] ids)
    {
        foreach (long id in ids) _ = Outbox.Discard(id);
    }

    // ══ 7. THE WORDS ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What a failed action did, by family.</summary>
    enum WhatFamily : byte { Add, Remove, Reorder, Rename, Create, Library }

    static WhatFamily Family(ActionKind kind) => kind switch
    {
        ActionKind.ListAdd => WhatFamily.Add,
        ActionKind.ListRemove => WhatFamily.Remove,
        ActionKind.ListMove or ActionKind.RootMove => WhatFamily.Reorder,
        ActionKind.ListRename or ActionKind.ListDescribe or ActionKind.FolderRename => WhatFamily.Rename,
        ActionKind.ListCreate or ActionKind.FolderCreate => WhatFamily.Create,
        _ => WhatFamily.Library,
    };

    static bool IsListKind(ActionKind kind) => kind is ActionKind.ListAdd or ActionKind.ListRemove or ActionKind.ListMove
        or ActionKind.ListRename or ActionKind.ListDescribe;

    /// <summary>"Couldn't add 3 songs to Road Trip", "Couldn't reorder Road Trip", "Couldn't save 2 changes to your library".</summary>
    static string What(ActionKind kind, List<PendingAction> rows, string name)
    {
        int songs = 0;
        foreach (PendingAction r in rows) songs += r.Read().CountOrOne;
        return Family(kind) switch
        {
            WhatFamily.Add => Loc.Format(Strings.Sync.What.AddKey, ("count", (object)songs), ("name", (object)name)),
            WhatFamily.Remove => Loc.Format(Strings.Sync.What.RemoveKey, ("count", (object)songs), ("name", (object)name)),
            WhatFamily.Reorder => Strings.Sync.What.Reorder(name),
            WhatFamily.Rename => Strings.Sync.What.Rename(name),
            WhatFamily.Create => Strings.Sync.What.Create(name),
            _ => Strings.Sync.What.Library(rows.Count),
        };
    }

    /// <summary>Why it failed: the provider's reason where it gave one for a refusal (a full playlist), else the reason's own words.</summary>
    static string Why(PendingAction r) => r.Error switch
    {
        ActionError.Forbidden => Loc.Get(Strings.Sync.Why.Forbidden),
        ActionError.Gone => Loc.Get(Strings.Sync.Why.Gone),
        ActionError.KeptRefusing => Loc.Get(Strings.Sync.Why.Kept),
        ActionError.Conflict => Loc.Get(Strings.Sync.Why.Conflict),
        ActionError.DependencyFailed => Loc.Get(Strings.Sync.Why.Dependency),
        ActionError.Unconfirmed => Loc.Get(Strings.Sync.Why.Unconfirmed),
        _ => r.ErrorDetail is { Length: > 0 } detail && r.Error == ActionError.Invalid && !detail.Equals("unconfirmed", StringComparison.Ordinal)
            ? detail : Loc.Get(Strings.Sync.Why.Invalid),
    };

    /// <summary>An action waiting longer than 30 days, named: "A change to Road Trip", "A change to your library".</summary>
    static string OldWhat(PendingAction r, PendingAction[] all) => IsListKind(r.Kind) || OutboxRules.IsCreate(r.Kind)
        ? Strings.Sync.Old(NameOf(r.Target, all))
        : Strings.Sync.Old(Loc.Get(Strings.Sync.YourLibrary));

    /// <summary>A list's name: a playlist made on this PC by its create's name; a known entity by its title; else "this playlist".</summary>
    static string NameOf(string target, PendingAction[] all)
    {
        if (OutboxRules.IsLocal(target))
        {
            foreach (PendingAction r in all)
                if (OutboxRules.IsCreate(r.Kind) && r.Target == target && r.Read().Name is { Length: > 0 } made) return made;
            return Loc.Get(Strings.Sync.ThisPlaylist);
        }
        // The list's own name from the entity store (the store's change signal is read, so a name that lands later re-words the card).
        if (EntityId.TryParse(target, out EntityId id) && id.Kind == EntityKind.Playlist && Entities.Current is { } scope)
        {
            _ = scope.Playlists.Changed.Value;
            if (scope.Playlists.TryGetSlot(id, out int slot) && new Playlist(slot).Knows(PlaylistFields.Identity)
                && Entities.Strings.Resolve(new Playlist(slot).TitleId) is { Length: > 0 } title)
                return title;
        }
        return Loc.Get(Strings.Sync.ThisPlaylist);
    }

    static string ShortDate(long utcMs)
    {
        DateTime then = DateTimeOffset.FromUnixTimeMilliseconds(utcMs).ToLocalTime().DateTime;
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo(Loc.CurrentCulture); }
        catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
        return then.ToString(then.Year == DateTime.Now.Year ? "MMM d" : "MMM d, yyyy", culture);
    }

    /// <summary>A refused action's sentence (7.3), for the tooltip on a disabled control or a toast: "Sign in to do this.", "Too many changes
    /// are waiting to sync. Connect to continue.", … "" for none.</summary>
    public static string RefusalText(OutboxRefusal refusal) => refusal switch
    {
        OutboxRefusal.SignIn => Loc.Get(Strings.Sync.Refused.SignedOut),
        OutboxRefusal.NotSupported => Loc.Get(Strings.Sync.Refused.NotSupported),
        OutboxRefusal.NeedsConnection => Loc.Get(Strings.Sync.Refused.NeedsConnection),
        OutboxRefusal.TooMany => Loc.Get(Strings.Sync.TooMany),
        OutboxRefusal.Storage => Loc.Get(Strings.Sync.Refused.DiskFull),
        _ => "",
    };

    static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
