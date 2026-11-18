using System.Xml.Linq;

namespace BonsaiMcp.Editors;

/// <summary>An entry of the editor's recently used files list.</summary>
public sealed record RecentFile(DateTimeOffset Timestamp, string Path);

/// <summary>
/// Reads <c>Bonsai.exe.settings</c>, the editor's settings file kept next to <c>Bonsai.exe</c>, to
/// recover a workflow path from its file name when the process's current directory cannot be read.
/// The editor adds a file to this list whenever it opens or saves it.
/// </summary>
public static class RecentFilesFallback
{
    public const string SettingsFileName = "Bonsai.exe.settings";

    /// <summary>The settings file for an editor executable, or for the global install when the executable is unknown.</summary>
    public static string SettingsPathFor(string? bonsaiExe)
    {
        var directory = bonsaiExe != null
            ? System.IO.Path.GetDirectoryName(bonsaiExe)
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bonsai");
        return System.IO.Path.Combine(directory ?? "", SettingsFileName);
    }

    /// <summary>Recently used files, most recent first; empty when the file is missing or unreadable.</summary>
    public static IReadOnlyList<RecentFile> Read(string settingsPath)
    {
        if (!File.Exists(settingsPath))
        {
            return [];
        }

        try
        {
            var document = XDocument.Load(settingsPath);
            return document.Root?.Element("RecentlyUsedFiles")?.Elements("RecentlyUsedFile")
                .Select(e => new RecentFile(
                    DateTimeOffset.TryParse((string?)e.Element("Timestamp"), out var stamp) ? stamp : DateTimeOffset.MinValue,
                    (string?)e.Element("Name") ?? ""))
                .Where(f => f.Path.Length > 0)
                .OrderByDescending(f => f.Timestamp)
                .ToList() ?? [];
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The most recent existing entry with the given file name, preferring one in <paramref name="directory"/>
    /// when known; null when there is none.
    /// </summary>
    public static string? FindByFileName(string settingsPath, string fileName, string? directory = null)
    {
        var candidates = Read(settingsPath)
            .Where(f => string.Equals(System.IO.Path.GetFileName(f.Path), fileName, StringComparison.OrdinalIgnoreCase))
            .Where(f => File.Exists(f.Path))
            .ToList();
        if (directory != null)
        {
            var inDirectory = candidates.FirstOrDefault(f => string.Equals(
                System.IO.Path.GetDirectoryName(f.Path)?.TrimEnd(System.IO.Path.DirectorySeparatorChar),
                directory.TrimEnd(System.IO.Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase));
            if (inDirectory != null)
            {
                return inDirectory.Path;
            }
        }

        return candidates.FirstOrDefault()?.Path;
    }
}
