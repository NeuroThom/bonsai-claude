namespace BonsaiMcp.Project;

/// <summary>Finds the folders that give a workflow its context: project root and git root.</summary>
public static class ProjectLocator
{
    /// <summary>Nearest ancestor (inclusive) containing <c>.bonsai/Bonsai.config</c>, or null.</summary>
    public static string? FindProjectRoot(string path)
    {
        return FindAncestor(path, dir => File.Exists(Path.Combine(dir, BonsaiConfig.EnvironmentFolder, BonsaiConfig.FileName)));
    }

    /// <summary>Nearest ancestor (inclusive) containing a <c>.git</c> directory or file, or null.</summary>
    public static string? FindGitRoot(string path)
    {
        return FindAncestor(path, dir => Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")));
    }

    static string? FindAncestor(string path, Func<string, bool> predicate)
    {
        var directory = Directory.Exists(path) ? Path.GetFullPath(path) : Path.GetDirectoryName(Path.GetFullPath(path));
        while (directory != null)
        {
            if (predicate(directory))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        return null;
    }
}
