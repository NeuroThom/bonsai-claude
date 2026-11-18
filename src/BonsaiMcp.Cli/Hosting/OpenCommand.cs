using BonsaiMcp.Editors;
using BonsaiMcp.Project;

namespace BonsaiMcp.Cli.Hosting;

/// <summary>Opens or focuses a workflow in the Bonsai editor from the command line.</summary>
static class OpenCommand
{
    public static int Run(string[] args)
    {
        string? file = null;
        string? bonsaiExe = null;
        var makeFrontmost = true;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--no-focus": makeFrontmost = false; break;
                case "--bonsai-exe" when i + 1 < args.Length: bonsaiExe = args[++i]; break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"unknown option '{args[i]}'");
                    }

                    file = args[i];
                    break;
            }
        }

        if (file == null)
        {
            throw new ArgumentException("usage: bonsai-mcp open <file.bonsai> [--no-focus] [--bonsai-exe <path>]");
        }

        var result = BonsaiLauncher.Open(file, EditorDetector.Snapshot(), makeFrontmost, bonsaiExe);
        if (!result.Success)
        {
            Console.Error.WriteLine($"bonsai-mcp open: {result.Message}");
            return 1;
        }

        Console.WriteLine($"{result.Action} pid {result.Pid} ({result.BonsaiExe})");
        return 0;
    }
}
