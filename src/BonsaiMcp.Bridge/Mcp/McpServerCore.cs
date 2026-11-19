using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.JsonRpc;

namespace BonsaiMcp.Bridge.Mcp;

/// <summary>
/// The MCP server protocol over any <see cref="IJsonRpcChannel"/>: <c>initialize</c>,
/// <c>notifications/initialized</c>, <c>ping</c>, <c>tools/list</c> and <c>tools/call</c>.
/// Transport-specific tools and notifications are layered on by the host (stdio or IDE bridge).
/// </summary>
public sealed class McpServerCore
{
    /// <summary>The server name reported in the <c>initialize</c> result.</summary>
    public const string ServerName = "bonsai-mcp";

    /// <summary>Protocol revisions this server knows, newest first.</summary>
    static readonly string[] SupportedProtocolVersions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    readonly ToolRegistry registry;
    readonly string? instructions;

    /// <summary>Creates a server over the given tools, with optional MCP <c>instructions</c> for the client.</summary>
    public McpServerCore(ToolRegistry registry, string? instructions = null)
    {
        this.registry = registry;
        this.instructions = instructions;
        Dispatcher = new JsonRpcDispatcher();
        Dispatcher.Map("initialize", InitializeAsync);
        Dispatcher.Map("notifications/initialized", static (_, _) => Task.FromResult<JsonNode?>(null));
        Dispatcher.Map("notifications/cancelled", static (_, _) => Task.FromResult<JsonNode?>(null));
        Dispatcher.Map("ping", static (_, _) => Task.FromResult<JsonNode?>(new JsonObject()));
        Dispatcher.Map("tools/list", ListToolsAsync);
        Dispatcher.Map("tools/call", CallToolAsync);
    }

    /// <summary>Exposed so hosts can map extra methods and set the log sink.</summary>
    public JsonRpcDispatcher Dispatcher { get; }

    /// <summary>
    /// Raised for a channel right after its client sends <c>notifications/initialized</c>. This is
    /// the earliest moment the protocol allows server notifications, so the initial editor context
    /// push hooks here, never on raw connect.
    /// </summary>
    public event Func<IJsonRpcChannel, Task>? ClientInitialized;

    /// <summary>The server version reported in the <c>initialize</c> result.</summary>
    public static string ServerVersion { get; } =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Serves one peer until it disconnects or the token fires.</summary>
    public async Task RunAsync(IJsonRpcChannel channel, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? message;
            try
            {
                message = await channel.ReadAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (message == null)
            {
                break;
            }

            var response = await Dispatcher.HandleAsync(message, cancellationToken);
            if (response != null)
            {
                await channel.WriteAsync(response, cancellationToken);
            }

            if (ClientInitialized is { } initialized && IsInitializedNotification(message))
            {
                try
                {
                    await initialized(channel);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Dispatcher.Log?.Invoke($"ClientInitialized handler: {ex.Message}");
                }
            }
        }
    }

    static bool IsInitializedNotification(string message)
    {
        if (message.IndexOf("notifications/initialized", StringComparison.Ordinal) < 0)
        {
            return false;
        }

        try
        {
            return JsonRpcMessage.Parse(message).Method == "notifications/initialized";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    Task<JsonNode?> InitializeAsync(JsonElement? parameters, CancellationToken cancellationToken)
    {
        var requested = parameters is { } p
            && p.ValueKind == JsonValueKind.Object
            && p.TryGetProperty("protocolVersion", out var version)
            && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;
        var negotiated = requested != null && SupportedProtocolVersions.Contains(requested)
            ? requested
            : SupportedProtocolVersions[0];

        var result = new JsonObject
        {
            ["protocolVersion"] = negotiated,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject(),
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = ServerName,
                ["version"] = ServerVersion,
            },
        };
        if (instructions != null)
        {
            result["instructions"] = instructions;
        }

        return Task.FromResult<JsonNode?>(result);
    }

    Task<JsonNode?> ListToolsAsync(JsonElement? parameters, CancellationToken cancellationToken)
    {
        var tools = new JsonArray();
        foreach (var tool in registry.Tools)
        {
            tools.Add(tool.ToListEntry());
        }

        return Task.FromResult<JsonNode?>(new JsonObject { ["tools"] = tools });
    }

    async Task<JsonNode?> CallToolAsync(JsonElement? parameters, CancellationToken cancellationToken)
    {
        if (parameters is not { ValueKind: JsonValueKind.Object } call
            || !call.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String)
        {
            throw new JsonRpcException(JsonRpcErrorCode.InvalidParams, "tools/call needs a tool name");
        }

        var name = nameElement.GetString()!;
        var tool = registry.Find(name)
            ?? throw new JsonRpcException(JsonRpcErrorCode.InvalidParams, $"Unknown tool: {name}");

        JsonElement? arguments = call.TryGetProperty("arguments", out var args) ? args : null;
        try
        {
            var text = await tool.Handler(arguments, cancellationToken);
            return ToolResult(text, isError: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ToolException ex)
        {
            return ToolResult(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            Dispatcher.Log?.Invoke($"tools/call {name}: {ex}");
            return ToolResult($"{name} failed: {ex.Message}", isError: true);
        }
    }

    static JsonObject ToolResult(string text, bool isError)
    {
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject
            {
                ["type"] = "text",
                ["text"] = text,
            }),
            ["isError"] = isError,
        };
    }
}
