using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BonsaiMcp.Bridge.Ide;
using BonsaiMcp.Bridge.JsonRpc;
using BonsaiMcp.Bridge.Mcp;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Represents the Claude Code IDE bridge hosted inside the workflow editor process. The
    /// bridge serves the IDE protocol on an ephemeral loopback port and advertises it with a
    /// lock file in the Claude Code IDE directory, so any Claude Code session started in the
    /// workflow folder connects automatically and receives the open workflow, and the workflow
    /// XML of any selected nodes, as context.
    /// </summary>
    sealed class EditorIdeBridge : IDisposable
    {
        const int MaxStartAttempts = 3;
        const string TraceCategory = "Bonsai.ClaudeCode";
        static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);

        readonly Form editorForm;
        readonly McpServerCore server;
        readonly IdeWebSocketHost host;
        readonly IdeLockFile lockFile;
        readonly System.Threading.Timer refreshTimer;
        readonly object notifyLock = new object();
        volatile EditorWorkflowState state;
        volatile string selectionText = string.Empty;
        EditorWorkflowState writtenState;
        Task broadcastQueue = Task.FromResult(0);
        string lastNotifiedPath;
        volatile bool disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="EditorIdeBridge"/> class, starting the
        /// server and writing the lock file for the specified editor window.
        /// </summary>
        /// <param name="editorForm">The main window of the workflow editor.</param>
        /// <exception cref="HttpListenerException">No loopback port could be bound.</exception>
        public EditorIdeBridge(Form editorForm)
        {
            this.editorForm = editorForm ?? throw new ArgumentNullException(nameof(editorForm));
            state = EditorWorkflowState.FromTitle(editorForm.Text, Environment.CurrentDirectory);

            var registry = new ToolRegistry();
            registry.AddRange(EditorIdeTools.Create(() => state, () => selectionText));
            server = new McpServerCore(registry);

            // The command line interface announces itself with this notification right after
            // connecting; there is nothing to do with it.
            server.Dispatcher.Map("ide_connected", (parameters, cancellationToken) => Task.FromResult<JsonNode>(null));
            server.Dispatcher.Log = TraceMessage;

            var authToken = IdeLockFile.NewToken();
            host = StartHost(authToken, server);
            host.Log = TraceMessage;
            server.ClientInitialized += OnClientInitialized;

            lockFile = new IdeLockFile(IdeLockFile.DefaultDirectory(), host.Port, authToken: authToken);
            WriteLockFile(state);
            lastNotifiedPath = state.FilePath;

            editorForm.TextChanged += EditorForm_TextChanged;
            AppDomain.CurrentDomain.ProcessExit += CurrentDomain_ProcessExit;
            refreshTimer = new System.Threading.Timer(RefreshContext, null, RefreshInterval, RefreshInterval);
        }

        /// <summary>
        /// Gets the loopback port the bridge listens on.
        /// </summary>
        public int Port
        {
            get { return host.Port; }
        }

        /// <summary>
        /// Gets the full path of the lock file advertising the bridge.
        /// </summary>
        public string LockFilePath
        {
            get { return lockFile.Path; }
        }

        static IdeWebSocketHost StartHost(string authToken, McpServerCore server)
        {
            // The ephemeral port is probed before HttpListener binds it, so another process can
            // take it in between; a fresh probe resolves that race.
            for (int attempt = 1; ; attempt++)
            {
                var candidate = new IdeWebSocketHost(0, authToken, server);
                try
                {
                    candidate.Start();
                    return candidate;
                }
                catch (HttpListenerException ex) when (attempt < MaxStartAttempts)
                {
                    Trace.TraceError("{0}", ex);
                    candidate.Dispose();
                }
            }
        }

        static void TraceMessage(string message)
        {
            Trace.WriteLine(message, TraceCategory);
        }

        /// <summary>
        /// Sets the workflow XML of the nodes selected in the editor, and pushes it to the
        /// connected clients if it changed. An empty text reverts the context to the open file.
        /// </summary>
        /// <param name="text">The serialized selection, or an empty string if nothing is selected.</param>
        public void UpdateSelection(string text)
        {
            text = text ?? string.Empty;
            lock (notifyLock)
            {
                if (text == selectionText)
                {
                    return;
                }

                selectionText = text;
            }

            var current = state;
            if (!disposed && current.FilePath != null)
            {
                Broadcast(current);
            }
        }

        string SelectionChanged(EditorWorkflowState current)
        {
            return IdeSelection.Notification(selectionText, current.FilePath);
        }

        Task OnClientInitialized(IJsonRpcChannel channel)
        {
            // The protocol forbids server notifications before the client sends
            // notifications/initialized, so the first context push is sent from here.
            var current = state;
            if (current.FilePath == null)
            {
                return Task.FromResult(0);
            }

            return channel.WriteAsync(SelectionChanged(current), CancellationToken.None);
        }

        void EditorForm_TextChanged(object sender, EventArgs e)
        {
            var current = EditorWorkflowState.FromTitle(editorForm.Text, Environment.CurrentDirectory);
            state = current;
            if (!current.HasSameWorkspaceFolders(writtenState))
            {
                WriteLockFile(current);
            }

            lock (notifyLock)
            {
                if (string.Equals(current.FilePath, lastNotifiedPath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                lastNotifiedPath = current.FilePath;
            }

            if (current.FilePath != null)
            {
                Broadcast(current);
            }
        }

        void RefreshContext(object stateInfo)
        {
            // The command line interface subscribes to selection_changed only after the
            // connection settles, so an early push can be dropped; re-sending the latest
            // context, selection included, periodically lets a dropped push heal itself.
            var current = state;
            if (!disposed && current.FilePath != null && host.InitializedClientCount > 0)
            {
                Broadcast(current);
            }
        }

        void Broadcast(EditorWorkflowState current)
        {
            // Never await on the UI thread. Broadcasts are chained so a quick succession of
            // selections arrives in order, the latest last.
            var message = SelectionChanged(current);
            lock (notifyLock)
            {
                broadcastQueue = broadcastQueue
                    .ContinueWith(task => host.BroadcastAsync(message, initializedOnly: true), TaskScheduler.Default)
                    .Unwrap();
            }
        }

        void WriteLockFile(EditorWorkflowState current)
        {
            try
            {
                lockFile.Write(current.WorkspaceFolders);
                writtenState = current;
            }
            catch (IOException ex)
            {
                Trace.TraceError("{0}", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                Trace.TraceError("{0}", ex);
            }
        }

        void CurrentDomain_ProcessExit(object sender, EventArgs e)
        {
            lockFile.Delete();
        }

        /// <summary>
        /// Stops the server and deletes the lock file.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            editorForm.TextChanged -= EditorForm_TextChanged;
            AppDomain.CurrentDomain.ProcessExit -= CurrentDomain_ProcessExit;
            server.ClientInitialized -= OnClientInitialized;
            refreshTimer.Dispose();
            lockFile.Delete();
            host.Dispose();
        }
    }
}
