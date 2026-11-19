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

    [Fact]
    public void Header_NamesCountFileAndPaths()
    {
        var header = IdeSelection.Header(3, "ticker.bonsai", new[] { "0", "2", "4.1" });

        Assert.Equal(
            "<!-- These are the 3 nodes currently selected in the Bonsai editor, in ticker.bonsai, " +
            "at node paths 0, 2, 4.1 (zero-based node indices, nested workflows separated by periods); " +
            "this is their workflow XML, not a line range of the file. -->",
            header);
    }

    [Fact]
    public void Header_SingleNodeOfUntitledWorkflow_UsesSingular()
    {
        var header = IdeSelection.Header(1, null, new[] { "5" });

        Assert.StartsWith("<!-- This is the 1 node currently selected in the Bonsai editor, in the untitled workflow, at node path 5 ", header);
    }

    [Fact]
    public void Header_ManyPaths_ListsFirstAndCountsTheRest()
    {
        var paths = Enumerable.Range(0, IdeSelection.MaxHeaderPaths + 5).Select(i => i.ToString()).ToArray();

        var header = IdeSelection.Header(paths.Length, "ticker.bonsai", paths);

        Assert.Contains($", {IdeSelection.MaxHeaderPaths - 1} and 5 more (", header);
        Assert.DoesNotContain($", {IdeSelection.MaxHeaderPaths},", header);
    }

    [Fact]
    public void Header_FileNameWithDoubleHyphen_IsWellFormedComment()
    {
        var header = IdeSelection.Header(2, "a--b---c.bonsai", new[] { "0", "1" });

        Assert.StartsWith("<!--", header);
        Assert.EndsWith("-->", header);
        Assert.DoesNotContain("--", header.Substring(4, header.Length - 7));
        Assert.Single(header.Split('\n'));
    }

    [Fact]
    public void FitNodes_WithHeader_PrependsHeaderLine()
    {
        const string header = "<!-- header -->";

        var text = IdeSelection.FitNodes(3, Nodes, header: header);

        Assert.Equal(header + Environment.NewLine + Nodes(3), text);
    }

    [Fact]
    public void FitNodes_WithHeader_HeaderCountsAgainstLimit()
    {
        var header = IdeSelection.Header(1000, "ticker.bonsai", Enumerable.Range(0, 1000).Select(i => i.ToString()).ToArray());

        var text = IdeSelection.FitNodes(1000, Nodes, maxLength: 4096, header: header);

        Assert.True(text.Length <= 4096);
        Assert.StartsWith(header + Environment.NewLine + "<WorkflowBuilder>", text);
        var shown = int.Parse(System.Text.RegularExpressions.Regex.Match(text, @"showing (\d+) of 1000 selected nodes").Groups[1].Value);
        Assert.True(shown > 0);
        Assert.True((header + Environment.NewLine + IdeSelection.FitNodes(1000, Nodes, maxLength: 4096)).Length > 4096);
    }
}
