using BonsaiMcp.Catalogue;
using BonsaiMcp.Project;

namespace BonsaiMcp.Tests;

public class BonsaiConfigTests
{
    static readonly string ProjectFixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "project");

    static BonsaiConfig Load() => BonsaiConfig.Load(Path.Combine(ProjectFixture, ".bonsai", "Bonsai.config"));

    [Fact]
    public void ParsesPackagesReferencesAndLocations()
    {
        var config = Load();
        Assert.Contains(new PackageRef("Bonsai.Dsp", "2.9.0"), config.Packages);
        Assert.Contains("Bonsai.Core", config.AssemblyReferences);
        Assert.Equal(22, config.AssemblyReferences.Count);
        Assert.Equal(ProjectFixture, config.ProjectRoot);
    }

    [Fact]
    public void RelativeLocationsResolveAgainstTheBonsaiFolder()
    {
        var config = Load();
        var expected = Path.Combine(ProjectFixture, ".bonsai", "Packages", "Bonsai.Dsp.2.9.0", "lib", "net472", "Bonsai.Dsp.dll");
        Assert.Equal(expected, config.GetAssemblyPath("Bonsai.Dsp"));
    }

    [Fact]
    public void ArchitectureSpecificLocationIsUsedWhenNoMsilEntry()
    {
        var config = Load();
        // Bonsai.Mixer has only an Amd64 entry; DAQmx has X86 and Amd64 but no MSIL.
        Assert.EndsWith(@"Bonsai.Mixer.0.1.0\lib\net472\Bonsai.Mixer.dll", config.GetAssemblyPath("Bonsai.Mixer"));
        Assert.EndsWith(@"bin\x64\NationalInstruments.DAQmx.dll", config.GetAssemblyPath("NationalInstruments.DAQmx"));
        Assert.Null(config.GetAssemblyPath("NotInstalled"));
    }

    [Fact]
    public void PackageIsInferredFromLocation()
    {
        var config = Load();
        Assert.Equal(new PackageRef("Bonsai.Core", "2.9.0"), config.GetPackage("Bonsai.Core"));
        Assert.Equal("Bonsai.DAQmx", config.GetPackage("NationalInstruments.Common")?.Id);
    }

    [Fact]
    public void FindWalksUpFromAWorkflowPath()
    {
        var workflow = Path.Combine(ProjectFixture, "examples", "nested", "x.bonsai");
        var config = BonsaiConfig.Find(workflow);
        Assert.NotNull(config);
        Assert.Equal(ProjectFixture, config.ProjectRoot);
        Assert.Equal(ProjectFixture, ProjectLocator.FindProjectRoot(workflow));
    }

    [Fact]
    public void FrameworkIsChosenFromBonsaiCoreLocation()
    {
        var probe = FrameworkProbe.ForConfig(Load());
        Assert.Equal("net472", probe.Moniker);
        Assert.Equal("mscorlib", probe.CoreAssemblyName);
    }

    [Fact]
    public void CacheKeyIsStableAndHexadecimal()
    {
        var config = Load();
        var key = CatalogueCache.ComputeKey(config);
        Assert.Equal(key, CatalogueCache.ComputeKey(config));
        Assert.Matches("^[0-9a-f]{32}$", key);
    }
}
