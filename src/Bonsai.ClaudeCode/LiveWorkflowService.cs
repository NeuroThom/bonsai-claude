using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;
using Bonsai.Design;
using Bonsai.Expressions;
using BonsaiMcp.Bridge.Live;
using BonsaiMcp.Bridge.Mcp;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Serves the live workflow tools against the workflow open in this editor: the read behind
    /// <c>getLiveWorkflow</c> and the batch of edits behind <c>editWorkflow</c>. Every call arrives
    /// on a socket thread and is marshalled to the editor thread, applied through the editor's own
    /// edit transaction so that one tool call is one entry in the undo history, and answered with
    /// the JSON object described by <see cref="LiveWorkflowContract"/>.
    /// </summary>
    /// <remarks>
    /// This is the only type that references <see cref="IWorkflowEditingService"/>, so editors built
    /// before the service existed fail to load it in one known place, and the plugin then runs
    /// without the live tools.
    /// </remarks>
    sealed class LiveWorkflowService : IDisposable
    {
        // The daemon gives a call thirty seconds, so this fires first and the caller is told which
        // editor stopped answering rather than being left with a dead socket.
        const int EditorTimeout = 15000;
        const string DefaultDescription = "Claude Code workflow edit";
        const string GroupNameProperty = "Name";
        const string ClrNamespacePrefix = "clr-namespace:";
        const char PrefixSeparator = ':';
        const int MaxSuggestions = 5;

        readonly IWorkflowEditingService editingService;
        readonly IWorkflowSelectionService selectionService;
        readonly IServiceProvider provider;
        readonly Control editorForm;
        volatile bool allowEdits;
        int modalDepth;

        /// <summary>
        /// Initializes a new instance of the <see cref="LiveWorkflowService"/> class. Must be called
        /// on the editor thread, because the modal dialog events are raised on the thread that
        /// subscribes to them.
        /// </summary>
        /// <param name="editingService">The editor workflow editing service.</param>
        /// <param name="provider">The editor service provider.</param>
        /// <param name="editorForm">The main window of the workflow editor.</param>
        public LiveWorkflowService(
            IWorkflowEditingService editingService,
            IServiceProvider provider,
            Control editorForm)
        {
            this.editingService = editingService ?? throw new ArgumentNullException(nameof(editingService));
            this.provider = provider ?? throw new ArgumentNullException(nameof(provider));
            this.editorForm = editorForm ?? throw new ArgumentNullException(nameof(editorForm));
            selectionService = provider.GetService(typeof(IWorkflowSelectionService)) as IWorkflowSelectionService;
            Application.EnterThreadModal += Application_EnterThreadModal;
            Application.LeaveThreadModal += Application_LeaveThreadModal;
        }

        /// <summary>
        /// Gets or sets a value indicating whether the user has allowed this editor to be edited
        /// from the Claude Code panel. Reads are always served; edits are refused while this is
        /// <see langword="false"/>.
        /// </summary>
        public bool AllowEdits
        {
            get { return allowEdits; }
            set { allowEdits = value; }
        }

        /// <summary>
        /// Gets a value indicating whether an edit could be applied right now. The workflow cannot
        /// be edited while it is running, nor while the editor is showing a dialog.
        /// </summary>
        public bool CanEdit
        {
            get { return !IsShowingDialog && editingService.CanEdit; }
        }

        bool IsShowingDialog
        {
            get { return Volatile.Read(ref modalDepth) > 0; }
        }

        void Application_EnterThreadModal(object sender, EventArgs e)
        {
            EnterDialog();
        }

        void Application_LeaveThreadModal(object sender, EventArgs e)
        {
            LeaveDialog();
        }

        /// <summary>
        /// Counts one dialog the editor has opened. The editor raises this through
        /// <see cref="Application.EnterThreadModal"/>, and the tests call it directly, which is the
        /// only way to put the service behind a dialog without a message loop.
        /// </summary>
        internal void EnterDialog()
        {
            Interlocked.Increment(ref modalDepth);
        }

        /// <summary>Counts one dialog the editor has closed. See <see cref="EnterDialog"/>.</summary>
        internal void LeaveDialog()
        {
            if (Interlocked.Decrement(ref modalDepth) < 0)
            {
                // a dialog which was already open when this service was created leaves the counter
                // negative, which would hide the next dialog from the guard
                Interlocked.Exchange(ref modalDepth, 0);
            }
        }

        #region Tool entry points

        /// <summary>
        /// Returns the state of the open workflow and its serialized contents, as the JSON object
        /// described by <see cref="LiveWorkflowContract.GetLiveWorkflowResult"/>.
        /// </summary>
        /// <param name="arguments">The tool arguments.</param>
        /// <returns>The serialized result object.</returns>
        public string GetWorkflow(JsonElement? arguments)
        {
            var workflowPath = GetString(arguments, LiveWorkflowContract.GetLiveWorkflowRequest.WorkflowPath);
            return InvokeOnEditor(() => ReadWorkflow(workflowPath ?? string.Empty));
        }

        /// <summary>
        /// Applies a batch of edits to the open workflow as a single undoable operation, and returns
        /// the JSON object described by <see cref="LiveWorkflowContract.EditWorkflowResult"/>.
        /// </summary>
        /// <param name="arguments">The tool arguments.</param>
        /// <returns>The serialized result object.</returns>
        public string EditWorkflow(JsonElement? arguments)
        {
            var workflowPath = GetString(arguments, LiveWorkflowContract.EditWorkflowRequest.WorkflowPath) ?? string.Empty;
            var description = GetString(arguments, LiveWorkflowContract.EditWorkflowRequest.Description);
            var dryRun = GetBoolean(arguments, LiveWorkflowContract.EditWorkflowRequest.DryRun);
            var edits = ParseEdits(arguments);
            if (!AllowEdits)
            {
                throw new ToolException(
                    "live editing is switched off in the editor, so nothing was changed. The user "
                    + "switches it on with the Allow workflow edits checkbox in the Claude Code panel");
            }

            // Checked here as well as on the editor thread: a dialog which is already open owns the
            // message loop, so the edit posted below would otherwise run behind it.
            GuardDialog();
            return InvokeOnEditor(() => ApplyEdits(
                workflowPath,
                string.IsNullOrEmpty(description) ? DefaultDescription : description,
                dryRun,
                edits));
        }

        #endregion

        #region Editor thread

        /// <summary>
        /// Runs <paramref name="action"/> on the editor thread and waits for it, never with a
        /// blocking invoke and never from the editor thread itself, so neither side can deadlock.
        /// </summary>
        string InvokeOnEditor(Func<string> action)
        {
            var call = new EditorCall(action);
            if (!editorForm.InvokeRequired)
            {
                call.Run();
                return call.Result();
            }

            IAsyncResult result;
            try
            {
                result = editorForm.BeginInvoke(new Action(call.Run), null);
            }
            catch (InvalidOperationException)
            {
                throw new ToolException("the Bonsai editor window is closing, so it answered nothing");
            }

            if (!result.AsyncWaitHandle.WaitOne(EditorTimeout))
            {
                // EndInvoke would block until the editor thread comes back, so the call is
                // abandoned here; the editor runs it when it is free again, which is harmless for a
                // read and is why an edit checks the dialog guard on the editor thread as well.
                throw new ToolException(
                    "the Bonsai editor did not answer within 15 seconds, so nothing was changed. It "
                    + "may be busy or showing a dialog");
            }

            editorForm.EndInvoke(result);
            return call.Result();
        }

        /// <summary>
        /// One call made on the editor thread, carrying its answer, or its error, back to the
        /// thread which asked for it.
        /// </summary>
        /// <remarks>
        /// An exception which escapes a delegate posted with BeginInvoke is handed to
        /// <see cref="Application.OnThreadException(Exception)"/> as well as to the caller, which
        /// shows the unhandled exception dialog over the editor. So nothing is allowed to escape,
        /// and the error is carried back by hand instead.
        /// </remarks>
        sealed class EditorCall
        {
            readonly Func<string> action;
            string text;
            Exception error;

            public EditorCall(Func<string> action)
            {
                this.action = action;
            }

            public void Run()
            {
                try
                {
                    text = action();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            }

            public string Result()
            {
                if (error == null)
                {
                    return text;
                }

                var toolError = error as ToolException;
                if (toolError != null)
                {
                    throw toolError;
                }

                var editError = error as WorkflowEditException;
                throw new ToolException(editError != null ? Describe(editError) : error.Message);
            }
        }

        string ReadWorkflow(string workflowPath)
        {
            var state = EditorWorkflowState.FromTitle(editorForm.Text, Environment.CurrentDirectory);
            var selectedNodePaths = new JsonArray();
            var selectedWorkflowPath = string.Empty;
            if (selectionService != null)
            {
                selectedWorkflowPath = selectionService.SelectedWorkflowPath ?? string.Empty;
                foreach (var nodePath in selectionService.SelectedNodePaths)
                {
                    selectedNodePaths.Add((JsonNode)nodePath);
                }
            }

            string xml;
            try
            {
                xml = editingService.GetWorkflowXml(workflowPath);
            }
            catch (WorkflowEditException ex)
            {
                throw new ToolException(Describe(ex));
            }

            return new JsonObject
            {
                [LiveWorkflowContract.GetLiveWorkflowResult.FilePath] = state.FilePath ?? string.Empty,
                [LiveWorkflowContract.GetLiveWorkflowResult.FileName] = state.FileName ?? string.Empty,
                [LiveWorkflowContract.GetLiveWorkflowResult.IsDirty] = state.IsDirty,
                [LiveWorkflowContract.GetLiveWorkflowResult.IsRunning] = state.IsRunning,
                [LiveWorkflowContract.GetLiveWorkflowResult.CanEdit] = CanEdit,
                [LiveWorkflowContract.GetLiveWorkflowResult.AllowEdits] = AllowEdits,
                [LiveWorkflowContract.GetLiveWorkflowResult.SelectedWorkflowPath] = selectedWorkflowPath,
                [LiveWorkflowContract.GetLiveWorkflowResult.SelectedNodePaths] = selectedNodePaths,
                [LiveWorkflowContract.GetLiveWorkflowResult.WorkflowPath] = workflowPath,
                [LiveWorkflowContract.GetLiveWorkflowResult.Xml] = xml,
            }.ToJsonString();
        }

        string ApplyEdits(string workflowPath, string description, bool dryRun, List<WorkflowEdit> edits)
        {
            GuardDialog();
            if (!editingService.CanEdit)
            {
                throw new ToolException(
                    "the workflow is running in the Bonsai editor and cannot be edited, so nothing "
                    + "was changed. Stop the workflow and try again");
            }

            GuardIncluded(workflowPath, workflow: true);
            var aliases = new Dictionary<string, ExpressionBuilder>(StringComparer.Ordinal);
            var created = new List<ExpressionBuilder>();
            var unconnected = new JsonArray();
            using (var transaction = editingService.BeginEdit(description))
            {
                var applied = 0;
                foreach (var edit in edits)
                {
                    Apply(edit, workflowPath, aliases, created, unconnected);
                    applied++;
                }

                // The result is built while the edits are applied, so that a dry run reports the
                // addresses of the nodes it made before they are rolled back.
                var result = new JsonObject
                {
                    [LiveWorkflowContract.EditWorkflowResult.Applied] = applied,
                    [LiveWorkflowContract.EditWorkflowResult.Aliases] = CurrentAliases(aliases),
                    [LiveWorkflowContract.EditWorkflowResult.Created] = CurrentPaths(created),
                    [LiveWorkflowContract.EditWorkflowResult.Unconnected] = unconnected,
                    [LiveWorkflowContract.EditWorkflowResult.DryRun] = dryRun,
                    [LiveWorkflowContract.EditWorkflowResult.WorkflowPath] = workflowPath,
                    [LiveWorkflowContract.EditWorkflowResult.Xml] = editingService.GetWorkflowXml(workflowPath),
                }.ToJsonString();

                // A dry run applies the batch through the real editor and then leaves the
                // transaction to roll it back, so the preview is what the editor would do rather
                // than what this code guesses it would do.
                if (!dryRun)
                {
                    transaction.Commit();
                }

                return result;
            }
        }

        void GuardDialog()
        {
            if (IsShowingDialog)
            {
                throw new ToolException(
                    "the Bonsai editor is showing a dialog, so nothing was changed. Close the dialog "
                    + "in the editor and try again");
            }
        }

        #endregion

        #region Edits

        void Apply(
            WorkflowEdit edit,
            string workflowPath,
            Dictionary<string, ExpressionBuilder> aliases,
            List<ExpressionBuilder> created,
            JsonArray unconnected)
        {
            switch (edit.Kind)
            {
                case LiveWorkflowContract.EditKinds.CreateNode:
                case LiveWorkflowContract.EditKinds.CreateInclude:
                case LiveWorkflowContract.EditKinds.CreateSubject:
                    ApplyCreate(edit, workflowPath, aliases, created, unconnected);
                    break;
                case LiveWorkflowContract.EditKinds.Connect:
                    editingService.Connect(Node(edit.From, aliases), Node(edit.To, aliases));
                    break;
                case LiveWorkflowContract.EditKinds.Disconnect:
                    editingService.Disconnect(Node(edit.From, aliases), Node(edit.To, aliases));
                    break;
                case LiveWorkflowContract.EditKinds.Delete:
                    editingService.Delete(new[] { Node(edit.Target, aliases) });
                    break;
                case LiveWorkflowContract.EditKinds.SetProperty:
                    editingService.SetProperty(Node(edit.Target, aliases), edit.Name, edit.Value);
                    break;
                case LiveWorkflowContract.EditKinds.Group:
                    ApplyGroup(edit, aliases, created);
                    break;
                case LiveWorkflowContract.EditKinds.Ungroup:
                    editingService.Ungroup(new[] { Node(edit.Target, aliases) });
                    break;
                case LiveWorkflowContract.EditKinds.Enable:
                    editingService.Enable(new[] { Node(edit.Target, aliases) });
                    break;
                case LiveWorkflowContract.EditKinds.Disable:
                    editingService.Disable(new[] { Node(edit.Target, aliases) });
                    break;
                case LiveWorkflowContract.EditKinds.SaveAsWorkflow:
                    ApplySaveAsWorkflow(edit, aliases, created);
                    break;
                default:
                    throw Unknown(edit);
            }
        }

        /// <summary>
        /// Saves a group as a workflow file and records the include node which replaces it. When the
        /// group was named by an alias, the alias moves to the include node, because the group it
        /// named is gone and the include is what a later edit of the batch means by it.
        /// </summary>
        void ApplySaveAsWorkflow(
            WorkflowEdit edit,
            Dictionary<string, ExpressionBuilder> aliases,
            List<ExpressionBuilder> created)
        {
            string nodePath;
            try
            {
                nodePath = SaveAsWorkflow(Node(edit.Target, aliases), edit.Name, edit.Overwrite);
            }
            catch (MissingMethodException)
            {
                throw new ToolException(
                    "edit " + edit.Index + " is a " + LiveWorkflowContract.EditKinds.SaveAsWorkflow
                    + ", which this Bonsai editor is too old to apply; nothing was changed. Ask the user "
                    + "to save the group with the editor's Save As Extension command instead");
            }

            var builder = Record(edit, nodePath, aliases, created);
            if (LiveWorkflowContract.IsAlias(edit.Target))
            {
                aliases[LiveWorkflowContract.AliasName(edit.Target)] = builder;
            }
        }

        /// <summary>
        /// Calls the editor in a method of its own, so that an editor whose editing service has no
        /// such method fails when this method is compiled, inside the caller's error handling.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        string SaveAsWorkflow(string nodePath, string name, bool overwrite)
        {
            return editingService.SaveAsWorkflow(nodePath, name, overwrite);
        }

        /// <summary>
        /// Creates a node and, when the edit asked for it to be connected, checks that it was. The
        /// editor refuses a connection it cannot make and creates the node anyway, which is the
        /// right thing to do and silent, so the connection that did not happen is reported back
        /// rather than left for the caller to assume.
        /// </summary>
        void ApplyCreate(
            WorkflowEdit edit,
            string workflowPath,
            Dictionary<string, ExpressionBuilder> aliases,
            List<ExpressionBuilder> created,
            JsonArray unconnected)
        {
            var after = Target(edit.After, aliases);
            var afterBuilder = string.IsNullOrEmpty(after)
                ? null
                : NodePaths.Resolve(GetWorkflowBuilder(), after);
            string nodePath;
            switch (edit.Kind)
            {
                case LiveWorkflowContract.EditKinds.CreateInclude:
                    nodePath = editingService.CreateInclude(workflowPath, edit.Path, after, edit.Branch);
                    break;
                case LiveWorkflowContract.EditKinds.CreateSubject:
                    nodePath = editingService.CreateSubject(
                        workflowPath, edit.Name, IsMulticast(edit), after, edit.Branch);
                    break;
                default:
                    nodePath = editingService.CreateNode(
                        workflowPath, ResolveOperatorName(edit), after, edit.Branch);
                    break;
            }

            var builder = Record(edit, nodePath, aliases, created);
            if (afterBuilder != null &&
                !NodePaths.IsConnected(GetWorkflowBuilder(), workflowPath, afterBuilder, builder))
            {
                unconnected.Add((JsonNode)("edit " + edit.Index + " after " + edit.After + ": "
                    + Unconnected(builder) + ", so no connection was made"));
            }
        }

        /// <summary>Why the editor would not connect a node, in the words the caller can act on.</summary>
        static string Unconnected(ExpressionBuilder builder)
        {
            return builder.ArgumentRange.UpperBound == 0
                ? "the new node takes no input"
                : "the editor did not accept the connection";
        }

        void ApplyGroup(
            WorkflowEdit edit,
            Dictionary<string, ExpressionBuilder> aliases,
            List<ExpressionBuilder> created)
        {
            var targets = new string[edit.Targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                targets[i] = Node(edit.Targets[i], aliases);
            }

            var builder = Record(edit, editingService.Group(targets), aliases, created);
            if (!string.IsNullOrEmpty(edit.Name))
            {
                // Grouping and naming the group are two commands of the same transaction, so they
                // still undo together.
                editingService.SetProperty(CurrentPath(edit, builder), GroupNameProperty, edit.Name);
            }
        }

        static bool IsMulticast(WorkflowEdit edit)
        {
            if (string.IsNullOrEmpty(edit.Mode) ||
                string.Equals(edit.Mode, LiveWorkflowContract.SubjectModes.Subscribe, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.Equals(edit.Mode, LiveWorkflowContract.SubjectModes.Multicast, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            throw new ToolException(
                "edit " + edit.Index + " has mode '" + edit.Mode + "'; use "
                + LiveWorkflowContract.SubjectModes.Subscribe + " or "
                + LiveWorkflowContract.SubjectModes.Multicast);
        }

        /// <summary>
        /// Remembers the node an edit created, both under its alias and in the list of created
        /// nodes. The node is held as the expression builder rather than as a path, because every
        /// later edit can renumber the workflow.
        /// </summary>
        ExpressionBuilder Record(
            WorkflowEdit edit,
            string nodePath,
            Dictionary<string, ExpressionBuilder> aliases,
            List<ExpressionBuilder> created)
        {
            var builder = NodePaths.Resolve(GetWorkflowBuilder(), nodePath);
            if (builder == null)
            {
                throw new ToolException(
                    "edit " + edit.Index + " created a node at " + nodePath
                    + ", which the editor then could not find; nothing was changed");
            }

            created.Add(builder);
            if (!string.IsNullOrEmpty(edit.Id))
            {
                aliases[edit.Id] = builder;
            }

            return builder;
        }

        /// <summary>The address of a node an edit acts on, resolving an alias to where it sits now.</summary>
        string Node(string reference, Dictionary<string, ExpressionBuilder> aliases)
        {
            if (!LiveWorkflowContract.IsAlias(reference))
            {
                GuardIncluded(reference, workflow: false);
                return reference;
            }

            var name = LiveWorkflowContract.AliasName(reference);
            ExpressionBuilder builder;
            if (!aliases.TryGetValue(name, out builder))
            {
                throw new ToolException(
                    "there is no node named " + reference + " in this batch; an alias names a node "
                    + "created by an earlier edit of the same call, through its id");
            }

            var nodePath = NodePaths.GetPath(GetWorkflowBuilder(), builder);
            if (nodePath == null)
            {
                throw new ToolException(
                    "the node named " + reference + " is no longer part of the workflow; nothing was changed");
            }

            return nodePath;
        }

        /// <summary>The same as <see cref="Node"/>, for a reference which may be absent.</summary>
        string Target(string reference, Dictionary<string, ExpressionBuilder> aliases)
        {
            return string.IsNullOrEmpty(reference) ? null : Node(reference, aliases);
        }

        string CurrentPath(WorkflowEdit edit, ExpressionBuilder builder)
        {
            var nodePath = NodePaths.GetPath(GetWorkflowBuilder(), builder);
            if (nodePath == null)
            {
                throw new ToolException(
                    "edit " + edit.Index + " created a node the editor then lost track of; nothing was changed");
            }

            return nodePath;
        }

        JsonObject CurrentAliases(Dictionary<string, ExpressionBuilder> aliases)
        {
            var result = new JsonObject();
            var workflowBuilder = GetWorkflowBuilder();
            foreach (var alias in aliases)
            {
                var nodePath = NodePaths.GetPath(workflowBuilder, alias.Value);
                if (nodePath != null)
                {
                    result[alias.Key] = nodePath;
                }
            }

            return result;
        }

        JsonArray CurrentPaths(List<ExpressionBuilder> builders)
        {
            var result = new JsonArray();
            var workflowBuilder = GetWorkflowBuilder();
            foreach (var builder in builders)
            {
                var nodePath = NodePaths.GetPath(workflowBuilder, builder);
                if (nodePath != null)
                {
                    result.Add((JsonNode)nodePath);
                }
            }

            return result;
        }

        WorkflowBuilder GetWorkflowBuilder()
        {
            var workflowBuilder = provider.GetService(typeof(WorkflowBuilder)) as WorkflowBuilder;
            if (workflowBuilder == null)
            {
                throw new ToolException("there is no workflow open in the Bonsai editor");
            }

            return workflowBuilder;
        }

        #endregion

        #region Operator names

        /// <summary>
        /// The name to create the operator by. The toolbox knows an operator by its plain name and
        /// by its fully qualified name, never by the xmlns prefixed name the outline prints, so a
        /// prefixed name the toolbox does not know is resolved against the namespaces the open
        /// workflow declares and looked up again. A caller reading an outline and writing back what
        /// it read is then understood instead of being told the operator does not exist.
        /// </summary>
        string ResolveOperatorName(WorkflowEdit edit)
        {
            var operatorName = edit.Operator;
            if (editingService.FindOperators(operatorName, 1).Count > 0)
            {
                return operatorName;
            }

            var separator = operatorName.IndexOf(PrefixSeparator);
            if (separator <= 0 || separator == operatorName.Length - 1)
            {
                return operatorName;
            }

            var prefix = operatorName.Substring(0, separator);
            var localName = operatorName.Substring(separator + 1);
            var namespaceName = FindClrNamespace(prefix);
            if (namespaceName == null)
            {
                throw new ToolException(
                    "edit " + edit.Index + " names the operator '" + operatorName + "' by the xmlns prefix '"
                    + prefix + "', which the open workflow does not declare as an operator namespace. Name "
                    + "the operator the way the toolbox does, either '" + localName + "' or the fully "
                    + "qualified name" + Suggestions(localName));
            }

            return namespaceName + "." + localName;
        }

        /// <summary>
        /// The CLR namespace the specified xmlns prefix stands for in the open workflow, or null
        /// when the workflow declares no such prefix, or declares it for something other than a
        /// CLR namespace.
        /// </summary>
        string FindClrNamespace(string prefix)
        {
            string xml;
            try
            {
                xml = editingService.GetWorkflowXml(string.Empty);
            }
            catch (WorkflowEditException)
            {
                return null;
            }

            XElement root;
            try
            {
                using (var reader = new StringReader(xml))
                {
                    root = XDocument.Load(reader).Root;
                }
            }
            catch (XmlException)
            {
                return null;
            }

            if (root == null)
            {
                return null;
            }

            var declared = root.GetNamespaceOfPrefix(prefix);
            if (declared == null || !declared.NamespaceName.StartsWith(ClrNamespacePrefix, StringComparison.Ordinal))
            {
                return null;
            }

            // the declaration reads clr-namespace:Some.Namespace;assembly=Some.Assembly
            var namespaceName = declared.NamespaceName.Substring(ClrNamespacePrefix.Length);
            var end = namespaceName.IndexOf(';');
            if (end >= 0)
            {
                namespaceName = namespaceName.Substring(0, end);
            }

            return namespaceName.Length > 0 ? namespaceName : null;
        }

        /// <summary>The operators the caller may have meant, as a sentence to append to an error.</summary>
        string Suggestions(string query)
        {
            IReadOnlyList<WorkflowOperatorDescriptor> matches;
            try
            {
                matches = editingService.FindOperators(query, MaxSuggestions);
            }
            catch (ArgumentException)
            {
                return ".";
            }

            if (matches.Count == 0)
            {
                return ".";
            }

            var names = new List<string>(matches.Count);
            foreach (var match in matches)
            {
                names.Add(match.ToString());
            }

            return ". Candidates: " + string.Join(", ", names.ToArray()) + ".";
        }

        #endregion

        #region Refusals

        /// <summary>
        /// Refuses an address which names a node inside an included workflow. The editor refuses it
        /// too, but the refusal is written here so that it names the included file in the form the
        /// caller recognizes, and so that nothing of the batch is attempted first.
        /// </summary>
        void GuardIncluded(string path, bool workflow)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            var includePath = NodePaths.FindIncludePath(GetWorkflowBuilder(), path, workflow);
            if (includePath != null)
            {
                throw new ToolException(
                    LiveWorkflowContract.IncludedWorkflowRefusalPrefix + includePath
                    + " is read only in this workflow, so " + (workflow ? "workflow " : "node ") + path
                    + " cannot be changed here");
            }
        }

        /// <summary>
        /// The text of an editor refusal, rewritten so that a workflow which is read only because it
        /// comes from another file is reported in the form the caller recognizes.
        /// </summary>
        static string Describe(WorkflowEditException ex)
        {
            const string Marker = " is included from the file '";
            var message = ex.Message;
            var index = message.IndexOf(Marker, StringComparison.Ordinal);
            if (index >= 0)
            {
                var start = index + Marker.Length;
                var end = message.IndexOf('\'', start);
                if (end > start)
                {
                    return LiveWorkflowContract.IncludedWorkflowRefusalPrefix + message.Substring(start, end - start)
                        + " is read only in this workflow, so it cannot be changed here";
                }
            }

            return message;
        }

        #endregion

        #region Arguments

        /// <summary>One entry of the edits array, checked but not yet resolved against the workflow.</summary>
        sealed class WorkflowEdit
        {
            public int Index;
            public string Kind;
            public string Id;
            public string Operator;
            public string Path;
            public string Name;
            public string Mode;
            public string After;
            public bool Branch;
            public string From;
            public string To;
            public string Target;
            public string[] Targets;
            public string Value;
            public bool Overwrite;
        }

        static List<WorkflowEdit> ParseEdits(JsonElement? arguments)
        {
            JsonElement edits;
            if (!arguments.HasValue ||
                arguments.Value.ValueKind != JsonValueKind.Object ||
                !arguments.Value.TryGetProperty(LiveWorkflowContract.EditWorkflowRequest.Edits, out edits) ||
                edits.ValueKind != JsonValueKind.Array ||
                edits.GetArrayLength() == 0)
            {
                throw new ToolException(
                    LiveProtocol.EditWorkflowTool + " needs a non-empty edits array; each edit is an "
                    + "object with a kind field, one of " + string.Join(", ", LiveWorkflowContract.EditKinds.All));
            }

            var result = new List<WorkflowEdit>();
            foreach (var element in edits.EnumerateArray())
            {
                result.Add(ParseEdit(element, result.Count));
            }

            return result;
        }

        static WorkflowEdit ParseEdit(JsonElement element, int index)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new ToolException(
                    "edit " + index + " is not an object; each edit is an object with a kind field");
            }

            var edit = new WorkflowEdit
            {
                Index = index,
                Kind = Text(element, LiveWorkflowContract.EditProperties.Kind),
                Id = Text(element, LiveWorkflowContract.EditProperties.Id),
                Operator = Text(element, LiveWorkflowContract.EditProperties.Operator),
                Path = Text(element, LiveWorkflowContract.EditProperties.Path),
                Name = Text(element, LiveWorkflowContract.EditProperties.Name),
                Mode = Text(element, LiveWorkflowContract.EditProperties.Mode),
                After = Text(element, LiveWorkflowContract.EditProperties.After),
                Branch = Flag(element, LiveWorkflowContract.EditProperties.Branch),
                From = Text(element, LiveWorkflowContract.EditProperties.From),
                To = Text(element, LiveWorkflowContract.EditProperties.To),
                Target = Text(element, LiveWorkflowContract.EditProperties.Target),
                Targets = Texts(element, LiveWorkflowContract.EditProperties.Targets),
                Value = Text(element, LiveWorkflowContract.EditProperties.Value),
                Overwrite = Flag(element, LiveWorkflowContract.EditProperties.Overwrite),
            };
            if (string.IsNullOrEmpty(edit.Kind))
            {
                throw new ToolException(
                    "edit " + index + " has no kind; use one of " + string.Join(", ", LiveWorkflowContract.EditKinds.All));
            }

            foreach (var field in RequiredFields(edit))
            {
                if (string.IsNullOrEmpty(Required(edit, field)))
                {
                    throw new ToolException("edit " + index + " of kind " + edit.Kind + " needs " + field);
                }
            }

            return edit;
        }

        static string[] RequiredFields(WorkflowEdit edit)
        {
            switch (edit.Kind)
            {
                case LiveWorkflowContract.EditKinds.CreateNode:
                    return new[] { LiveWorkflowContract.EditProperties.Operator };
                case LiveWorkflowContract.EditKinds.CreateInclude:
                    return new[] { LiveWorkflowContract.EditProperties.Path };
                case LiveWorkflowContract.EditKinds.CreateSubject:
                    return new[] { LiveWorkflowContract.EditProperties.Name };
                case LiveWorkflowContract.EditKinds.Connect:
                case LiveWorkflowContract.EditKinds.Disconnect:
                    return new[] { LiveWorkflowContract.EditProperties.From, LiveWorkflowContract.EditProperties.To };
                case LiveWorkflowContract.EditKinds.SetProperty:
                    return new[]
                    {
                        LiveWorkflowContract.EditProperties.Target,
                        LiveWorkflowContract.EditProperties.Name,
                        LiveWorkflowContract.EditProperties.Value,
                    };
                case LiveWorkflowContract.EditKinds.Group:
                    return new[] { LiveWorkflowContract.EditProperties.Targets };
                case LiveWorkflowContract.EditKinds.SaveAsWorkflow:
                    return new[] { LiveWorkflowContract.EditProperties.Target, LiveWorkflowContract.EditProperties.Name };
                case LiveWorkflowContract.EditKinds.Delete:
                case LiveWorkflowContract.EditKinds.Ungroup:
                case LiveWorkflowContract.EditKinds.Enable:
                case LiveWorkflowContract.EditKinds.Disable:
                    return new[] { LiveWorkflowContract.EditProperties.Target };
                default:
                    throw Unknown(edit);
            }
        }

        static ToolException Unknown(WorkflowEdit edit)
        {
            return new ToolException(
                "edit " + edit.Index + " has unknown kind '" + edit.Kind + "'; use one of "
                + string.Join(", ", LiveWorkflowContract.EditKinds.All));
        }

        static string Required(WorkflowEdit edit, string field)
        {
            switch (field)
            {
                case LiveWorkflowContract.EditProperties.Operator: return edit.Operator;
                case LiveWorkflowContract.EditProperties.Path: return edit.Path;
                case LiveWorkflowContract.EditProperties.Name: return edit.Name;
                case LiveWorkflowContract.EditProperties.From: return edit.From;
                case LiveWorkflowContract.EditProperties.To: return edit.To;
                case LiveWorkflowContract.EditProperties.Value: return edit.Value;
                case LiveWorkflowContract.EditProperties.Targets:
                    return edit.Targets.Length > 0 ? edit.Targets[0] : null;
                default: return edit.Target;
            }
        }

        static string GetString(JsonElement? arguments, string name)
        {
            return arguments.HasValue && arguments.Value.ValueKind == JsonValueKind.Object
                ? Text(arguments.Value, name)
                : null;
        }

        static bool GetBoolean(JsonElement? arguments, string name)
        {
            return arguments.HasValue
                && arguments.Value.ValueKind == JsonValueKind.Object
                && Flag(arguments.Value, name);
        }

        static string Text(JsonElement element, string name)
        {
            JsonElement value;
            return element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }

        static bool Flag(JsonElement element, string name)
        {
            JsonElement value;
            return element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.True;
        }

        static string[] Texts(JsonElement element, string name)
        {
            JsonElement value;
            if (!element.TryGetProperty(name, out value) || value.ValueKind != JsonValueKind.Array)
            {
                return new string[0];
            }

            var values = new List<string>();
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    values.Add(item.GetString());
                }
            }

            return values.ToArray();
        }

        #endregion

        /// <summary>
        /// Stops following the editor dialogs.
        /// </summary>
        public void Dispose()
        {
            Application.EnterThreadModal -= Application_EnterThreadModal;
            Application.LeaveThreadModal -= Application_LeaveThreadModal;
        }

        /// <summary>
        /// Walks the open workflow by the dotted zero based addresses the editor uses. The editing
        /// service speaks the same addresses, but they are only valid until the next edit, so a node
        /// which a batch must still refer to is held as its expression builder and addressed again
        /// here once the workflow has been renumbered.
        /// </summary>
        static class NodePaths
        {
            const char PathSeparator = '.';

            /// <summary>The expression builder at <paramref name="nodePath"/>, or null.</summary>
            public static ExpressionBuilder Resolve(WorkflowBuilder workflowBuilder, string nodePath)
            {
                var indices = Parse(nodePath);
                if (indices == null || indices.Length == 0)
                {
                    return null;
                }

                var workflow = workflowBuilder.Workflow;
                var result = default(ExpressionBuilder);
                for (int i = 0; i < indices.Length; i++)
                {
                    if (workflow == null || indices[i] >= workflow.Count)
                    {
                        return null;
                    }

                    result = Core(workflow[indices[i]].Value);
                    workflow = Nested(result);
                }

                return result;
            }

            /// <summary>
            /// True when a connection runs from <paramref name="source"/> to
            /// <paramref name="target"/> in the workflow at <paramref name="workflowPath"/>. An
            /// address which cannot be walked reads as connected, because a connection reported as
            /// missing when it is only unknown would be worse than saying nothing.
            /// </summary>
            public static bool IsConnected(
                WorkflowBuilder workflowBuilder,
                string workflowPath,
                ExpressionBuilder source,
                ExpressionBuilder target)
            {
                var workflow = ResolveWorkflow(workflowBuilder, workflowPath);
                if (workflow == null)
                {
                    return true;
                }

                foreach (var node in workflow)
                {
                    if (Core(node.Value) != source)
                    {
                        continue;
                    }

                    foreach (var edge in node.Successors)
                    {
                        if (Core(edge.Target.Value) == target)
                        {
                            return true;
                        }
                    }

                    return false;
                }

                return true;
            }

            /// <summary>The graph at the specified address, the root workflow for an empty one.</summary>
            static ExpressionBuilderGraph ResolveWorkflow(WorkflowBuilder workflowBuilder, string workflowPath)
            {
                var indices = Parse(workflowPath);
                if (indices == null)
                {
                    return null;
                }

                var workflow = workflowBuilder.Workflow;
                for (int i = 0; i < indices.Length; i++)
                {
                    if (workflow == null || indices[i] >= workflow.Count)
                    {
                        return null;
                    }

                    workflow = Nested(Core(workflow[indices[i]].Value));
                }

                return workflow;
            }

            /// <summary>The address of <paramref name="target"/> in the open workflow, or null.</summary>
            public static string GetPath(WorkflowBuilder workflowBuilder, ExpressionBuilder target)
            {
                var indices = new List<int>();
                return Search(workflowBuilder.Workflow, target, indices) ? Format(indices) : null;
            }

            /// <summary>
            /// The path of the included file which makes <paramref name="path"/> read only, or null
            /// when the address is editable. A node inside an included workflow is read only, and so
            /// is the included workflow itself, but the node holding the include is not.
            /// </summary>
            public static string FindIncludePath(WorkflowBuilder workflowBuilder, string path, bool workflow)
            {
                var indices = Parse(path);
                if (indices == null)
                {
                    return null;
                }

                var graph = workflowBuilder.Workflow;
                var last = indices.Length - 1;
                for (int i = 0; i < indices.Length; i++)
                {
                    if (graph == null || indices[i] >= graph.Count)
                    {
                        return null;
                    }

                    var builder = Core(graph[indices[i]].Value);
                    var include = builder as IncludeWorkflowBuilder;
                    if (include != null && (workflow || i < last))
                    {
                        return string.IsNullOrEmpty(include.Path) ? "(unnamed)" : include.Path;
                    }

                    graph = Nested(builder);
                }

                return null;
            }

            static bool Search(ExpressionBuilderGraph workflow, ExpressionBuilder target, List<int> indices)
            {
                for (int i = 0; i < workflow.Count; i++)
                {
                    var builder = Core(workflow[i].Value);
                    if (builder == target)
                    {
                        indices.Add(i);
                        return true;
                    }

                    var nested = Nested(builder);
                    if (nested != null)
                    {
                        indices.Add(i);
                        if (Search(nested, target, indices))
                        {
                            return true;
                        }

                        indices.RemoveAt(indices.Count - 1);
                    }
                }

                return false;
            }

            /// <summary>
            /// The builder a node really holds, without the inspector the editor wraps every node in
            /// and without the decorator a disabled node wears, so that a node keeps its identity
            /// across an enable or a disable in the same batch.
            /// </summary>
            static ExpressionBuilder Core(ExpressionBuilder builder)
            {
                var unwrapped = ExpressionBuilder.Unwrap(builder);
                var disabled = unwrapped as DisableBuilder;
                return disabled != null ? disabled.Builder : unwrapped;
            }

            /// <summary>The graph inside a node, or null when the node holds none or is an include.</summary>
            static ExpressionBuilderGraph Nested(ExpressionBuilder builder)
            {
                var nested = ExpressionBuilder.GetWorkflowElement(builder) as IWorkflowExpressionBuilder;
                return nested == null || nested is IncludeWorkflowBuilder ? null : nested.Workflow;
            }

            static int[] Parse(string path)
            {
                if (string.IsNullOrEmpty(path))
                {
                    return new int[0];
                }

                var elements = path.Split(PathSeparator);
                var indices = new int[elements.Length];
                for (int i = 0; i < elements.Length; i++)
                {
                    if (!int.TryParse(elements[i], out indices[i]) || indices[i] < 0)
                    {
                        // not an address at all; the editing service writes the refusal for it
                        return null;
                    }
                }

                return indices;
            }

            static string Format(List<int> indices)
            {
                var text = new System.Text.StringBuilder();
                for (int i = 0; i < indices.Count; i++)
                {
                    if (i > 0)
                    {
                        text.Append(PathSeparator);
                    }

                    text.Append(indices[i]);
                }

                return text.ToString();
            }
        }
    }
}
