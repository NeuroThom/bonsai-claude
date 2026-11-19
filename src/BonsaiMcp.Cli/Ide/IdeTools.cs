using System.Text.Json;
using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.Mcp;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Cli.Ide;

/// <summary>
/// The tools the Claude Code CLI expects from an IDE server. Names and result shapes are fixed by
/// the protocol; results are JSON serialised into the text content, the way the first-party IDE
/// extensions respond. Bonsai has no text selection, so the selection tools answer "nothing selected"
/// and the active-file context flows through the <c>selection_changed</c> notification instead.
/// </summary>
sealed class IdeTools
{
    const string EmptySchema = """{"type":"object","properties":{},"additionalProperties":false}""";

    readonly Func<IReadOnlyList<EditorInfo>> snapshot;
    readonly IReadOnlyList<string> extraWorkspaceFolders;

    public IdeTools(Func<IReadOnlyList<EditorInfo>> snapshot, IReadOnlyList<string>? extraWorkspaceFolders = null)
    {
        this.snapshot = snapshot;
        this.extraWorkspaceFolders = extraWorkspaceFolders ?? [];
    }

    /// <summary>The distinct workspace folders of the current editors plus the configured extras.</summary>
    public IReadOnlyList<string> WorkspaceFolders(IReadOnlyList<EditorInfo>? editors = null)
    {
        editors ??= snapshot();
        return editors
            .Select(e => e.WorkspaceFolder)
            .Where(f => f != null)
            .Select(f => f!)
            .Concat(extraWorkspaceFolders)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string FileUrl(string path) => new Uri(path).AbsoluteUri;

    public IEnumerable<ToolDefinition> CreateAll()
    {
        yield return new ToolDefinition
        {
            Name = "getOpenEditors",
            Description = "Get the list of open workflows in the Bonsai editor.",
            InputSchemaJson = EmptySchema,
            Handler = (args, ct) => Task.FromResult(GetOpenEditors()),
        };
        yield return new ToolDefinition
        {
            Name = "getWorkspaceFolders",
            Description = "Get the workspace folders of the open Bonsai projects.",
            InputSchemaJson = EmptySchema,
            Handler = (args, ct) => Task.FromResult(GetWorkspaceFolders()),
        };
        yield return new ToolDefinition
        {
            Name = "getCurrentSelection",
            Description = "Get the current text selection (Bonsai has none).",
            InputSchemaJson = EmptySchema,
            Handler = (args, ct) => Task.FromResult(NoSelection()),
        };
        yield return new ToolDefinition
        {
            Name = "getLatestSelection",
            Description = "Get the latest text selection (Bonsai has none).",
            InputSchemaJson = EmptySchema,
            Handler = (args, ct) => Task.FromResult(NoSelection()),
        };
        yield return new ToolDefinition
        {
            Name = "checkDocumentDirty",
            Description = "Check whether a workflow has unsaved changes in the Bonsai editor.",
            InputSchemaJson = """
                {"type":"object","required":["filePath"],"properties":{
                  "filePath":{"type":"string","description":"Path of the workflow to check."}
                },"additionalProperties":false}
                """,
            Handler = (args, ct) => Task.FromResult(CheckDocumentDirty(args)),
        };
        yield return new ToolDefinition
        {
            Name = "getDiagnostics",
            Description = "Get diagnostics for open workflows (none are produced yet).",
            InputSchemaJson = """
                {"type":"object","properties":{
                  "uri":{"type":"string","description":"File to get diagnostics for; all files when omitted."}
                },"additionalProperties":false}
                """,
            Handler = (args, ct) => Task.FromResult("[]"),
        };
        yield return new ToolDefinition
        {
            Name = "openDiff",
            Description = "Open a diff view (not supported by the Bonsai editor; always rejected so the caller falls back to its own diff).",
            InputSchemaJson = """
                {"type":"object","properties":{
                  "old_file_path":{"type":"string"},
                  "new_file_path":{"type":"string"},
                  "new_file_contents":{"type":"string"},
                  "tab_name":{"type":"string"}
                },"additionalProperties":true}
                """,
            Handler = (args, ct) => Task.FromResult("DIFF_REJECTED"),
        };
        yield return new ToolDefinition
        {
            Name = "close_tab",
            Description = "Close a tab (no-op; the Bonsai editor has no tabs).",
            InputSchemaJson = """
                {"type":"object","properties":{"tab_name":{"type":"string"}},"additionalProperties":true}
                """,
            Handler = (args, ct) => Task.FromResult("TAB_CLOSED"),
        };
        yield return new ToolDefinition
        {
            Name = "closeAllDiffTabs",
            Description = "Close all diff tabs (no-op; the Bonsai editor has no diff tabs).",
            InputSchemaJson = EmptySchema,
            Handler = (args, ct) => Task.FromResult("CLOSED_0_DIFF_TABS"),
        };
        yield return new ToolDefinition
        {
            Name = "saveDocument",
            Description = "Save a document (not supported; save in the Bonsai editor instead).",
            InputSchemaJson = """
                {"type":"object","properties":{"filePath":{"type":"string"}},"additionalProperties":true}
                """,
            Handler = (args, ct) => Task.FromResult(Json(new JsonObject
            {
                ["success"] = false,
                ["message"] = "bonsai-mcp cannot save; save the workflow in the Bonsai editor",
            })),
        };
    }

    string GetOpenEditors()
    {
        var tabs = new JsonArray();
        foreach (var editor in snapshot())
        {
            if (editor.FilePath == null)
            {
                continue;
            }

            tabs.Add(new JsonObject
            {
                ["uri"] = FileUrl(editor.FilePath),
                ["isActive"] = editor.IsActive,
                ["label"] = editor.FileName,
                ["languageId"] = "xml",
                ["isDirty"] = editor.IsDirty,
            });
        }

        return Json(new JsonObject { ["tabs"] = tabs });
    }

    string GetWorkspaceFolders()
    {
        var folders = new JsonArray();
        var paths = WorkspaceFolders();
        foreach (var path in paths)
        {
            folders.Add(new JsonObject
            {
                ["name"] = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)),
                ["uri"] = FileUrl(path),
                ["path"] = path,
            });
        }

        return Json(new JsonObject
        {
            ["success"] = true,
            ["folders"] = folders,
            ["rootPath"] = paths.Count > 0 ? paths[0] : null,
        });
    }

    static string NoSelection()
    {
        return Json(new JsonObject
        {
            ["success"] = false,
            ["message"] = "the Bonsai editor has no text selection",
        });
    }

    string CheckDocumentDirty(JsonElement? args)
    {
        var filePath = args is { ValueKind: JsonValueKind.Object } a
            && a.TryGetProperty("filePath", out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
        if (filePath == null)
        {
            return Json(new JsonObject { ["success"] = false, ["message"] = "checkDocumentDirty needs a filePath" });
        }

        var editor = snapshot().FirstOrDefault(e =>
            string.Equals(e.FilePath, Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase));
        return editor == null
            ? Json(new JsonObject
            {
                ["success"] = false,
                ["message"] = $"no Bonsai editor has {filePath} open",
            })
            : Json(new JsonObject
            {
                ["success"] = true,
                ["filePath"] = editor.FilePath,
                ["isDirty"] = editor.IsDirty,
            });
    }

    static string Json(JsonNode node) => node.ToJsonString();
}
