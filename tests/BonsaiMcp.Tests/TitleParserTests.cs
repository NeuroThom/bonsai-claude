using BonsaiMcp.Editors;

namespace BonsaiMcp.Tests;

public class TitleParserTests
{
    [Theory]
    [InlineData("Bonsai", null, false, false, null)]
    [InlineData("Bonsai*", null, true, false, null)]
    [InlineData("Bonsai (Running)", null, false, true, null)]
    [InlineData("Bonsai [Dev]", null, false, false, "Dev")]
    [InlineData("foo.bonsai - Bonsai", "foo.bonsai", false, false, null)]
    [InlineData("foo.bonsai* - Bonsai", "foo.bonsai", true, false, null)]
    [InlineData("foo.bonsai* (Running) - Bonsai", "foo.bonsai", true, true, null)]
    [InlineData("foo.bonsai (Running) - Bonsai [Dev]", "foo.bonsai", false, true, "Dev")]
    [InlineData("multi speaker - v2.bonsai - Bonsai", "multi speaker - v2.bonsai", false, false, null)]
    public void ParsesEditorTitles(string title, string? fileName, bool dirty, bool running, string? kind)
    {
        var parsed = TitleParser.TryParse(title);
        Assert.NotNull(parsed);
        Assert.Equal(fileName, parsed.FileName);
        Assert.Equal(dirty, parsed.IsDirty);
        Assert.Equal(running, parsed.IsRunning);
        Assert.Equal(kind, parsed.BuildKind);
        Assert.Equal(fileName == null, parsed.IsUntitled);
    }

    [Theory]
    [InlineData("")]
    [InlineData("FunctionGenerator")]
    [InlineData("Open Workflow")]
    [InlineData("Bonsai Package Manager")]
    [InlineData("Bonsai - Gallery")]
    public void RejectsOtherWindows(string title)
    {
        Assert.Null(TitleParser.TryParse(title));
    }
}
