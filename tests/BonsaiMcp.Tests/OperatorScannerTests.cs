using BonsaiMcp.Catalogue;
using BonsaiMcp.Project;

namespace BonsaiMcp.Tests;

public class XmlDocReaderTests
{
    [Fact]
    public void SummariesAreFlattenedToPlainText()
    {
        // ForAssembly looks for <assembly>.xml next to the assembly path; the dll need not exist.
        var docs = XmlDocReader.ForAssembly(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sample.dll"));
        Assert.Equal(3, docs.Count);
        Assert.Equal("Represents an operator that generates a Signal at the specified rate.", docs.TypeSummary("Sample.Generator"));
        Assert.Equal("Gets or sets the rate, in Hz. Use null for the default.", docs.PropertySummary("Sample.Generator", "Rate"));
        Assert.Equal("", docs.TypeSummary("Sample.Missing"));
    }

    [Fact]
    public void MissingDocFileIsEmpty()
    {
        Assert.Same(XmlDocReader.Empty, XmlDocReader.ForAssembly(@"C:\nowhere\None.dll"));
    }
}

/// <summary>Reads the real packages of an installed Bonsai environment. One scan is shared by every test.</summary>
public class OperatorScannerTests : IClassFixture<OperatorScannerTests.InstalledProjectCatalogue>
{
    public sealed class InstalledProjectCatalogue
    {
        readonly Lazy<Catalogue.Catalogue> catalogue = new(() =>
            new OperatorScanner(BonsaiConfig.Find(InstalledProjectFactAttribute.ProjectRoot!)!).Scan());

        public Catalogue.Catalogue Value => catalogue.Value;
    }

    readonly InstalledProjectCatalogue fixture;

    public OperatorScannerTests(InstalledProjectCatalogue fixture)
    {
        this.fixture = fixture;
    }

    Catalogue.Catalogue Catalogue => fixture.Value;

    OperatorInfo Single(string typeFullName) => Assert.Single(Catalogue.Operators, o => o.TypeFullName == typeFullName);

    [InstalledProjectFact]
    public void ScansEveryReferencedAssemblyWithoutErrors()
    {
        Assert.Empty(Catalogue.Errors);
        Assert.Equal("net472", Catalogue.Framework);
        Assert.Equal(22, Catalogue.ScannedAssemblies.Count);
        Assert.InRange(Catalogue.Operators.Count, 400, 1000);
        Assert.True(Catalogue.ScanDuration < TimeSpan.FromSeconds(15), $"scan took {Catalogue.ScanDuration}");
    }

    [InstalledProjectFact]
    public void FunctionGeneratorIsADocumentedSource()
    {
        var op = Single("Bonsai.Dsp.FunctionGenerator");
        Assert.Equal(OperatorKind.Combinator, op.Kind);
        Assert.Contains("Source", op.Categories);
        Assert.Equal("dsp", op.Prefix);
        Assert.Equal("clr-namespace:Bonsai.Dsp;assembly=Bonsai.Dsp", op.Xmlns);
        Assert.Equal("Bonsai.Dsp", op.Package);
        Assert.StartsWith("Represents an operator that generates signal waveforms", op.Summary);

        var frequency = Assert.Single(op.Properties, p => p.Name == "Frequency");
        Assert.Equal("double", frequency.Type);
        Assert.Contains("Hz", frequency.Summary);

        var waveform = Assert.Single(op.Properties, p => p.Name == "Waveform");
        Assert.Contains("Sine", waveform.EnumValues!);
    }

    [InstalledProjectFact]
    public void NullableEnumIsShownWithQuestionMarkAndValues()
    {
        var depth = Assert.Single(Single("Bonsai.Dsp.FunctionGenerator").Properties, p => p.Name == "Depth");
        Assert.Equal("Depth?", depth.Type);
        Assert.Contains("F32", depth.EnumValues!);
    }

    [InstalledProjectFact]
    public void ReactiveOperatorsUseRxPrefix()
    {
        var take = Single("Bonsai.Reactive.Take");
        Assert.Equal("rx", take.Prefix);
        Assert.Equal("clr-namespace:Bonsai.Reactive;assembly=Bonsai.Core", take.Xmlns);
    }

    [InstalledProjectFact]
    public void ExpressionBuildersLiveInTheDefaultNamespace()
    {
        var selector = Single("Bonsai.Expressions.MemberSelectorBuilder");
        Assert.Equal(OperatorKind.Builder, selector.Kind);
        Assert.Equal("MemberSelector", selector.Name);
        Assert.Equal("", selector.Xmlns);
        Assert.Equal("", selector.Prefix);
    }

    [InstalledProjectFact]
    public void GroupsAreNestedAndSubjectsAreFlagged()
    {
        Assert.Contains("Nested", Single("Bonsai.Expressions.GroupWorkflowBuilder").Categories);
        Assert.Contains("Subject", Single("Bonsai.Reactive.BehaviorSubject").Categories);
    }

    [InstalledProjectFact]
    public void HiddenAndInfrastructureTypesAreExcluded()
    {
        Assert.DoesNotContain(Catalogue.Operators, o => o.TypeFullName == "Bonsai.Expressions.InspectBuilder");
        Assert.DoesNotContain(Catalogue.Operators, o => o.TypeFullName == "Bonsai.Expressions.CombinatorBuilder");
        Assert.DoesNotContain(Catalogue.Operators, o => o.TypeFullName == "Bonsai.Expressions.DisableBuilder");
    }

    [InstalledProjectFact]
    public void EmbeddedWorkflowsAreIncludeOperators()
    {
        var gratings = Assert.Single(Catalogue.Operators, o => o.Kind == OperatorKind.Workflow && o.Name == "GratingSequence");
        Assert.Equal("BonVision.Collections", gratings.Namespace);
        Assert.Equal("BonVision:Collections.GratingSequence.bonsai", gratings.IncludePath);
        Assert.DoesNotContain('\n', gratings.Summary);
    }

    [InstalledProjectFact]
    public void ArchitectureSpecificPackageIsScanned()
    {
        Assert.Contains(Catalogue.Operators, o => o.TypeFullName == "Bonsai.Mixer.CreateMixerContext");
    }

    [InstalledProjectFact]
    public void UnfilteredListIsANamespaceIndex()
    {
        var index = CatalogueFormatter.FormatList(Catalogue);
        Assert.Contains("namespaces (pass namespace or filter to list operators)", index);
        Assert.Contains("  Bonsai.Dsp  ", index);
        Assert.True(index.Length < 8000, $"index is {index.Length} characters");

        var dsp = CatalogueFormatter.FormatList(Catalogue, ns: "Bonsai.Dsp");
        Assert.Contains("xmlns:dsp=\"clr-namespace:Bonsai.Dsp;assembly=Bonsai.Dsp\"", dsp);
        Assert.Contains("  FunctionGenerator [Source]:", dsp);
    }

    [InstalledProjectFact]
    public void OperatorCardShowsXmlToPaste()
    {
        var card = CatalogueFormatter.FormatOperator(Single("Bonsai.Reactive.Take"));
        Assert.Contains("<Combinator xsi:type=\"rx:Take\">", card);
        Assert.Contains("<rx:Count>", card);
        Assert.Contains("Count: int", card);
    }

    [InstalledProjectFact]
    public void CacheRoundTripsTheCatalogue()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bonsai-mcp-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new CatalogueCache(directory);
            var config = BonsaiConfig.Find(InstalledProjectFactAttribute.ProjectRoot!)!;
            var first = cache.GetOrScan(config);
            Assert.Single(Directory.GetFiles(directory, "*.json"));
            var second = cache.GetOrScan(config);
            Assert.Equal(first.Operators.Count, second.Operators.Count);
            Assert.Equal(first.ScannedAt, second.ScannedAt);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
