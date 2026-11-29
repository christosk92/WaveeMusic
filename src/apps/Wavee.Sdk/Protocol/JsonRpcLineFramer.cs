namespace Wavee.Sdk.Protocol;

/// <summary>Reads bounded UTF-8 JSON-RPC messages separated by LF. Accepts CRLF from terminal clients.</summary>
internal sealed class JsonRpcLineFramer(Stream input)
{
    internal const int MaxMessageBytes = 256 * 1024;
    private static readonly byte[] Newline = [(byte)'\n'];
    private byte[] _buffer = new byte[8 * 1024];
    private int _start, _end;

    internal async ValueTask<JsonRpcFrame?> ReadAsync(CancellationToken cancellationToken)
    {
        int scanned = _start;
        while (true)
        {
            int newline = _buffer.AsSpan(scanned, _end - scanned).IndexOf((byte)'\n');
            if (newline >= 0)
            {
                int end = scanned + newline;
                int length = end - _start;
                if (length > 0 && _buffer[end - 1] == '\r') length--;
                if (length > MaxMessageBytes) throw new IOException("Host API message is too large.");
                var frame = new JsonRpcFrame { IsBinary = false, Payload = _buffer.AsSpan(_start, length).ToArray() };
                _start = end + 1;
                return frame;
            }

            if (_end - _start > MaxMessageBytes + 1) throw new IOException("Host API message is too large.");
            scanned = _end;
            if (_end == _buffer.Length)
            {
                if (_start > 0)
                {
                    _buffer.AsSpan(_start, _end - _start).CopyTo(_buffer);
                    _end -= _start;
                    scanned = _end;
                    _start = 0;
                }
                else Array.Resize(ref _buffer, Math.Min(_buffer.Length * 2, MaxMessageBytes + 2));
            }

            int read = await input.ReadAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (_end == _start) return null;
                throw new EndOfStreamException("The peer closed during a Host API message.");
            }
            _end += read;
        }
    }

    internal static void WriteJson(Stream output, ReadOnlyMemory<byte> message)
    {
        if (message.Length > MaxMessageBytes) throw new IOException("Host API message is too large.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            output.WriteAsync(message, deadline.Token).AsTask().GetAwaiter().GetResult();
            output.WriteAsync(Newline, deadline.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException ex)
        {
            throw new IOException("Host API peer stopped reading.", ex);
        }
    }
}

