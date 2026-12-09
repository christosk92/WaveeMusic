// ── Screens/Diagnostics.Inspect.Offline.cs ───────────────────────────────────────────────────────────────────────────
// The `offline` inspector verb: the offline manager (Offline/Offline.Host.cs) on the fixture offline provider
// (offline-app-behaviour-implementation.md section 14, M4)
//
//   offline do=snapshot                                   the manager's JSON: schema, binding, collections, entries, verdicts
//   offline do=bind provider=fixture [account=]           register the fixture provider and bind it
//   offline do=unbind                                     sign-out: close the binding (nothing is deleted)
//   offline do=mark uri=fixture:playlist:12 [on=false]    save (or remove) a collection; waits for its membership
//   offline do=verdict item=5 value=renew                 the fixture's local verdict for an item (clear: none)
//   offline do=drop item=5 what=transfer|commit [n=]      the fixture drops the item's next transfers or commit answers
//   offline do=clock by=+24h | by=reset                   move the manager's clock
//   offline do=wait [uri=] [on=false] [wait=]             poll the inventory until the collection (every one, without uri=) is
//                                                        Downloaded or Partial and no asset is Queued or Acquiring; on=false:
//                                                        until no asset is Retiring (the unmark's files are gone)
//   offline do=lease item=5 [on=false]                    hold (or release) a read lease on an item's asset, as playback would
//   offline do=link uri=fixture:playlist:12 to=spotify:playlist:pl6   the collection's entries stand in for a loaded list's rows (M3)
//   offline do=stage uri=fixture:playlist:12 [repair=3]   stand every entry up as Ready without the transfer engine (M3); repair=: that
//                                                        item's asset is then marked Repair, so its row reads "Failed" (Z10)
//   offline do=show [uri=fixture:show:1] [keep=3|on|off] [link=spotify:show:X] [publish=2] [played=<episode> on=false] [check=true]
//                                                         the new-episode policy (M6): set it, publish fixture episodes, run a pass
//
// THE RUN (M2): `downloads do=start`, `offline do=bind provider=fixture`, `downloads do=env free=200g total=500g` (this C:
// is below the free-space floor), `offline do=mark uri=fixture:playlist:12`, `offline do=wait uri=fixture:playlist:12
// wait=120000`, `offline do=snapshot`; then `offline do=mark uri=fixture:playlist:12 on=false`, `offline do=wait on=false`. `bind` hands
// the fixture's transfer adapter and root to the engine (again after any `downloads do=start`), and restarts an engine that
// runs without the guarded completion (TransferOptions.OnCompleting) with it, as App.cs composes it: stage the environment
// after the bind. An engine left without the hook completes its rows only; the manager's reconcile settles the assets.
//
// Role: SHELL (the inspector's thread; the manager's commands run on offline.db's thread and the pool, and the verb waits
// for them with a deadline). The inspector boots on a scratch profile, so offline.db lives in that profile's Offline
// folder; the host opens it itself when the transfer engine has not.

using System.Globalization;
using System.Text.Json;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>The `offline do=` verbs, in the order `help` lists them.</summary>
        internal static readonly string[] OfflineVerbs = ["snapshot", "bind", "unbind", "mark", "verdict", "drop", "clock", "wait", "lease", "link", "stage", "show"];

        /// <summary>The `offline do=verdict value=` words.</summary>
        internal static readonly string[] OfflineVerdicts = ["ready", "renew", "revoked", "missing", "corrupt", "unsupported", "clear"];

        /// <summary>`offline do=&lt;verb&gt; ...`.</summary>
        string OfflineVerb(int id, string name, Inspect.Args a)
        {
            string verb = a.Has("do") ? a.Str("do").ToLowerInvariant() : "snapshot";
            int wait = a.Int("wait", 10_000);
            try
            {
                switch (verb)
                {
                    case "snapshot":
                        OfflineDoors.EnsureHost(wait);
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            w.WriteString("do", verb);
                            OfflineDoors.Write(w);
                        });

                    case "bind":
                    {
                        string provider = a.Str("provider", Offline.Fixture.ProviderId);
                        string account = a.Str("account", "fixture-user");
                        OfflineDoors.EnsureHost(wait);
                        if (Offline.ProviderOf(provider) is null)
                        {
                            if (provider != Offline.Fixture.ProviderId)
                                return Inspect.Reply.Fail(id, name, "offline do=bind knows provider=fixture only, not '" + provider + "'");
                            Offline.Register(Offline.Fixture.Create(OfflineDoors.FixtureRoot));
                        }
                        bool restarted = OfflineDoors.EnsureGuardedEngine();               // before the bind: the restart reopens offline.db
                        OfflineBindResult bound = OfflineDoors.Await(Offline.BindAsync(provider, account, CancellationToken.None), wait, "bind");
                        Offline.AttachTransfers(Offline.ProviderOf(provider));   // an engine (re)started since the register knows the adapter too
                        Offline.FlushPublish(wait);
                        if (!bound.Ok) return Inspect.Reply.Fail(id, name, "offline do=bind: " + bound.Detail, w => OfflineDoors.WriteHead(w, verb));
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("state", bound.State.ToString());
                            w.WriteString("detail", bound.Detail);
                            OfflineDoors.WriteEngine(w);
                            if (restarted) w.WriteString("note", "the engine restarted with the guarded completion: stage its environment again (downloads do=env free=200g total=500g)");
                        });
                    }

                    case "unbind":
                        OfflineDoors.Await(Offline.UnbindAsync(CancellationToken.None), wait, "unbind");
                        Offline.FlushPublish(wait);
                        return Inspect.Reply.Ok(id, name, w => OfflineDoors.WriteHead(w, verb));

                    case "mark":
                    {
                        if (!a.Has("uri")) return Inspect.Reply.Fail(id, name, "offline do=mark wants uri=<collection> (fixture:playlist:12)");
                        var key = new CollectionKey(a.Str("uri"));
                        bool on = a.Bool("on", true);
                        if (on)
                        {
                            OfflineQuality quality = Enum.Parse<OfflineQuality>(a.Str("quality", "normal"), ignoreCase: true);
                            OfflineDoors.Await(Offline.Downloads.SaveAsync(key, quality, CancellationToken.None).AsTask(), wait, "mark");
                            bool refreshed = OfflineDoors.Await(Offline.WhenRefreshed(key), wait, "the membership read");
                            Offline.FlushPublish(wait);
                            OfflineCollection? c = Offline.Current.Find(key);
                            if (!refreshed || c is null)
                                return Inspect.Reply.Fail(id, name, "offline do=mark: saved, but its membership was not read (see the log: offline)", w =>
                                {
                                    OfflineDoors.WriteHead(w, verb);
                                    w.WriteString("uri", key.Value);
                                });
                            return Inspect.Reply.Ok(id, name, w =>
                            {
                                OfflineDoors.WriteHead(w, verb);
                                w.WriteString("uri", key.Value);
                                w.WriteBoolean("on", true);
                                OfflineDoors.WriteCollection(w, c);
                                OfflineDoors.WriteEngine(w);
                            });
                        }
                        OfflineDoors.Await(Offline.Downloads.RemoveAsync(key, CancellationToken.None).AsTask(), wait, "unmark");
                        Offline.FlushPublish(wait);
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("uri", key.Value);
                            w.WriteBoolean("on", false);
                            w.WriteNumber("retiring", Offline.Current.Counts.Retiring);
                            w.WriteNumber("files", Offline.Fixture.Current?.FilesOnDisk ?? 0);
                        });
                    }

                    case "verdict":
                    {
                        if (Offline.Fixture.Current is not { } fixture) return Inspect.Reply.Fail(id, name, "offline do=verdict needs the fixture (offline do=bind provider=fixture first)");
                        if (!a.Has("item") || !a.Has("value")) return Inspect.Reply.Fail(id, name, "offline do=verdict wants item=<n | fixture:track:n> value=" + string.Join("|", OfflineVerdicts));
                        ItemKey item = Offline.Fixture.ResolveItem(a.Str("item"));
                        if (!Offline.Fixture.IsItem(item)) return Inspect.Reply.Fail(id, name, "offline do=verdict: '" + item + "' is not a fixture item");
                        LocalVerdict? verdict = OfflineDoors.VerdictOf(a.Str("value").ToLowerInvariant());
                        fixture.SetVerdict(item, verdict);
                        Offline.PublishSoon();
                        Offline.FlushPublish(wait);
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("item", item.Value);
                            w.WriteString("value", verdict?.ToString() ?? "clear");
                            w.WriteString("inspect", OfflineDoors.LocalAnswer(item));
                        });
                    }

                    case "drop":
                    {
                        if (Offline.Fixture.Current is null) return Inspect.Reply.Fail(id, name, "offline do=drop needs the fixture (offline do=bind provider=fixture first)");
                        if (!a.Has("item")) return Inspect.Reply.Fail(id, name, "offline do=drop wants item=<n | fixture:track:n> what=transfer|commit");
                        ItemKey item = Offline.Fixture.ResolveItem(a.Str("item"));
                        if (!Offline.Fixture.IsItem(item)) return Inspect.Reply.Fail(id, name, "offline do=drop: '" + item + "' is not a fixture item");
                        bool commit = a.Str("what", "transfer").Equals("commit", StringComparison.OrdinalIgnoreCase);
                        int n = a.Int("n", 1);
                        Offline.Fixture.Drop(item, commit, n);
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("item", item.Value);
                            w.WriteString("what", commit ? "commit" : "transfer");
                            w.WriteNumber("n", n);
                        });
                    }

                    case "clock":
                    {
                        string by = a.Str("by", "");
                        if (by.Equals("reset", StringComparison.OrdinalIgnoreCase)) Offline.AdvanceClock(0, reset: true);
                        else if (OfflineDoors.TryParseSpan(by, out long ms)) Offline.AdvanceClock(ms);
                        else return Inspect.Reply.Fail(id, name, "offline do=clock wants by=+24h | -90m | 30s | 2d | reset, not '" + by + "'");
                        Offline.FlushPublish(wait);
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteNumber("offsetMs", Offline.ClockOffsetMs);
                            w.WriteString("now", DateTimeOffset.FromUnixTimeMilliseconds(Offline.NowUtcMs).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                        });
                    }

                    case "wait":
                    {
                        string until = a.Bool("on", true) ? "downloaded" : "clean";
                        CollectionKey? key = a.Has("uri") ? new CollectionKey(a.Str("uri")) : null;
                        int limit = a.Int("wait", 120_000);
                        long t0 = Environment.TickCount64;
                        bool met = false;
                        while (true)
                        {
                            Offline.FlushPublish(2_000);
                            if (OfflineDoors.Met(until, key)) { met = true; break; }
                            if (Environment.TickCount64 - t0 >= limit) break;
                            Thread.Sleep(100);
                            Offline.PublishSoon();
                        }
                        long ms = Environment.TickCount64 - t0;
                        void Body(System.Text.Json.Utf8JsonWriter w)
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("for", until);
                            w.WriteBoolean("met", met);
                            w.WriteNumber("ms", ms);
                            OfflineDoors.WriteCounts(w);
                            if (key is { } k && Offline.Current.Find(k) is { } c)
                            {
                                w.WriteStartObject("collection");
                                OfflineDoors.WriteCollection(w, c);
                                w.WriteEndObject();
                            }
                            w.WriteNumber("files", Offline.Fixture.Current?.FilesOnDisk ?? 0);
                            w.WriteNumber("cleanupWaiting", Offline.CleanupWaiting);
                        }
                        return met ? Inspect.Reply.Ok(id, name, Body)
                            : Inspect.Reply.Fail(id, name, "offline do=wait (" + until + "): not met within " + limit.ToString(CultureInfo.InvariantCulture) + " ms", Body);
                    }

                    case "lease":
                    {
                        if (!a.Has("item")) return Inspect.Reply.Fail(id, name, "offline do=lease wants item=<n | fixture:track:n> [on=false]");
                        ItemKey item = Offline.Fixture.ResolveItem(a.Str("item"));
                        bool on = a.Bool("on", true);
                        int held = OfflineDoors.Await(OfflineDoors.LeaseAsync(item, on), wait, "the lease");
                        Offline.FlushPublish(wait);
                        if (!on) Offline.CleanupSoon();
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("item", item.Value);
                            w.WriteBoolean("on", on);
                            w.WriteNumber("changed", held);
                            w.WriteNumber("leases", Offline.Current.Counts.Leases);
                        });
                    }

                    case "link":
                    {
                        // offline do=link uri=fixture:playlist:12 to=spotify:playlist:pl6: the collection's entries stand in, by
                        // ordinal, for the list's rows (they dim and play as downloads). UI thread; the list must be loaded (goto it first).
                        if (!a.Has("uri") || !a.Has("to")) return Inspect.Reply.Fail(id, name, "offline do=link wants uri=<collection> to=<playlist or album uri>");
                        var key = new CollectionKey(a.Str("uri"));
                        int linked = Offline.LinkCollection(key, EntityId.Parse(a.Str("to").AsSpan()));
                        Offline.FlushPublish(wait);
                        RunFramesIfMounted(30);
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("uri", key.Value);
                            w.WriteString("to", a.Str("to"));
                            w.WriteNumber("linked", linked);
                        });
                    }

                    case "stage":
                    {
                        // offline do=stage uri=fixture:playlist:12: stand every entry up as Ready without the transfer engine (the fixture
                        // writes its tone, commits it, and the asset row is completed as the guarded completion would).
                        if (!a.Has("uri")) return Inspect.Reply.Fail(id, name, "offline do=stage wants uri=<collection> (offline do=mark it first)");
                        var key = new CollectionKey(a.Str("uri"));
                        ItemKey? repair = a.Has("repair") ? Offline.Fixture.ResolveItem(a.Str("repair")) : null;
                        int staged = OfflineDoors.Await(Offline.StageReadyAsync(key, CancellationToken.None, repair), Math.Max(wait, 60_000), "stage");
                        Offline.FlushPublish(wait);
                        RunFramesIfMounted(30);
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            OfflineDoors.WriteHead(w, verb);
                            w.WriteString("uri", key.Value);
                            w.WriteNumber("staged", staged);
                            w.WriteNumber("ready", Offline.Current.Counts.Ready);
                        });
                    }

                    case "show":
                        return OfflineShowVerb(id, name, a, wait);   // the new-episode policy (M6, Diagnostics.Inspect.Episodes.cs)

                    default:
                        return Inspect.Reply.Fail(id, name, "offline wants do=" + string.Join("|", OfflineVerbs) + ", not '" + verb + "'");
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or TimeoutException or IOException or UnauthorizedAccessException)
            {
                return Inspect.Reply.Fail(id, name, "offline do=" + verb + ": " + ex.Message);
            }
        }
    }

    /// <summary>The `offline` verb's helpers and its snapshot. The inspector's thread.</summary>
    internal static class OfflineDoors
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const int SnapshotEntries = 200;

        /// <summary>offline.db's folder in the inspector's scratch profile.</summary>
        static string Folder => Path.Combine(Platform.LocalFolder, "Offline");

        /// <summary>The fixture offline provider's root.</summary>
        public static string FixtureRoot => Path.Combine(Folder, Offline.Fixture.RootId);

        /// <summary>Start the manager when nothing has (it opens offline.db itself when the engine has not) and wait for the
        /// file to open.</summary>
        public static void EnsureHost(int waitMs)
        {
            if (!Offline.Running) Offline.Use(new OfflineOptions { DbFolder = Folder, OpenDb = true });
            if (Offline.Db is { } db && !db.Opened.Wait(waitMs)) throw new TimeoutException("offline.db did not open within " + waitMs.ToString(Inv) + " ms");
            Offline.FlushPublish(waitMs);
        }

        public static void Await(Task task, int waitMs, string what)
        {
            if (!task.Wait(waitMs)) throw new TimeoutException(what + " did not finish within " + waitMs.ToString(Inv) + " ms");
        }

        public static T Await<T>(Task<T> task, int waitMs, string what)
        {
            if (!task.Wait(waitMs)) throw new TimeoutException(what + " did not finish within " + waitMs.ToString(Inv) + " ms");
            return task.Result;
        }

        /// <summary>`do=wait`'s condition on the last published inventory.</summary>
        public static bool Met(string until, CollectionKey? key)
        {
            OfflineInventory inv = Offline.Current;
            if (until == "clean") return inv.Counts.Retiring == 0;
            if (inv.Counts.Queued + inv.Counts.Acquiring > 0) return false;   // something still moves (a quality change's new rendition too)
            if (key is { } k)
                return inv.Find(k) is { } c && c.State is OfflineCollectionState.Downloaded or OfflineCollectionState.Partial;
            if (inv.Collections.Count == 0) return false;
            foreach (OfflineCollection c in inv.Collections)
                if (c.State is not (OfflineCollectionState.Downloaded or OfflineCollectionState.Partial or OfflineCollectionState.Paused)) return false;
            return true;
        }

        /// <summary>`do=lease`: a read lease row on the item's effective asset (as a reader would hold it, holder "inspector"), or
        /// release the inspector's leases on it. Returns the rows changed.</summary>
        public static async Task<int> LeaseAsync(ItemKey item, bool on)
        {
            if (Offline.Binding is not { } binding || Offline.Db is not { } db) throw new InvalidOperationException("no offline binding (offline do=bind first)");
            long now = Offline.NowUtcMs;
            int changed = 0;
            if (on)
            {
                if (Offline.Current.Item(item) is not { } held || !held.Acquisition.IsValid) throw new InvalidOperationException("'" + item + "' has no asset");
                await db.WriteAsync((db, tx) =>
                {
                    OfflineStore.InsertLease(db, tx, binding, held.AssetId, held.Acquisition, "inspector", now);
                    changed = 1;
                    return true;
                }).ConfigureAwait(false);
            }
            else
            {
                // Every inspector lease on any asset of the item (the one it held may since have been replaced, and retired).
                await db.WriteAsync((db, tx) =>
                {
                    changed = db.Bind("DELETE FROM leases WHERE holder='inspector' AND binding_id=$binding AND asset_id IN " +
                                      "(SELECT asset_id FROM assets WHERE binding_id=$binding AND item_id=$item);", tx)
                        .WithValue("$binding", binding.Id).WithValue("$item", item.Value).ExecuteNonQuery();
                    return true;
                }).ConfigureAwait(false);
            }
            Offline.PublishSoon();
            return changed;
        }

        /// <summary>`do=bind` on an engine that runs without the guarded completion (`downloads do=start` composes none): restart
        /// it with the same options plus <see cref="Offline.OnCompleting"/>, the way App.cs composes it, and hand it the
        /// transfer fixture again. Its staged environment goes with the old engine. True when it restarted.</summary>
        public static bool EnsureGuardedEngine()
        {
            if (!Transfers.Running || Transfers.Options is not { } options || options.OnCompleting is not null) return false;
            Transfers.Use(options with { OnCompleting = Offline.OnCompleting });
            if (Transfers.Fixture.Current is { } bytes) Transfers.Register(bytes);
            return true;
        }

        /// <summary>The engine as the manager sees it: running, and whether its completion is the guarded one.</summary>
        public static void WriteEngine(Utf8JsonWriter w)
        {
            w.WriteStartObject("engine");
            w.WriteBoolean("running", Transfers.Running);
            w.WriteBoolean("guardedCompletion", Transfers.Options?.OnCompleting is not null);
            w.WriteEndObject();
        }

        public static void WriteCounts(Utf8JsonWriter w)
        {
            OfflineCounts n = Offline.Current.Counts;
            w.WriteStartObject("counts");
            w.WriteNumber("collections", n.Collections);
            w.WriteNumber("entries", n.Entries);
            w.WriteNumber("queued", n.Queued);
            w.WriteNumber("acquiring", n.Acquiring);
            w.WriteNumber("ready", n.Ready);
            w.WriteNumber("unavailable", n.Unavailable);
            w.WriteNumber("retiring", n.Retiring);
            w.WriteNumber("repair", n.Repair);
            w.WriteNumber("storedBytes", n.StoredBytes);
            w.WriteNumber("plannedBytes", n.PlannedBytes);
            w.WriteNumber("leases", n.Leases);
            w.WriteEndObject();
        }

        public static LocalVerdict? VerdictOf(string word) => word switch
        {
            "ready" => LocalVerdict.Ready,
            "renew" => LocalVerdict.NeedsRenewal,
            "revoked" => LocalVerdict.Revoked,
            "missing" => LocalVerdict.Missing,
            "corrupt" => LocalVerdict.Corrupt,
            "unsupported" => LocalVerdict.Unsupported,
            "clear" => null,
            _ => throw new ArgumentException("value= wants " + string.Join("|", InspectSession.OfflineVerdicts) + ", not '" + word + "'"),
        };

        /// <summary>A signed span: +24h, -90m, 30s, 2d, 1500ms (no sign: forward).</summary>
        public static bool TryParseSpan(string text, out long ms)
        {
            ms = 0;
            string t = text.Trim().ToLowerInvariant();
            if (t.Length == 0) return false;
            int sign = 1;
            if (t[0] is '+' or '-') { sign = t[0] == '-' ? -1 : 1; t = t[1..]; }
            (string unit, long scale) = t.EndsWith("ms", StringComparison.Ordinal) ? ("ms", 1L)
                : t.EndsWith('s') ? ("s", 1_000L) : t.EndsWith('m') ? ("m", 60_000L) : t.EndsWith('h') ? ("h", 3_600_000L)
                : t.EndsWith('d') ? ("d", 86_400_000L) : ("", 0L);
            if (scale == 0 || !double.TryParse(t[..^unit.Length], NumberStyles.Float, Inv, out double v) || !double.IsFinite(v) || v < 0) return false;
            ms = sign * (long)Math.Round(v * scale);
            return true;
        }

        /// <summary>The fixture's local answer for an item's committed acquisition: "none" when it has none.</summary>
        public static string LocalAnswer(ItemKey item)
        {
            if (Offline.Current.Item(item) is not { } held || !held.Acquisition.IsValid) return "none";
            if (Offline.Binding is not { } binding || Offline.Provider is not { } provider) return "unbound";
            return provider.InspectLocal(binding, held.Acquisition).Verdict.ToString();
        }

        // ── the replies ───────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The head every reply carries: the verb, the schema, the binding and the counts.</summary>
        public static void WriteHead(Utf8JsonWriter w, string verb)
        {
            OfflineInventory inv = Offline.Current;
            w.WriteString("do", verb);
            w.WriteNumber("schema", Offline.Db?.Facts.Schema ?? 0);
            w.WriteNumber("epoch", Offline.Epoch);
            WriteBinding(w, inv);
            w.WriteNumber("collections", inv.Counts.Collections);
            w.WriteNumber("entries", inv.Counts.Entries);
        }

        static void WriteBinding(Utf8JsonWriter w, OfflineInventory inv)
        {
            if (inv.Binding is not { } b) { w.WriteNull("binding"); return; }
            w.WriteStartObject("binding");
            w.WriteString("id", b.BindingId.ToString("D", Inv));
            w.WriteString("provider", b.ProviderId);
            w.WriteString("account", b.AccountRef);
            w.WriteNumber("epoch", b.Epoch);
            w.WriteString("state", b.State.ToString());
            if (b.GrantExpiryUtcMs > 0) w.WriteString("grantExpiry", DateTimeOffset.FromUnixTimeMilliseconds(b.GrantExpiryUtcMs).ToString("yyyy-MM-ddTHH:mm:ssZ", Inv));
            w.WriteEndObject();
        }

        public static void WriteCollection(Utf8JsonWriter w, OfflineCollection c)
        {
            w.WriteString("key", c.Key.Value);
            w.WriteString("kind", c.Kind);
            w.WriteString("title", c.Title);
            w.WriteString("quality", c.Quality.ToString());
            w.WriteString("state", c.State.ToString());
            w.WriteBoolean("paused", c.Paused);
            w.WriteString("revision", c.Revision);
            w.WriteNumber("refreshSeq", c.RefreshSeq);
            w.WriteNumber("appliedRefreshSeq", c.AppliedRefreshSeq);
            w.WriteNumber("entryCount", c.Entries.Count);
            w.WriteNumber("ready", c.Ready);
            w.WriteNumber("pending", c.Pending);
            w.WriteNumber("refused", c.Refused);
            w.WriteNumber("storedBytes", c.StoredBytes);
            w.WriteNumber("plannedBytes", c.PlannedBytes);
        }

        /// <summary>The snapshot: the file, the binding, the counts, every collection, the entries (capped at 200, with
        /// `entriesTotal`) and the fixture's verdicts and drops.</summary>
        public static void Write(Utf8JsonWriter w)
        {
            OfflineInventory inv = Offline.Current;
            OfflineDbFacts? facts = Offline.Db?.Facts;
            w.WriteString("at", DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv));
            w.WriteNumber("schema", facts?.Schema ?? 0);
            w.WriteNumber("knownSchema", OfflineDb.KnownSchema);
            w.WriteStartObject("db");
            w.WriteString("status", facts?.Status.ToString() ?? "none");
            w.WriteString("detail", facts?.Detail ?? "");
            w.WriteString("path", facts?.Path ?? "");
            w.WriteEndObject();
            w.WriteBoolean("running", Offline.Running);
            w.WriteNumber("epoch", Offline.Epoch);
            w.WriteNumber("version", inv.Version);
            w.WriteNumber("clockOffsetMs", Offline.ClockOffsetMs);
            WriteBinding(w, inv);

            OfflineCounts n = inv.Counts;
            WriteCounts(w);
            w.WriteNumber("liveLeases", Offline.LiveLeaseCount);
            WriteEngine(w);
            w.WriteNumber("cleanupWaiting", Offline.CleanupWaiting);

            w.WriteStartArray("collections");
            foreach (OfflineCollection c in inv.Collections)
            {
                w.WriteStartObject();
                WriteCollection(w, c);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            ProviderBinding? binding = Offline.Binding;
            IOfflineProvider? provider = Offline.Provider;
            int written = 0;
            w.WriteNumber("entriesTotal", n.Entries);
            w.WriteStartArray("entries");
            foreach (OfflineCollection c in inv.Collections)
            {
                foreach (OfflineEntry e in c.Entries)
                {
                    if (written++ >= SnapshotEntries) break;
                    w.WriteStartObject();
                    w.WriteString("collection", c.Key.Value);
                    w.WriteNumber("ordinal", e.Ordinal);
                    w.WriteString("item", e.Item.Value);
                    w.WriteString("title", e.Title);
                    w.WriteNumber("durationMs", e.DurationMs);
                    w.WriteString("outcome", e.Outcome.ToString());
                    w.WriteString("state", e.State.ToString());
                    w.WriteNumber("lengthHint", e.LengthHint);
                    w.WriteNumber("storedBytes", e.StoredBytes);
                    if (e.Acquisition.IsValid) w.WriteString("acquisition", e.Acquisition.Value);
                    if (e.Failure.Length > 0) w.WriteString("failure", e.Failure);
                    w.WriteString("verdict", e.Acquisition.IsValid && binding is not null && provider is not null
                        ? provider.InspectLocal(binding, e.Acquisition).Verdict.ToString() : "none");
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();

            if (Offline.Fixture.Current is not { } fixture) { w.WriteNull("fixture"); return; }
            w.WriteStartObject("fixture");
            w.WriteString("root", fixture.RootPath);
            w.WriteNumber("files", fixture.FilesOnDisk);
            w.WriteStartArray("verdicts");
            foreach (KeyValuePair<string, LocalVerdict> v in Offline.Fixture.Verdicts)
            {
                w.WriteStartObject();
                w.WriteString("item", v.Key);
                w.WriteString("value", v.Value.ToString());
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("drops");
            foreach (KeyValuePair<string, (int Transfers, int Commits)> d in Offline.Fixture.Drops)
            {
                w.WriteStartObject();
                w.WriteString("item", d.Key);
                w.WriteNumber("transfers", d.Value.Transfers);
                w.WriteNumber("commits", d.Value.Commits);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
    }
}
