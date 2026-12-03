using System;
using System.IO;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Decides the folder the panel starts Claude Code in. That is the folder of the open
    /// workflow, which the editor keeps as its current directory, except when the editor has no
    /// workflow folder yet.
    /// </summary>
    /// <remarks>
    /// An editor started on no workflow treats its own folder as restricted and moves to My
    /// Documents. A session started there finds no <c>.bonsai\Bonsai.config</c>, so the Bonsai
    /// tools have no operator catalogue to offer. When the running editor lives in the
    /// <c>.bonsai</c> folder of an environment, the folder above it is that environment's root,
    /// which is where a workflow saved from the editor belongs, so the session starts there.
    /// </remarks>
    static class SessionDirectory
    {
        const string EnvironmentFolderName = ".bonsai";
        const string ConfigFileName = "Bonsai.config";

        /// <summary>
        /// Returns the folder the next session starts in, for the editor this plugin runs in.
        /// </summary>
        public static string Resolve()
        {
            return Resolve(
                Environment.CurrentDirectory,
                AppDomain.CurrentDomain.BaseDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                HasProjectConfig);
        }

        /// <summary>
        /// Returns the folder a session starts in.
        /// </summary>
        /// <param name="currentDirectory">The current directory of the editor.</param>
        /// <param name="editorFolder">The folder holding the running editor executable.</param>
        /// <param name="documentsFolder">
        /// The My Documents folder, which the editor falls back to when its own folder is restricted.
        /// </param>
        /// <param name="hasProjectConfig">
        /// Reads whether a <c>.bonsai\Bonsai.config</c> exists at or above a folder.
        /// </param>
        /// <returns>
        /// The root of the editor environment when the editor has no workflow folder yet and
        /// runs from a <c>.bonsai</c> folder; otherwise <paramref name="currentDirectory"/>.
        /// </returns>
        internal static string Resolve(
            string currentDirectory,
            string editorFolder,
            string documentsFolder,
            Func<string, bool> hasProjectConfig)
        {
            if (string.IsNullOrEmpty(currentDirectory) || string.IsNullOrEmpty(editorFolder))
            {
                return currentDirectory;
            }

            var current = Normalize(currentDirectory);
            var editor = Normalize(editorFolder);
            var inEditorFolder = SamePath(current, editor);
            var inDocuments = !string.IsNullOrEmpty(documentsFolder) && SamePath(current, Normalize(documentsFolder));

            // The editor folder is never a workflow folder, even though the environment
            // configuration sits right beside the executable. My Documents is one only when it
            // belongs to an environment of its own.
            if (!inEditorFolder && !(inDocuments && !hasProjectConfig(current)))
            {
                return currentDirectory;
            }

            if (!string.Equals(Path.GetFileName(editor), EnvironmentFolderName, StringComparison.OrdinalIgnoreCase))
            {
                return currentDirectory;
            }

            var environmentRoot = Path.GetDirectoryName(editor);
            return string.IsNullOrEmpty(environmentRoot) ? currentDirectory : environmentRoot;
        }

        /// <summary>
        /// Returns whether a <c>.bonsai\Bonsai.config</c> exists in the specified folder or in
        /// one of its ancestors, which is how the Bonsai tools find the project of a folder.
        /// </summary>
        /// <param name="directory">The folder to start from.</param>
        internal static bool HasProjectConfig(string directory)
        {
            try
            {
                var current = new DirectoryInfo(directory);
                while (current != null)
                {
                    if (File.Exists(Path.Combine(current.FullName, EnvironmentFolderName, ConfigFileName)))
                    {
                        return true;
                    }

                    current = current.Parent;
                }
            }
            catch (ArgumentException)
            {
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return false;
        }

        internal static string Normalize(string path)
        {
            try
            {
                path = Path.GetFullPath(path);
            }
            catch (ArgumentException)
            {
            }
            catch (NotSupportedException)
            {
            }

            // A drive root keeps its separator, because C: alone means the current folder of C.
            var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return trimmed.EndsWith(":", StringComparison.Ordinal) ? path : trimmed;
        }

        internal static bool SamePath(string first, string second)
        {
            return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }
    }
}
