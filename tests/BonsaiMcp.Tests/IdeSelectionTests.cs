using System.Text.Json;
using BonsaiMcp.Bridge.Ide;

namespace BonsaiMcp.Tests;

/// <summary>
/// The selection payloads the editor plugin pushes: range shape, notification and tool results,
/// and truncation of large selections at a node boundary.
/// </summary>
public class IdeSelectionTests
{
    const string FilePath = @"C:\lab\ticker.bonsai";

    static string Nodes(int count) =>
        "<WorkflowBuilder>\r\n" + string.Concat(Enumerable.Range(0, count).Select(i => $"  <Expression n=\"{i}\" />\r\n")) + "</WorkflowBuilder>";

    [Fact]
    public void Range_EmptyText_IsEmptyAtOrigin()
    {
        var range = IdeSelection.Range(string.Empty);

        Assert.True((bool)range["isEmpty"]!);
        Assert.Equal(0, (int)range["end"]!["line"]!);
        Assert.Equal(0, (int)range["end"]!["character"]!);
    }

    [Fact]
    public void Range_MultilineText_EndsAtLastLine()
    {
        var range = IdeSelection.Range("<a>\r\n  <b />\r\n</a>");

        Assert.False((bool)range["isEmpty"]!);
        Assert.Equal(0, (int)range["start"]!["line"]!);
        Assert.Equal(2, (int)range["end"]!["line"]!);
        Assert.Equal(4, (int)range["end"]!["character"]!);
    }

    [Fact]
    public void Notification_CarriesTextFileAndRange()
    {
        using var message = JsonDocument.Parse(IdeSelection.Notification("<a />", FilePath));
        var root = message.RootElement;

        Assert.Equal("selection_changed", root.GetProperty("method").GetString());
        var parameters = root.GetProperty("params");
        Assert.Equal("<a />", parameters.GetProperty("text").GetString());
        Assert.Equal(FilePath, parameters.GetProperty("filePath").GetString());
        Assert.Equal("file:///C:/lab/ticker.bonsai", parameters.GetProperty("fileUrl").GetString());
        Assert.Equal(5, parameters.GetProperty("selection").GetProperty("end").GetProperty("character").GetInt32());
        Assert.False(parameters.GetProperty("selection").GetProperty("isEmpty").GetBoolean());
    }

    [Fact]
    public void ToolResult_WithSelection_Succeeds()
    {
        using var result = JsonDocument.Parse(IdeSelection.ToolResult("<a />", FilePath));

        Assert.True(result.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("<a />", result.RootElement.GetProperty("text").GetString());
        Assert.Equal(FilePath, result.RootElement.GetProperty("filePath").GetString());
    }

    [Theory]
    [InlineData("", FilePath)]
    [InlineData("<a />", null)]
    public void ToolResult_WithoutSelectionOrFile_Fails(string text, string? filePath)
    {
        using var result = JsonDocument.Parse(IdeSelection.ToolResult(text, filePath));

        Assert.False(result.RootElement.GetProperty("success").GetBoolean());
    }

    [Fact]
    public void FitNodes_NothingSelected_IsEmpty()
    {
        Assert.Equal(string.Empty, IdeSelection.FitNodes(0, Nodes));
    }

    [Fact]
    public void FitNodes_UnderLimit_ReturnsAllNodes()
    {
        Assert.Equal(Nodes(3), IdeSelection.FitNodes(3, Nodes));
    }

    [Fact]
    public void FitNodes_OverLimit_TruncatesAtNodeBoundary()
    {
        var text = IdeSelection.FitNodes(1000, Nodes, maxLength: 4096);

        Assert.True(text.Length <= 4096);
        var comment = text.Substring(text.LastIndexOf("<!--", StringComparison.Ordinal));
        var match = System.Text.RegularExpressions.Regex.Match(comment, @"showing (\d+) of 1000 selected nodes");
        Assert.True(match.Success);
        var shown = int.Parse(match.Groups[1].Value);
        Assert.True(shown > 0);
        Assert.Equal(Nodes(shown) + Environment.NewLine + comment, text);
        Assert.True((Nodes(shown + 1) + Environment.NewLine + comment).Length > 4096);
    }

    [Fact]
    public void FitNodes_FirstNodeTooLarge_ReturnsOnlyComment()
    {
        var text = IdeSelection.FitNodes(2, count => new string('x', 100 * count), maxLength: 90);

        Assert.StartsWith("<!--", text);
        Assert.Contains("showing 0 of 2 selected nodes", text);
    }
}
