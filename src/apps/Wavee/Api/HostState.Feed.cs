using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using FluentGpu.Signals;
using Wavee.Sdk.Host;

namespace Wavee;

internal static partial class HostState
{
    internal const int PageSize = 50;
    internal const int MaxPage = 100;
    const int HistorySize = 2048;
    const int MaxWaiters = 64;
    const int MaxListeners = 32;
    static readonly string s_boot = Guid.NewGuid().ToString("N");

    enum Topic : byte { Playback, Output, Queue, Host, Local, Liked, Folders, Playlist, Rules, Operations }

    static readonly HostResource[] s_resources = Enum.GetValues<Topic>().Select(static topic =>
        HostWire.Resources.Single(resource => resource.Topic == topic.ToString().ToLowerInvariant())).ToArray();
    static readonly string[] s_names = s_resources.Select(static resource => resource.Topic).ToArray();
    static readonly string[] s_uris = s_resources.Select(static resource => resource.Uri).ToArray();

    readonly record struct Change(long Sequence, string Kind, string? Reason, string? Instance, long AtUnixMs);
    sealed class Feed
    {
        public long Head;
        public readonly Change[] Journal = new Change[HistorySize];
        public TaskCompletionSource Advanced = NewWake();

        public void Clear()
        {
            Head = 0;
            Array.Clear(Journal);
            Wake();
        }

        public void Wake()
        {
            var previous = Advanced;
            Advanced = NewWake();
            previous.TrySetResult();
        }

        static TaskCompletionSource NewWake() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    static readonly Feed[] s_feeds = s_names.Select(static _ => new Feed()).ToArray();
    static readonly HashSet<Listener> s_listeners = [];
    readonly record struct Account(uint Scope, bool SignedIn, int User)
    {
        public static Account Current()
        {
            var session = Spotify.Current;
            return new(Entities.ScopeEpoch.Peek(), session.LoggedIn, session.Username.Value);
        }
    }
    static Account s_account;
    static long s_generation;
    static string s_epoch = s_boot + ".0";
    static int s_waiters;
    static ReactiveRuntime? s_runtime;
    static Effect? s_watch;
    static bool s_flushPosted;
    static string Epoch => s_epoch;

    internal static void Start()
    {
        if (s_watch is not null) return;
        AdvanceEpoch();
        s_runtime = new ReactiveRuntime { FrameRequested = ScheduleRefresh };
        s_watch = new Effect(s_runtime, static () =>
        {
            _ = Entities.ScopeEpoch.Value;
            _ = Spotify.Status.Value;
            _ = Spotify.SignIn.State.Value;
            _ = LocalLibrary.Epoch.Value;
            _ = LocalLibrary.Restated.Value;
            _ = SleepTimer.Armed.Value;
            Refresh();
        });
        Refresh();
        HostAutomation.Start();
    }

    static void ScheduleRefresh()
    {
        if (s_flushPosted) return;
        s_flushPosted = true;
        Playback.ToUi(static () =>
        {
            s_flushPosted = false;
            s_runtime?.Flush();
        });
    }

    internal static void Stop()
    {
        HostAutomation.Stop();
        s_watch?.Dispose();
        s_watch = null;
        s_runtime = null;
        foreach (Listener listener in s_listeners.ToArray()) listener.Dispose();
        foreach (Feed feed in s_feeds) feed.Clear();
        ClearProjections();
    }

    internal static void Refresh()
    {
        if (s_watch is null) return;
        if (s_account != Account.Current()) Playback.FlushForHostRead();
        Playback.State state = Playback.Snap();
        Commit(in state);
    }

    internal static void PlaybackPublished(in Playback.State state)
    {
        if (s_watch is not null) Commit(in state);
    }

    static void Commit(in Playback.State state)
    {
        Account account = Account.Current();
        if (s_account != account)
        {
            s_account = account;
            AdvanceEpoch();
            foreach (Listener listener in s_listeners.ToArray()) listener.Dispose();
            foreach (Feed feed in s_feeds) feed.Clear();
            ClearProjections();
        }
        CommitProjections(in state);
    }

    static void AdvanceEpoch() => s_epoch = s_boot + "." + (++s_generation).ToString(CultureInfo.InvariantCulture);

    static void CommitChange(Topic topic, string kind, string? reason = null, string? instance = null)
    {
        Feed feed = s_feeds[(int)topic];
        long sequence = ++feed.Head;
        feed.Journal[(int)(sequence % HistorySize)] = new(sequence, kind, reason, instance,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        feed.Wake();
        foreach (Listener listener in s_listeners)
            listener.Mark((int)topic);
    }

    /// <summary>Commit a sanitized automation/library invalidation on the host writer.</summary>
    internal static void AutomationChanged(string topic, string kind = "updated")
    {
        if (s_watch is null) return;
        int index = Array.IndexOf(s_names, topic);
        if (index < (int)Topic.Liked) return;
        Refresh();
        CommitChange((Topic)index, kind);
    }

    internal static async ValueTask<JsonObject> RunAsync(string method, JsonObject args, bool display, CancellationToken ct,
        HostAutomationActor? actor = null)
    {
        Refresh();
        if (method == "state.read")
        {
            string? uri = HostWire.String(args, "uri");
            var resource = HostWire.Resource(uri);
            int index = resource is null ? -1 : Array.IndexOf(s_names, resource.Topic);
            if (uri is not null && index >= (int)Topic.Liked)
                return ReadAutomation(uri, (Topic)index, actor ?? HostAutomationActor.Desktop);
            return Read(args, display);
        }
        if (method != "state.changes") return HostApiError.Create("METHOD_NOT_FOUND", "Unknown state operation.");

        int topicIndex = Array.IndexOf(s_names, Arg<string>(args, "topic"));
        if (topicIndex < 0) return HostApiError.Create("INVALID_ARGUMENTS", "Choose a supported state topic.");
        Topic topic = (Topic)topicIndex;
        string after = Arg<string>(args, "after") ?? "";
        string? through = Arg<string>(args, "through");
        int limit = Arg(args, "limit", PageSize);
        int waitMs = Arg(args, "waitMs", 0);
        if (limit is < 1 or > MaxPage || waitMs is < 0 or > 50_000)
            return HostApiError.Create("INVALID_ARGUMENTS", "limit or waitMs is outside its allowed range.");

        var page = ChangePage(topic, after, through, limit, out bool mayWait);
        if (!mayWait || waitMs == 0) return page;
        if (Volatile.Read(ref s_waiters) >= MaxWaiters) return HostApiError.Create("LIMIT_EXCEEDED", "Too many active change requests.");
        Task wake = s_feeds[topicIndex].Advanced.Task;
        Interlocked.Increment(ref s_waiters);
        try
        {
            try { await wake.WaitAsync(TimeSpan.FromMilliseconds(waitMs), ct).ConfigureAwait(false); }
            catch (TimeoutException) { }
            return await HostRuntime.OnWriterAsync(() =>
            {
                Refresh();
                return ChangePage(topic, after, through, limit, out _);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref s_waiters);
        }
    }

    static JsonObject ReadAutomation(string uri, Topic topic, HostAutomationActor actor)
    {
        var value = HostAutomation.Read(uri, actor);
        if (HostWire.String(value, "code") is not null)
        {
            // Dynamic-resource topics still have an aggregate cursor for CLI feeds.
            if (topic is not (Topic.Playlist or Topic.Operations) || uri != s_uris[(int)topic])
                return value;
            value = new JsonObject { ["topic"] = s_names[(int)topic] };
        }

        string cursor = Cursor(topic, s_feeds[(int)topic].Head);
        string revision = HostWire.String(value, "revision") ?? cursor;
        string freshness = HostWire.String(value, "freshness") ?? "committed";
        JsonNode? data = value["data"]?.DeepClone() ?? value;
        return new JsonObject
        {
            ["uri"] = uri, ["viewVersion"] = 1, ["epoch"] = Epoch, ["revision"] = revision,
            ["cursor"] = cursor, ["freshness"] = freshness, ["data"] = data,
        };
    }

    static JsonObject ChangePage(Topic topic, string after, string? through, int limit, out bool mayWait)
    {
        Feed feed = s_feeds[(int)topic];
        mayWait = false;
        if (!TryCursor(after, topic, out long first) || first < Math.Max(0, feed.Head - HistorySize) || first > feed.Head)
            return Reset(topic);
        long last = feed.Head;
        if (through is not null && (!TryCursor(through, topic, out last) || last < first || last > feed.Head))
            return Reset(topic);

        var changes = new JsonArray();
        long returned = Math.Min(last, first + limit);
        for (long sequence = first + 1; sequence <= returned; sequence++)
        {
            Change record = feed.Journal[(int)(sequence % HistorySize)];
            changes.Add((JsonNode)new JsonObject
            {
                ["cursor"] = Cursor(topic, record.Sequence), ["kind"] = record.Kind, ["reason"] = record.Reason,
                ["playbackInstance"] = record.Instance, ["committedAtUnixMs"] = record.AtUnixMs
            });
        }

        mayWait = through is null && first == last;
        return new JsonObject
        {
            ["topic"] = s_names[(int)topic], ["epoch"] = Epoch, ["uri"] = s_uris[(int)topic],
            ["changes"] = changes, ["nextCursor"] = Cursor(topic, returned),
            ["through"] = Cursor(topic, last), ["hasMore"] = returned < last
        };
    }

    static JsonObject Reset(Topic topic) => new()
    {
        ["status"] = "reset_required", ["epoch"] = Epoch, ["uri"] = s_uris[(int)topic]
    };

    static string Cursor(Topic topic, long seq) => Revision(s_names[(int)topic], seq);

    static bool TryCursor(string token, Topic topic, out long seq)
    {
        string prefix = s_names[(int)topic] + ":" + Epoch + ":";
        seq = 0;
        return token.StartsWith(prefix, StringComparison.Ordinal)
            && long.TryParse(token.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out seq);
    }

    static string Revision(string kind, long seq) => kind + ":" + Epoch + ":" + seq.ToString(CultureInfo.InvariantCulture);

    internal static JsonObject? CheckRevision(string? supplied, string current, string kind)
    {
        if (supplied == current) return null;
        string prefix = kind + ":";
        if (supplied is not null && supplied.StartsWith(prefix, StringComparison.Ordinal)
            && supplied.Length > prefix.Length + 32 && supplied[prefix.Length + 32] == '.'
            && Guid.TryParseExact(supplied.AsSpan(prefix.Length, 32), "N", out _)
            && !supplied.AsSpan(prefix.Length, 32).SequenceEqual(s_boot))
        {
            return HostApiError.Create("OUTCOME_UNKNOWN", "Wavee restarted. Read the current state before sending another operation.");
        }
        return HostApiError.Create("STALE_REVISION", "The requested state changed. Read it again before sending another operation.");
    }

    internal static T Arg<T>(JsonObject args, string name, T fallback = default!) =>
        args[name] is JsonValue value && value.TryGetValue(out T? parsed) ? parsed : fallback;

    internal static Listener Listen(JsonObject args, HostScope scopes)
    {
        Refresh();
        string id = Arg<string>(args, "subscriptionId") ?? Guid.NewGuid().ToString("N");
        if (args["topics"] is not JsonArray topics || topics.Count is < 1 or > 16 || id.Length is < 1 or > 128)
            return Listener.Refused(HostApiError.Create("INVALID_ARGUMENTS", "Supply one or more supported state topics."));
        int mask = 0;
        var accepted = new JsonArray();
        foreach (JsonNode? node in topics)
        {
            int index = node is JsonValue j && j.TryGetValue(out string? name) ? Array.IndexOf(s_names, name) : -1;
            if (index < 0 || (mask & (1 << index)) != 0 || !HostWire.CanRead(s_resources[index], scopes)) continue;
            accepted.Add((JsonNode?)JsonValue.Create(s_names[index]));
            mask |= 1 << index;
        }
        if (mask == 0) return Listener.Refused(HostApiError.Create("PERMISSION_DENIED", "No requested state topic is available to this client."));
        if (s_listeners.Count >= MaxListeners)
            return Listener.Refused(HostApiError.Create("LIMIT_EXCEEDED", "Too many active state listeners."));
        var listener = new Listener(id, mask, new JsonObject
        {
            ["subscriptionId"] = id, ["topics"] = accepted, ["epoch"] = Epoch
        });
        s_listeners.Add(listener);
        return listener;
    }

    internal sealed class Listener : IDisposable
    {
        readonly string _id;
        readonly int _filter;
        readonly Channel<int> _updates = Channel.CreateBounded<int>(new BoundedChannelOptions(s_names.Length)
        {
            SingleReader = true, SingleWriter = true, AllowSynchronousContinuations = false
        });
        int _dirty;
        bool _closed;

        internal JsonObject Acknowledgement { get; }

        internal Listener(string id, int filter, JsonObject ack)
        {
            _id = id;
            _filter = filter;
            Acknowledgement = ack;
        }

        internal static Listener Refused(JsonObject error)
        {
            var listener = new Listener("", 0, error);
            listener.Dispose();
            return listener;
        }

        internal void Mark(int topic)
        {
            int bit = 1 << topic;
            if ((_filter & bit) == 0 || (_dirty & bit) != 0 || _closed) return;
            _dirty |= bit;
            _updates.Writer.TryWrite(topic);
        }

        internal async IAsyncEnumerable<JsonObject> ReadAllAsync([EnumeratorCancellation] CancellationToken ct)
        {
            await foreach (int topic in _updates.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                JsonObject? update = await HostRuntime.OnWriterAsync(() => Take(topic), ct).ConfigureAwait(false);
                if (update is null) yield break;
                yield return update;
            }
        }

        JsonObject? Take(int topic)
        {
            if (_closed) return null;
            _dirty &= ~(1 << topic);
            return new JsonObject
            {
                ["subscriptionId"] = _id, ["topic"] = s_names[topic], ["uri"] = s_uris[topic],
                ["cursor"] = Cursor((Topic)topic, s_feeds[topic].Head), ["epoch"] = Epoch
            };
        }

        public void Dispose()
        {
            _closed = true;
            s_listeners.Remove(this);
            _updates.Writer.TryComplete();
        }
    }
}
