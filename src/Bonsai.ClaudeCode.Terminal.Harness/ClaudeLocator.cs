using System;
using System.IO;
using System.Linq;

namespace Bonsai.ClaudeCode.Terminal.Harness
{
    /// <summary>
    /// Finds the Claude Code command line executable: an explicit CLAUDE_EXE override,
    /// then the PATH, then the binary bundled with the VS Code extension. Duplicated from
    /// Bonsai.ClaudeCode so the harness has no dependency on the editor plugin.
    /// </summary>
    static class ClaudeLocator
    {
        public const string ExeEnvironmentVariable = "CLAUDE_EXE";

        public static string FindClaude()
        {
            var overridePath = Environment.GetEnvironmentVariable(ExeEnvironmentVariable);
            if (!string.IsNullOrEmpty(overridePath) && File.Exists(overridePath))
            {
                return overridePath;
            }

            var searchPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var directory in searchPath.Split(Path.PathSeparator))
            {
                if (directory.Length == 0) continue;
                try
                {
                    var candidate = Path.Combine(directory, "claude.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                }
            }

            var extensions = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".vscode", "extensions");
            if (Directory.Exists(extensions))
            {
                return Directory.GetDirectories(extensions, "anthropic.claude-code-*-win32-x64")
                    .OrderByDescending(Directory.GetLastWriteTimeUtc)
                    .Select(directory => Path.Combine(directory, "resources", "native-binary", "claude.exe"))
                    .FirstOrDefault(File.Exists);
            }

            return null;
        }
    }
}
