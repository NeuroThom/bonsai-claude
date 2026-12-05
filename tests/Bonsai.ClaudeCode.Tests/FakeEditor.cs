using System;
using System.Collections.Generic;
using System.Linq;
using Bonsai.Dag;
using Bonsai.Design;
using Bonsai.Expressions;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// A stand in for the workflow editing service the editor serves. Edits are applied to a real
    /// <see cref="ExpressionBuilderGraph"/>, so node addresses are produced and consumed exactly as
    /// the editor produces and consumes them, including the renumbering that makes an address go
    /// stale in the middle of a batch.
    /// </summary>
    /// <remarks>
    /// Only the root graph can be edited here. A nested workflow is built by the test and is only
    /// read, which is all the refusal rules need.
    /// </remarks>
    sealed class FakeEditingService : IWorkflowEditingService
    {
        public const string Namespace = "Bonsai.Reactive";

        readonly List<WorkflowOperatorDescriptor> toolbox = new List<WorkflowOperatorDescriptor>();

        public FakeEditingService()
        {
            WorkflowBuilder = new WorkflowBuilder();
            Calls = new List<string>();
            foreach (var name in new[] { "Timer", "Delay", "Take" })
            {
                toolbox.Add(new WorkflowOperatorDescriptor(
                    name, Namespace, Namespace + "." + name, name, ElementCategory.Combinator));
            }

            toolbox.Add(new WorkflowOperatorDescriptor(
                "Timer", "Bonsai.Dsp", "Bonsai.Dsp.Timer", "another timer", ElementCategory.Combinator));
        }

        /// <summary>The workflow the fake editor has open.</summary>
        public WorkflowBuilder WorkflowBuilder { get; private set; }

        /// <summary>Every call the service received, in order, as readable text.</summary>
        public List<string> Calls { get; private set; }

        /// <summary>The XML <see cref="GetWorkflowXml"/> answers with.</summary>
        public string Xml { get; set; } = DefaultXml;

        /// <summary>False while the fake editor is running the workflow.</summary>
        public bool CanEditValue { get; set; } = true;

        /// <summary>
        /// True to move the source node to the front of the graph on every connection, which is
        /// what the editor's topological sort does often enough to break a remembered address.
        /// </summary>
        public bool ReorderOnConnect { get; set; }

        /// <summary>False to have the editor create a node and refuse to connect it.</summary>
        public bool ConnectOnCreate { get; set; } = true;

        /// <summary>The error an edit raises, if any.</summary>
        public Exception NextError { get; set; }

        /// <summary>How many edits of a batch succeed before <see cref="NextError"/> is raised.</summary>
        public int FailAfter { get; set; }

        /// <summary>The last transaction started, so a test can see whether it was committed.</summary>
        public FakeTransaction Transaction { get; private set; }

        /// <summary>
        /// A workflow declaring the prefixes a Bonsai file declares, which is where the prefixed
        /// form of an operator name is resolved from.
        /// </summary>
        public const string DefaultXml =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
            "<WorkflowBuilder Version=\"2.9.0\"\r\n" +
            "                 xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"\r\n" +
            "                 xmlns:rx=\"clr-namespace:Bonsai.Reactive;assembly=Bonsai.Core\"\r\n" +
            "                 xmlns=\"https://bonsai-rx.org/2018/workflow\">\r\n" +
            "  <Workflow><Nodes /><Edges /></Workflow>\r\n" +
            "</WorkflowBuilder>";

        public bool CanEdit
        {
            get { return CanEditValue; }
        }

        #region Reading

        public string GetWorkflowXml(string workflowPath)
        {
            Calls.Add("getWorkflowXml " + Quote(workflowPath));
            return Xml;
        }

        public IReadOnlyList<WorkflowOperatorDescriptor> FindOperators(string query, int maxResults)
        {
            if (string.IsNullOrEmpty(query))
            {
                throw new ArgumentException("The query cannot be empty.", "query");
            }

            var matches = toolbox
                .Where(element =>
                    string.Equals(element.FullyQualifiedName, query, StringComparison.Ordinal) ||
                    string.Equals(element.ToString(), query, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(element.Name, query, StringComparison.OrdinalIgnoreCase))
                .Take(maxResults)
                .ToList();
            return matches;
        }

        #endregion

        #region Transactions

        public IWorkflowEditTransaction BeginEdit(string description)
        {
            if (Transaction != null && !Transaction.Completed)
            {
                throw new InvalidOperationException("A workflow edit transaction is already in progress.");
            }

            if (!CanEdit)
            {
                throw new WorkflowEditException("The workflow cannot be edited while it is running.");
            }

            Calls.Add("beginEdit " + Quote(description));
            Transaction = new FakeTransaction(this, description, Workflow.ToArray());
            return Transaction;
        }

        /// <summary>Puts the graph back as it was when the transaction started.</summary>
        internal void Rollback(Node<ExpressionBuilder, ExpressionBuilderArgument>[] snapshot)
        {
            while (Workflow.Count > 0)
            {
                Workflow.RemoveAt(Workflow.Count - 1);
            }

            foreach (var node in snapshot)
            {
                Workflow.Add(node);
            }
        }

        #endregion

        #region Editing

        public string CreateNode(string workflowPath, string operatorName, string targetNodePath, bool branch)
        {
            Calls.Add("createNode " + Quote(operatorName) + " in " + Quote(workflowPath)
                + " after " + Quote(targetNodePath) + (branch ? " branch" : string.Empty));
            RequireRootGraph(workflowPath);
            Fail();
            var matches = FindOperators(operatorName, 2);
            if (matches.Count == 0)
            {
                throw new WorkflowEditException("No operator named '" + operatorName + "' was found in the toolbox.");
            }

            if (matches.Count > 1)
            {
                throw new WorkflowEditException("The operator name '" + operatorName + "' is ambiguous.");
            }

            // Timer stands in for a source here, which the editor creates but will not connect,
            // because a source takes no input.
            var takesInput = matches[0].Name != "Timer";
            return Append(new TestBuilder(matches[0].Name, takesInput ? 1 : 0), targetNodePath, takesInput);
        }

        public string CreateInclude(string workflowPath, string includePath, string targetNodePath, bool branch)
        {
            Calls.Add("createInclude " + Quote(includePath) + " after " + Quote(targetNodePath));
            RequireRootGraph(workflowPath);
            Fail();
            return Append(new TestBuilder(includePath), targetNodePath, takesInput: true);
        }

        public string CreateSubject(string workflowPath, string subjectName, bool multicast, string targetNodePath, bool branch)
        {
            Calls.Add("createSubject " + Quote(subjectName) + (multicast ? " multicast" : " subscribe")
                + " after " + Quote(targetNodePath));
            RequireRootGraph(workflowPath);
            Fail();
            return Append(new TestBuilder(subjectName), targetNodePath, multicast);
        }

        public void Connect(string sourceNodePath, string targetNodePath)
        {
            Calls.Add("connect " + Quote(sourceNodePath) + " to " + Quote(targetNodePath));
            Fail();
            var source = Resolve(sourceNodePath);
            Resolve(targetNodePath);
            if (ReorderOnConnect)
            {
                Workflow.Remove(source);
                Workflow.Insert(0, source);
            }
        }

        public void Disconnect(string sourceNodePath, string targetNodePath)
        {
            Calls.Add("disconnect " + Quote(sourceNodePath) + " from " + Quote(targetNodePath));
            Fail();
            Resolve(sourceNodePath);
            Resolve(targetNodePath);
        }

        public void Delete(IReadOnlyList<string> nodePaths)
        {
            Calls.Add("delete " + Quote(string.Join(", ", nodePaths.ToArray())));
            Fail();
            foreach (var node in nodePaths.Select(Resolve).ToList())
            {
                Workflow.Remove(node);
            }
        }

        public void SetProperty(string nodePath, string propertyName, string value)
        {
            Calls.Add("setProperty " + Quote(nodePath) + " " + propertyName + "=" + value);
            Fail();
            var node = Resolve(nodePath);
            var builder = node.Value as TestBuilder;
            if (builder != null)
            {
                builder.Properties[propertyName] = value;
            }
        }

        public string Group(IReadOnlyList<string> nodePaths)
        {
            Calls.Add("group " + Quote(string.Join(", ", nodePaths.ToArray())));
            Fail();
            var grouped = nodePaths.Select(Resolve).ToList();
            var nested = new ExpressionBuilderGraph();
            foreach (var node in grouped)
            {
                Workflow.Remove(node);
                nested.Add(node.Value);
            }

            return Append(new GroupWorkflowBuilder(nested));
        }

        public void Ungroup(IReadOnlyList<string> nodePaths)
        {
            Calls.Add("ungroup " + Quote(string.Join(", ", nodePaths.ToArray())));
            Fail();
            foreach (var path in nodePaths)
            {
                Resolve(path);
            }
        }

        public void Enable(IReadOnlyList<string> nodePaths)
        {
            Calls.Add("enable " + Quote(string.Join(", ", nodePaths.ToArray())));
            Fail();
        }

        public void Disable(IReadOnlyList<string> nodePaths)
        {
            Calls.Add("disable " + Quote(string.Join(", ", nodePaths.ToArray())));
            Fail();
        }

        /// <summary>
        /// Replaces the group at the address with a node named after the include path, in place, as
        /// the editor does. No file is written: the file belongs to the editor, and is tested there.
        /// </summary>
        public string SaveAsWorkflow(string nodePath, string name, bool overwrite)
        {
            Calls.Add("saveAsWorkflow " + Quote(nodePath) + " as " + Quote(name) + (overwrite ? " overwrite" : string.Empty));
            Fail();
            var node = Resolve(nodePath);
            if (!(ExpressionBuilder.Unwrap(node.Value) is GroupWorkflowBuilder))
            {
                throw new WorkflowEditException(
                    "The node at the path '" + nodePath + "' is not a group. Group the nodes first, then save the group as a workflow.");
            }

            var index = Workflow.IndexOf(node);
            Workflow.RemoveAt(index);
            Workflow.Insert(index, new Node<ExpressionBuilder, ExpressionBuilderArgument>(
                new TestBuilder("Extensions\\" + name + ".bonsai")));
            return index.ToString();
        }

        #endregion

        #region Graph

        public ExpressionBuilderGraph Workflow
        {
            get { return WorkflowBuilder.Workflow; }
        }

        /// <summary>The names of the nodes of the root graph, in address order.</summary>
        public string[] NodeNames
        {
            get { return Workflow.Select(node => node.Value.ToString()).ToArray(); }
        }

        /// <summary>Adds a node to the root graph and answers with its address.</summary>
        public string Append(ExpressionBuilder builder)
        {
            Workflow.Add(builder);
            return (Workflow.Count - 1).ToString();
        }

        /// <summary>
        /// Adds a node and connects it to the target the way the editor does, which is to say not
        /// at all when the new node takes no input, or when <see cref="ConnectOnCreate"/> says the
        /// editor refused the connection for a reason of its own.
        /// </summary>
        string Append(ExpressionBuilder builder, string targetNodePath, bool takesInput)
        {
            var node = Workflow.Add(builder);
            if (!string.IsNullOrEmpty(targetNodePath) && takesInput && ConnectOnCreate)
            {
                Workflow.AddEdge(Resolve(targetNodePath), node, new ExpressionBuilderArgument());
            }

            return (Workflow.Count - 1).ToString();
        }

        Node<ExpressionBuilder, ExpressionBuilderArgument> Resolve(string nodePath)
        {
            int index;
            if (!int.TryParse(nodePath, out index) || index < 0 || index >= Workflow.Count)
            {
                throw new WorkflowEditException("There is no node at the path '" + nodePath + "'.");
            }

            return Workflow[index];
        }

        void RequireRootGraph(string workflowPath)
        {
            if (!string.IsNullOrEmpty(workflowPath))
            {
                throw new WorkflowEditException(
                    "The fake editor only creates nodes in the root graph, not in '" + workflowPath + "'.");
            }
        }

        int editCalls;

        void Fail()
        {
            var index = editCalls++;
            var error = NextError;
            if (error != null && index >= FailAfter)
            {
                NextError = null;
                throw error;
            }
        }

        static string Quote(string value)
        {
            return "'" + (value ?? string.Empty) + "'";
        }

        #endregion
    }

    /// <summary>One batch of fake edits, which rolls the graph back unless it is committed.</summary>
    sealed class FakeTransaction : IWorkflowEditTransaction
    {
        readonly FakeEditingService service;
        readonly Node<ExpressionBuilder, ExpressionBuilderArgument>[] snapshot;

        public FakeTransaction(
            FakeEditingService editingService,
            string description,
            Node<ExpressionBuilder, ExpressionBuilderArgument>[] nodes)
        {
            service = editingService;
            Description = description;
            snapshot = nodes;
        }

        public string Description { get; private set; }

        public bool Committed { get; private set; }

        public bool RolledBack { get; private set; }

        public bool Completed
        {
            get { return Committed || RolledBack; }
        }

        public void Commit()
        {
            if (Completed)
            {
                throw new InvalidOperationException("The workflow edit transaction has already been completed.");
            }

            Committed = true;
            service.Calls.Add("commit");
        }

        public void Dispose()
        {
            if (Completed)
            {
                return;
            }

            RolledBack = true;
            service.Calls.Add("rollback");
            service.Rollback(snapshot);
        }
    }

    /// <summary>A node of the fake workflow, named so that a test can read the graph.</summary>
    sealed class TestBuilder : ExpressionBuilder
    {
        readonly string name;
        readonly int maxArguments;

        public TestBuilder(string builderName, int arguments = 1)
        {
            name = builderName;
            maxArguments = arguments;
            Properties = new Dictionary<string, string>();
        }

        public Dictionary<string, string> Properties { get; private set; }

        public override Range<int> ArgumentRange
        {
            get { return Range.Create(0, maxArguments); }
        }

        public override System.Linq.Expressions.Expression Build(
            IEnumerable<System.Linq.Expressions.Expression> arguments)
        {
            throw new NotSupportedException();
        }

        public override string ToString()
        {
            return name;
        }
    }

    /// <summary>A stand in for the editor node selection.</summary>
    sealed class FakeSelectionService : IWorkflowSelectionService
    {
        public string SelectedWorkflowPath { get; set; }

        public IReadOnlyList<string> SelectedNodePaths { get; set; } = new string[0];

        public IReadOnlyList<ExpressionBuilder> GetSelectedBuilders()
        {
            return new ExpressionBuilder[0];
        }

        public event EventHandler SelectionChanged
        {
            add { }
            remove { }
        }
    }

    /// <summary>
    /// A stand in for the editor node selection which serves the builders a test selects, and
    /// raises the selection change when the test asks.
    /// </summary>
    sealed class FakeNodeSelection : IWorkflowSelectionService
    {
        readonly List<ExpressionBuilder> builders = new List<ExpressionBuilder>();
        readonly List<string> paths = new List<string>();

        public string SelectedWorkflowPath { get; set; }

        public IReadOnlyList<string> SelectedNodePaths
        {
            get { return paths.ToArray(); }
        }

        public IReadOnlyList<ExpressionBuilder> GetSelectedBuilders()
        {
            return builders.ToArray();
        }

        public event EventHandler SelectionChanged;

        /// <summary>
        /// Selects the nodes at the specified paths of the root graph of the workflow, and raises
        /// the selection change.
        /// </summary>
        public void Select(ExpressionBuilderGraph workflow, params string[] nodePaths)
        {
            builders.Clear();
            paths.Clear();
            foreach (var path in nodePaths)
            {
                builders.Add(ExpressionBuilder.Unwrap(workflow[int.Parse(path)].Value));
                paths.Add(path);
            }

            SelectedWorkflowPath = nodePaths.Length > 0 ? string.Empty : null;
            var handler = SelectionChanged;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// A stand in for the editor running state. The test raises the events, in the order and with
    /// the running flag the editor uses: the flag is already set when the workflow starts, and is
    /// still set while the stop is being raised.
    /// </summary>
    sealed class FakeEditorState : IWorkflowEditorState
    {
        public bool WorkflowRunning { get; set; }

        public event EventHandler WorkflowStarted;

        public event EventHandler WorkflowStopped;

        /// <summary>The number of handlers hooked to the two events.</summary>
        public int HandlerCount
        {
            get
            {
                return (WorkflowStarted != null ? WorkflowStarted.GetInvocationList().Length : 0)
                    + (WorkflowStopped != null ? WorkflowStopped.GetInvocationList().Length : 0);
            }
        }

        /// <summary>Raises the start of a run, which the editor does after building the workflow.</summary>
        public void Start()
        {
            WorkflowRunning = true;
            var handler = WorkflowStarted;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        /// <summary>Raises the end of a run, which the editor does after disposing the workflow.</summary>
        public void Stop()
        {
            var handler = WorkflowStopped;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }

            WorkflowRunning = false;
        }
    }

    /// <summary>The services the plugin asks the editor for.</summary>
    sealed class FakeServiceProvider : IServiceProvider
    {
        readonly Dictionary<Type, object> services = new Dictionary<Type, object>();

        public void Add(Type serviceType, object service)
        {
            services[serviceType] = service;
        }

        public object GetService(Type serviceType)
        {
            object service;
            return services.TryGetValue(serviceType, out service) ? service : null;
        }
    }
}
