using System;
using System.Collections.Generic;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Represents a reading of the watch notifications of every node in a workflow, taken while
    /// the workflow runs or kept from its last run.
    /// </summary>
    sealed class WorkflowWatchReading
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowWatchReading"/> class.
        /// </summary>
        /// <param name="workflowRunning">
        /// A value indicating whether the workflow was running when the reading was taken.
        /// </param>
        /// <param name="listeningTime">How long the listener had been listening.</param>
        /// <param name="nodes">The reading of each node, in workflow order.</param>
        public WorkflowWatchReading(
            bool workflowRunning,
            TimeSpan listeningTime,
            IReadOnlyList<WorkflowWatchNodeReading> nodes)
        {
            WorkflowRunning = workflowRunning;
            ListeningTime = listeningTime;
            Nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
        }

        /// <summary>
        /// Gets a value indicating whether the workflow was running when the reading was taken.
        /// A reading kept from a run which has stopped reports <see langword="false"/>.
        /// </summary>
        public bool WorkflowRunning { get; }

        /// <summary>
        /// Gets how long the listener had been listening when the reading was taken. For a run
        /// which has stopped, this is how long the listener listened to it. Counts start when
        /// listening began, which is later than the start of the run when the listener was
        /// enabled while the workflow was running.
        /// </summary>
        public TimeSpan ListeningTime { get; }

        /// <summary>
        /// Gets the reading of each node, in workflow order, with every node coming before the
        /// nodes nested inside it.
        /// </summary>
        public IReadOnlyList<WorkflowWatchNodeReading> Nodes { get; }
    }

    /// <summary>
    /// Represents a reading of the watch notifications of one workflow node.
    /// </summary>
    sealed class WorkflowWatchNodeReading
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowWatchNodeReading"/> class.
        /// </summary>
        /// <param name="path">The path of the node in the editor path format.</param>
        /// <param name="name">The display name of the node.</param>
        /// <param name="observableType">
        /// The declared type of the elements of the node's output sequence, as a readable name,
        /// or <see langword="null"/> if the node does not produce a sequence.
        /// </param>
        /// <param name="publishNotifications">
        /// A value indicating whether the node published watch notifications in this run.
        /// </param>
        /// <param name="snapshot">
        /// The values read from the counter of the node, or <see langword="null"/> if the node
        /// was not listened to.
        /// </param>
        /// <param name="valueSize">
        /// The size of the most recent value described, or <see langword="null"/> if none was.
        /// </param>
        public WorkflowWatchNodeReading(
            string path,
            string name,
            string observableType,
            bool publishNotifications,
            WorkflowWatchCounter.Snapshot snapshot,
            string valueSize = null)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Name = name;
            ObservableType = observableType;
            PublishNotifications = publishNotifications;
            ValueSize = valueSize;
            if (snapshot != null)
            {
                Status = snapshot.Status;
                SubscribeCount = snapshot.SubscribeCount;
                OnNextCount = snapshot.OnNextCount;
                OnErrorCount = snapshot.OnErrorCount;
                OnCompletedCount = snapshot.OnCompletedCount;
                UnsubscribeCount = snapshot.UnsubscribeCount;
                Rate = snapshot.Rate;
                TimeSinceLastValue = snapshot.TimeSinceLastValue;
                ErrorType = snapshot.ErrorType;
                ErrorMessage = snapshot.ErrorMessage;
            }
            else Status = WorkflowWatchStatus.Ready;
        }

        /// <summary>
        /// Gets the path of the node in the editor path format, the same string
        /// <see cref="Bonsai.Design.IWorkflowSelectionService.SelectedNodePaths"/> returns for it.
        /// The path is valid only until the workflow is next edited.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Gets the display name of the node.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the declared type of the elements of the node's output sequence, as a readable
        /// name without namespaces, or <see langword="null"/> if the node does not produce a
        /// sequence.
        /// </summary>
        public string ObservableType { get; }

        /// <summary>
        /// Gets a value indicating whether the node published watch notifications in this run.
        /// A node which did not reports the status <see cref="WorkflowWatchStatus.Ready"/> and
        /// zero counts.
        /// </summary>
        public bool PublishNotifications { get; }

        /// <summary>
        /// Gets the watch status of the node.
        /// </summary>
        public WorkflowWatchStatus Status { get; }

        /// <summary>
        /// Gets the number of subscribe notifications since listening began.
        /// </summary>
        public long SubscribeCount { get; }

        /// <summary>
        /// Gets the number of value notifications since listening began.
        /// </summary>
        public long OnNextCount { get; }

        /// <summary>
        /// Gets the number of error notifications since listening began.
        /// </summary>
        public long OnErrorCount { get; }

        /// <summary>
        /// Gets the number of completion notifications since listening began.
        /// </summary>
        public long OnCompletedCount { get; }

        /// <summary>
        /// Gets the number of unsubscribe notifications since listening began.
        /// </summary>
        public long UnsubscribeCount { get; }

        /// <summary>
        /// Gets the rate of value notifications, in values per second. While the workflow runs,
        /// the rate is measured since the previous reading when that was at least 200
        /// milliseconds earlier, and since listening began otherwise. For a run which has
        /// stopped, it is the mean over the whole time the listener listened.
        /// </summary>
        public double Rate { get; }

        /// <summary>
        /// Gets the time since the most recent value notification, or <see langword="null"/> if
        /// no value has arrived. For a run which has stopped, the time is measured to the end of
        /// the run.
        /// </summary>
        public TimeSpan? TimeSinceLastValue { get; }

        /// <summary>
        /// Gets the type name of the most recent error, or <see langword="null"/> if there was none.
        /// </summary>
        public string ErrorType { get; }

        /// <summary>
        /// Gets the message of the most recent error, or <see langword="null"/> if there was none.
        /// </summary>
        public string ErrorMessage { get; }

        /// <summary>
        /// Gets the size of the most recent value described, such as <c>double[512]</c>, or
        /// <see langword="null"/> if none was. Sizes are described only for selected nodes, at
        /// most once per second, and only the description is kept. For a run which has stopped,
        /// this is the last size described before the end of the run.
        /// </summary>
        public string ValueSize { get; }
    }
}
