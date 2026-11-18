using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using BonsaiMcp.Cli.JsonRpc;
using BonsaiMcp.Cli.Mcp;

namespace BonsaiMcp.Cli.Ide;

/// <summary>
/// The WebSocket side of the IDE bridge: an <see cref="HttpListener"/> on loopback that upgrades
/// authenticated requests and serves each client with the shared <see cref="McpServerCore"/>.
/// Non-upgrade requests get 404; a wrong or missing token is closed with policy violation (1008).
/// </summary>
sealed class IdeWebSocketHost : IDisposable
{
    readonly McpServerCore server;
    readonly string authToken;
    readonly HttpListener listener = new();
    readonly CancellationTokenSource cancellation = new();
    readonly object gate = new();
    readonly List<IJsonRpcChannel> clients = [];
    Task? acceptLoop;

    public IdeWebSocketHost(int port, string authToken, McpServerCore server)
    {
        this.server = server;
        this.authToken = authToken;
        Port = port == 0 ? FindFreePort() : port;
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
    }

    public int Port { get; }

    /// <summary>Called with a line for the server log; wire to stderr, never stdout.</summary>
    public Action<string>? Log { get; set; }

    public int ClientCount
    {
        get
        {
            lock (gate)
            {
                return clients.Count;
            }
        }
    }

    /// <summary>Binds the port (throwing on conflict, so callers can fail fast) and starts accepting.</summary>
    public void Start()
    {
        listener.Start();
        acceptLoop = Task.Run(AcceptLoopAsync);
    }

    async Task AcceptLoopAsync()
    {
        while (!cancellation.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => HandleContextAsync(context));
        }
    }

    async Task HandleContextAsync(HttpListenerContext context)
    {
        if (!context.Request.IsWebSocketRequest)
        {
            context.Response.StatusCode = 404;
            context.Response.Close();
            return;
        }

        WebSocket socket;
        try
        {
            // The Claude Code CLI requests the "mcp" subprotocol; RFC 6455 obliges the client to
            // abort unless the handshake echoes one of its offers, so echo mcp (or the first offer).
            var upgrade = await context.AcceptWebSocketAsync(SelectSubProtocol(context.Request));
            socket = upgrade.WebSocket;
        }
        catch (WebSocketException ex)
        {
            Log?.Invoke($"upgrade failed: {ex.Message}");
            context.Response.StatusCode = 400;
            context.Response.Close();
            return;
        }

        if (!TokenMatches(context.Request.Headers[IdeLockFile.AuthHeader]))
        {
            Log?.Invoke("client rejected: bad auth token");
            await CloseQuietlyAsync(socket, WebSocketCloseStatus.PolicyViolation, "invalid auth token");
            return;
        }

        var channel = new WebSocketChannel(socket);
        lock (gate)
        {
            clients.Add(channel);
        }

        Log?.Invoke("client connected");
        try
        {
            await server.RunAsync(channel, cancellation.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log?.Invoke($"client faulted: {ex.Message}");
        }
        finally
        {
            lock (gate)
            {
                clients.Remove(channel);
            }

            Log?.Invoke("client disconnected");
            await CloseQuietlyAsync(socket, WebSocketCloseStatus.NormalClosure, "bye");
        }
    }

    /// <summary>Sends a message (a notification) to every connected client; a dead client is skipped.</summary>
    public async Task BroadcastAsync(string message)
    {
        List<IJsonRpcChannel> snapshot;
        lock (gate)
        {
            snapshot = [.. clients];
        }

        foreach (var client in snapshot)
        {
            try
            {
                await client.WriteAsync(message, cancellation.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log?.Invoke($"broadcast to one client failed: {ex.Message}");
            }
        }
    }

    static string? SelectSubProtocol(HttpListenerRequest request)
    {
        var offered = request.Headers["Sec-WebSocket-Protocol"];
        if (string.IsNullOrWhiteSpace(offered))
        {
            return null;
        }

        var protocols = offered.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return protocols.FirstOrDefault(p => p.Equals("mcp", StringComparison.OrdinalIgnoreCase))
            ?? (protocols.Length > 0 ? protocols[0] : null);
    }

    bool TokenMatches(string? presented)
    {
        if (string.IsNullOrEmpty(presented))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(authToken);
        var actual = Encoding.UTF8.GetBytes(presented);
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    static async Task CloseQuietlyAsync(WebSocket socket, WebSocketCloseStatus status, string reason)
    {
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await socket.CloseAsync(status, reason, timeout.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            socket.Dispose();
        }
    }

    /// <summary><see cref="HttpListener"/> cannot bind port 0, so an ephemeral port is probed first.</summary>
    static int FindFreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    public void Dispose()
    {
        cancellation.Cancel();
        try
        {
            listener.Stop();
        }
        catch (ObjectDisposedException)
        {
        }

        acceptLoop?.Wait(TimeSpan.FromSeconds(2));
        listener.Close();
        cancellation.Dispose();
    }
}
