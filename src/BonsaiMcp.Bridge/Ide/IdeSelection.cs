using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.JsonRpc;

namespace BonsaiMcp.Bridge.Ide;

/// <summary>
/// Shapes the IDE selection payloads: the <c>selection_changed</c> notification the CLI attaches
/// to the next prompt, the <c>getCurrentSelection</c> and <c>getLatestSelection</c> tool results,
/// and the size cap that keeps a large selection from flooding the prompt. An empty text means
/// nothing is selected, so the CLI falls back to naming the open file.
/// </summary>
public static class IdeSelection
{
    /// <summary>The default cap on the selection text, in characters.</summary>
    public const int DefaultMaxLength = 16 * 1024;

    /// <summary>
    /// The selection range covering all of <paramref name="text"/>: from the origin to the end of
    /// its last line, with <c>isEmpty</c> set when the text is empty.
    /// </summary>
    public static JsonObject Range(string text)
    {
        text ??= string.Empty;
        var lastLineStart = text.LastIndexOf('\n') + 1;
        var lineCount = 1;
        foreach (var c in text)
        {
            if (c == '\n') lineCount++;
        }

        return new JsonObject
        {
            ["start"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            ["end"] = new JsonObject { ["line"] = lineCount - 1, ["character"] = text.Length - lastLineStart },
            ["isEmpty"] = text.Length == 0,
        };
    }

    /// <summary>The <c>selection_changed</c> notification for <paramref name="text"/> in the file.</summary>
    public static string Notification(string text, string filePath)
    {
        text ??= string.Empty;
        return JsonRpcDispatcher.Notification("selection_changed", new JsonObject
        {
            ["text"] = text,
            ["filePath"] = filePath,
            ["fileUrl"] = new Uri(filePath).AbsoluteUri,
            ["selection"] = Range(text),
        });
    }

    /// <summary>
    /// The result of the <c>getCurrentSelection</c> and <c>getLatestSelection</c> tools: the
    /// selection when there is one, otherwise <c>success: false</c>.
    /// </summary>
    public static string ToolResult(string? text, string? filePath)
    {
        if (text == null || text.Length == 0 || filePath == null)
        {
            return new JsonObject
            {
                ["success"] = false,
                ["message"] = "nothing is selected in the Bonsai editor",
            }.ToJsonString();
        }

        return new JsonObject
        {
            ["success"] = true,
            ["text"] = text,
            ["filePath"] = filePath,
            ["fileUrl"] = new Uri(filePath).AbsoluteUri,
            ["selection"] = Range(text),
        }.ToJsonString();
    }

    /// <summary>The most node paths <see cref="Header"/> lists before summarizing the rest.</summary>
    public const int MaxHeaderPaths = 20;

    /// <summary>
    /// The one-line XML comment that opens a serialized selection. The command line interface
    /// presents any selection as a line range of the file, so the comment says what the text
    /// really is: the selected nodes, where they are, and that it is not a part of the file.
    /// </summary>
    /// <param name="count">The number of selected nodes.</param>
    /// <param name="fileName">
    /// The file name of the open workflow, or <see langword="null"/> if it is untitled.
    /// </param>
    /// <param name="nodePaths">
    /// The editor paths of the selected nodes, in the order they appear in the XML; at most
    /// <see cref="MaxHeaderPaths"/> are listed.
    /// </param>
    public static string Header(int count, string? fileName, IReadOnlyList<string>? nodePaths)
    {
        var text = new StringBuilder("<!-- ");
        text.Append(count == 1 ? "This is the 1 node" : string.Format(CultureInfo.InvariantCulture, "These are the {0} nodes", count));
        text.Append(" currently selected in the Bonsai editor, in ");
        text.Append(string.IsNullOrEmpty(fileName) ? "the untitled workflow" : fileName);
        if (nodePaths != null && nodePaths.Count > 0)
        {
            text.Append(nodePaths.Count == 1 ? ", at node path " : ", at node paths ");
            text.Append(string.Join(", ", nodePaths.Take(MaxHeaderPaths)));
            if (nodePaths.Count > MaxHeaderPaths)
            {
                text.AppendFormat(CultureInfo.InvariantCulture, " and {0} more", nodePaths.Count - MaxHeaderPaths);
            }

            text.Append(" (zero-based node indices, nested workflows separated by periods)");
        }

        text.Append("; this is their workflow XML, not a line range of the file. -->");

        // A comment cannot contain a double hyphen, which a file name might.
        var comment = text.ToString();
        var body = comment.Substring(4, comment.Length - 7);
        while (body.Contains("--"))
        {
            body = body.Replace("--", "- -");
        }

        return "<!--" + body + "-->";
    }

    /// <summary>
    /// Serializes as many of the selected nodes as fit in <paramref name="maxLength"/> characters.
    /// When all of them do not fit, the text is cut at a node boundary (the longest prefix that
    /// fits) and an XML comment saying how many nodes were left out is appended.
    /// </summary>
    /// <param name="count">The number of selected nodes.</param>
    /// <param name="serialize">
    /// Serializes the first <c>n</c> selected nodes as XML; the length must grow with <c>n</c>.
    /// </param>
    /// <param name="maxLength">The maximum length of the returned text, header included.</param>
    /// <param name="header">
    /// A line placed before the nodes, usually from <see cref="Header"/>, or
    /// <see langword="null"/> for none.
    /// </param>
    public static string FitNodes(int count, Func<int, string> serialize, int maxLength = DefaultMaxLength, string? header = null)
    {
        if (serialize == null)
        {
            throw new ArgumentNullException(nameof(serialize));
        }

        if (count <= 0)
        {
            return string.Empty;
        }

        var prefix = string.IsNullOrEmpty(header) ? string.Empty : header + Environment.NewLine;
        var full = prefix + serialize(count);
        if (full.Length <= maxLength)
        {
            return full;
        }

        // Binary search for the longest prefix that fits together with its comment.
        var best = 0;
        var bestText = string.Empty;
        int low = 1, high = count - 1;
        while (low <= high)
        {
            var mid = low + (high - low) / 2;
            var candidate = prefix + serialize(mid) + TruncationComment(mid, count);
            if (candidate.Length <= maxLength)
            {
                best = mid;
                bestText = candidate;
                low = mid + 1;
            }
            else high = mid - 1;
        }

        if (best > 0)
        {
            return bestText;
        }

        var empty = TruncationComment(0, count).TrimStart();
        return prefix.Length + empty.Length <= maxLength ? prefix + empty : empty;
    }

    static string TruncationComment(int shown, int count)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}<!-- Selection truncated to fit the size limit: showing {1} of {2} selected nodes. -->",
            Environment.NewLine,
            shown,
            count);
    }
}
