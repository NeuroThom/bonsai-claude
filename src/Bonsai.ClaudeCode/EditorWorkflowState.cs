using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Represents an immutable snapshot of the workflow open in the editor, as observed from
    /// the editor window title and the working directory of the editor process.
    /// </summary>
    sealed class EditorWorkflowState
    {
        const string ProductName = "Bonsai";

        // The editor builds its title as "<file>.bonsai[*][ (Running)] - Bonsai[ [Dev]]", or
        // "Bonsai[*][ (Running)][ [Dev]]" for an untitled workflow (EditorForm.UpdateTitle).
        static readonly Regex TitleGrammar = new Regex(
            @"^(?<name>.+?)(?<dirty>\*)?(?<running> \(Running\))?(?<suffix> - Bonsai)?(?: \[(?<kind>[^\]]+)\])?$",
            RegexOptions.CultureInvariant);

        EditorWorkflowState(string directory, string fileName, bool isDirty, bool isRunning, string sessionDirectory)
        {
            Directory = directory;
            FileName = fileName;
            FilePath = fileName != null ? Path.Combine(directory, fileName) : null;
            IsDirty = isDirty;
            IsRunning = isRunning;

            var folders = new List<string> { directory };
            var gitRoot = FindGitRoot(directory);
            if (gitRoot != null && !string.Equals(gitRoot, directory, StringComparison.OrdinalIgnoreCase))
            {
                folders.Add(gitRoot);
            }

            // The panel session can start somewhere other than the workflow folder, and Claude
            // Code connects only to an IDE whose workspace holds the folder it runs in.
            if (!string.IsNullOrEmpty(sessionDirectory) &&
                !folders.Exists(folder => string.Equals(folder, sessionDirectory, StringComparison.OrdinalIgnoreCase)))
            {
                folders.Add(sessionDirectory);
            }

            WorkspaceFolders = folders.AsReadOnly();
        }

        /// <summary>
        /// Gets the workflow base directory, which is the working directory of the editor.
        /// </summary>
        public string Directory { get; }

        /// <summary>
        /// Gets the file name of the open workflow, or <see langword="null"/> if the
        /// workflow is untitled.
        /// </summary>
        public string FileName { get; }

        /// <summary>
        /// Gets the full path of the open workflow, or <see langword="null"/> if the
        /// workflow is untitled.
        /// </summary>
        public string FilePath { get; }

        /// <summary>
        /// Gets a value indicating whether the workflow has unsaved changes.
        /// </summary>
        public bool IsDirty { get; }

        /// <summary>
        /// Gets a value indicating whether the workflow is running.
        /// </summary>
        public bool IsRunning { get; }

        /// <summary>
        /// Gets the workspace folders advertised to Claude Code: the workflow base directory
        /// followed by the nearest ancestor repository root, if any.
        /// </summary>
        public IReadOnlyList<string> WorkspaceFolders { get; }

        /// <summary>
        /// Creates a snapshot from the editor window title and the editor working directory.
        /// </summary>
        /// <param name="title">The text of the editor main window.</param>
        /// <param name="directory">The working directory of the editor process.</param>
        /// <returns>The snapshot of the open workflow.</returns>
        public static EditorWorkflowState FromTitle(string title, string directory)
        {
            return FromTitle(title, directory, null);
        }

        /// <summary>
        /// Creates a snapshot from the editor window title and the editor working directory,
        /// advertising the folder the panel session runs in as a workspace folder as well.
        /// </summary>
        /// <param name="title">The text of the editor main window.</param>
        /// <param name="directory">The working directory of the editor process.</param>
        /// <param name="sessionDirectory">
        /// The folder the panel starts Claude Code in, or <see langword="null"/> to advertise the
        /// workflow folder alone.
        /// </param>
        /// <returns>The snapshot of the open workflow.</returns>
        public static EditorWorkflowState FromTitle(string title, string directory, string sessionDirectory)
        {
            var match = TitleGrammar.Match(title ?? string.Empty);
            if (!match.Success)
            {
                return new EditorWorkflowState(directory, null, false, false, sessionDirectory);
            }

            var name = match.Groups["name"].Value;
            var isDirty = match.Groups["dirty"].Success;
            var isRunning = match.Groups["running"].Success;
            var hasFile = match.Groups["suffix"].Success && name != ProductName;
            return new EditorWorkflowState(directory, hasFile ? name : null, isDirty, isRunning, sessionDirectory);
        }

        /// <summary>
        /// Determines whether two snapshots advertise the same workspace folders.
        /// </summary>
        public bool HasSameWorkspaceFolders(EditorWorkflowState other)
        {
            if (other == null || other.WorkspaceFolders.Count != WorkspaceFolders.Count)
            {
                return false;
            }

            for (int i = 0; i < WorkspaceFolders.Count; i++)
            {
                if (!string.Equals(WorkspaceFolders[i], other.WorkspaceFolders[i], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        static string FindGitRoot(string directory)
        {
            var current = string.IsNullOrEmpty(directory) ? null : new DirectoryInfo(directory);
            while (current != null)
            {
                // A worktree or submodule has a .git file pointing at the repository instead of a folder.
                var gitPath = Path.Combine(current.FullName, ".git");
                if (System.IO.Directory.Exists(gitPath) || File.Exists(gitPath))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }

            return null;
        }
    }
}
