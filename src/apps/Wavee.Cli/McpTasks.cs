using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

// The pinned SDK marks custom extension methods and alternate tool results experimental.
#pragma warning disable MCPEXP002

internal sealed partial class WaveeMcp
{
    private const string TasksExtension = "io.modelcontextprotocol/tasks";
    private const string ProtocolVersion = "2026-07-28";
    private const int MaxCancelledObservers = 128;

    private readonly ConcurrentDictionary<string, byte> _cancelledObservers = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _cancellationOrder = new();

    private IList<McpServerRequestHandler> TaskHandlers() =>
    [
        new() { Method = "tasks/get", Handler = GetTaskAsync },
        new() { Method = "tasks/update", Handler = UpdateTaskAsync },
        new() { Method = "tasks/cancel", Handler = CancelTaskAsync },
    ];

    private static bool WantsTasks(RequestContext<CallToolRequestParams> request) =>
        IsModern(request.Server, request.JsonRpcRequest.Params as JsonObject) &&
        (request.Server.ClientCapabilities?.Extensions?.ContainsKey(TasksExtension) == true ||
         HasTaskMetadata(request.JsonRpcRequest.Params as JsonObject));

    private static bool HasTaskMetadata(JsonObject? parameters) =>
        parameters?["_meta"] is JsonObject metadata &&
        metadata["io.modelcontextprotocol/clientCapabilities"] is JsonObject capabilities &&
        capabilities["extensions"] is JsonObject extensions && extensions.ContainsKey(TasksExtension);

    private static bool IsModern(McpServer server, JsonObject? arguments)
    {
        string? version = HostWire.String(arguments?["_meta"] as JsonObject, "io.modelcontextprotocol/protocolVersion") ??
            server.NegotiatedProtocolVersion;
        return version is not null && string.CompareOrdinal(version, ProtocolVersion) >= 0;
    }

    private static ResultOrAlternate<CallToolResult> CreateTask(string operationId, JsonObject operation)
    {
        DateTimeOffset created = TaskTime(operation, "createdAt", DateTimeOffset.UtcNow);
        var task = new CreateTaskResult
        {
            TaskId = operationId,
            Status = McpTaskStatus.Working,
            StatusMessage = "Waiting for approval in Wavee",
            CreatedAt = created,
            LastUpdatedAt = TaskTime(operation, "updatedAt", created),
            PollIntervalMs = 1000,
        };
        return ResultOrAlternate<CallToolResult>.FromAlternate(task, McpTasksJsonContext.Default.CreateTaskResult);
    }

    private async ValueTask<JsonNode?> GetTaskAsync(RequestContext<JsonNode?> request, CancellationToken ct)
    {
        var (id, operation) = await LoadTaskAsync(request, ct).ConfigureAwait(false);
        string? status = HostWire.String(operation, "status");
        DateTimeOffset created = TaskTime(operation, "createdAt", DateTimeOffset.UnixEpoch);
        DateTimeOffset updated = TaskTime(operation, "updatedAt", created);
        GetTaskResult view;
        if (_cancelledObservers.ContainsKey(id))
        {
            view = new CancelledTaskResult
            {
                TaskId = id, CreatedAt = created, LastUpdatedAt = updated,
                StatusMessage = "Task observation cancelled",
            };
        }
        else if (Finished(operation))
        {
            if (status is "rejected" or "expired" or "failed" or "needs_attention" or "cancelled" or "revoked")
            {
                operation = (JsonObject)operation.DeepClone();
                operation["code"] ??= status.ToUpperInvariant();
                operation["message"] ??= "The Wavee operation needs attention.";
            }
            view = new CompletedTaskResult
            {
                TaskId = id, CreatedAt = created, LastUpdatedAt = updated,
                Result = JsonSerializer.SerializeToElement(ToolResult(operation), McpJsonUtilities.ProtocolOptions.GetTypeInfo<CallToolResult>()),
            };
        }
        else
        {
            view = new WorkingTaskResult
            {
                TaskId = id, CreatedAt = created, LastUpdatedAt = updated, PollIntervalMs = 1000,
                StatusMessage = status == "awaiting_approval" ? "Waiting for approval in Wavee" : "Wavee is processing this operation",
            };
        }
        return JsonSerializer.SerializeToNode(view, McpTasksJsonContext.Default.GetTaskResult);
    }

    private async ValueTask<JsonNode?> CancelTaskAsync(RequestContext<JsonNode?> request, CancellationToken ct)
    {
        var (id, operation) = await LoadTaskAsync(request, ct).ConfigureAwait(false);
        if (!Finished(operation) && _cancelledObservers.TryAdd(id, 0))
        {
            _cancellationOrder.Enqueue(id);
            while (_cancelledObservers.Count > MaxCancelledObservers && _cancellationOrder.TryDequeue(out string? old))
                _cancelledObservers.TryRemove(old, out _);
        }
        // A task is an observer of the local approval/job, which remains under the operator's control.
        return JsonSerializer.SerializeToNode(new CancelTaskResult(), McpTasksJsonContext.Default.CancelTaskResult);
    }

    private async ValueTask<JsonNode?> UpdateTaskAsync(RequestContext<JsonNode?> request, CancellationToken ct)
    {
        _ = await LoadTaskAsync(request, ct).ConfigureAwait(false);
        // No model-supplied input can approve the local operation.
        return JsonSerializer.SerializeToNode(new UpdateTaskResult(), McpTasksJsonContext.Default.UpdateTaskResult);
    }

    private async ValueTask<(string Id, JsonObject Operation)> LoadTaskAsync(RequestContext<JsonNode?> request, CancellationToken ct)
    {
        if (!IsModern(request.Server, request.JsonRpcRequest.Params as JsonObject))
            throw new McpProtocolException("Tasks require MCP 2026-07-28.", McpErrorCode.MethodNotFound);
        if (request.Server.ClientCapabilities?.Extensions?.ContainsKey(TasksExtension) != true &&
            !HasTaskMetadata(request.JsonRpcRequest.Params as JsonObject))
            throw new McpProtocolException("The request must enable the MCP Tasks extension.", McpErrorCode.InvalidParams);
        if (HostWire.String(request.Params as JsonObject, "taskId") is not { Length: > 0 and <= 128 } id ||
            !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new McpProtocolException("Supply a Wavee task ID.", McpErrorCode.InvalidParams);

        try
        {
            await using var client = await connectAgent(ct).ConfigureAwait(false);
            var view = await client.CallAsync("state.read", new JsonObject { ["uri"] = HostWire.OperationsUri + "/" + id }, ct)
                .ConfigureAwait(false);
            if (HostWire.String(view, "code") is not null)
                throw new McpProtocolException("Unknown Wavee task.", McpErrorCode.InvalidParams);
            return (id, view["data"] as JsonObject ?? view);
        }
        catch (IOException)
        {
            throw new McpProtocolException("The Wavee host is closed or unreachable.", McpErrorCode.InternalError);
        }
    }

    private static bool Finished(JsonObject operation) => HostWire.Boolean(operation, "terminal") == true ||
        HostWire.String(operation, "status") is "applied" or "completed" or "installed" or "rejected" or "cancelled" or "expired" or "failed" or "needs_attention";

    private static DateTimeOffset TaskTime(JsonObject operation, string field, DateTimeOffset fallback) =>
        DateTimeOffset.TryParse(HostWire.String(operation, field), out var date) ? date : fallback;
}


#pragma warning restore MCPEXP002
