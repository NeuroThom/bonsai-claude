using BonsaiMcp.Knowledge;

namespace BonsaiMcp.Tests;

/// <summary>
/// Golden renderings of what a model actually receives. The artefact under review is the English, not
/// the plumbing: read the files in Fixtures\Knowledge before accepting a change to them. Set
/// BONSAI_MCP_UPDATE_GOLDEN=1 to rewrite them from the current output.
/// </summary>
public class KnowledgeGoldenTests
{
    static readonly string Goldens = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Knowledge");

    static void AssertGolden(string name, string actual)
    {
        var normalised = actual.Replace("\r\n", "\n", StringComparison.Ordinal);
        var path = Path.Combine(Goldens, name + ".txt");
        if (Environment.GetEnvironmentVariable("BONSAI_MCP_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Goldens);
            File.WriteAllText(path, normalised);
        }

        Assert.True(File.Exists(path), $"missing golden file {path}");
        Assert.Equal(
            File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal),
            normalised);
    }

    [Fact]
    public void NoQueryReturnsThePrimerAndTheTopics()
    {
        AssertGolden("primer", KnowledgeFormatter.Answer(null, null, topicsOnly: false));
    }

    [Fact]
    public void TopicsOnlyListsTheVocabulary()
    {
        AssertGolden("topics", KnowledgeFormatter.Answer(null, null, topicsOnly: true));
    }

    [Theory]
    [InlineData("subject-scope", "subject scope")]
    [InlineData("csvwriter-path", "csvwriter file path")]
    [InlineData("extensions-csharp", "C# 5 in a script extension")]
    [InlineData("include-not-found", "the specified workflow could not be found")]
    [InlineData("operator-package", "AudioPlayback package")]
    [InlineData("repeated-sections", "repeated sections")]
    public void RepresentativeQueriesRenderUsefully(string name, string query)
    {
        AssertGolden(name, KnowledgeFormatter.Answer(query, null, topicsOnly: false));
    }

    [Fact]
    public void AQueryThatMatchesNothingStillAnswers()
    {
        AssertGolden("no-match", KnowledgeFormatter.Answer("badger latency", null, topicsOnly: false));
    }

    /// <summary>
    /// The budget for a typical answer. Five entries plus the header should cost a few hundred
    /// tokens, not thousands: a lookup that costs as much as a failed run defeats the purpose.
    /// </summary>
    [Fact]
    public void ATypicalAnswerStaysSmall()
    {
        var answer = KnowledgeFormatter.Answer("subject scope", null, topicsOnly: false);
        Assert.True(answer.Length <= 3600,
            $"a five entry answer is {answer.Length} characters, about {answer.Length / 4} tokens");
    }
}
