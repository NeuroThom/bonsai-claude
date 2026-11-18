using System.ComponentModel;
using System.Diagnostics;
using BonsaiMcp.Project;

namespace BonsaiMcp.Editors;

/// <summary>
/// Takes a snapshot of the running Bonsai editors. The editor UI is a child process that the
/// bootstrapper launches with <c>--@pipe &lt;guid&gt;</c> and the workflow directory as working
/// directory; the parent bootstrapper, package manager, gallery and export runs are not editors.
/// </summary>
public static class EditorDetector
{
    public const string ProcessName = "Bonsai";
    public const string PipeCommand = "--@pipe";

    static readonly string[] NonEditorCommands =
    [
        "--package-manager", "--gallery", "--export-package", "--export-image", "--no-editor",
    ];

    /// <summary>True when a Bonsai command line belongs to an editor UI child process.</summary>
    public static bool IsEditorCommandLine(IReadOnlyList<string> arguments)
    {
        var hasPipe = false;
        foreach (var argument in arguments)
        {
            if (argument == PipeCommand)
            {
                hasPipe = true;
            }
            else if (Array.Exists(NonEditorCommands, c => argument == c || argument.StartsWith(c + ":", StringComparison.Ordinal)))
            {
                return false;
            }
        }

        return hasPipe;
    }

    /// <summary>All running editors, oldest first. <see cref="EditorInfo.IsActive"/> reflects the foreground window now.</summary>
    public static IReadOnlyList<EditorInfo> Snapshot()
    {
        var foregroundPid = WindowEnumerator.GetForegroundProcessId();
        var editors = new List<EditorInfo>();
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                var editor = Inspect(process, foregroundPid);
                if (editor != null)
                {
                    editors.Add(editor);
                }
            }
        }

        return editors.OrderBy(e => e.StartTime).ThenBy(e => e.Pid).ToList();
    }

    static EditorInfo? Inspect(Process process, int foregroundPid)
    {
        var parameters = ProcessInspector.TryRead(process.Id);
        if (parameters != null && !IsEditorCommandLine(parameters.Arguments))
        {
            return null;
        }

        // Without the command line (32-bit editor, access denied) the title grammar is the only filter.
        var found = WindowEnumerator.FindEditorWindow(process.Id);
        if (found == null)
        {
            return null;
        }

        var (window, title) = found.Value;
        var bonsaiExe = parameters?.Arguments.Count > 0 ? FullPathOrNull(parameters.Arguments[0]) : null;
        bonsaiExe ??= MainModuleOrNull(process);

        var directory = parameters?.CurrentDirectory;
        var filePath = title.FileName == null ? null : ResolveFilePath(title.FileName, directory, parameters, bonsaiExe);
        directory ??= filePath != null ? Path.GetDirectoryName(filePath) : null;

        var anchor = filePath ?? directory;
        var projectRoot = anchor != null ? ProjectLocator.FindProjectRoot(anchor) : null;
        var gitRoot = anchor != null ? ProjectLocator.FindGitRoot(anchor) : null;

        return new EditorInfo
        {
            Pid = process.Id,
            StartTime = StartTimeOrMin(process),
            WindowHandle = window.Handle,
            Title = window.Title,
            FileName = title.FileName,
            FilePath = filePath,
            Directory = directory,
            IsDirty = title.IsDirty,
            IsRunning = title.IsRunning,
            IsActive = process.Id == foregroundPid,
            ProjectRoot = projectRoot,
            BonsaiConfig = projectRoot != null
                ? Path.Combine(projectRoot, BonsaiMcp.Project.BonsaiConfig.EnvironmentFolder, BonsaiMcp.Project.BonsaiConfig.FileName)
                : null,
            GitRoot = gitRoot,
            BonsaiExe = bonsaiExe,
            BuildKind = title.BuildKind,
        };
    }

    /// <summary>
    /// Working directory plus title file name is the normal case. Otherwise the <c>.bonsai</c> argument
    /// on the command line (relaunch after a directory change) and finally the recently used files list.
    /// </summary>
    static string? ResolveFilePath(string fileName, string? directory, ProcessParameters? parameters, string? bonsaiExe)
    {
        if (directory != null)
        {
            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var argument = parameters?.Arguments.Skip(1)
            .FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)
                && string.Equals(Path.GetFileName(a), fileName, StringComparison.OrdinalIgnoreCase));
        if (argument != null)
        {
            var candidate = directory != null && !Path.IsPathRooted(argument) ? Path.Combine(directory, argument) : argument;
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return RecentFilesFallback.FindByFileName(RecentFilesFallback.SettingsPathFor(bonsaiExe), fileName, directory);
    }

    static string? FullPathOrNull(string path)
    {
        try
        {
            return path.Length > 0 ? Path.GetFullPath(path) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    static string? MainModuleOrNull(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    static DateTime StartTimeOrMin(Process process)
    {
        try
        {
            return process.StartTime;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return DateTime.MinValue;
        }
    }
}
