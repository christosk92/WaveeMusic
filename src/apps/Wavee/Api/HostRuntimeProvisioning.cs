using System.Text.Json.Nodes;

namespace Wavee;

/// <summary>Runs the installed CLI's explicit trusted runtime setup without tying the install to a pipe request.</summary>
internal static class HostRuntimeProvisioning
{
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(10);
    private static readonly Completion Timeout = new("required", "RUNTIME_INSTALL_TIMEOUT", "Runtime installation reached its time limit.");
    private static readonly Completion Restart = new("restart_required");
    private static readonly Completion Ready = new("ready");
    private static Job? s_job; // accessed on the host writer

    internal static string State()
    {
        var facts = Setup.Runtime.Status.Peek();
        if (s_job is { } job)
        {
            if (job.Result is null) return job.Verified is not null && job.Expired ? "restart_required" : "installing";
            if (job.Result == Restart && ReferenceEquals(facts, job.Verified)) return "restart_required";
        }

        if (facts.IsReady) return "ready";
        if (Setup.Runtime.ProvisioningInProgress) return "installing";
        return Setup.Runtime.Host is { FetchCatalog: not null, Install: not null } ? "required" : "unavailable";
    }

    internal static JsonObject Status(string? operationId)
    {
        if (operationId is not null)
            return s_job is { } matching && matching.Id == operationId ? Describe(matching)
                : HostApiError.Create("OUTCOME_UNKNOWN", "This runtime installation is no longer tracked. Read the current runtime status.");
        string state = State();
        if (s_job is { } job && (job.Result is null || job.Result.State == state)) return Describe(job);
        return new JsonObject { ["state"] = state, ["restartRequired"] = state == "restart_required" };
    }

    internal static JsonObject Start(CancellationToken hostLifetime)
    {
        if (s_job is { Result: null } current) return Describe(current);
        var state = State();
        if (state is "ready" or "restart_required") return Status(null);
        if (Setup.Runtime.Host is not { FetchCatalog: not null, Install: not null } host)
            return HostApiError.Create("NOT_AVAILABLE", "This Wavee install does not provide runtime downloads.");
        if (hostLifetime.IsCancellationRequested)
            return HostApiError.Create("APP_CLOSED", "Wavee is shutting down.");
        if (Setup.Runtime.TryBeginProvisioning() is not { } lease)
            return HostApiError.Create("RUNTIME_BUSY", "Runtime setup is already in progress in Wavee.");

        var job = new Job();
        s_job = job;
        _ = Task.Run(() => InstallAsync(host, job, lease, hostLifetime));
        return Describe(job);
    }

    private static async Task InstallAsync(Setup.RuntimeHost host, Job job, Setup.Runtime.ProvisioningLease lease,
        CancellationToken hostLifetime)
    {
        using (lease)
        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(hostLifetime))
        {
            budget.CancelAfter(Budget);
            Completion result;
            Setup.RuntimeFacts? verified = null;
            try
            {
                var answer = await host.FetchCatalog!(budget.Token).ConfigureAwait(false);
                budget.Token.ThrowIfCancellationRequested();
                if (answer is not { } catalog)
                    result = new("required", "RUNTIME_CATALOG_UNAVAILABLE", "Wavee could not load its runtime catalog.");
                else if (catalog.Best is not { } pack)
                    result = new("required", "RUNTIME_PACK_UNAVAILABLE", catalog.AnyForOtherArch
                        ? "The runtime catalog has no pack for this Windows architecture."
                        : "The runtime catalog has no compatible pack.");
                else
                {
                    job.Report("downloading", new Setup.RuntimeProgress(0, pack.SizeBytes, false));
                    var verdict = await host.Install!(pack, false, job.Report, budget.Token).ConfigureAwait(false);
                    if (verdict.NeedsUntrustedConfirmation)
                        result = new("required", "RUNTIME_UNTRUSTED", "Wavee could not establish trust in the catalog runtime.");
                    else if (!verdict.Ok)
                        result = budget.IsCancellationRequested ? Timeout
                            : new("required", "RUNTIME_VERIFY_FAILED", "Wavee could not verify and install the catalog runtime.");
                    else
                    {
                        verified = verdict.Facts;
                        await HostRuntime.OnWriterAsync(() =>
                        {
                            Setup.Runtime.Status.Value = verdict.Facts;
                            job.Verified = verdict.Facts;
                            return true;
                        }, hostLifetime).ConfigureAwait(false);

                        result = Restart;
                        if (host.RefreshAfterSuccess is { } refresh && !budget.IsCancellationRequested)
                        {
                            job.Report("refreshing", default);
                            await refresh().ConfigureAwait(false);
                            if (!budget.IsCancellationRequested)
                                result = await HostRuntime.OnWriterAsync(() => Setup.Runtime.Status.Peek().IsReady ? Ready : Restart,
                                    hostLifetime).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (budget.IsCancellationRequested)
            {
                result = verified is null ? Timeout : Restart;
            }
            catch (Exception ex)
            {
                Log.Event(WaveeLogLevel.Warning, "host-api", "runtime.install.failed", "Runtime installation step failed",
                    null, -1, null, WaveeLogField.Of("error", ex.GetType().Name));
                result = verified is null
                    ? new("required", "RUNTIME_INSTALL_FAILED", "Wavee could not complete runtime installation.")
                    : Restart;
            }

            if (hostLifetime.IsCancellationRequested) return;
            try
            {
                await HostRuntime.OnWriterAsync(() =>
                {
                    if (result == Restart) job.Verified = Setup.Runtime.Status.Peek();
                    job.Result = result;
                    lease.Dispose();
                    return true;
                }, hostLifetime).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (hostLifetime.IsCancellationRequested) { }
        }
    }

    private static JsonObject Describe(Job job)
    {
        var result = job.Result ?? (job.Expired ? job.Verified is null ? Timeout : Restart : null);
        var step = job.Step;
        var output = new JsonObject
        {
            ["operationId"] = job.Id,
            ["state"] = result?.State ?? "installing",
            ["phase"] = step.Name,
            ["receivedBytes"] = step.Progress.Received,
            ["totalBytes"] = step.Progress.Total,
            ["verified"] = job.Verified is not null,
            ["restartRequired"] = result == Restart,
        };
        if (result is { Code: { } code })
        {
            output["code"] = code;
            output["message"] = result.Message;
        }
        return output;
    }

    private sealed record Completion(string State, string? Code = null, string? Message = null);
    private sealed record Step(string Name, Setup.RuntimeProgress Progress);

    private sealed class Job
    {
        private readonly long _deadline = Environment.TickCount64 + (long)Budget.TotalMilliseconds;
        private Step _step = new("fetching_catalog", default);

        internal readonly string Id = Guid.NewGuid().ToString("N");
        internal Setup.RuntimeFacts? Verified;
        internal Completion? Result;
        internal Step Step => Volatile.Read(ref _step);
        internal bool Expired => Environment.TickCount64 >= _deadline;

        internal void Report(Setup.RuntimeProgress progress) =>
            Report(progress.Verifying ? "verifying" : "downloading", progress);

        internal void Report(string step, Setup.RuntimeProgress progress) => Volatile.Write(ref _step, new Step(step, progress));
    }
}
