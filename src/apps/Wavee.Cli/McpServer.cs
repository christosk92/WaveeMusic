using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

[SupportedOSPlatform("windows")]
internal sealed partial class WaveeMcp(Func<CancellationToken, Task<HostApiClient>> connectAgent)
{
    internal static async Task<int> RunAsync(Func<CancellationToken, Task<HostApiClient>> connectAgent, CancellationToken cancellationToken)
    {
        var adapter = new WaveeMcp(connectAgent);
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "Wavee", Version = "0.4.1" },
            ServerInstructions = "Use wavee_read to read Wavee state. Use wavee_changes with the latest cursor and " +
                "waitSeconds up to 50 to follow committed changes. Playback acts on this device. Read the current " +
                "revision before a write. Retry the same mutationId only with the same arguments.",
            ScopeRequests = false,
            Capabilities = new ServerCapabilities
            {
                Tools = new ToolsCapability { ListChanged = true },
                Resources = new ResourcesCapability { Subscribe = true, ListChanged = true },
                Extensions = new Dictionary<string, object> { [TasksExtension] = new JsonObject() },
            },
#pragma warning disable MCPEXP002
            RequestHandlers = adapter.TaskHandlers(),
#pragma warning restore MCPEXP002
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = adapter.ListToolsAsync,
                // This SDK version exposes alternate tool results through an experimental API.
#pragma warning disable MCPEXP002
                CallToolWithAlternateHandler = adapter.CallToolAsync,
#pragma warning restore MCPEXP002
                ListResourcesHandler = adapter.ListResourcesAsync,
                ListResourceTemplatesHandler = adapter.ListResourceTemplatesAsync,
                ReadResourceHandler = adapter.ReadResourceAsync,
                SubscriptionsListenHandler = adapter.ListenAsync,
            },
        };
        options.Filters.Message.OutgoingFilters.Add(next => (message, ct) =>
        {
            // Legacy clients can list and read using the SDK's initialize path. Live delivery uses modern listens.
            if (message.JsonRpcMessage is JsonRpcResponse { Result: JsonObject result } && result.ContainsKey("protocolVersion") &&
                result["capabilities"] is JsonObject capabilities)
            {
                if (capabilities["extensions"] is JsonObject extensions) extensions.Remove(TasksExtension);
                if (capabilities["tools"] is JsonObject tools) tools.Remove("listChanged");
                if (capabilities["resources"] is JsonObject resources)
                {
                    resources.Remove("subscribe");
                    resources.Remove("listChanged");
                }
            }
            return next(message, ct);
        });
        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        try { await server.RunAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        return 0;
    }

    private async ValueTask<ListToolsResult> ListToolsAsync(RequestContext<ListToolsRequestParams> request, CancellationToken ct)
    {
        try
        {
            await using var client = await connectAgent(ct).ConfigureAwait(false);
            var discovered = await client.CallAsync("host.discover", cancellationToken: ct).ConfigureAwait(false);
            var granted = new HashSet<string>(StringComparer.Ordinal);
            if (discovered["operations"] is JsonArray methods)
            {
                foreach (var node in methods)
                    if (node is JsonValue value && value.TryGetValue<string>(out var method)) granted.Add(method);
            }

            return new ListToolsResult
            {
                Tools = McpToolCatalog.Describe(granted),
                TimeToLive = TimeSpan.Zero,
                CacheScope = CacheScope.Private,
            };
        }
        catch (IOException)
        {
            return new ListToolsResult { TimeToLive = TimeSpan.Zero, CacheScope = CacheScope.Private };
        }
    }

#pragma warning disable MCPEXP002
    private async ValueTask<ResultOrAlternate<CallToolResult>> CallToolAsync(RequestContext<CallToolRequestParams> request, CancellationToken ct)
#pragma warning restore MCPEXP002
    {
        var parameters = request.Params;
        var tool = McpToolCatalog.Find(parameters?.Name);
        if (parameters is null || tool is null) throw new McpProtocolException("Unknown Wavee tool.", McpErrorCode.InvalidParams);
        if (!tool.Resolve(parameters.Arguments, out var operation, out var args, out string? invalid))
            return ToolResult(HostWire.Error("INVALID_ARGUMENTS", invalid!));

        try
        {
            await using var client = await connectAgent(ct).ConfigureAwait(false);
            var result = await client.CallAsync(operation!.Method, args, ct).ConfigureAwait(false);
            if (operation.Method == "search.resolve" && HostWire.String(result, "code") is null or "AMBIGUOUS_TARGET" &&
                (parameters.RequestState == ResolutionState || HostWire.String(result, "status") == "ambiguous"))
                result = ElicitResolution(request, result);

            if (operation.Method is "library.submit" or "rules.submit" && WantsTasks(request) &&
                HostWire.String(result, "status") == "awaiting_approval" &&
                HostWire.String(result, "operationId") is { } operationId)
                return CreateTask(operationId, result);
            if (operation.Method == "artwork.read" && HostWire.String(result, "code") is null)
                return ImageResult(result);
            return ToolResult(result);
        }
        catch (HostApiException ex)
        {
            return ToolResult(HostWire.Error(ex.Code, ex.Message));
        }
        catch (TimeoutException)
        {
            return ToolResult(HostWire.Error("TIMEOUT", "Wavee did not answer in time. Read current state before retrying a write."));
        }
        catch (IOException)
        {
            return ToolResult(HostWire.Error("APP_CLOSED", "The connection to Wavee closed."));
        }
        catch (Wavee.Sdk.Protocol.JsonRpcException)
        {
            return ToolResult(HostWire.Error("HOST_ERROR", "Wavee rejected the request."));
        }
    }

    private static CallToolResult ToolResult(JsonObject result)
    {
        string text = result.ToJsonString();
        return new CallToolResult
        {
            StructuredContent = AsElement(text),
            Content = [new TextContentBlock { Text = text }],
            IsError = HostWire.String(result, "code") is not null,
        };
    }

    /// <summary>The artwork travels once, as an image block; the structured result keeps only its type and size.</summary>
    private static CallToolResult ImageResult(JsonObject result)
    {
        string mimeType = HostWire.String(result, "mimeType")!;
        string text = new JsonObject { ["mimeType"] = mimeType, ["bytes"] = HostWire.Integer(result, "bytes") }.ToJsonString();
        return new CallToolResult
        {
            StructuredContent = AsElement(text),
            Content =
            [
                new ImageContentBlock { Data = Encoding.UTF8.GetBytes(HostWire.String(result, "data")!), MimeType = mimeType },
                new TextContentBlock { Text = text },
            ],
        };
    }

    internal static JsonElement AsElement(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private async ValueTask<ListResourcesResult> ListResourcesAsync(RequestContext<ListResourcesRequestParams> request, CancellationToken ct)
    {
        try
        {
            await using var client = await connectAgent(ct).ConfigureAwait(false);
            HostScope scopes = GrantedScopes(client.Grant);
            return new ListResourcesResult
            {
                Resources = HostWire.Resources.Where(resource => !resource.Template && HostWire.CanRead(resource, scopes))
                    .Select(resource => new Resource
                    {
                        Uri = resource.Uri,
                        Name = resource.Name,
                        MimeType = "application/json",
                    }).ToList(),
                TimeToLive = TimeSpan.Zero,
                CacheScope = CacheScope.Private,
            };
        }
        catch (IOException) { }

        return new ListResourcesResult { TimeToLive = TimeSpan.Zero, CacheScope = CacheScope.Private };
    }

    private async ValueTask<ListResourceTemplatesResult> ListResourceTemplatesAsync(
        RequestContext<ListResourceTemplatesRequestParams> request, CancellationToken ct)
    {
        try
        {
            await using var client = await connectAgent(ct).ConfigureAwait(false);
            HostScope scopes = GrantedScopes(client.Grant);
            return new ListResourceTemplatesResult
            {
                ResourceTemplates = HostWire.Resources.Where(resource =>
                    (resource.Template || resource.Topic == "rules") && HostWire.CanRead(resource, scopes))
                    .Select(resource => new ResourceTemplate
                    {
                        UriTemplate = resource.Uri + "/{id}",
                        Name = resource.Name + " by ID",
                        MimeType = "application/json",
                    }).ToList(),
                TimeToLive = TimeSpan.Zero,
                CacheScope = CacheScope.Private,
            };
        }
        catch (IOException)
        {
            return new ListResourceTemplatesResult { TimeToLive = TimeSpan.Zero, CacheScope = CacheScope.Private };
        }
    }

    private async ValueTask<ReadResourceResult> ReadResourceAsync(RequestContext<ReadResourceRequestParams> request, CancellationToken ct)
    {
        string? uri = request.Params?.Uri;
        if (uri is null || HostWire.Resource(uri) is not { } resource || (resource.Template && resource.Uri == uri))
            throw new McpProtocolException("Unknown Wavee resource.", McpErrorCode.InvalidParams);

        try
        {
            await using var client = await connectAgent(ct).ConfigureAwait(false);
            var result = await client.CallAsync("state.read", new JsonObject { ["uri"] = uri }, ct).ConfigureAwait(false);
            if (HostWire.String(result, "code") is not null)
                throw new McpProtocolException("This Wavee resource is unavailable to the client.", McpErrorCode.InvalidParams);
            return new ReadResourceResult
            {
                Contents = [new TextResourceContents { Uri = uri, MimeType = "application/json", Text = result.ToJsonString() }],
                TimeToLive = TimeSpan.Zero,
                CacheScope = CacheScope.Private,
            };
        }
        catch (IOException)
        {
            throw new McpProtocolException("The Wavee host is closed or unreachable.", McpErrorCode.InternalError);
        }
    }

    private static HostScope GrantedScopes(JsonObject grant) =>
        HostScopes.TryParse(grant["scopes"] as JsonArray, out var scopes) ? scopes : HostScope.None;
}
