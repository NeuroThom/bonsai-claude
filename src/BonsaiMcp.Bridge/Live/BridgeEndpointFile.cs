using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BonsaiMcp.Bridge.Live;

/// <summary>
/// The live bridge discovery file: <c>%LOCALAPPDATA%\bonsai-mcp\editors\&lt;pid&gt;.json</c>, written
/// by an editor that serves the live tool route and read by any process that wants to call it. A
/// client scans the directory, drops the entries whose pid is dead or no longer an editor, and
/// connects to <c>ws://127.0.0.1:&lt;port&gt;&lt;route&gt;</c> with the token in a header.
/// </summary>
public sealed class BridgeEndpointFile
{
    /// <summary>The process id of the editor, which also names the file.</summary>
    public required int Pid { get; init; }

    /// <summary>The loopback port the editor listens on.</summary>
    public required int Port { get; init; }

    /// <summary>The token a client presents in the <see cref="Ide.IdeLockFile.AuthHeader"/> header.</summary>
    public required string AuthToken { get; init; }

    /// <summary>
    /// The route the live tool server is served on, the tail of the WebSocket address. This is
    /// neither <see cref="EndpointFilePath"/>, the descriptor on disk, nor <see cref="FilePath"/>,
    /// the workflow the editor has open.
    /// </summary>
    public string Route { get; init; } = LiveProtocol.RoutePath;

    /// <summary>The revision of the contract the editor speaks.</summary>
    public int ProtocolVersion { get; init; } = LiveProtocol.ProtocolVersion;

    /// <summary>The full path of the workflow the editor has open, empty for an unsaved one.</summary>
    public string FilePath { get; init; } = string.Empty;

    /// <summary>The folders the editor reports as its workspace.</summary>
    public IReadOnlyList<string> WorkspaceFolders { get; init; } = Array.Empty<string>();

    /// <summary>The port of the Claude Code IDE lock file the same editor advertises, 0 when it has none.</summary>
    public int LockPort { get; init; }

    /// <summary>The directory the endpoint file lives in, by default <see cref="DefaultDirectory"/>.</summary>
    public string Directory { get; init; } = DefaultDirectory();

    /// <summary>
    /// The full path of the descriptor on disk, <see cref="Pid"/> named inside <see cref="Directory"/>.
    /// </summary>
    public string EndpointFilePath => System.IO.Path.Combine(Directory, Pid + ".json");

    /// <summary>
    /// The directory clients scan for endpoint files:
    /// <c>%LOCALAPPDATA%\</c><see cref="LiveProtocol.EndpointDirectoryName"/>.
    /// </summary>
    public static string DefaultDirectory()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return System.IO.Path.Combine(root, LiveProtocol.EndpointDirectoryName);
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

    /// <summary>Writes the endpoint atomically (temp file + rename) so a client never reads half a file.</summary>
    public void Write()
    {
        var folders = new JsonArray();
        foreach (var folder in WorkspaceFolders)
        {
            // The implicit string conversion picks the primitive node; the generic Add<T> would make a
            // node that cannot serialise under custom JsonSerializerOptions without a type resolver.
            folders.Add((JsonNode)folder);
        }

        var content = new JsonObject
        {
            [LiveProtocol.EndpointProperties.Pid] = Pid,
            [LiveProtocol.EndpointProperties.Port] = Port,
            [LiveProtocol.EndpointProperties.Route] = Route,
            [LiveProtocol.EndpointProperties.AuthToken] = AuthToken,
            [LiveProtocol.EndpointProperties.ProtocolVersion] = ProtocolVersion,
            [LiveProtocol.EndpointProperties.FilePath] = FilePath,
            [LiveProtocol.EndpointProperties.WorkspaceFolders] = folders,
            [LiveProtocol.EndpointProperties.LockPort] = LockPort,
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        System.IO.Directory.CreateDirectory(Directory);
        var destination = EndpointFilePath;
        var temp = destination + "." + CurrentProcessId + ".tmp";
        File.WriteAllText(temp, content);
#if NETCOREAPP3_0_OR_GREATER
        File.Move(temp, destination, overwrite: true);
#else
        if (File.Exists(destination))
        {
            File.Replace(temp, destination, destinationBackupFileName: null);
        }
        else
        {
            File.Move(temp, destination);
        }
#endif
    }

    /// <summary>Safe to call any number of times, from any of the cleanup paths.</summary>
    public void Delete()
    {
        try
        {
            File.Delete(EndpointFilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The endpoint described by the file at <paramref name="endpointFilePath"/>, or null when it is
    /// missing, unreadable or not an endpoint file. Absent optional properties take their default.
    /// </summary>
    public static BridgeEndpointFile? Read(string endpointFilePath)
    {
        string json;
        try
        {
            json = File.ReadAllText(endpointFilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var directory = System.IO.Path.GetDirectoryName(endpointFilePath);
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryReadInt(root, LiveProtocol.EndpointProperties.Pid, out var pid)
                || !TryReadInt(root, LiveProtocol.EndpointProperties.Port, out var port))
            {
                return null;
            }

            return new BridgeEndpointFile
            {
                Directory = string.IsNullOrEmpty(directory) ? DefaultDirectory() : directory!,
                Pid = pid,
                Port = port,
                AuthToken = ReadString(root, LiveProtocol.EndpointProperties.AuthToken) ?? string.Empty,
                Route = ReadString(root, LiveProtocol.EndpointProperties.Route) ?? LiveProtocol.RoutePath,
                ProtocolVersion = TryReadInt(root, LiveProtocol.EndpointProperties.ProtocolVersion, out var version)
                    ? version
                    : 0,
                FilePath = ReadString(root, LiveProtocol.EndpointProperties.FilePath) ?? string.Empty,
                WorkspaceFolders = ReadStrings(root, LiveProtocol.EndpointProperties.WorkspaceFolders),
                LockPort = TryReadInt(root, LiveProtocol.EndpointProperties.LockPort, out var lockPort) ? lockPort : 0,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The endpoints in <paramref name="directory"/> (<see cref="DefaultDirectory"/> when null) whose
    /// editor is still running. An entry whose pid is dead, or alive but running anything other than
    /// <paramref name="editorProcessName"/> (<see cref="LiveProtocol.EditorProcessName"/> when null),
    /// is stale and left out.
    /// </summary>
    public static IReadOnlyList<BridgeEndpointFile> Enumerate(string? directory = null, string? editorProcessName = null)
    {
        var root = directory ?? DefaultDirectory();
        var expected = editorProcessName ?? LiveProtocol.EditorProcessName;
        var live = new List<BridgeEndpointFile>();
        string[] files;
        try
        {
            files = System.IO.Directory.GetFiles(root, "*.json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return live;
        }

        foreach (var file in files)
        {
            var endpoint = Read(file);
            if (endpoint != null && IsLiveEditor(endpoint.Pid, expected))
            {
                live.Add(endpoint);
            }
        }

        return live;
    }

    /// <summary>
    /// True when <paramref name="pid"/> is a running process named <paramref name="expectedProcessName"/>.
    /// This is the liveness check <see cref="Ide.IdeLockFile.FindLiveOwner"/> makes against our own
    /// process name, with the name as a parameter so one process can check for another.
    /// </summary>
    public static bool IsLiveEditor(int pid, string expectedProcessName)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return string.Equals(process.ProcessName, expectedProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    static bool TryReadInt(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out value);
    }

    static string? ReadString(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
    }

    static IReadOnlyList<string> ReadStrings(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var values = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                values.Add(item.GetString()!);
            }
        }

        return values;
    }
}
