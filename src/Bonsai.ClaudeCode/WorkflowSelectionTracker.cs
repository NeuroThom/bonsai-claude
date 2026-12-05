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
    /// built before the service existed fail to load it in one known place. While the workflow
    /// watch is shared, the text also carries a watch block, refreshed about once per second
    /// while the workflow runs.
    /// </remarks>
    sealed class WorkflowSelectionTracker : IDisposable
    {
        // Dragging a selection rectangle raises a change for every node it crosses.
        const int DebounceInterval = 300;

        /// <summary>
        /// The interval, in milliseconds, at which the shared text is refreshed while the watch
        /// is shared and the workflow runs.
        /// </summary>
        const int WatchInterval = 1000;

        readonly IWorkflowSelectionService selectionService;
        readonly IServiceProvider provider;
        readonly CommandExecutor commandExecutor;
        readonly Control editorForm;
        readonly PropertyGrid propertyGrid;
        readonly Timer debounceTimer;

        /// <summary>
        /// The timer which refreshes the shared text while the watch is shared and the workflow runs.
        /// </summary>
        readonly Timer watchTimer;

        /// <summary>
        /// The listener which reads the workflow watch, or <see langword="null"/> if this editor
        /// cannot serve it.
        /// </summary>
        readonly WorkflowWatchListener watchListener;

        /// <summary>
        /// The action called with the shared text and what it holds whenever any of them changes.
        /// </summary>
        readonly Action<string, bool, bool> selectionChanged;

        string selectionText = string.Empty;

        /// <summary>
        /// A value indicating whether the last shared text holds selected nodes.
        /// </summary>
        bool sharedSelection;

        /// <summary>
        /// A value indicating whether the last shared text holds a watch block.
        /// </summary>
        bool sharedWatch;

        /// <summary>
        /// A value indicating whether the workflow watch is shared.
        /// </summary>
        bool shareWatch;

        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowSelectionTracker"/> class.
        /// Must be called on the UI thread.
        /// </summary>
        /// <param name="selectionService">The editor selection service.</param>
        /// <param name="provider">The editor service provider.</param>
        /// <param name="watchListener">
        /// The listener which reads the workflow watch, or <see langword="null"/> if this editor
        /// cannot serve it, in which case the watch is never shared.
        /// </param>
        /// <param name="selectionChanged">
        /// The action called on the UI thread whenever the shared text, or what it holds, changes.
        /// Its arguments are the text, which is empty when nothing is shared, a value indicating
        /// whether the text holds selected nodes, and a value indicating whether it holds a watch
        /// block.
        /// </param>
        public WorkflowSelectionTracker(
            IWorkflowSelectionService selectionService,
            IServiceProvider provider,
            WorkflowWatchListener watchListener,
            Action<string, bool, bool> selectionChanged)
        {
            this.selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
            this.provider = provider ?? throw new ArgumentNullException(nameof(provider));
            this.selectionChanged = selectionChanged ?? throw new ArgumentNullException(nameof(selectionChanged));
            this.watchListener = watchListener;
            debounceTimer = new Timer { Interval = DebounceInterval };
            debounceTimer.Tick += debounceTimer_Tick;
            watchTimer = new Timer { Interval = WatchInterval };
            watchTimer.Tick += watchTimer_Tick;
            selectionService.SelectionChanged += OnEditorChanged;
            commandExecutor = provider.GetService(typeof(CommandExecutor)) as CommandExecutor;
            if (commandExecutor != null)
            {
                commandExecutor.StatusChanged += commandExecutor_StatusChanged;
            }

            if (watchListener != null)
            {
                watchListener.ListeningChanged += watchListener_ListeningChanged;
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

        /// <summary>
        /// Gets or sets a value indicating whether the workflow watch is shared. Sharing it enables
        /// the watch listener, and stopping disables it, which discards the last run. Either way
        /// the shared text is refreshed at once. Always <see langword="false"/> when this editor
        /// cannot serve the watch. Must be set on the UI thread.
        /// </summary>
        public bool ShareWatch
        {
            get { return shareWatch; }
            set
            {
                if (watchListener == null || shareWatch == value)
                {
                    return;
                }

                shareWatch = value;
                watchListener.Enabled = value;
                UpdateWatchTimer();
                Refresh();
            }
        }

        /// <summary>
        /// Gets a value indicating whether the timer which refreshes the watch is running.
        /// </summary>
        internal bool WatchTimerRunning
        {
            get { return watchTimer.Enabled; }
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

        /// <summary>
        /// Discards the watch reading kept from the last run if the change to the command history
        /// changed the structure of the workflow or replaced it, because the nodes its paths point
        /// to may then have moved, and then follows the change.
        /// </summary>
        /// <remarks>
        /// The editor raises the event for every edit, undo and redo, when it clears the history on
        /// opening or creating a workflow, and when a workflow view is opened or navigated, but not
        /// when the workflow starts or stops. Navigation and property edits keep the reading.
        /// </remarks>
        /// <param name="sender">The command executor.</param>
        /// <param name="e">The event data.</param>
        void commandExecutor_StatusChanged(object sender, EventArgs e)
        {
            if (watchListener != null)
            {
                watchListener.InvalidateIfChanged();
            }

            OnEditorChanged(sender, e);
        }

        /// <summary>
        /// Starts or stops the watch timer as the listener begins or stops listening, and
        /// refreshes the shared text soon after, so the first reading of a run and the final
        /// reading of a run are both shared.
        /// </summary>
        /// <param name="sender">The watch listener.</param>
        /// <param name="e">The event data.</param>
        void watchListener_ListeningChanged(object sender, EventArgs e)
        {
            UpdateWatchTimer();
            if (shareWatch)
            {
                OnEditorChanged(sender, e);
            }
        }

        void propertyGrid_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            OnEditorChanged(s, e);
        }

        void debounceTimer_Tick(object sender, EventArgs e)
        {
            debounceTimer.Stop();
            Refresh();
        }

        /// <summary>
        /// Refreshes the shared text on every tick of the watch timer.
        /// </summary>
        /// <param name="sender">The watch timer.</param>
        /// <param name="e">The event data.</param>
        void watchTimer_Tick(object sender, EventArgs e)
        {
            OnWatchTimerTick();
        }

        /// <summary>
        /// Refreshes the shared text, and stops the watch timer once the watch is no longer
        /// shared or the listener is no longer listening, after this last refresh has shared the
        /// final reading of the run.
        /// </summary>
        internal void OnWatchTimerTick()
        {
            Refresh();
            if (!shareWatch || watchListener == null || !watchListener.Listening)
            {
                watchTimer.Stop();
            }
        }

        /// <summary>
        /// Runs the watch timer while the watch is shared and the listener is listening, and
        /// stops it otherwise.
        /// </summary>
        void UpdateWatchTimer()
        {
            if (shareWatch && watchListener != null && watchListener.Listening)
            {
                if (!watchTimer.Enabled)
                {
                    watchTimer.Start();
                }
            }
            else watchTimer.Stop();
        }

        /// <summary>
        /// Builds the shared text afresh and reports it when it, or what it holds, has changed.
        /// </summary>
        internal void Refresh()
        {
            bool hasSelection;
            bool hasWatch;
            var text = SerializeSelection(out hasSelection, out hasWatch);
            if (text != selectionText || hasSelection != sharedSelection || hasWatch != sharedWatch)
            {
                selectionText = text;
                sharedSelection = hasSelection;
                sharedWatch = hasWatch;
                selectionChanged(text, hasSelection, hasWatch);
            }
        }

        /// <summary>
        /// Tells the watch listener which nodes are selected, so it describes the value sizes of
        /// those nodes only, and returns the watch block for them, as an XML comment, or
        /// <see langword="null"/> when the watch is not shared or there is no reading.
        /// </summary>
        /// <returns>The watch block, or <see langword="null"/>.</returns>
        string FormatWatch()
        {
            if (!shareWatch || watchListener == null)
            {
                return null;
            }

            var selectedNodePaths = selectionService.SelectedNodePaths;
            watchListener.SetValueSizePaths(selectedNodePaths);
            var reading = watchListener.GetReading();
            return reading != null
                ? WorkflowWatchBlock.FormatComment(reading, selectedNodePaths)
                : null;
        }

        string SerializeSelection(out bool hasSelection, out bool hasWatch)
        {
            hasSelection = false;
            hasWatch = false;
            var watchComment = FormatWatch();
            var fileName = editorForm != null
                ? EditorWorkflowState.FromTitle(editorForm.Text, Environment.CurrentDirectory).FileName
                : null;
            var selectedBuilders = selectionService.GetSelectedBuilders();
            if (selectedBuilders.Count == 0)
            {
                // With nothing selected the watch block is shared alone, so it still reaches the
                // prompt.
                var watchText = watchComment != null
                    ? WorkflowSelectionSerializer.SerializeWatch(fileName, watchComment, IdeSelection.DefaultMaxLength)
                    : string.Empty;
                hasWatch = watchText.Length > 0;
                return watchText;
            }

            // The editor serves the workflow of the selected view, which holds the selection.
            if (!(provider.GetService(typeof(ExpressionBuilderGraph)) is ExpressionBuilderGraph workflow))
            {
                return string.Empty;
            }

            try
            {
                var text = WorkflowSelectionSerializer.Serialize(
                    workflow,
                    selectedBuilders,
                    selectionService.SelectedNodePaths,
                    fileName,
                    IdeSelection.DefaultMaxLength,
                    watchComment);
                hasSelection = text.Length > 0;
                hasWatch = watchComment != null && text.Contains(watchComment);
                return text;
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
                commandExecutor.StatusChanged -= commandExecutor_StatusChanged;
            }

            if (watchListener != null)
            {
                watchListener.ListeningChanged -= watchListener_ListeningChanged;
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
            watchTimer.Dispose();
        }
    }
}
