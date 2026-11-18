namespace BonsaiMcp.Cli.Hosting;

/// <summary>
/// Runtime settings resolved from command line arguments, then environment variables, then defaults.
/// </summary>
sealed class Settings
{
    public const int DefaultPort = 35701;

    public int Port { get; init; } = DefaultPort;

    /// <summary>Directory Claude Code scans for IDE lock files.</summary>
    public string LockDirectory { get; init; } = DefaultLockDirectory();

    public static Settings Parse(string[] args)
    {
        var port = DefaultPort;
        if (int.TryParse(Environment.GetEnvironmentVariable("BONSAI_MCP_PORT"), out var envPort))
        {
            port = envPort;
        }

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--port" && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], out port) || port is < 1 or > 65535)
                {
                    throw new ArgumentException($"invalid port '{args[i]}'");
                }
            }
        }

        return new Settings { Port = port };
    }

    static string DefaultLockDirectory()
    {
        var configDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (string.IsNullOrEmpty(configDir))
        {
            configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        }

        return Path.Combine(configDir, "ide");
    }
}
