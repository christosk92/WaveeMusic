using System.Text.Json.Nodes;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal static partial class Program
{
    static async Task<int> InstallRuntimeAsync(CliOptions options, CancellationToken ct)
    {
        await using var client = await options.ConnectAsync(agent: false, ct).ConfigureAwait(false);
        var reply = await client.CallAsync("host.runtime_install", cancellationToken: ct).ConfigureAwait(false);
        string? operationId = HostWire.String(reply, "operationId");
        string? lastPhase = null;
        long deadline = Environment.TickCount64 + (long)TimeSpan.FromMinutes(11).TotalMilliseconds;
        while (HostWire.String(reply, "code") is null && HostWire.String(reply, "state") == "installing")
        {
            if (operationId is null)
                throw new HostApiException("OUTCOME_UNKNOWN", "Wavee did not identify the installation. Run wavee runtime status.");
            if (Environment.TickCount64 >= deadline)
                throw new HostApiException("OUTCOME_UNKNOWN", "Runtime setup is still pending. Run wavee runtime status.");

            string? phase = HostWire.String(reply, "phase");
            if (!options.Json && phase != lastPhase)
            {
                string? progress = phase switch
                {
                    "fetching_catalog" => "Checking the playback runtime catalog.",
                    "downloading" => "Downloading the playback runtime.",
                    "verifying" => "Verifying the playback runtime.",
                    "refreshing" => "Refreshing playback.",
                    _ => null,
                };
                if (progress is not null) Console.Error.WriteLine(progress);
            }
            lastPhase = phase;
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            reply = await client.CallAsync("host.runtime_status", new JsonObject { ["operationId"] = operationId }, ct)
                .ConfigureAwait(false);
        }
        return Report(reply, options.Json, RenderRuntime);
    }

    static void RenderRuntime(JsonObject reply)
    {
        string? state = HostWire.String(reply, "state");
        Console.WriteLine(state switch
        {
            "ready" => "The playback runtime is ready.",
            "required" => "Run wavee runtime install to install the playback runtime.",
            "installing" => "Playback runtime setup is in progress.",
            "restart_required" => "The runtime is verified. Run wavee host stop and wavee host start for this profile to activate it.",
            "unavailable" => "This Wavee install does not provide runtime downloads.",
            _ => "Playback runtime status is unknown.",
        });
    }
}
