# bonsai-claude

bonsai-claude connects [Claude Code](https://code.claude.com/docs) to the [Bonsai](https://bonsai-rx.org) visual programming editor. A Claude Code session can see which workflows are open in the editor, read a compact outline of any workflow file, look up the operators installed in a Bonsai project, and open a workflow in the editor.

The project has two parts:

- **bonsai-mcp**: a Windows command line tool. It provides a Model Context Protocol (MCP) tool server which Claude Code starts for each session, and an IDE bridge which lets Claude Code detect running Bonsai editors and attach the active workflow to every prompt. It works with released versions of Bonsai 2.9.x and requires no changes to the editor. See [bonsai-mcp](articles/bonsai-mcp.md).
- **Bonsai.ClaudeCode**: an editor plugin which adds a `Claude Code` command to the `Tools` menu of the workflow editor and opens a Claude Code session in a window owned by the editor. See [Claude Code Plugin](articles/claude-code-plugin.md).

The plugin is built on a new editor plugin extension point, described in [Editor Plugins](articles/editor-plugins.md). That extension point is not yet part of a Bonsai release: it currently lives on the `editor-extensions` branch of the [NeuroThom/bonsai](https://github.com/NeuroThom/bonsai/tree/editor-extensions) fork, pending an upstream proposal.

> [!NOTE]
> bonsai-claude is in early development. Everything it exposes is read-only: no command or tool edits or saves a workflow.

## Requirements

- Windows, with the .NET 8 runtime. Building from source needs the .NET 10 SDK, which `global.json` pins.
- Bonsai 2.9.x, either the global installation (`%LOCALAPPDATA%\Bonsai\Bonsai.exe`) or a per-project `.bonsai` environment.
- Claude Code: the command line interface, the VS Code extension or the desktop app.

## Quick start

1. Build the command line tool and install it. It is a .NET tool, not yet published to nuget.org, so the package comes from a local build:

   ```powershell
   dotnet pack src\BonsaiMcp.Cli\BonsaiMcp.Cli.csproj --configuration Release --output artifacts\package
   dotnet tool install --global --add-source artifacts\package bonsai-mcp
   ```

   `bonsai-mcp` is then on the `PATH`.

2. Register the tool server with Claude Code. User scope makes it available in every project:

   ```powershell
   claude mcp add --scope user bonsai -- bonsai-mcp stdio
   ```

   Running `claude mcp list` should report `bonsai` as connected.

3. Start the IDE bridge in a separate terminal:

   ```powershell
   bonsai-mcp serve
   ```

4. Open a workflow in the Bonsai editor. Start `claude` from a terminal in the project folder, type `/ide` and select `Bonsai`. The input line shows the name of the active workflow, and the model can call the Bonsai tools, for example to describe what the open workflow does.

The [bonsai-mcp](articles/bonsai-mcp.md) article describes each step, the tools and the commands in detail.
