using System.Reflection;

namespace BonsaiMcp.Knowledge;

/// <summary>
/// The shipped Bonsai knowledge base: the primer that applies to every task and the curated corpus
/// behind the <c>getBonsaiKnowledge</c> tool. Both are embedded Markdown files, so a human edits the
/// corpus by editing <c>Knowledge/bonsai-knowledge.md</c> and never touches this code.
/// </summary>
public static class KnowledgeBase
{
    const string CorpusResource = "BonsaiMcp.Knowledge.bonsai-knowledge.md";
    const string PrimerResource = "BonsaiMcp.Knowledge.bonsai-primer.md";

    static readonly Lazy<IReadOnlyList<KnowledgeEntry>> entries = new(() => Parse(Read(CorpusResource)));
    static readonly Lazy<string> primer = new(() => Read(PrimerResource).Trim());
    static readonly Lazy<IReadOnlyList<KnowledgeTopic>> topics = new(BuildTopics);

    /// <summary>Every curated entry, in file order.</summary>
    public static IReadOnlyList<KnowledgeEntry> Entries => entries.Value;

    /// <summary>The compact primer, meant to be worth reading on every Bonsai task.</summary>
    public static string Primer => primer.Value;

    /// <summary>Every tag in use, alphabetically, with the number of entries carrying it.</summary>
    public static IReadOnlyList<KnowledgeTopic> Topics => topics.Value;

    /// <summary>One entry by id, case-insensitively, or null.</summary>
    public static KnowledgeEntry? Find(string id)
    {
        return Entries.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    static string Read(string resource)
    {
        var assembly = typeof(KnowledgeBase).Assembly;
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"missing embedded resource {resource}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    static IReadOnlyList<KnowledgeTopic> BuildTopics()
    {
        return Entries
            .SelectMany(e => e.Tags)
            .GroupBy(tag => tag, StringComparer.Ordinal)
            .Select(g => new KnowledgeTopic(g.Key, g.Count()))
            .OrderBy(t => t.Tag, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Reads the corpus format: a <c>## id</c> line, a <c>tags:</c> line, body lines, then a
    /// <c>source:</c> line. Anything before the first heading is the preamble for human editors. An
    /// entry missing its tags or its source is a mistake in the data file, so it throws rather than
    /// shipping half an entry.
    /// </summary>
    public static IReadOnlyList<KnowledgeEntry> Parse(string text)
    {
        var result = new List<KnowledgeEntry>();
        string? id = null;
        var tags = new List<string>();
        var body = new List<string>();
        string? source = null;

        void Flush()
        {
            if (id == null)
            {
                return;
            }

            if (tags.Count == 0 || source == null || body.Count == 0)
            {
                throw new InvalidDataException(
                    $"knowledge entry {id} needs a tags line, a body and a source line");
            }

            result.Add(new KnowledgeEntry
            {
                Id = id,
                Tags = tags.ToArray(),
                Text = string.Join(" ", body),
                Source = source,
            });
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').TrimEnd();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Flush();
                id = line[3..].Trim();
                tags = [];
                body = [];
                source = null;
                continue;
            }

            if (id == null || line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("tags:", StringComparison.Ordinal))
            {
                tags = line[5..]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(tag => tag.ToLowerInvariant())
                    .ToList();
            }
            else if (line.StartsWith("source:", StringComparison.Ordinal))
            {
                source = line[7..].Trim();
            }
            else if (source == null)
            {
                body.Add(line.Trim());
            }
        }

        Flush();
        return result;
    }
}
