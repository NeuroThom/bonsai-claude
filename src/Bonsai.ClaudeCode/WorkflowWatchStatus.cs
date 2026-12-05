namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Specifies the watch status of a workflow node, with the same names and meaning as the
    /// status the editor shows when watching a running workflow.
    /// </summary>
    enum WorkflowWatchStatus
    {
        /// <summary>
        /// Indicates the node has not been subscribed to.
        /// </summary>
        Ready,

        /// <summary>
        /// Indicates the node has active subscriptions but has not emitted a value recently.
        /// </summary>
        Active,

        /// <summary>
        /// Indicates the node has active subscriptions and has emitted a value recently.
        /// </summary>
        Notifying,

        /// <summary>
        /// Indicates the most recent subscription to the node terminated successfully.
        /// </summary>
        Completed,

        /// <summary>
        /// Indicates the most recent subscription to the node terminated with an error.
        /// </summary>
        Error,

        /// <summary>
        /// Indicates the most recent subscription to the node was disposed before the sequence
        /// terminated.
        /// </summary>
        Canceled
    }
}
