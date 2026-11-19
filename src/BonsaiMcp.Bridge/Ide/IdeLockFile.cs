using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BonsaiMcp.Bridge.Ide;

/// <summary>
/// The Claude Code IDE discovery file: <c>&lt;lock dir&gt;/&lt;port&gt;.lock</c> with the daemon pid,
/// workspace folders, display name and auth token. The CLI scans the directory, checks the pid is
/// alive and connects to <c>ws://127.0.0.1:&lt;port&gt;</c> with the token in a header.
/// </summary>
public sealed class IdeLockFile
{
    /// <summary>The IDE display name the CLI shows in <c>/ide</c>.</summary>
    public const string IdeName = "Bonsai";

    /// <summary>The request header that carries the auth token on the WebSocket upgrade.</summary>
    public const string AuthHeader = "x-claude-code-ide-authorization";

    readonly int pid;

    /// <summary>
    /// Describes the lock for <paramref name="port"/> in <paramref name="directory"/>; nothing is
    /// written until <see cref="Write"/>. The pid defaults to this process and the token to a fresh one.
    /// </summary>
    public IdeLockFile(string directory, int port, int? pid = null, string? authToken = null)
    {
        Path = System.IO.Path.Combine(directory, port + ".lock");
        this.pid = pid ?? CurrentProcessId;
        AuthToken = authToken ?? NewToken();
    }

    /// <summary>The full path of the lock file.</summary>
    public string Path { get; }

    /// <summary>32 hex characters, fresh per daemon run.</summary>
    public string AuthToken { get; }

    /// <summary>
    /// The directory Claude Code scans for IDE lock files: <c>$CLAUDE_CONFIG_DIR/ide</c>, else
    /// <c>~/.claude/ide</c>.
    /// </summary>
    public static string DefaultDirectory()
    {
        var configDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (string.IsNullOrEmpty(configDir))
        {
            configDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        }

        return System.IO.Path.Combine(configDir, "ide");
    }

    static int CurrentProcessId
    {
        get
        {
#if NET5_0_OR_GREATER
            return Environment.ProcessId;
#else
            using var process = Process.GetCurrentProcess();
            return process.Id;
#endif
        }
    }

    /// <summary>
    /// A fresh auth token (32 lowercase hex characters), for hosts that must create the
    /// <see cref="IdeWebSocketHost"/> before they know the port the lock is named after.
    /// </summary>
    public static string NewToken()
    {
#if NET5_0_OR_GREATER
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
#else
        var bytes = new byte[16];
        using (var random = RandomNumberGenerator.Create())
        {
            random.GetBytes(bytes);
        }

        return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
#endif
    }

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
        var temp = Path + "." + CurrentProcessId + ".tmp";
        File.WriteAllText(temp, content);
#if NETCOREAPP3_0_OR_GREATER
        File.Move(temp, Path, overwrite: true);
#else
        if (File.Exists(Path))
        {
            File.Replace(temp, Path, destinationBackupFileName: null);
        }
        else
        {
            File.Move(temp, Path);
        }
#endif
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
