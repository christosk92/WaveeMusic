using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal sealed partial class WaveeMcp
{
    private const string ResolutionInput = "wavee_target";
    private const string ResolutionState = "wavee-choose-target";

    private static JsonObject ElicitResolution(RequestContext<CallToolRequestParams> request, JsonObject result)
    {
        bool retry = request.Params?.RequestState == ResolutionState;
        if (result["items"] is not JsonArray rows)
            return retry ? HostWire.Error("STALE_RESULT", "The chosen Wavee result is no longer available. Search again.") : result;
        var options = new List<ElicitRequestParams.EnumSchemaOption>();
        foreach (var row in rows.OfType<JsonObject>().Take(20))
        {
            if (HostWire.String(row, "handle") is not { } handle) continue;
            string name = HostWire.String(row, "title") ?? HostWire.String(row, "kind") ?? "Result";
            string source = HostWire.String(row, "source") ?? "Wavee";
            options.Add(new ElicitRequestParams.EnumSchemaOption
            {
                Const = handle,
                Title = $"{options.Count + 1}. {name} ({source})",
            });
        }

        if (retry)
        {
            if (request.Params?.InputResponses?.TryGetValue(ResolutionInput, out var response) != true || response is null)
                return HostWire.Error("INVALID_ARGUMENTS", "The Wavee result selection is missing.");
            ElicitResult? answer;
            try { answer = response.Deserialize(InputResponse.ElicitResultJsonTypeInfo); }
            catch (JsonException) { return HostWire.Error("INVALID_ARGUMENTS", "The Wavee result selection is invalid."); }
            if (answer is not { IsAccepted: true })
                return HostWire.Error("CANCELLED", "The listener did not choose a Wavee result.");
            if (answer.Content?.TryGetValue("handle", out var value) != true || value.ValueKind != JsonValueKind.String ||
                value.GetString() is not { } selected || !options.Any(option => option.Const == selected))
                return HostWire.Error("STALE_RESULT", "The chosen Wavee result is no longer available. Search again.");

            var picked = rows.OfType<JsonObject>().First(row => HostWire.String(row, "handle") == selected);
            result["items"] = new JsonArray(picked.DeepClone());
            result["handle"] = selected;
            result["status"] = "resolved";
            result.Remove("code");
            result.Remove("message");
            return result;
        }

        if (options.Count == 0 || !request.Server.IsMrtrSupported || request.Server.ClientCapabilities?.Elicitation?.Form is null) return result;
        throw new InputRequiredException(
            inputRequests: new Dictionary<string, InputRequest>
            {
                [ResolutionInput] = InputRequest.ForElicitation(new ElicitRequestParams
                {
                    Message = "Choose the Wavee result you meant.",
                    RequestedSchema = new ElicitRequestParams.RequestSchema
                    {
                        Required = ["handle"],
                        Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>
                        {
                            ["handle"] = new ElicitRequestParams.TitledSingleSelectEnumSchema { Title = "Result", OneOf = options },
                        },
                    },
                }),
            },
            requestState: ResolutionState);
    }
}
