using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Provides methods for formatting a watch reading of the workflow as the short block of text
    /// which travels with each prompt next to the selected nodes.
    /// </summary>
    /// <remarks>
    /// The block opens with a line saying whether the workflow is running and how long the
    /// listener has been listening. Then each selected node with a reading has one line, in the
    /// order of the reading, followed by every other node whose status is
    /// <see cref="WorkflowWatchStatus.Error"/>. Every number uses the invariant culture. The block
    /// is placed in the shared text as an XML comment, so every piece of text it takes from the
    /// workflow is made safe to appear inside one.
    /// </remarks>
    static class WorkflowWatchBlock
    {
        /// <summary>
        /// The most selected nodes the block lists before saying how many were left out.
        /// </summary>
        public const int MaxSelectedNodes = 20;

        /// <summary>
        /// The most nodes in error, other than the selected ones, the block lists before saying
        /// how many were left out.
        /// </summary>
        public const int MaxErrorNodes = 10;

        /// <summary>
        /// The most characters of an error message the block keeps.
        /// </summary>
        public const int MaxErrorMessageLength = 200;

        /// <summary>
        /// The text which ends an error message cut to <see cref="MaxErrorMessageLength"/>.
        /// </summary>
        const string Ellipsis = "...";

        /// <summary>
        /// Formats a watch reading as the lines of the block, without comment delimiters.
        /// </summary>
        /// <param name="reading">The watch reading to format.</param>
        /// <param name="selectedNodePaths">
        /// The editor paths of the selected nodes, or <see langword="null"/> if nothing is selected.
        /// </param>
        /// <returns>The lines of the block, separated by <see cref="Environment.NewLine"/>.</returns>
        /// <remarks>
        /// A node whose reading has a <see cref="WorkflowWatchNodeReading.ValueSize"/> has it
        /// printed as <c>last value &lt;size&gt;</c> on its line, after the rate and before the error.
        /// </remarks>
        public static string Format(WorkflowWatchReading reading, IReadOnlyList<string> selectedNodePaths)
        {
            if (reading == null)
            {
                throw new ArgumentNullException(nameof(reading));
            }

            var selected = new HashSet<string>(StringComparer.Ordinal);
            if (selectedNodePaths != null)
            {
                foreach (var path in selectedNodePaths)
                {
                    if (path != null)
                    {
                        selected.Add(path);
                    }
                }
            }

            var lines = new List<string>();
            lines.Add(string.Format(
                CultureInfo.InvariantCulture,
                reading.WorkflowRunning ? "Watch: running, listening for {0:0.0} s" : "Watch: stopped, listened for {0:0.0} s",
                reading.ListeningTime.TotalSeconds));

            var listed = new HashSet<string>(StringComparer.Ordinal);
            var selectedLeftOut = 0;
            var selectedCount = 0;
            foreach (var node in reading.Nodes)
            {
                if (!selected.Contains(node.Path) || !listed.Add(node.Path))
                {
                    continue;
                }

                if (selectedCount < MaxSelectedNodes)
                {
                    lines.Add(FormatNode(node));
                    selectedCount++;
                }
                else selectedLeftOut++;
            }

            var errorLeftOut = 0;
            var errorCount = 0;
            foreach (var node in reading.Nodes)
            {
                if (node.Status != WorkflowWatchStatus.Error || selected.Contains(node.Path) || !listed.Add(node.Path))
                {
                    continue;
                }

                if (errorCount < MaxErrorNodes)
                {
                    lines.Add(FormatNode(node));
                    errorCount++;
                }
                else errorLeftOut++;
            }

            if (selectedLeftOut > 0 || errorLeftOut > 0)
            {
                lines.Add(FormatLeftOut(selectedLeftOut, errorLeftOut));
            }

            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>
        /// Formats a watch reading as an XML comment, ready to be placed in the shared text.
        /// </summary>
        /// <param name="reading">The watch reading to format.</param>
        /// <param name="selectedNodePaths">
        /// The editor paths of the selected nodes, or <see langword="null"/> if nothing is selected.
        /// </param>
        /// <returns>The block, opened by <c>&lt;!--</c> and closed by <c>--&gt;</c>.</returns>
        public static string FormatComment(WorkflowWatchReading reading, IReadOnlyList<string> selectedNodePaths)
        {
            return Comment(Format(reading, selectedNodePaths));
        }

        /// <summary>
        /// Returns the one-line XML comment which opens the shared text when nothing is selected
        /// and only the watch block is shared. It says what the text is, in the same way the
        /// comment which opens a serialized selection does.
        /// </summary>
        /// <param name="fileName">
        /// The file name of the open workflow, or <see langword="null"/> if it is untitled.
        /// </param>
        /// <returns>The comment.</returns>
        public static string NoSelectionHeader(string fileName)
        {
            return Comment(
                "No nodes are currently selected in the Bonsai editor, in " +
                (string.IsNullOrEmpty(fileName) ? "the untitled workflow" : MakeSafe(fileName)) +
                "; this is a watch reading of the workflow, not a line range of the file.");
        }

        /// <summary>
        /// Formats the line of one node.
        /// </summary>
        /// <param name="node">The reading of the node.</param>
        /// <returns>The line.</returns>
        static string FormatNode(WorkflowWatchNodeReading node)
        {
            var text = new StringBuilder();
            text.Append(MakeSafe(node.Path));
            var name = MakeSafe(node.Name);
            if (name.Length > 0)
            {
                text.Append(' ').Append(name);
            }

            text.Append(':');
            var separator = " ";
            if (node.ObservableType != null)
            {
                text.Append(separator).Append(MakeSafe(node.ObservableType));
                separator = ", ";
            }

            if (!node.PublishNotifications)
            {
                text.Append(separator).Append("notifications off");
                return text.ToString();
            }

            text.Append(separator).Append(node.Status.ToString());
            text.Append(", ").Append(node.OnNextCount.ToString(CultureInfo.InvariantCulture));
            text.Append(node.OnNextCount == 1 ? " value" : " values");
            if (node.Status == WorkflowWatchStatus.Notifying)
            {
                var rate = node.Rate;
                if (double.IsNaN(rate) || double.IsInfinity(rate))
                {
                    rate = 0;
                }

                text.Append(", ").Append(rate.ToString("0.0", CultureInfo.InvariantCulture)).Append(" per second");
            }

            if (!string.IsNullOrEmpty(node.ValueSize))
            {
                text.Append(", last value ").Append(MakeSafe(node.ValueSize));
            }

            if (node.ErrorType != null)
            {
                text.Append(", ").Append(MakeSafe(node.ErrorType));
                var message = ShortenMessage(node.ErrorMessage);
                if (message.Length > 0)
                {
                    text.Append(": ").Append(message);
                }
            }

            return text.ToString();
        }

        /// <summary>
        /// Formats the line which says how many nodes were left out.
        /// </summary>
        /// <param name="selectedLeftOut">The number of selected nodes left out.</param>
        /// <param name="errorLeftOut">The number of other nodes in error left out.</param>
        /// <returns>The line.</returns>
        static string FormatLeftOut(int selectedLeftOut, int errorLeftOut)
        {
            var parts = new List<string>();
            if (selectedLeftOut > 0)
            {
                parts.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    selectedLeftOut == 1 ? "{0} more selected node" : "{0} more selected nodes",
                    selectedLeftOut));
            }

            if (errorLeftOut > 0)
            {
                parts.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    errorLeftOut == 1 ? "{0} more node in error" : "{0} more nodes in error",
                    errorLeftOut));
            }

            return "Not listed: " + string.Join(" and ", parts) + ".";
        }

        /// <summary>
        /// Reduces an error message to a single line of at most
        /// <see cref="MaxErrorMessageLength"/> characters, made safe to place inside an XML
        /// comment. Every run of white space and control characters becomes one space.
        /// </summary>
        /// <param name="message">The error message, or <see langword="null"/>.</param>
        /// <returns>The shortened message, or an empty string if there is none.</returns>
        static string ShortenMessage(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return string.Empty;
            }

            var text = new StringBuilder(message.Length);
            var space = false;
            foreach (var c in message)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    space = text.Length > 0;
                    continue;
                }

                if (space)
                {
                    text.Append(' ');
                    space = false;
                }

                text.Append(c);
            }

            // Made safe before it is cut, so breaking a double hyphen never makes it longer than
            // the limit. Cutting a safe text and ending it with the ellipsis keeps it safe.
            var safe = MakeSafe(text.ToString());
            if (safe.Length <= MaxErrorMessageLength)
            {
                return safe;
            }

            // The cut never separates the two halves of a surrogate pair.
            var length = MaxErrorMessageLength - Ellipsis.Length;
            if (char.IsHighSurrogate(safe[length - 1]))
            {
                length--;
            }

            return safe.Substring(0, length).TrimEnd() + Ellipsis;
        }

        /// <summary>
        /// Makes a piece of text taken from the workflow safe to place on one line inside an XML
        /// comment. Line breaks and other control characters become spaces, characters which XML
        /// does not allow are replaced, every double hyphen is broken by a space, as in the comment
        /// which opens a serialized selection, and a hyphen at the end is followed by a space.
        /// </summary>
        /// <param name="value">The text, or <see langword="null"/>.</param>
        /// <returns>The safe text, or an empty string if there is none.</returns>
        internal static string MakeSafe(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var text = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    text.Append(c).Append(value[++i]);
                }
                else if (char.IsSurrogate(c) || c == '￾' || c == '￿')
                {
                    text.Append('�');
                }
                else if (char.IsControl(c))
                {
                    text.Append(' ');
                }
                else text.Append(c);
            }

            var safe = text.ToString();
            while (safe.Contains("--"))
            {
                safe = safe.Replace("--", "- -");
            }

            return safe.EndsWith("-", StringComparison.Ordinal) ? safe + " " : safe;
        }

        /// <summary>
        /// Wraps text, already made safe, in an XML comment.
        /// </summary>
        /// <param name="body">The text of the comment.</param>
        /// <returns>The comment.</returns>
        static string Comment(string body)
        {
            return "<!-- " + body + " -->";
        }
    }
}
