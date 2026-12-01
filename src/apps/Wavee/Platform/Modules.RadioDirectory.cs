using System.Text.Json.Serialization.Metadata;
using Wavee.Sdk;
using Wavee.Sdk.Protocol;

namespace Wavee;

public static partial class Modules
{
    const string RadioDirectoryModuleId = "wavee.radio";
    const string RadioDirectoryLogCategory = "module.wavee.radio";
    static readonly TimeSpan s_radioDirectoryTimeout = TimeSpan.FromSeconds(8);

    /// <summary>Whether the installed Radio module advertises directory support. This read never starts a module.</summary>
    public static bool RadioDirectoryAvailable => FindRadioDirectory(s_host) is not null;

    public static Task<RadioSearchResult> RadioSearchAsync(RadioSearchRequest request, CancellationToken ct)
    {
        string operationId = RadioDirectoryOperationId(request.OperationId);
        return RequestRadioDirectoryAsync(ModuleMethods.RadioSearch, request with { OperationId = operationId },
            SdkJsonContext.Default.RadioSearchRequest, SdkJsonContext.Default.RadioSearchResult, operationId,
            static error => new RadioSearchResult([], null, false, null, error), ct);
    }

    public static Task<RadioStationLookupResult> RadioStationAsync(RadioStationRequest request, CancellationToken ct)
    {
        string operationId = RadioDirectoryOperationId(request.OperationId);
        return RequestRadioDirectoryAsync(ModuleMethods.RadioStation, request with { OperationId = operationId },
            SdkJsonContext.Default.RadioStationRequest, SdkJsonContext.Default.RadioStationLookupResult, operationId,
            static error => new RadioStationLookupResult(null, false, null, error), ct);
    }

    /// <summary>Best-effort report to the directory. Tune-in does not wait on this task.</summary>
    public static Task RadioTuneAsync(RadioTuneRequest request, CancellationToken ct)
    {
        string operationId = RadioDirectoryOperationId(request.OperationId);
        return RequestRadioDirectoryAsync(ModuleMethods.RadioTune, request with { OperationId = operationId },
            SdkJsonContext.Default.RadioTuneRequest, SdkJsonContext.Default.RpcUnit, operationId,
            static _ => RpcUnit.Value, ct);
    }

    /// <summary>Read the module's current directory diagnostics snapshot.</summary>
    public static Task<DiagnosticsReport> RadioDirectoryDiagnosticsAsync(CancellationToken ct)
        => RequestRadioDirectoryAsync(ModuleMethods.Diagnostics, RpcUnit.Value, SdkJsonContext.Default.RpcUnit,
            SdkJsonContext.Default.DiagnosticsReport, RadioDirectoryOperationId(null), static _ => DiagnosticsReport.Empty, ct);

    static InstalledModule? FindRadioDirectory(ModuleHost? host)
    {
        if (host is null) return null;
        foreach (InstalledModule module in host.Installed)
            if (string.Equals(module.Id, RadioDirectoryModuleId, StringComparison.OrdinalIgnoreCase)
                && ModuleCapabilities.Declares(module.Manifest, RadioDirectory.Capability))
                return module;
        return null;
    }

    static string RadioDirectoryOperationId(string? requested)
        => (Guid.TryParse(requested, out Guid id) ? id : Guid.NewGuid()).ToString("N");

    static async Task<TResult> RequestRadioDirectoryAsync<TRequest, TResult>(string method, TRequest request,
        JsonTypeInfo<TRequest> requestInfo, JsonTypeInfo<TResult> resultInfo, string operationId,
        Func<string, TResult> failed, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ModuleHost? host = s_host;
        if (host is null || FindRadioDirectory(host) is not { } module)
            return failed(RadioDirectory.ErrorUnsupported);

        long start = Environment.TickCount64;
        try
        {
            ModuleProcess process = host.Process(module);
            if (!process.Declares(RadioDirectory.Capability)) return failed(RadioDirectory.ErrorUnsupported);

            Log.Event(WaveeLogLevel.Debug, RadioDirectoryLogCategory, "radio.directory.rpc", "Directory request",
                operationId, fields: [WaveeLogField.Of("method", method)]);
            TResult result = await process.RequestAsync(method, request, requestInfo, resultInfo,
                s_radioDirectoryTimeout, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (result is null) throw new InvalidDataException("The radio module returned no directory result.");
            return result;
        }
        catch (Exception ex)
        {
            ct.ThrowIfCancellationRequested();
            string error = ex is ModuleException { Code: ModuleErrorCode.Unsupported }
                ? RadioDirectory.ErrorUnsupported
                : RadioDirectory.ErrorUnavailable;
            WaveeLogLevel level = method == ModuleMethods.RadioTune ? WaveeLogLevel.Debug : WaveeLogLevel.Warning;
            Log.Event(level, RadioDirectoryLogCategory, "radio.directory.rpc.failed", "Directory request failed",
                operationId, Environment.TickCount64 - start, fields:
                [WaveeLogField.Of("method", method), WaveeLogField.Of("outcome", error), WaveeLogField.Of("fault", ex.GetType().Name)]);
            return failed(error);
        }
    }
}
