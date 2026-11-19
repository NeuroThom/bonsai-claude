using System.Text.Json;
using System.Text.Json.Nodes;

namespace BonsaiMcp.Bridge.JsonRpc;

/// <summary>A JSON-RPC method handler: params in, result node out (null for an empty result).</summary>
public delegate Task<JsonNode?> JsonRpcHandler(JsonElement? parameters, CancellationToken cancellationToken);

/// <summary>
/// Routes JSON-RPC 2.0 messages to named handlers. Requests get a response string; notifications and
/// unknown notification methods get null. Any fault becomes an error response, never an exception,
/// so one bad message cannot take the serving loop down.
/// </summary>
public sealed class JsonRpcDispatcher
{
    readonly Dictionary<string, JsonRpcHandler> handlers = [];

    /// <summary>Called with a line for the server log; wire to stderr, never stdout.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>Maps a method name to its handler, replacing any earlier mapping.</summary>
    public void Map(string method, JsonRpcHandler handler) => handlers[method] = handler;

    /// <summary>Handles one raw message and returns the response JSON, or null when none is due.</summary>
    public async Task<string?> HandleAsync(string json, CancellationToken cancellationToken)
    {
        JsonRpcMessage message;
        try
        {
            message = JsonRpcMessage.Parse(json);
        }
        catch (JsonException ex)
        {
            Log?.Invoke($"parse error: {ex.Message}");
            return ErrorResponse(null, JsonRpcErrorCode.ParseError, "Parse error");
        }

        if (message.Method == null)
        {
            return message.IsNotification
                ? null
                : ErrorResponse(message.Id, JsonRpcErrorCode.InvalidRequest, "Invalid request: no method");
        }

        if (!handlers.TryGetValue(message.Method, out var handler))
        {
            Log?.Invoke($"method not found: {message.Method}");
            return message.IsNotification
                ? null
                : ErrorResponse(message.Id, JsonRpcErrorCode.MethodNotFound, $"Method not found: {message.Method}");
        }

        try
        {
            var result = await handler(message.Params, cancellationToken);
            return message.IsNotification ? null : ResultResponse(message.Id, result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonRpcException ex)
        {
            Log?.Invoke($"{message.Method}: {ex.Message}");
            return message.IsNotification ? null : ErrorResponse(message.Id, ex.Code, ex.Message);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"{message.Method}: {ex}");
            return message.IsNotification
                ? null
                : ErrorResponse(message.Id, JsonRpcErrorCode.InternalError, $"Internal error: {ex.Message}");
        }
    }

    /// <summary>A server-initiated notification, for transports that push (the IDE bridge).</summary>
    public static string Notification(string method, JsonNode? parameters)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
        };
        if (parameters != null)
        {
            message["params"] = parameters;
        }

        return message.ToJsonString();
    }

    static string ResultResponse(JsonElement? id, JsonNode? result)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = IdNode(id),
            ["result"] = result ?? new JsonObject(),
        }.ToJsonString();
    }

    static string ErrorResponse(JsonElement? id, int code, string message)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = IdNode(id),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        }.ToJsonString();
    }

    static JsonNode? IdNode(JsonElement? id) => id is { } element ? JsonNode.Parse(element.GetRawText()) : null;
}
