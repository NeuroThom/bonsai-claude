using System.Text.Json;
using System.Text.Json.Nodes;

namespace BonsaiMcp.Bridge.Mcp;

/// <summary>Thrown by a tool handler; becomes a tool result with <c>isError: true</c>, not a protocol error.</summary>
public sealed class ToolException(string message) : Exception(message);

/// <summary>
/// One MCP tool: metadata for <c>tools/list</c> and the handler <c>tools/call</c> invokes. The result
/// is plain text (the formatters already write for a language model); JSON results are passed as a
/// serialised string, the way the Claude Code IDE servers do.
/// </summary>
public sealed record ToolDefinition
{
    /// <summary>The tool name, unique within a registry.</summary>
    public required string Name { get; init; }

    /// <summary>The description shown to the client in <c>tools/list</c>.</summary>
    public required string Description { get; init; }

    /// <summary>The input schema as a JSON Schema object, written as raw JSON.</summary>
    public required string InputSchemaJson { get; init; }

    /// <summary>Runs the tool: arguments in, text result out; throw <see cref="ToolException"/> for a tool error.</summary>
    public required Func<JsonElement?, CancellationToken, Task<string>> Handler { get; init; }

    /// <summary>The entry for this tool in a <c>tools/list</c> result.</summary>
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
public sealed class ToolRegistry
{
    readonly List<ToolDefinition> tools = [];
    readonly Dictionary<string, ToolDefinition> byName = [];

    /// <summary>The registered tools, in registration order.</summary>
    public IReadOnlyList<ToolDefinition> Tools => tools;

    /// <summary>Registers a tool; throws when the name is already taken.</summary>
    public void Add(ToolDefinition tool)
    {
        byName.Add(tool.Name, tool);
        tools.Add(tool);
    }

    /// <summary>Registers several tools in order.</summary>
    public void AddRange(IEnumerable<ToolDefinition> definitions)
    {
        foreach (var tool in definitions)
        {
            Add(tool);
        }
    }

    /// <summary>The tool with the given name, or null.</summary>
    public ToolDefinition? Find(string name) => byName.TryGetValue(name, out var tool) ? tool : null;
}
