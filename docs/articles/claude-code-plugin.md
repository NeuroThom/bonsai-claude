# Claude Code Plugin

The `Bonsai.ClaudeCode` plugin lets you work with Claude Code without leaving the Bonsai editor. It adds a `Claude Code` command to the `Tools` menu, which opens a Claude Code session in an editor tool window, docked along the bottom of the workflow by default. The session starts in the folder of the open workflow and connects to an IDE bridge hosted inside the editor, so Claude Code knows which workflow you are working on without any separate process.

> [!WARNING]
> The plugin requires an editor built from the `editor-extensions` branch of the [NeuroThom/bonsai](https://github.com/NeuroThom/bonsai/tree/editor-extensions) fork, which adds the [editor plugin](editor-plugins.md) extension point and the services the panel uses. Released versions of Bonsai do not load it.

## Requirements

- Windows 10 version 1809 or later, for the Windows pseudo console the terminal is built on.
- The Microsoft Edge WebView2 Runtime, which renders the terminal. It is included with current versions of Windows; if it is missing, the panel shows a link to download it.
- The Bonsai editor built from the `editor-extensions` branch of the fork.
- The Claude Code command line interface. The plugin looks for `claude.exe` in this order: the path in the `CLAUDE_EXE` environment variable, the folders on the `PATH`, and the executable bundled with the most recently updated Claude Code extension for VS Code.
- Optionally, the `bonsai` tool server from [bonsai-mcp](bonsai-mcp.md), registered with Claude Code, which gives the session the Bonsai tools. The workflow context does not need it.

## Installation

The plugin is not yet distributed as a package. Build it from source and copy it into the `Extensions` folder of a project.

1. Build the editor from the fork. The first time, build and pack the whole solution so the bootstrapper finds the development packages:

   ```powershell
   dotnet build Bonsai.sln -c Debug
   dotnet pack Bonsai.sln -c Debug --no-build
   ```

   The editor executable is written to `artifacts\bin\Bonsai\debug\Bonsai.exe` in the fork.

2. Build the plugin from the bonsai-claude repository. The project references the fork's `Bonsai.Core` and `Bonsai.Design` assemblies. By default it expects the fork at `..\..\bonsai-rx\bonsai` relative to the bonsai-claude repository; pass `BonsaiForkArtifacts` to point at the `artifacts\bin` folder of a clone elsewhere:

   ```powershell
   dotnet build src\Bonsai.ClaudeCode\Bonsai.ClaudeCode.csproj -p:BonsaiForkArtifacts=C:\src\bonsai\artifacts\bin
   ```

   The plugin and its dependencies are written to `src\Bonsai.ClaudeCode\bin\Debug\net472`.

3. Copy the following assemblies from that folder into the `Extensions` folder next to your workflow, creating the folder if needed:

   - `Bonsai.ClaudeCode.dll`
   - `Bonsai.ClaudeCode.Terminal.dll`
   - `BonsaiMcp.Bridge.dll`
   - `System.Text.Json.dll`, `System.Text.Encodings.Web.dll`, `Microsoft.Bcl.AsyncInterfaces.dll`, `System.Threading.Tasks.Extensions.dll` and `System.ValueTuple.dll`

   The editor already ships the WebView2 assemblies, so the `Microsoft.Web.WebView2.*` files and the `runtimes` folder do not need to be copied.

4. Start the editor built from the fork and open the workflow.

> [!NOTE]
> The editor keeps the plugin assemblies open while it runs. Close the editor before replacing them with a new build.

## Using the plugin

Select `Tools` > `Claude Code` in the editor. The `Claude Code` panel opens along the bottom of the workflow, spanning its width, and starts `claude --ide` in the folder of the open workflow. The panel is a tool window like `Find Results` and `Watch`: drag its caption to dock it on another side or to float it in its own window, for example on a second monitor, use the pin button in its caption to auto hide it, or drop it onto another tool window to group them in tabs. The first time you start Claude Code in a folder, it asks whether you trust the files in that folder.

The session connects to the editor automatically. The input line then shows the active workflow, for example `In ticker.bonsai`, and the path of that workflow is attached to every prompt. You can refer to "this workflow" or "the open workflow" without naming the file. When you open another workflow, the context follows it.

### Selecting nodes

Select one or more nodes in the editor, and the workflow XML of those nodes is attached to your next prompt, the way selected text is in VS Code. The input line shows the number of lines of that XML instead of the file name, for example `19 lines selected` for a `Timer` connected to a `PublishSubject`. You can then ask about "the selected nodes" or "this part of the workflow", or ask Claude Code to change them.

Claude Code describes any selection as a range of lines in the file, which this XML is not. The XML therefore opens with a one-line comment saying what it is: how many nodes are selected, in which workflow file, and their node paths in the editor, for example `0, 2, 4.1`, where `4.1` is the second node inside the group at index 4. The rest holds the same content as the editor's `Copy` command: a `WorkflowBuilder` element with the selected nodes, their property values, and the edges between selected nodes. Edges to nodes outside the selection are left out. Selecting a group node includes its whole nested workflow.

The context is updated when the selection has settled for about 300 milliseconds, and again after each edit, so it reflects property values you change while the nodes stay selected. Clicking an empty area of the workflow clears the selection, and the context returns to the workflow file. Large selections are cut at a node boundary so the text, comment included, stays within 16 KB, and an XML comment at the end of the text says how many of the selected nodes are shown.

Claude Code can also read the selection with the `getCurrentSelection` and `getLatestSelection` IDE tools, which return the same XML.

The panel follows the editor theme. Selecting `Tools` > `Dark Theme` switches both the tool window caption and the terminal colors.

If the `bonsai` tool server is registered, the session can also call the Bonsai tools:

- `mcp__bonsai__getOpenWorkflows`: the running editors and the workflow each one has open.
- `mcp__bonsai__getWorkflow`: a compact outline, or the XML, of a workflow, with included workflows expanded.
- `mcp__bonsai__getOperatorCatalogue`: the operators installed in the project.
- `mcp__bonsai__getOperator`: the properties of one operator, its xmlns declaration and the XML to paste into a workflow.
- `mcp__bonsai__openFile`: open a workflow in the editor, or bring the editor that has it open to the front.

For example, you can ask the session to explain what the open workflow does, to list the installed operators that read from a camera, or to show the properties of an operator. See [bonsai-mcp](bonsai-mcp.md#tools) for the arguments of each tool.

Selecting the `Claude Code` command while the panel is showing hides it, and selecting it again shows it where you left it; the close button in the panel caption also hides it. If the panel is behind another tab, the command brings it to the front instead. Hiding the panel keeps the session running. If the session has ended, for example after `/exit`, showing the panel starts a new one. The session ends when the editor closes, and when the editor reloads, for example after `Reload Extensions` or after opening a workflow in a different folder.

### How the session connects

When the editor starts, the plugin starts an IDE bridge inside the editor process. The bridge listens on a free loopback port and writes a lock file named after that port in the `ide` folder of the Claude Code configuration directory (`%USERPROFILE%\.claude\ide`). The lock file announces an IDE named `Bonsai`, with the folder of the open workflow and the enclosing git repository, if any, as workspace folders. The lock file is deleted when the editor closes.

The panel starts Claude Code with `CLAUDE_CODE_SSE_PORT` set to the port of the bridge and `ENABLE_IDE_INTEGRATION` set to `true`, so the session connects to this editor even when Bonsai was started from a VS Code terminal. The panel also removes the session variables a Claude Code session passes on to the processes it starts, such as `CLAUDECODE`, `CLAUDE_CODE_SESSION_ID` and `CLAUDE_CODE_CHILD_SESSION`, so the embedded session always runs as a session of its own and saves its transcript for `--resume`. A Claude Code session started outside the editor, in the workflow folder, can also connect to the bridge with `/ide`.

## Limitations

- The selection is shared only from editors built with the workflow selection service. With an older build of the fork, the context names the active workflow file only.
- Nodes selected in an untitled workflow are not shared, because the context needs a workflow file.
- Opening a workflow whose saved editor layout does not include the panel hides the panel. Select `Tools` > `Claude Code` to show it again; the session keeps running.
- Changes Claude Code makes to the workflow file are not reloaded into the editor automatically. Reopen the workflow to see them.
- Editors without the tool window service show the session in a separate window owned by the editor instead of a docked panel, and editors without the theme service always use the dark terminal colors.

## Roadmap

The following improvements are planned and not available today:

- Reloading the workflow in the editor when Claude Code changes it.
- Distribution as a Bonsai package, once the editor plugin extension point is available in a Bonsai release.
