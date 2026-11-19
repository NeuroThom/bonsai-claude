namespace BonsaiMcp.Workflow;

/// <summary>
/// Resolves the <c>Path</c> of an <c>IncludeWorkflow</c> node to the file Bonsai itself would open.
/// Bonsai opens the literal path with a bare <c>File.OpenRead</c> and has no search path at all, so
/// the only base is the process working directory, which the launcher and the editor set to the
/// directory of the top level workflow being loaded. That base holds at every nesting depth: an
/// include inside an included file still resolves against the top level workflow's directory, never
/// against its own. Opening an included file on its own in the editor changes that base, which is
/// why a standalone load reports includes the full project resolves perfectly well.
/// </summary>
public sealed class IncludeResolver
{
    /// <summary>The extension Bonsai appends to an include path that carries none.</summary>
    const string BonsaiExtension = ".bonsai";

    /// <summary>
    /// Applies the normalisation Bonsai performs when the <c>Path</c> property is assigned: a path
    /// with no extension gains <c>.bonsai</c>, and any other path is left alone.
    /// </summary>
    public static string Normalise(string includePath)
    {
        return Path.GetExtension(includePath).Length == 0
            ? Path.ChangeExtension(includePath, BonsaiExtension)
            : includePath;
    }

    /// <summary>
    /// True for the <c>Assembly:Resource.bonsai</c> form, which names a workflow embedded in a
    /// package rather than a file. Bonsai calls any path that contains a colon and is not rooted an
    /// embedded resource, whatever else the path holds, so a path with folders in it counts too.
    /// </summary>
    public static bool IsEmbedded(string includePath)
    {
        return includePath.IndexOf(':') >= 0 && !Path.IsPathRooted(includePath);
    }

    /// <summary>Returns the file Bonsai would open for this include, or null when there is none.</summary>
    /// <param name="includePath">The <c>Path</c> attribute value.</param>
    /// <param name="rootWorkflowPath">The workflow the editor opened (not the file containing the include).</param>
    public string? Resolve(string includePath, string? rootWorkflowPath)
    {
        var path = Normalise(includePath);
        if (IsEmbedded(path))
        {
            return null;
        }

        // An empty directory name means the root workflow was named without a directory, and
        // combining with it leaves the path relative to the working directory, which is right.
        var baseDirectory = (rootWorkflowPath != null ? Path.GetDirectoryName(rootWorkflowPath) : null)
            ?? Environment.CurrentDirectory;
        try
        {
            var candidate = Path.GetFullPath(Path.Combine(baseDirectory, path));
            return File.Exists(candidate) ? candidate : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Bonsai could not open this path either, so the include does not resolve.
            return null;
        }
    }
}
