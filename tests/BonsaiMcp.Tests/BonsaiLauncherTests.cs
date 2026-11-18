using BonsaiMcp.Editors;
using BonsaiMcp.Project;

namespace BonsaiMcp.Tests;

public class BonsaiLauncherTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("bonsai-mcp-launcher").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    string MakeProject(bool localExe, bool config = true)
    {
        var environment = Path.Combine(root, "project", ".bonsai");
        Directory.CreateDirectory(environment);
        if (config)
        {
            File.WriteAllText(Path.Combine(environment, "Bonsai.config"), "<PackageConfiguration />");
        }

        if (localExe)
        {
            File.WriteAllText(Path.Combine(environment, "Bonsai.exe"), "");
        }

        var workflowDir = Path.Combine(root, "project", "src");
        Directory.CreateDirectory(workflowDir);
        var workflow = Path.Combine(workflowDir, "main.bonsai");
        File.WriteAllText(workflow, "<WorkflowBuilder />");
        return workflow;
    }

    [Fact]
    public void LocalEnvironmentExeWinsOverEverythingButAnOverride()
    {
        var workflow = MakeProject(localExe: true);
        var located = BonsaiLauncher.LocateBonsaiExe(workflow);
        Assert.Equal(Path.Combine(root, "project", ".bonsai", "Bonsai.exe"), located);
    }

    [Fact]
    public void ConfigWithoutExeStopsTheWalkAndFallsBackToTheGlobalInstall()
    {
        var workflow = MakeProject(localExe: false);

        // A decoy exe above the project must not be picked up once a Bonsai.config is found.
        var decoy = Path.Combine(root, ".bonsai");
        Directory.CreateDirectory(decoy);
        File.WriteAllText(Path.Combine(decoy, "Bonsai.exe"), "");

        var located = BonsaiLauncher.LocateBonsaiExe(workflow);
        var globalExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bonsai", "Bonsai.exe");
        Assert.Equal(File.Exists(globalExe) ? globalExe : null, located);
    }

    [Fact]
    public void ExplicitOverrideWinsWhenItExists()
    {
        var workflow = MakeProject(localExe: true);
        var overrideExe = Path.Combine(root, "custom.exe");
        File.WriteAllText(overrideExe, "");
        Assert.Equal(overrideExe, BonsaiLauncher.LocateBonsaiExe(workflow, overrideExe));
        Assert.Null(BonsaiLauncher.LocateBonsaiExe(workflow, Path.Combine(root, "missing.exe")));
    }

    [Fact]
    public void MissingWorkflowFails()
    {
        var result = BonsaiLauncher.Open(Path.Combine(root, "nope.bonsai"), []);
        Assert.False(result.Success);
        Assert.Contains("not found", result.Message);
    }

    [Fact]
    public void OpenWorkflowIsFocusedNotRelaunched()
    {
        var workflow = MakeProject(localExe: true);
        var editor = new EditorInfo
        {
            Pid = 1234,
            Title = "main.bonsai - Bonsai",
            FileName = "main.bonsai",
            FilePath = workflow,
            BonsaiExe = Path.Combine(root, "project", ".bonsai", "Bonsai.exe"),
        };

        // makeFrontmost false skips the window activation, so no live window is needed.
        var result = BonsaiLauncher.Open(workflow.ToUpperInvariant(), [editor], makeFrontmost: false);
        Assert.True(result.Success);
        Assert.Equal("focused", result.Action);
        Assert.Equal(1234, result.Pid);
    }
}
