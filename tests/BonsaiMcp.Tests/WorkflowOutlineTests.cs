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

    /// <summary>
    /// Three levels of nested groups, so a node address has to grow past one period. Node 2 is the
    /// group, matching the addresses the editor hands out for the same file.
    /// </summary>
    const string NestedGroups = """
        <?xml version="1.0" encoding="utf-8"?>
        <WorkflowBuilder xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:rx="clr-namespace:Bonsai.Reactive;assembly=Bonsai.Core" xmlns="https://bonsai-rx.org/2018/workflow">
          <Workflow>
            <Nodes>
              <Expression xsi:type="Combinator"><Combinator xsi:type="rx:Timer" /></Expression>
              <Expression xsi:type="Unit" />
              <Expression xsi:type="GroupWorkflow">
                <Name>Outer</Name>
                <Workflow>
                  <Nodes>
                    <Expression xsi:type="WorkflowInput"><Name>Source1</Name></Expression>
                    <Expression xsi:type="GroupWorkflow">
                      <Name>Inner</Name>
                      <Workflow>
                        <Nodes>
                          <Expression xsi:type="WorkflowInput"><Name>Source1</Name></Expression>
                          <Expression xsi:type="WorkflowOutput" />
                        </Nodes>
                        <Edges>
                          <Edge From="0" To="1" Label="Source1" />
                        </Edges>
                      </Workflow>
                    </Expression>
                  </Nodes>
                </Workflow>
              </Expression>
            </Nodes>
          </Workflow>
        </WorkflowBuilder>
        """;

    [Fact]
    public void NestedNodesCarryTheFullDottedAddress()
    {
        var outline = WorkflowOutline.Write(WorkflowDocument.Parse(NestedGroups));
        Assert.Contains("  0 rx:Timer", outline);
        Assert.Contains("  1 Unit", outline);
        Assert.Contains("  2 GroupWorkflow \"Outer\"", outline);
        Assert.Contains("      2.0 WorkflowInput \"Source1\"", outline);
        Assert.Contains("      2.1 GroupWorkflow \"Inner\"", outline);
        Assert.Contains("          2.1.0 WorkflowInput \"Source1\"", outline);
        Assert.Contains("          2.1.1 WorkflowOutput", outline);
        Assert.Contains("          edges 2.1.0>2.1.1", outline);
    }

    [Fact]
    public void HeaderExplainsTheAddressFormat()
    {
        var outline = WorkflowOutline.Write(WorkflowDocument.Parse(NestedGroups));
        Assert.Contains(
            "paths node addresses are zero-based node indices, nested workflows separated by periods,"
                + " and edges name the same addresses",
            outline);
    }

    [Fact]
    public void EdgesNameTheSameAddressesAsTheNodeLines()
    {
        var outline = WorkflowOutline.Write(WorkflowDocument.Load(Fixture("SpeakerPlayback.bonsai")));
        // Inside the group at 1, both ends of every edge carry the group address.
        Assert.Contains("      edges 1.0>1.1 1.1>1.4 1.2>1.4:2", outline);
        // At the root the address and the local index coincide, so the line is unchanged.
        Assert.Contains(Environment.NewLine + "  edges 0>1 2>3 4>5 6>7", outline);
    }

    [Fact]
    public void IncludedNodesAreReadOnlyAndNumberedFromTheIncludedFile()
    {
        var document = WorkflowDocument.Load(Fixture("includes.bonsai"));
        var outline = WorkflowOutline.Write(document);
        Assert.Contains("  0 IncludeWorkflow Extensions\\Cycle.bonsai", outline);
        Assert.Contains(
            "      (included workflow, read only: the numbers are positions in that file,"
                + " not editable addresses)",
            outline);
        // The included file is numbered from its own root, and its edges match those numbers.
        Assert.Contains("      0 rx:Timer {DueTime=PT0S, Period=PT1S}", outline);
        Assert.Contains("      edges 0>1 1>2 2>3", outline);
        Assert.DoesNotContain("0.0", outline);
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

    /// <summary>
    /// Two levels of include, where the middle file sits in a subfolder and names its leaf by a bare
    /// file name. A decoy leaf sits beside the middle file, so resolving against the file holding the
    /// include would expand the wrong workflow. Bonsai resolves against the top level workflow's
    /// folder at every depth, and so must the outline.
    /// </summary>
    [Fact]
    public void NestedIncludeResolvesAgainstTheTopLevelWorkflowFolder()
    {
        var document = WorkflowDocument.Load(Fixture(Path.Combine("nested", "top.bonsai")));
        var outline = WorkflowOutline.Write(document);
        Assert.Contains(@"0 IncludeWorkflow inner\mid.bonsai  -> inner\mid.bonsai", outline);
        Assert.Contains("rx:PublishSubject \"MidMarker\"", outline);
        Assert.Contains("1 IncludeWorkflow leaf.bonsai  -> leaf.bonsai", outline);
        Assert.Contains("rx:PublishSubject \"LeafBesideTop\"", outline);
        Assert.DoesNotContain("LeafBesideMid", outline);
    }

    /// <summary>
    /// The outline follows Bonsai, which has no search path: a file that exists only in the
    /// Extensions folder is not found when the include names it without that folder.
    /// </summary>
    [Fact]
    public void IncludeNotBesideTheTopLevelWorkflowIsNotFound()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <WorkflowBuilder xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns="https://bonsai-rx.org/2018/workflow">
              <Workflow>
                <Nodes>
                  <Expression xsi:type="IncludeWorkflow" Path="Cycle.bonsai" />
                </Nodes>
                <Edges />
              </Workflow>
            </WorkflowBuilder>
            """;
        Assert.True(File.Exists(Fixture(Path.Combine("Extensions", "Cycle.bonsai"))));
        var outline = WorkflowOutline.Write(WorkflowDocument.Parse(xml, Fixture("probe.bonsai")));
        Assert.Contains("IncludeWorkflow Cycle.bonsai  (not found)", outline);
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
