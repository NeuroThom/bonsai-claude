using System.Text;

namespace BonsaiMcp.Knowledge;

/// <summary>
/// Renders the knowledge base as the text a model reads. Every line here is paid for in tokens, so
/// the shapes are: the primer plus the topic list when nothing was asked, the matching entries when
/// something was, and the topic list again when nothing matched, because a dead end that lists the
/// vocabulary is still an answer.
/// </summary>
public static class KnowledgeFormatter
{
    /// <summary>The whole answer for one call: query may be null, blank, a tag, free text or an id.</summary>
    public static string Answer(string? query, int? limit, bool topicsOnly)
    {
        if (topicsOnly)
        {
            return FormatTopics();
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return FormatPrimer();
        }

        var matches = KnowledgeSearch.Search(query, limit ?? KnowledgeSearch.DefaultResults);
        return matches.Count == 0
            ? FormatNoMatch(query)
            : FormatMatches(query, matches);
    }

    /// <summary>The primer, then the vocabulary, so one call with no arguments orients a session.</summary>
    public static string FormatPrimer()
    {
        var text = new StringBuilder();
        text.AppendLine(KnowledgeBase.Primer);
        text.AppendLine();
        text.Append(TopicLine());
        return text.ToString();
    }

    static string FormatTopics()
    {
        var text = new StringBuilder();
        text.AppendLine($"bonsai knowledge: {KnowledgeBase.Entries.Count} entries, "
            + $"{KnowledgeBase.Topics.Count} topics. Query any of these words, an entry id such as RT1, "
            + "or free text.");
        text.Append(TopicLine());
        return text.ToString();
    }

    static string FormatMatches(string query, IReadOnlyList<KnowledgeMatch> matches)
    {
        var total = KnowledgeSearch.CountMatches(query);
        var text = new StringBuilder();
        text.Append($"bonsai knowledge: {matches.Count} of {total} entries matching \"{query.Trim()}\"");
        text.AppendLine(total > matches.Count
            ? ", best first. Narrow the query or raise limit for the rest."
            : ", best first.");
        foreach (var match in matches)
        {
            text.AppendLine();
            text.AppendLine($"{match.Entry.Id} [{string.Join(", ", match.Entry.Tags)}]");
            text.AppendLine(match.Entry.Text);
            text.AppendLine($"source: {match.Entry.Source}");
        }

        return text.ToString();
    }

    static string FormatNoMatch(string query)
    {
        var text = new StringBuilder();
        text.AppendLine($"bonsai knowledge: no entry matches \"{query.Trim()}\". "
            + $"The corpus is {KnowledgeBase.Entries.Count} entries on the topics below; "
            + "query one of those words, an entry id such as RT1, or call with no query for the primer.");
        var nearby = KnowledgeSearch.NearbyTopics(query, 4);
        if (nearby.Count > 0)
        {
            text.AppendLine($"closest topics: {string.Join(", ", nearby)}");
        }

        text.Append(TopicLine());
        return text.ToString();
    }

    /// <summary>Every tag with its entry count, wrapped, as one compact block.</summary>
    static string TopicLine()
    {
        var text = new StringBuilder("topics: ");
        var column = text.Length;
        for (var i = 0; i < KnowledgeBase.Topics.Count; i++)
        {
            var topic = KnowledgeBase.Topics[i];
            var item = $"{topic.Tag} ({topic.Count})";
            if (i > 0 && column + item.Length + 2 > 96)
            {
                text.AppendLine(",");
                column = 0;
            }
            else if (i > 0)
            {
                text.Append(", ");
                column += 2;
            }

            text.Append(item);
            column += item.Length;
        }

        return text.ToString();
    }
}
