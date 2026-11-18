using System.Text.Json.Nodes;
using BonsaiMcp.Cli.JsonRpc;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Cli.Ide;

/// <summary>
/// Pushes the active-file context to Claude Code as <c>selection_changed</c> notifications: on client
/// connect, when a different editor becomes active and when the active editor's file changes. Bonsai
/// has no text selection, so the payload is an empty selection on the active workflow, which is what
/// makes the CLI show "the current file" context line.
/// </summary>
sealed class IdeNotifier : IDisposable
{
    readonly EditorMonitor monitor;
    readonly IdeWebSocketHost host;
    readonly object gate = new();
    string? lastNotifiedPath;

    public IdeNotifier(EditorMonitor monitor, IdeWebSocketHost host)
    {
        this.monitor = monitor;
        this.host = host;
        monitor.ActiveChanged += OnActiveChanged;
        monitor.Changed += OnChanged;
        host.ClientConnected += OnClientConnected;
    }

    async Task OnClientConnected(IJsonRpcChannel client)
    {
        var active = monitor.ActiveEditor;
        if (active?.FilePath != null)
        {
            await client.WriteAsync(SelectionChanged(active.FilePath), CancellationToken.None);
        }
    }

    void OnActiveChanged(EditorInfo? editor) => Notify(editor);

    void OnChanged(EditorInfo editor)
    {
        if (editor.IsActive)
        {
            Notify(editor);
        }
    }

    /// <summary>Broadcasts when the active file path actually changed (dedupe by path).</summary>
    void Notify(EditorInfo? editor)
    {
        var path = editor?.FilePath;
        lock (gate)
        {
            if (path == lastNotifiedPath)
            {
                return;
            }

            lastNotifiedPath = path;
        }

        if (path != null)
        {
            _ = host.BroadcastAsync(SelectionChanged(path));
        }
    }

    static string SelectionChanged(string filePath)
    {
        var zero = new JsonObject { ["line"] = 0, ["character"] = 0 };
        return JsonRpcDispatcher.Notification("selection_changed", new JsonObject
        {
            ["text"] = "",
            ["filePath"] = filePath,
            ["fileUrl"] = IdeTools.FileUrl(filePath),
            ["selection"] = new JsonObject
            {
                ["start"] = zero,
                ["end"] = zero.DeepClone(),
                ["isEmpty"] = true,
            },
        });
    }

    public void Dispose()
    {
        monitor.ActiveChanged -= OnActiveChanged;
        monitor.Changed -= OnChanged;
        host.ClientConnected -= OnClientConnected;
    }
}
