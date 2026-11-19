using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.Ide;
using BonsaiMcp.Bridge.JsonRpc;
using BonsaiMcp.Bridge.Mcp;

namespace BonsaiMcp.Bridge.Live;

/// <summary>
/// Thrown when the editor bridge cannot be reached, answers outside the protocol, or speaks another
/// revision of the contract. A tool that merely failed is not one of these: it comes back as a
/// <see cref="BridgeToolResult"/> with <see cref="BridgeToolResult.IsError"/> set.
/// </summary>
public sealed class BridgeClientException : Exception
{
    /// <summary>Creates the exception with a message meant to be shown to a user.</summary>
    public BridgeClientException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception over the transport fault that caused it.</summary>
    public BridgeClientException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The outcome of one <c>tools/call</c>: the text the tool returned, and whether the server marked
/// it as an error.
/// </summary>
/// <param name="IsError">True when the server returned the text as a tool error.</param>
/// <param name="Text">The text content of the result, with several parts joined by newlines.</param>
public sealed record BridgeToolResult(bool IsError, string Text);

/// <summary>
/// Calls the tools of a live bridge server inside a running editor, described by a
/// <see cref="BridgeEndpointFile"/>. Each call opens its own WebSocket, does the MCP handshake,
/// makes the one request and closes: the loopback handshake costs milliseconds and holding no
/// session removes every reconnect, editor restart and stale socket failure mode.
/// </summary>
public sealed class BridgeClient
{
    /// <summary>
    /// The time one call may take, handshake included, when the caller names none. It is deliberately
    /// longer than the editor side budget: the plugin marshals each call onto the user interface
    /// thread under a guard of about fifteen seconds, and that guard must be the one that fires, so a
    /// caller is never told the call timed out while the editor is still working on it.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    const string McpProtocolVersion = "2025-06-18";
    const int RequestId = 1;

    readonly BridgeEndpointFile endpoint;

    /// <summary>
    /// Prepares a client for <paramref name="endpoint"/>; nothing is connected until a call is made.
    /// </summary>
    public BridgeClient(BridgeEndpointFile endpoint, TimeSpan? timeout = null)
    {
        this.endpoint = endpoint;
        Timeout = timeout ?? DefaultTimeout;
        Address = new Uri("ws://127.0.0.1:" + endpoint.Port + endpoint.Route);
    }

    /// <summary>The time one call may take, handshake included.</summary>
    public TimeSpan Timeout { get; }

    /// <summary>The WebSocket address of the endpoint, port and route together.</summary>
    public Uri Address { get; }

    /// <summary>
    /// The entries of the server <c>tools/list</c> result, in the order the server lists them.
    /// </summary>
    public Task<JsonArray> ListToolsAsync(CancellationToken cancellationToken = default)
    {
        return CallAsync(async (channel, token) =>
        {
            var result = await RequestAsync(channel, "tools/list", null, token);
            if (result.ValueKind != JsonValueKind.Object
                || !result.TryGetProperty("tools", out var tools)
                || tools.ValueKind != JsonValueKind.Array)
            {
                throw new BridgeClientException($"{Address} answered tools/list without a tools array");
            }

            return (JsonArray)JsonNode.Parse(tools.GetRawText())!;
        }, cancellationToken);
    }

    /// <summary>
    /// Calls one tool and returns its result. A tool that failed comes back with
    /// <see cref="BridgeToolResult.IsError"/> set, never as an exception.
    /// </summary>
    public Task<BridgeToolResult> CallToolAsync(
        string name,
        JsonNode? arguments = null,
        CancellationToken cancellationToken = default)
    {
        return CallAsync(async (channel, token) =>
        {
            var parameters = new JsonObject { ["name"] = name };
            if (arguments != null)
            {
                parameters["arguments"] = arguments;
            }

            return ToolResult(await RequestAsync(channel, "tools/call", parameters, token));
        }, cancellationToken);
    }

    async Task<T> CallAsync<T>(Func<WebSocketChannel, CancellationToken, Task<T>> request, CancellationToken cancellationToken)
    {
        if (endpoint.ProtocolVersion != LiveProtocol.ProtocolVersion)
        {
            throw new BridgeClientException(
                $"the editor at {Address} speaks live bridge protocol {endpoint.ProtocolVersion}, this client speaks {LiveProtocol.ProtocolVersion}");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Timeout);
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("mcp");
        socket.Options.SetRequestHeader(IdeLockFile.AuthHeader, endpoint.AuthToken);
        try
        {
            try
            {
                await socket.ConnectAsync(Address, deadline.Token);
            }
            catch (Exception ex) when (ex is WebSocketException or IOException)
            {
                throw new BridgeClientException($"could not reach the editor bridge at {Address}: {ex.Message}", ex);
            }

            var channel = new WebSocketChannel(socket);
            await InitializeAsync(channel, deadline.Token);
            var result = await request(channel, deadline.Token);
            await CloseQuietlyAsync(socket);
            return result;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BridgeClientException(
                $"the editor bridge at {Address} did not answer within {Timeout.TotalSeconds:0.#} seconds", ex);
        }
    }

    async Task InitializeAsync(WebSocketChannel channel, CancellationToken cancellationToken)
    {
        var parameters = new JsonObject
        {
            ["protocolVersion"] = McpProtocolVersion,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject
            {
                ["name"] = McpServerCore.ServerName,
                ["version"] = McpServerCore.ServerVersion,
            },
        };
        await RequestAsync(channel, "initialize", parameters, cancellationToken);

        // The protocol forbids the server from pushing anything before this notification, so it is
        // sent even though this client holds the session only for the one request that follows.
        await channel.WriteAsync(JsonRpcDispatcher.Notification("notifications/initialized", null), cancellationToken);
    }

    async Task<JsonElement> RequestAsync(
        WebSocketChannel channel,
        string method,
        JsonNode? parameters,
        CancellationToken cancellationToken)
    {
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = RequestId,
            ["method"] = method,
        };
        if (parameters != null)
        {
            request["params"] = parameters;
        }

        await channel.WriteAsync(request.ToJsonString(), cancellationToken);
        while (true)
        {
            var message = await channel.ReadAsync(cancellationToken);
            if (message == null)
            {
                throw new BridgeClientException($"the editor bridge at {Address} closed the connection during {method}");
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(message);
            }
            catch (JsonException ex)
            {
                throw new BridgeClientException($"{Address} answered {method} with malformed JSON", ex);
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("id", out var id)
                    || id.ValueKind != JsonValueKind.Number
                    || !id.TryGetInt32(out var answered)
                    || answered != RequestId)
                {
                    // A notification, or an answer to something else; keep reading for ours.
                    continue;
                }

                if (root.TryGetProperty("error", out var error))
                {
                    throw new BridgeClientException($"{method} failed: {ErrorMessage(error)}");
                }

                return root.TryGetProperty("result", out var result) ? result.Clone() : default;
            }
        }
    }

    static string ErrorMessage(JsonElement error)
    {
        return error.ValueKind == JsonValueKind.Object
            && error.TryGetProperty("message", out var message)
            && message.ValueKind == JsonValueKind.String
            ? message.GetString()!
            : error.ToString();
    }

    static BridgeToolResult ToolResult(JsonElement result)
    {
        var isError = result.ValueKind == JsonValueKind.Object
            && result.TryGetProperty("isError", out var flag)
            && flag.ValueKind == JsonValueKind.True;

        var text = new StringBuilder();
        if (result.ValueKind == JsonValueKind.Object
            && result.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in content.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object
                    && part.TryGetProperty("text", out var value)
                    && value.ValueKind == JsonValueKind.String)
                {
                    if (text.Length > 0)
                    {
                        text.Append('\n');
                    }

                    text.Append(value.GetString());
                }
            }
        }

        return new BridgeToolResult(isError, text.ToString());
    }

    static async Task CloseQuietlyAsync(WebSocket socket)
    {
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", timeout.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }
}
