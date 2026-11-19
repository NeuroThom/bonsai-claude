using System.Text;

namespace BonsaiMcp.Bridge.JsonRpc;

/// <summary>A channel that carries one JSON-RPC message per call in each direction.</summary>
public interface IJsonRpcChannel
{
    /// <summary>The next incoming message, or null when the peer has gone.</summary>
    Task<string?> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Sends one message to the peer.</summary>
    Task WriteAsync(string message, CancellationToken cancellationToken);
}

/// <summary>
/// The MCP stdio transport: UTF-8 JSON messages delimited by newlines, requests on stdin and
/// responses on stdout. Writes are serialised so notifications can interleave with responses.
/// </summary>
public sealed class StdioChannel : IJsonRpcChannel, IDisposable
{
    static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    readonly StreamReader reader;
    readonly StreamWriter writer;
    readonly SemaphoreSlim writeLock = new(1, 1);

    /// <summary>Creates a channel reading from <paramref name="input"/> and writing to <paramref name="output"/>.</summary>
    public StdioChannel(Stream input, Stream output)
    {
        reader = new StreamReader(input, Utf8NoBom, detectEncodingFromByteOrderMarks: false);
        writer = new StreamWriter(output, Utf8NoBom) { AutoFlush = false, NewLine = "\n" };
    }

    /// <inheritdoc/>
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
#if NET7_0_OR_GREATER
            var line = await reader.ReadLineAsync(cancellationToken);
#else
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync();
#endif
            if (line == null)
            {
                return null;
            }

            if (line.Length > 0)
            {
                return line;
            }
        }
    }

    /// <inheritdoc/>
    public async Task WriteAsync(string message, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken);
        try
        {
#if NET8_0_OR_GREATER
            await writer.WriteLineAsync(message.AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);
#else
            await writer.WriteLineAsync(message);
            await writer.FlushAsync();
#endif
        }
        finally
        {
            writeLock.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        writer.Dispose();
        reader.Dispose();
        writeLock.Dispose();
    }
}
