# Editor Plugins

An editor plugin is a class in a package assembly which the workflow editor creates when it starts. Plugins extend the editor itself rather than a single node: they can add commands to the editor menus, open their own windows or dockable tool windows in the editor, and respond to changes in the editor state. A plugin lives for as long as the editor window, independently of which nodes the workflow contains.

Editor plugins are discovered in the same way as type visualizers: an assembly level attribute declares the plugin type, and the editor finds the attribute by inspecting the assemblies of the current package configuration. To share a plugin across projects, include it in a package as described in [Create a Package](https://bonsai-rx.org/docs/articles/create-package.html).

> [!WARNING]
> The editor plugin extension point is not yet part of a Bonsai release. It is currently available on the `editor-extensions` branch of the [NeuroThom/bonsai](https://github.com/NeuroThom/bonsai/tree/editor-extensions) fork, pending a proposal to the Bonsai project. Plugins must be compiled against, and run in, an editor built from that branch. The API described here may change before it is released.

## Declaring a plugin

A plugin is a public class which implements the `IEditorPlugin` interface from `Bonsai.Design` and has a public parameterless constructor:

```csharp
public interface IEditorPlugin : IDisposable
{
    void Initialize(IServiceProvider provider);
}
```

To make the plugin visible to the editor, apply the `EditorPluginAttribute` to the assembly which contains it:

```csharp
[assembly: EditorPlugin(typeof(WorkflowSummaryPlugin))]
```

The attribute can be applied more than once to declare several plugins in the same assembly. A second constructor takes the assembly qualified name of the plugin type as a string, for cases where the type cannot be referenced directly.

## Plugin lifecycle

The editor manages each plugin through the following steps:

1. **Discovery.** After the editor has loaded the toolbox, the type visualizers and the initial workflow, it inspects every assembly in the package configuration for `EditorPluginAttribute` declarations. Discovery runs on a background thread and uses metadata-only reflection, so no plugin code runs at this stage.
2. **Creation.** For each declaration, the editor resolves the plugin type, checks that it implements `IEditorPlugin`, and creates an instance with its parameterless constructor.
3. **Initialization.** The editor calls `Initialize` once, on the UI thread, passing a service provider for the editor (see [Editor services](#editor-services)). Use `Initialize` to add menu commands, subscribe to events and create any windows the plugin needs. When the editor is started with the `--start` command line option, every plugin is initialized before the workflow starts, so plugins observe the `WorkflowStarted` event of that first run.
4. **Disposal.** When the editor window closes, the editor calls `Dispose` on every initialized plugin, in the reverse order of initialization. Use `Dispose` to remove anything the plugin added to the editor, unsubscribe from events and close the plugin's windows.

The editor window also closes, and its plugins are disposed, when the editor reloads itself. This happens when you select `Reload Extensions`, open the package manager or the gallery, or open a workflow from a different directory. The new editor window then discovers and initializes the plugins again, so a plugin should not assume it is initialized only once per Bonsai session.

Plugins are loaded only by the workflow editor. Running a workflow without the editor, for example with the `--no-editor` command line option, does not load any plugins.

### Error handling

A failing plugin never prevents the editor from starting. If the plugin type cannot be resolved or does not implement `IEditorPlugin`, or if its constructor or `Initialize` method throws an exception, the error is written to the trace output and the plugin is discarded. A plugin whose `Initialize` method throws is disposed immediately. Exceptions thrown by `Dispose` are also written to the trace output and do not affect other plugins.

> [!NOTE]
> To see these errors, attach a debugger to the editor process and check its output window, or use a trace listener such as [DebugView](https://learn.microsoft.com/sysinternals/downloads/debugview).

## Editor services

The `provider` argument of `Initialize` is the editor's service provider. Request a service by calling `GetService` with the service type. The following public services are available:

| Service type | Description |
|---|---|
| `System.ComponentModel.ISynchronizeInvoke` | The editor window. Use it to marshal calls to the UI thread. It can be cast to `Form` to access the editor menus or to own plugin windows. |
| `Bonsai.WorkflowBuilder` | The workflow currently open in the editor. |
| `Bonsai.Expressions.ExpressionBuilderGraph` | The workflow shown in the selected editor view, or the top-level workflow when no view is selected. |
| `Bonsai.Design.CommandExecutor` | The editor command history. Its `StatusChanged` event is raised after each command, undo or redo, and `Execute` adds an undoable command. |
| `Bonsai.Design.IWorkflowEditorState` | Whether the workflow is running, with `WorkflowStarted` and `WorkflowStopped` events. |
| `System.Windows.Forms.Design.IUIService` | Standard dialogs and error messages owned by the editor window. |
| `Bonsai.Design.IEditorThemeService` | The active editor color theme, `Light` or `Dark`, with a `ThemeChanged` event raised when you switch themes. |
| `Bonsai.Design.IEditorToolWindowService` | Dockable tool windows for plugin controls, alongside the editor's own `Find Results` and `Watch` windows. `ShowToolWindow` shows a control in its tool window and `HideToolWindow` hides it. |
| `Bonsai.Design.IWorkflowSelectionService` | The node selection, read only: the path of the selected view in `SelectedWorkflowPath`, the paths of the selected nodes in `SelectedNodePaths`, their expression builders from `GetSelectedBuilders`, and a `SelectionChanged` event. |

> [!WARNING]
> The editor replaces its `WorkflowBuilder` when you open another workflow. Request the `WorkflowBuilder` service each time you need it instead of keeping the instance from `Initialize`.

The editor also uses internal services, such as its selection model and its theme renderer. These types are not public, so they are not available to plugins; use `IWorkflowSelectionService` to follow the selection and `IEditorThemeService` to follow the editor theme.

The first time `ShowToolWindow` shows a control, the editor creates a tool window for it, with the title as its caption, docked along the bottom of the workflow. From there you can drag the tool window to another side, float it in its own window, auto hide it, or group it in tabs with other tool windows, exactly like the `Find Results` and `Watch` windows. Showing the same control again activates its tool window where you left it. The close button in the caption hides the tool window, the same as `HideToolWindow`. Neither hiding nor closing disposes the control, so the plugin keeps ownership of its controls and disposes them in its own `Dispose` method; disposing a control removes its tool window. To check whether the user can currently see a control, read its `Visible` property, which is `false` while the tool window is hidden or behind another tab. Each `IEditorThemeService.ThemeChanged` subscription should also be removed in `Dispose`. Editors built before these services were added return `null` for them, so check the result of `GetService` and fall back, for example to a window owned by the editor.

Opening another workflow applies the editor layout saved with that workflow, if there is one. A plugin tool window that the saved layout does not include is hidden, and showing its control again docks it along the bottom; one the layout does include, because it was open when the workflow was saved, returns to its saved position.

A plugin compiled against a newer `Bonsai.Design` than the editor provides fails to load a missing service type as soon as the runtime compiles a method that refers to it, including a method that reads a field declared with that type. Keep such references in a separate method marked with `[MethodImpl(MethodImplOptions.NoInlining)]`, catch `TypeLoadException` where you call it, and keep what that method returns in fields of types the older editor has, such as delegates or `IDisposable`.

### Following the selection

`IWorkflowSelectionService` identifies workflows and nodes by path. A path lists the zero-based index of each node in its containing workflow, from the top-level workflow down to the target, separated by periods: `2.0` is the first node inside the nested workflow of the third node of the top-level workflow. The top-level workflow itself has the empty path, and `SelectedWorkflowPath` is `null` when no workflow view is selected.

`SelectionChanged` is raised on the UI thread every time the selection is updated, including when you move between views or the editor refreshes the layout, and in quick succession while you drag a selection rectangle. Plugins that do expensive work in response should wait for the selection to settle, for example with a short timer, and compare the result with the previous one.

`GetSelectedBuilders` returns the builders without the inspection decorators the editor adds to every node. The workflow in the editor is still the decorated graph, and so are the nested workflows of group nodes. To store the selected nodes as workflow XML, take the selected nodes from the `ExpressionBuilderGraph` service, which is the workflow of the selected view, and remove the decorators with `FromInspectableGraph`, which also keeps the edges between selected nodes:

```csharp
var selection = new HashSet<ExpressionBuilder>(selectionService.GetSelectedBuilders());
var workflow = (ExpressionBuilderGraph)provider.GetService(typeof(ExpressionBuilderGraph));
var nodes = workflow.Where(node => selection.Contains(ExpressionBuilder.Unwrap(node.Value)));
var workflowBuilder = new WorkflowBuilder(nodes.FromInspectableGraph(true));
WorkflowBuilder.Serializer.Serialize(writer, workflowBuilder);
```

Serializing the selected builders directly fails for group nodes, because their nested workflows still contain decorated nodes. Remove the `SelectionChanged` subscription in the plugin's `Dispose` method.

## Example

The following plugin adds a `Workflow Summary` command to the `Tools` menu of the editor. The command reports the number of nodes in the top-level workflow, and it is disabled while the workflow is running.

The project file targets .NET Framework 4.7.2, like other Bonsai packages, and references `Bonsai.Core` and `Bonsai.Design` from a build of the fork. Set `BonsaiArtifacts` to the `artifacts\bin` folder of your clone of the fork:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net472</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <BonsaiArtifacts>C:\src\bonsai\artifacts\bin</BonsaiArtifacts>
  </PropertyGroup>

  <ItemGroup>
    <Reference Include="Bonsai.Core">
      <HintPath>$(BonsaiArtifacts)\Bonsai.Core\debug_net472\Bonsai.Core.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="Bonsai.Design">
      <HintPath>$(BonsaiArtifacts)\Bonsai.Design\debug_net472\Bonsai.Design.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>

</Project>
```

Setting `Private` to `false` keeps copies of the Bonsai assemblies out of the build output, since the editor already loads its own.

```csharp
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using Bonsai;
using Bonsai.Design;
using WorkflowSummary.Design;

[assembly: EditorPlugin(typeof(WorkflowSummaryPlugin))]

namespace WorkflowSummary.Design
{
    /// <summary>
    /// Adds a Workflow Summary command to the editor Tools menu which reports the
    /// number of nodes in the top-level workflow.
    /// </summary>
    public class WorkflowSummaryPlugin : IEditorPlugin
    {
        IServiceProvider serviceProvider;
        ISynchronizeInvoke editorInvoke;
        IWorkflowEditorState editorState;
        Form editorForm;
        ToolStripMenuItem summaryMenuItem;

        public void Initialize(IServiceProvider provider)
        {
            serviceProvider = provider;
            editorInvoke = (ISynchronizeInvoke)provider.GetService(typeof(ISynchronizeInvoke));
            editorForm = editorInvoke as Form;
            var toolsMenu = FindToolsMenu(editorForm);
            if (toolsMenu == null)
            {
                return;
            }

            summaryMenuItem = new ToolStripMenuItem("Workflow Summary");
            summaryMenuItem.Click += delegate { ShowSummary(); };
            toolsMenu.DropDownItems.Add(summaryMenuItem);

            editorState = (IWorkflowEditorState)provider.GetService(typeof(IWorkflowEditorState));
            if (editorState != null)
            {
                editorState.WorkflowStarted += editorState_RunningChanged;
                editorState.WorkflowStopped += editorState_RunningChanged;
            }
        }

        void editorState_RunningChanged(object sender, EventArgs e)
        {
            Action update = () => summaryMenuItem.Enabled = !editorState.WorkflowRunning;
            if (editorInvoke.InvokeRequired)
            {
                editorInvoke.BeginInvoke(update, null);
            }
            else update();
        }

        void ShowSummary()
        {
            // The editor replaces the workflow builder when another workflow is opened,
            // so query the service every time instead of caching the instance.
            var workflowBuilder = (WorkflowBuilder)serviceProvider.GetService(typeof(WorkflowBuilder));
            var message = string.Format(
                "The top-level workflow has {0} nodes.",
                workflowBuilder.Workflow.Count);
            MessageBox.Show(editorForm, message, "Workflow Summary");
        }

        static ToolStripMenuItem FindToolsMenu(Form form)
        {
            if (form == null)
            {
                return null;
            }

            var menuStrip = form.MainMenuStrip ?? form.Controls.OfType<MenuStrip>().FirstOrDefault();
            if (menuStrip == null)
            {
                return null;
            }

            return menuStrip.Items.OfType<ToolStripMenuItem>().FirstOrDefault(
                item => item.Text.Replace("&", string.Empty) == "Tools");
        }

        public void Dispose()
        {
            if (editorState != null)
            {
                editorState.WorkflowStarted -= editorState_RunningChanged;
                editorState.WorkflowStopped -= editorState_RunningChanged;
            }

            if (summaryMenuItem != null)
            {
                summaryMenuItem.Dispose();
            }
        }
    }
}
```

Disposing a `ToolStripMenuItem` also removes it from the menu which contains it, so the editor is left as it was before the plugin was initialized.

> [!NOTE]
> The editor does not yet provide a service for adding menu commands, so the example finds the `Tools` menu by its text. This works with the English editor user interface.

## Developing a plugin

During development you do not need to create a package. The editor treats every assembly in the `Extensions` folder next to the workflow file as part of the package configuration, so it also discovers the plugins declared in those assemblies.

1. Build the editor from the `editor-extensions` branch of the fork. The first time, build the whole solution and pack it, so the bootstrapper can find the development packages:

   ```powershell
   dotnet build Bonsai.sln -c Debug
   dotnet pack Bonsai.sln -c Debug --no-build
   ```

   The editor executable is written to `artifacts\bin\Bonsai\debug\Bonsai.exe`.

2. Build the plugin project and copy the plugin assembly into the `Extensions` folder next to a test workflow. Assemblies in the `Extensions` folder of the editor installation, and in folders passed with the `--lib` command line option, are discovered in the same way.

3. Start the editor built from the fork and open the test workflow. The plugin is initialized once the workflow has loaded.

> [!WARNING]
> The editor keeps the plugin assembly open while it runs. Close the editor before copying a new build of the plugin into the `Extensions` folder.

To debug a plugin, attach the Visual Studio debugger to the editor process. The Bonsai bootstrapper starts the editor as a child process, so attach to the `Bonsai.exe` process which owns the editor window.

## Distributing a plugin

A plugin assembly is discovered from any assembly reference in the package configuration of a Bonsai environment. Plugins can therefore ship in a regular Bonsai package, typically a `.Design` package alongside the type visualizers of a library. Distribution through the package manager has not been tested yet and depends on a Bonsai release which includes the extension point.

## Roadmap

The following additions are under consideration and are not available today:

- A service for adding commands to the editor menus.
- Changing the selection or navigating to a node from a plugin. The selection service is read only.
