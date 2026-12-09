// ── Screens/Diagnostics.Inspect.Episodes.cs ──────────────────────────────────────────────────────────────────────────
// `offline do=show`: the new-episode policy's inspector door (offline-app-behaviour-implementation.md section 14.4, M6, run V20)
//
//   offline do=show [uri=fixture:show:1]                  the show's policy, its episodes and the policy's rows
//                   [link=spotify:show:X]                 a show page's show reads the fixture show's episodes (developer link)
//                   [keep=3 | on | off]                   the policy on (keep=N: the show's own N; on: the setting's N) or off
//                   [played=fixture:episode:1003] [on=false]   mark an episode played (or unplayed) now, on the manager's clock
//                   [publish=2]                           the fixture show publishes new episodes now
//                   [check=true]                          run a pass now (publish= and played= run one too)
//
// Role: SHELL (the inspector's thread; the policy runs on the pool and offline.db's thread, and the verb waits for it with a
// deadline). Registered by `offline`'s switch (Diagnostics.Inspect.Offline.cs, case "show"). Follow a publish with
// `offline do=wait` to see its downloads land.

using System.Text.Json;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>`offline do=show ...`.</summary>
        string OfflineShowVerb(int id, string name, Inspect.Args a, int wait)
        {
            const string verb = "show";
            OfflineDoors.EnsureHost(wait);
            if (Offline.Binding is null) return Inspect.Reply.Fail(id, name, "offline do=show needs a binding (offline do=bind provider=fixture first)");
            Offline.Episodes.RegisterSource(Offline.FixtureShows.Instance);
            string show = a.Str("uri", "fixture:show:1");
            int limit = Math.Max(wait, 60_000);
            EpisodePass? pass = null;
            IReadOnlyList<ItemKey> published = [];

            if (a.Has("link")) Offline.Episodes.LinkShow(a.Str("link"), show);
            string policyShow = a.Has("link") ? a.Str("link") : show;
            if (a.Has("keep"))
            {
                string keep = a.Str("keep").ToLowerInvariant();
                bool on = keep != "off";
                int n = keep is "on" or "off" ? 0 : a.Int("keep", 0);
                if (on && keep != "on" && n is not (1 or 3 or 5 or 10))
                    return Inspect.Reply.Fail(id, name, "offline do=show wants keep=1|3|5|10|on|off, not '" + keep + "'");
                OfflineDoors.Await(Offline.Episodes.SetAsync(policyShow, on, n), limit, "the policy");
            }
            if (a.Has("played"))
            {
                Offline.FixtureShows.Instance.SetPlayed(Offline.Fixture.ResolveItem(a.Str("played")), a.Bool("on", true));
                pass = OfflineDoors.Await(Offline.Episodes.CheckAsync("played", force: true), limit, "the pass");
            }
            if (a.Has("publish"))
            {
                published = Offline.FixtureShows.Instance.Publish(show, Math.Clamp(a.Int("publish", 1), 1, 50));
                pass = OfflineDoors.Await(Offline.Episodes.CheckAsync("publish", force: true), limit, "the pass");
            }
            if (a.Bool("check", false)) pass = OfflineDoors.Await(Offline.Episodes.CheckAsync("check", force: true), limit, "the pass");
            Offline.FlushPublish(wait);
            RunFramesIfMounted(30);

            return Inspect.Reply.Ok(id, name, w =>
            {
                OfflineDoors.WriteHead(w, verb);
                w.WriteString("show", policyShow);
                EpisodesState state = Offline.Episodes.State;
                EpisodePolicy? policy = state.PolicyOf(policyShow);
                w.WriteBoolean("on", policy is not null);
                w.WriteNumber("keep", policy is null ? 0 : Offline.Episodes.KeepOf(policy));
                w.WriteNumber("settingKeep", Offline.Episodes.SettingKeep);
                w.WriteString("caption", policy is null ? "" : Strings.Podcast.Pages.NewEpisodesOn(FluentGpu.Foundation.FormatCache.Int(Offline.Episodes.KeepOf(policy))));
                if (published.Count > 0)
                {
                    w.WriteStartArray("published");
                    foreach (ItemKey k in published) w.WriteStringValue(k.Value);
                    w.WriteEndArray();
                }
                if (pass is not null)
                {
                    w.WriteStartObject("pass");
                    w.WriteString("reason", pass.Reason);
                    w.WriteBoolean("ran", pass.Ran);
                    w.WriteNumber("downloaded", pass.Downloaded);
                    w.WriteNumber("retired", pass.Retired);
                    w.WriteNumber("kept", pass.Kept);
                    w.WriteStartArray("notes");
                    foreach (string note in pass.Notes) w.WriteStringValue(note);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                OfflineInventory inv = Offline.Current;
                w.WriteStartArray("episodes");
                foreach (ShowEpisode e in Offline.FixtureShows.Instance.Episodes(show))
                {
                    w.WriteStartObject();
                    w.WriteString("item", e.Item.Value);
                    w.WriteString("published", DateTimeOffset.FromUnixTimeMilliseconds(e.PublishedUtcMs).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
                    w.WriteBoolean("played", e.Played);
                    AutoEpisode? auto = null;
                    foreach (AutoEpisode x in state.Auto) if (x.Item == e.Item) { auto = x; break; }
                    w.WriteString("policy", auto?.State.ToString() ?? (inv.Find(new CollectionKey(e.Item.Value)) is not null ? "ByHand" : ""));
                    w.WriteString("asset", inv.Item(e.Item) is { } held ? held.State.ToString() : "");
                    w.WriteBoolean("saved", inv.Find(new CollectionKey(e.Item.Value)) is not null);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                OfflineDoors.WriteCounts(w);
            });
        }
    }
}
