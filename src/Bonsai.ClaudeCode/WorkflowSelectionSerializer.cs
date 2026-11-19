using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using Bonsai.Dag;
using Bonsai.Expressions;
using BonsaiMcp.Bridge.Ide;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Provides methods for serializing the nodes selected in the workflow editor as workflow XML,
    /// the same way the editor stores them on the clipboard.
    /// </summary>
    static class WorkflowSelectionSerializer
    {
        static readonly XmlWriterSettings WriterSettings = new XmlWriterSettings
        {
            NamespaceHandling = NamespaceHandling.OmitDuplicates,
            OmitXmlDeclaration = true,
            Indent = true
        };

        /// <summary>
        /// Serializes the selected builders, together with the edges between them, as a workflow
        /// document capped at the specified length.
        /// </summary>
        /// <param name="workflow">
        /// The editor workflow containing the selection, where every node is decorated by an
        /// <see cref="InspectBuilder"/>.
        /// </param>
        /// <param name="selectedBuilders">The selected builders, without inspection decorators.</param>
        /// <param name="maxLength">The maximum length of the returned text.</param>
        /// <returns>
        /// The workflow XML of the selected nodes, or an empty string if nothing is selected.
        /// </returns>
        public static string Serialize(
            ExpressionBuilderGraph workflow,
            IEnumerable<ExpressionBuilder> selectedBuilders,
            int maxLength)
        {
            if (workflow == null)
            {
                throw new ArgumentNullException(nameof(workflow));
            }

            if (selectedBuilders == null)
            {
                throw new ArgumentNullException(nameof(selectedBuilders));
            }

            // Select the graph nodes in workflow order, like the editor does before copying, so
            // the edges between selected nodes survive and the output follows the file layout.
            var selection = new HashSet<ExpressionBuilder>(selectedBuilders);
            var nodes = workflow
                .Where(node => selection.Contains(ExpressionBuilder.Unwrap(node.Value)))
                .ToArray();
            return IdeSelection.FitNodes(nodes.Length, count => SerializeNodes(nodes.Take(count)), maxLength);
        }

        static string SerializeNodes(IEnumerable<Node<ExpressionBuilder, ExpressionBuilderArgument>> nodes)
        {
            // FromInspectableGraph removes the inspection decorators recursively and keeps only
            // the edges whose ends are both in the selection. Serializing the unwrapped builders
            // directly is not enough: nested workflows still hold InspectBuilder nodes, which the
            // serializer rejects.
            var workflowBuilder = new WorkflowBuilder(nodes.FromInspectableGraph(recurse: true));
            var text = new StringBuilder();
            using (var writer = XmlWriter.Create(text, WriterSettings))
            {
                WorkflowBuilder.Serializer.Serialize(writer, workflowBuilder);
            }

            return text.ToString();
        }
    }
}
