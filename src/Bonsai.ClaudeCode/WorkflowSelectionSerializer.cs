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
        /// document capped at the specified length, opened by a comment saying which nodes of
        /// which file the document holds.
        /// </summary>
        /// <param name="workflow">
        /// The editor workflow containing the selection, where every node is decorated by an
        /// <see cref="InspectBuilder"/>.
        /// </param>
        /// <param name="selectedBuilders">The selected builders, without inspection decorators.</param>
        /// <param name="nodePaths">
        /// The editor paths of the selected nodes, in the same order as
        /// <paramref name="selectedBuilders"/>, or <see langword="null"/> if they are unknown.
        /// </param>
        /// <param name="fileName">
        /// The file name of the open workflow, or <see langword="null"/> if it is untitled.
        /// </param>
        /// <param name="maxLength">The maximum length of the returned text.</param>
        /// <param name="watchComment">
        /// The watch block, as an XML comment from <see cref="WorkflowWatchBlock.FormatComment"/>,
        /// placed on its own line directly after the opening comment, or <see langword="null"/>
        /// for none. The block is kept whole and the nodes take the length left after it.
        /// </param>
        /// <returns>
        /// The workflow XML of the selected nodes, or an empty string if nothing is selected.
        /// </returns>
        public static string Serialize(
            ExpressionBuilderGraph workflow,
            IReadOnlyList<ExpressionBuilder> selectedBuilders,
            IReadOnlyList<string> nodePaths,
            string fileName,
            int maxLength,
            string watchComment = null)
        {
            if (workflow == null)
            {
                throw new ArgumentNullException(nameof(workflow));
            }

            if (selectedBuilders == null)
            {
                throw new ArgumentNullException(nameof(selectedBuilders));
            }

            var selection = new Dictionary<ExpressionBuilder, string>();
            for (int i = 0; i < selectedBuilders.Count; i++)
            {
                selection[selectedBuilders[i]] = nodePaths != null && i < nodePaths.Count ? nodePaths[i] : null;
            }

            // Select the graph nodes in workflow order, like the editor does before copying, so
            // the edges between selected nodes survive and the output follows the file layout.
            // The paths in the header follow the same order as the nodes in the document.
            var nodes = workflow
                .Where(node => selection.ContainsKey(ExpressionBuilder.Unwrap(node.Value)))
                .ToArray();
            var paths = nodes
                .Select(node => selection[ExpressionBuilder.Unwrap(node.Value)])
                .Where(path => path != null)
                .ToArray();
            var header = IdeSelection.Header(nodes.Length, fileName, paths);
            if (!string.IsNullOrEmpty(watchComment))
            {
                header += Environment.NewLine + watchComment;
            }

            return IdeSelection.FitNodes(nodes.Length, count => SerializeNodes(nodes.Take(count)), maxLength, header);
        }

        /// <summary>
        /// Returns the text shared when nothing is selected but a watch block is: a comment saying
        /// what the text is, followed by the block on its own line.
        /// </summary>
        /// <param name="fileName">
        /// The file name of the open workflow, or <see langword="null"/> if it is untitled.
        /// </param>
        /// <param name="watchComment">
        /// The watch block, as an XML comment from <see cref="WorkflowWatchBlock.FormatComment"/>.
        /// </param>
        /// <param name="maxLength">The maximum length of the returned text.</param>
        /// <returns>
        /// The text, or an empty string if it would be longer than <paramref name="maxLength"/>.
        /// </returns>
        public static string SerializeWatch(string fileName, string watchComment, int maxLength)
        {
            if (string.IsNullOrEmpty(watchComment))
            {
                return string.Empty;
            }

            var text = WorkflowWatchBlock.NoSelectionHeader(fileName) + Environment.NewLine + watchComment;
            return text.Length <= maxLength ? text : string.Empty;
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
