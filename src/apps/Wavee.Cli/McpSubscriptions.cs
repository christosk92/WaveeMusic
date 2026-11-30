using System.Text.Json.Nodes;
using System.Threading.Channels;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal sealed partial class WaveeMcp
{
    private const string SubscriptionId = "io.modelcontextprotocol/subscriptionId";
    private sealed record SubscribedUri(string Uri, HostResource Resource);

    private async ValueTask<EmptyResult> ListenAsync(RequestContext<SubscriptionsListenRequestParams> request, CancellationToken ct)
    {
        var requested = request.Params?.Notifications ?? new SubscriptionsListenNotifications();
        var requestId = request.JsonRpcRequest.Id.Id switch
        {
            long number => JsonValue.Create(number),
            string text => JsonValue.Create(text),
            _ => null,
        };

        HostApiClient client;
        try { client = await connectAgent(ct).ConfigureAwait(false); }
        catch (IOException)
        {
            await SendAsync("notifications/subscriptions/acknowledged", new JsonObject { ["notifications"] = new JsonObject() },
                request, requestId, ct).ConfigureAwait(false);
            return new EmptyResult();
        }
        await using var connection = client;

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool wantsTools = requested.ToolsListChanged == true;
        bool wantsResources = requested.ResourcesListChanged == true;
        HostScope scopes = GrantedScopes(client.Grant);
        var accepted = await AcceptResourcesAsync(client, requested.ResourceSubscriptions, scopes, ct).ConfigureAwait(false);
        var subscriptions = new ChannelEvents(lifetime);
        client.GrantsChanged += subscriptions.GrantChanged;
        var producer = accepted.Length == 0 ? Task.CompletedTask : ProduceAsync(client, accepted, subscriptions, lifetime.Token);

        try
        {
            var notifications = new JsonObject();
            if (wantsTools) notifications["toolsListChanged"] = true;
            if (wantsResources) notifications["resourcesListChanged"] = true;
            if (accepted.Length > 0)
            {
                var ack = await subscriptions.Acknowledged.Task.WaitAsync(lifetime.Token).ConfigureAwait(false);
                var allowed = ack is null ? Array.Empty<string>() : accepted
                    .Where(r => ack.Contains(r.Resource.Topic, StringComparer.Ordinal)).Select(r => r.Uri).ToArray();
                if (allowed.Length > 0) notifications["resourceSubscriptions"] = HostOperations.StringsArray(allowed);
            }

            await SendAsync("notifications/subscriptions/acknowledged", new JsonObject { ["notifications"] = notifications },
                request, requestId, lifetime.Token).ConfigureAwait(false);

            if (notifications.Count == 0) return new EmptyResult();
            while (!lifetime.IsCancellationRequested)
            {
                var available = subscriptions.Channel.Reader.WaitToReadAsync(lifetime.Token).AsTask();
                if (await Task.WhenAny(client.Completion, available).ConfigureAwait(false) == client.Completion ||
                    !await available.ConfigureAwait(false)) break;
                while (subscriptions.Channel.Reader.TryRead(out var update))
                {
                    if (update is null)
                    {
                        subscriptions.GrantReceived();
                        HostScope nextScopes = GrantedScopes(client.Grant);
                        if (wantsTools)
                            await SendAsync("notifications/tools/list_changed", new JsonObject(), request, requestId, lifetime.Token)
                                .ConfigureAwait(false);
                        if (wantsResources && HostWire.Resources.Any(resource => HostWire.CanRead(resource, scopes) != HostWire.CanRead(resource, nextScopes)))
                            await SendAsync("notifications/resources/list_changed", new JsonObject(), request, requestId, lifetime.Token)
                                .ConfigureAwait(false);
                        scopes = nextScopes;
                        continue;
                    }
                    if (update.Count == 0 && !wantsTools && !wantsResources) return new EmptyResult();
                    string? topic = HostWire.String(update, "topic");
                    HostScope current = GrantedScopes(client.Grant);
                    foreach (var subscription in accepted)
                    {
                        if (subscription.Resource.Topic != topic || !HostWire.CanRead(subscription.Resource, current)) continue;
                        if (subscription.Uri != subscription.Resource.Uri &&
                            !await AvailableAsync(client, subscription.Uri, lifetime.Token).ConfigureAwait(false)) continue;
                        await SendAsync("notifications/resources/updated", new JsonObject { ["uri"] = subscription.Uri },
                            request, requestId, lifetime.Token).ConfigureAwait(false);
                    }
                }

            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // The local client stopped draining updates. The caller can reconnect and read current state.
        }
        finally
        {
            client.GrantsChanged -= subscriptions.GrantChanged;
            await lifetime.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(false);
        }
        return new EmptyResult();
    }

    private static async Task<SubscribedUri[]> AcceptResourcesAsync(HostApiClient client, IEnumerable<string>? requested,
        HostScope scopes, CancellationToken ct)
    {
        if (requested is null) return [];
        var accepted = new List<SubscribedUri>();
        foreach (var uri in requested.Distinct(StringComparer.Ordinal).Take(32))
        {
            if (HostWire.Resource(uri) is not { } resource || !HostWire.CanRead(resource, scopes) ||
                (resource.Template && resource.Uri == uri)) continue;
            if (resource.Uri != uri && !await AvailableAsync(client, uri, ct).ConfigureAwait(false)) continue;
            accepted.Add(new(uri, resource));
        }
        return accepted.ToArray();
    }

    private static async Task<bool> AvailableAsync(HostApiClient client, string uri, CancellationToken ct)
    {
        try
        {
            var view = await client.CallAsync("state.read", new JsonObject { ["uri"] = uri }, ct).ConfigureAwait(false);
            return HostWire.String(view, "code") is null &&
                HostWire.String(view["data"] as JsonObject ?? view, "status") != "loading";
        }
        catch (Exception ex) when (ex is IOException or Wavee.Sdk.Protocol.JsonRpcException) { return false; }
    }

    private static async Task ProduceAsync(HostApiClient client, SubscribedUri[] accepted, ChannelEvents events, CancellationToken ct)
    {
        try
        {
            var topics = accepted.Select(subscription => subscription.Resource.Topic).Distinct(StringComparer.Ordinal);
            await client.ListenAsync(new JsonObject { ["topics"] = HostOperations.StringsArray(topics) },
                (message, _) =>
                {
                    if (message["topics"] is JsonArray topics)
                    {
                        var names = topics.OfType<JsonValue>().Select(topic => topic.GetValue<string>()).ToArray();
                        events.Acknowledged.TrySetResult(names);
                    }
                    else events.Publish(message);
                    return ValueTask.CompletedTask;
                }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or Wavee.Sdk.Protocol.JsonRpcException) { }
        finally
        {
            events.Acknowledged.TrySetResult(null);
            events.PublishEnd();
        }
    }

    private static Task SendAsync(string method, JsonObject args, RequestContext<SubscriptionsListenRequestParams> request,
        JsonNode? requestId, CancellationToken ct)
    {
        args["_meta"] = new JsonObject { [SubscriptionId] = requestId?.DeepClone() };
        return request.Server.SendMessageAsync(new JsonRpcNotification { Method = method, Params = args }, ct);
    }

    private sealed class ChannelEvents(CancellationTokenSource lifetime)
    {
        internal readonly Channel<JsonObject?> Channel = System.Threading.Channels.Channel.CreateBounded<JsonObject?>(
            new BoundedChannelOptions(16) { SingleReader = true });
        internal readonly TaskCompletionSource<string[]?> Acknowledged = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _grantQueued;

        internal void GrantChanged()
        {
            if (Interlocked.Exchange(ref _grantQueued, 1) == 0) Publish(null);
        }

        internal void GrantReceived() => Volatile.Write(ref _grantQueued, 0);

        internal void PublishEnd() => Publish(new JsonObject());

        internal void Publish(JsonObject? message)
        {
            if (!Channel.Writer.TryWrite(message)) _ = lifetime.CancelAsync();
        }
    }
}
