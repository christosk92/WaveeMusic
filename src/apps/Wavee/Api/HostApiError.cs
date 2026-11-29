using System.Text.Json.Nodes;

namespace Wavee;

internal static class HostApiError
{
    internal static JsonObject Create(string code, string message, string? retry = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (retry is not null) error["retry"] = retry;
        return error;
    }
}
