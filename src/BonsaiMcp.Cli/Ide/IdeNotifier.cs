using System.Text.Json.Nodes;
using BonsaiMcp.Bridge.Ide;
using BonsaiMcp.Bridge.JsonRpc;
using BonsaiMcp.Bridge.Mcp;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Cli.Ide;

/// <summary>
/// Pushes the active-file context to Claude Code as <c>selection_changed</c> notifications: to a
/// client right after it completes the MCP handshake (never earlier, the lifecycle forbids
/// notifications before initialized), when a different editor becomes active, when the active
/// editor's file changes, and on a slow heartbeat. The heartbeat matters: the CLI wires its
/// notification handler from UI code after the connection settles, so a single early push can land
/// before anyone listens and be dropped; VS Code masks that by re-sending on every editor event,
/// which Bonsai has no equivalent of. Bonsai has no text selection either, so the payload is an
/// empty selection on the active workflow, which the CLI renders as "the user opened this file".
/// </summary>
sealed class IdeNotifier : IDisposable
{
    public static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromSeconds(10);

    readonly EditorMonitor monitor;
    readonly IdeWebSocketHost host;
    readonly McpServerCore server;
    readonly Func<EditorInfo?> activeEditor;
    readonly CancellationTokenSource cancellation = new();
    readonly object gate = new();
    string? lastNotifiedPath;

    public IdeNotifier(
        EditorMonitor monitor,
        IdeWebSocketHost host,
        McpServerCore server,
        TimeSpan? refreshInterval = null,
        Func<EditorInfo?>? activeEditor = null)
    {
        this.monitor = monitor;
        this.host = host;
        this.server = server;
        this.activeEditor = activeEditor ?? (() => monitor.ActiveEditor);
        monitor.ActiveChanged += OnActiveChanged;
        monitor.Changed += OnChanged;
        server.ClientInitialized += OnClientInitialized;
        _ = RefreshLoopAsync(refreshInterval ?? DefaultRefreshInterval);
    }

    async Task OnClientInitialized(IJsonRpcChannel client)
    {
        var active = activeEditor();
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
            _ = host.BroadcastAsync(SelectionChanged(path), initializedOnly: true);
        }
    }

    /// <summary>Re-sends the current context so a push dropped during connect heals itself.</summary>
    async Task RefreshLoopAsync(TimeSpan interval)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellation.Token))
            {
                var path = activeEditor()?.FilePath;
                if (path != null && host.InitializedClientCount > 0)
                {
                    await host.BroadcastAsync(SelectionChanged(path), initializedOnly: true);
                }
            }
        }
        catch (OperationCanceledException)
        {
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
        cancellation.Cancel();
        cancellation.Dispose();
        monitor.ActiveChanged -= OnActiveChanged;
        monitor.Changed -= OnChanged;
        server.ClientInitialized -= OnClientInitialized;
    }
}
