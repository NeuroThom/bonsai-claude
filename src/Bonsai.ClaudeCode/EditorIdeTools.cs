using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using BonsaiMcp.Bridge.Ide;
using BonsaiMcp.Bridge.Mcp;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Provides the tools the Claude Code command line interface expects from an IDE server,
    /// answered from the workflow open in this editor. Names and result shapes are fixed by the
    /// protocol, and results are JSON serialized into the text content, the way the first-party
    /// IDE extensions respond.
    /// </summary>
    static class EditorIdeTools
    {
        const string EmptySchema = @"{""type"":""object"",""properties"":{},""additionalProperties"":false}";

        /// <summary>
        /// Creates the IDE protocol tools over the specified source of editor state.
        /// </summary>
        /// <param name="state">A function returning the current snapshot of the open workflow.</param>
        /// <param name="selection">
        /// A function returning the workflow XML of the selected nodes, or an empty string if
        /// nothing is selected.
        /// </param>
        /// <returns>The sequence of tool definitions.</returns>
        public static IEnumerable<ToolDefinition> Create(Func<EditorWorkflowState> state, Func<string> selection)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (selection == null)
            {
                throw new ArgumentNullException(nameof(selection));
            }

            yield return new ToolDefinition
            {
                Name = "getOpenEditors",
                Description = "Get the workflow open in the Bonsai editor.",
                InputSchemaJson = EmptySchema,
                Handler = (args, cancellationToken) => Task.FromResult(GetOpenEditors(state())),
            };
            yield return new ToolDefinition
            {
                Name = "getWorkspaceFolders",
                Description = "Get the workspace folders of the Bonsai editor.",
                InputSchemaJson = EmptySchema,
                Handler = (args, cancellationToken) => Task.FromResult(GetWorkspaceFolders(state())),
            };
            yield return new ToolDefinition
            {
                Name = "getCurrentSelection",
                Description = "Get the workflow XML of the nodes selected in the Bonsai editor.",
                InputSchemaJson = EmptySchema,
                Handler = (args, cancellationToken) => Task.FromResult(IdeSelection.ToolResult(selection(), state().FilePath)),
            };
            yield return new ToolDefinition
            {
                Name = "getLatestSelection",
                Description = "Get the workflow XML of the nodes most recently selected in the Bonsai editor.",
                InputSchemaJson = EmptySchema,
                Handler = (args, cancellationToken) => Task.FromResult(IdeSelection.ToolResult(selection(), state().FilePath)),
            };
            yield return new ToolDefinition
            {
                Name = "checkDocumentDirty",
                Description = "Check whether the workflow has unsaved changes in the Bonsai editor.",
                InputSchemaJson = @"{""type"":""object"",""required"":[""filePath""],""properties"":{" +
                    @"""filePath"":{""type"":""string"",""description"":""Path of the workflow to check.""}" +
                    @"},""additionalProperties"":false}",
                Handler = (args, cancellationToken) => Task.FromResult(CheckDocumentDirty(state(), args)),
            };
            yield return new ToolDefinition
            {
                Name = "getDiagnostics",
                Description = "Get diagnostics for the open workflow (none are produced yet).",
                InputSchemaJson = @"{""type"":""object"",""properties"":{" +
                    @"""uri"":{""type"":""string"",""description"":""File to get diagnostics for; all files when omitted.""}" +
                    @"},""additionalProperties"":false}",
                Handler = (args, cancellationToken) => Task.FromResult("[]"),
            };
            yield return new ToolDefinition
            {
                Name = "openDiff",
                Description = "Open a diff view (not supported by the Bonsai editor; always rejected so the caller falls back to its own diff).",
                InputSchemaJson = @"{""type"":""object"",""properties"":{" +
                    @"""old_file_path"":{""type"":""string""},""new_file_path"":{""type"":""string""}," +
                    @"""new_file_contents"":{""type"":""string""},""tab_name"":{""type"":""string""}" +
                    @"},""additionalProperties"":true}",
                Handler = (args, cancellationToken) => Task.FromResult("DIFF_REJECTED"),
            };
            yield return new ToolDefinition
            {
                Name = "close_tab",
                Description = "Close a tab (no-op; the Bonsai editor has no tabs).",
                InputSchemaJson = @"{""type"":""object"",""properties"":{""tab_name"":{""type"":""string""}},""additionalProperties"":true}",
                Handler = (args, cancellationToken) => Task.FromResult("TAB_CLOSED"),
            };
            yield return new ToolDefinition
            {
                Name = "closeAllDiffTabs",
                Description = "Close all diff tabs (no-op; the Bonsai editor has no diff tabs).",
                InputSchemaJson = EmptySchema,
                Handler = (args, cancellationToken) => Task.FromResult("CLOSED_0_DIFF_TABS"),
            };
            yield return new ToolDefinition
            {
                Name = "saveDocument",
                Description = "Save a document (not supported; save in the Bonsai editor instead).",
                InputSchemaJson = @"{""type"":""object"",""properties"":{""filePath"":{""type"":""string""}},""additionalProperties"":true}",
                Handler = (args, cancellationToken) => Task.FromResult(new JsonObject
                {
                    ["success"] = false,
                    ["message"] = "the Claude Code plugin cannot save; save the workflow in the Bonsai editor",
                }.ToJsonString()),
            };
        }

        /// <summary>
        /// Returns the URI of the specified local file path.
        /// </summary>
        public static string FileUrl(string path)
        {
            return new Uri(path).AbsoluteUri;
        }

        static string GetOpenEditors(EditorWorkflowState state)
        {
            var tabs = new JsonArray();
            if (state.FilePath != null)
            {
                tabs.Add(new JsonObject
                {
                    ["uri"] = FileUrl(state.FilePath),
                    ["isActive"] = true,
                    ["label"] = state.FileName,
                    ["languageId"] = "xml",
                    ["isDirty"] = state.IsDirty,
                });
            }

            return new JsonObject { ["tabs"] = tabs }.ToJsonString();
        }

        static string GetWorkspaceFolders(EditorWorkflowState state)
        {
            var folders = new JsonArray();
            foreach (var path in state.WorkspaceFolders)
            {
                folders.Add(new JsonObject
                {
                    ["name"] = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)),
                    ["uri"] = FileUrl(path),
                    ["path"] = path,
                });
            }

            return new JsonObject
            {
                ["success"] = true,
                ["folders"] = folders,
                ["rootPath"] = state.WorkspaceFolders.Count > 0 ? state.WorkspaceFolders[0] : null,
            }.ToJsonString();
        }

        static string CheckDocumentDirty(EditorWorkflowState state, JsonElement? args)
        {
            string filePath = null;
            if (args.HasValue &&
                args.Value.ValueKind == JsonValueKind.Object &&
                args.Value.TryGetProperty("filePath", out JsonElement value) &&
                value.ValueKind == JsonValueKind.String)
            {
                filePath = value.GetString();
            }

            if (string.IsNullOrEmpty(filePath))
            {
                return new JsonObject
                {
                    ["success"] = false,
                    ["message"] = "checkDocumentDirty needs a filePath",
                }.ToJsonString();
            }

            if (state.FilePath == null ||
                !string.Equals(state.FilePath, Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase))
            {
                return new JsonObject
                {
                    ["success"] = false,
                    ["message"] = "the Bonsai editor does not have " + filePath + " open",
                }.ToJsonString();
            }

            return new JsonObject
            {
                ["success"] = true,
                ["filePath"] = state.FilePath,
                ["isDirty"] = state.IsDirty,
            }.ToJsonString();
        }
    }
}
