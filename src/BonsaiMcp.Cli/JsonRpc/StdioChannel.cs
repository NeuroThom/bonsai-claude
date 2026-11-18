using System.Text;

namespace BonsaiMcp.Cli.JsonRpc;

/// <summary>A channel that carries one JSON-RPC message per call in each direction.</summary>
interface IJsonRpcChannel
{
    /// <summary>The next incoming message, or null when the peer has gone.</summary>
    Task<string?> ReadAsync(CancellationToken cancellationToken);

    Task WriteAsync(string message, CancellationToken cancellationToken);
}

/// <summary>
/// The MCP stdio transport: UTF-8 JSON messages delimited by newlines, requests on stdin and
/// responses on stdout. Writes are serialised so notifications can interleave with responses.
/// </summary>
sealed class StdioChannel : IJsonRpcChannel, IDisposable
{
    static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    readonly StreamReader reader;
    readonly StreamWriter writer;
    readonly SemaphoreSlim writeLock = new(1, 1);

    public StdioChannel(Stream input, Stream output)
    {
        reader = new StreamReader(input, Utf8NoBom, detectEncodingFromByteOrderMarks: false);
        writer = new StreamWriter(output, Utf8NoBom) { AutoFlush = false, NewLine = "\n" };
    }

    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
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

    public async Task WriteAsync(string message, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            await writer.WriteLineAsync(message.AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);
        }
        finally
        {
            writeLock.Release();
        }
    }

    public void Dispose()
    {
        writer.Dispose();
        reader.Dispose();
        writeLock.Dispose();
    }
}
