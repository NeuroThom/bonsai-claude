using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Bonsai.Design;
using Bonsai.Expressions;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Represents a listener which, while a workflow runs in the editor, counts the watch
    /// notifications of every node and produces readings of them. The watch and error sequences
    /// of every node are subscribed. The output sequence is subscribed only for selected nodes,
    /// at most <see cref="MaxValueSizeNodes"/> of them, and only to describe the size of at most
    /// one value per node per second, so no value flowing through the workflow is ever kept.
    /// </summary>
    /// <remarks>
    /// The listener holds no subscription until it is enabled. It follows the editor on the UI
    /// thread. It begins listening when the workflow starts, or at once when it is enabled while
    /// the workflow runs, and keeps a final reading when the workflow stops. Node paths are valid
    /// only until the structure of the workflow is next changed, so
    /// <see cref="InvalidateIfChanged"/> must be called whenever the workflow may have changed.
    /// The editor state is resolved here and nowhere else, so editors built before the service
    /// existed fail to load it in one known place, and the listener then never listens.
    /// </remarks>
    sealed class WorkflowWatchListener : IDisposable
    {
        /// <summary>
        /// The most selected nodes whose value sizes are described at once.
        /// </summary>
        public const int MaxValueSizeNodes = 10;

        /// <summary>
        /// The editor service provider, which serves the open workflow afresh at every start.
        /// </summary>
        readonly IServiceProvider provider;

        /// <summary>
        /// The paths of the selected nodes whose value sizes are described while listening.
        /// </summary>
        readonly HashSet<string> valueSizePaths = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Reads whether the editor is running the workflow, or <see langword="null"/> if the
        /// editor cannot tell.
        /// </summary>
        Func<bool> getWorkflowRunning;

        /// <summary>
        /// Unhooks the editor state events, or <see langword="null"/> if none were hooked.
        /// </summary>
        Action unhookEditorState;

        /// <summary>
        /// A value indicating whether the listener is enabled.
        /// </summary>
        bool enabled;

        /// <summary>
        /// A value indicating whether the listener has been disposed.
        /// </summary>
        bool disposed;

        /// <summary>
        /// The run being listened to, or <see langword="null"/> when not listening.
        /// </summary>
        WatchedRun run;

        /// <summary>
        /// The final reading of the last run listened to, or <see langword="null"/>.
        /// </summary>
        WorkflowWatchReading lastRun;

        /// <summary>
        /// The workflow the last run was listened to in, held only as long as its reading, or
        /// <see langword="null"/>.
        /// </summary>
        WorkflowBuilder lastRunWorkflow;

        /// <summary>
        /// Every node of the last run, with its path, held only as long as its reading, or
        /// <see langword="null"/>.
        /// </summary>
        IReadOnlyList<KeyValuePair<string, InspectBuilder>> lastRunNodes;

        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowWatchListener"/> class. Must be
        /// called on the UI thread.
        /// </summary>
        /// <param name="provider">The editor service provider.</param>
        public WorkflowWatchListener(IServiceProvider provider)
        {
            this.provider = provider ?? throw new ArgumentNullException(nameof(provider));
            try
            {
                HookEditorState();
            }
            catch (TypeLoadException ex)
            {
                // Editors built before the editor state service existed cannot resolve it, and
                // the listener then never listens.
                Trace.TraceWarning("{0}", ex.Message);
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the listener counts the watch notifications of
        /// the running workflow. Enabling it while the workflow runs begins listening at once.
        /// Disabling it releases every subscription, discards the last run and forgets the nodes
        /// whose value sizes were described. Must be set on the UI thread.
        /// </summary>
        public bool Enabled
        {
            get { return enabled; }
            set
            {
                if (enabled == value)
                {
                    return;
                }

                enabled = value;
                if (value)
                {
                    if (run == null && IsWorkflowRunning())
                    {
                        Attach();
                    }
                }
                else
                {
                    Detach();
                    Invalidate();
                    valueSizePaths.Clear();
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether the listener is subscribed to the nodes of a running
        /// workflow.
        /// </summary>
        public bool Listening
        {
            get { return run != null; }
        }

        /// <summary>
        /// Occurs on the UI thread when the value of <see cref="Listening"/> changes, which is
        /// when the listener begins listening to a run and when it stops. It is not raised while
        /// the listener is being disposed.
        /// </summary>
        public event EventHandler ListeningChanged;

        /// <summary>
        /// Gets the number of output sequences subscribed to describe value sizes.
        /// </summary>
        internal int ValueSizeSubscriptionCount
        {
            get { return run != null ? run.SizeSubscriptions.Count : 0; }
        }

        /// <summary>
        /// Returns a value indicating whether the value sizes of the node at the specified path
        /// are being described.
        /// </summary>
        /// <param name="path">The path of the node.</param>
        /// <returns>
        /// <see langword="true"/> if the output sequence of the node is subscribed to describe
        /// value sizes, or <see langword="false"/> if it is not.
        /// </returns>
        internal bool IsDescribingValueSize(string path)
        {
            return run != null && path != null && run.SizePaths.Contains(path);
        }

        /// <summary>
        /// Discards the reading kept from the last run, together with what was held to tell
        /// whether the workflow has changed since.
        /// </summary>
        public void Invalidate()
        {
            lastRun = null;
            lastRunWorkflow = null;
            lastRunNodes = null;
        }

        /// <summary>
        /// Discards the reading kept from the last run if the structure of the workflow has
        /// changed since that run, or the editor serves a different workflow. Navigation and
        /// property edits keep the reading. Must be called on the UI thread whenever the workflow
        /// may have changed.
        /// </summary>
        /// <remarks>
        /// The reading is kept when the editor serves the same <see cref="WorkflowBuilder"/>
        /// instance as when the run began, and walking its nodes yields the same paths for the
        /// same <see cref="InspectBuilder"/> instances, in the same order.
        /// </remarks>
        public void InvalidateIfChanged()
        {
            if (lastRun == null)
            {
                Invalidate();
                return;
            }

            try
            {
                var workflowBuilder = provider.GetService(typeof(WorkflowBuilder)) as WorkflowBuilder;
                if (workflowBuilder == null ||
                    !ReferenceEquals(workflowBuilder, lastRunWorkflow) ||
                    !HaveSameNodes(WorkflowNodePaths.GetInspectBuilders(workflowBuilder), lastRunNodes))
                {
                    Invalidate();
                }
            }
            catch (Exception ex)
            {
                // This runs inside an editor command, which must not fail because the workflow
                // could not be compared. The reading is discarded, since it may no longer hold.
                Trace.TraceError("{0}", ex);
                Invalidate();
            }
        }

        /// <summary>
        /// Sets the paths of the selected nodes whose value sizes are described while listening.
        /// Only the first <see cref="MaxValueSizeNodes"/> of them in workflow order are
        /// described. The output sequence of a node which leaves the selection is released at
        /// once. Must be called on the UI thread.
        /// </summary>
        /// <param name="paths">
        /// The editor paths of the selected nodes, or <see langword="null"/> if nothing is selected.
        /// </param>
        public void SetValueSizePaths(IReadOnlyList<string> paths)
        {
            valueSizePaths.Clear();
            if (paths != null && enabled)
            {
                foreach (var path in paths)
                {
                    if (path != null)
                    {
                        valueSizePaths.Add(path);
                    }
                }
            }

            if (run != null)
            {
                UpdateValueSizeSubscriptions(run);
            }
        }

        /// <summary>
        /// Returns a value indicating whether two walks of a workflow yield the same paths for the
        /// same nodes, in the same order.
        /// </summary>
        /// <param name="current">The nodes of the workflow now.</param>
        /// <param name="previous">The nodes of the workflow when the run began, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if the two walks are the same.</returns>
        static bool HaveSameNodes(
            IReadOnlyList<KeyValuePair<string, InspectBuilder>> current,
            IReadOnlyList<KeyValuePair<string, InspectBuilder>> previous)
        {
            if (previous == null || current.Count != previous.Count)
            {
                return false;
            }

            for (int i = 0; i < current.Count; i++)
            {
                if (!ReferenceEquals(current[i].Value, previous[i].Value) ||
                    !string.Equals(current[i].Key, previous[i].Key, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Returns a reading of the run being listened to, or the reading kept from the last run.
        /// Must be called on the UI thread.
        /// </summary>
        /// <returns>
        /// The reading, or <see langword="null"/> if there is nothing to report.
        /// </returns>
        public WorkflowWatchReading GetReading()
        {
            if (run != null)
            {
                return TakeReading(run, workflowRunning: true);
            }

            return lastRun;
        }

        /// <summary>
        /// Resolves the editor state service and hooks its events.
        /// </summary>
        /// <remarks>
        /// Kept out of line so a missing editor state type surfaces as a
        /// <see cref="TypeLoadException"/> when this method is compiled, inside the constructor's
        /// try block. The service itself is held only through delegates, never as a field of its
        /// own type.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        void HookEditorState()
        {
            var editorState = provider.GetService(typeof(IWorkflowEditorState)) as IWorkflowEditorState;
            if (editorState == null)
            {
                return;
            }

            editorState.WorkflowStarted += editorState_WorkflowStarted;
            editorState.WorkflowStopped += editorState_WorkflowStopped;
            getWorkflowRunning = () => editorState.WorkflowRunning;
            unhookEditorState = () =>
            {
                editorState.WorkflowStarted -= editorState_WorkflowStarted;
                editorState.WorkflowStopped -= editorState_WorkflowStopped;
            };
        }

        /// <summary>
        /// Returns a value indicating whether the editor is running the workflow.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> if the workflow is running, or <see langword="false"/> if it is
        /// not or the editor cannot tell.
        /// </returns>
        bool IsWorkflowRunning()
        {
            return getWorkflowRunning != null && getWorkflowRunning();
        }

        /// <summary>
        /// Begins listening to the new run, replacing the reading kept from the last one. Raised
        /// on the UI thread after the workflow is built and before it is subscribed, so every
        /// subscription of the run is seen.
        /// </summary>
        /// <param name="sender">The editor state.</param>
        /// <param name="e">The event data.</param>
        void editorState_WorkflowStarted(object sender, EventArgs e)
        {
            if (!enabled || disposed)
            {
                return;
            }

            Detach();
            Invalidate();
            Attach();
        }

        /// <summary>
        /// Keeps the final reading of the run, with the last value sizes described, and releases
        /// its subscriptions. Raised on the UI thread after the subscriptions of the run have been
        /// torn down. The editor also raises it without a start, which does nothing here.
        /// </summary>
        /// <param name="sender">The editor state.</param>
        /// <param name="e">The event data.</param>
        void editorState_WorkflowStopped(object sender, EventArgs e)
        {
            if (run == null)
            {
                return;
            }

            lastRun = TakeReading(run, workflowRunning: false);
            lastRunWorkflow = run.WorkflowBuilder;
            lastRunNodes = run.Entries;
            Detach();
        }

        /// <summary>
        /// Subscribes to every node of the workflow open in the editor, and to the output of the
        /// selected nodes whose value sizes are described. The workflow is fetched from the editor
        /// each time, because the editor replaces it when another file is opened.
        /// </summary>
        void Attach()
        {
            if (disposed)
            {
                return;
            }

            var workflowBuilder = provider.GetService(typeof(WorkflowBuilder)) as WorkflowBuilder;
            if (workflowBuilder == null)
            {
                return;
            }

            var listeningStart = Stopwatch.GetTimestamp();
            var counters = new Dictionary<object, WorkflowWatchCounter>(ReferenceComparer.Instance);
            var nodes = new List<WatchedNode>();
            IReadOnlyList<KeyValuePair<string, InspectBuilder>> entries;
            try
            {
                entries = WorkflowNodePaths.GetInspectBuilders(workflowBuilder);
                foreach (var entry in entries)
                {
                    nodes.Add(CreateNode(entry.Key, entry.Value, listeningStart, counters));
                }
            }
            catch (Exception ex)
            {
                // This runs inside the editor's start of the workflow, which must not fail because
                // the workflow could not be listened to. Nothing is left subscribed.
                foreach (var counter in counters.Values)
                {
                    counter.Dispose();
                }

                Trace.TraceError("{0}", ex);
                return;
            }

            run = new WatchedRun(
                workflowBuilder,
                entries,
                listeningStart,
                nodes,
                new List<WorkflowWatchCounter>(counters.Values));
            UpdateValueSizeSubscriptions(run);
            OnListeningChanged();
        }

        /// <summary>
        /// Subscribes to the output of every selected node whose value sizes are described, up to
        /// <see cref="MaxValueSizeNodes"/> nodes in workflow order, and releases the output of
        /// every other node. Nodes which share an output sequence share one subscription.
        /// </summary>
        /// <param name="watchedRun">The run being listened to.</param>
        void UpdateValueSizeSubscriptions(WatchedRun watchedRun)
        {
            var wanted = new Dictionary<object, WatchedNode>(ReferenceComparer.Instance);
            var selectedNodes = new List<WatchedNode>();
            if (valueSizePaths.Count > 0)
            {
                foreach (var node in watchedRun.Nodes)
                {
                    if (selectedNodes.Count >= MaxValueSizeNodes)
                    {
                        break;
                    }

                    if (node.Output == null || !valueSizePaths.Contains(node.Path))
                    {
                        continue;
                    }

                    selectedNodes.Add(node);
                    if (!wanted.ContainsKey(node.Output))
                    {
                        wanted.Add(node.Output, node);
                    }
                }
            }

            var subscriptions = watchedRun.SizeSubscriptions;
            var released = new List<object>();
            foreach (var output in subscriptions.Keys)
            {
                if (!wanted.ContainsKey(output))
                {
                    released.Add(output);
                }
            }

            foreach (var output in released)
            {
                subscriptions[output].Dispose();
                subscriptions.Remove(output);
            }

            foreach (var entry in wanted)
            {
                if (subscriptions.ContainsKey(entry.Key))
                {
                    continue;
                }

                try
                {
                    subscriptions.Add(
                        entry.Key,
                        new WorkflowWatchSizeSubscription(entry.Value.Output, entry.Value.DeclaredType));
                }
                catch (Exception ex)
                {
                    // This can run inside the editor's start of the workflow, which must not fail
                    // because the size of one node could not be described.
                    Trace.TraceError("{0}", ex);
                }
            }

            var sizePaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in selectedNodes)
            {
                if (subscriptions.ContainsKey(node.Output))
                {
                    sizePaths.Add(node.Path);
                }
            }

            watchedRun.SizePaths = sizePaths;
        }

        /// <summary>
        /// Records one node and subscribes to its watch sequence, sharing the counter of any node
        /// visited before it with the same watch sequence.
        /// </summary>
        /// <param name="path">The path of the node.</param>
        /// <param name="inspectBuilder">The inspector which decorates the node.</param>
        /// <param name="listeningStart">The <see cref="Stopwatch"/> timestamp listening began at.</param>
        /// <param name="counters">The counters created so far, by watch sequence.</param>
        /// <returns>The record of the node.</returns>
        static WatchedNode CreateNode(
            string path,
            InspectBuilder inspectBuilder,
            long listeningStart,
            Dictionary<object, WorkflowWatchCounter> counters)
        {
            var observableType = inspectBuilder.ObservableType;
            var publishNotifications = inspectBuilder.PublishNotifications;
            var counter = default(WorkflowWatchCounter);

            // A node which produces no sequence, such as a disabled one, can keep the watch
            // sequence of an earlier build, so only nodes which produce one are subscribed.
            var watch = inspectBuilder.Watch;
            if (publishNotifications && watch != null && observableType != null)
            {
                try
                {
                    if (!counters.TryGetValue(watch, out counter))
                    {
                        counter = new WorkflowWatchCounter(watch, listeningStart);
                        counters.Add(watch, counter);
                    }

                    // Nodes which share a watch sequence each have their own error sequence, and
                    // only the node which really produces the sequence reports errors on it.
                    var errors = inspectBuilder.ErrorEx;
                    if (errors != null)
                    {
                        counter.AddErrors(errors);
                    }
                }
                catch (Exception ex)
                {
                    // This runs inside the editor's start of the workflow, which must not fail
                    // because one node could not be listened to.
                    Trace.TraceError("{0}", ex);
                }
            }

            // The output sequence is only recorded here. It is subscribed later, and only while
            // the node is selected.
            var output = publishNotifications && observableType != null ? inspectBuilder.Output : null;
            return new WatchedNode(
                path,
                ExpressionBuilder.GetElementDisplayName(inspectBuilder),
                observableType != null ? GetTypeName(observableType) : null,
                publishNotifications,
                counter,
                output,
                output != null ? observableType : null);
        }

        /// <summary>
        /// Releases every subscription of the run being listened to, if any.
        /// </summary>
        void Detach()
        {
            if (run != null)
            {
                run.Dispose();
                run = null;
                OnListeningChanged();
            }
        }

        /// <summary>
        /// Raises the <see cref="ListeningChanged"/> event, unless the listener has been disposed.
        /// </summary>
        void OnListeningChanged()
        {
            var handler = ListeningChanged;
            if (handler != null && !disposed)
            {
                handler(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Reads every node of a run at the present time.
        /// </summary>
        /// <param name="watchedRun">The run to read.</param>
        /// <param name="workflowRunning">
        /// <see langword="true"/> while the workflow runs, or <see langword="false"/> for the
        /// final reading of the run.
        /// </param>
        /// <returns>The reading.</returns>
        static WorkflowWatchReading TakeReading(WatchedRun watchedRun, bool workflowRunning)
        {
            var timestamp = Stopwatch.GetTimestamp();

            // Each counter is read once, so nodes which share it report the same values and the
            // rate is measured once per reading.
            var snapshots = new Dictionary<WorkflowWatchCounter, WorkflowWatchCounter.Snapshot>();
            foreach (var counter in watchedRun.Counters)
            {
                snapshots[counter] = counter.Read(timestamp, final: !workflowRunning);
            }

            var nodes = new List<WorkflowWatchNodeReading>(watchedRun.Nodes.Count);
            foreach (var node in watchedRun.Nodes)
            {
                var snapshot = node.Counter != null ? snapshots[node.Counter] : null;
                string valueSize = null;
                WorkflowWatchSizeSubscription sizeSubscription;
                if (watchedRun.SizePaths.Contains(node.Path) &&
                    watchedRun.SizeSubscriptions.TryGetValue(node.Output, out sizeSubscription))
                {
                    valueSize = sizeSubscription.LastSize;
                }

                nodes.Add(new WorkflowWatchNodeReading(
                    node.Path,
                    node.Name,
                    node.ObservableType,
                    node.PublishNotifications,
                    snapshot,
                    valueSize));
            }

            return new WorkflowWatchReading(
                workflowRunning,
                WorkflowWatchCounter.GetElapsedTime(watchedRun.ListeningStart, timestamp),
                nodes.AsReadOnly());
        }

        /// <summary>
        /// Returns a readable name for a type, in C# style and without namespaces, such as
        /// <c>int</c>, <c>IObservable&lt;int&gt;</c> or <c>Tuple&lt;IplImage, double&gt;</c>.
        /// </summary>
        /// <param name="type">The type to name.</param>
        /// <returns>The readable name of the type.</returns>
        internal static string GetTypeName(Type type)
        {
            if (type == null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            var underlying = Nullable.GetUnderlyingType(type);
            if (underlying != null)
            {
                return GetTypeName(underlying) + "?";
            }

            if (type.IsArray)
            {
                return GetTypeName(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            }

            if (type.IsGenericType)
            {
                var name = type.Name;
                var tick = name.IndexOf('`');
                if (tick > 0)
                {
                    name = name.Substring(0, tick);
                }

                var arguments = type.GetGenericArguments();
                var argumentNames = new string[arguments.Length];
                for (int i = 0; i < arguments.Length; i++)
                {
                    argumentNames[i] = GetTypeName(arguments[i]);
                }

                return name + "<" + string.Join(", ", argumentNames) + ">";
            }

            string keyword;
            return Keywords.TryGetValue(type, out keyword) ? keyword : type.Name;
        }

        /// <summary>
        /// The C# keywords of the built-in types.
        /// </summary>
        static readonly Dictionary<Type, string> Keywords = new Dictionary<Type, string>
        {
            { typeof(bool), "bool" },
            { typeof(byte), "byte" },
            { typeof(sbyte), "sbyte" },
            { typeof(char), "char" },
            { typeof(short), "short" },
            { typeof(ushort), "ushort" },
            { typeof(int), "int" },
            { typeof(uint), "uint" },
            { typeof(long), "long" },
            { typeof(ulong), "ulong" },
            { typeof(float), "float" },
            { typeof(double), "double" },
            { typeof(decimal), "decimal" },
            { typeof(string), "string" },
            { typeof(object), "object" }
        };

        /// <summary>
        /// Stops following the editor and releases every subscription.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (unhookEditorState != null)
            {
                unhookEditorState();
                unhookEditorState = null;
            }

            getWorkflowRunning = null;
            Detach();
            Invalidate();
            valueSizePaths.Clear();
        }

        /// <summary>
        /// Represents the nodes and subscriptions of one run being listened to.
        /// </summary>
        sealed class WatchedRun : IDisposable
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="WatchedRun"/> class.
            /// </summary>
            /// <param name="workflowBuilder">The workflow the run is listened to in.</param>
            /// <param name="entries">Every node of the workflow, with its path, in workflow order.</param>
            /// <param name="listeningStart">The <see cref="Stopwatch"/> timestamp listening began at.</param>
            /// <param name="nodes">The record of each node, in workflow order.</param>
            /// <param name="counters">The distinct counters of the run.</param>
            public WatchedRun(
                WorkflowBuilder workflowBuilder,
                IReadOnlyList<KeyValuePair<string, InspectBuilder>> entries,
                long listeningStart,
                List<WatchedNode> nodes,
                List<WorkflowWatchCounter> counters)
            {
                WorkflowBuilder = workflowBuilder;
                Entries = entries;
                ListeningStart = listeningStart;
                Nodes = nodes;
                Counters = counters;
                SizeSubscriptions = new Dictionary<object, WorkflowWatchSizeSubscription>(ReferenceComparer.Instance);
                SizePaths = new HashSet<string>(StringComparer.Ordinal);
            }

            /// <summary>
            /// Gets the workflow the run is listened to in.
            /// </summary>
            public WorkflowBuilder WorkflowBuilder { get; }

            /// <summary>
            /// Gets every node of the workflow, with its path, in workflow order.
            /// </summary>
            public IReadOnlyList<KeyValuePair<string, InspectBuilder>> Entries { get; }

            /// <summary>
            /// Gets the subscriptions which describe value sizes, by output sequence.
            /// </summary>
            public Dictionary<object, WorkflowWatchSizeSubscription> SizeSubscriptions { get; }

            /// <summary>
            /// Gets or sets the paths of the nodes whose value sizes are described.
            /// </summary>
            public HashSet<string> SizePaths { get; set; }

            /// <summary>
            /// Gets the <see cref="Stopwatch"/> timestamp listening began at.
            /// </summary>
            public long ListeningStart { get; }

            /// <summary>
            /// Gets the record of each node, in workflow order.
            /// </summary>
            public List<WatchedNode> Nodes { get; }

            /// <summary>
            /// Gets the distinct counters of the run.
            /// </summary>
            public List<WorkflowWatchCounter> Counters { get; }

            /// <summary>
            /// Releases the subscriptions of every counter and every output sequence.
            /// </summary>
            public void Dispose()
            {
                foreach (var subscription in SizeSubscriptions.Values)
                {
                    subscription.Dispose();
                }

                SizeSubscriptions.Clear();
                SizePaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (var counter in Counters)
                {
                    counter.Dispose();
                }
            }
        }

        /// <summary>
        /// Represents what is recorded about one node when listening begins.
        /// </summary>
        sealed class WatchedNode
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="WatchedNode"/> class.
            /// </summary>
            /// <param name="path">The path of the node.</param>
            /// <param name="name">The display name of the node.</param>
            /// <param name="observableType">The readable name of the declared element type, or <see langword="null"/>.</param>
            /// <param name="publishNotifications">A value indicating whether the node published watch notifications.</param>
            /// <param name="counter">The counter of the node, or <see langword="null"/> if it is not listened to.</param>
            /// <param name="output">
            /// The output sequence of the node, or <see langword="null"/> if its value sizes
            /// cannot be described.
            /// </param>
            /// <param name="declaredType">
            /// The declared element type, or <see langword="null"/> if its value sizes cannot be
            /// described.
            /// </param>
            public WatchedNode(
                string path,
                string name,
                string observableType,
                bool publishNotifications,
                WorkflowWatchCounter counter,
                IObservable<IObservable<object>> output,
                Type declaredType)
            {
                Path = path;
                Name = name;
                ObservableType = observableType;
                PublishNotifications = publishNotifications;
                Counter = counter;
                Output = output;
                DeclaredType = declaredType;
            }

            /// <summary>
            /// Gets the output sequence of the node, or <see langword="null"/> if the node
            /// published no notifications or produces no sequence, so its value sizes cannot be
            /// described.
            /// </summary>
            public IObservable<IObservable<object>> Output { get; }

            /// <summary>
            /// Gets the declared element type of the node, or <see langword="null"/> if its value
            /// sizes cannot be described.
            /// </summary>
            public Type DeclaredType { get; }

            /// <summary>
            /// Gets the path of the node.
            /// </summary>
            public string Path { get; }

            /// <summary>
            /// Gets the display name of the node.
            /// </summary>
            public string Name { get; }

            /// <summary>
            /// Gets the readable name of the declared element type, or <see langword="null"/> if
            /// the node does not produce a sequence.
            /// </summary>
            public string ObservableType { get; }

            /// <summary>
            /// Gets a value indicating whether the node published watch notifications.
            /// </summary>
            public bool PublishNotifications { get; }

            /// <summary>
            /// Gets the counter of the node, or <see langword="null"/> if it is not listened to.
            /// </summary>
            public WorkflowWatchCounter Counter { get; }
        }

        /// <summary>
        /// Represents an equality comparer which compares objects by reference, so that nodes
        /// share a counter or an output subscription only when they share the very same sequence.
        /// </summary>
        sealed class ReferenceComparer : IEqualityComparer<object>
        {
            /// <summary>
            /// The single instance of the comparer.
            /// </summary>
            public static readonly ReferenceComparer Instance = new ReferenceComparer();

            /// <summary>
            /// Returns a value indicating whether two references are to the same object.
            /// </summary>
            /// <param name="x">The first object.</param>
            /// <param name="y">The second object.</param>
            /// <returns><see langword="true"/> if both refer to the same object.</returns>
            public new bool Equals(object x, object y)
            {
                return ReferenceEquals(x, y);
            }

            /// <summary>
            /// Returns a hash code for an object based on its identity.
            /// </summary>
            /// <param name="obj">The object.</param>
            /// <returns>The identity hash code of the object.</returns>
            public int GetHashCode(object obj)
            {
                return RuntimeHelpers.GetHashCode(obj);
            }
        }
    }
}
