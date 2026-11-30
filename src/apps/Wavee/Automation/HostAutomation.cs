using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentGpu.Signals;
using Microsoft.Data.Sqlite;
using Wavee.Sdk.Host;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

/// <summary>The account-scoped writer for reviews, approvals and durable automation work.</summary>
internal static partial class HostAutomation
{
    const int MaxPendingReviews = 64;
    static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(10);
    static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(3);

    sealed class AccountState(string key, uint scope)
    {
        internal readonly string Key = key;
        internal readonly uint Scope = scope;
        internal readonly CancellationTokenSource Lifetime = new();
        internal readonly SemaphoreSlim Serial = new(1);
        internal readonly byte[] RowKey = RandomNumberGenerator.GetBytes(32);
        internal readonly Dictionary<(AutomationTable Table, string Id), JsonObject> Rows = [];
        internal readonly Dictionary<string, MaintainQueue.Binding> QueueReviews = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, MaintainQueue.Run> QueueRules = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Provider.PlaylistSnapshot> Playlists = new(StringComparer.Ordinal);
        internal Task Loaded = Task.CompletedTask;
        internal bool Restored;
        internal Provider.LikedSnapshot? Liked;
        internal Provider.RootlistSnapshot? Root;
        internal bool Dirty = true;
        internal bool Scanning;
        internal bool StorageFault;
        internal long NextScan;
        internal long NextRecheck;

        internal JsonObject? Find(AutomationTable table, string id) => Rows.GetValueOrDefault((table, id));
        internal IEnumerable<JsonObject> In(AutomationTable table) =>
            Rows.Where(pair => pair.Key.Table == table).Select(pair => pair.Value);
    }

    static AccountState? s_current;
    static Timer? s_timer;
    static int s_tickPosted;
    internal static readonly Signal<int> Epoch = new(0);

    internal static void Start()
    {
        if (s_timer is not null) return;
        HostGrants.Changed += MarkDirty;
        Provider.Dirty += ObserveProvider;
        GroupTracks.FactsChanged += MarkDirty;
        s_timer = new Timer(static _ => QueueTick(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    internal static void Stop()
    {
        s_timer?.Dispose();
        s_timer = null;
        HostGrants.Changed -= MarkDirty;
        Provider.Dirty -= ObserveProvider;
        GroupTracks.FactsChanged -= MarkDirty;
        Detach();
    }

    static void Detach()
    {
        var old = s_current;
        s_current = null;
        if (old is null) return;
        old.Lifetime.Cancel();
        foreach (var run in old.QueueRules.Values) run.Dispose();
        old.QueueRules.Clear();
    }

    static void MarkDirty()
    {
        if (s_current is { } state) state.Dirty = true;
    }

    static void ObserveProvider(string relation, string? _)
    {
        MarkDirty();
        if (s_current is { } state && relation == "folders") state.Root = null;
        if (s_current is { } current && relation == "playlist") current.Playlists.Clear();
    }

    static void QueueTick()
    {
        if (Interlocked.Exchange(ref s_tickPosted, 1) != 0) return;
        Playback.ToUi(static () =>
        {
            Interlocked.Exchange(ref s_tickPosted, 0);
            if (s_timer is null || Entities.Current is null) return;
            var state = Current();
            long now = Now;
            if (state.Scanning || state.StorageFault || now < state.NextScan) return;
            if (!state.Dirty && now < state.NextRecheck) return;
            state.NextScan = now + (long)RetryInterval.TotalMilliseconds;
            state.NextRecheck = now + (long)TimeSpan.FromMinutes(1).TotalMilliseconds;
            state.Dirty = false;
            state.Scanning = true;
            _ = TickAsync(state);
        });
    }

    static AccountState Current()
    {
        var scope = Entities.Current;
        string owner = scope.Key.Account;
        string key = string.IsNullOrEmpty(owner) ? "windows-local" : "spotify:" + owner;
        if (s_current is { } old && old.Key == key && old.Scope == scope.Epoch) return old;
        Detach();
        var state = new AccountState(key, scope.Epoch);
        s_current = state;
        state.Loaded = RestoreAsync(state);
        return state;
    }

    static async Task RestoreAsync(AccountState state)
    {
        try
        {
            var stored = await AutomationStore.LoadAsync(state.Key, state.Lifetime.Token).ConfigureAwait(false);
            await HostRuntime.OnWriterAsync(() =>
            {
                if (Live(state))
                {
                    foreach (var row in stored) state.Rows[(row.Table, row.Id)] = row.Value;
                    state.Restored = true;
                    Changed("rules", "restored");
                    Changed("operations", "restored");
                }
                return true;
            }, state.Lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (state.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (StorageError(ex))
        {
            Log.Warn("automation", "Automation storage could not be read (" + ex.GetType().Name + ").");
            await HostRuntime.OnWriterAsync(() =>
            {
                if (Live(state))
                {
                    state.StorageFault = true;
                    state.Restored = true;
                    Changed("rules", "storage_unavailable");
                }
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
    }

    static async Task SaveAsync(AccountState state, CancellationToken ct, params AutomationWrite[] writes)
    {
        await AutomationStore.ApplyAsync(state.Key, writes, ct).ConfigureAwait(false);
        await HostRuntime.OnWriterAsync(() =>
        {
            if (!Live(state)) return false;
            bool rules = false, operations = false;
            foreach (var write in writes)
            {
                if (write.Value is null) state.Rows.Remove((write.Table, write.Id));
                else state.Rows[(write.Table, write.Id)] = Clone(write.Value);
                rules |= write.Table is AutomationTable.Rule or AutomationTable.Target or AutomationTable.Membership or AutomationTable.Checkpoint;
                operations |= write.Table is AutomationTable.Command or AutomationTable.Preview;
            }
            if (rules) Changed("rules");
            if (operations) Changed("operations");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    static bool StorageError(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException
        or CryptographicException or JsonException;

    static void Changed(string topic, string kind = "updated")
    {
        Epoch.Value++;
        HostState.AutomationChanged(topic, kind);
    }

    static bool Live(AccountState state) => ReferenceEquals(s_current, state) &&
        Entities.Current?.Epoch == state.Scope && !state.Lifetime.IsCancellationRequested;

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    static string Revision() => "a:" + NewId();
    static string? Text(JsonObject? obj, string property) => HostWire.String(obj, property);
    static bool Flag(JsonObject? obj, string property, bool fallback = false) => HostWire.Boolean(obj, property) ?? fallback;
    static int Int(JsonObject? obj, string property, int fallback = 0) => HostWire.Integer(obj, property) ?? fallback;
    static long Long(JsonObject? obj, string property) =>
        obj?[property] is JsonValue value && value.TryGetValue<long>(out long number) ? number : 0;
    static JsonObject Clone(JsonObject value) => (JsonObject)value.DeepClone();
    static JsonObject Error(string code, string message) => HostWire.Error(code, message);
    static string Id(JsonObject row) => Text(row, "id")!;
    static bool Terminal(string? status) => status is "completed" or "rejected" or "failed" or "expired" or "revoked" or "stopped";

    static HostScope Required(JsonObject plan)
    {
        if (Text(plan, "template") == "maintain_queue")
            return HostScope.AutomationRules | HostScope.Queue | HostScope.LocalSearch;
        if (Text(plan, "template") is "group_tracks" or "repair_managed_target")
            return HostScope.AutomationRules | HostScope.LibraryEdits;
        return HostScope.LibraryEdits;
    }

    static bool SameActor(JsonObject row, HostAutomationActor actor) =>
        Text(row, "actorId") == actor.Id && Text(row, "actorKind") == actor.Kind;

    static HostAutomationActor Origin(JsonObject row) => HostAutomationActor.Restore(
        Text(row, "actorKind")!, Text(row, "actorId")!, Text(row, "actorLabel") ?? "Wavee", display: true);

    static void Attribute(JsonObject row, HostAutomationActor actor)
    {
        row["actorId"] = actor.Id;
        row["actorKind"] = actor.Kind;
        row["actorLabel"] = actor.Label;
    }

    internal static bool Supports(string method) => method is "library.preview" or "library.submit" or "rules.preview" or "rules.repair_preview"
        or "rules.submit" or "rules.pause" or "rules.resume" or "rules.stop" or "rules.reconcile"
        or "approvals.list" or "approvals.approve" or "approvals.reject";

    internal static async ValueTask<JsonObject> RunAsync(string method, JsonObject args, HostAutomationActor actor, CancellationToken ct)
    {
        AccountState state = await HostRuntime.OnWriterAsync(Current, ct).ConfigureAwait(false);
        await state.Loaded.WaitAsync(ct).ConfigureAwait(false);
        if (state.StorageFault) return Error("SOURCE_INCOMPLETE", "Automation storage could not be read.");
        await state.Serial.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await HostRuntime.OnWriterAsync(() => RunOnWriter(state, method, args, actor, ct), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (StorageError(ex))
        {
            Log.Warn("automation", "Automation storage could not be updated (" + ex.GetType().Name + ").");
            return Error("SOURCE_INCOMPLETE", "The automation journal could not save this change.");
        }
        finally { state.Serial.Release(); }
    }

    static ValueTask<JsonObject> RunOnWriter(AccountState state, string method, JsonObject args, HostAutomationActor actor,
        CancellationToken ct)
    {
        if (!Live(state) || !actor.HasCurrentGrant(HostScope.None))
            return ValueTask.FromResult(Error("STALE_REVISION", "The signed-in account or the client grant changed."));
        return method switch
        {
            "library.preview" or "rules.preview" or "rules.repair_preview" => PreviewAsync(state, method, args, actor, ct),
            "library.submit" or "rules.submit" => SubmitAsync(state, method, args, actor, ct),
            "approvals.list" => ValueTask.FromResult(Approvals(state, actor)),
            "approvals.approve" or "approvals.reject" => DecideAsync(state, method, args, actor, ct),
            "rules.pause" or "rules.resume" or "rules.stop" or "rules.reconcile" => ControlAsync(state, method, args, actor, ct),
            _ => ValueTask.FromResult(Error("NOT_AVAILABLE", "This automation operation is unavailable.")),
        };
    }

    internal static JsonObject Read(string uri, HostAutomationActor actor)
    {
        if (!actor.HasCurrentGrant(HostScope.None)) return Error("PERMISSION_DENIED", "The client grant changed.");
        var state = Current();
        if (!state.Restored) return new JsonObject { ["status"] = "loading" };
        if (state.StorageFault) return Error("SOURCE_INCOMPLETE", "The automation journal is unavailable.");
        bool approve = actor.Scopes.HasFlag(HostScope.Approve);
        if (uri == "wavee://automation/rules")
            return new JsonObject { ["rules"] = Objects(state.In(AutomationTable.Rule)
                .Where(row => approve || SameActor(row, actor)).Select(row => Summary(row, actor))) };
        if (uri == HostWire.OperationsUri && actor.Kind == "desktop")
            return new JsonObject { ["operations"] = Objects(state.In(AutomationTable.Command)
                .Where(row => Text(row, "operationId") is not null &&
                    Text(row, "status") is not ("awaiting_approval" or "needs_review"))
                .OrderByDescending(row => Long(row, "updatedAtMs")).Take(10).Select(row => Summary(row, actor))) };
        if (uri.StartsWith("wavee://operations/", StringComparison.Ordinal)
            && state.Find(AutomationTable.Command, uri["wavee://operations/".Length..]) is { } command
            && (approve || SameActor(command, actor)))
            return Summary(command, actor);
        if (uri.StartsWith("wavee://automation/rules/", StringComparison.Ordinal)
            && state.Find(AutomationTable.Rule, uri["wavee://automation/rules/".Length..]) is { } rule
            && (approve || SameActor(rule, actor)))
            return RuleSummary(state, rule, actor);
        if (uri == "wavee://review") return Approvals(state, actor);
        if (uri.StartsWith("wavee://review/", StringComparison.Ordinal))
        {
            string requested = uri["wavee://review/".Length..];
            var row = state.Find(AutomationTable.Command, requested) ?? state.Find(AutomationTable.Preview, requested);
            if (row is not null && (approve || SameActor(row, actor))) return Summary(row, actor);
        }
        if (uri == "wavee://state/library/liked") return LikedResource(state);
        if (uri == "wavee://state/library/folders") return FolderResource(state, actor);
        if (uri.StartsWith("wavee://state/playlist/", StringComparison.Ordinal))
            return PlaylistResource(state, uri["wavee://state/playlist/".Length..], actor);
        return Error("NOT_FOUND", "This automation resource is unavailable.");
    }

    static JsonObject Approvals(AccountState state, HostAutomationActor actor)
        => new() { ["approvals"] = Objects(state.In(AutomationTable.Command)
            .Where(row => (Text(row, "status") is "awaiting_approval" or "needs_review") &&
                (actor.Scopes.HasFlag(HostScope.Approve) || SameActor(row, actor)))
            .Select(row => Summary(row, actor))) };

    static JsonObject Summary(JsonObject row, HostAutomationActor actor)
    {
        var summary = row["summary"] is JsonObject stored ? Clone(stored) : new JsonObject();
        if (!actor.Display)
        {
            summary.Remove("name");
            summary.Remove("items");
            if (summary["buckets"] is JsonArray buckets)
                foreach (JsonNode? bucket in buckets)
                    if (bucket is JsonObject data) { data.Remove("title"); data.Remove("token"); }
        }
        else if (Text(row, "actorLabel") is { } label)
            summary["requestedBy"] = label;
        foreach (string key in new[] { "id", "revision", "status", "expiresAtMs", "template", "operationId", "ruleId",
                     "reason", "createdAt", "updatedAt", "updatedAtMs", "retryAtMs", "terminal", "progress" })
            if (row[key] is { } field) summary[key] = field.DeepClone();
        return summary;
    }

    static JsonArray Objects(IEnumerable<JsonObject> values)
    {
        var result = new JsonArray();
        foreach (var value in values) result.Add((JsonNode)value);
        return result;
    }
}
