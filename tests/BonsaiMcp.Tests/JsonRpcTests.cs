using System.Text.Json;
using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.JsonRpc;

namespace BonsaiMcp.Tests;

public class JsonRpcTests
{
    static JsonRpcDispatcher EchoDispatcher()
    {
        var dispatcher = new JsonRpcDispatcher();
        dispatcher.Map("echo", (parameters, _) => Task.FromResult<JsonNode?>(
            parameters is { } p ? JsonNode.Parse(p.GetRawText()) : new JsonObject()));
        dispatcher.Map("boom", (_, _) => throw new InvalidOperationException("kaput"));
        dispatcher.Map("teapot", (_, _) => throw new JsonRpcException(418, "I'm a teapot"));
        return dispatcher;
    }

    static async Task<JsonElement> HandleAsync(JsonRpcDispatcher dispatcher, string message)
    {
        var response = await dispatcher.HandleAsync(message, CancellationToken.None);
        Assert.NotNull(response);
        return JsonDocument.Parse(response).RootElement.Clone();
    }

    [Fact]
    public async Task RequestGetsResultWithMatchingId()
    {
        var response = await HandleAsync(EchoDispatcher(), """{"jsonrpc":"2.0","id":7,"method":"echo","params":{"a":1}}""");
        Assert.Equal(7, response.GetProperty("id").GetInt32());
        Assert.Equal(1, response.GetProperty("result").GetProperty("a").GetInt32());
    }

    [Fact]
    public async Task StringIdIsEchoedBack()
    {
        var response = await HandleAsync(EchoDispatcher(), """{"jsonrpc":"2.0","id":"abc","method":"echo"}""");
        Assert.Equal("abc", response.GetProperty("id").GetString());
    }

    [Fact]
    public async Task UnknownRequestMethodIsMethodNotFound()
    {
        var response = await HandleAsync(EchoDispatcher(), """{"jsonrpc":"2.0","id":1,"method":"nope"}""");
        Assert.Equal(JsonRpcErrorCode.MethodNotFound, response.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task MalformedJsonIsParseErrorWithNullId()
    {
        var response = await HandleAsync(EchoDispatcher(), "{not json");
        Assert.Equal(JsonRpcErrorCode.ParseError, response.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, response.GetProperty("id").ValueKind);
    }

    [Fact]
    public async Task RequestWithoutMethodIsInvalidRequest()
    {
        var response = await HandleAsync(EchoDispatcher(), """{"jsonrpc":"2.0","id":2}""");
        Assert.Equal(JsonRpcErrorCode.InvalidRequest, response.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task NotificationsGetNoResponseEvenWhenUnknownOrFailing()
    {
        var dispatcher = EchoDispatcher();
        Assert.Null(await dispatcher.HandleAsync("""{"jsonrpc":"2.0","method":"echo"}""", CancellationToken.None));
        Assert.Null(await dispatcher.HandleAsync("""{"jsonrpc":"2.0","method":"nope"}""", CancellationToken.None));
        Assert.Null(await dispatcher.HandleAsync("""{"jsonrpc":"2.0","method":"boom"}""", CancellationToken.None));
    }

    [Fact]
    public async Task HandlerExceptionBecomesInternalError()
    {
        var response = await HandleAsync(EchoDispatcher(), """{"jsonrpc":"2.0","id":3,"method":"boom"}""");
        var error = response.GetProperty("error");
        Assert.Equal(JsonRpcErrorCode.InternalError, error.GetProperty("code").GetInt32());
        Assert.Contains("kaput", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task JsonRpcExceptionKeepsItsCode()
    {
        var response = await HandleAsync(EchoDispatcher(), """{"jsonrpc":"2.0","id":4,"method":"teapot"}""");
        Assert.Equal(418, response.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task StdioChannelRoundTripsMessagesAndSkipsBlankLines()
    {
        var input = new MemoryStream("""{"jsonrpc":"2.0","id":1,"method":"ping"}"""u8.ToArray()
            .Concat("\n\n"u8.ToArray())
            .Concat("""{"jsonrpc":"2.0","method":"note"}"""u8.ToArray())
            .Concat("\n"u8.ToArray())
            .ToArray());
        var output = new MemoryStream();
        using (var channel = new StdioChannel(input, output))
        {
            Assert.Equal("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", await channel.ReadAsync(CancellationToken.None));
            await channel.WriteAsync("""{"jsonrpc":"2.0","id":1,"result":{}}""", CancellationToken.None);
            Assert.Equal("""{"jsonrpc":"2.0","method":"note"}""", await channel.ReadAsync(CancellationToken.None));
            Assert.Null(await channel.ReadAsync(CancellationToken.None));
        }

        var written = System.Text.Encoding.UTF8.GetString(output.ToArray());
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}\n", written);
    }
}
