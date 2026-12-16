namespace BonsaiMcp.Tests;

/// <summary>
/// A test that reads the real packages of an installed Bonsai environment. The environment is the
/// project folder named by the <c>BONSAI_MCP_TEST_PROJECT</c> environment variable. The assertions
/// expect an environment restored from the package set in <c>Fixtures/project/.bonsai/Bonsai.config</c>.
/// Skipped where the variable is not set or names a folder without a Bonsai.config, so the suite
/// still runs elsewhere.
/// </summary>
public sealed class InstalledProjectFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "BONSAI_MCP_TEST_PROJECT";

    /// <summary>The project folder named by the environment variable, or null when it is not set or is blank.</summary>
    public static string? ProjectRoot
    {
        get
        {
            var value = Environment.GetEnvironmentVariable(EnvironmentVariable);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }

    public InstalledProjectFactAttribute()
    {
        // The message names the variable but never its value, because test output can be public.
        var root = ProjectRoot;
        if (root is null || !File.Exists(Path.Combine(root, ".bonsai", "Bonsai.config")))
        {
            Skip = $"Set {EnvironmentVariable} to a Bonsai project folder with installed packages to run this test.";
        }
    }
}
