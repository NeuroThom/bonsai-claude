using System.Net.WebSockets;
using System.Text;

namespace BonsaiMcp.Cli.JsonRpc;

/// <summary>
/// One JSON-RPC message per WebSocket text frame (with continuations), the way the Claude Code IDE
/// transport speaks. Writes are serialised so notifications can interleave with responses.
/// </summary>
sealed class WebSocketChannel : IJsonRpcChannel
{
    const int BufferSize = 16 * 1024;

    readonly WebSocket socket;
    readonly SemaphoreSlim writeLock = new(1, 1);

    public WebSocketChannel(WebSocket socket)
    {
        this.socket = socket;
    }

    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];
        using var message = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            }
            catch (WebSocketException)
            {
                return null;
            }

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(message.ToArray());
            }
        }
    }

    public async Task WriteAsync(string message, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            await socket.SendAsync(
                new ArraySegment<byte>(bytes),
                WebSocketMessageType.Text,
                endOfMessage: true,
                cancellationToken);
        }
        finally
        {
            writeLock.Release();
        }
    }
}
