using BonsaiMcp.Workflow;

namespace BonsaiMcp.Cli.Hosting;

/// <summary>Prints the outline (or the raw XML) of a workflow file.</summary>
static class OutlineCommand
{
    public static int Run(string[] args)
    {
        string? file = null;
        var options = new OutlineOptions();
        var xml = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--xml": xml = true; break;
                case "--no-includes": options = options with { ResolveIncludes = false }; break;
                case "--no-props": options = options with { IncludeProperties = false }; break;
                case "--depth" when i + 1 < args.Length && int.TryParse(args[i + 1], out var depth):
                    options = options with { MaxDepth = depth };
                    i++;
                    break;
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
            throw new ArgumentException("usage: bonsai-mcp outline <file.bonsai> [--xml] [--no-includes] [--no-props] [--depth n]");
        }

        if (xml)
        {
            Console.Write(File.ReadAllText(file));
            return 0;
        }

        var document = WorkflowDocument.Load(file);
        Console.Write(WorkflowOutline.Write(document, options));
        return 0;
    }
}
