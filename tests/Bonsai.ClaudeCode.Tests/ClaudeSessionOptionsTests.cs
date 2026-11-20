using System.Text.Json.Nodes;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The command line the panel starts Claude Code with: which tool server configuration it
    /// points at, the primer it appends to the system prompt, and the way out of both.
    /// </summary>
    public class ClaudeSessionOptionsTests
    {
        const string UserConfig = @"{
            ""mcpServers"": {
                ""bonsai"": { ""command"": ""user.exe"", ""args"": [ ""stdio"" ] },
                ""gmail"": { ""command"": ""gmail.exe"" }
            },
            ""projects"": {
                ""c:/work/rig"": {
                    ""mcpServers"": { ""bonsai"": { ""command"": ""local.exe"" } }
                }
            }
        }";

        const string ProjectConfig = @"{
            ""mcpServers"": { ""bonsai"": { ""command"": ""project.exe"" } }
        }";

        static string Command(JsonNode server)
        {
            return server == null ? null : (string)server["command"];
        }

        [Fact]
        public void TheCommandLineLoadsOneConfigurationAndRefusesEveryOther()
        {
            var arguments = ClaudeSessionOptions.BuildArguments(@"C:\tmp\mcp.json", @"C:\tmp\primer.md");

            Assert.Equal(
                "--ide --mcp-config \"C:\\tmp\\mcp.json\" --strict-mcp-config " +
                "--tools \"" + ClaudeSessionOptions.PanelTools + "\" " +
                "--append-system-prompt-file \"C:\\tmp\\primer.md\"",
                arguments);
        }

        [Fact]
        public void TheOptionTakingOneValueComesLast()
        {
            var arguments = ClaudeSessionOptions.BuildArguments(@"C:\tmp\mcp.json", @"C:\tmp\primer.md");

            Assert.EndsWith("--append-system-prompt-file \"C:\\tmp\\primer.md\"", arguments);
        }

        [Fact]
        public void ThePanelKeepsTheToolsOrdinaryWorkNeeds()
        {
            var tools = ClaudeSessionOptions.PanelTools.Split(',');

            Assert.Contains("Bash", tools);
            Assert.Contains("PowerShell", tools);
            Assert.Contains("Read", tools);
            Assert.Contains("Write", tools);
            Assert.Contains("Edit", tools);
            Assert.Contains("Glob", tools);
            Assert.Contains("Grep", tools);
            Assert.Contains("Agent", tools);
            Assert.Contains("Skill", tools);
            Assert.Contains("ToolSearch", tools);
        }

        [Fact]
        public void ThePanelDropsTheToolsAWorkflowEditorHasNoUseFor()
        {
            var tools = ClaudeSessionOptions.PanelTools.Split(',');

            Assert.DoesNotContain("Artifact", tools);
            Assert.DoesNotContain("ArtifactComments", tools);
            Assert.DoesNotContain("ArtifactData", tools);
            Assert.DoesNotContain("Workflow", tools);
            Assert.DoesNotContain("ReportFindings", tools);
            Assert.DoesNotContain("SendFeedback", tools);
            Assert.DoesNotContain("ScheduleWakeup", tools);
            Assert.DoesNotContain("ShareOnboardingGuide", tools);
        }

        [Fact]
        public void TheKeepListIsOneCleanCommaSeparatedLine()
        {
            var tools = ClaudeSessionOptions.PanelTools.Split(',');

            Assert.All(tools, tool => Assert.Equal(tool.Trim(), tool));
            Assert.All(tools, tool => Assert.NotEqual(string.Empty, tool));
            Assert.Equal(tools.Length, new System.Collections.Generic.HashSet<string>(tools).Count);
        }

        [Fact]
        public void TheWayOutRestoresEveryToolAndEveryServer()
        {
            Assert.Equal("--ide", ClaudeSessionOptions.IdeArgument);
        }

        [Fact]
        public void ThePrimerIsTheOneTheKnowledgeBaseShips()
        {
            var primer = ClaudeSessionOptions.Primer;

            Assert.StartsWith("Bonsai primer.", primer);
            Assert.Contains("getBonsaiKnowledge", primer);
            Assert.Contains("xsi:type", primer);
            Assert.Contains("C# 5", primer);
            Assert.Contains("IncludeWorkflow", primer);
        }

        [Fact]
        public void AnEmptyVariableLeavesTheFocusedSessionOn()
        {
            Assert.False(ClaudeSessionOptions.IsFullEnvironment(null));
            Assert.False(ClaudeSessionOptions.IsFullEnvironment(string.Empty));
            Assert.False(ClaudeSessionOptions.IsFullEnvironment("0"));
            Assert.False(ClaudeSessionOptions.IsFullEnvironment("false"));
            Assert.False(ClaudeSessionOptions.IsFullEnvironment("No"));
        }

        [Fact]
        public void AnyOtherValueAsksForTheOrdinarySession()
        {
            Assert.True(ClaudeSessionOptions.IsFullEnvironment("1"));
            Assert.True(ClaudeSessionOptions.IsFullEnvironment("true"));
            Assert.True(ClaudeSessionOptions.IsFullEnvironment(" yes "));
        }

        [Fact]
        public void TheLocalScopeWinsOverTheProjectAndTheUserScope()
        {
            var server = BonsaiMcpRegistration.Find(UserConfig, ProjectConfig, @"C:\work\rig");

            Assert.Equal("local.exe", Command(server));
        }

        [Fact]
        public void TheProjectFolderIsMatchedHoweverItsPathIsWritten()
        {
            Assert.Equal("local.exe", Command(BonsaiMcpRegistration.Find(UserConfig, null, @"C:/Work/Rig")));
            Assert.Equal("local.exe", Command(BonsaiMcpRegistration.Find(UserConfig, null, @"c:\work\rig\")));
        }

        [Fact]
        public void TheProjectScopeWinsOverTheUserScope()
        {
            var server = BonsaiMcpRegistration.Find(UserConfig, ProjectConfig, @"C:\work\other");

            Assert.Equal("project.exe", Command(server));
        }

        [Fact]
        public void TheUserScopeIsUsedWhenNothingIsCloser()
        {
            var server = BonsaiMcpRegistration.Find(UserConfig, null, @"C:\work\other");

            Assert.Equal("user.exe", Command(server));
        }

        [Fact]
        public void MissingAndMalformedConfigurationIsNoRegistration()
        {
            Assert.Null(BonsaiMcpRegistration.Find(null, null, @"C:\work\rig"));
            Assert.Null(BonsaiMcpRegistration.Find("{ not json", "also not json", @"C:\work\rig"));
            Assert.Null(BonsaiMcpRegistration.Find("{}", "{ \"mcpServers\": {} }", @"C:\work\rig"));
        }

        [Fact]
        public void TheConfigurationCarriesTheBonsaiServerAndNoOther()
        {
            var server = BonsaiMcpRegistration.Find(UserConfig, null, @"C:\work\other");

            var document = JsonNode.Parse(BonsaiMcpRegistration.BuildConfiguration(server));

            var servers = (JsonObject)document["mcpServers"];
            Assert.Single(servers);
            Assert.Equal("user.exe", (string)servers["bonsai"]["command"]);
            Assert.Equal("stdio", (string)servers["bonsai"]["args"][0]);
        }

        [Fact]
        public void AnUnregisteredServerStillGivesAValidConfiguration()
        {
            var document = JsonNode.Parse(BonsaiMcpRegistration.BuildConfiguration(null));

            Assert.Empty((JsonObject)document["mcpServers"]);
        }
    }
}
