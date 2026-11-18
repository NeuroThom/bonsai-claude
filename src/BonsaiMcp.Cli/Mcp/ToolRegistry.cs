using System.Text.Json;
using System.Text.Json.Nodes;

namespace BonsaiMcp.Cli.Mcp;

/// <summary>Thrown by a tool handler; becomes a tool result with <c>isError: true</c>, not a protocol error.</summary>
sealed class ToolException(string message) : Exception(message);

/// <summary>
/// One MCP tool: metadata for <c>tools/list</c> and the handler <c>tools/call</c> invokes. The result
/// is plain text (the formatters already write for a language model); JSON results are passed as a
/// serialised string, the way the Claude Code IDE servers do.
/// </summary>
sealed record ToolDefinition
{
    public required string Name { get; init; }

    public required string Description { get; init; }

    /// <summary>The input schema as a JSON Schema object, written as raw JSON.</summary>
    public required string InputSchemaJson { get; init; }

    public required Func<JsonElement?, CancellationToken, Task<string>> Handler { get; init; }

    public JsonObject ToListEntry()
    {
        return new JsonObject
        {
            ["name"] = Name,
            ["description"] = Description,
            ["inputSchema"] = JsonNode.Parse(InputSchemaJson),
        };
    }
}

/// <summary>The tools one server exposes, in registration order.</summary>
sealed class ToolRegistry
{
    readonly List<ToolDefinition> tools = [];
    readonly Dictionary<string, ToolDefinition> byName = [];

    public IReadOnlyList<ToolDefinition> Tools => tools;

    public void Add(ToolDefinition tool)
    {
        byName.Add(tool.Name, tool);
        tools.Add(tool);
    }

    public void AddRange(IEnumerable<ToolDefinition> definitions)
    {
        foreach (var tool in definitions)
        {
            Add(tool);
        }
    }

    public ToolDefinition? Find(string name) => byName.GetValueOrDefault(name);
}
