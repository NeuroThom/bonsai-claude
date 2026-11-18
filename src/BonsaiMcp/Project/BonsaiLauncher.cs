using System.Diagnostics;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Project;

/// <summary>The outcome of <see cref="BonsaiLauncher.Open"/>.</summary>
/// <param name="Success">False only when no Bonsai.exe could be found or started.</param>
/// <param name="Action"><c>focused</c> when an editor already had the file, else <c>launched</c>.</param>
/// <param name="Pid">The focused editor's pid, or the pid of the newly launched bootstrapper.</param>
/// <param name="BonsaiExe">The executable used or found.</param>
/// <param name="Message">What went wrong, when <paramref name="Success"/> is false.</param>
public sealed record LaunchResult(bool Success, string? Action, int? Pid, string? BonsaiExe, string? Message = null);

/// <summary>
/// Opens a workflow in the Bonsai editor: focuses the editor that already has it open, or launches
/// the project's own environment (never a second instance for the same file).
/// </summary>
public static class BonsaiLauncher
{
    public const string ExeEnvironmentVariable = "BONSAI_EXE";

    /// <summary>
    /// The Bonsai.exe for a workflow: the explicit override (argument, then BONSAI_EXE), the project
    /// environment's own <c>.bonsai\Bonsai.exe</c> walking up from the file, then the global install.
    /// A project with a <c>Bonsai.config</c> but no local exe uses the global exe, which picks the
    /// local environment up from the working directory.
    /// </summary>
    public static string? LocateBonsaiExe(string workflowPath, string? overrideExe = null)
    {
        overrideExe ??= Environment.GetEnvironmentVariable(ExeEnvironmentVariable);
        if (!string.IsNullOrEmpty(overrideExe))
        {
            return File.Exists(overrideExe) ? Path.GetFullPath(overrideExe) : null;
        }

        for (var directory = Path.GetDirectoryName(Path.GetFullPath(workflowPath));
            directory != null;
            directory = Path.GetDirectoryName(directory))
        {
            var environment = Path.Combine(directory, BonsaiConfig.EnvironmentFolder);
            var localExe = Path.Combine(environment, "Bonsai.exe");
            if (File.Exists(localExe))
            {
                return localExe;
            }

            if (File.Exists(Path.Combine(environment, BonsaiConfig.FileName)))
            {
                break; // an environment without its own exe: the global exe bootstraps it
            }
        }

        var globalExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bonsai", "Bonsai.exe");
        return File.Exists(globalExe) ? globalExe : null;
    }

    /// <summary>Focuses the editor that has <paramref name="filePath"/> open, or launches one.</summary>
    public static LaunchResult Open(
        string filePath,
        IReadOnlyList<EditorInfo> editors,
        bool makeFrontmost = true,
        string? overrideExe = null)
    {
        filePath = Path.GetFullPath(filePath);
        if (!File.Exists(filePath))
        {
            return new LaunchResult(false, null, null, null, $"workflow not found: {filePath}");
        }

        var open = editors.FirstOrDefault(e =>
            string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (open != null)
        {
            if (makeFrontmost)
            {
                WindowActivator.Focus(open.WindowHandle);
            }

            return new LaunchResult(true, "focused", open.Pid, open.BonsaiExe);
        }

        var exe = LocateBonsaiExe(filePath, overrideExe);
        if (exe == null)
        {
            return new LaunchResult(false, null, null, null,
                "no Bonsai.exe found: no .bonsai environment above the workflow, no global install, "
                + "and no --bonsai-exe/BONSAI_EXE override");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Path.GetDirectoryName(filePath)!,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add(filePath);
            using var process = Process.Start(startInfo);
            return process == null
                ? new LaunchResult(false, null, null, exe, "Bonsai.exe did not start")
                : new LaunchResult(true, "launched", process.Id, exe);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new LaunchResult(false, null, null, exe, $"failed to start {exe}: {ex.Message}");
        }
    }
}
