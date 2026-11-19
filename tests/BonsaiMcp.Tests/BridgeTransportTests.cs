using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.Ide;
using BonsaiMcp.Bridge.Live;
using BonsaiMcp.Bridge.Mcp;

namespace BonsaiMcp.Tests;

/// <summary>Shared scaffolding for the tests that drive a host with a live tool route.</summary>
static class BridgeTestHost
{
    public const string IdeToken = "0123456789abcdef0123456789abcdef";
    public const string LiveToken = "fedcba9876543210fedcba9876543210";

    public static ToolDefinition Tool(string name, Func<string> text)
    {
        return new ToolDefinition
        {
            Name = name,
            Description = name,
            InputSchemaJson = """{"type":"object","properties":{}}""",
            Handler = (parameters, cancellationToken) => Task.FromResult(text()),
        };
    }

    public static McpServerCore ServerWith(params ToolDefinition[] tools)
    {
        var registry = new ToolRegistry();
        registry.AddRange(tools);
        return new McpServerCore(registry);
    }

    public static async Task<ClientWebSocket> ConnectAsync(int port, string path, string? presentedToken)
    {
        var client = new ClientWebSocket();
        if (presentedToken != null)
        {
            client.Options.SetRequestHeader(IdeLockFile.AuthHeader, presentedToken);
        }

        await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}{path}"), CancellationToken.None);
        return client;
    }

    public static async Task SendAsync(ClientWebSocket client, string message)
    {
        await client.SendAsync(
            new ArraySegment<byte>(Encoding.UTF8.GetBytes(message)),
            WebSocketMessageType.Text,
            endOfMessage: true,
            CancellationToken.None);
    }

    public static async Task<(string? Message, WebSocketCloseStatus? Close)> ReceiveAsync(ClientWebSocket client)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return (null, result.CloseStatus);
            }

            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return (Encoding.UTF8.GetString(message.ToArray()), null);
            }
        }
    }

    public static async Task<JsonElement> RequestAsync(ClientWebSocket client, string message)
    {
        await SendAsync(client, message);
        var (response, close) = await ReceiveAsync(client);
        Assert.Null(close);
        return JsonDocument.Parse(response!).RootElement.Clone();
    }

    /// <summary>A loopback port nothing is listening on, for the unreachable endpoint tests.</summary>
    public static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}

/// <summary>
/// One listener carrying two MCP servers: the Claude Code IDE protocol at the root path, which must
/// keep behaving exactly as it did, and the live tool server on its own path and token.
/// </summary>
public class BridgeRouteTests : IDisposable
{
    readonly McpServerCore ideServer = BridgeTestHost.ServerWith(BridgeTestHost.Tool("getOpenEditors", () => "{}"));
    readonly McpServerCore liveServer = BridgeTestHost.ServerWith(
        BridgeTestHost.Tool(LiveProtocol.GetLiveWorkflowTool, () => "<WorkflowBuilder />"));

    readonly IdeWebSocketHost host;

    public BridgeRouteTests()
    {
        host = new IdeWebSocketHost(port: 0, BridgeTestHost.IdeToken, ideServer);
        host.AddRoute(LiveProtocol.RoutePath, BridgeTestHost.LiveToken, liveServer);
        host.Start();
    }

    public void Dispose()
    {
        host.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task EachRouteServesItsOwnToolList()
    {
        using var ide = await BridgeTestHost.ConnectAsync(host.Port, "/", BridgeTestHost.IdeToken);
        var ideTools = await BridgeTestHost.RequestAsync(ide, """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.Equal(
            ["getOpenEditors"],
            ideTools.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString()));

        using var live = await BridgeTestHost.ConnectAsync(host.Port, LiveProtocol.RoutePath, BridgeTestHost.LiveToken);
        var liveTools = await BridgeTestHost.RequestAsync(live, """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.Equal(
            [LiveProtocol.GetLiveWorkflowTool],
            liveTools.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task EachRouteAcceptsOnlyItsOwnToken()
    {
        using var liveOnIde = await BridgeTestHost.ConnectAsync(host.Port, "/", BridgeTestHost.LiveToken);
        var (_, ideClose) = await BridgeTestHost.ReceiveAsync(liveOnIde);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, ideClose);

        using var ideOnLive = await BridgeTestHost.ConnectAsync(
            host.Port, LiveProtocol.RoutePath, BridgeTestHost.IdeToken);
        var (_, liveClose) = await BridgeTestHost.ReceiveAsync(ideOnLive);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, liveClose);

        using var anonymous = await BridgeTestHost.ConnectAsync(host.Port, LiveProtocol.RoutePath, presentedToken: null);
        var (_, anonymousClose) = await BridgeTestHost.ReceiveAsync(anonymous);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, anonymousClose);
    }

    [Fact]
    public async Task TheRootPathStillEchoesTheMcpSubProtocol()
    {
        // The Claude Code command line interface connects with protocols ["mcp"] and RFC 6455 makes
        // the client abort unless the server echoes it, so connecting at all proves the handshake.
        using var client = new ClientWebSocket();
        client.Options.AddSubProtocol("mcp");
        client.Options.SetRequestHeader(IdeLockFile.AuthHeader, BridgeTestHost.IdeToken);
        await client.ConnectAsync(new Uri($"ws://127.0.0.1:{host.Port}/"), CancellationToken.None);
        Assert.Equal("mcp", client.SubProtocol);

        var initialize = await BridgeTestHost.RequestAsync(client,
            """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""");
        Assert.Equal(
            "bonsai-mcp",
            initialize.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
    }

    [Fact]
    public async Task TheRootPathStillPushesNothingBeforeInitialized()
    {
        ideServer.ClientInitialized += channel => channel.WriteAsync(
            """{"jsonrpc":"2.0","method":"selection_changed","params":{"filePath":"C:\\lab\\x.bonsai"}}""",
            CancellationToken.None);

        using var client = await BridgeTestHost.ConnectAsync(host.Port, "/", BridgeTestHost.IdeToken);
        var sniff = BridgeTestHost.ReceiveAsync(client);
        await Task.Delay(300);
        Assert.False(sniff.IsCompleted, "server pushed a message before initialize");

        await BridgeTestHost.SendAsync(client,
            """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""");
        var (initialize, _) = await sniff;
        Assert.Contains("\"serverInfo\"", initialize);

        await BridgeTestHost.SendAsync(client, """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        var (pushed, _) = await BridgeTestHost.ReceiveAsync(client);
        Assert.Contains("selection_changed", pushed);
    }

    [Fact]
    public async Task BroadcastsReachTheRootPathOnly()
    {
        using var ide = await BridgeTestHost.ConnectAsync(host.Port, "/", BridgeTestHost.IdeToken);
        await BridgeTestHost.RequestAsync(ide, """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{}}""");
        using var live = await BridgeTestHost.ConnectAsync(host.Port, LiveProtocol.RoutePath, BridgeTestHost.LiveToken);
        await BridgeTestHost.RequestAsync(live, """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{}}""");

        Assert.Equal(1, host.ClientCount);
        var quiet = BridgeTestHost.ReceiveAsync(live);
        await host.BroadcastAsync("""{"jsonrpc":"2.0","method":"selection_changed","params":{"text":""}}""");

        var (message, _) = await BridgeTestHost.ReceiveAsync(ide);
        Assert.Contains("selection_changed", message);
        Assert.False(quiet.IsCompleted, "a broadcast reached the live tool route");

        // The sniff outlives the test; observing it keeps the closing socket from faulting unseen.
        _ = quiet.ContinueWith(sniff => sniff.Exception, TaskScheduler.Default);
    }

    [Fact]
    public async Task AnUnknownPathGets404()
    {
        using var http = new HttpClient();
        var response = await http.GetAsync($"http://127.0.0.1:{host.Port}/nowhere");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var upgrade = new ClientWebSocket();
        upgrade.Options.SetRequestHeader(IdeLockFile.AuthHeader, BridgeTestHost.LiveToken);
        await Assert.ThrowsAsync<WebSocketException>(
            () => upgrade.ConnectAsync(new Uri($"ws://127.0.0.1:{host.Port}/nowhere"), CancellationToken.None));
    }

    [Fact]
    public void ARouteCannotBeServedTwice()
    {
        Assert.Throws<ArgumentException>(
            () => host.AddRoute(LiveProtocol.RoutePath, BridgeTestHost.LiveToken, liveServer));
    }
}

/// <summary>The per editor endpoint descriptor: atomic writes, round trips and stale entries.</summary>
public class BridgeEndpointFileTests
{
    static string NewDirectory()
    {
        return Path.Combine(Path.GetTempPath(), "bonsai-mcp-tests", Path.GetRandomFileName());
    }

    static BridgeEndpointFile Endpoint(string directory, int pid)
    {
        return new BridgeEndpointFile
        {
            Directory = directory,
            Pid = pid,
            Port = 54321,
            AuthToken = BridgeTestHost.LiveToken,
            FilePath = @"C:\lab\examples\x.bonsai",
            WorkspaceFolders = [@"C:\lab", @"C:\other"],
            LockPort = 12345,
        };
    }

    [Fact]
    public void WriteRoundTripsEveryFieldAndLeavesNoTemporaryFile()
    {
        var directory = NewDirectory();
        try
        {
            var endpoint = Endpoint(directory, pid: 4242);
            endpoint.Write();
            Assert.Equal(Path.Combine(directory, "4242.json"), endpoint.EndpointFilePath);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));

            var read = BridgeEndpointFile.Read(endpoint.EndpointFilePath);
            Assert.NotNull(read);
            Assert.Equal(4242, read!.Pid);
            Assert.Equal(54321, read.Port);
            Assert.Equal(LiveProtocol.RoutePath, read.Route);
            Assert.Equal(BridgeTestHost.LiveToken, read.AuthToken);
            Assert.Equal(LiveProtocol.ProtocolVersion, read.ProtocolVersion);
            Assert.Equal(@"C:\lab\examples\x.bonsai", read.FilePath);
            Assert.Equal([@"C:\lab", @"C:\other"], read.WorkspaceFolders);
            Assert.Equal(12345, read.LockPort);
            Assert.Equal(endpoint.EndpointFilePath, read.EndpointFilePath);

            // The property names are the frozen ones, so the other end can read them.
            var json = JsonDocument.Parse(File.ReadAllText(endpoint.EndpointFilePath)).RootElement;
            Assert.Equal(4242, json.GetProperty(LiveProtocol.EndpointProperties.Pid).GetInt32());
            Assert.Equal(LiveProtocol.RoutePath, json.GetProperty(LiveProtocol.EndpointProperties.Route).GetString());
            Assert.Equal(12345, json.GetProperty(LiveProtocol.EndpointProperties.LockPort).GetInt32());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RewritingReplacesTheFileAndDeleteIsIdempotent()
    {
        var directory = NewDirectory();
        try
        {
            var endpoint = Endpoint(directory, pid: 4243);
            endpoint.Write();
            var moved = new BridgeEndpointFile
            {
                Directory = directory,
                Pid = 4243,
                Port = 55555,
                AuthToken = BridgeTestHost.LiveToken,
            };
            moved.Write();

            var read = BridgeEndpointFile.Read(endpoint.EndpointFilePath);
            Assert.Equal(55555, read!.Port);
            Assert.Equal(string.Empty, read.FilePath);
            Assert.Empty(read.WorkspaceFolders);
            Assert.Single(Directory.GetFiles(directory));

            endpoint.Delete();
            Assert.False(File.Exists(endpoint.EndpointFilePath));
            endpoint.Delete();
            Assert.Null(BridgeEndpointFile.Read(endpoint.EndpointFilePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void EnumerateDropsDeadAndRecycledPids()
    {
        var directory = NewDirectory();
        try
        {
            Endpoint(directory, Environment.ProcessId).Write();
            Endpoint(directory, int.MaxValue - 1).Write();
            File.WriteAllText(Path.Combine(directory, "junk.json"), "{not json");

            using var current = Process.GetCurrentProcess();
            var live = BridgeEndpointFile.Enumerate(directory, current.ProcessName);
            Assert.Single(live);
            Assert.Equal(Environment.ProcessId, live[0].Pid);

            // Our pid is alive but is not a Bonsai editor, so it reads as recycled and stale.
            Assert.Empty(BridgeEndpointFile.Enumerate(directory, LiveProtocol.EditorProcessName));
            Assert.False(BridgeEndpointFile.IsLiveEditor(int.MaxValue - 1, current.ProcessName));
            Assert.True(BridgeEndpointFile.IsLiveEditor(Environment.ProcessId, current.ProcessName));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void EnumerateIsEmptyWhenTheDirectoryIsMissing()
    {
        Assert.Empty(BridgeEndpointFile.Enumerate(NewDirectory()));
        Assert.Contains(LiveProtocol.EndpointDirectoryName, BridgeEndpointFile.DefaultDirectory());
    }
}

/// <summary>The client the daemon uses to call tools inside a running editor.</summary>
public class BridgeClientTests : IDisposable
{
    readonly McpServerCore liveServer;
    readonly IdeWebSocketHost host;

    public BridgeClientTests()
    {
        var failing = new ToolDefinition
        {
            Name = LiveProtocol.EditWorkflowTool,
            Description = LiveProtocol.EditWorkflowTool,
            InputSchemaJson = """{"type":"object","properties":{}}""",
            Handler = (parameters, cancellationToken) => throw new ToolException("the editor has no workflow open"),
        };
        liveServer = BridgeTestHost.ServerWith(
            BridgeTestHost.Tool(LiveProtocol.GetLiveWorkflowTool, () => "<WorkflowBuilder />"),
            failing);
        host = new IdeWebSocketHost(port: 0, BridgeTestHost.IdeToken, BridgeTestHost.ServerWith());
        host.AddRoute(LiveProtocol.RoutePath, BridgeTestHost.LiveToken, liveServer);
        host.Start();
    }

    public void Dispose()
    {
        host.Dispose();
        GC.SuppressFinalize(this);
    }

    BridgeEndpointFile Endpoint(int? port = null, int? protocolVersion = null)
    {
        return new BridgeEndpointFile
        {
            Directory = Path.GetTempPath(),
            Pid = Environment.ProcessId,
            Port = port ?? host.Port,
            AuthToken = BridgeTestHost.LiveToken,
            ProtocolVersion = protocolVersion ?? LiveProtocol.ProtocolVersion,
        };
    }

    [Fact]
    public async Task ListToolsCompletesTheHandshakeAndNamesTheLiveTools()
    {
        var client = new BridgeClient(Endpoint());
        var tools = await client.ListToolsAsync();
        var names = tools.Select(tool => tool!["name"]!.GetValue<string>()).ToList();
        Assert.Equal([LiveProtocol.GetLiveWorkflowTool, LiveProtocol.EditWorkflowTool], names);

        // Every call connects on its own, so a second one works with nothing held open.
        Assert.NotEmpty(await client.ListToolsAsync());
        Assert.Equal(new Uri($"ws://127.0.0.1:{host.Port}{LiveProtocol.RoutePath}"), client.Address);
    }

    [Fact]
    public async Task CallToolReturnsTheToolText()
    {
        var client = new BridgeClient(Endpoint());
        var result = await client.CallToolAsync(
            LiveProtocol.GetLiveWorkflowTool,
            new JsonObject { ["filePath"] = @"C:\lab\x.bonsai" });
        Assert.False(result.IsError);
        Assert.Equal("<WorkflowBuilder />", result.Text);
    }

    [Fact]
    public async Task AToolErrorComesBackAsAResultNotAnException()
    {
        var client = new BridgeClient(Endpoint());
        var result = await client.CallToolAsync(LiveProtocol.EditWorkflowTool);
        Assert.True(result.IsError);
        Assert.Equal("the editor has no workflow open", result.Text);
    }

    [Fact]
    public async Task TheWrongTokenIsRefusedWithAClearMessage()
    {
        var endpoint = new BridgeEndpointFile
        {
            Directory = Path.GetTempPath(),
            Pid = Environment.ProcessId,
            Port = host.Port,
            AuthToken = new string('f', 32),
        };
        var error = await Assert.ThrowsAsync<BridgeClientException>(
            () => new BridgeClient(endpoint, TimeSpan.FromSeconds(5)).ListToolsAsync());
        Assert.Contains("closed the connection", error.Message);
    }

    [Fact]
    public async Task ADeadEndpointFailsWithinTheTimeout()
    {
        var timeout = TimeSpan.FromSeconds(3);
        var client = new BridgeClient(Endpoint(port: BridgeTestHost.FreePort()), timeout);
        var started = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<BridgeClientException>(
            () => client.CallToolAsync(LiveProtocol.GetLiveWorkflowTool));
        started.Stop();

        Assert.True(started.Elapsed < timeout + TimeSpan.FromSeconds(5), $"the call took {started.Elapsed}");
        Assert.Contains(client.Address.ToString(), error.Message);
    }

    [Fact]
    public async Task AnEndpointOfAnotherProtocolVersionIsRefused()
    {
        var client = new BridgeClient(Endpoint(protocolVersion: LiveProtocol.ProtocolVersion + 1));
        var error = await Assert.ThrowsAsync<BridgeClientException>(() => client.ListToolsAsync());
        Assert.Contains("protocol", error.Message);
    }
}
