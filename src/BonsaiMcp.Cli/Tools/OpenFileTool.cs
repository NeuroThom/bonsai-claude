using System.Text.Json;
using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.Mcp;
using BonsaiMcp.Editors;
using BonsaiMcp.Project;

namespace BonsaiMcp.Cli.Tools;

/// <summary>
/// The <c>openFile</c> tool, registered on both surfaces. The IDE protocol's text selection fields
/// (preview, startText, endText) are accepted and ignored: a workflow has no text cursor.
/// </summary>
static class OpenFileTool
{
    public static ToolDefinition Create(Func<IReadOnlyList<EditorInfo>> snapshot)
    {
        return new ToolDefinition
        {
            Name = "openFile",
            Description = "Open a .bonsai workflow in the Bonsai editor: focuses the editor that already "
                + "has it open, or launches the project's own Bonsai environment. Never starts a second "
                + "editor for the same file.",
            InputSchemaJson = """
                {"type":"object","required":["filePath"],"properties":{
                  "filePath":{"type":"string","description":"Path of the workflow to open."},
                  "makeFrontmost":{"type":"boolean","description":"Bring the editor window to the front (default true)."}
                },"additionalProperties":true}
                """,
            Handler = (args, ct) => Task.FromResult(Run(args, snapshot)),
        };
    }

    static string Run(JsonElement? args, Func<IReadOnlyList<EditorInfo>> snapshot)
    {
        var filePath = args is { ValueKind: JsonValueKind.Object } a
            && a.TryGetProperty("filePath", out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
        if (filePath == null)
        {
            throw new ToolException("openFile needs a filePath");
        }

        var makeFrontmost = args is { ValueKind: JsonValueKind.Object } b
            && b.TryGetProperty("makeFrontmost", out var front)
            && front.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? front.GetBoolean()
            : true;

        return Format(BonsaiLauncher.Open(filePath, snapshot(), makeFrontmost));
    }

    public static string Format(LaunchResult result)
    {
        var json = new JsonObject { ["success"] = result.Success };
        if (result.Action != null)
        {
            json["action"] = result.Action;
        }

        if (result.Pid != null)
        {
            json["pid"] = result.Pid;
        }

        if (result.BonsaiExe != null)
        {
            json["bonsaiExe"] = result.BonsaiExe;
        }

        if (result.Message != null)
        {
            json["message"] = result.Message;
        }

        return json.ToJsonString();
    }
}
