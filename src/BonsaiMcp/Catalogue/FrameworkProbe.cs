using System.Runtime.InteropServices;
using BonsaiMcp.Project;

namespace BonsaiMcp.Catalogue;

/// <summary>
/// Picks the set of core assemblies a <c>MetadataLoadContext</c> needs to read a project's packages.
/// The editor uses its own runtime directory for this, which works because the editor runs on the
/// same framework as the packages. This tool runs on .NET 8 while lab packages are net472 builds that
/// reference <c>mscorlib</c>, so the core set is chosen from the target framework folder of the
/// project's <c>Bonsai.Core</c> package instead.
/// </summary>
public sealed class FrameworkProbe
{
    FrameworkProbe(string moniker, string coreAssemblyName, IReadOnlyList<string> directories)
    {
        Moniker = moniker;
        CoreAssemblyName = coreAssemblyName;
        Directories = directories;
    }

    /// <summary>The <c>lib/&lt;tfm&gt;</c> folder name the choice was made from.</summary>
    public string Moniker { get; }

    /// <summary>The assembly that defines <c>System.Object</c> for this framework.</summary>
    public string CoreAssemblyName { get; }

    /// <summary>Directories whose <c>*.dll</c> files seed the resolver.</summary>
    public IReadOnlyList<string> Directories { get; }

    public IEnumerable<string> AssemblyPaths =>
        Directories.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.dll"));

    public static FrameworkProbe ForConfig(BonsaiConfig config)
    {
        var corePath = config.GetAssemblyPath("Bonsai.Core") ?? config.GetAssemblyPath("Bonsai");
        var moniker = corePath != null ? MonikerFromPath(corePath) : null;
        return moniker != null && moniker.StartsWith("net4", StringComparison.OrdinalIgnoreCase)
            ? NetFramework(moniker)
            : NetCore(moniker ?? "net8.0");
    }

    static string? MonikerFromPath(string assemblyPath)
    {
        // .../lib/net472/Bonsai.Core.dll -> net472
        var parts = assemblyPath.Split('\\', '/');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i].Equals("lib", StringComparison.OrdinalIgnoreCase))
            {
                return parts[i + 1];
            }
        }

        return null;
    }

    static FrameworkProbe NetFramework(string moniker)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var runtime = Path.Combine(windows, "Microsoft.NET", "Framework64", "v4.0.30319");
        var directories = new List<string> { runtime, Path.Combine(runtime, "WPF") };

        // Reference assemblies, when a targeting pack is installed, carry the facades too.
        var referenceRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Reference Assemblies", "Microsoft", "Framework", ".NETFramework");
        if (Directory.Exists(referenceRoot))
        {
            var best = Directory.EnumerateDirectories(referenceRoot, "v4.*").OrderDescending().FirstOrDefault();
            if (best != null)
            {
                directories.Add(best);
                directories.Add(Path.Combine(best, "Facades"));
            }
        }

        return new FrameworkProbe(moniker, "mscorlib", directories);
    }

    static FrameworkProbe NetCore(string moniker)
    {
        var runtime = RuntimeEnvironment.GetRuntimeDirectory();
        var directories = new List<string> { runtime };
        // shared/Microsoft.NETCore.App/<ver> -> shared/Microsoft.WindowsDesktop.App/<ver>
        var shared = Path.GetDirectoryName(Path.GetDirectoryName(runtime.TrimEnd('\\', '/')));
        var version = Path.GetFileName(runtime.TrimEnd('\\', '/'));
        if (shared != null)
        {
            var desktop = Path.Combine(shared, "Microsoft.WindowsDesktop.App", version);
            if (Directory.Exists(desktop))
            {
                directories.Add(desktop);
            }
        }

        return new FrameworkProbe(moniker, "System.Private.CoreLib", directories);
    }
}
