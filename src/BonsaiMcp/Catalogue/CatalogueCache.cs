using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonsaiMcp.Project;

namespace BonsaiMcp.Catalogue;

/// <summary>
/// Caches scanned catalogues on disk, keyed by the config contents and the identity of every
/// referenced assembly, so a project is rescanned only when a package changes.
/// </summary>
public sealed class CatalogueCache
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    readonly string directory;

    public CatalogueCache(string? directory = null)
    {
        this.directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bonsai-mcp", "catalogue");
    }

    public Catalogue GetOrScan(BonsaiConfig config, bool refresh = false)
    {
        var key = ComputeKey(config);
        var path = Path.Combine(directory, key + ".json");
        if (!refresh && File.Exists(path))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<Catalogue>(File.ReadAllText(path), JsonOptions);
                if (cached != null && cached.Version == Catalogue.FormatVersion)
                {
                    return cached;
                }
            }
            catch (JsonException)
            {
                // Fall through and rescan.
            }
        }

        var catalogue = new OperatorScanner(config).Scan();
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(catalogue, JsonOptions));
        }
        catch (IOException)
        {
            // The cache is an optimisation; a failed write is not an error.
        }

        return catalogue;
    }

    /// <summary>Hash of the scanner version, the config file and each referenced assembly's path, size and timestamp.</summary>
    public static string ComputeKey(BonsaiConfig config)
    {
        var input = new StringBuilder();
        input.Append("v").Append(Catalogue.FormatVersion).Append('\n');
        input.Append(config.Path).Append('\n');
        input.Append(File.ReadAllText(config.Path)).Append('\n');
        foreach (var reference in config.AssemblyReferences)
        {
            var path = config.GetAssemblyPath(reference);
            input.Append(reference).Append('|');
            if (path != null && File.Exists(path))
            {
                var info = new FileInfo(path);
                input.Append(path).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks);
            }

            input.Append('\n');
        }

        var extensions = Path.Combine(config.ProjectRoot, "Extensions");
        if (Directory.Exists(extensions))
        {
            foreach (var file in Directory.EnumerateFiles(extensions, "*.bonsai").Order(StringComparer.OrdinalIgnoreCase))
            {
                input.Append(file).Append('|').Append(new FileInfo(file).LastWriteTimeUtc.Ticks).Append('\n');
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString())))[..32].ToLowerInvariant();
    }
}
