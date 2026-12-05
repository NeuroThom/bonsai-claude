using System.Collections.Generic;
using System.Text;
using Bonsai.Expressions;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Provides methods for walking the nodes of the workflow open in the editor and for writing
    /// their paths in the editor path format. A path is the zero-based index of each node in its
    /// containing workflow, from the top-level workflow down to the node, separated by periods.
    /// These are the strings <see cref="Bonsai.Design.IWorkflowSelectionService.SelectedNodePaths"/>
    /// returns.
    /// </summary>
    static class WorkflowNodePaths
    {
        /// <summary>
        /// The character which separates the indices of a path.
        /// </summary>
        const char PathSeparator = '.';

        /// <summary>
        /// Returns every node of the specified editor workflow, decorated by its
        /// <see cref="InspectBuilder"/>, together with its path. Nested workflows are entered
        /// the way the editor's watch enters them, through every node whose decorated builder
        /// holds a workflow. Groups and included workflows are entered, and disabled nodes are
        /// not. A node comes before the nodes nested inside it.
        /// </summary>
        /// <param name="workflowBuilder">
        /// The workflow open in the editor, where every node is decorated by an
        /// <see cref="InspectBuilder"/>.
        /// </param>
        /// <returns>The nodes of the workflow, each paired with its path.</returns>
        public static IReadOnlyList<KeyValuePair<string, InspectBuilder>> GetInspectBuilders(WorkflowBuilder workflowBuilder)
        {
            var nodes = new List<KeyValuePair<string, InspectBuilder>>();
            if (workflowBuilder != null && workflowBuilder.Workflow != null)
            {
                Collect(workflowBuilder.Workflow, new List<int>(), nodes);
            }

            return nodes;
        }

        /// <summary>
        /// Adds the nodes of one workflow, and of every workflow nested inside it, to the list.
        /// </summary>
        /// <param name="workflow">The workflow to walk.</param>
        /// <param name="indices">The indices of the path down to the workflow.</param>
        /// <param name="nodes">The list the nodes are added to.</param>
        static void Collect(
            ExpressionBuilderGraph workflow,
            List<int> indices,
            List<KeyValuePair<string, InspectBuilder>> nodes)
        {
            for (int i = 0; i < workflow.Count; i++)
            {
                var inspectBuilder = workflow[i].Value as InspectBuilder;
                if (inspectBuilder == null)
                {
                    continue;
                }

                indices.Add(i);
                nodes.Add(new KeyValuePair<string, InspectBuilder>(Format(indices), inspectBuilder));
                var nested = inspectBuilder.Builder as IWorkflowExpressionBuilder;
                if (nested != null && nested.Workflow != null)
                {
                    Collect(nested.Workflow, indices, nodes);
                }

                indices.RemoveAt(indices.Count - 1);
            }
        }

        /// <summary>
        /// Writes a path from the indices of each node along it.
        /// </summary>
        /// <param name="indices">
        /// The index of each node in its containing workflow, from the top-level workflow down.
        /// </param>
        /// <returns>The path in the editor path format.</returns>
        public static string Format(IList<int> indices)
        {
            var text = new StringBuilder();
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
