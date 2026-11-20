# bonsai-claude

Claude Code integration for the [Bonsai](https://bonsai-rx.org) visual programming editor.

`bonsai-mcp` is a small Windows tool with two jobs:

- `bonsai-mcp serve` runs in the background, watches for running Bonsai editors and registers itself
  with Claude Code the way the VS Code extension does, so `claude` can auto-detect Bonsai and sees
  which workflow is open on every prompt.
- `bonsai-mcp stdio` is an MCP server that Claude Code spawns per session. It exposes the open
  workflows, a token-efficient outline of any `.bonsai` file, the catalogue of operators installed in
  a project, and a way to open a workflow in the editor.

Status: early development. Bonsai 2.9.x, no editor changes required. Read-only in v1: nothing edits
or saves workflows.

## Requirements

- Windows, .NET 8 runtime (SDK 10 to build; `global.json` pins it).
- Bonsai 2.9.x, either the global install (`%LOCALAPPDATA%\Bonsai\Bonsai.exe`) or per-project
  `.bonsai` environments.
- Claude Code (CLI, VS Code extension or desktop app).

## Install

`bonsai-mcp` is a .NET tool. It is not published to nuget.org yet, so build the package and install
it from the local output:

```
dotnet pack src\BonsaiMcp.Cli\BonsaiMcp.Cli.csproj --configuration Release --output artifacts\package
dotnet tool install --global --add-source artifacts\package bonsai-mcp
```

`bonsai-mcp` is then on the `PATH` and `bonsai-mcp doctor` reports the environment. Later versions
go in with `dotnet tool update --global --add-source artifacts\package bonsai-mcp`, and
`dotnet tool uninstall --global bonsai-mcp` removes it. A running `bonsai-mcp stdio` or
`bonsai-mcp serve` holds the installed files open, so stop or restart the Claude Code sessions that
spawned them before updating.

## Build

```
dotnet build
dotnet test
```

The editor plugin (`Bonsai.ClaudeCode`) needs a local build of the bonsai-rx fork; see
[the plugin article](docs/articles/claude-code-plugin.md). Without it, build and test everything
else through the solution filter that CI uses:

```
dotnet build bonsai-claude.ci.slnf
dotnet test bonsai-claude.ci.slnf
```

## Set up with Claude Code

Register the MCP tool server once (user scope makes it available in every project):

```
claude mcp add --scope user bonsai -- bonsai-mcp stdio
```

`claude mcp list` should then show `bonsai: ... - Connected`. The tools appear to the model as
`mcp__bonsai__getOpenWorkflows` and friends; no daemon is needed for them, detection runs inside the
stdio server.

For the IDE-style integration (auto-detection plus "the user opened this workflow" context pushed to
the session), run the bridge daemon:

```
bonsai-mcp serve            # foreground, Ctrl+C to stop
bonsai-mcp serve --detach   # background daemon
```

Then connect from a Claude Code session with `/ide` and pick "Bonsai". To connect automatically
without `/ide`, set `CLAUDE_CODE_SSE_PORT=35701` and `ENABLE_IDE_INTEGRATION=true` in the shell you
start `claude` from. Inside a VS Code terminal those variables already point at VS Code, so use
`/ide` there instead.

Note: Claude Code only exposes `getDiagnostics` from IDE servers to the model, which is why the
Bonsai tools live on the separate `stdio` registration. The daemon's value is auto-detection and the
active-file context.

## Commands

- `bonsai-mcp list [--json] [--watch] [--windows]`: the running Bonsai editors and the workflow,
  dirty, running and active state of each.
- `bonsai-mcp outline <file.bonsai> [--xml] [--no-includes] [--no-props] [--depth n]`: compact
  one-line-per-node outline of a workflow (about 30% of the XML size, includes expanded inline).
- `bonsai-mcp scan <dir> [--namespace ns] [--filter text] [--category c] [--operator name] [--all]
  [--refresh] [--errors]`: the operator catalogue of a Bonsai project, read from its
  `.bonsai\Bonsai.config` packages.
- `bonsai-mcp open <file.bonsai> [--no-focus] [--bonsai-exe <path>]`: focus the editor that has the
  file open, or launch the project's Bonsai environment. Never starts a second editor for the same
  file.
- `bonsai-mcp stdio [--verbose]`: the MCP server Claude Code spawns.
- `bonsai-mcp serve [--port n] [--workspace dir] [--verbose] [--detach]`: the IDE bridge daemon
  (lock file in `~/.claude/ide` plus a loopback WebSocket, auth token checked on every connection).
- `bonsai-mcp doctor`: environment report (lock directory, port, Bonsai.exe, running editors).

## MCP tools

On the `bonsai` server (what the model uses):

- `getOpenWorkflows`: the running editors as JSON (path, dirty, running, active, project and git
  roots).
- `getWorkflow {path?, format?, resolveIncludes?, maxDepth?, includeProperties?}`: outline (default)
  or raw XML of a workflow; without a path, the active editor's workflow.
- `getOperatorCatalogue {projectDir?, workflowPath?, filter?, namespace?, category?, refresh?}`:
  namespace index when unfiltered, matching operators one per line otherwise.
- `getOperator {name, projectDir?}`: one operator's properties, defaults, enum values, xmlns and the
  XML form to paste into a workflow.
- `openFile {filePath, makeFrontmost?}`: focus or launch the editor on a workflow.

## How detection works

The Bonsai editor UI is a child process launched with `--@pipe` whose working directory is the
workflow directory. `bonsai-mcp` finds those processes, reads their working directory and command
line from the process environment block, and parses the main window title
(`<file>.bonsai[*][ (Running)] - Bonsai`) for the file name, dirty and running flags. The project
root is the nearest ancestor with a `.bonsai\Bonsai.config`. No code is injected into the editor and
no package code ever executes during catalogue scans (metadata-only reflection).

## Verification notes

Verified against Claude Code CLI 2.1.318 on 2026-11-18, end to end with a live Bonsai editor: the
CLI auto-connects (`--ide` and `/ide`), the input line shows the active workflow chip
("In multi-speaker.bonsai") and the model answers "which file is open" from the attached context.

- The CLI connects with WebSocket subprotocol `mcp` and aborts the handshake unless the server
  echoes it (RFC 6455); it authenticates with the `X-Claude-Code-Ide-Authorization` header and
  sends an `ide_connected` notification after connecting.
- Server notifications before the client's `notifications/initialized` break the connection; the
  initial context push must wait for it.
- The CLI registers its `selection_changed` handler after the connection settles, so a one-shot
  push can be lost; the daemon re-broadcasts the active context every 10 seconds.
- E1: an empty-selection `selection_changed` with a `filePath` yields the opened-file context and
  the input chip. E2: IDE servers only expose `getDiagnostics` to the model (confirmed in a live
  session), hence the separate `stdio` registration for the Bonsai tools. E5: print mode (`-p`)
  never attempts an IDE connection, with or without `--ide` and the env vars; auto-connect is an
  interactive feature.
- Still to check: E3 oversized results, E4 CLI tolerance of a lock whose pid is alive but not an
  IDE, E6 `at_mentioned`.
