using BonsaiMcp.Deployment;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Cli.Hosting;

/// <summary>
/// Copies the editor plugin into a Bonsai project's Extensions folder, which is the step between a
/// build and trying the plugin in a real project. Doing it by hand is how a project ends up running a
/// stale plugin, so the command names every file it copies, every file it leaves alone and every stale
/// file it replaces.
/// </summary>
static class DeployPluginCommand
{
    const string Usage = "usage: bonsai-mcp deploy-plugin <project-dir> [--source <build-output-dir>]";

    public static int Run(string[] args)
    {
        return Run(args, Console.Out, Console.Error, PluginDeployment.EditorsHolding);
    }

    /// <summary>The editors lookup is a parameter so tests can deploy without a running editor.</summary>
    internal static int Run(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<string, IReadOnlyList<EditorInfo>> editorsHolding)
    {
        string? target = null;
        string? source = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--source" when i + 1 < args.Length: source = args[++i]; break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"unknown option '{args[i]}'. {Usage}");
                    }

                    target = args[i];
                    break;
            }
        }

        if (target == null)
        {
            error.WriteLine("bonsai-mcp deploy-plugin: name the project directory to deploy into");
            error.WriteLine(Usage);
            return 1;
        }

        source ??= PluginDeployment.FindBuildOutput(AppContext.BaseDirectory)
            ?? throw new DirectoryNotFoundException(
                $"could not find the plugin build output from '{AppContext.BaseDirectory}'; "
                + "pass it with --source <build-output-dir>");

        var plan = PluginDeployment.CreatePlan(target, source);

        output.WriteLine($"project      {plan.ProjectRoot}");
        output.WriteLine($"source       {plan.SourceDirectory}");
        output.WriteLine($"environment  {plan.EnvironmentDirectory}");

        var holders = editorsHolding(plan.ProjectRoot);
        if (holders.Count > 0)
        {
            error.WriteLine("bonsai-mcp deploy-plugin: a Bonsai editor has this project open and locks the "
                + "plugin assemblies, so a copy now would leave a half deployed Extensions folder");
            foreach (var editor in holders)
            {
                error.WriteLine($"  {EditorDetector.ProcessName} pid {editor.Pid}  "
                    + $"{editor.FilePath ?? editor.Directory ?? editor.Title}");
            }

            error.WriteLine("close that editor and run this again");
            return 1;
        }

        if (plan.Excluded.Count > 0)
        {
            output.WriteLine($"provided     {plan.Excluded.Count} assemblies already in the Bonsai environment, "
                + $"not deployed: {string.Join(", ", plan.Excluded)}");
        }

        var created = !plan.ExtensionsDirectoryExists;
        if (created)
        {
            output.WriteLine($"extensions   {plan.ExtensionsDirectory}  creating");
        }
        else
        {
            output.WriteLine($"extensions   {plan.ExtensionsDirectory}");
        }

        foreach (var file in plan.Files)
        {
            output.WriteLine(Describe(file));
        }

        var stale = plan.StaleCount;
        var copied = plan.Apply();
        output.WriteLine($"{plan.Files.Count} assemblies: {copied} copied, {plan.IdenticalCount} already identical, "
            + $"{stale} stale {(stale == 1 ? "copy" : "copies")} replaced");
        if (stale > 0)
        {
            output.WriteLine("the project was running a stale plugin before this deployment");
        }

        return 0;
    }

    static string Describe(PluginFile file)
    {
        return file.State switch
        {
            DeployedState.Identical => $"  skipped  {file.Name,-40}identical",
            DeployedState.Missing => $"  copied   {file.Name,-40}new",
            _ => $"  copied   {file.Name,-40}stale, deployed copy "
                + $"{(file.TargetIsOlder ? "older" : "newer")} than this build "
                + $"({Stamp(file.TargetWriteTimeUtc)} against {Stamp(file.SourceWriteTimeUtc)})",
        };
    }

    static string Stamp(DateTime? utc)
    {
        return utc is DateTime value ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "unknown";
    }
}
