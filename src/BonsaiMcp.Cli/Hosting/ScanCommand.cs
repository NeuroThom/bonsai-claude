using BonsaiMcp.Catalogue;
using BonsaiMcp.Project;

namespace BonsaiMcp.Cli.Hosting;

/// <summary>Prints the operator catalogue of a Bonsai project.</summary>
static class ScanCommand
{
    public static int Run(string[] args)
    {
        string? target = null;
        string? filter = null, ns = null, category = null, operatorName = null;
        var refresh = false;
        var all = false;
        var showErrors = false;
        var noCache = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--filter" when i + 1 < args.Length: filter = args[++i]; break;
                case "--namespace" when i + 1 < args.Length: ns = args[++i]; break;
                case "--category" when i + 1 < args.Length: category = args[++i]; break;
                case "--operator" when i + 1 < args.Length: operatorName = args[++i]; break;
                case "--refresh": refresh = true; break;
                case "--all": all = true; break;
                case "--no-cache": noCache = true; break;
                case "--errors": showErrors = true; break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"unknown option '{args[i]}'");
                    }

                    target = args[i];
                    break;
            }
        }

        target ??= Environment.CurrentDirectory;
        var config = BonsaiConfig.Find(target)
            ?? throw new FileNotFoundException($"no .bonsai/Bonsai.config found at or above '{target}'");

        var catalogue = noCache
            ? new OperatorScanner(config).Scan()
            : new CatalogueCache().GetOrScan(config, refresh);

        if (showErrors)
        {
            Console.WriteLine($"{catalogue.Errors.Count} errors in {catalogue.ScanDuration.TotalSeconds:F1}s");
            foreach (var error in catalogue.Errors)
            {
                Console.WriteLine("  " + error);
            }

            return 0;
        }

        if (operatorName != null)
        {
            var matches = catalogue.Operators
                .Where(o => o.Name.Equals(operatorName, StringComparison.OrdinalIgnoreCase)
                    || o.XmlName.Equals(operatorName, StringComparison.OrdinalIgnoreCase)
                    || o.TypeFullName.Equals(operatorName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 0)
            {
                Console.Error.WriteLine($"no operator named '{operatorName}'");
                return 1;
            }

            foreach (var op in matches)
            {
                Console.WriteLine(CatalogueFormatter.FormatOperator(op));
            }

            return 0;
        }

        Console.Write(CatalogueFormatter.FormatList(catalogue, filter, ns, category, all));
        return 0;
    }
}
