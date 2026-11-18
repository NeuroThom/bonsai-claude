namespace BonsaiMcp.Editors;

/// <summary>
/// Polls <see cref="EditorDetector"/> and turns consecutive snapshots into events. The active editor is
/// sticky: it stays the editor that last owned the foreground window while the user is in a terminal
/// or another application, so the context pushed to Claude Code does not flicker.
/// </summary>
public sealed class EditorMonitor : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(1);

    readonly object gate = new();
    readonly TimeSpan interval;
    readonly CancellationTokenSource cancellation = new();
    Dictionary<EditorKey, EditorInfo> editors = [];
    EditorKey? activeKey;
    Task? pollLoop;

    public EditorMonitor(TimeSpan? interval = null)
    {
        this.interval = interval ?? DefaultInterval;
    }

    /// <summary>Raised for an editor seen for the first time.</summary>
    public event Action<EditorInfo>? Opened;

    /// <summary>Raised with the last known state of an editor that has gone.</summary>
    public event Action<EditorInfo>? Closed;

    /// <summary>Raised when an editor's file, directory, dirty or running state changes.</summary>
    public event Action<EditorInfo>? Changed;

    /// <summary>Raised when a different editor becomes active, or none is left (null).</summary>
    public event Action<EditorInfo?>? ActiveChanged;

    /// <summary>The editors from the latest poll, oldest first, with the sticky active flag applied.</summary>
    public IReadOnlyList<EditorInfo> Editors
    {
        get
        {
            lock (gate)
            {
                return editors.Values.OrderBy(e => e.StartTime).ThenBy(e => e.Pid).ToList();
            }
        }
    }

    public EditorInfo? ActiveEditor
    {
        get
        {
            lock (gate)
            {
                return activeKey is { } key && editors.TryGetValue(key, out var editor) ? editor : null;
            }
        }
    }

    /// <summary>Starts polling on a background task. Events are raised on that task.</summary>
    public void Start()
    {
        if (pollLoop != null)
        {
            return;
        }

        Refresh();
        pollLoop = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(interval);
            try
            {
                while (await timer.WaitForNextTickAsync(cancellation.Token))
                {
                    Refresh();
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    /// <summary>Polls once, raises the resulting events and returns the new state.</summary>
    public IReadOnlyList<EditorInfo> Refresh()
    {
        var snapshot = EditorDetector.Snapshot();
        List<EditorInfo> opened = [], closed = [], changed = [];
        EditorInfo? newActive = null;
        var activeChanged = false;

        lock (gate)
        {
            var next = new Dictionary<EditorKey, EditorInfo>(snapshot.Count);
            var nextActiveKey = ChooseActive(snapshot);
            foreach (var editor in snapshot)
            {
                var info = editor with { IsActive = editor.Key == nextActiveKey };
                next[info.Key] = info;
                if (!editors.TryGetValue(info.Key, out var previous))
                {
                    opened.Add(info);
                }
                else if (!previous.SameStateAs(info))
                {
                    changed.Add(info);
                }
            }

            foreach (var (key, previous) in editors)
            {
                if (!next.ContainsKey(key))
                {
                    closed.Add(previous);
                }
            }

            activeChanged = nextActiveKey != activeKey;
            editors = next;
            activeKey = nextActiveKey;
            newActive = ActiveEditor;
        }

        foreach (var editor in closed)
        {
            Closed?.Invoke(editor);
        }

        foreach (var editor in opened)
        {
            Opened?.Invoke(editor);
        }

        foreach (var editor in changed)
        {
            Changed?.Invoke(editor);
        }

        if (activeChanged)
        {
            ActiveChanged?.Invoke(newActive);
        }

        return Editors;
    }

    /// <summary>
    /// Foreground editor if any; else the previous active editor while it lives; else the only editor;
    /// else the most recently started one.
    /// </summary>
    EditorKey? ChooseActive(IReadOnlyList<EditorInfo> snapshot)
    {
        if (snapshot.Count == 0)
        {
            return null;
        }

        var foreground = snapshot.FirstOrDefault(e => e.IsActive);
        if (foreground != null)
        {
            return foreground.Key;
        }

        if (activeKey is { } key && snapshot.Any(e => e.Key == key))
        {
            return key;
        }

        return snapshot.MaxBy(e => e.StartTime)!.Key;
    }

    public void Dispose()
    {
        cancellation.Cancel();
        try
        {
            pollLoop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        cancellation.Dispose();
    }
}
