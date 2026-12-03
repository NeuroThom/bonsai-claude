using System.Text;
using System.Text.Json;
using BonsaiMcp.Bridge.JsonRpc;
using BonsaiMcp.Bridge.Mcp;
using BonsaiMcp.Cli.Live;
using BonsaiMcp.Cli.Tools;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Tests;

/// <summary>
/// Drives the MCP server exactly as the Claude Code CLI does over stdio: a stream of newline-delimited
/// JSON-RPC messages in, responses out. No editor runs in CI, so the editor snapshot is injected.
/// </summary>
public class McpServerTests
{
    static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    static string Fixture(string name) => Path.Combine(Fixtures, name);

    /// <summary>
    /// A bridge locator that finds no live editor, because its endpoint directory is one no editor
    /// writes to. Without it these tests read the workflow from whichever editor this machine
    /// happens to be running, which is a true answer but not the one under test.
    /// </summary>
    static BridgeLocator NoLiveEditors(IReadOnlyList<EditorInfo> editors)
    {
        var directory = Path.Combine(Path.GetTempPath(), "bonsai-mcp-tests", Path.GetRandomFileName());
        return new BridgeLocator(() => editors, directory, "bonsai-mcp-no-such-process");
    }

    /// <summary>Feeds the messages to a fresh server and returns one parsed response per request.</summary>
    static async Task<List<JsonElement>> RunSessionAsync(IReadOnlyList<EditorInfo> editors, params string[] messages)
    {
        var tools = new BonsaiTools(() => editors, NoLiveEditors(editors));
        var registry = new ToolRegistry();
        registry.AddRange(tools.CreateAll());
        var server = new McpServerCore(registry, "test instructions");

        var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", messages) + "\n"));
        var output = new MemoryStream();
        using (var channel = new StdioChannel(input, output))
        {
            await server.RunAsync(channel, CancellationToken.None);
        }

        var responses = new List<JsonElement>();
        foreach (var line in Encoding.UTF8.GetString(output.ToArray())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            responses.Add(JsonDocument.Parse(line).RootElement.Clone());
        }

        return responses;
    }

    const string Initialize = """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"0"}}}""";
    const string Initialized = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";

    static string ToolText(JsonElement response)
    {
        var result = response.GetProperty("result");
        Assert.False(result.GetProperty("isError").GetBoolean(),
            result.GetProperty("content")[0].GetProperty("text").GetString());
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    static string ToolError(JsonElement response)
    {
        var result = response.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    [Fact]
    public async Task InitializeNegotiatesVersionAndAnnouncesTools()
    {
        var responses = await RunSessionAsync([], Initialize, Initialized,
            """{"jsonrpc":"2.0","id":1,"method":"ping"}""");
        Assert.Equal(2, responses.Count);

        var result = responses[0].GetProperty("result");
        Assert.Equal("2025-06-18", result.GetProperty("protocolVersion").GetString());
        Assert.Equal("bonsai-mcp", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal("test instructions", result.GetProperty("instructions").GetString());
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));

        Assert.Equal(JsonValueKind.Object, responses[1].GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task UnknownProtocolVersionFallsBackToLatestSupported()
    {
        var responses = await RunSessionAsync([],
            """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2099-01-01"}}""");
        Assert.Equal("2025-06-18", responses[0].GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    [Fact]
    public async Task ToolsListReturnsTheBonsaiTools()
    {
        var responses = await RunSessionAsync([], Initialize, Initialized,
            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        var tools = responses[1].GetProperty("result").GetProperty("tools");
        var names = tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToList();
        Assert.Equal(
            new[] { "getBonsaiKnowledge", "getOpenWorkflows", "getWorkflow", "editWorkflow", "installPackage", "getOperatorCatalogue", "getOperator", "openFile" },
            names);
        foreach (var tool in tools.EnumerateArray())
        {
            Assert.False(string.IsNullOrEmpty(tool.GetProperty("description").GetString()));
            Assert.Equal("object", tool.GetProperty("inputSchema").GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task GetOpenWorkflowsSerialisesTheSnapshot()
    {
        var editor = new EditorInfo
        {
            Pid = 42,
            Title = "x.bonsai - Bonsai",
            FileName = "x.bonsai",
            FilePath = @"C:\lab\x.bonsai",
            Directory = @"C:\lab",
            IsDirty = true,
            IsActive = true,
        };
        var responses = await RunSessionAsync([editor], Initialize, Initialized,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"getOpenWorkflows","arguments":{}}}""");
        var list = JsonDocument.Parse(ToolText(responses[1])).RootElement;
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal(42, list[0].GetProperty("pid").GetInt32());
        Assert.Equal(@"C:\lab\x.bonsai", list[0].GetProperty("filePath").GetString());
        Assert.True(list[0].GetProperty("isDirty").GetBoolean());
        Assert.False(list[0].GetProperty("isRunning").GetBoolean());
    }

    [Fact]
    public async Task GetWorkflowOutlinesAnExplicitPath()
    {
        var call = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new { name = "getWorkflow", arguments = new { path = Fixture("includes.bonsai") } },
        });
        var responses = await RunSessionAsync([], Initialize, Initialized, call);
        var text = ToolText(responses[1]);
        Assert.StartsWith("workflow ", text);
        Assert.Contains("IncludeWorkflow", text);
    }

    [Fact]
    public async Task GetWorkflowDefaultsToTheActiveEditor()
    {
        var editor = new EditorInfo
        {
            Pid = 1,
            Title = "includes.bonsai - Bonsai",
            FileName = "includes.bonsai",
            FilePath = Fixture("includes.bonsai"),
            IsActive = true,
        };
        var responses = await RunSessionAsync([editor], Initialize, Initialized,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"getWorkflow"}}""");
        Assert.StartsWith("workflow ", ToolText(responses[1]));
    }

    [Fact]
    public async Task GetWorkflowXmlReturnsTheFileVerbatim()
    {
        var path = Fixture("includes.bonsai");
        var call = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new { name = "getWorkflow", arguments = new { path, format = "xml" } },
        });
        var responses = await RunSessionAsync([], Initialize, Initialized, call);
        Assert.Equal(File.ReadAllText(path), ToolText(responses[1]));
    }

    [Fact]
    public async Task GetWorkflowWithNoPathAndNoEditorIsAToolError()
    {
        var responses = await RunSessionAsync([], Initialize, Initialized,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"getWorkflow"}}""");
        Assert.Contains("no Bonsai editor", ToolError(responses[1]));
    }

    [Fact]
    public async Task MissingWorkflowFileIsAToolErrorNotAProtocolError()
    {
        var call = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new { name = "getWorkflow", arguments = new { path = Fixture("no-such.bonsai") } },
        });
        var responses = await RunSessionAsync([], Initialize, Initialized, call);
        Assert.Contains("not found", ToolError(responses[1]));
    }

    [Fact]
    public async Task UnknownToolIsAnInvalidParamsProtocolError()
    {
        var responses = await RunSessionAsync([], Initialize, Initialized,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"writeWorkflow"}}""");
        var error = responses[1].GetProperty("error");
        Assert.Equal(JsonRpcErrorCode.InvalidParams, error.GetProperty("code").GetInt32());
        Assert.Contains("writeWorkflow", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task CatalogueWithoutAProjectIsAToolError()
    {
        var call = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new { name = "getOperatorCatalogue", arguments = new { projectDir = Fixtures } },
        });
        var responses = await RunSessionAsync([], Initialize, Initialized, call);
        Assert.Contains("Bonsai.config", ToolError(responses[1]));
    }

    /// <summary>
    /// The knowledge tool needs no editor, no project and no arguments, which is what makes it safe
    /// to reach for first. Over the wire it answers from the assembly alone.
    /// </summary>
    [Fact]
    public async Task KnowledgeAnswersOverTheWireWithNoArguments()
    {
        var responses = await RunSessionAsync([], Initialize, Initialized,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"getBonsaiKnowledge","arguments":{}}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"getBonsaiKnowledge","arguments":{"query":"subject scope","limit":2}}}""");
        var primer = ToolText(responses[1]);
        Assert.StartsWith("Bonsai primer.", primer);
        Assert.Contains("topics: ", primer);

        var query = ToolText(responses[2]);
        Assert.Contains("RT1 [subjects, scope, errors]", query);
        Assert.Contains("source: ", query);
        Assert.Equal(2, query.Split("\nsource: ").Length - 1);
    }
}
