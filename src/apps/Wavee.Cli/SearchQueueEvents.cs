using System.Globalization;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal static partial class Program
{
    static readonly string[] DefaultTopics = ["playback", "output", "queue", "host", "local"];

    static async Task<int> SearchAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        if (tail.Length == 0 || tail[0] is not ("tracks" or "playlists" or "folders" or "resolve"))
            throw new CliUsageException("Choose search tracks, playlists, folders or resolve.");
        string kind = tail[0];
        string[] paging = ["--cursor", "--limit"];
        string[] sources = ["--source", "--sort", .. paging];
        string[] tracks = ["--min-duration", "--max-duration", "--artist", "--album", "--min-year", "--max-year", .. sources];
        string[] allowed = kind switch { "resolve" => paging, "tracks" => tracks, _ => sources };
        var parsed = new CliArguments(tail.Skip(1), allowed, kind == "tracks" ? ["--local"] : null);
        parsed.Count(kind == "resolve" ? 1 : 0, int.MaxValue);
        var args = new JsonObject();
        string text = string.Join(' ', parsed.Positionals).Trim();
        if (text.Length != 0) args["text"] = text;
        if (parsed.Has("--local"))
        {
            if (parsed.Has("--source")) throw new CliUsageException("Choose --local or --source.");
            args["source"] = "local";
        }
        else if (parsed.Value("--source") is { } source) args["source"] = source;
        foreach (string field in new[] { "sort", "cursor", "artist", "album" })
            if (parsed.Value("--" + field) is { } value) args[field] = value;
        if (parsed.Value("--limit") is { } limit) args["limit"] = Number(limit, 1, 100, "Search limit");
        if (parsed.Value("--min-duration") is { } min) args["minDurationMs"] = DurationMs(min, defaultUnit: 1_000);
        if (parsed.Value("--max-duration") is { } max) args["maxDurationMs"] = DurationMs(max, defaultUnit: 1_000);
        if (parsed.Value("--min-year") is { } earlier) args["minYear"] = Number(earlier, 1, 9_999, "Release year");
        if (parsed.Value("--max-year") is { } later) args["maxYear"] = Number(later, 1, 9_999, "Release year");
        string method = "search." + kind;
        Validate(method, args);
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var result = await client.CallAsync(method, args, ct).ConfigureAwait(false);
        if (!options.Json && HostWire.String(result, "status") == "ambiguous") RenderSearch(result);
        return Report(result, options.Json, RenderSearch);
    }

    static void RenderSearch(JsonObject result)
    {
        if (result["items"] is not JsonArray { Count: > 0 } items)
        {
            Console.WriteLine(HostWire.String(result, "completeness") == "pending" ? "Search is still pending." : "No matching items.");
            return;
        }
        int n = 0;
        foreach (JsonNode? node in items)
        {
            if (node is not JsonObject item) continue;
            string source = HostWire.String(item, "source") ?? "";
            string reason = HostWire.String(item, "reason") ?? "";
            Console.WriteLine($"{++n}. {ItemName(item)}  [{source}, {reason}]");
            if (HostWire.String(item, "title") is not null && HostWire.String(item, "handle") is { } handle)
                Console.WriteLine("   " + handle);
        }
        if (HostWire.String(result, "nextCursor") is { } cursor) Console.WriteLine("Next page  " + cursor);
    }

    static async Task<int> QueueAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        string action = tail.Length == 0 ? "list" : tail[0];
        IEnumerable<string> words = tail.Skip(1);
        string[] allowed = action switch
        {
            "list" => ["--limit", "--cursor"], "add" => ["--minutes"], "move" => ["--before"], "rm" => [],
            _ => throw new CliUsageException("Choose queue list, add, move or rm."),
        };
        var parsed = new CliArguments(words, allowed, action == "add" ? ["--local", "--skip-already-upcoming"] : null);
        bool local = parsed.Has("--local");
        switch (action)
        {
            case "list": parsed.Count(0, 0); break;
            case "move" or "rm": parsed.Count(1, 1); break;
            case "add" when local: parsed.Count(0, 0); break;
            case "add": parsed.Count(1, 100); break;
        }
        string? minutes = parsed.Value("--minutes");
        if (!local && minutes is not null) throw new CliUsageException("--minutes requires --local.");
        int budgetMs = local
            ? (minutes is null ? throw new CliUsageException("Choose --minutes for a local queue batch.")
                : Number(minutes, 1, 1_440, "Queue duration") * 60_000)
            : 0;
        int? limit = parsed.Value("--limit") is { } count ? Number(count, 1, 100, "Page size") : null;

        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        if (action == "list")
        {
            var result = await StateAsync(client, QueueUri, ct, limit, parsed.Value("--cursor")).ConfigureAwait(false);
            return Report(result, options.Json, RenderQueue);
        }
        var args = new JsonObject();
        if (action == "add")
        {
            if (local)
                return await QueueLocalAsync(client, budgetMs, options.Json, ct).ConfigureAwait(false);
            args["handles"] = HostOperations.StringsArray(parsed.Positionals);
            args["skipAlreadyUpcoming"] = parsed.Has("--skip-already-upcoming");
            return Report(await MutateAsync(client, "queue.append", args, ct).ConfigureAwait(false), options.Json, RenderAppend);
        }
        args["entry"] = parsed.Positionals[0];
        if (parsed.Value("--before") is { } before) args["before"] = before;
        string method = action == "move" ? "queue.move" : "queue.remove";
        return Report(await MutateAsync(client, method, args, ct).ConfigureAwait(false), options.Json);
    }

    static void RenderQueue(JsonObject snapshot)
    {
        var data = Data(snapshot);
        if (data?["entries"] is not JsonArray { Count: > 0 } entries) { Console.WriteLine("No upcoming entries."); return; }
        foreach (JsonNode? node in entries)
        {
            if (node is not JsonObject entry) continue;
            string section = HostWire.String(entry, "section") ?? "";
            Console.WriteLine($"{section}  {ItemName(entry["item"] as JsonObject)}  {HostWire.String(entry, "entry")}");
        }
        if (HostWire.String(data, "nextCursor") is { } cursor) Console.WriteLine("Next page  " + cursor);
    }

    static async Task<int> QueueLocalAsync(HostApiClient client, int budgetMs, bool json, CancellationToken ct)
    {
        var snapshot = await StateAsync(client, QueueUri, ct, limit: 100).ConfigureAwait(false);
        var upcoming = new HashSet<string>(StringComparer.Ordinal);
        for (JsonObject? data = Data(snapshot); data is not null;)
        {
            if (data["entries"] is JsonArray entries)
                foreach (JsonNode? node in entries)
                    if (node is JsonObject entry && HostWire.String(entry["item"] as JsonObject, "handle") is { } handle)
                        upcoming.Add(handle);
            if (HostWire.String(data, "nextCursor") is not { } next) break;
            data = Data(await StateAsync(client, QueueUri, ct, limit: 100, cursor: next).ConfigureAwait(false));
        }

        var selected = new List<string>(100);
        int remaining = budgetMs;
        string? cursor = null;
        do
        {
            var query = new JsonObject { ["source"] = "local", ["maxDurationMs"] = budgetMs, ["limit"] = 100 };
            if (cursor is not null) query["cursor"] = cursor;
            var reply = await client.CallAsync("search.tracks", query, ct).ConfigureAwait(false);
            RequireOk(reply);
            if (reply["items"] is not JsonArray found) break;
            foreach (JsonNode? node in found)
            {
                if (node is not JsonObject item || HostWire.Boolean(item, "playable") != true
                    || HostWire.Integer(item, "durationMs") is not int duration || duration <= 0 || duration > remaining
                    || HostWire.String(item, "handle") is not { } handle || !upcoming.Add(handle))
                    continue;
                selected.Add(handle);
                remaining -= duration;
                if (selected.Count == 100 || remaining == 0) break;
            }
            cursor = HostWire.String(reply, "nextCursor");
        }
        while (cursor is not null && selected.Count < 100 && remaining > 0);

        if (selected.Count == 0) return Failure("NOT_AVAILABLE", "No playable local tracks fit the duration outside the upcoming queue.", json);
        var args = new JsonObject { ["handles"] = HostOperations.StringsArray(selected), ["skipAlreadyUpcoming"] = true };
        var result = await MutateAsync(client, "queue.append", args, ct, snapshot).ConfigureAwait(false);
        return Report(result, json, RenderAppend);
    }

    static void RenderAppend(JsonObject result)
    {
        int accepted = HostWire.Integer(result, "accepted") ?? 0;
        int skipped = HostWire.Integer(result, "skipped") ?? 0;
        int duration = HostWire.Integer(result, "durationMs") ?? 0;
        Console.WriteLine($"Queued {accepted}  skipped {skipped}  {FormatTime(duration)} added");
    }

    static string FormatTime(int milliseconds)
    {
        int seconds = Math.Max(0, milliseconds) / 1_000;
        return (seconds / 60).ToString(CultureInfo.InvariantCulture) + ":"
            + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    static async Task<int> EventsAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        var parsed = new CliArguments(tail, ["--topic"], ["--follow"]);
        parsed.Count(0, 0);
        if (!parsed.Has("--follow")) throw new CliUsageException("Use wavee events --follow.");
        string[] names = parsed.Value("--topic") is { } input
            ? input.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray()
            : DefaultTopics;
        if (names.Length == 0 || names.Any(name => HostWire.Topic(name) is null))
            throw new CliUsageException("Choose from " + string.Join(", ", HostWire.Resources.Select(resource => resource.Topic)) + ".");

        bool reconnect = false;
        while (true)
        {
            await using var client = reconnect ? await ReconnectEventsAsync(options, ct).ConfigureAwait(false)
                : await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
            reconnect = true;
            var cursors = new Dictionary<string, string>(StringComparer.Ordinal);
            var args = new JsonObject { ["topics"] = HostOperations.StringsArray(names) };
            try
            {
                await client.ListenAsync(args, Receive, ct).ConfigureAwait(false);
            }
            catch (IOException ex) when (!ct.IsCancellationRequested && ex is not HostApiException) { }
            ct.ThrowIfCancellationRequested();

            async ValueTask Receive(JsonObject notification, CancellationToken token)
            {
                if (notification["topics"] is JsonArray accepted)
                {
                    foreach (JsonNode? name in accepted)
                        if (name is JsonValue value && value.TryGetValue<string>(out var topic))
                            await ReadSnapshot(topic, UriOfTopic(topic), token, advance: true).ConfigureAwait(false);
                    return;
                }
                if (HostWire.String(notification, "topic") is not { } updated
                    || HostWire.String(notification, "uri") is not { } uri) return;
                if (!cursors.TryGetValue(updated, out string? after))
                {
                    await ReadSnapshot(updated, uri, token, advance: true).ConfigureAwait(false);
                    return;
                }

                string? through = null;
                bool reset = false;
                while (true)
                {
                    var query = new JsonObject { ["topic"] = updated, ["after"] = after, ["limit"] = 100 };
                    if (through is not null) query["through"] = through;
                    var page = await client.CallAsync("state.changes", query, token).ConfigureAwait(false);
                    RequireOk(page);
                    if (options.Json) WriteJson(page);
                    else if (page["changes"] is JsonArray changes)
                        foreach (JsonNode? node in changes)
                            if (node is JsonObject change)
                                Console.WriteLine(updated + "  " + HostWire.String(change, "kind") + "  " + HostWire.String(change, "reason"));
                    reset = HostWire.String(page, "status") == "reset_required";
                    after = HostWire.String(page, "nextCursor") ?? after;
                    if (reset || HostWire.Boolean(page, "hasMore") != true) break;
                    through = HostWire.String(page, "through");
                }
                cursors[updated] = after;
                await ReadSnapshot(updated, uri, token, advance: reset).ConfigureAwait(false);
            }

            async Task ReadSnapshot(string topic, string uri, CancellationToken token, bool advance)
            {
                var snapshot = await StateAsync(client, uri, token).ConfigureAwait(false);
                if (advance && HostWire.String(snapshot, "cursor") is { } cursor) cursors[topic] = cursor;
                if (options.Json) WriteJson(snapshot);
                else if (topic == "playback")
                    Console.WriteLine("playback  " + ItemName(Data(snapshot)?["item"] as JsonObject));
                else Console.WriteLine(topic + "  " + cursorText(snapshot));
            }
        }

        static string cursorText(JsonObject snapshot) => HostWire.String(snapshot, "cursor") ?? "current";
    }

    static string UriOfTopic(string topic) => HostWire.Topic(topic)?.Uri ?? throw new CliUsageException("Unknown state topic.");

    static async Task<HostApiClient> ReconnectEventsAsync(CliOptions options, CancellationToken ct)
    {
        long deadline = Environment.TickCount64 + 15_000;
        while (true)
        {
            try { return await options.ConnectOnlyAsync(agent: false, ct).ConfigureAwait(false); }
            catch (HostApiException ex) when (ex.Code == "APP_CLOSED" && Environment.TickCount64 < deadline)
            {
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
    }
}
