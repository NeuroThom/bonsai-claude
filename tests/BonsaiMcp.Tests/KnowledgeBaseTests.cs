using BonsaiMcp.Knowledge;

namespace BonsaiMcp.Tests;

/// <summary>
/// The corpus itself: it has to parse, every entry has to carry a citation, and the house style
/// rules apply to the shipped text because a model reads it.
/// </summary>
public class KnowledgeBaseTests
{
    [Fact]
    public void CorpusParsesIntoEntries()
    {
        Assert.InRange(KnowledgeBase.Entries.Count, 50, 200);
        Assert.NotNull(KnowledgeBase.Find("RT1"));
        Assert.NotNull(KnowledgeBase.Find("rt1"));
        Assert.Null(KnowledgeBase.Find("ZZ99"));
    }

    [Fact]
    public void EveryEntryHasAnIdTagsBodyAndSource()
    {
        foreach (var entry in KnowledgeBase.Entries)
        {
            Assert.Matches("^[A-Z]+[0-9]+$", entry.Id);
            Assert.InRange(entry.Tags.Count, 2, 8);
            Assert.All(entry.Tags, tag => Assert.Equal(tag.ToLowerInvariant(), tag));
            Assert.InRange(entry.Text.Length, 80, 700);
            Assert.True(entry.Source.Length > 5, $"{entry.Id} has no usable citation");
            Assert.EndsWith(".", entry.Text);
        }
    }

    [Fact]
    public void IdsAreUnique()
    {
        var duplicates = KnowledgeBase.Entries
            .GroupBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.Empty(duplicates);
    }

    /// <summary>
    /// House style: no em dash, no en dash, and no hyphen used as sentence punctuation. A hyphen
    /// inside a compound word is fine, so only a spaced hyphen is a fault.
    /// </summary>
    [Theory]
    [InlineData("—")]
    [InlineData("–")]
    [InlineData(" - ")]
    public void ShippedTextAvoidsDashes(string forbidden)
    {
        Assert.DoesNotContain(forbidden, KnowledgeBase.Primer);
        foreach (var entry in KnowledgeBase.Entries)
        {
            Assert.False(entry.Text.Contains(forbidden, StringComparison.Ordinal),
                $"{entry.Id} uses {forbidden}");
            Assert.False(entry.Source.Contains(forbidden, StringComparison.Ordinal),
                $"{entry.Id} source uses {forbidden}");
        }
    }

    /// <summary>
    /// Tags are the retrieval vocabulary, so a tag used by one entry alone is usually a typo for one
    /// that already exists. The exception is a tag naming an area that has only one entry so far,
    /// such as sgen, which a person would still type.
    /// </summary>
    [Fact]
    public void EveryTopicCoversTwoEntriesOrNamesItsArea()
    {
        var areas = KnowledgeBase.Entries
            .Select(e => e.Area.ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);
        var thin = KnowledgeBase.Topics
            .Where(t => t.Count < 2 && !areas.Contains(t.Tag))
            .Select(t => t.Tag)
            .ToList();
        Assert.Empty(thin);
    }

    /// <summary>
    /// Two tags that differ only by a trailing s split the same topic in two, and retrieval folds
    /// plurals anyway, so one of them is always a mistake.
    /// </summary>
    [Fact]
    public void NoTwoTopicsDifferOnlyByAPlural()
    {
        var tags = KnowledgeBase.Topics.Select(t => t.Tag).ToHashSet(StringComparer.Ordinal);
        var collisions = tags.Where(tag => tags.Contains(tag + "s")).ToList();
        Assert.Empty(collisions);
        Assert.InRange(KnowledgeBase.Topics.Count, 15, 45);
    }

    /// <summary>
    /// The primer is injected into sessions, so its size is a budget and not an accident. Growing it
    /// past this pin means the primer is becoming the preamble it was written to replace.
    /// </summary>
    [Fact]
    public void PrimerStaysWithinItsTokenBudget()
    {
        var characters = KnowledgeBase.Primer.Length;
        Assert.True(characters <= 2400,
            $"the primer is {characters} characters, about {characters / 4} tokens; the budget is 2400 "
            + "characters, about 600 tokens. Cut something before adding something.");
        Assert.True(characters >= 800, "the primer lost content");
    }

    /// <summary>The parser is the contract a human edits against, so it reports a broken entry.</summary>
    [Fact]
    public void ParserRejectsAnEntryWithNoSource()
    {
        const string text = """
            # preamble

            ## AA1
            tags: one, two
            A fact with no citation.
            """;
        Assert.Throws<InvalidDataException>(() => KnowledgeBase.Parse(text));
    }

    [Fact]
    public void ParserJoinsWrappedBodyLinesAndIgnoresThePreamble()
    {
        const string text = """
            # preamble

                ## NOT1
                tags: ignored
                indented example, not an entry
                source: nowhere

            ## AA1
            tags: one, Two
            First line.
            Second line.
            source: somewhere.cs:1-2
            """;
        var entry = Assert.Single(KnowledgeBase.Parse(text));
        Assert.Equal("AA1", entry.Id);
        Assert.Equal(new[] { "one", "two" }, entry.Tags);
        Assert.Equal("First line. Second line.", entry.Text);
        Assert.Equal("somewhere.cs:1-2", entry.Source);
        Assert.Equal("AA", entry.Area);
    }
}
