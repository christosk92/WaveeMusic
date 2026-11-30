using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal static partial class Program
{
    static readonly (string Syntax, string Method, string Summary)[] Commands =
    [
        ("status", "host.status", "Read playback, output, upcoming queue and host mode."),
        ("play <link-or-name-or-handle> [--first]", "playback.play", "Play a Spotify link, named result or entity handle."),
        ("pause", "playback.pause", "Pause playback on this PC."),
        ("resume", "playback.resume", "Resume playback on this PC."),
        ("next", "playback.skip", "Skip to the next item."),
        ("prev", "playback.previous", "Go to the previous item."),
        ("seek <position>", "playback.seek", "Seek to seconds, m:ss or h:mm:ss."),
        ("shuffle <on|off>", "playback.set_shuffle", "Set shuffle."),
        ("repeat <off|context|track>", "playback.set_repeat", "Set repeat mode."),
        ("volume <0-100>", "playback.set_volume", "Set volume in percent."),
        ("sleep <15m|30m|45m|60m|end|off>", "playback.set_sleep_timer", "Set or cancel the sleep timer."),
        ("queue [list] [--limit N] [--cursor CURSOR]", "state.read", "Read upcoming queue entries."),
        ("queue add <track-handle...> [--skip-already-upcoming]", "queue.append", "Append an ordered batch of tracks."),
        ("queue add --local --minutes N", "queue.append", "Queue playable local tracks up to a duration."),
        ("queue move <entry> [--before ENTRY]", "queue.move", "Move an upcoming entry inside its section."),
        ("queue rm <entry>", "queue.remove", "Remove an upcoming entry."),
        ("search resolve <text> [--limit N] [--cursor CURSOR]", "search.resolve", "Resolve a name or shortcut to ranked candidates."),
        ("search tracks [text] [--source SOURCE|--local] [--sort SORT] [--min-duration D] [--max-duration D] [--artist TEXT] [--album TEXT] [--min-year Y] [--max-year Y] [--limit N] [--cursor CURSOR]", "search.tracks", "Search tracks with metadata and duration filters."),
        ("search playlists [text] [--source SOURCE] [--sort SORT] [--limit N] [--cursor CURSOR]", "search.playlists", "Search playlists."),
        ("search folders [text] [--sort SORT] [--limit N] [--cursor CURSOR]", "search.folders", "Search library folders."),
        ("events --follow [--topic TOPICS]", "state.listen", "Read current snapshots and follow committed changes."),
        ("library preview create-folder|create-playlist <name> [--parent HANDLE]", "library.preview", "Preview a folder or private playlist creation."),
        ("library preview file-playlists <handles...> --parent HANDLE", "library.preview", "Preview filing playlists under a selected folder."),
        ("library preview add-playlist-items|remove-playlist-items <playlist> <handles-or-rows...>", "library.preview", "Preview a membership edit against a playlist head."),
        ("library preview save-tracks|unsave-tracks <handles...>", "library.preview", "Preview a Liked Songs edit."),
        ("library submit <preview-id> [--mutation-id ID]", "library.submit", "Request local approval for a library edit."),
        ("rules list | rules show <id>", "state.read", "Read committed rules and operation state."),
        ("rules preview group-tracks [--group-by GROUP] [--genre-only|--all-filters] [--folder HANDLE|--name NAME] [--mode once|continuous]", "rules.preview", "Preview a Liked Songs organizer."),
        ("rules preview maintain-queue --below-minutes N --fill-to-minutes N", "rules.preview", "Preview one listening-session queue rule."),
        ("rules repair <rule-id> <target-id> <refile|rebind|replace|adopt_filters|include_again> [--replacement HANDLE]", "rules.repair_preview", "Preview a repair or coverage change."),
        ("rules submit <preview-id> [--mutation-id ID]", "rules.submit", "Request local approval for a rule."),
        ("rules pause|resume|stop|reconcile <id> [--expected-revision REVISION] [--mutation-id ID]", "rules.pause", "Control an approved rule."),
        ("approvals list", "approvals.list", "Read proposed changes waiting for an operator."),
        ("approve <id> | reject <id>", "approvals.approve", "Decide an exact reviewed revision in an interactive console."),
        ("setup", "", "Report setup status and next commands."),
        ("runtime install", "host.runtime_install", "Install the trusted playback runtime for this device."),
        ("runtime status", "host.runtime_status", "Read playback runtime readiness and installation progress."),
        ("host start", "", "Start the headless host."),
        ("host status", "host.status", "Read host mode and sign-in state."),
        ("host stop", "host.quit", "Stop the host."),
        ("host autostart [on|off]", "host.autostart", "Read or set whether Wavee starts at sign-in."),
        ("open [wavee://state/...]", "host.open", "Show the desktop app, handing off a headless host."),
        ("login [--browser]", "auth.login", "Sign in using a device code or browser."),
        ("logout", "auth.logout", "Sign out of the host profile."),
        ("clients list", "clients.list", "List paired clients."),
        ("clients add <name> --scopes LIST", "clients.add", "Pair an app and print its token once."),
        ("clients revoke <id>", "clients.revoke", "Revoke a paired client."),
        ("mcp", "", "Serve the agent adapter over standard input and output."),
        ("mcp config --client <name> [--absolute]", "", "Print configuration for an agent host."),
        ("skill", "", "Print the Agent Skill."),
        ("api schema", "", "Print the generated OpenRPC document."),
        ("help", "", "List CLI commands and their arguments."),
    ];

    static int Help(bool json)
    {
        if (!json)
        {
            Console.WriteLine("wavee [--json] [--profile DIR] <command>");
            Console.WriteLine();
            foreach (var (syntax, _, summary) in Commands)
            {
                Console.WriteLine("  " + syntax);
                Console.WriteLine("    " + summary);
            }
            return 0;
        }
        var commands = new JsonArray();
        foreach (var (syntax, method, summary) in Commands)
        {
            var command = new JsonObject { ["syntax"] = syntax, ["summary"] = summary };
            if (HostOperations.Find(method) is { } operation)
            {
                command["method"] = method;
                var args = new JsonObject();
                foreach (HostArgument argument in operation.Arguments)
                    args[argument.Name] = HostOperations.ArgumentSchema(argument);
                command["hostArguments"] = args;
            }
            commands.Add((JsonNode)command);
        }
        WriteJson(new JsonObject { ["globalOptions"] = HostOperations.StringsArray(["--json", "--profile DIR"]), ["commands"] = commands });
        return 0;
    }

    static async Task<int> SetupAsync(CliOptions options, CancellationToken ct)
    {
        bool installed = options.InstalledHost is not null;
        JsonObject? status = null;
        if (installed)
        {
            try
            {
                await using var client = await options.ConnectOnlyAsync(agent: false, ct).ConfigureAwait(false);
                status = await client.CallAsync("host.status", cancellationToken: ct).ConfigureAwait(false);
                RequireOk(status);
            }
            catch (HostApiException ex) when (ex.Code == "APP_CLOSED") { }
        }
        string host = installed ? HostWire.String(status, "mode") ?? "not_running" : "not_installed";
        bool signedIn = HostWire.Boolean(status, "signedIn") == true;
        string state = HostWire.String(status, "accountState") ?? "unknown";
        string[] agents = InstalledAgents().ToArray();
        var next = new List<string>();
        if (!installed) next.Add("winget install --id cproducts.Wavee.Cli --exact");
        if (host == "not_running") next.Add("wavee host start");
        if (!signedIn && installed && (host == "not_running" || state == "sign_in_required")) next.Add("wavee login");
        string playbackRuntime = HostWire.String(status, "playbackRuntime") ?? "unknown";
        if (playbackRuntime == "required") next.Add("wavee runtime install");
        if (playbackRuntime == "restart_required")
        {
            next.Add("wavee host stop");
            next.Add("wavee host start");
        }
        foreach (string agent in agents) next.Add("wavee mcp config --client " + agent);
        var report = new JsonObject
        {
            ["host"] = host, ["signedIn"] = signedIn, ["accountState"] = state, ["output"] = "default", ["playbackRuntime"] = playbackRuntime,
            ["agents"] = HostOperations.StringsArray(agents), ["next"] = HostOperations.StringsArray(next),
        };
        return Report(report, options.Json, _ =>
        {
            Console.WriteLine("Host " + host.Replace('_', ' '));
            Console.WriteLine("Account " + state.Replace('_', ' '));
            Console.WriteLine("Playback runtime " + playbackRuntime.Replace('_', ' '));
            foreach (string command in next) Console.WriteLine(command);
        });
    }

    static IEnumerable<string> InstalledAgents()
    {
        if (CommandOnPath("claude.exe", "claude.cmd")) yield return "claude-code";
        if (CommandOnPath("code.exe", "code.cmd")) yield return "vscode";
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string root = Path.Combine(local, "AnthropicClaude");
        if (Directory.Exists(root) || File.Exists(Path.Combine(local, "Programs", "Claude", "Claude.exe")) ||
            IsPackagedClaudeInstalled())
            yield return "claude-desktop";

        static bool CommandOnPath(string exe, string command)
        {
            // This is ordinary PATH lookup. No workspace or shell startup files are evaluated.
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            return path.Split(Path.PathSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim('"'))
                .Any(part => File.Exists(Path.Combine(part, exe)) || File.Exists(Path.Combine(part, command)));
        }
    }

    static bool IsPackagedClaudeInstalled()
    {
        const int insufficientBuffer = 122;
        uint count = 0;
        uint length = 0;
        return GetPackagesByPackageFamily("Claude_pzs8sxrjxfjjc", ref count, 0, ref length, 0) == insufficientBuffer &&
            count > 0;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetPackagesByPackageFamily(string family, ref uint count, nint names, ref uint length, nint buffer);

    static async Task<int> LoginAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        var parsed = new CliArguments(tail, flags: ["--browser"]);
        parsed.Count(0, 0);
        bool browser = parsed.Has("--browser");
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var result = await client.CallAsync("auth.login", new JsonObject { ["browser"] = browser }, ct).ConfigureAwait(false);
        string? lastResult = null, lastChallenge = null;
        bool reportedConnect = false;
        long deadline = Environment.TickCount64 + 11 * 60_000;
        while (true)
        {
            if (HostWire.String(result, "code") is not null) return Report(result, options.Json);
            string? accountState = HostWire.String(result, "accountState");
            bool ready = HostWire.Boolean(result, "online") ?? accountState == "signed_in";
            string fingerprint = result.ToJsonString();
            if (options.Json && fingerprint != lastResult)
            {
                Console.WriteLine(fingerprint);
                lastResult = fingerprint;
            }
            if (ready)
            {
                if (!options.Json)
                {
                    string? device = HostWire.String(result, "deviceName");
                    Console.WriteLine(device is null ? "Signed in." : "Signed in. Connect device " + device);
                }
                return 0;
            }

            string? userCode = HostWire.String(result, "userCode");
            string? verify = HostWire.String(result, "verificationUri");
            string? browserUrl = HostWire.String(result, "browserUrl");
            string? challenge = browser ? browserUrl : userCode;
            if (!options.Json && challenge is not null && challenge != lastChallenge)
            {
                if (browser)
                {
                    string prompt = HostWire.Boolean(result, "browserOpened") == false
                        ? "Open this link on this PC to complete sign-in: "
                        : "Complete sign-in in the browser at ";
                    Console.WriteLine(prompt + browserUrl);
                }
                else Console.WriteLine($"Open {verify} and enter {userCode}. Waiting for sign-in.");
                lastChallenge = challenge;
            }
            if (!options.Json && !reportedConnect && (HostWire.Boolean(result, "authorizationReceived") == true ||
                accountState is "connecting" or "reconnecting"))
            {
                Console.WriteLine("Waiting for Wavee to connect to Spotify.");
                reportedConnect = true;
            }

            string? stage = HostWire.String(result, browser ? "browserStage" : "deviceCodeStage");
            if (accountState is not ("connecting" or "reconnecting") && stage is ("failed" or "denied" or "expired"))
                return Failure("SIGN_IN_FAILED", "Wavee could not sign in. Start a new sign-in to retry.", options.Json);
            if (Environment.TickCount64 >= deadline)
                return Failure("SIGN_IN_TIMEOUT", "Wavee is still waiting for sign-in.", options.Json);
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            result = await client.CallAsync("auth.status", cancellationToken: ct).ConfigureAwait(false);
        }
    }

    static async Task<int> ClientsAsync(CliOptions options, string[] tail, CancellationToken ct)
    {
        if (tail is ["list"]) return await InvokeAsync(options, "clients.list", new JsonObject(), ct, RenderClients).ConfigureAwait(false);
        if (tail is ["revoke", var id])
            return await InvokeAsync(options, "clients.revoke", new JsonObject { ["id"] = id }, ct).ConfigureAwait(false);
        if (tail.Length == 0 || tail[0] != "add")
            throw new CliUsageException("Choose clients list, add or revoke.");
        var parsed = new CliArguments(tail.Skip(1), ["--scopes"]);
        parsed.Count(1, 1);
        string[] scopes = parsed.Value("--scopes")?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).ToArray() ?? [];
        var scopeList = HostOperations.StringsArray(scopes);
        if (scopes.Length == 0 || !HostScopes.TryParse(scopeList, out var chosen) || (chosen & HostScopes.Pairable) != chosen)
            throw new CliUsageException("Choose valid scopes from wavee api schema.");
        if (Console.IsInputRedirected)
            return Failure("PERMISSION_DENIED", "Pairing requires an interactive console.", options.Json);
        Console.Error.Write($"Pair {parsed.Positionals[0]} with {string.Join(", ", scopes)}? [y/N] ");
        if (Console.ReadLine()?.Trim() is not ("y" or "Y" or "yes" or "Yes"))
            return Failure("PERMISSION_DENIED", "Pairing was cancelled.", options.Json);

        var args = new JsonObject { ["name"] = parsed.Positionals[0], ["scopes"] = scopeList, ["interactive"] = true };
        return await InvokeAsync(options, "clients.add", args, ct, result =>
            Console.WriteLine(HostWire.String(result, "token") ?? "")).ConfigureAwait(false);
    }

    static void RenderClients(JsonObject result)
    {
        if (result["clients"] is not JsonArray { Count: > 0 } clients) { Console.WriteLine("No paired clients."); return; }
        foreach (JsonNode? node in clients)
        {
            if (node is not JsonObject client) continue;
            Console.WriteLine(HostWire.String(client, "name") + "  " + HostWire.String(client, "id")
                + "  " + client["scopes"]?.ToJsonString());
        }
    }
}
