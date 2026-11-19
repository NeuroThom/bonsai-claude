using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using BonsaiMcp.Bridge.JsonRpc;
using BonsaiMcp.Bridge.Mcp;

namespace BonsaiMcp.Bridge.Ide;

/// <summary>
/// The WebSocket side of the IDE bridge: an <see cref="HttpListener"/> on loopback that upgrades
/// authenticated requests and serves each client with the <see cref="McpServerCore"/> of the route
/// it asked for. The root path carries the Claude Code IDE protocol; <see cref="AddRoute"/> puts a
/// second server on another path with its own token. A request for an unknown path, and any
/// non-upgrade request, gets 404; a wrong or missing token is closed with policy violation (1008).
/// </summary>
public sealed class IdeWebSocketHost : IDisposable
{
    const string RootPath = "/";

    readonly HttpListener listener = new();
    readonly CancellationTokenSource cancellation = new();
    readonly object gate = new();
    readonly List<Route> routes = [];
    readonly Route root;
    Task? acceptLoop;

    /// <summary>
    /// Prepares a host on <paramref name="port"/> (0 picks a free ephemeral port) serving
    /// <paramref name="server"/> at the root path to clients presenting <paramref name="authToken"/>;
    /// nothing is bound until <see cref="Start"/>.
    /// </summary>
    public IdeWebSocketHost(int port, string authToken, McpServerCore server)
    {
        root = AddRouteCore(RootPath, authToken, server);
        Port = port == 0 ? FindFreePort() : port;
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
    }

    /// <summary>The loopback port the host listens on.</summary>
    public int Port { get; }

    /// <summary>Called with a line for the server log; wire to stderr, never stdout.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>
    /// The number of authenticated clients currently connected to the root path. This counts the IDE
    /// protocol clients only, never the clients of a route added with <see cref="AddRoute"/>.
    /// </summary>
    public int ClientCount
    {
        get
        {
            lock (gate)
            {
                return root.Clients.Count;
            }
        }
    }

    /// <summary>
    /// The number of root path clients that completed the MCP handshake (sent
    /// <c>notifications/initialized</c>), the only ones server notifications may reach. This counts
    /// the IDE protocol clients only, never the clients of a route added with <see cref="AddRoute"/>.
    /// </summary>
    public int InitializedClientCount
    {
        get
        {
            lock (gate)
            {
                return root.InitializedClients.Count;
            }
        }
    }

    /// <summary>
    /// Serves <paramref name="server"/> on <paramref name="path"/> with its own
    /// <paramref name="authToken"/>, so one listener can carry both the IDE protocol at the root and
    /// a second tool server. Broadcasts never reach these clients; they ask and are answered.
    /// </summary>
    /// <exception cref="ArgumentException">The path is already served.</exception>
    public void AddRoute(string path, string authToken, McpServerCore server)
    {
        AddRouteCore(path, authToken, server);
    }

    Route AddRouteCore(string path, string authToken, McpServerCore server)
    {
        var route = new Route(NormalisePath(path), authToken, server);
        lock (gate)
        {
            if (routes.Any(existing => PathsMatch(existing.Path, route.Path)))
            {
                throw new ArgumentException($"{route.Path} is already served", nameof(path));
            }

            // Subscribed before the route can be found, so no client of it completes the handshake unseen.
            route.Initialized = channel => MarkInitialized(route, channel);
            server.ClientInitialized += route.Initialized;
            routes.Add(route);
        }

        return route;
    }

    Task MarkInitialized(Route route, IJsonRpcChannel channel)
    {
        lock (gate)
        {
            if (route.Clients.Contains(channel))
            {
                route.InitializedClients.Add(channel);
            }
        }

        return Task.CompletedTask;
    }

    Route? FindRoute(Uri? url)
    {
        var path = NormalisePath(url?.AbsolutePath);
        lock (gate)
        {
            return routes.FirstOrDefault(route => PathsMatch(route.Path, path));
        }
    }

    static bool PathsMatch(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>Trailing slashes and a missing leading slash never change which route is meant.</summary>
    static string NormalisePath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return RootPath;
        }

        var trimmed = path!.TrimEnd('/');
        if (trimmed.Length == 0)
        {
            return RootPath;
        }

        return trimmed[0] == '/' ? trimmed : RootPath + trimmed;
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
        var route = FindRoute(context.Request.Url);
        if (route == null || !context.Request.IsWebSocketRequest)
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

        if (!TokenMatches(route.AuthToken, context.Request.Headers[IdeLockFile.AuthHeader]))
        {
            Log?.Invoke($"client rejected on {route.Path}: bad auth token");
            await CloseQuietlyAsync(socket, WebSocketCloseStatus.PolicyViolation, "invalid auth token");
            return;
        }

        var channel = new WebSocketChannel(socket);
        lock (gate)
        {
            route.Clients.Add(channel);
        }

        Log?.Invoke($"client connected on {route.Path}");
        try
        {
            await route.Server.RunAsync(channel, cancellation.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log?.Invoke($"client faulted: {ex.Message}");
        }
        finally
        {
            lock (gate)
            {
                route.Clients.Remove(channel);
                route.InitializedClients.Remove(channel);
            }

            Log?.Invoke($"client disconnected from {route.Path}");
            await CloseQuietlyAsync(socket, WebSocketCloseStatus.NormalClosure, "bye");
        }
    }

    /// <summary>
    /// Sends a message (a notification) to every client connected to the root path; a dead client is
    /// skipped. This reaches the IDE protocol clients only, never the clients of a route added with
    /// <see cref="AddRoute"/>, which ask and are answered rather than being pushed to.
    /// </summary>
    public Task BroadcastAsync(string message) => BroadcastAsync(message, initializedOnly: false);

    /// <summary>
    /// Sends a message (a notification) to the clients connected to the root path, only to those
    /// that completed the MCP handshake when <paramref name="initializedOnly"/> is true; a dead
    /// client is skipped. This reaches the IDE protocol clients only, never the clients of a route
    /// added with <see cref="AddRoute"/>.
    /// </summary>
    public async Task BroadcastAsync(string message, bool initializedOnly)
    {
        List<IJsonRpcChannel> snapshot;
        lock (gate)
        {
            snapshot = initializedOnly ? [.. root.InitializedClients] : [.. root.Clients];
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

        var protocols = offered!.Split(',')
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToArray();
        return protocols.FirstOrDefault(p => p.Equals("mcp", StringComparison.OrdinalIgnoreCase))
            ?? (protocols.Length > 0 ? protocols[0] : null);
    }

    static bool TokenMatches(string authToken, string? presented)
    {
        if (string.IsNullOrEmpty(presented))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(authToken);
        var actual = Encoding.UTF8.GetBytes(presented);
        return expected.Length == actual.Length && FixedTimeEquals(expected, actual);
    }

    static bool FixedTimeEquals(byte[] expected, byte[] actual)
    {
#if NETCOREAPP2_1_OR_GREATER
        return CryptographicOperations.FixedTimeEquals(expected, actual);
#else
        // Same contract as CryptographicOperations.FixedTimeEquals, which .NET Framework lacks:
        // the time taken depends only on the length, never on where the first difference is.
        var difference = 0;
        for (var i = 0; i < expected.Length; i++)
        {
            difference |= expected[i] ^ actual[i];
        }

        return difference == 0;
#endif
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

    /// <summary>Stops accepting, cancels every client session and releases the port.</summary>
    public void Dispose()
    {
        List<Route> snapshot;
        lock (gate)
        {
            snapshot = [.. routes];
        }

        foreach (var route in snapshot)
        {
            route.Server.ClientInitialized -= route.Initialized;
        }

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

    /// <summary>One served path: the server behind it, its own token and its own clients.</summary>
    sealed class Route(string path, string authToken, McpServerCore server)
    {
        public string Path { get; } = path;

        public string AuthToken { get; } = authToken;

        public McpServerCore Server { get; } = server;

        public List<IJsonRpcChannel> Clients { get; } = [];

        public HashSet<IJsonRpcChannel> InitializedClients { get; } = [];

        /// <summary>The handler subscribed to <see cref="McpServerCore.ClientInitialized"/> for this route.</summary>
        public Func<IJsonRpcChannel, Task>? Initialized { get; set; }
    }
}
