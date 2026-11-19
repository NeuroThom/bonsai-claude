using System.Globalization;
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

    /// <summary>
    /// Serializes as many of the selected nodes as fit in <paramref name="maxLength"/> characters.
    /// When all of them do not fit, the text is cut at a node boundary (the longest prefix that
    /// fits) and an XML comment saying how many nodes were left out is appended.
    /// </summary>
    /// <param name="count">The number of selected nodes.</param>
    /// <param name="serialize">
    /// Serializes the first <c>n</c> selected nodes as XML; the length must grow with <c>n</c>.
    /// </param>
    /// <param name="maxLength">The maximum length of the returned text.</param>
    public static string FitNodes(int count, Func<int, string> serialize, int maxLength = DefaultMaxLength)
    {
        if (serialize == null)
        {
            throw new ArgumentNullException(nameof(serialize));
        }

        if (count <= 0)
        {
            return string.Empty;
        }

        var full = serialize(count);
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
            var candidate = serialize(mid) + TruncationComment(mid, count);
            if (candidate.Length <= maxLength)
            {
                best = mid;
                bestText = candidate;
                low = mid + 1;
            }
            else high = mid - 1;
        }

        return best > 0 ? bestText : TruncationComment(0, count).TrimStart();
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
