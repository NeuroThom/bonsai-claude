# bonsai-claude

Claude Code integration for the [Bonsai](https://bonsai-rx.org) visual programming editor.

`bonsai-mcp` is a small Windows tool with two jobs:

- `bonsai-mcp serve` runs in the background, watches for running Bonsai editors and registers itself
  with Claude Code the way the VS Code extension does, so `claude` can auto-detect Bonsai and sees
  which workflow is open on every prompt.
- `bonsai-mcp stdio` is an MCP server that Claude Code spawns per session. It exposes the open
  workflows, a token-efficient outline of any `.bonsai` file, the catalogue of operators installed in
  a project, and a way to open a workflow in the editor.

Status: early development. Bonsai 2.9.x, no editor changes required.

## Build

```
dotnet build
dotnet test
```
