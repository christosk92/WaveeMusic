using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;
using Wavee.Sdk.Protocol;

[assembly: SupportedOSPlatform("windows")]

namespace Wavee.Cli;

internal static partial class Program
{
    static async Task<int> Main(string[] argv)
    {
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, request) => { request.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        Console.OutputEncoding = new UTF8Encoding(false);
        bool json = false, mcp = false;
        try
        {
            var (options, args) = CliOptions.Read(argv);
            json = options.Json;
            if (args.Length == 0 || args is ["help"] or ["--help"] or ["-h"]) return Help(json);
            mcp = args is ["mcp"];
            if (mcp)
                return await WaveeMcp.RunAsync(ct => options.ConnectAsync(agent: true, ct: ct), stop.Token).ConfigureAwait(false);
            if (args is ["mcp", "config", .. var tail])
            {
                var parsed = new CliArguments(tail, values: ["--client"], flags: ["--absolute"]);
                parsed.Count(0, 0);
                string client = parsed.Value("--client") ?? throw new CliUsageException("Choose an agent host with --client.");
                string executable = parsed.Has("--absolute")
                    ? Path.Combine(AppContext.BaseDirectory, "wavee.exe") : "wavee";
                string configuration = HostClientConfiguration.Render(client, executable);
                if (json) WriteJson(new JsonObject { ["client"] = client, ["configuration"] = configuration });
                else Console.WriteLine(configuration);
                return 0;
            }
            if (args is ["skill"])
            {
                if (json) WriteJson(new JsonObject { ["skill"] = HostClientConfiguration.Skill });
                else Console.WriteLine(HostClientConfiguration.Skill);
                return 0;
            }
            if (args is ["api", "schema"])
            {
                WriteJson(HostOperations.Schema());
                return 0;
            }
            return await RunAsync(options, args, stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 0; }
        catch (CliUsageException exception) { return Failure("INVALID_ARGUMENTS", exception.Message, json && !mcp); }
        catch (HostApiException exception) { return Failure(exception.Code, exception.Message, json && !mcp); }
        catch (ArgumentException exception) { return Failure("INVALID_ARGUMENTS", exception.Message, json && !mcp); }
        catch (JsonRpcException exception)
        {
            return Failure("PROTOCOL_ERROR", $"Wavee returned JSON-RPC error {exception.Code}.", json && !mcp);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException
            or System.ComponentModel.Win32Exception or InvalidOperationException or JsonException)
        {
            return Failure("UNAVAILABLE", "Wavee could not complete the command. Retry after checking the host.", json && !mcp);
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    static void WriteJson(JsonNode result) => Console.WriteLine(result.ToJsonString());

    static int Failure(string code, string message, bool json)
    {
        var result = HostWire.Error(code, message);
        if (json) WriteJson(result);
        else Console.Error.WriteLine(code + "  " + message);
        return ExitCode(code);
    }

    static int ExitCode(string code) => code switch
    {
        "INVALID_ARGUMENTS" or "AMBIGUOUS_TARGET" => 2,
        "APP_CLOSED" => 3,
        "STALE_REVISION" or "STATE_CONFLICT" or "CONFLICT" or "RESET_REQUIRED" or "OUTCOME_UNKNOWN" => 4,
        "PERMISSION_DENIED" or "CLI_DISABLED" or "AGENT_DISABLED" => 5,
        "APPROVAL_REQUIRED" => 6,
        _ => 1,
    };

    static void RequireOk(JsonObject result)
    {
        if (HostWire.String(result, "code") is { } code)
            throw new HostApiException(code, HostWire.String(result, "message") ?? "Wavee refused the request.");
    }

    static int Report(JsonObject result, bool json, Action<JsonObject>? render = null)
    {
        if (json) WriteJson(result);
        string? code = HostWire.String(result, "code");
        if (code is not null)
        {
            if (!json) Console.Error.WriteLine(code + "  " + (HostWire.String(result, "message") ?? ""));
            return ExitCode(code);
        }
        if (!json)
        {
            if (render is null) Console.WriteLine("Done.");
            else render(result);
        }
        return 0;
    }
}
