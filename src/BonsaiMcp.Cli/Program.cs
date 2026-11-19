using BonsaiMcp.Cli.Hosting;

namespace BonsaiMcp.Cli;

static class Program
{
    const string Usage = """
        bonsai-mcp: Claude Code integration for the Bonsai editor

        usage: bonsai-mcp <command> [options]

        commands
          serve            run the IDE bridge daemon (lock file + WebSocket) for Claude Code auto-detection
          stdio            run the MCP tool server over stdio (what `claude mcp add` spawns)
          list             list running Bonsai editors and their open workflows (--json, --watch, --windows)
          outline <file>   print the outline of a .bonsai workflow
          scan <dir>       print the operator catalogue for a Bonsai project directory
          open <file>      open or focus a workflow in the Bonsai editor
          doctor           report the environment: lock directory, port, Bonsai.exe, editors
          deploy-plugin <dir>
                           copy the editor plugin assemblies into a project's Extensions folder

        options
          --port <n>        IDE bridge port (default 35701, env BONSAI_MCP_PORT)
          --workspace <dir> extra workspace folder for the IDE lock (serve, repeatable)
          --source <dir>    plugin build output to deploy (deploy-plugin, default from the checkout)
          --verbose         log protocol traffic to stderr (serve, stdio)
          --help            show this message
        """;

    static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        var command = args[0];
        var rest = args.Skip(1).ToArray();
        try
        {
            return command switch
            {
                "doctor" => await DoctorCommand.RunAsync(rest),
                "outline" => OutlineCommand.Run(rest),
                "scan" => ScanCommand.Run(rest),
                "list" => await ListCommand.RunAsync(rest),
                "stdio" => await StdioCommand.RunAsync(rest),
                "serve" => await ServeCommand.RunAsync(rest),
                "open" => OpenCommand.Run(rest),
                "deploy-plugin" => DeployPluginCommand.Run(rest),
                _ => Unknown(command),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"bonsai-mcp {command}: {ex.Message}");
            return 2;
        }
    }

    static int Unknown(string command)
    {
        Console.Error.WriteLine($"bonsai-mcp: unknown command '{command}'");
        Console.Error.WriteLine(Usage);
        return 1;
    }
}
