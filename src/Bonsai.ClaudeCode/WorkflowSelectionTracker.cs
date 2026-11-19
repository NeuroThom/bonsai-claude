using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;
using Bonsai.Design;
using Bonsai.Expressions;
using BonsaiMcp.Bridge.Ide;
using PropertyGrid = System.Windows.Forms.PropertyGrid;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Follows the node selection in the workflow editor and serializes the selected nodes as
    /// workflow XML, once the selection settles. Edited commands and property values are
    /// followed too, so the text stays current while the nodes stay selected.
    /// </summary>
    /// <remarks>
    /// This is the only type that references <see cref="IWorkflowSelectionService"/>, so editors
    /// built before the service existed fail to load it in one known place.
    /// </remarks>
    sealed class WorkflowSelectionTracker : IDisposable
    {
        // Dragging a selection rectangle raises a change for every node it crosses.
        const int DebounceInterval = 300;

        readonly IWorkflowSelectionService selectionService;
        readonly IServiceProvider provider;
        readonly CommandExecutor commandExecutor;
        readonly Control editorForm;
        readonly PropertyGrid propertyGrid;
        readonly Timer debounceTimer;
        readonly Action<string> selectionChanged;
        string selectionText = string.Empty;

        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowSelectionTracker"/> class.
        /// Must be called on the UI thread.
        /// </summary>
        /// <param name="selectionService">The editor selection service.</param>
        /// <param name="provider">The editor service provider.</param>
        /// <param name="selectionChanged">
        /// The action called on the UI thread with the new selection text whenever it changes;
        /// the text is empty when nothing is selected.
        /// </param>
        public WorkflowSelectionTracker(
            IWorkflowSelectionService selectionService,
            IServiceProvider provider,
            Action<string> selectionChanged)
        {
            this.selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
            this.provider = provider ?? throw new ArgumentNullException(nameof(provider));
            this.selectionChanged = selectionChanged ?? throw new ArgumentNullException(nameof(selectionChanged));
            debounceTimer = new Timer { Interval = DebounceInterval };
            debounceTimer.Tick += debounceTimer_Tick;
            selectionService.SelectionChanged += OnEditorChanged;
            commandExecutor = provider.GetService(typeof(CommandExecutor)) as CommandExecutor;
            if (commandExecutor != null)
            {
                commandExecutor.StatusChanged += OnEditorChanged;
            }

            // Property edits bypass the command history, so follow the editor property grid too,
            // and the window title, which names the file the selection header refers to.
            editorForm = provider.GetService(typeof(ISynchronizeInvoke)) as Control;
            if (editorForm != null)
            {
                editorForm.TextChanged += OnEditorChanged;
                propertyGrid = FindPropertyGrid(editorForm);
                if (propertyGrid != null)
                {
                    propertyGrid.PropertyValueChanged += propertyGrid_PropertyValueChanged;
                }
            }

            // Pick up a selection made before the plugin was initialized.
            debounceTimer.Start();
        }

        static PropertyGrid FindPropertyGrid(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                var propertyGrid = control as PropertyGrid ?? FindPropertyGrid(control);
                if (propertyGrid != null)
                {
                    return propertyGrid;
                }
            }

            return null;
        }

        void OnEditorChanged(object sender, EventArgs e)
        {
            debounceTimer.Stop();
            debounceTimer.Start();
        }

        void propertyGrid_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            OnEditorChanged(s, e);
        }

        void debounceTimer_Tick(object sender, EventArgs e)
        {
            debounceTimer.Stop();
            var text = SerializeSelection();
            if (text != selectionText)
            {
                selectionText = text;
                selectionChanged(text);
            }
        }

        string SerializeSelection()
        {
            var selectedBuilders = selectionService.GetSelectedBuilders();
            if (selectedBuilders.Count == 0)
            {
                return string.Empty;
            }

            // The editor serves the workflow of the selected view, which holds the selection.
            if (!(provider.GetService(typeof(ExpressionBuilderGraph)) is ExpressionBuilderGraph workflow))
            {
                return string.Empty;
            }

            var fileName = editorForm != null
                ? EditorWorkflowState.FromTitle(editorForm.Text, Environment.CurrentDirectory).FileName
                : null;
            try
            {
                return WorkflowSelectionSerializer.Serialize(
                    workflow,
                    selectedBuilders,
                    selectionService.SelectedNodePaths,
                    fileName,
                    IdeSelection.DefaultMaxLength);
            }
            catch (InvalidOperationException ex)
            {
                // The serializer reports unserializable builders this way; a node the editor
                // could not save either must not break the editor, so the selection reads as empty.
                Trace.TraceError("{0}", ex);
                return string.Empty;
            }
        }

        /// <summary>
        /// Stops following the editor selection.
        /// </summary>
        public void Dispose()
        {
            selectionService.SelectionChanged -= OnEditorChanged;
            if (commandExecutor != null)
            {
                commandExecutor.StatusChanged -= OnEditorChanged;
            }

            if (editorForm != null)
            {
                editorForm.TextChanged -= OnEditorChanged;
            }

            if (propertyGrid != null)
            {
                propertyGrid.PropertyValueChanged -= propertyGrid_PropertyValueChanged;
            }

            debounceTimer.Dispose();
        }
    }
}
