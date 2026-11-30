using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Wavee.Sdk.Host;

public sealed record HostArgument(string Name, string Type, bool Required = false, int? Minimum = null,
    int? Maximum = null, string[]? Values = null, int? MaxItems = null, string? Description = null,
    HostArgument[]? Properties = null);

public sealed record HostOperation(string Method, string Summary, HostScope Scope, string Cli, string Mcp,
    bool Mutates, string Target, string Idempotency, string[] Results, HostArgument[] Arguments);

/// <summary>The available Host API operations and arguments, used for dispatch, OpenRPC, CLI and MCP.</summary>
public static class HostOperations
{
    private static HostArgument Text(string name, bool required = false, int maximum = 256, string? description = null) =>
        new(name, "string", required, Maximum: maximum, Description: description);

    private static HostArgument Number(string name, int min, int max, bool required = false) =>
        new(name, "integer", required, min, max);

    private static HostArgument Boolean(string name, bool required = false) => new(name, "boolean", required);

    private static HostArgument Choice(string name, bool required, params string[] values) =>
        new(name, "string", required, Values: values);

    private static HostArgument Strings(string name, int maximum, bool required = false) =>
        new(name, "array", required, MaxItems: maximum);

    private static HostArgument Object(string name, bool required, params HostArgument[] properties) =>
        new(name, "object", required, Properties: properties);

    private static HostOperation Read(string method, string summary, HostScope scope, string cli, string mcp,
        params HostArgument[] args) =>
        new(method, summary, scope, cli, mcp, false, "profile", "read", ["ok", "PERMISSION_DENIED", "INVALID_ARGUMENTS"], args);

    private static HostOperation Control(string method, string summary, HostScope scope, string cli, string mcp,
        params HostArgument[] args) =>
        new(method, summary, scope, cli, mcp, true, "profile", "target_state", ["ok", "PERMISSION_DENIED", "INVALID_ARGUMENTS"], args);

    private static HostOperation Playback(string method, string summary, string cli, params HostArgument[] args) =>
        Mutation("playback." + method, summary, HostScope.Playback, cli, "wavee_playback", args);

    private static HostOperation Queue(string method, string summary, string cli, params HostArgument[] args) =>
        Mutation("queue." + method, summary, HostScope.Queue, cli, "wavee_queue", args);

    private static HostOperation Mutation(string method, string summary, HostScope scope, string cli, string mcp, HostArgument[] args) =>
        new(method, summary, scope, cli, mcp, true, "this_device", "mutation_id",
            ["ok", "PERMISSION_DENIED", "INVALID_ARGUMENTS", "STALE_REVISION", "FOREIGN_OWNER", "OUTCOME_UNKNOWN"],
            [Choice("target", true, "this_device"), Text("expectedRevision", true), Text("mutationId", true, 128), .. args]);

    private static readonly HostArgument[] SearchArgs =
    [
        Choice("source", false, "local", "liked", "library", "made_for_you", "recent", "catalog"),
        Text("text"), Choice("sort", false, "relevance", "title", "duration", "recent", "most_played"),
        Text("cursor"), Number("limit", 1, 100),
    ];

    private static readonly string[] Topics = HostWire.Resources.Select(static resource => resource.Topic).ToArray();
    private static readonly string[] RuntimeInstallResults =
        ["ok", "RUNTIME_CATALOG_UNAVAILABLE", "RUNTIME_PACK_UNAVAILABLE", "RUNTIME_UNTRUSTED",
            "RUNTIME_VERIFY_FAILED", "RUNTIME_INSTALL_TIMEOUT", "RUNTIME_INSTALL_FAILED", "PERMISSION_DENIED", "INVALID_ARGUMENTS"];
    private const HostScope ReviewScopes = HostScope.LibraryEdits | HostScope.AutomationRules | HostScope.Approve;

    private static HostOperation RuleControl(string verb, string summary) =>
        new("rules." + verb, summary, HostScope.AutomationRules, "rules " + verb, "wavee_rules", true,
            "owned_rule", "durable_mutation_id", ["ok", "STALE_REVISION", "PERMISSION_DENIED", "INVALID_ARGUMENTS"],
            [Text("id", true, 128), Text("expectedRevision", true), Text("mutationId", true, 128)]);

    private static HostOperation Submit(string method, string cli, HostScope scope) =>
        new(method, "Request local approval for a preview.", scope, cli, "wavee_submit", true,
            "preview", "durable_mutation_id", ["awaiting_approval", "PERMISSION_DENIED", "STALE_REVISION", "INVALID_ARGUMENTS"],
            [Text("previewId", true, 128), Text("mutationId", true, 128)]);

    public static IReadOnlyList<HostOperation> All { get; } = Array.AsReadOnly(new HostOperation[]
    {
        Read("host.discover", "Discover available Host API operations.", HostScope.None, "api schema", ""),
        Read("host.status", "Read the host mode and sign-in state.", HostScope.ReadState, "host status", ""),
        new("host.runtime_status", "Read trusted playback runtime readiness or one installation attempt.",
            HostScope.ManageClients, "runtime status", "", false, "profile", "read",
            [.. RuntimeInstallResults, "OUTCOME_UNKNOWN"], [Text("operationId", maximum: 32)]),
        new("host.runtime_install", "Install the compatible trusted playback runtime.", HostScope.ManageClients,
            "runtime install", "", true, "profile", "target_state",
            [.. RuntimeInstallResults, "NOT_AVAILABLE", "APP_CLOSED", "RUNTIME_BUSY"], []),
        Control("host.open", "Open the desktop UI or hand off the session to it.", HostScope.Playback, "open", "wavee_open", Text("uri", maximum: 1024)),
        Control("host.autostart", "Read or set whether Wavee starts at sign-in.", HostScope.ManageClients, "host autostart", "", Boolean("enabled")),
        Control("host.quit", "Shut down the host.", HostScope.ManageClients, "host stop", ""),
        Read("state.read", "Read one addressable state snapshot.", HostScope.None, "status", "wavee_read",
            Text("uri", true, 1024), Text("pageCursor"), Number("limit", 1, 100)),
        Read("state.changes", "Read committed changes after a cursor.", HostScope.None, "events", "wavee_changes",
            Choice("topic", true, Topics), Text("after", true), Text("through"),
            Number("limit", 1, 100), Number("waitMs", 0, 50_000)),
        Read("state.listen", "Follow invalidations for selected state topics.", HostScope.None, "events --follow", "",
            Strings("topics", Topics.Length, true), Text("subscriptionId", maximum: 128)),
        Read("search.resolve", "Resolve a name or shortcut to ranked playable handles.", HostScope.ReadState, "play", "wavee_search",
            Text("text", true), Text("cursor"), Number("limit", 1, 100)),
        Read("search.tracks", "Find tracks in one typed source.", HostScope.None, "search tracks", "wavee_search",
            [.. SearchArgs, Number("minDurationMs", 0, int.MaxValue), Number("maxDurationMs", 0, int.MaxValue),
             Text("artist"), Text("album"), Number("minYear", 1, 9999), Number("maxYear", 1, 9999)]),
        Read("search.playlists", "Find playlists in one typed source.", HostScope.ReadState, "search playlists", "wavee_search", SearchArgs),
        Read("search.folders", "Find folders in the library.", HostScope.ReadState, "search folders", "wavee_search", SearchArgs),
        new("artwork.read", "Read one item's artwork as base64 image bytes, at most 300 pixels on an edge.", HostScope.ReadState,
            "", "wavee_artwork", false, "profile", "read",
            ["ok", "PERMISSION_DENIED", "INVALID_ARGUMENTS", "TARGET_UNAVAILABLE", "NO_ARTWORK", "ARTWORK_UNAVAILABLE"],
            [Text("handle", true, 128), Number("size", 1, 300)]),
        Playback("play", "Play a resolved handle or Spotify link on this device.", "play", Text("handle"), Text("link", maximum: 1024)),
        Playback("pause", "Pause this device.", "pause"),
        Playback("resume", "Resume this device.", "resume"),
        Playback("skip", "Skip to the next item on this device.", "next"),
        Playback("previous", "Play the previous item on this device.", "prev"),
        Playback("seek", "Seek to an absolute playback position.", "seek", Number("positionMs", 0, int.MaxValue, true)),
        Playback("set_shuffle", "Set shuffle on or off.", "shuffle", Boolean("value", true)),
        Playback("set_repeat", "Set a repeat mode.", "repeat", Choice("value", true, "off", "context", "track")),
        Playback("set_volume", "Set volume as a percentage.", "volume", Number("value", 0, 100, true)),
        Playback("set_sleep_timer", "Set or cancel a sleep timer.", "sleep",
            Choice("mode", true, "off", "end_of_item", "minutes"), Number("minutes", 15, 60)),
        Queue("append", "Append an ordered batch of track handles.", "queue add", Strings("handles", 100, true), Boolean("skipAlreadyUpcoming")),
        Queue("move", "Move one upcoming queue entry.", "queue move", Text("entry", true), Text("before")),
        Queue("remove", "Remove one upcoming queue entry.", "queue rm", Text("entry", true)),
        Read("library.preview", "Review one proposed Spotify library edit.", HostScope.LibraryEdits, "library preview", "wavee_preview",
            Choice("action", true, "create_folder", "create_playlist", "file_playlists", "add_playlist_items",
                "remove_playlist_items", "save_tracks", "unsave_tracks"),
            Text("expectedRevision"), Text("name", maximum: 120), Text("parent"), Text("playlist"),
            Strings("playlists", 100), Strings("handles", 100), Strings("rows", 100)),
        Submit("library.submit", "library submit", HostScope.LibraryEdits),
        Read("rules.preview", "Review an organizer or listening-session rule.", HostScope.AutomationRules, "rules preview", "wavee_preview",
            Choice("template", true, "group_tracks", "maintain_queue"),
            Object("source", true, Choice("kind", true, "liked_tracks", "local_tracks")),
            Choice("groupBy", false, "liked_filters", "release_decade"), Boolean("genreOnly"),
            Object("destination", false, Choice("kind", true, "new_managed_folder", "existing_folder"),
                Text("name", maximum: 120), Text("folder")),
            Choice("mode", false, "once", "continuous"), Choice("target", false, "this_device"),
            Number("belowMinutes", 1, int.MaxValue / 60_000 - 1), Number("fillToMinutes", 2, int.MaxValue / 60_000),
            Choice("lifetime", false, "this_listening_session")),
        Read("rules.repair_preview", "Review a repair or coverage change for an automation rule.", HostScope.AutomationRules,
            "rules repair", "wavee_preview", Text("id", true, 128), Text("expectedRevision", true),
            Text("targetId", true, 128), Choice("repair", true, "refile", "rebind", "replace", "adopt_filters", "include_again"),
            Text("replacement")),
        Submit("rules.submit", "rules submit", HostScope.AutomationRules),
        RuleControl("pause", "Pause a rule and fence its unsent work."),
        RuleControl("resume", "Resume an approved rule in its original scope."),
        RuleControl("stop", "Stop a rule and retain its playlists."),
        RuleControl("reconcile", "Request one catch-up pass for an approved rule."),
        Read("approvals.list", "List outstanding requests for local review.", HostScope.Approve, "approvals list", ""),
        Control("approvals.approve", "Approve the exact revision reviewed by the listener.", HostScope.Approve, "approve", "",
            Text("id", true, 128), Text("expectedRevision", true), Boolean("interactive")),
        Control("approvals.reject", "Decline the exact request reviewed by the listener.", HostScope.Approve, "reject", "",
            Text("id", true, 128), Text("expectedRevision", true), Boolean("interactive")),
        Read("clients.list", "List paired clients and grants.", HostScope.ManageClients, "clients list", ""),
        Control("clients.add", "Pair an app and issue a token once.", HostScope.ManageClients, "clients add", "",
            Text("name", true, 80), Strings("scopes", HostScopes.All.Count, true), Boolean("interactive", true)),
        Control("clients.revoke", "Revoke a paired client.", HostScope.ManageClients, "clients revoke", "", Text("id", true, 64)),
        Read("auth.status", "Read sign-in progress.", HostScope.ManageClients, "login", ""),
        Control("auth.login", "Start browser or device-code sign-in.", HostScope.ManageClients, "login", "", Boolean("browser")),
        Control("auth.logout", "Sign out of the host profile.", HostScope.ManageClients, "logout", ""),
    });

    private static readonly IReadOnlyDictionary<string, HostOperation> ByName =
        All.ToDictionary(static operation => operation.Method, StringComparer.Ordinal);

    public static HostOperation? Find(string method) => ByName.GetValueOrDefault(method);

    public static HostScope RequiredScope(HostOperation operation, JsonObject? arguments) =>
        operation.Method == "search.tracks" ? HostWire.String(arguments, "source") == "local"
            ? HostScope.LocalSearch : HostScope.ReadState : operation.Scope;

    public static bool Allows(HostOperation operation, JsonObject args, HostScope scopes)
    {
        if (operation.Method == "state.read")
            return HostWire.Resource(HostWire.String(args, "uri")) is not { } resource ||
                HostWire.CanRead(resource, scopes);
        if (operation.Method == "state.changes")
            return HostWire.Topic(HostWire.String(args, "topic")) is not { } topic ||
                HostWire.CanRead(topic, scopes);
        if (operation.Method == "state.listen")
            return HostWire.Resources.Any(resource => HostWire.CanRead(resource, scopes));
        if (operation.Method == "host.open")
        {
            string? uri = HostWire.String(args, "uri");
            if (uri == HostWire.ReviewUri) return scopes.HasFlag(HostScope.Approve);
            if (IsReviewUri(uri)) return (scopes & ReviewScopes) != 0;
            if (HostWire.Resource(uri) is { Topic: "rules" or "operations" } automation)
                return HostWire.CanRead(automation, scopes);
        }
        if (operation.Method == "rules.preview" && HostWire.String(args, "template") == "maintain_queue")
            return scopes.HasFlag(HostScope.AutomationRules | HostScope.LocalSearch | HostScope.Queue);
        return scopes.HasFlag(RequiredScope(operation, args));
    }

    public static bool CanAdvertise(HostOperation operation, HostScope scopes)
    {
        if (operation.Method == "search.tracks") return (scopes & (HostScope.LocalSearch | HostScope.ReadState)) != 0;
        if (operation.Method == "host.open") return (scopes & (HostScope.Playback | ReviewScopes)) != 0;
        if (operation.Method.StartsWith("state.", StringComparison.Ordinal))
            return HostWire.Resources.Any(resource => HostWire.CanRead(resource, scopes));
        return scopes.HasFlag(operation.Scope);
    }

    public static bool IsReviewUri(string? uri) =>
        uri is not null && uri.StartsWith(HostWire.ReviewUri + "/", StringComparison.Ordinal) &&
        HostWire.IsResourceId(uri.AsSpan(HostWire.ReviewUri.Length + 1));

    public static bool IsAutomationAddress(string? uri) =>
        uri == HostWire.ReviewUri || IsReviewUri(uri) ||
        uri != HostWire.OperationsUri && HostWire.Resource(uri) is { Topic: "rules" or "operations" };

    public static string? InvalidArgument(HostOperation operation, JsonObject args) => InvalidArgument(operation.Arguments, args);

    private static string? InvalidArgument(HostArgument[] arguments, JsonObject args)
    {
        foreach (var (key, _) in args)
            if (Array.FindIndex(arguments, argument => argument.Name == key) < 0)
                return $"Unknown argument '{key}'.";
        foreach (var argument in arguments)
        {
            if (!args.TryGetPropertyValue(argument.Name, out var node))
            {
                if (argument.Required) return $"Missing argument '{argument.Name}'.";
                continue;
            }

            if (!Valid(argument, node)) return $"Invalid argument '{argument.Name}'.";
        }

        return null;
    }

    private static bool Valid(HostArgument argument, JsonNode? node)
    {
        if (argument.Type == "object")
            return node is JsonObject obj && argument.Properties is { } props && InvalidArgument(props, obj) is null;
        if (argument.Type == "array")
        {
            if (node is not JsonArray array || array.Count == 0 || array.Count > argument.MaxItems) return false;
            foreach (var item in array)
                if (item is not JsonValue value || !value.TryGetValue<string>(out var text) || text.Length is 0 or > 256) return false;
            return true;
        }

        if (node is not JsonValue leaf) return false;
        return argument.Type switch
        {
            "boolean" => leaf.TryGetValue<bool>(out _),
            "integer" => leaf.TryGetValue<int>(out int number) && number >= argument.Minimum && number <= argument.Maximum,
            "string" => leaf.TryGetValue<string>(out var text) && text.Length > 0 &&
                (argument.Maximum is null || text.Length <= argument.Maximum) &&
                (argument.Values is null || argument.Values.Contains(text, StringComparer.Ordinal)),
            _ => false,
        };
    }

    public static JsonObject ArgumentSchema(HostArgument argument)
    {
        var schema = new JsonObject { ["type"] = argument.Type };
        if (argument.Type == "string" && argument.Maximum is { } maxLength) schema["maxLength"] = maxLength;
        if (argument.Type == "integer")
        {
            if (argument.Minimum is { } min) schema["minimum"] = min;
            if (argument.Maximum is { } max) schema["maximum"] = max;
        }

        if (argument.Type == "array")
        {
            schema["items"] = new JsonObject { ["type"] = "string", ["maxLength"] = 256 };
            schema["minItems"] = 1;
            schema["maxItems"] = argument.MaxItems;
        }

        if (argument.Properties is { } properties)
        {
            var schemas = new JsonObject();
            foreach (var property in properties) schemas[property.Name] = ArgumentSchema(property);
            schema["properties"] = schemas;
            schema["required"] = StringsArray(properties.Where(static property => property.Required).Select(static property => property.Name));
            schema["additionalProperties"] = false;
        }

        if (argument.Values is { } values) schema["enum"] = StringsArray(values);
        if (argument.Description is { } description) schema["description"] = description;
        return schema;
    }

    public static JsonObject ResultSchema(HostOperation operation) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["code"] = new JsonObject { ["type"] = "string" },
            ["message"] = new JsonObject { ["type"] = "string" },
            ["retry"] = new JsonObject { ["type"] = "string" },
        },
        ["x-variants"] = StringsArray(operation.Results),
    };

    public static JsonObject Schema(HostScope scopes = HostScopes.Pairable)
    {
        var methods = new JsonArray();
        foreach (var operation in All)
        {
            if (!CanAdvertise(operation, scopes)) continue;
            var args = new JsonArray();
            foreach (var argument in operation.Arguments)
                args.Add((JsonNode)new JsonObject { ["name"] = argument.Name, ["required"] = argument.Required, ["schema"] = ArgumentSchema(argument) });

            methods.Add((JsonNode)new JsonObject
            {
                ["name"] = operation.Method,
                ["summary"] = operation.Summary,
                ["paramStructure"] = "by-name",
                ["params"] = args,
                ["result"] = new JsonObject { ["name"] = "result", ["schema"] = ResultSchema(operation) },
                ["x-scopes"] = HostScopes.Format(operation.Scope),
                ["x-cli"] = operation.Cli,
                ["x-mcp-tool"] = operation.Mcp,
                ["x-mutates"] = operation.Mutates,
                ["x-target"] = operation.Target,
                ["x-idempotency"] = operation.Idempotency,
            });
        }

        return new JsonObject
        {
            ["openrpc"] = "1.3.2",
            ["info"] = new JsonObject { ["title"] = "Wavee Host API", ["version"] = "1" },
            ["methods"] = methods,
        };
    }

    public static string SchemaHash { get; } = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Schema().ToJsonString())));

    public static JsonArray StringsArray(IEnumerable<string> input)
    {
        var array = new JsonArray();
        foreach (string text in input) array.Add((JsonNode?)JsonValue.Create(text));
        return array;
    }
}
