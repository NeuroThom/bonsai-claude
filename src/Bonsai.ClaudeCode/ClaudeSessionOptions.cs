using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Builds the command line the panel starts Claude Code with, so the session carries the
    /// Bonsai tools and the Bonsai primer and nothing else.
    /// </summary>
    /// <remarks>
    /// A Claude Code session started the ordinary way loads everything the user has set up for
    /// general work: every tool server synced from their account, the instructions those servers
    /// come with, and the tool schemas of each one. None of that is useful inside a workflow
    /// editor, and all of it is paid for in tokens on every request. The panel therefore starts
    /// its session with a tool server configuration of its own and keeps Claude Code from reading
    /// any other, and appends the Bonsai primer to the system prompt so the session starts
    /// knowing how a workflow file is shaped. Set the <c>BONSAI_CLAUDE_FULL_ENVIRONMENT</c>
    /// environment variable to get the ordinary session back.
    /// </remarks>
    static class ClaudeSessionOptions
    {
        /// <summary>
        /// The environment variable which turns the focused session off, so the panel starts
        /// Claude Code the way a terminal would.
        /// </summary>
        public const string FullEnvironmentVariable = "BONSAI_CLAUDE_FULL_ENVIRONMENT";

        /// <summary>The arguments the panel has always passed, and still passes.</summary>
        public const string IdeArgument = "--ide";

        const string PrimerResource = "Bonsai.ClaudeCode.bonsai-primer.md";
        const string SessionFolderName = "Session";
        const string McpConfigFileName = "mcp.json";
        const string PrimerFileName = "bonsai-primer.md";

        static string primer;

        /// <summary>
        /// Gets the Bonsai primer, which is the same file the knowledge assembly embeds and the
        /// <c>getBonsaiKnowledge</c> tool returns, linked into this assembly so the two cannot
        /// drift apart.
        /// </summary>
        public static string Primer
        {
            get
            {
                if (primer == null)
                {
                    primer = ReadPrimer();
                }

                return primer;
            }
        }

        /// <summary>
        /// Returns whether the value of <see cref="FullEnvironmentVariable"/> asks for the
        /// ordinary session. Anything but an empty value, a zero or a no turns the focusing off,
        /// so a user who sets the variable at all gets what they asked for.
        /// </summary>
        /// <param name="value">The value of the environment variable, which may be null.</param>
        public static bool IsFullEnvironment(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            value = value.Trim();
            return !string.Equals(value, "0", StringComparison.Ordinal)
                && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(value, "no", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Builds the command line for a session started in the specified folder, writing the
        /// tool server configuration and the primer the command line points at. A failure to
        /// write either file leaves the ordinary command line, because a session which starts
        /// without the primer is better than a panel which does not start.
        /// </summary>
        /// <param name="workingDirectory">The folder the session starts in.</param>
        public static string BuildArguments(string workingDirectory)
        {
            if (IsFullEnvironment(Environment.GetEnvironmentVariable(FullEnvironmentVariable)))
            {
                return IdeArgument;
            }

            try
            {
                var folder = SessionFolder();
                Directory.CreateDirectory(folder);
                var mcpConfig = Path.Combine(folder, McpConfigFileName);
                File.WriteAllText(
                    mcpConfig,
                    BonsaiMcpRegistration.BuildConfiguration(BonsaiMcpRegistration.Find(workingDirectory)),
                    new UTF8Encoding(false));
                var primerPath = Path.Combine(folder, PrimerFileName);
                File.WriteAllText(primerPath, Primer, new UTF8Encoding(false));
                return BuildArguments(mcpConfig, primerPath);
            }
            catch (IOException ex)
            {
                Trace.TraceError("{0}", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                Trace.TraceError("{0}", ex);
            }

            return IdeArgument;
        }

        /// <summary>
        /// Builds the command line from the paths of the two files it points at.
        /// </summary>
        /// <param name="mcpConfigPath">The tool server configuration to load.</param>
        /// <param name="primerPath">The file holding the text appended to the system prompt.</param>
        public static string BuildArguments(string mcpConfigPath, string primerPath)
        {
            var arguments = new StringBuilder(IdeArgument);
            arguments.Append(" --mcp-config ").Append(Quote(mcpConfigPath));
            arguments.Append(" --strict-mcp-config");
            arguments.Append(" --append-system-prompt-file ").Append(Quote(primerPath));
            return arguments.ToString();
        }

        /// <summary>
        /// The folder the session files are written to, one per editor process so two editors
        /// never overwrite each other's files while their sessions are starting.
        /// </summary>
        static string SessionFolder()
        {
            using (var process = Process.GetCurrentProcess())
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Bonsai.ClaudeCode",
                    SessionFolderName,
                    process.Id.ToString(CultureInfo.InvariantCulture));
            }
        }

        static string Quote(string path)
        {
            return "\"" + path + "\"";
        }

        static string ReadPrimer()
        {
            var assembly = typeof(ClaudeSessionOptions).Assembly;
            using (var stream = assembly.GetManifestResourceStream(PrimerResource))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("missing embedded resource " + PrimerResource);
                }

                using (var reader = new StreamReader(stream))
                {
                    return reader.ReadToEnd().Trim();
                }
            }
        }
    }
}
