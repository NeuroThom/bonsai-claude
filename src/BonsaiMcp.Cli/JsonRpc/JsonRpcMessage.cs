using System.Text.Json;

namespace BonsaiMcp.Cli.JsonRpc;

/// <summary>
/// One incoming JSON-RPC 2.0 message: a request (has an id) or a notification (no id).
/// Elements are cloned so they outlive the parsed document.
/// </summary>
sealed class JsonRpcMessage
{
    /// <summary>The request id, or null for a notification.</summary>
    public JsonElement? Id { get; private init; }

    public string? Method { get; private init; }

    public JsonElement? Params { get; private init; }

    public bool IsNotification => Id == null;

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
static class JsonRpcErrorCode
{
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;
}

/// <summary>Thrown by a handler to produce a JSON-RPC error response with a specific code.</summary>
sealed class JsonRpcException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
