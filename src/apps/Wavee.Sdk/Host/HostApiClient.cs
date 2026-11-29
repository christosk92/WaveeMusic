using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Wavee.Sdk.Protocol;

namespace Wavee.Sdk.Host;

public sealed class HostApiException(string code, string message) : IOException(message)
{
    public string Code { get; } = code;
}

/// <summary>A connected, image-verified Wavee Host API client. Pairing tokens are bearer secrets.</summary>
[SupportedOSPlatform("windows")]
public sealed class HostApiClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly JsonRpcConnection _rpc;
    private readonly Task _read;
    private readonly Channel<JsonObject> _events = Channel.CreateBounded<JsonObject>(
        new BoundedChannelOptions(32) { SingleReader = true, SingleWriter = true });
    private int _listener;
    private int _disposed;

    private JsonObject? _grant;
    private static readonly JsonObject EmptyGrant = new();

    public event Action? GrantsChanged;
    public JsonObject Grant => Volatile.Read(ref _grant) ?? EmptyGrant;
    public Task Completion => _read;

    private HostApiClient(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _rpc = new JsonRpcConnection(pipe, pipe, newlineDelimited: true);
        _rpc.OnNotification(HostWire.ListenAcknowledged, HostWire.ObjectType, Publish);
        _rpc.OnNotification(HostWire.Invalidated, HostWire.ObjectType, Publish);
        _rpc.OnNotification(HostWire.GrantsChanged, HostWire.ObjectType, update =>
        {
            Volatile.Write(ref _grant, update);
            GrantsChanged?.Invoke();
        });
        _read = ReadAsync();
    }

    public static async Task<HostApiClient> ConnectAsync(string instanceId, string? expectedHostImage = null,
        bool agent = false, string? pairingToken = null, CancellationToken cancellationToken = default)
    {
        expectedHostImage ??= HostPipeEndpoint.FindInstallHost(Environment.ProcessPath);
        if (expectedHostImage is null)
            throw new HostApiException("HOST_IDENTITY_UNKNOWN", "Specify the Wavee host executable for this install.");

        var pipe = new NamedPipeClientStream(".", HostPipeEndpoint.ForInstance(instanceId), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        HostApiClient? client = null;
        try
        {
            try { await pipe.ConnectAsync(700, cancellationToken).ConfigureAwait(false); }
            catch (TimeoutException) { throw new HostApiException("APP_CLOSED", "The Wavee host is closed."); }

            string? image = HostPipeEndpoint.ServerImage(pipe);
            if (!HostPipeEndpoint.SameImage(image, expectedHostImage))
                throw HostPipeEndpoint.OtherInstall(pipe, image) switch
                {
                    "desktop" => new HostApiException("HOST_OTHER_INSTALL", "The Wavee desktop install already runs this profile. Use its command alias."),
                    "cli" => new HostApiException("HOST_OTHER_INSTALL", "The Wavee CLI install already runs this profile. Use the command beside that host."),
                    _ => new HostApiException("HOST_IDENTITY_MISMATCH", "The pipe server did not match the expected Wavee host executable."),
                };

            client = new HostApiClient(pipe);
            var arguments = new JsonObject { ["kind"] = pairingToken is not null ? "paired" : agent ? "agent" : "cli" };
            if (pairingToken is not null) arguments["token"] = pairingToken;
            var grant = await client.CallAsync(HostWire.ConnectMethod, arguments, cancellationToken).ConfigureAwait(false);
            if (HostWire.String(grant, "code") is { } code)
                throw new HostApiException(code, HostWire.String(grant, "message") ?? "Wavee refused the connection.");
            Interlocked.CompareExchange(ref client._grant, grant, null);
            return client;
        }
        catch
        {
            if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
            else pipe.Dispose();
            throw;
        }
    }

    public Task<JsonObject> CallAsync(string method, JsonObject? arguments = null, CancellationToken cancellationToken = default) =>
        _rpc.RequestAsync(method, arguments ?? new JsonObject(), HostWire.ObjectType, HostWire.ObjectType,
            TimeSpan.FromSeconds(55), cancellationToken);

    /// <summary>One active listener per connection. Open a fresh connection to listen again.</summary>
    public async Task ListenAsync(JsonObject arguments, Func<JsonObject, CancellationToken, ValueTask> receive,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _listener, 1) != 0) throw new InvalidOperationException("Open a new connection to listen again.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var listen = _rpc.RequestAsync("state.listen", arguments, HostWire.ObjectType, HostWire.ObjectType,
            Timeout.InfiniteTimeSpan, lifetime.Token);

        try
        {
            while (true)
            {
                var available = _events.Reader.WaitToReadAsync(lifetime.Token).AsTask();
                if (await Task.WhenAny(listen, available).ConfigureAwait(false) == listen)
                {
                    var result = await listen.ConfigureAwait(false);
                    if (HostWire.String(result, "code") is { } code)
                        throw new HostApiException(code, HostWire.String(result, "message") ?? "Wavee closed the listener.");
                    return;
                }

                if (!await available.ConfigureAwait(false)) return;
                while (_events.Reader.TryRead(out var change))
                    await receive(change, lifetime.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            try { await listen.ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or JsonRpcException) { }
        }
    }

    private void Publish(JsonObject message)
    {
        if (!_events.Writer.TryWrite(message)) _pipe.Dispose();
    }

    private async Task ReadAsync()
    {
        try { await _rpc.RunAsync(CancellationToken.None).ConfigureAwait(false); }
        finally { _events.Writer.TryComplete(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _pipe.Dispose();
        await _rpc.DisposeAsync().ConfigureAwait(false);
        await _read.ConfigureAwait(false);
    }
}


