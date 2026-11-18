namespace BonsaiMcp.Editors;

/// <summary>Identity of an editor process across polls: a pid alone is reused by Windows.</summary>
public readonly record struct EditorKey(int Pid, DateTime StartTime);

/// <summary>A running Bonsai editor and the workflow it has open.</summary>
public sealed record EditorInfo
{
    public required int Pid { get; init; }

    /// <summary>Process start time; <see cref="DateTime.MinValue"/> when it could not be read.</summary>
    public DateTime StartTime { get; init; }

    /// <summary>Handle of the editor main window.</summary>
    public long WindowHandle { get; init; }

    /// <summary>The raw window title.</summary>
    public required string Title { get; init; }

    /// <summary>File name of the open workflow; null for an untitled workflow.</summary>
    public string? FileName { get; init; }

    /// <summary>Full path of the open workflow; null when untitled or when the path could not be resolved.</summary>
    public string? FilePath { get; init; }

    /// <summary>The editor's working directory (the workflow directory); null when it could not be read.</summary>
    public string? Directory { get; init; }

    public bool IsDirty { get; init; }

    public bool IsRunning { get; init; }

    /// <summary>True for the editor that owns the foreground window (or owned it last, see <see cref="EditorMonitor"/>).</summary>
    public bool IsActive { get; init; }

    /// <summary>Nearest ancestor of the workflow with a <c>.bonsai/Bonsai.config</c>.</summary>
    public string? ProjectRoot { get; init; }

    /// <summary>Path of the project's <c>Bonsai.config</c>, when <see cref="ProjectRoot"/> is known.</summary>
    public string? BonsaiConfig { get; init; }

    /// <summary>Nearest ancestor of the workflow with a <c>.git</c> entry.</summary>
    public string? GitRoot { get; init; }

    /// <summary>The <c>Bonsai.exe</c> running this editor.</summary>
    public string? BonsaiExe { get; init; }

    /// <summary>Build suffix from the title (<c>Dev</c>, <c>Unstable</c>); null for a release build.</summary>
    public string? BuildKind { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public EditorKey Key => new(Pid, StartTime);

    public bool IsUntitled => FileName == null;

    /// <summary>The folder a Claude Code session for this editor would call its workspace.</summary>
    public string? WorkspaceFolder => GitRoot ?? ProjectRoot ?? Directory;

    /// <summary>True when the two snapshots describe the same state of the same editor.</summary>
    public bool SameStateAs(EditorInfo other)
    {
        return Key == other.Key
            && FilePath == other.FilePath
            && FileName == other.FileName
            && Directory == other.Directory
            && IsDirty == other.IsDirty
            && IsRunning == other.IsRunning;
    }
}
