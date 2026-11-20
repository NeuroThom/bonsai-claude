using System.Text.Json;
using BonsaiMcp.Bridge.Mcp;
using BonsaiMcp.Knowledge;

namespace BonsaiMcp.Cli.Tools;

/// <summary>
/// The <c>getBonsaiKnowledge</c> tool: the shipped corpus of verified Bonsai behaviour. The
/// description is the working part of this file. A session that does not call this tool rediscovers
/// the same traps by running workflows, which costs far more than one lookup.
/// </summary>
static class KnowledgeTool
{
    public const string Description =
        "Verified Bonsai behaviour, curated: the rules and traps of workflow XML and xmlns, node "
        + "addressing, includes, subjects and scope, property mappings, file sinks, script extensions, "
        + "packages and environments, the editor and CLI, and Harp devices. Call this BEFORE writing or "
        + "editing a workflow, before writing a script extension, and before explaining why something "
        + "did not work: most Bonsai surprises are already known here, with a citation, and guessing "
        + "costs a run of the workflow. With no arguments it returns the primer that applies to every "
        + "Bonsai task plus the list of topics; with a short query such as \"subject scope\", "
        + "\"csvwriter path\" or \"C# 5\" it returns the few entries that match. Cheap and compact: a "
        + "call returns at most ten entries, never the whole corpus.";

    public static ToolDefinition Create()
    {
        return new ToolDefinition
        {
            Name = "getBonsaiKnowledge",
            Description = Description,
            InputSchemaJson = """
                {"type":"object","properties":{
                  "query":{"type":"string","description":"A topic, a few words, an error message or an entry id such as RT1. Omit it for the primer and the topic list."},
                  "limit":{"type":"integer","description":"How many entries to return (default 5, maximum 10)."},
                  "topics":{"type":"boolean","description":"Return only the list of topics and how many entries each has."}
                },"additionalProperties":false}
                """,
            Handler = (args, ct) => Task.FromResult(Run(args)),
        };
    }

    static string Run(JsonElement? args)
    {
        var query = GetString(args, "query");
        var limit = GetInt(args, "limit");
        var topics = GetBool(args, "topics") ?? false;
        return KnowledgeFormatter.Answer(query, limit, topics);
    }

    static string? GetString(JsonElement? args, string name)
    {
        return args is { ValueKind: JsonValueKind.Object } a
            && a.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    static bool? GetBool(JsonElement? args, string name)
    {
        return args is { ValueKind: JsonValueKind.Object } a
            && a.TryGetProperty(name, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;
    }

    static int? GetInt(JsonElement? args, string name)
    {
        return args is { ValueKind: JsonValueKind.Object } a
            && a.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number)
            ? number
            : null;
    }
}
