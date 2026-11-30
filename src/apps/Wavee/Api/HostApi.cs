using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Wavee.Sdk.Host;
using Wavee.Sdk.Protocol;

namespace Wavee;

/// <summary>Local Host API listener. Pipe I/O lives on workers and all grants and operation dispatch use the writer.</summary>
internal sealed class HostApi : IDisposable
{
    internal static bool IsAutomationMethod(string method) =>
        method.StartsWith("library.", StringComparison.Ordinal) || method.StartsWith("rules.", StringComparison.Ordinal) ||
        method.StartsWith("approvals.", StringComparison.Ordinal);

    private const int ConnectedLimit = HostPipeEndpoint.MaxInstances - 1;
    private readonly string _name;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<long, Peer> _peers = new();
    private NamedPipeServerStream? _pending;
    private long _nextPeer;

    private HostApi(string instanceId)
    {
        _name = HostPipeEndpoint.ForInstance(instanceId);
        _pending = HostPipeEndpoint.CreateServer(_name, first: true);
        try
        {
            var wait = _pending.WaitForConnectionAsync(_stop.Token);
            if (wait.IsCompleted) wait.GetAwaiter().GetResult();
            HostGrants.Changed += GrantsChanged;
            _ = AcceptAsync(wait);
        }
        catch
        {
            _pending.Dispose();
            _stop.Dispose();
            throw;
        }
    }

    internal static void Initialize()
    {
        _ = HostOperations.SchemaHash;
        HostGrants.Initialize();
    }

    internal static HostApi? Start(string instanceId)
    {
        try { return new HostApi(instanceId); }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            Log.Error("host-api", "Cannot bind the secured Host API pipe.", ex);
            return null;
        }
    }

    private async Task AcceptAsync(Task wait)
    {
        var cancellation = _stop.Token;
        string operation = "waiting for a local client";
        try
        {
            while (!cancellation.IsCancellationRequested && Volatile.Read(ref _pending) is { } pipe)
            {
                operation = "waiting for a local client";
                await wait.ConfigureAwait(false);
                if (_peers.Count >= ConnectedLimit)
                {
                    pipe.Disconnect();
                    wait = pipe.WaitForConnectionAsync(cancellation);
                    continue;
                }

                operation = "binding a replacement pipe instance";
                var next = HostPipeEndpoint.CreateServer(_name, first: false);
                if (Interlocked.CompareExchange(ref _pending, next, pipe) != pipe)
                {
                    next.Dispose();
                    pipe.Dispose();
                    break;
                }

                wait = next.WaitForConnectionAsync(cancellation);
                operation = "dispatching a verified local peer";
                var id = Interlocked.Increment(ref _nextPeer);
                try
                {
                    var peer = new Peer(pipe, cancellation);
                    if (!_peers.TryAdd(id, peer)) throw new InvalidOperationException("Duplicate Host API peer.");
                    _ = RunPeerAsync(id, peer);
                }
                catch
                {
                    pipe.Dispose();
                    throw;
                }
            }
        }
        catch (Exception ex) when (cancellation.IsCancellationRequested && ex is OperationCanceledException or ObjectDisposedException or IOException)
        {
            // The host is exiting.
        }
        catch (Exception ex)
        {
            Log.Error("host-api", "The Host API accept loop stopped while " + operation + ".", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _pending, null)?.Dispose();
        }
    }

    private async Task RunPeerAsync(long id, Peer peer)
    {
        try { await peer.RunAsync().ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        catch (Exception ex) { Log.Error("host-api", "A Host API connection failed.", ex); }
        finally
        {
            _peers.TryRemove(id, out _);
            peer.Dispose();
        }
    }

    private void GrantsChanged()
    {
        foreach (var peer in _peers.Values) peer.RefreshGrant();
    }

    public void Dispose()
    {
        HostGrants.Changed -= GrantsChanged;
        _stop.Cancel();
        Interlocked.Exchange(ref _pending, null)?.Dispose();
        foreach (var peer in _peers.Values) peer.Stop();
    }

    private sealed record Credential(string Id, string Kind, string Label);
    private readonly record struct Grant(HostScope Scopes, bool Display, bool Valid)
    {
        public JsonObject Describe(Credential credential) => new()
        {
            ["clientId"] = credential.Id,
            ["kind"] = credential.Kind,
            ["scopes"] = HostScopes.Format(Scopes),
            ["projection"] = Display ? "display" : "opaque",
        };
    }

    private readonly record struct Account(uint Scope, bool SignedIn, int User)
    {
        public static Account Current()
        {
            var spotify = Spotify.Current;
            return new Account(Entities.ScopeEpoch.Peek(), spotify.LoggedIn, spotify.Username.Value);
        }
    }

    private sealed class Peer : IDisposable
    {
        private readonly NamedPipeServerStream _pipe;
        private readonly CancellationTokenSource _lifetime;
        private readonly Channel<JsonObject> _grantUpdates = Channel.CreateBounded<JsonObject>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        private readonly JsonRpcConnection _rpc;
        private readonly bool _installCli;
        private readonly CancellationToken _hostLifetime;
        private Credential? _credential;
        private Grant _lastGrant;
        private CancellationTokenSource? _listenStop;
        private bool _listening;
        private int _disposed;

        public Peer(NamedPipeServerStream pipe, CancellationToken host)
        {
            _pipe = pipe;
            _hostLifetime = host;
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(host);
            _lifetime.CancelAfter(TimeSpan.FromSeconds(8));
            _installCli = HostPipeEndpoint.IsInstallCli(HostPipeEndpoint.ClientImage(pipe), Environment.ProcessPath);
            _rpc = new JsonRpcConnection(pipe, pipe, newlineDelimited: true);
            _rpc.OnRequest(HostWire.ConnectMethod, HostWire.ObjectType, HostWire.ObjectType, ConnectAsync);
            foreach (var operation in HostOperations.All)
            {
                Action<JsonObject>? reply = operation.Method switch
                {
                    "host.open" => OpenAfterReply,
                    "host.quit" => QuitAfterReply,
                    _ => null,
                };
                _rpc.OnRequest(operation.Method, HostWire.ObjectType, HostWire.ObjectType,
                    (args, ct) => DispatchAsync(operation, args ?? new JsonObject(), ct), reply);
            }
        }

        public async Task RunAsync()
        {
            var updates = SendGrantUpdatesAsync();
            try { await _rpc.RunAsync(_lifetime.Token).ConfigureAwait(false); }
            finally
            {
                _grantUpdates.Writer.TryComplete();
                await _lifetime.CancelAsync().ConfigureAwait(false);
                try { await updates.ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
                await _rpc.DisposeAsync().ConfigureAwait(false);
            }
        }

        private async ValueTask<JsonObject> ConnectAsync(JsonObject args, CancellationToken ct)
        {
            return await HostRuntime.OnWriterAsync(() =>
            {
                if (_credential is not null)
                    return HostApiError.Create("INVALID_ARGUMENTS", "This connection is already authenticated.");
                string? kind = HostWire.String(args, "kind");
                const string denied = "This connection could not be authenticated.";
                if (args is null || args.Any(field => field.Key is not ("kind" or "token")))
                    return HostApiError.Create("INVALID_ARGUMENTS", "Unexpected authentication argument.");

                Credential? credential = kind switch
                {
                    "cli" or "agent" when _installCli && !args.ContainsKey("token") =>
                        new Credential(kind, kind, kind == "cli" ? "Wavee CLI" : "Agent"),
                    "paired" when HostGrants.Authenticate(HostWire.String(args, "token")) is { } paired =>
                        new Credential(paired.Id, kind, paired.Name),
                    _ => null,
                };

                if (credential is null) return HostApiError.Create("PERMISSION_DENIED", denied);

                _credential = credential;
                _lastGrant = GrantFor(credential);
                _lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
                return _lastGrant.Describe(credential);
            }, ct).ConfigureAwait(false);
        }

        private static Grant GrantFor(Credential credential) => credential.Kind switch
        {
            "cli" => new(HostGrants.CliAllowed ? HostScopes.Pairable : HostScope.None, true, true),
            "agent" => new(HostGrants.AgentEnabled ? HostGrants.AgentScopes : HostScope.None,
                HostGrants.AgentEnabled && HostGrants.AgentScopes.HasFlag(HostScope.SongDetails), true),
            "paired" when HostGrants.Find(credential.Id) is { } client => new(client.Scopes, true, true),
            _ => default,
        };

        /// <summary>Runs on the writer when a settings change can affect grants.</summary>
        public void RefreshGrant()
        {
            if (_credential is not { } credential) return;
            var grant = GrantFor(credential);
            if (grant == _lastGrant) return;
            _lastGrant = grant;
            if (_listenStop is { } stop) _ = stop.CancelAsync();
            _grantUpdates.Writer.TryWrite(grant.Describe(credential));
        }

        private async Task SendGrantUpdatesAsync()
        {
            await foreach (var update in _grantUpdates.Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
                _rpc.Notify(HostWire.GrantsChanged, update, HostWire.ObjectType);
        }

        private async ValueTask<JsonObject> DispatchAsync(HostOperation operation, JsonObject args, CancellationToken ct)
        {
            if (operation.Method == "state.listen") return await ListenAsync(operation, args, ct).ConfigureAwait(false);

            var start = await HostRuntime.OnWriterAsync(() =>
            {
                var credential = _credential;
                if (credential is null)
                    return new Dispatch(null, default, default, Task.FromResult(Denied()));
                var grant = GrantFor(credential);
                var account = Account.Current();

                if (!grant.Valid || !HostOperations.Allows(operation, args, grant.Scopes))
                    return new Dispatch(credential, grant, account, Task.FromResult(Denied()));
                if (HostOperations.InvalidArgument(operation, args) is { } invalid)
                    return new Dispatch(credential, grant, account,
                        Task.FromResult(HostApiError.Create("INVALID_ARGUMENTS", invalid)));

                bool Check() => GrantFor(credential) == grant && Account.Current() == account;
                var task = operation.Idempotency == "mutation_id"
                    ? HostMutationReplay.Execute(credential.Id, (account.Scope, account.SignedIn, account.User), operation.Method, args,
                        token => ExecuteAsync(operation.Method, args, credential, grant, Check, token))
                    : ExecuteAsync(operation.Method, args, credential, grant, Check, ct).AsTask();
                return new Dispatch(credential, grant, account, task);
            }, ct).ConfigureAwait(false);

            var result = await start.Result.WaitAsync(ct).ConfigureAwait(false);
            if (start.Credential is not { } actor) return result;

            return await HostRuntime.OnWriterAsync(() =>
            {
                var current = GrantFor(actor);
                if (!current.Valid || !HostOperations.Allows(operation, args, current.Scopes) || current.Display != start.Grant.Display)
                    result = Denied();
                else if (!operation.Method.StartsWith("auth.", StringComparison.Ordinal)
                    && !operation.Method.StartsWith("host.", StringComparison.Ordinal)
                    && !operation.Method.StartsWith("clients.", StringComparison.Ordinal)
                    && Account.Current() != start.Account)
                    result = HostApiError.Create("STALE_ACCOUNT", "The active account changed. Read current state and retry.");

                HostGrants.Record(actor.Label, actor.Kind, operation.Method, HostWire.String(result, "code") ?? "OK");
                return result;
            }, ct).ConfigureAwait(false);
        }

        private readonly record struct Dispatch(Credential? Credential, Grant Grant, Account Account, Task<JsonObject> Result);

        private ValueTask<JsonObject> ExecuteAsync(string method, JsonObject args, Credential credential, Grant grant,
            Func<bool> canCommit, CancellationToken ct)
        {
            if (method == "host.autostart" && credential.Kind == "cli")
                return AwaitAutostartAsync(HostWire.Boolean(args, "enabled"), ct);
            if (method.StartsWith("search.", StringComparison.Ordinal))
                return HostSearch.RunAsync(method, args, grant.Display, ct);
            if (method.StartsWith("playback.", StringComparison.Ordinal) || method.StartsWith("queue.", StringComparison.Ordinal))
                return HostPlayback.RunAsync(method, args, grant.Display, ct, canCommit);
            if (method == "artwork.read")
                return grant.Display ? HostArtwork.RunAsync(args, ct) : ValueTask.FromResult(Denied());
            var actor = HostAutomationActor.Restore(credential.Kind, credential.Id, credential.Label, grant.Display);
            if (method.StartsWith("state.", StringComparison.Ordinal))
                return HostState.RunAsync(method, args, grant.Display, ct, actor);
            if (IsAutomationMethod(method))
            {
                if (!HostAutomation.Supports(method))
                    return ValueTask.FromResult(HostApiError.Create("NOT_AVAILABLE", "This automation operation is unavailable."));
                if (method is "approvals.approve" or "approvals.reject" &&
                    (credential.Kind == "agent" || (credential.Kind == "cli" && HostWire.Boolean(args, "interactive") != true)))
                    return ValueTask.FromResult(Denied());
                return HostAutomation.RunAsync(method, args, actor, ct);
            }

            return ValueTask.FromResult(method switch
            {
                "host.discover" => Discover(credential, grant),
                "host.status" => Status(),
                "host.runtime_status" when credential.Kind == "cli" => HostRuntimeProvisioning.Status(HostWire.String(args, "operationId")),
                "host.runtime_install" when credential.Kind == "cli" => HostRuntimeProvisioning.Start(_hostLifetime),
                "host.runtime_status" or "host.runtime_install" => Denied(),
                "host.quit" when credential.Kind == "cli" => new JsonObject { ["accepted"] = true },
                "host.quit" or "host.autostart" => Denied(),
                "host.open" => OpenRequest(args, actor),
                "clients.list" => ListClients(),
                "clients.add" when credential.Kind == "cli" => Pair(args),
                "clients.add" => Denied(),
                "clients.revoke" => Revoke(args),
                "auth.status" when credential.Kind == "cli" => HostApiAuth.Status(),
                "auth.login" when credential.Kind == "cli" => HostApiAuth.Login(HostWire.Boolean(args, "browser") == true),
                "auth.logout" when credential.Kind == "cli" => HostApiAuth.Logout(),
                "auth.status" or "auth.login" or "auth.logout" => Denied(),
                _ => HostApiError.Create("NOT_AVAILABLE", "This Wavee build does not provide that operation."),
            });
        }

        private static async ValueTask<JsonObject> AwaitAutostartAsync(bool? enabled, CancellationToken ct) =>
            await HostStartup.AutostartAsync(enabled, ct).ConfigureAwait(false);

        private static JsonObject Discover(Credential credential, Grant grant)
        {
            var result = Status();
            result["apiVersions"] = new JsonArray(JsonValue.Create(HostWire.Version));
            result["schemaHash"] = HostOperations.SchemaHash;
            result["grant"] = grant.Describe(credential);
            result["operations"] = HostOperations.StringsArray(HostOperations.All
                .Where(op => HostOperations.CanAdvertise(op, grant.Scopes) &&
                    (!IsAutomationMethod(op.Method) || HostAutomation.Supports(op.Method)) &&
                    (credential.Kind == "cli" || (op.Method is not ("host.quit" or "host.autostart" or "clients.add" or
                        "host.runtime_status" or "host.runtime_install") && !op.Method.StartsWith("auth.", StringComparison.Ordinal))))
                .Select(op => op.Method));
            return result;
        }

        private static JsonObject Status() => new()
        {
            ["mode"] = HostRuntime.Mode,
            ["accountState"] = HostApiAuth.AccountState(),
            ["signedIn"] = Spotify.Current.LoggedIn,
            ["install"] = HostRuntime.UiInstalled ? "desktop" : "cli",
            ["windowShown"] = HostRuntime.WindowShown,
            ["uiInstalled"] = HostRuntime.UiInstalled,
            ["backgroundStart"] = Platform.Settings.Get(HostRuntime.AllowBackgroundStart),
            ["playbackRuntime"] = HostRuntimeProvisioning.State(),
        };

        private static JsonObject OpenRequest(JsonObject args, HostAutomationActor actor)
        {
            if (!HostRuntime.UiInstalled)
                return HostApiError.Create("UI_NOT_INSTALLED", "This Wavee install has no desktop app.");

            string? uri = HostWire.String(args, "uri");
            if (!HostRuntime.CanOpen(uri))
                return HostApiError.Create("INVALID_ARGUMENTS", "The Wavee desktop cannot open this address now.");
            if (OpenAddressError(uri, actor) is { } error) return error;

            return new JsonObject { ["accepted"] = true, ["uri"] = uri };
        }

        private static JsonObject? OpenAddressError(string? uri, HostAutomationActor actor)
        {
            if (!HostOperations.IsAutomationAddress(uri)) return null;
            var resource = HostAutomation.Read(uri!, actor);
            if (HostWire.String(resource, "code") is not null) return resource;
            return HostWire.String(resource, "status") == "loading"
                ? HostApiError.Create("SOURCE_INCOMPLETE", "The automation journal is loading.") : null;
        }

        private void OpenAfterReply(JsonObject result)
        {
            if (HostWire.Boolean(result, "accepted") != true) return;
            _ = HostRuntime.OnWriterAsync(() =>
            {
                string? uri = HostWire.String(result, "uri");
                if (_credential is not { } credential || GrantFor(credential) is not { Valid: true } grant ||
                    !HostOperations.Allows(HostOperations.Find("host.open")!, result, grant.Scopes)) return false;
                var actor = HostAutomationActor.Restore(credential.Kind, credential.Id, credential.Label, grant.Display);
                if (OpenAddressError(uri, actor) is not null) return false;
                return HostRuntime.Open(uri);
            }, CancellationToken.None);
        }

        private void QuitAfterReply(JsonObject result)
        {
            if (HostWire.Boolean(result, "accepted") != true) return;
            _ = HostRuntime.OnWriterAsync(() =>
            {
                if (_credential is { Kind: "cli" } credential && GrantFor(credential).Scopes.HasFlag(HostScope.ManageClients))
                    HostRuntime.Quit();
                return true;
            }, CancellationToken.None);
        }

        private static JsonObject ListClients()
        {
            var clients = new JsonArray();
            foreach (var client in HostGrants.List()) clients.Add((JsonNode)HostGrants.Describe(client));
            return new JsonObject { ["clients"] = clients };
        }

        private static JsonObject Pair(JsonObject args)
        {
            if (HostWire.Boolean(args, "interactive") != true)
                return HostApiError.Create("INTERACTIVE_REQUIRED", "Pairing requires confirmation in an interactive console.");
            if (!HostScopes.TryParse(args["scopes"] as JsonArray, out var scopes) ||
                HostGrants.Pair(HostWire.String(args, "name")!, scopes) is not { } paired)
                return HostApiError.Create("INVALID_ARGUMENTS", "Choose a valid client name and one or more available scopes.");
            return new JsonObject { ["client"] = HostGrants.Describe(paired.Client), ["token"] = paired.Token };
        }

        private static JsonObject Revoke(JsonObject args) =>
            HostGrants.Revoke(HostWire.String(args, "id")!) ? new JsonObject { ["revoked"] = true }
                : HostApiError.Create("NOT_FOUND", "The paired client does not exist.");

        private static JsonObject Denied() =>
            HostApiError.Create("PERMISSION_DENIED", "This client does not have the required Wavee grant.");

        private async ValueTask<JsonObject> ListenAsync(HostOperation operation, JsonObject args, CancellationToken ct)
        {
            using var listenStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var start = await HostRuntime.OnWriterAsync(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (_credential is not { } credential || GrantFor(credential) is not { Valid: true } grant ||
                    !HostOperations.Allows(operation, args, grant.Scopes))
                    return new ListenStart(Denied(), null, default, default);
                if (HostOperations.InvalidArgument(operation, args) is { } invalid)
                    return new ListenStart(HostApiError.Create("INVALID_ARGUMENTS", invalid), null, default, default);
                if (_listening)
                    return new ListenStart(HostApiError.Create("LISTENER_LIMIT", "One listener per connection is supported."), null, default, default);

                args["subscriptionId"] ??= Guid.NewGuid().ToString("N");
                var listener = HostState.Listen(args, grant.Scopes);
                var account = Account.Current();
                _listening = true;
                _listenStop = listenStop;
                HostGrants.Record(credential.Label, credential.Kind, operation.Method, "OK");
                return new ListenStart(listener.Acknowledgement, listener, grant, account);
            }, CancellationToken.None).ConfigureAwait(false);

            if (start.Listener is not { } listener) return start.Ack;
            try
            {
                if (HostWire.String(start.Ack, "code") is not null) return start.Ack;

                listenStop.Token.ThrowIfCancellationRequested();
                _rpc.Notify(HostWire.ListenAcknowledged, start.Ack, HostWire.ObjectType);
                await foreach (var change in listener.ReadAllAsync(listenStop.Token).ConfigureAwait(false))
                {
                    var valid = await HostRuntime.OnWriterAsync(() => _credential is { } credential &&
                        GrantFor(credential) == start.Grant && Account.Current() == start.Account, listenStop.Token).ConfigureAwait(false);
                    if (!valid) return Denied();
                    listenStop.Token.ThrowIfCancellationRequested();
                    _rpc.Notify(HostWire.Invalidated, change, HostWire.ObjectType);
                }
                return new JsonObject { ["ended"] = true };
            }
            catch (OperationCanceledException) when (listenStop.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                return Denied();
            }
            finally
            {
                await HostRuntime.OnWriterAsync(() =>
                {
                    listener.Dispose();
                    _listenStop = null;
                    _listening = false;
                    return true;
                }, CancellationToken.None).ConfigureAwait(false);
            }
        }

        private readonly record struct ListenStart(JsonObject Ack, HostState.Listener? Listener, Grant Grant, Account Account);

        public void Stop()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _pipe.Dispose();
            _lifetime.Cancel();
        }

        public void Dispose()
        {
            Stop();
            _lifetime.Dispose();
        }
    }
}
