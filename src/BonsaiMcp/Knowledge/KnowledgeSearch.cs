namespace BonsaiMcp.Knowledge;

/// <summary>
/// Retrieval over the curated corpus. A query is a few words, a tag or an entry id, and the answer is
/// a handful of entries, never the whole corpus: the point of the knowledge base is to cost less than
/// working the same fact out by trial.
/// </summary>
public static class KnowledgeSearch
{
    /// <summary>The most entries any single call can return, whatever limit was asked for.</summary>
    public const int MaxResults = 10;

    /// <summary>The default number of entries returned for a query.</summary>
    public const int DefaultResults = 5;

    /// <summary>Below this score a hit is noise, and no answer is better than a wrong one.</summary>
    const int MinimumScore = 6;

    /// <summary>
    /// Words that carry no signal in this corpus, either because they are English filler or because
    /// every entry is about them.
    /// </summary>
    static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "but", "by", "can", "do", "doe", "for", "from",
        "get", "how", "i", "if", "in", "is", "it", "me", "my", "not", "of", "on", "or", "that", "the",
        "thi", "to", "use", "what", "when", "why", "with", "bonsai", "workflow",
    };

    /// <summary>Query words that mean a tag the corpus actually uses.</summary>
    static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["c#"] = "csharp",
        ["cs"] = "csharp",
        ["extension"] = "extensions",
        ["script"] = "extensions",
        ["scripting"] = "extensions",
        ["namespace"] = "namespaces",
        ["xmln"] = "namespaces",
        ["package"] = "packages",
        ["nuget"] = "packages",
        ["config"] = "environment",
        ["env"] = "environment",
        ["subject"] = "subjects",
        ["map"] = "mapping",
        ["property"] = "properties",
        ["sink"] = "sinks",
        ["writer"] = "sinks",
        ["csvwriter"] = "sinks",
        ["log"] = "logging",
        ["include"] = "includes",
        ["path"] = "paths",
        ["error"] = "errors",
        ["exception"] = "errors",
        ["version"] = "versions",
        ["operator"] = "operators",
        ["device"] = "devices",
        ["timestamp"] = "timestamps",
        ["time"] = "timing",
        ["schedule"] = "scheduling",
        ["scheduler"] = "scheduling",
        ["command"] = "cli",
        ["commandline"] = "cli",
        ["type"] = "data-types",
    };

    /// <summary>Ranked matches for a query, best first, capped at <see cref="MaxResults"/>.</summary>
    public static IReadOnlyList<KnowledgeMatch> Search(string query, int limit)
    {
        return Search(KnowledgeBase.Entries, query, limit);
    }

    /// <summary>Ranked matches over a given set of entries, for tests and for future subsets.</summary>
    public static IReadOnlyList<KnowledgeMatch> Search(
        IEnumerable<KnowledgeEntry> entries,
        string query,
        int limit)
    {
        var terms = Tokenise(query);
        var capped = Math.Clamp(limit, 1, MaxResults);
        if (terms.Count == 0)
        {
            return [];
        }

        return entries
            .Select(entry => new KnowledgeMatch(entry, Score(entry, terms)))
            .Where(match => match.Score >= MinimumScore)
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Entry.Id, StringComparer.Ordinal)
            .Take(capped)
            .ToList();
    }

    /// <summary>How many entries a query matches before the result limit is applied.</summary>
    public static int CountMatches(string query)
    {
        var terms = Tokenise(query);
        return terms.Count == 0
            ? 0
            : KnowledgeBase.Entries.Count(entry => Score(entry, terms) >= MinimumScore);
    }

    /// <summary>Tags whose text is close to a query word, to suggest after a query that found nothing.</summary>
    public static IReadOnlyList<string> NearbyTopics(string query, int limit)
    {
        var terms = Tokenise(query);
        if (terms.Count == 0)
        {
            return [];
        }

        return KnowledgeBase.Topics
            .Where(topic => terms.Any(term =>
                term.Length >= 3
                && (topic.Tag.Contains(term, StringComparison.Ordinal)
                    || term.Contains(topic.Tag, StringComparison.Ordinal))))
            .Select(topic => topic.Tag)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// Lowercases, splits on anything that is not a letter, a digit, a hash or a hyphen, drops
    /// stopwords, folds a trailing s and applies the alias table, so "subjects scope" and "subject
    /// scoping" land on the same tags. A word with an alias keeps both forms when the word is long
    /// enough to mean something on its own, so "csvwriter" reaches the sinks tag without losing the
    /// entries that name CsvWriter outright.
    /// </summary>
    internal static IReadOnlyList<string> Tokenise(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var terms = new List<string>();
        foreach (var raw in Split(query.ToLowerInvariant()))
        {
            var term = raw.Length > 3 && raw.EndsWith('s') ? raw[..^1] : raw;
            if (Aliases.TryGetValue(term, out var alias))
            {
                Add(terms, alias);
                if (term.Length >= 4)
                {
                    Add(terms, term);
                }

                continue;
            }

            Add(terms, term);
        }

        return terms;
    }

    static void Add(List<string> terms, string term)
    {
        if (term.Length >= 2 && !Stopwords.Contains(term) && !terms.Contains(term))
        {
            terms.Add(term);
        }
    }

    static IEnumerable<string> Split(string query)
    {
        var start = -1;
        for (var i = 0; i <= query.Length; i++)
        {
            var isWord = i < query.Length
                && (char.IsLetterOrDigit(query[i]) || query[i] == '#' || query[i] == '-');
            if (isWord && start < 0)
            {
                start = i;
            }
            else if (!isWord && start >= 0)
            {
                yield return query[start..i];
                start = -1;
            }
        }
    }

    /// <summary>
    /// Tags weigh most, then the id, then the opening sentence, then the rest of the body. An entry
    /// that answers more of the query than another wins through the coverage bonus, so a two word
    /// query prefers the entry about both words over two entries about one each.
    /// </summary>
    static int Score(KnowledgeEntry entry, IReadOnlyList<string> terms)
    {
        var score = 0;
        var covered = 0;
        var id = entry.Id.ToLowerInvariant();
        var text = entry.Text.ToLowerInvariant();
        var opening = text[..Math.Min(text.Length, OpeningLength(text))];
        var source = entry.Source.ToLowerInvariant();

        foreach (var term in terms)
        {
            var hit = 0;
            foreach (var tag in entry.Tags)
            {
                if (tag == term)
                {
                    hit = Math.Max(hit, 12);
                }
                else if (term.Length >= 3 && tag.Contains(term, StringComparison.Ordinal))
                {
                    hit = Math.Max(hit, 7);
                }
            }

            if (id == term)
            {
                hit = Math.Max(hit, 20);
            }
            else if (term.Length >= 2 && id.StartsWith(term, StringComparison.Ordinal))
            {
                hit = Math.Max(hit, 8);
            }

            if (term.Length >= 3 && opening.Contains(term, StringComparison.Ordinal))
            {
                hit = Math.Max(hit, 6);
            }
            else if (term.Length >= 3 && text.Contains(term, StringComparison.Ordinal))
            {
                hit = Math.Max(hit, 4);
            }
            else if (term.Length >= 3 && source.Contains(term, StringComparison.Ordinal))
            {
                hit = Math.Max(hit, 2);
            }

            if (hit > 0)
            {
                covered++;
            }

            score += hit;
        }

        return score == 0 ? 0 : score + (covered - 1) * 4;
    }

    /// <summary>The first sentence, which is where an entry says what is true.</summary>
    static int OpeningLength(string text)
    {
        var stop = text.IndexOf(". ", StringComparison.Ordinal);
        return stop < 0 ? text.Length : stop;
    }
}
