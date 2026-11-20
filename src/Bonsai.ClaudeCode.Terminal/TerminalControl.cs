using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Represents a terminal emulator control which runs a child process in a Windows
    /// pseudoconsole and renders it with xterm.js hosted in WebView2, the architecture of
    /// the VS Code integrated terminal.
    /// </summary>
    /// <remarks>
    /// The process is started once the terminal page has loaded and measured a real size, so
    /// the pseudoconsole is created with the number of columns and rows the user can see, and
    /// it is resized whenever the control is. If the WebView2 runtime is not installed the
    /// control shows a message instead of the terminal.
    /// </remarks>
    public class TerminalControl : UserControl
    {
        const string VirtualHostName = "bonsai-claudecode-terminal.example";
        const string RuntimeDownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
        const int DefaultScrollback = 5000;
        const int RefreshInterval = 50;
        static readonly object ExitedEvent = new object();
        static readonly object OutputWrittenEvent = new object();
        static readonly object ToolbarItemActivatedEvent = new object();

        readonly System.Windows.Forms.Timer refreshTimer;
        readonly WebView2 webView;
        readonly LinkLabel messageLabel;
        readonly object outputLock = new object();
        readonly MemoryStream pendingOutput = new MemoryStream();
        readonly List<TerminalToolbarItem> toolbarItems = new List<TerminalToolbarItem>();
        bool flushScheduled;
        TerminalTheme theme = TerminalTheme.Dark;
        bool themeChangedBeforeReady;
        bool toolbarChangedBeforeReady;
        bool initializing;
        bool pageReady;
        int columns = 80;
        int rows = 24;
        StartRequest pendingStart;
        volatile ConPtySession session;
        int exitCode;

        /// <summary>
        /// Initializes a new instance of the <see cref="TerminalControl"/> class.
        /// </summary>
        public TerminalControl()
        {
            Scrollback = DefaultScrollback;
            refreshTimer = new System.Windows.Forms.Timer();
            refreshTimer.Interval = RefreshInterval;
            refreshTimer.Tick += refreshTimer_Tick;
            webView = new WebView2();
            webView.Dock = DockStyle.Fill;
            webView.AllowExternalDrop = false;
            messageLabel = new LinkLabel();
            messageLabel.Dock = DockStyle.Fill;
            messageLabel.TextAlign = ContentAlignment.MiddleCenter;
            messageLabel.Padding = new Padding(16);
            messageLabel.Visible = false;
            messageLabel.LinkClicked += messageLabel_LinkClicked;
            Controls.Add(webView);
            Controls.Add(messageLabel);
            ApplyHostColors();
        }

        /// <summary>
        /// Occurs when the process running in the terminal exits. The event is raised on the
        /// user interface thread and is not raised when the process is terminated by
        /// <see cref="StartProcess(string, string, string)"/> or by disposing the control.
        /// </summary>
        public event EventHandler Exited
        {
            add { Events.AddHandler(ExitedEvent, value); }
            remove { Events.RemoveHandler(ExitedEvent, value); }
        }

        /// <summary>
        /// Occurs when output from the process is written to the terminal, once for each batch of
        /// output. The event is raised on the user interface thread and tells the host that the
        /// process is producing output, without carrying the output itself.
        /// </summary>
        public event EventHandler OutputWritten
        {
            add { Events.AddHandler(OutputWrittenEvent, value); }
            remove { Events.RemoveHandler(OutputWrittenEvent, value); }
        }

        /// <summary>
        /// Occurs when the user activates a toolbar item, by clicking it or by pressing it with
        /// the keyboard. The event is raised on the user interface thread.
        /// </summary>
        public event EventHandler<TerminalToolbarItemEventArgs> ToolbarItemActivated
        {
            add { Events.AddHandler(ToolbarItemActivatedEvent, value); }
            remove { Events.RemoveHandler(ToolbarItemActivatedEvent, value); }
        }

        /// <summary>
        /// Gets or sets the folder where WebView2 stores its browser data. If not set, a folder
        /// under the local application data folder is used. Changes take effect only before
        /// the control is first shown.
        /// </summary>
        [DefaultValue(null)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string UserDataFolder { get; set; }

        /// <summary>
        /// Gets or sets the number of lines kept in the scrollback buffer. Changes take effect
        /// only before the control is first shown.
        /// </summary>
        [DefaultValue(DefaultScrollback)]
        public int Scrollback { get; set; }

        /// <summary>
        /// Gets the theme currently applied to the terminal.
        /// </summary>
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TerminalTheme Theme
        {
            get { return theme.Clone(); }
        }

        /// <summary>
        /// Gets a value indicating whether a process is running in the terminal.
        /// </summary>
        [Browsable(false)]
        public bool IsProcessRunning
        {
            get
            {
                var current = session;
                return current != null && !current.HasExited;
            }
        }

        /// <summary>
        /// Gets the exit code of the last process which exited in the terminal.
        /// </summary>
        [Browsable(false)]
        public int ExitCode
        {
            get { return exitCode; }
        }

        static string DefaultDataFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Bonsai.ClaudeCode",
                    "Terminal");
            }
        }

        /// <summary>
        /// Starts the specified application in the terminal, terminating any process already
        /// running in it. If the terminal page has not finished loading, the process starts as
        /// soon as it has.
        /// </summary>
        /// <param name="application">
        /// The application to run. A name without a path is resolved through the PATH.
        /// </param>
        /// <param name="arguments">The command line arguments, already quoted as required.</param>
        /// <param name="workingDirectory">
        /// The working directory of the process, or <see langword="null"/> to use the current directory.
        /// </param>
        public void StartProcess(string application, string arguments, string workingDirectory)
        {
            StartProcess(application, arguments, workingDirectory, null);
        }

        /// <summary>
        /// Starts the specified application in the terminal with additional environment
        /// variables, terminating any process already running in it. If the terminal page has
        /// not finished loading, the process starts as soon as it has.
        /// </summary>
        /// <param name="application">
        /// The application to run. A name without a path is resolved through the PATH.
        /// </param>
        /// <param name="arguments">The command line arguments, already quoted as required.</param>
        /// <param name="workingDirectory">
        /// The working directory of the process, or <see langword="null"/> to use the current directory.
        /// </param>
        /// <param name="environment">
        /// The environment variables to add or replace in the process, or <see langword="null"/>
        /// to inherit the environment of the current process unchanged.
        /// </param>
        public void StartProcess(string application, string arguments, string workingDirectory, IDictionary<string, string> environment)
        {
            if (string.IsNullOrEmpty(application))
            {
                throw new ArgumentException("An application must be specified.", nameof(application));
            }

            var request = new StartRequest();
            request.Application = application;
            request.Arguments = arguments;
            request.WorkingDirectory = workingDirectory;
            request.Environment = environment != null ? new Dictionary<string, string>(environment) : null;
            pendingStart = request;
            if (pageReady)
            {
                StartPendingProcess();
            }
        }

        /// <summary>
        /// Sends the specified text to the process as if it had been typed in the terminal.
        /// </summary>
        /// <param name="text">The text to send, including any VT input sequences.</param>
        public void SendInput(string text)
        {
            var current = session;
            if (current != null && !current.HasExited)
            {
                current.Write(text);
            }
        }

        /// <summary>
        /// Applies the specified colors and font to the terminal, live if it is already showing.
        /// </summary>
        /// <param name="theme">The theme to apply.</param>
        public void ApplyTheme(TerminalTheme theme)
        {
            if (theme == null) throw new ArgumentNullException(nameof(theme));
            this.theme = theme.Clone();
            ApplyHostColors();
            if (pageReady)
            {
                ExecuteScript("window.terminalHost.applyOptions(" + this.theme.ToJson() + ")");
            }
            else themeChangedBeforeReady = true;
        }

        /// <summary>
        /// Replaces the toolbar shown above the terminal, live if it is already showing. An empty
        /// list, which is what a terminal starts with, leaves no toolbar and no space for one.
        /// </summary>
        /// <param name="items">The items to show, in the order they are shown in.</param>
        public void SetToolbar(IEnumerable<TerminalToolbarItem> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            toolbarItems.Clear();
            foreach (var item in items)
            {
                if (item == null)
                {
                    throw new ArgumentException("A toolbar item cannot be null.", nameof(items));
                }

                toolbarItems.Add(item.Clone());
            }

            if (pageReady)
            {
                ExecuteScript("window.terminalHost.setToolbar(" + TerminalToolbarItem.ToJson(toolbarItems) + ")");
            }
            else toolbarChangedBeforeReady = true;
        }

        /// <summary>
        /// Updates the state of one toolbar item, found by its identifier, live if the toolbar is
        /// already showing. The item keeps its place, and a focused item keeps the focus.
        /// </summary>
        /// <param name="item">The new state of the item.</param>
        public void SetToolbarItem(TerminalToolbarItem item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            var index = IndexOfToolbarItem(item.Id);
            if (index < 0)
            {
                throw new ArgumentException("The toolbar has no item with this identifier.", nameof(item));
            }

            toolbarItems[index] = item.Clone();
            if (pageReady)
            {
                ExecuteScript("window.terminalHost.setToolbarItem(" + toolbarItems[index].ToJson() + ")");
            }
            else toolbarChangedBeforeReady = true;
        }

        /// <summary>
        /// Moves the keyboard focus into the terminal.
        /// </summary>
        public void FocusTerminal()
        {
            if (!webView.Visible) return;
            webView.Focus();
            if (pageReady)
            {
                ExecuteScript("window.terminalHost.focus()");
            }
        }

        /// <inheritdoc/>
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!DesignMode)
            {
                InitializeWebView();
            }
        }

        /// <inheritdoc/>
        protected override void OnEnter(EventArgs e)
        {
            base.OnEnter(e);
            FocusTerminal();
        }

        /// <inheritdoc/>
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ScheduleRefresh();
        }

        /// <inheritdoc/>
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) ScheduleRefresh();
        }

        /// <inheritdoc/>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Docking, floating, auto hiding and theme changes all reparent the control, which
            // recreates its handle, so the page is measured again in case the control changed
            // size while the browser was detached and could not observe it.
            ScheduleRefresh();
        }

        /// <summary>
        /// Raises the <see cref="Exited"/> event.
        /// </summary>
        /// <param name="e">An <see cref="EventArgs"/> that contains the event data.</param>
        protected virtual void OnExited(EventArgs e)
        {
            (Events[ExitedEvent] as EventHandler)?.Invoke(this, e);
        }

        /// <summary>
        /// Raises the <see cref="OutputWritten"/> event.
        /// </summary>
        /// <param name="e">An <see cref="EventArgs"/> that contains the event data.</param>
        protected virtual void OnOutputWritten(EventArgs e)
        {
            (Events[OutputWrittenEvent] as EventHandler)?.Invoke(this, e);
        }

        /// <summary>
        /// Raises the <see cref="ToolbarItemActivated"/> event.
        /// </summary>
        /// <param name="e">A <see cref="TerminalToolbarItemEventArgs"/> that contains the event data.</param>
        protected virtual void OnToolbarItemActivated(TerminalToolbarItemEventArgs e)
        {
            (Events[ToolbarItemActivatedEvent] as EventHandler<TerminalToolbarItemEventArgs>)?.Invoke(this, e);
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                pageReady = false;
                refreshTimer.Dispose();
                StopSession();
            }

            base.Dispose(disposing);
        }

        async void InitializeWebView()
        {
            if (initializing) return;
            initializing = true;
            string assetFolder;
            try
            {
                var dataFolder = DefaultDataFolder;
                assetFolder = TerminalAssets.EnsureExtracted(dataFolder);
                var environment = await CoreWebView2Environment.CreateAsync(
                    null,
                    UserDataFolder ?? Path.Combine(dataFolder, "WebView2"),
                    null);
                if (IsDisposed) return;
                await webView.EnsureCoreWebView2Async(environment);
            }
            catch (WebView2RuntimeNotFoundException ex)
            {
                Trace.TraceError("The WebView2 runtime was not found: {0}", ex.Message);
                ShowMessage(
                    "The terminal needs the Microsoft Edge WebView2 Runtime, which is not installed." +
                    Environment.NewLine + Environment.NewLine + "Download it from " + RuntimeDownloadUrl,
                    RuntimeDownloadUrl);
                return;
            }
            catch (Exception ex) when (ex is COMException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Trace.TraceError("Failed to initialize the terminal view: {0}", ex);
                ShowMessage("The terminal view could not be initialized." + Environment.NewLine + ex.Message, null);
                return;
            }

            if (IsDisposed) return;
            var core = webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
#if DEBUG
            core.Settings.AreDevToolsEnabled = true;
#else
            core.Settings.AreDevToolsEnabled = false;
#endif
            core.Profile.PreferredColorScheme = IsDark(theme.Background)
                ? CoreWebView2PreferredColorScheme.Dark
                : CoreWebView2PreferredColorScheme.Light;
            core.SetVirtualHostNameToFolderMapping(VirtualHostName, assetFolder, CoreWebView2HostResourceAccessKind.Deny);
            core.WebMessageReceived += CoreWebView2_WebMessageReceived;
            core.NavigationStarting += CoreWebView2_NavigationStarting;
            core.NewWindowRequested += CoreWebView2_NewWindowRequested;
            core.ProcessFailed += CoreWebView2_ProcessFailed;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(CreateConfigurationScript());
            if (IsDisposed) return;
            themeChangedBeforeReady = false;
            toolbarChangedBeforeReady = false;
            core.Navigate("https://" + VirtualHostName + "/index.html");
        }

        string CreateConfigurationScript()
        {
            var script = new StringBuilder();
            script.Append("window.terminalHostConfig = {");
            script.Append("\"options\":").Append(theme.ToJson()).Append(',');
            // The toolbar is part of the configuration, rather than pushed once the page is ready,
            // so the terminal is measured with the toolbar already taking its space and the
            // pseudoconsole is created with the size the user ends up seeing.
            script.Append("\"toolbar\":").Append(TerminalToolbarItem.ToJson(toolbarItems)).Append(',');
            script.Append("\"scrollback\":").Append(Scrollback.ToString(CultureInfo.InvariantCulture)).Append(',');
            script.Append("\"windowsBuild\":").Append(GetWindowsBuildNumber().ToString(CultureInfo.InvariantCulture));
            script.Append("};");
            return script.ToString();
        }

        void CoreWebView2_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            TerminalMessage message;
            try
            {
                message = TerminalMessage.Parse(e.WebMessageAsJson);
            }
            catch (SerializationException ex)
            {
                Trace.TraceError("Invalid terminal message: {0}", ex.Message);
                return;
            }

            var current = session;
            switch (message.Type)
            {
                case "ready":
                    pageReady = true;
                    UpdateSize(message.Columns, message.Rows);
                    if (themeChangedBeforeReady)
                    {
                        themeChangedBeforeReady = false;
                        ApplyTheme(theme);
                    }

                    if (toolbarChangedBeforeReady)
                    {
                        toolbarChangedBeforeReady = false;
                        SetToolbar(toolbarItems.ToArray());
                    }

                    if (pendingStart != null) StartPendingProcess();
                    if (ContainsFocus) FocusTerminal();
                    break;
                case "resize":
                    UpdateSize(message.Columns, message.Rows);
                    break;
                case "input":
                    if (current != null && !current.HasExited && !string.IsNullOrEmpty(message.Data))
                    {
                        current.Write(message.Data);
                    }
                    break;
                case "binary":
                    if (current != null && !current.HasExited && !string.IsNullOrEmpty(message.Data))
                    {
                        // Binary strings carry one byte per character.
                        var data = new byte[message.Data.Length];
                        for (int i = 0; i < data.Length; i++) data[i] = (byte)message.Data[i];
                        current.Write(data);
                    }
                    break;
                case "copy":
                    CopyToClipboard(message.Data);
                    break;
                case "paste":
                    PasteFromClipboard();
                    break;
                case "openLink":
                    OpenLink(message.Uri);
                    break;
                case "toolbar":
                    ActivateToolbarItem(message.Id, message.Checked);
                    break;
            }
        }

        void ActivateToolbarItem(string id, bool isChecked)
        {
            var index = IndexOfToolbarItem(id);
            if (index < 0) return;
            // The page flips a toggle before it reports it, so the host copy follows it; the host
            // can still overrule the new state by calling SetToolbarItem from the event.
            toolbarItems[index].Checked = isChecked;
            OnToolbarItemActivated(new TerminalToolbarItemEventArgs(id, isChecked));
        }

        int IndexOfToolbarItem(string id)
        {
            for (int i = 0; i < toolbarItems.Count; i++)
            {
                if (string.Equals(toolbarItems[i].Id, id, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        void CoreWebView2_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            Uri uri;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out uri) ||
                !string.Equals(uri.Host, VirtualHostName, StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
            }
        }

        void CoreWebView2_NewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            OpenLink(e.Uri);
        }

        void CoreWebView2_ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            Trace.TraceError("The terminal view process failed: {0} ({1})", e.ProcessFailedKind, e.Reason);
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                pageReady = false;
                ShowMessage("The terminal view stopped unexpectedly. Close and reopen the panel to restart it.", null);
            }
        }

        /// <summary>
        /// Asks the page to measure itself again. The page measures itself whenever its own
        /// size changes, but a resize while the browser is hidden, a move to a monitor with
        /// different scaling, or a reparent can leave the measurement stale. Requests are
        /// coalesced, so dragging the edge of the panel sends one request when the drag
        /// settles instead of one for every intermediate size.
        /// </summary>
        void ScheduleRefresh()
        {
            if (IsDisposed || Disposing || DesignMode || refreshTimer == null) return;
            refreshTimer.Stop();
            refreshTimer.Start();
        }

        void refreshTimer_Tick(object sender, EventArgs e)
        {
            refreshTimer.Stop();
            if (pageReady)
            {
                ExecuteScript("window.terminalHost.refresh()");
            }
        }

        void UpdateSize(int columns, int rows)
        {
            if (columns < 1 || rows < 1) return;
            this.columns = columns;
            this.rows = rows;
            var current = session;
            if (current != null && !current.HasExited)
            {
                current.Resize(columns, rows);
            }
        }

        void StartPendingProcess()
        {
            var request = pendingStart;
            pendingStart = null;
            StopSession();
            lock (outputLock)
            {
                pendingOutput.SetLength(0);
            }

            var newSession = new ConPtySession();
            newSession.Resize(columns, rows);
            newSession.OutputReceived += session_OutputReceived;
            newSession.Exited += session_Exited;
            session = newSession;

            // Full terminal reset, so a restarted process begins on a clean screen.
            EnqueueOutput(Encoding.ASCII.GetBytes("\u001bc"));
            try
            {
                newSession.Start(request.Application, request.Arguments, request.WorkingDirectory, request.Environment);
            }
            catch (Win32Exception ex)
            {
                Trace.TraceError("Failed to start '{0}': {1}", request.Application, ex.Message);
                session = null;
                newSession.Dispose();
                EnqueueOutput(Encoding.UTF8.GetBytes(
                    "\u001b[31mFailed to start " + request.Application + ": " + ex.Message + "\u001b[0m\r\n"));
            }
        }

        void StopSession()
        {
            var current = session;
            session = null;
            if (current != null)
            {
                current.OutputReceived -= session_OutputReceived;
                current.Exited -= session_Exited;
                current.Dispose();
            }
        }

        void session_OutputReceived(object sender, TerminalOutputEventArgs e)
        {
            if (sender == session)
            {
                EnqueueOutput(e.Data);
            }
        }

        void session_Exited(object sender, EventArgs e)
        {
            BeginInvokeIfAlive(delegate
            {
                var exited = sender as ConPtySession;
                if (exited == null || exited != session) return;
                exitCode = exited.ExitCode;
                EnqueueOutput(Encoding.UTF8.GetBytes(
                    "\r\n\u001b[90m[Process exited with code " + exitCode.ToString(CultureInfo.InvariantCulture) + "]\u001b[0m\r\n\u001b[?25l"));
                OnExited(EventArgs.Empty);
            });
        }

        /// <summary>
        /// Output arrives on the reader thread in many small chunks; chunks are coalesced and
        /// posted to the page with at most one pending flush on the user interface thread.
        /// </summary>
        void EnqueueOutput(byte[] data)
        {
            lock (outputLock)
            {
                pendingOutput.Write(data, 0, data.Length);
                if (flushScheduled) return;
                flushScheduled = true;
            }

            BeginInvokeIfAlive(FlushOutput);
        }

        void FlushOutput()
        {
            byte[] data;
            lock (outputLock)
            {
                flushScheduled = false;
                data = pendingOutput.ToArray();
                pendingOutput.SetLength(0);
            }

            if (data.Length > 0 && pageReady && webView.CoreWebView2 != null)
            {
                webView.CoreWebView2.PostWebMessageAsString(Convert.ToBase64String(data));
                OnOutputWritten(EventArgs.Empty);
            }
        }

        void BeginInvokeIfAlive(MethodInvoker method)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(method);
            }
            catch (InvalidOperationException)
            {
                // The window handle was destroyed while the control is being disposed.
            }
        }

        void ExecuteScript(string script)
        {
            if (webView.CoreWebView2 != null)
            {
                // Fire and forget: the result is not needed and failures surface in the page.
                _ = webView.CoreWebView2.ExecuteScriptAsync(script);
            }
        }

        void CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
            }
            catch (ExternalException ex)
            {
                Trace.TraceError("Failed to copy the terminal selection: {0}", ex.Message);
            }
        }

        void PasteFromClipboard()
        {
            string text;
            try
            {
                if (!Clipboard.ContainsText()) return;
                text = Clipboard.GetText();
            }
            catch (ExternalException ex)
            {
                Trace.TraceError("Failed to read the clipboard: {0}", ex.Message);
                return;
            }

            if (!string.IsNullOrEmpty(text))
            {
                ExecuteScript("window.terminalHost.paste(" + JavaScriptString.Quote(text) + ")");
            }
        }

        static void OpenLink(string link)
        {
            Uri uri;
            if (!Uri.TryCreate(link, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return;
            }

            try
            {
                Process.Start(uri.AbsoluteUri);
            }
            catch (Win32Exception ex)
            {
                Trace.TraceError("Failed to open '{0}': {1}", uri, ex.Message);
            }
        }

        void ShowMessage(string text, string link)
        {
            if (IsDisposed) return;
            webView.Visible = false;
            messageLabel.Text = text;
            messageLabel.LinkArea = link != null
                ? new LinkArea(text.IndexOf(link, StringComparison.Ordinal), link.Length)
                : new LinkArea(0, 0);
            messageLabel.Tag = link;
            messageLabel.Visible = true;
        }

        void messageLabel_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            OpenLink(messageLabel.Tag as string);
        }

        void ApplyHostColors()
        {
            var background = Color.FromArgb(byte.MaxValue, theme.Background);
            var foreground = Color.FromArgb(byte.MaxValue, theme.Foreground);
            BackColor = background;
            ForeColor = foreground;
            webView.BackColor = background;
            webView.DefaultBackgroundColor = background;
            messageLabel.BackColor = background;
            messageLabel.ForeColor = foreground;
            messageLabel.LinkColor = Color.FromArgb(byte.MaxValue, theme.BrightBlue);
            messageLabel.ActiveLinkColor = Color.FromArgb(byte.MaxValue, theme.BrightBlue);
            if (webView.CoreWebView2 != null)
            {
                webView.CoreWebView2.Profile.PreferredColorScheme = IsDark(background)
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
            }
        }

        static bool IsDark(Color color)
        {
            return 0.299 * color.R + 0.587 * color.G + 0.114 * color.B < 128;
        }

        static int GetWindowsBuildNumber()
        {
            // Environment.OSVersion is capped at Windows 8 for processes without a
            // compatibility manifest, so the build number is read from the registry.
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int build;
                var value = key?.GetValue("CurrentBuildNumber") as string;
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out build) ? build : 0;
            }
        }

        class StartRequest
        {
            public string Application;
            public string Arguments;
            public string WorkingDirectory;
            public IDictionary<string, string> Environment;
        }
    }
}
