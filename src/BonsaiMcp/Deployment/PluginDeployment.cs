using BonsaiMcp.Editors;
using BonsaiMcp.Project;

namespace BonsaiMcp.Deployment;

/// <summary>How an assembly in a project's Extensions folder compares with the current build output.</summary>
public enum DeployedState
{
    /// <summary>The Extensions folder does not hold this assembly.</summary>
    Missing,

    /// <summary>The deployed assembly is byte for byte the one in the build output.</summary>
    Identical,

    /// <summary>The deployed assembly differs from the build output, so the editor loads a stale plugin.</summary>
    Stale,
}

/// <summary>One assembly of the plugin closure, compared against the target Extensions folder.</summary>
public sealed record PluginFile
{
    public required string Name { get; init; }

    /// <summary>Full path of the assembly in the build output.</summary>
    public required string SourcePath { get; init; }

    /// <summary>Full path the assembly takes in the Extensions folder.</summary>
    public required string TargetPath { get; init; }

    public required DeployedState State { get; init; }

    public DateTime SourceWriteTimeUtc { get; init; }

    /// <summary>Write time of the deployed assembly; null when nothing is deployed.</summary>
    public DateTime? TargetWriteTimeUtc { get; init; }

    /// <summary>True when the deployed assembly was built before the one in the build output.</summary>
    public bool TargetIsOlder => TargetWriteTimeUtc is DateTime target && target < SourceWriteTimeUtc;
}

/// <summary>
/// What a deployment into one project would copy: the closure, the assemblies the Bonsai environment
/// already provides, and the state of each file in the target Extensions folder.
/// </summary>
public sealed class PluginDeploymentPlan
{
    /// <summary>The project directory, the parent of the <c>.bonsai</c> folder.</summary>
    public required string ProjectRoot { get; init; }

    /// <summary>The <c>Extensions</c> folder the assemblies are copied into, whether or not it exists yet.</summary>
    public required string ExtensionsDirectory { get; init; }

    /// <summary>The plugin build output the assemblies are copied from.</summary>
    public required string SourceDirectory { get; init; }

    /// <summary>The project's <c>.bonsai</c> folder, whose assemblies the editor already loads.</summary>
    public required string EnvironmentDirectory { get; init; }

    /// <summary>The closure to deploy, in name order.</summary>
    public required IReadOnlyList<PluginFile> Files { get; init; }

    /// <summary>Assemblies in the build output that the Bonsai environment already ships, so they are left out.</summary>
    public required IReadOnlyList<string> Excluded { get; init; }

    public bool ExtensionsDirectoryExists => Directory.Exists(ExtensionsDirectory);

    public int StaleCount => Files.Count(file => file.State == DeployedState.Stale);

    public int IdenticalCount => Files.Count(file => file.State == DeployedState.Identical);

    /// <summary>
    /// Copies every assembly that is missing or stale and leaves identical ones alone, creating the
    /// Extensions folder when the project has none. Returns the number of files copied.
    /// </summary>
    public int Apply()
    {
        Directory.CreateDirectory(ExtensionsDirectory);
        var copied = 0;
        foreach (var file in Files)
        {
            if (file.State == DeployedState.Identical)
            {
                continue;
            }

            File.Copy(file.SourcePath, file.TargetPath, overwrite: true);
            copied++;
        }

        return copied;
    }
}

/// <summary>The plugin assembly deployed in one project, as the doctor report sees it.</summary>
public sealed record DeployedPlugin
{
    public required string ProjectRoot { get; init; }

    /// <summary>Full path of <c>Extensions\Bonsai.ClaudeCode.dll</c>, whether or not it exists.</summary>
    public required string Path { get; init; }

    public required DeployedState State { get; init; }

    /// <summary>Write time of the deployed assembly; null when nothing is deployed.</summary>
    public DateTime? WriteTimeUtc { get; init; }

    public DateTime SourceWriteTimeUtc { get; init; }
}

/// <summary>
/// Deploys the editor plugin into a Bonsai project: the assemblies the plugin needs, copied into the
/// project's <c>Extensions</c> folder. The closure is the build output minus the assemblies the project's
/// Bonsai environment already ships, because an Extensions copy of an assembly the editor has loaded
/// already is at best redundant and at worst a version conflict.
/// </summary>
public static class PluginDeployment
{
    /// <summary>The assembly the editor loads as the plugin; the rest of the closure supports it.</summary>
    public const string PluginAssemblyName = "Bonsai.ClaudeCode.dll";

    /// <summary>The folder a Bonsai project keeps its own assemblies and script extensions in.</summary>
    public const string ExtensionsFolder = "Extensions";

    /// <summary>The framework the editor plugin is built for.</summary>
    public const string TargetFramework = "net472";

    const string PluginProjectName = "Bonsai.ClaudeCode";
    const string PluginProjectFile = "Bonsai.ClaudeCode.csproj";

    /// <summary>
    /// The plugin build output inferred from the repository layout around a starting directory, or null
    /// when the caller is not running from a checkout. The path is returned whether or not it exists, so
    /// the caller can name it when the plugin has not been built.
    /// </summary>
    public static string? FindBuildOutput(string startDirectory, string? configuration = null)
    {
        var repository = FindRepositoryRoot(startDirectory);
        if (repository == null)
        {
            return null;
        }

        configuration ??= InferConfiguration(startDirectory);
        var projectDirectory = System.IO.Path.Combine(repository, "src", PluginProjectName);
        var preferred = System.IO.Path.Combine(projectDirectory, "bin", configuration, TargetFramework);
        if (File.Exists(System.IO.Path.Combine(preferred, PluginAssemblyName)))
        {
            return preferred;
        }

        var other = configuration == "Release" ? "Debug" : "Release";
        var fallback = System.IO.Path.Combine(projectDirectory, "bin", other, TargetFramework);
        return File.Exists(System.IO.Path.Combine(fallback, PluginAssemblyName)) ? fallback : preferred;
    }

    /// <summary>Nearest ancestor (inclusive) holding <c>src\Bonsai.ClaudeCode\Bonsai.ClaudeCode.csproj</c>, or null.</summary>
    public static string? FindRepositoryRoot(string startDirectory)
    {
        var directory = Directory.Exists(startDirectory)
            ? System.IO.Path.GetFullPath(startDirectory)
            : System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(startDirectory));
        while (directory != null)
        {
            if (File.Exists(System.IO.Path.Combine(directory, "src", PluginProjectName, PluginProjectFile)))
            {
                return directory;
            }

            directory = System.IO.Path.GetDirectoryName(directory);
        }

        return null;
    }

    /// <summary>The assemblies a Bonsai environment folder already provides to the editor.</summary>
    public static IReadOnlyList<string> EnvironmentAssemblies(string environmentDirectory)
    {
        if (!Directory.Exists(environmentDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(environmentDirectory, "*.dll", SearchOption.TopDirectoryOnly)
            .Select(path => System.IO.Path.GetFileName(path))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The assemblies to deploy: every assembly at the top of the build output except the ones the
    /// environment already provides. Only the top level is read, so the native loader under
    /// <c>runtimes</c> is left behind with the managed assemblies the editor ships.
    /// </summary>
    public static IReadOnlyList<string> Closure(string sourceDirectory, IEnumerable<string> environmentAssemblies)
    {
        var provided = new HashSet<string>(environmentAssemblies, StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(sourceDirectory, "*.dll", SearchOption.TopDirectoryOnly)
            .Select(path => System.IO.Path.GetFileName(path))
            .Where(name => !provided.Contains(name))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Works out what deploying the build output into a project would do. Throws when the project is not a
    /// Bonsai project or when the plugin has not been built.
    /// </summary>
    public static PluginDeploymentPlan CreatePlan(string projectDirectory, string sourceDirectory)
    {
        var config = BonsaiConfig.Find(projectDirectory) ?? throw new FileNotFoundException(
            $"no {BonsaiConfig.EnvironmentFolder}\\{BonsaiConfig.FileName} found at or above "
            + $"'{projectDirectory}', so it is not a Bonsai project directory");

        var source = System.IO.Path.GetFullPath(sourceDirectory);
        if (!File.Exists(System.IO.Path.Combine(source, PluginAssemblyName)))
        {
            throw new FileNotFoundException(
                $"the plugin is not built: no {PluginAssemblyName} in '{source}'. {BuildHint(source)}");
        }

        var extensions = System.IO.Path.Combine(config.ProjectRoot, ExtensionsFolder);
        var environment = EnvironmentAssemblies(config.Root);
        var closure = Closure(source, environment);
        var provided = new HashSet<string>(environment, StringComparer.OrdinalIgnoreCase);
        var excluded = Directory.EnumerateFiles(source, "*.dll", SearchOption.TopDirectoryOnly)
            .Select(path => System.IO.Path.GetFileName(path))
            .Where(provided.Contains)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var files = closure
            .Select(name => Describe(
                name,
                System.IO.Path.Combine(source, name),
                System.IO.Path.Combine(extensions, name)))
            .ToList();

        return new PluginDeploymentPlan
        {
            ProjectRoot = config.ProjectRoot,
            ExtensionsDirectory = extensions,
            SourceDirectory = source,
            EnvironmentDirectory = config.Root,
            Files = files,
            Excluded = excluded,
        };
    }

    /// <summary>
    /// The state of the plugin assembly deployed in a project, read without touching the rest of the
    /// closure so a report can check many projects cheaply. Returns null when the build output holds no
    /// plugin assembly to compare against.
    /// </summary>
    public static DeployedPlugin? Check(string projectRoot, string sourceDirectory)
    {
        var source = System.IO.Path.Combine(sourceDirectory, PluginAssemblyName);
        if (!File.Exists(source))
        {
            return null;
        }

        var target = System.IO.Path.Combine(projectRoot, ExtensionsFolder, PluginAssemblyName);
        var file = Describe(PluginAssemblyName, source, target);
        return new DeployedPlugin
        {
            ProjectRoot = projectRoot,
            Path = target,
            State = file.State,
            WriteTimeUtc = file.TargetWriteTimeUtc,
            SourceWriteTimeUtc = file.SourceWriteTimeUtc,
        };
    }

    /// <summary>
    /// The running editors that hold a project open. The editor keeps the plugin assemblies loaded and
    /// locked, so a copy over them fails part way and leaves a mixed Extensions folder behind.
    /// </summary>
    public static IReadOnlyList<EditorInfo> EditorsHolding(string projectRoot)
    {
        return EditorDetector.Snapshot().Where(editor => Holds(editor, projectRoot)).ToList();
    }

    /// <summary>True when an editor has a workflow of this project open, or runs from inside it.</summary>
    public static bool Holds(EditorInfo editor, string projectRoot)
    {
        return IsAtOrUnder(editor.ProjectRoot, projectRoot)
            || IsAtOrUnder(editor.Directory, projectRoot)
            || IsAtOrUnder(editor.FilePath, projectRoot);
    }

    static PluginFile Describe(string name, string sourcePath, string targetPath)
    {
        var deployed = File.Exists(targetPath);
        return new PluginFile
        {
            Name = name,
            SourcePath = sourcePath,
            TargetPath = targetPath,
            State = !deployed
                ? DeployedState.Missing
                : FilesEqual(sourcePath, targetPath) ? DeployedState.Identical : DeployedState.Stale,
            SourceWriteTimeUtc = File.GetLastWriteTimeUtc(sourcePath),
            TargetWriteTimeUtc = deployed ? File.GetLastWriteTimeUtc(targetPath) : null,
        };
    }

    /// <summary>Byte for byte comparison: a rebuild with no source change still produces a different assembly.</summary>
    static bool FilesEqual(string left, string right)
    {
        var leftInfo = new FileInfo(left);
        var rightInfo = new FileInfo(right);
        if (leftInfo.Length != rightInfo.Length)
        {
            return false;
        }

        using var leftStream = File.OpenRead(left);
        using var rightStream = File.OpenRead(right);
        var leftBuffer = new byte[64 * 1024];
        var rightBuffer = new byte[64 * 1024];
        while (true)
        {
            var read = leftStream.Read(leftBuffer, 0, leftBuffer.Length);
            if (read == 0)
            {
                return true;
            }

            rightStream.ReadExactly(rightBuffer, 0, read);
            if (!leftBuffer.AsSpan(0, read).SequenceEqual(rightBuffer.AsSpan(0, read)))
            {
                return false;
            }
        }
    }

    static bool IsAtOrUnder(string? path, string root)
    {
        if (path == null)
        {
            return false;
        }

        try
        {
            var full = System.IO.Path.GetFullPath(path).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            var rootFull = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            return full.Equals(rootFull, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(rootFull + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The command that produces the missing build output, naming the project when it can be found.</summary>
    static string BuildHint(string sourceDirectory)
    {
        var repository = FindRepositoryRoot(sourceDirectory);
        var project = repository != null
            ? System.IO.Path.Combine(repository, "src", PluginProjectName, PluginProjectFile)
            : System.IO.Path.Combine("src", PluginProjectName, PluginProjectFile);
        return $"build it with: dotnet build \"{project}\" -c Debug";
    }

    /// <summary>The build configuration a path was produced by, defaulting to Debug.</summary>
    static string InferConfiguration(string directory)
    {
        var segments = directory.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        return Array.Exists(segments, segment => segment.Equals("Release", StringComparison.OrdinalIgnoreCase))
            ? "Release"
            : "Debug";
    }
}
