using BonsaiMcp.Workflow;

namespace BonsaiMcp.Tests;

public class WorkflowOutlineTests
{
    static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    static string Fixture(string name) => Path.Combine(Fixtures, name);

    /// <summary>
    /// Golden comparison. The header carries the absolute fixture path, which differs per machine, so
    /// it is replaced by a placeholder on both sides. Set BONSAI_MCP_UPDATE_GOLDEN=1 to rewrite the
    /// expected files from the current output after reviewing it.
    /// </summary>
    static void AssertGolden(string fixture, string actual)
    {
        var normalised = actual.Replace(Fixtures, "<fixtures>", StringComparison.OrdinalIgnoreCase);
        var goldenPath = Fixture(Path.ChangeExtension(fixture, ".outline.txt"));
        if (Environment.GetEnvironmentVariable("BONSAI_MCP_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(goldenPath, normalised);
        }

        Assert.True(File.Exists(goldenPath), $"missing golden file {goldenPath}");
        Assert.Equal(File.ReadAllText(goldenPath), normalised);
    }

    [Theory]
    [InlineData("multi-speaker.bonsai")]
    [InlineData("SpeakerPlayback.bonsai")]
    [InlineData("includes.bonsai")]
    public void OutlineMatchesGolden(string fixture)
    {
        var document = WorkflowDocument.Load(Fixture(fixture));
        AssertGolden(fixture, WorkflowOutline.Write(document));
    }

    [Fact]
    public void HeaderCountsNodesIncludesAndGroups()
    {
        var document = WorkflowDocument.Load(Fixture("SpeakerPlayback.bonsai"));
        var outline = WorkflowOutline.Write(document);
        Assert.StartsWith("workflow ", outline);
        Assert.Contains("(Bonsai 2.9.0; 83 nodes, 0 includes, 4 groups)", outline);
    }

    [Fact]
    public void CombinatorWrapperShowsInnerOperator()
    {
        var document = WorkflowDocument.Load(Fixture("multi-speaker.bonsai"));
        var node = document.Root.Nodes[11];
        Assert.Equal("Combinator", node.Kind);
        Assert.Equal("dsp:FunctionGenerator", node.Operator);
    }

    [Fact]
    public void DisabledNodesAreMarkedAndStillDescribed()
    {
        var document = WorkflowDocument.Load(Fixture("SpeakerPlayback.bonsai"));
        var outline = WorkflowOutline.Write(document);
        Assert.Contains("0 Disable(Annotation) {\"Initialises and configures Harp BehaviorBoard", outline);
        Assert.Contains("1 Disable(GroupWorkflow) \"BehaviorBoard\"", outline);
        Assert.True(document.Root.Nodes[1].IsDisabled);
        Assert.NotNull(document.Root.Nodes[1].Nested);
    }

    [Fact]
    public void TypedPayloadIsAnObjectNotACollection()
    {
        var document = WorkflowDocument.Load(Fixture("SpeakerPlayback.bonsai"));
        var outline = WorkflowOutline.Write(document);
        Assert.Contains("Payload=beh:CreateOutputClearPayload{OutputClear=DO2}", outline);
        Assert.Contains("Channels=[0], Gain=[0.3]", WorkflowOutline.Write(WorkflowDocument.Load(Fixture("multi-speaker.bonsai"))));
    }

    [Fact]
    public void IncludeIsResolvedAgainstRootWorkflowAndCyclesStop()
    {
        var document = WorkflowDocument.Load(Fixture("includes.bonsai"));
        var outline = WorkflowOutline.Write(document);
        Assert.Contains("IncludeWorkflow Extensions\\Cycle.bonsai  -> Extensions\\Cycle.bonsai", outline);
        Assert.Contains("(include cycle, not expanded again)", outline);
        Assert.Contains("Extensions\\Missing.bonsai  (not found)", outline);
        Assert.Contains("Bonsai.Harp:Device.bonsai  (embedded, not expanded)", outline);
    }

    [Fact]
    public void ResolveIncludesFalseDoesNotTouchDisk()
    {
        var document = WorkflowDocument.Load(Fixture("includes.bonsai"));
        var outline = WorkflowOutline.Write(document, new OutlineOptions { ResolveIncludes = false });
        Assert.DoesNotContain("->", outline);
        Assert.DoesNotContain("not found", outline);
        Assert.Contains("0 IncludeWorkflow Extensions\\Cycle.bonsai", outline);
    }

    [Fact]
    public void MaxDepthStopsExpansion()
    {
        var document = WorkflowDocument.Load(Fixture("multi-speaker.bonsai"));
        var outline = WorkflowOutline.Write(document, new OutlineOptions { MaxDepth = 1 });
        Assert.Contains("(included workflow, depth limit reached)", outline);
        Assert.DoesNotContain("rx:SelectMany \"LoadKernel\"", outline);

        var groups = WorkflowDocument.Load(Fixture("SpeakerPlayback.bonsai"));
        var shallow = WorkflowOutline.Write(groups, new OutlineOptions { MaxDepth = 1 });
        Assert.Contains("(nested workflow with 25 nodes, depth limit reached)", shallow);
    }

    [Fact]
    public void IncludePropertiesFalseDropsBraces()
    {
        var document = WorkflowDocument.Load(Fixture("multi-speaker.bonsai"));
        var outline = WorkflowOutline.Write(document, new OutlineOptions { IncludeProperties = false });
        Assert.DoesNotContain("{", outline);
        Assert.Contains("11 dsp:FunctionGenerator" + Environment.NewLine, outline);
    }

    [Fact]
    public void EdgesUseSlotSuffixOnlyBeyondFirstInput()
    {
        var document = WorkflowDocument.Load(Fixture("multi-speaker.bonsai"));
        Assert.Null(document.Root.Edges[0].Slot);
        var multi = document.Root.Edges.First(e => e.Label == "Source3");
        Assert.Equal(3, multi.Slot);
        Assert.Contains("41>42:3", WorkflowOutline.Write(document));
    }

    [Fact]
    public void ExpressionsShowInFullByDefault()
    {
        var document = WorkflowDocument.Load(Fixture("multi-speaker.bonsai"));
        var outline = WorkflowOutline.Write(document);
        Assert.Contains("Expression=new( SampleRate as SampleRate, 0.5 * SampleRate as BufferLength)", outline);
        var clipped = WorkflowOutline.Write(document, new OutlineOptions { MaxValueLength = 20 });
        Assert.Contains("Expression=new( SampleRate as …", clipped);
    }

    [Fact]
    public void ParseRejectsNonWorkflowXml()
    {
        Assert.Throws<InvalidDataException>(() => WorkflowDocument.Parse("<root/>"));
    }

    [Fact]
    public void EmbeddedIncludeDetection()
    {
        Assert.True(IncludeResolver.IsEmbedded("Bonsai.Harp:Device.bonsai"));
        Assert.False(IncludeResolver.IsEmbedded(@"Extensions\Foo.bonsai"));
        Assert.False(IncludeResolver.IsEmbedded(@"C:\dev\Foo.bonsai"));
    }
}
