using System.Globalization;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal static partial class Program
{
    static async Task<int> LibraryAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        if (tail is ["submit", .. var submit]) return await SubmitAsync(options, "library.submit", submit, ct).ConfigureAwait(false);
        if (tail is not ["preview", var verb, .. var rest]) throw new CliUsageException("Use wavee library preview or wavee library submit.");
        string action = verb.Replace('-', '_');
        var parsed = new CliArguments(rest, ["--parent", "--expected-revision"]);
        var args = new JsonObject { ["action"] = action };
        SetOption(args, parsed, "--expected-revision", "expectedRevision");
        SetOption(args, parsed, "--parent", "parent");
        switch (action)
        {
            case "create_folder" or "create_playlist":
                parsed.Count(1, 1);
                args["name"] = parsed.Positionals[0];
                break;
            case "file_playlists":
                parsed.Count(1, 100);
                if (parsed.Value("--parent") is null) throw new CliUsageException("Choose the destination with --parent.");
                args["playlists"] = HostOperations.StringsArray(parsed.Positionals);
                break;
            case "add_playlist_items" or "remove_playlist_items":
                parsed.Count(2, 101);
                args["playlist"] = parsed.Positionals[0];
                args[action == "add_playlist_items" ? "handles" : "rows"] = HostOperations.StringsArray(parsed.Positionals.Skip(1));
                break;
            case "save_tracks" or "unsave_tracks":
                parsed.Count(1, 100);
                args["handles"] = HostOperations.StringsArray(parsed.Positionals);
                break;
            default:
                throw new CliUsageException("Choose a supported library edit from wavee help.");
        }

        return await InvokeAsync(options, "library.preview", args, ct, RenderPreview).ConfigureAwait(false);
    }

    static async Task<int> RulesAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        switch (tail)
        {
            case ["list"]:
            case ["show", _]:
            {
                string uri = tail.Length == 1 ? HostWire.RulesUri : RuleUri(tail[1]);
                return await InvokeAsync(options, "state.read", new JsonObject { ["uri"] = uri }, ct, RenderAutomation).ConfigureAwait(false);
            }
            case ["preview", var kind, .. var rest]:
                return await InvokeAsync(options, "rules.preview", RulePreviewArgs(kind, rest), ct, RenderPreview).ConfigureAwait(false);
            case ["submit", .. var submit]:
                return await SubmitAsync(options, "rules.submit", submit, ct).ConfigureAwait(false);
            case ["repair", .. var repair]:
                return await PreviewRepairAsync(options, repair, ct).ConfigureAwait(false);
            case ["pause" or "resume" or "stop" or "reconcile", .. var edit]:
                return await ControlRuleAsync(options, tail[0], edit, ct).ConfigureAwait(false);
            default:
                throw new CliUsageException("Use wavee rules list, show, preview, submit, repair, pause, resume, stop or reconcile.");
        }
    }

    static JsonObject RulePreviewArgs(string kind, string[] options)
    {
        string template = kind.Replace('-', '_');
        if (template == "group_tracks")
        {
            var parsed = new CliArguments(options, ["--group-by", "--mode", "--folder", "--name"], ["--genre-only", "--all-filters"]);
            parsed.Count(0, 0);
            var folder = parsed.Value("--folder");
            var name = parsed.Value("--name");
            if (folder is not null && name is not null) throw new CliUsageException("Choose an existing --folder or a new --name.");
            if (parsed.Has("--genre-only") && parsed.Has("--all-filters"))
                throw new CliUsageException("Choose --genre-only or --all-filters.");
            string grouping = (parsed.Value("--group-by") ?? "liked_filters").Replace('-', '_');
            var destination = folder is not null
                ? new JsonObject { ["kind"] = "existing_folder", ["folder"] = folder }
                : new JsonObject { ["kind"] = "new_managed_folder", ["name"] = name ?? "Liked Songs" };
            var result = new JsonObject
            {
                ["template"] = template, ["source"] = new JsonObject { ["kind"] = "liked_tracks" }, ["groupBy"] = grouping,
                ["destination"] = destination, ["mode"] = parsed.Value("--mode") ?? "once",
            };
            if (grouping == "liked_filters" || parsed.Has("--genre-only") || parsed.Has("--all-filters"))
                result["genreOnly"] = !parsed.Has("--all-filters");
            return result;
        }

        if (template == "maintain_queue")
        {
            var parsed = new CliArguments(options, ["--below-minutes", "--fill-to-minutes"]);
            parsed.Count(0, 0);
            var args = new JsonObject
            {
                ["template"] = template, ["source"] = new JsonObject { ["kind"] = "local_tracks" },
                ["target"] = "this_device", ["lifetime"] = "this_listening_session",
                ["belowMinutes"] = ReadMinutes(parsed, "--below-minutes"),
                ["fillToMinutes"] = ReadMinutes(parsed, "--fill-to-minutes"),
            };
            return args;
        }

        throw new CliUsageException("Choose group-tracks or maintain-queue.");
    }

    static int ReadMinutes(CliArguments args, string flag)
    {
        if (!int.TryParse(args.Value(flag), NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value <= 0)
            throw new CliUsageException("Supply a positive integer for " + flag + ".");
        return value;
    }

    static async Task<int> SubmitAsync(CliOptions options, string method, string[] tail, CancellationToken ct)
    {
        var parsed = new CliArguments(tail, ["--mutation-id"]);
        parsed.Count(1, 1);
        var args = new JsonObject { ["previewId"] = parsed.Positionals[0], ["mutationId"] = MutationId(parsed) };
        Validate(method, args);
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var result = await client.CallAsync(method, args, ct).ConfigureAwait(false);
        int exit = Report(result, options.Json, RenderPreview);
        return exit == 0 && HostWire.String(result, "status") == "awaiting_approval" ? 6 : exit;
    }

    static async Task<int> PreviewRepairAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        var parsed = new CliArguments(tail, ["--expected-revision", "--replacement"]);
        parsed.Count(3, 3);
        var args = new JsonObject
        {
            ["id"] = parsed.Positionals[0], ["targetId"] = parsed.Positionals[1],
            ["repair"] = parsed.Positionals[2],
        };
        SetOption(args, parsed, "--replacement", "replacement");
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        string revision = parsed.Value("--expected-revision") ??
            HostWire.String(await StateAsync(client, RuleUri(parsed.Positionals[0]), ct).ConfigureAwait(false), "revision") ??
            throw new HostApiException("STALE_REVISION", "Wavee has no current revision for the rule.");
        args["expectedRevision"] = revision;
        Validate("rules.repair_preview", args);
        return Report(await client.CallAsync("rules.repair_preview", args, ct).ConfigureAwait(false), options.Json, RenderPreview);
    }

    static async Task<int> ControlRuleAsync(CliOptions options, string action, string[] tail, CancellationToken ct)
    {
        var parsed = new CliArguments(tail, ["--expected-revision", "--mutation-id"]);
        parsed.Count(1, 1);
        string id = parsed.Positionals[0];
        string uri = RuleUri(id);
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        string? revision = parsed.Value("--expected-revision");
        if (revision is null)
        {
            var view = await StateAsync(client, uri, ct).ConfigureAwait(false);
            revision = HostWire.String(view, "revision");
        }
        if (revision is null) return Failure("STALE_REVISION", "Wavee has no current revision for the rule.", options.Json);

        string method = "rules." + action;
        var args = new JsonObject { ["id"] = id, ["expectedRevision"] = revision, ["mutationId"] = MutationId(parsed) };
        Validate(method, args);
        return Report(await client.CallAsync(method, args, ct).ConfigureAwait(false), options.Json, RenderAutomation);
    }

    static async Task<int> DecideApprovalAsync(CliOptions options, string action, string id, CancellationToken ct)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            return Failure("PERMISSION_DENIED", "Approval decisions require an interactive console for input and output.", options.Json);
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var list = await client.CallAsync("approvals.list", cancellationToken: ct).ConfigureAwait(false);
        RequireOk(list);

        JsonObject? request = (list["approvals"] as JsonArray)?.OfType<JsonObject>()
            .FirstOrDefault(row => HostWire.String(row, "id") == id);
        if (request is null || HostWire.String(request, "revision") is not { } revision)
            return Failure("NOT_FOUND", "No current approval request has this ID.", options.Json);

        Console.Error.WriteLine("Review the current proposal in Wavee or in the details below.");
        Console.Error.WriteLine(request.ToJsonString());
        Console.Error.Write(action == "approve" ? "Approve these exact changes? [y/N] " : "Reject this request? [y/N] ");
        string? answer = Console.ReadLine()?.Trim();
        if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
            return Failure("CANCELLED", "The request is still waiting for an operator decision.", options.Json);

        string method = "approvals." + action;
        var args = new JsonObject { ["id"] = id, ["expectedRevision"] = revision, ["interactive"] = true };
        Validate(method, args);
        return Report(await client.CallAsync(method, args, ct).ConfigureAwait(false), options.Json, RenderAutomation);
    }

    static string RuleUri(string id)
    {
        if (id.Length is 0 or > 128 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new CliUsageException("Supply the rule ID Wavee returned.");
        return HostWire.RulesUri + "/" + id;
    }

    static string MutationId(CliArguments args) => args.Value("--mutation-id") ?? Guid.NewGuid().ToString("N");

    static void SetOption(JsonObject result, CliArguments args, string flag, string key)
    {
        if (args.Value(flag) is { } value) result[key] = value;
    }

    static void RenderPreview(JsonObject result)
    {
        RenderAutomation(result);
        if (HostWire.String(result, "reviewUri") is { } review) Console.WriteLine("Review " + review);
    }

    static void RenderAutomation(JsonObject result)
    {
        var body = Data(result) ?? result;
        if (body["rules"] is JsonArray rules)
        {
            if (rules.Count == 0) Console.WriteLine("No automation rules.");
            foreach (var rule in rules.OfType<JsonObject>()) RenderAutomationRow(rule, details: false);
            return;
        }
        if (body["approvals"] is JsonArray approvals)
        {
            if (approvals.Count == 0) Console.WriteLine("No changes are waiting for approval.");
            foreach (var approval in approvals.OfType<JsonObject>()) RenderAutomationRow(approval, details: false);
            return;
        }
        RenderAutomationRow(body, details: true);
    }

    static void RenderAutomationRow(JsonObject row, bool details)
    {
        string? status = HostWire.String(row, "status");
        string? id = HostWire.String(row, "id");
        string? purpose = HostWire.String(row, "repair") ?? HostWire.String(row, "action") ?? HostWire.String(row, "template");
        string? name = HostWire.String(row, "name");
        Console.WriteLine(string.Join("  ", new[] { id, name, purpose?.Replace('_', ' '), status?.Replace('_', ' ') }
            .Where(value => !string.IsNullOrEmpty(value))));
        if (!details) return;
        if (HostWire.String(row, "reason") is { } reason) Console.WriteLine(reason);
        if (HostWire.String(row, "requestedBy") is { } actor) Console.WriteLine("Requested by " + actor);
        if (HostWire.String(row, "revision") is { } revision) Console.WriteLine("Revision " + revision);
        if (HostWire.Integer(row, "affected") is { } affected) Console.WriteLine("Affected items " + affected);
        if (row["progress"] is JsonObject progress)
        {
            if (HostWire.Integer(progress, "verified") is { } verified) Console.WriteLine("Songs verified " + verified);
            if (HostWire.Integer(progress, "managedPlaylists") is { } managed) Console.WriteLine("Managed playlists " + managed);
            if (HostWire.Integer(progress, "totalAddedCount") is { } added) Console.WriteLine("Songs added " + added);
        }
        if (row["buckets"] is JsonArray buckets)
            foreach (var bucket in buckets.OfType<JsonObject>())
            {
                string title = HostWire.String(bucket, "title") ?? "Group";
                int? tracks = HostWire.Integer(bucket, "tracks");
                Console.WriteLine(tracks is null ? "  " + title : $"  {title}  {tracks} songs");
            }
        if (row["repairs"] is JsonArray repairs)
            foreach (var repair in repairs.OfType<JsonObject>())
            {
                string label = HostWire.String(repair, "title") ?? HostWire.String(repair, "reason") ?? "Repair";
                string target = HostWire.String(repair, "targetId") ?? "";
                var actions = repair["actions"] as JsonArray;
                var names = actions?.OfType<JsonValue>().Select(value => value.GetValue<string>()) ?? [];
                Console.WriteLine($"  {label}  {target}  {string.Join(", ", names)}");
            }
    }
}
