namespace BonsaiMcp.Knowledge;

/// <summary>
/// One curated fact about Bonsai, as written in <c>bonsai-knowledge.md</c>. Every entry carries a
/// citation, because an entry nobody can check is worse than no entry.
/// </summary>
public sealed record KnowledgeEntry
{
    /// <summary>Stable id, for example <c>RT1</c>. Ids are never reused.</summary>
    public required string Id { get; init; }

    /// <summary>Lowercase retrieval tags, three to six per entry.</summary>
    public required IReadOnlyList<string> Tags { get; init; }

    /// <summary>The body, two or three sentences, with the source file's line wrapping removed.</summary>
    public required string Text { get; init; }

    /// <summary>Where the claim was verified: Bonsai source, docs, a release note or an issue.</summary>
    public required string Source { get; init; }

    /// <summary>The leading letters of the id, for example <c>RT</c>, which name the area.</summary>
    public string Area => new(Id.TakeWhile(char.IsLetter).ToArray());
}

/// <summary>A tag and how many entries carry it.</summary>
public sealed record KnowledgeTopic(string Tag, int Count);

/// <summary>An entry found by a search, with the score that put it there.</summary>
public sealed record KnowledgeMatch(KnowledgeEntry Entry, int Score);
