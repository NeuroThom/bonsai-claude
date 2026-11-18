using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BonsaiMcp.Cli.Ide;

/// <summary>
/// The Claude Code IDE discovery file: <c>&lt;lock dir&gt;/&lt;port&gt;.lock</c> with the daemon pid,
/// workspace folders, display name and auth token. The CLI scans the directory, checks the pid is
/// alive and connects to <c>ws://127.0.0.1:&lt;port&gt;</c> with the token in a header.
/// </summary>
sealed class IdeLockFile
{
    public const string IdeName = "Bonsai";
    public const string AuthHeader = "x-claude-code-ide-authorization";

    readonly int pid;

    public IdeLockFile(string directory, int port, int? pid = null, string? authToken = null)
    {
        Path = System.IO.Path.Combine(directory, port + ".lock");
        this.pid = pid ?? Environment.ProcessId;
        AuthToken = authToken ?? NewToken();
    }

    public string Path { get; }

    /// <summary>32 hex characters, fresh per daemon run.</summary>
    public string AuthToken { get; }

    static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Writes the lock atomically (temp file + rename) so the CLI never reads half a file.</summary>
    public void Write(IReadOnlyList<string> workspaceFolders)
    {
        var folders = new JsonArray();
        foreach (var folder in workspaceFolders)
        {
            // The implicit string conversion picks the primitive node; the generic Add<T> would make a
            // node that cannot serialise under custom JsonSerializerOptions without a type resolver.
            folders.Add((JsonNode)folder);
        }

        var content = new JsonObject
        {
            ["pid"] = pid,
            ["workspaceFolders"] = folders,
            ["ideName"] = IdeName,
            ["transport"] = "ws",
            ["authToken"] = AuthToken,
            ["runningInWindows"] = true,
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + "." + Environment.ProcessId + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, Path, overwrite: true);
    }

    /// <summary>Safe to call any number of times, from any of the cleanup paths.</summary>
    public void Delete()
    {
        try
        {
            File.Delete(Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The pid of a live daemon already serving this lock, or null when the lock is missing, stale or
    /// unreadable. "Live" means the pid exists and runs an executable of the same name as ours, so a
    /// recycled pid does not block startup.
    /// </summary>
    public static int? FindLiveOwner(string lockPath)
    {
        string json;
        try
        {
            json = File.ReadAllText(lockPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        int pid;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("pid", out var pidElement) || !pidElement.TryGetInt32(out pid))
            {
                return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            using var current = Process.GetCurrentProcess();
            return string.Equals(process.ProcessName, current.ProcessName, StringComparison.OrdinalIgnoreCase)
                ? pid
                : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
