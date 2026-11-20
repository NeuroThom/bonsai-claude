using System;
using System.IO;
using System.Text.Json.Nodes;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Finds the definition of the Bonsai tool server among the Claude Code configuration files,
    /// so the panel can hand its session that one server and leave every other server behind.
    /// </summary>
    /// <remarks>
    /// The definition is copied rather than named, because the panel starts the session with
    /// <c>--strict-mcp-config</c> and Claude Code then reads no configuration of its own. The
    /// search follows the Claude Code scopes, closest first: the project entry of the user
    /// configuration, then the project file beside the workflow, then the user configuration.
    /// </remarks>
    static class BonsaiMcpRegistration
    {
        /// <summary>
        /// The name the tool server is registered under, which is the name
        /// <c>claude mcp add bonsai</c> gives it and the name the tools are prefixed with.
        /// </summary>
        public const string ServerName = "bonsai";

        const string ServersProperty = "mcpServers";
        const string ProjectsProperty = "projects";
        const string UserConfigFileName = ".claude.json";
        const string ProjectConfigFileName = ".mcp.json";

        /// <summary>
        /// Reads the configuration files and returns the definition of the Bonsai tool server,
        /// or <see langword="null"/> if it is registered nowhere.
        /// </summary>
        /// <param name="workingDirectory">The folder the session starts in.</param>
        public static JsonNode Find(string workingDirectory)
        {
            var userConfig = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UserConfigFileName);
            var projectConfig = workingDirectory == null
                ? null
                : Path.Combine(workingDirectory, ProjectConfigFileName);
            return Find(ReadFile(userConfig), ReadFile(projectConfig), workingDirectory);
        }

        /// <summary>
        /// Returns the definition of the Bonsai tool server given the text of the two
        /// configuration files, or <see langword="null"/> if neither registers it. Malformed
        /// configuration is treated as no registration, because a session without the Bonsai
        /// tools is better than no session at all.
        /// </summary>
        /// <param name="userConfig">The contents of the user configuration file, or null.</param>
        /// <param name="projectConfig">The contents of the project configuration file, or null.</param>
        /// <param name="workingDirectory">The folder the session starts in.</param>
        public static JsonNode Find(string userConfig, string projectConfig, string workingDirectory)
        {
            var user = Parse(userConfig);
            return ServerFrom(ProjectEntry(user, workingDirectory))
                ?? ServerFrom(Parse(projectConfig))
                ?? ServerFrom(user);
        }

        /// <summary>
        /// Builds the configuration document the session is started with: the Bonsai tool server
        /// alone, or no server at all when it is registered nowhere.
        /// </summary>
        /// <param name="server">The server definition, or <see langword="null"/>.</param>
        public static string BuildConfiguration(JsonNode server)
        {
            var servers = new JsonObject();
            if (server != null)
            {
                servers[ServerName] = server;
            }

            var document = new JsonObject();
            document[ServersProperty] = servers;
            return document.ToJsonString();
        }

        /// <summary>
        /// Reads the <c>mcpServers</c> entry of the folder the session starts in, which is where
        /// a server added with the local scope is kept.
        /// </summary>
        static JsonObject ProjectEntry(JsonObject config, string workingDirectory)
        {
            if (config == null || string.IsNullOrEmpty(workingDirectory))
            {
                return null;
            }

            var projects = config[ProjectsProperty] as JsonObject;
            if (projects == null)
            {
                return null;
            }

            // Claude Code keys these entries by the folder as it was first seen, which is
            // sometimes written with forward slashes and sometimes with a lower case drive
            // letter, so the comparison is on a normalized form rather than on the text.
            var wanted = NormalizePath(workingDirectory);
            foreach (var project in projects)
            {
                if (string.Equals(NormalizePath(project.Key), wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return project.Value as JsonObject;
                }
            }

            return null;
        }

        static string NormalizePath(string path)
        {
            return path.Replace('/', '\\').TrimEnd('\\');
        }

        static JsonNode ServerFrom(JsonObject config)
        {
            var servers = config == null ? null : config[ServersProperty] as JsonObject;
            if (servers == null)
            {
                return null;
            }

            JsonNode server;
            if (!servers.TryGetPropertyValue(ServerName, out server) || server == null)
            {
                return null;
            }

            // The node still belongs to the document it was read from, and a node can have only
            // one parent, so it is detached before it goes into the configuration we write.
            return JsonNode.Parse(server.ToJsonString());
        }

        static JsonObject Parse(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            try
            {
                return JsonNode.Parse(text) as JsonObject;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }

        static string ReadFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
