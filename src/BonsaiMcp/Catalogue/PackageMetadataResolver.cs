using System.Reflection;
using BonsaiMcp.Project;

namespace BonsaiMcp.Catalogue;

/// <summary>
/// Resolves assemblies for the metadata scan: framework assemblies first, then the locations listed
/// in <c>Bonsai.config</c>, then the GAC for .NET Framework projects. Mirrors the editor's
/// <c>PackageAssemblyResolver</c> with the GAC fallback added because this process does not run on the
/// packages' framework.
/// </summary>
sealed class PackageMetadataResolver : MetadataAssemblyResolver
{
    readonly PathAssemblyResolver frameworkResolver;
    readonly BonsaiConfig config;
    readonly bool useGac;

    public PackageMetadataResolver(BonsaiConfig config, FrameworkProbe framework)
    {
        this.config = config;
        frameworkResolver = new PathAssemblyResolver(framework.AssemblyPaths);
        useGac = framework.CoreAssemblyName == "mscorlib";
    }

    public override Assembly? Resolve(MetadataLoadContext context, AssemblyName assemblyName)
    {
        var assembly = frameworkResolver.Resolve(context, assemblyName);
        if (assembly != null)
        {
            return assembly;
        }

        var path = assemblyName.Name != null ? config.GetAssemblyPath(assemblyName.Name) : null;
        if (path != null && File.Exists(path))
        {
            return context.LoadFromAssemblyPath(path);
        }

        if (useGac && assemblyName.Name != null)
        {
            var gacPath = FindInGac(assemblyName.Name);
            if (gacPath != null)
            {
                return context.LoadFromAssemblyPath(gacPath);
            }
        }

        return null;
    }

    static string? FindInGac(string name)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var gac in new[] { "GAC_MSIL", "GAC_64", "GAC_32" })
        {
            var root = Path.Combine(windows, "Microsoft.NET", "assembly", gac, name);
            if (!Directory.Exists(root))
            {
                continue;
            }

            var candidate = Directory.EnumerateDirectories(root)
                .OrderDescending()
                .Select(d => Path.Combine(d, name + ".dll"))
                .FirstOrDefault(File.Exists);
            if (candidate != null)
            {
                return candidate;
            }
        }

        return null;
    }
}
