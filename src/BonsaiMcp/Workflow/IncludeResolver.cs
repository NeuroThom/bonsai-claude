namespace BonsaiMcp.Workflow;

/// <summary>
/// Resolves the <c>Path</c> of an <c>IncludeWorkflow</c> node to a file on disk, following the lookup
/// the editor performs: relative to the root workflow's directory (the editor's working directory,
/// whatever file the include sits in), then its <c>Extensions</c> folder, then the project root.
/// </summary>
public sealed class IncludeResolver
{
    readonly string? projectRoot;

    public IncludeResolver(string? projectRoot = null)
    {
        this.projectRoot = projectRoot;
    }

    /// <summary>
    /// True for the <c>Assembly:Resource.bonsai</c> form, which names a workflow embedded in a package
    /// rather than a file.
    /// </summary>
    public static bool IsEmbedded(string includePath)
    {
        var colon = includePath.IndexOf(':');
        // A drive letter is a single character before the colon; embedded resources name an assembly.
        return colon > 1 && !includePath.Contains('\\', StringComparison.Ordinal) && !includePath.Contains('/', StringComparison.Ordinal);
    }

    /// <summary>Returns the first existing candidate for the include, or null.</summary>
    /// <param name="includePath">The <c>Path</c> attribute value.</param>
    /// <param name="rootWorkflowPath">The workflow the editor opened (not the file containing the include).</param>
    public string? Resolve(string includePath, string? rootWorkflowPath)
    {
        if (IsEmbedded(includePath))
        {
            return null;
        }

        if (Path.IsPathRooted(includePath))
        {
            return File.Exists(includePath) ? Path.GetFullPath(includePath) : null;
        }

        foreach (var directory in CandidateDirectories(rootWorkflowPath))
        {
            var candidate = Path.GetFullPath(Path.Combine(directory, includePath));
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    IEnumerable<string> CandidateDirectories(string? rootWorkflowPath)
    {
        var workflowDirectory = rootWorkflowPath != null
            ? Path.GetDirectoryName(rootWorkflowPath)
            : Environment.CurrentDirectory;
        if (workflowDirectory != null)
        {
            yield return workflowDirectory;
            yield return Path.Combine(workflowDirectory, "Extensions");
        }

        if (projectRoot != null)
        {
            yield return projectRoot;
            yield return Path.Combine(projectRoot, "Extensions");
        }
    }
}
