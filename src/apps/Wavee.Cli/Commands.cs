using System.Globalization;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal static partial class Program
{
    const string PlaybackUri = "wavee://state/playback";
    const string OutputUri = "wavee://state/output";
    const string QueueUri = "wavee://state/queue";

    static async Task<int> RunAsync(CliOptions options, string[] args, CancellationToken ct)
    {
        bool json = options.Json;
        switch (args)
        {
            case ["setup"]:
                return await SetupAsync(options, ct).ConfigureAwait(false);
            case ["runtime", "install"]:
                return await InstallRuntimeAsync(options, ct).ConfigureAwait(false);
            case ["runtime", "status"]:
                await using (var host = await options.ConnectOnlyAsync(agent: false, ct).ConfigureAwait(false))
                    return Report(await host.CallAsync("host.runtime_status", cancellationToken: ct).ConfigureAwait(false), json, RenderRuntime);
            case ["host", "start"]:
                await using (var started = await options.StartHostAsync(ct).ConfigureAwait(false))
                    return Report(await started.CallAsync("host.status", cancellationToken: ct).ConfigureAwait(false), json, RenderHost);
            case ["host", "status"]:
                await using (var host = await options.ConnectOnlyAsync(agent: false, ct).ConfigureAwait(false))
                    return Report(await host.CallAsync("host.status", cancellationToken: ct).ConfigureAwait(false), json, RenderHost);
            case ["host", "stop"]:
                await using (var host = await options.ConnectOnlyAsync(agent: false, ct).ConfigureAwait(false))
                    return Report(await host.CallAsync("host.quit", cancellationToken: ct).ConfigureAwait(false), json);
            case ["host", "autostart", .. var tail]:
                return await AutostartAsync(options, tail, ct).ConfigureAwait(false);
            case ["open", .. var tail]:
                return await OpenAsync(options, tail, ct).ConfigureAwait(false);
            case ["status"]:
                return await StatusAsync(options, ct).ConfigureAwait(false);
            case ["events", .. var tail]:
                return await EventsAsync(options, tail, ct).ConfigureAwait(false);
            case ["login", .. var tail]:
                return await LoginAsync(options, tail, ct).ConfigureAwait(false);
            case ["logout"]:
                return await InvokeAsync(options, "auth.logout", new JsonObject(), ct).ConfigureAwait(false);
            case ["library", .. var tail]:
                return await LibraryAsync(options, tail, ct).ConfigureAwait(false);
            case ["rules", .. var tail]:
                return await RulesAsync(options, tail, ct).ConfigureAwait(false);
            case ["approve" or "reject", var id]:
                return await DecideApprovalAsync(options, args[0], id, ct).ConfigureAwait(false);
            case ["approvals", "list"]:
                return await InvokeAsync(options, "approvals.list", new JsonObject(), ct, RenderAutomation).ConfigureAwait(false);
            case ["clients", .. var tail]:
                return await ClientsAsync(options, tail, ct).ConfigureAwait(false);
            case ["search", .. var tail]:
                return await SearchAsync(options, tail, ct).ConfigureAwait(false);
            case ["queue", .. var tail]:
                return await QueueAsync(options, tail, ct).ConfigureAwait(false);
            case ["play", .. var tail]:
                return await PlayAsync(options, tail, ct).ConfigureAwait(false);
            case ["pause" or "resume" or "next" or "prev" or "seek" or "shuffle" or "repeat" or "volume" or "sleep", ..]:
                return await TransportAsync(options, args, ct).ConfigureAwait(false);
            default:
                throw new CliUsageException("Unknown command. Run wavee help for the available commands.");
        }
    }

    static async Task<int> InvokeAsync(CliOptions options, string method, JsonObject args, CancellationToken ct,
        Action<JsonObject>? render = null)
    {
        Validate(method, args);
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var reply = await client.CallAsync(method, args, ct).ConfigureAwait(false);
        return Report(reply, options.Json, render);
    }

    static void Validate(string method, JsonObject args)
    {
        HostOperation operation = HostOperations.Find(method) ?? throw new CliUsageException("This operation is unavailable.");
        if (HostOperations.InvalidArgument(operation, args) is { } error) throw new CliUsageException(error);
    }

    static async Task<JsonObject> StateAsync(HostApiClient client, string uri, CancellationToken ct,
        int? limit = null, string? cursor = null)
    {
        var args = new JsonObject { ["uri"] = uri };
        if (limit is not null) args["limit"] = limit.Value;
        if (cursor is not null) args["pageCursor"] = cursor;
        var result = await client.CallAsync("state.read", args, ct).ConfigureAwait(false);
        RequireOk(result);
        return result;
    }

    static JsonObject? Data(JsonObject snapshot) => snapshot["data"] as JsonObject;

    static async Task<JsonObject> MutateAsync(HostApiClient client, string method, JsonObject args, CancellationToken ct,
        JsonObject? snapshot = null)
    {
        string uri = method.StartsWith("queue.", StringComparison.Ordinal) ? QueueUri
            : method == "playback.set_volume" ? OutputUri : PlaybackUri;
        snapshot ??= await StateAsync(client, uri, ct).ConfigureAwait(false);
        string? revision = uri == PlaybackUri ? HostWire.String(Data(snapshot), "controlRevision")
            : HostWire.String(snapshot, "revision");
        if (revision is null)
            throw new HostApiException("SOURCE_INCOMPLETE", "Wavee has no revision for the requested controls yet.");
        args["target"] = "this_device";
        args["expectedRevision"] = revision;
        args["mutationId"] = Guid.NewGuid().ToString("N");
        Validate(method, args);
        return await client.CallAsync(method, args, ct).ConfigureAwait(false);
    }

    static async Task<int> AutostartAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        var args = new JsonObject();
        if (tail is [var flag]) args["enabled"] = ReadSwitch(flag);
        else if (tail.Length != 0) throw new CliUsageException("Use wavee host autostart [on|off].");
        return await InvokeAsync(options, "host.autostart", args, ct, reply =>
            Console.WriteLine(HostWire.Boolean(reply, "enabled") == true ? "Start at sign-in is on." : "Start at sign-in is off."))
            .ConfigureAwait(false);
    }

    static async Task<int> OpenAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        var parsed = new CliArguments(tail);
        parsed.Count(0, 1);
        string? uri = parsed.Positionals.FirstOrDefault();
        if (uri is not null && !uri.StartsWith("wavee://", StringComparison.Ordinal))
            throw new CliUsageException("Open accepts a Wavee resource URI.");
        try
        {
            await using var client = await options.ConnectOnlyAsync(agent: false, ct).ConfigureAwait(false);
            var args = new JsonObject();
            if (uri is not null) args["uri"] = uri;
            var result = await client.CallAsync("host.open", args, ct).ConfigureAwait(false);
            return Report(result, options.Json);
        }
        catch (HostApiException ex) when (ex.Code == "APP_CLOSED")
        {
            options.Start(service: false, uri: uri);
            return Report(new JsonObject { ["accepted"] = true }, options.Json);
        }
    }

    static async Task<int> StatusAsync(CliOptions options, CancellationToken ct)
    {
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var host = await client.CallAsync("host.status", cancellationToken: ct).ConfigureAwait(false);
        RequireOk(host);
        var playback = await StateAsync(client, PlaybackUri, ct).ConfigureAwait(false);
        var output = await StateAsync(client, OutputUri, ct).ConfigureAwait(false);
        var queue = await StateAsync(client, QueueUri, ct, limit: 3).ConfigureAwait(false);
        if (options.Json) WriteJson(new JsonObject { ["host"] = host, ["playback"] = playback, ["output"] = output, ["queue"] = queue });
        else
        {
            RenderHost(host);
            var deck = Data(playback);
            Console.WriteLine((HostWire.String(deck, "phase") ?? "idle") + "  " + ItemName(deck?["item"] as JsonObject));
            Console.WriteLine("Output owner " + (HostWire.String(Data(output), "owner") ?? "idle"));
            RenderQueue(queue);
        }
        return 0;
    }

    static void RenderHost(JsonObject reply)
    {
        string mode = HostWire.String(reply, "mode") ?? "unknown";
        string account = HostWire.String(reply, "accountState") ?? "unknown";
        string install = HostWire.String(reply, "install") ?? "unknown";
        Console.WriteLine($"Wavee {mode}  {account.Replace('_', ' ')}  {install} install");
    }

    static async Task<int> PlayAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        var parsed = new CliArguments(tail, flags: ["--first"]);
        parsed.Count(1, int.MaxValue);
        string text = string.Join(' ', parsed.Positionals);
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var args = new JsonObject();
        if (text.StartsWith("entity:", StringComparison.Ordinal)) args["handle"] = text;
        else if (text.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("https://open.spotify.com/", StringComparison.OrdinalIgnoreCase))
            args["link"] = text;
        else
        {
            var result = await client.CallAsync("search.resolve", new JsonObject { ["text"] = text }, ct).ConfigureAwait(false);
            string? status = HostWire.String(result, "status");
            string? handle = HostWire.String(result, "handle");
            if (status == "ambiguous" && parsed.Has("--first") && result["items"] is JsonArray { Count: > 0 } items)
                handle = HostWire.String(items[0] as JsonObject, "handle");
            if (handle is null)
            {
                if (status == "ambiguous" && !options.Json) RenderSearch(result);
                if (HostWire.String(result, "code") is not null) return Report(result, options.Json);
                return Failure("NOT_AVAILABLE", status == "pending" ? "Wavee is still waiting for search results."
                    : "Wavee found no matching item.", options.Json);
            }
            args["handle"] = handle;
        }
        return Report(await MutateAsync(client, "playback.play", args, ct).ConfigureAwait(false), options.Json);
    }

    static async Task<int> TransportAsync(CliOptions options, string[] args, CancellationToken ct)
    {
        string verb = args[0];
        var parsed = new CliArguments(args.Skip(1));
        int n = verb is "pause" or "resume" or "next" or "prev" ? 0 : 1;
        parsed.Count(n, n);
        string value = n == 1 ? parsed.Positionals[0] : "";
        string method = verb switch
        {
            "next" => "skip", "prev" => "previous", "shuffle" => "set_shuffle", "repeat" => "set_repeat",
            "volume" => "set_volume", "sleep" => "set_sleep_timer", _ => verb,
        };
        var parameters = new JsonObject();
        switch (verb)
        {
            case "seek": parameters["positionMs"] = DurationMs(value, defaultUnit: 1_000); break;
            case "shuffle": parameters["value"] = ReadSwitch(value); break;
            case "repeat":
                if (value is not ("off" or "context" or "track")) throw new CliUsageException("Repeat is off, context or track.");
                parameters["value"] = value;
                break;
            case "volume": parameters["value"] = Number(value, 0, 100, "Volume"); break;
            case "sleep":
                parameters["mode"] = value switch { "off" => "off", "end" => "end_of_item", _ => "minutes" };
                if (value is not ("off" or "end"))
                {
                    int duration = DurationMs(value, defaultUnit: 60_000);
                    if (duration is not (900_000 or 1_800_000 or 2_700_000 or 3_600_000))
                        throw new CliUsageException("The sleep timer accepts 15m, 30m, 45m, 60m, end or off.");
                    parameters["minutes"] = duration / 60_000;
                }
                break;
        }
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var result = await MutateAsync(client, "playback." + method, parameters, ct).ConfigureAwait(false);
        return Report(result, options.Json, verb == "seek" ? RenderSeek : null);
    }

    static void RenderSeek(JsonObject reply) => Console.WriteLine(
        HostWire.String(reply, "status") == "landed" ? "Seek landed." : "Seek accepted. Follow playback events for settlement.");

    static bool ReadSwitch(string text) => text switch
    {
        "on" => true, "off" => false, _ => throw new CliUsageException("Choose on or off."),
    };

    static int Number(string text, int minimum, int maximum, string subject)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            || value < minimum || value > maximum)
            throw new CliUsageException($"{subject} accepts integers from {minimum} through {maximum}.");
        return value;
    }

    static int DurationMs(string text, int defaultUnit)
    {
        string[] parts = text.Split(':', StringSplitOptions.None);
        if (parts.Length is 2 or 3)
        {
            long seconds = Number(parts[0], 0, int.MaxValue, "Duration");
            foreach (string part in parts.AsSpan(1)) seconds = seconds * 60 + Number(part, 0, 59, "Duration");
            if (seconds > int.MaxValue / 1_000) throw new CliUsageException("Duration is too long.");
            return (int)seconds * 1_000;
        }
        int unit = defaultUnit;
        if (text.EndsWith("ms", StringComparison.Ordinal)) { text = text[..^2]; unit = 1; }
        else if (text.EndsWith('s')) { text = text[..^1]; unit = 1_000; }
        else if (text.EndsWith('m')) { text = text[..^1]; unit = 60_000; }
        else if (text.EndsWith('h')) { text = text[..^1]; unit = 3_600_000; }
        return Number(text, 0, int.MaxValue / unit, "Duration") * unit;
    }

    static string ItemName(JsonObject? item)
    {
        string name = HostWire.String(item, "title") ?? HostWire.String(item, "handle") ?? "—";
        string? artists = HostWire.String(item, "artists");
        return string.IsNullOrWhiteSpace(artists) ? name : name + " · " + artists;
    }
}
