using System.Text.Json;

namespace BonsaiMcp.Bridge.JsonRpc;

/// <summary>
/// One incoming JSON-RPC 2.0 message: a request (has an id) or a notification (no id).
/// Elements are cloned so they outlive the parsed document.
/// </summary>
public sealed class JsonRpcMessage
{
    /// <summary>The request id, or null for a notification.</summary>
    public JsonElement? Id { get; private init; }

    /// <summary>The method name, or null when the message carries none.</summary>
    public string? Method { get; private init; }

    /// <summary>The raw params element, or null when absent.</summary>
    public JsonElement? Params { get; private init; }

    /// <summary>True when the message has no id and so expects no response.</summary>
    public bool IsNotification => Id == null;

    /// <summary>Parses one message; throws <see cref="JsonException"/> on malformed input.</summary>
    public static JsonRpcMessage Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("message is not a JSON object");
        }

        return new JsonRpcMessage
        {
            Id = root.TryGetProperty("id", out var id) ? id.Clone() : null,
            Method = root.TryGetProperty("method", out var method) && method.ValueKind == JsonValueKind.String
                ? method.GetString()
                : null,
            Params = root.TryGetProperty("params", out var parameters) ? parameters.Clone() : null,
        };
    }
}

/// <summary>JSON-RPC 2.0 error codes used by the server.</summary>
public static class JsonRpcErrorCode
{
    /// <summary>The message is not valid JSON.</summary>
    public const int ParseError = -32700;

    /// <summary>The message is not a valid request object.</summary>
    public const int InvalidRequest = -32600;

    /// <summary>No handler is mapped for the method.</summary>
    public const int MethodNotFound = -32601;

    /// <summary>The params do not fit the method.</summary>
    public const int InvalidParams = -32602;

    /// <summary>The handler faulted.</summary>
    public const int InternalError = -32603;
}

/// <summary>Thrown by a handler to produce a JSON-RPC error response with a specific code.</summary>
public sealed class JsonRpcException(int code, string message) : Exception(message)
{
    /// <summary>The JSON-RPC error code to respond with.</summary>
    public int Code { get; } = code;
}
