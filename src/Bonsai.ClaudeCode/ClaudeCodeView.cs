using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Bonsai.ClaudeCode.Terminal;
using Bonsai.Design;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Represents the Claude Code panel: an embedded terminal running the Claude Code command
    /// line interface, connected to the IDE bridge hosted by the editor and following the
    /// editor color theme.
    /// </summary>
    class ClaudeCodeView : UserControl
    {
        const string SsePortVariable = "CLAUDE_CODE_SSE_PORT";
        const string IdeIntegrationVariable = "ENABLE_IDE_INTEGRATION";
        static readonly string[] InheritedSessionVariables = new[]
        {
            "CLAUDECODE",
            "CLAUDE_CODE_SESSION_ID",
            "CLAUDE_CODE_MESSAGING_SOCKET",
            "CLAUDE_CODE_ENTRYPOINT"
        };

        readonly IEditorThemeService themeService;
        readonly int? bridgePort;
        readonly TerminalControl terminal;
        readonly Label messageLabel;
        bool sessionActive;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClaudeCodeView"/> class.
        /// </summary>
        /// <param name="themeService">
        /// The editor theme service, or <see langword="null"/> to always use the dark theme.
        /// </param>
        /// <param name="bridgePort">
        /// The port of the IDE bridge hosted by the editor, or <see langword="null"/> if the
        /// bridge is not running.
        /// </param>
        public ClaudeCodeView(IEditorThemeService themeService, int? bridgePort)
        {
            this.themeService = themeService;
            this.bridgePort = bridgePort;
            terminal = new TerminalControl();
            terminal.Dock = DockStyle.Fill;
            terminal.Exited += terminal_Exited;
            messageLabel = new Label();
            messageLabel.Dock = DockStyle.Fill;
            messageLabel.TextAlign = ContentAlignment.MiddleCenter;
            messageLabel.Padding = new Padding(16);
            messageLabel.Visible = false;
            Controls.Add(terminal);
            Controls.Add(messageLabel);
            ApplyTheme();
            if (themeService != null)
            {
                themeService.ThemeChanged += themeService_ThemeChanged;
            }
        }

        /// <summary>
        /// Gets a value indicating whether a Claude Code session is starting or running.
        /// </summary>
        public bool IsSessionActive
        {
            get { return sessionActive; }
        }

        /// <summary>
        /// Starts a Claude Code session in the current directory of the editor, which is the
        /// folder of the open workflow. The session is pointed at the editor IDE bridge so it
        /// connects automatically.
        /// </summary>
        public void StartSession()
        {
            var claudePath = ClaudeLocator.FindClaude();
            if (claudePath == null)
            {
                terminal.Visible = false;
                messageLabel.Text = "claude.exe was not found. Install Claude Code or set the " +
                    ClaudeLocator.ExeEnvironmentVariable + " environment variable.";
                messageLabel.Visible = true;
                return;
            }

            // Without a bridge the inherited port is removed, so the session never connects
            // to another IDE, for example a VS Code instance that launched the editor.
            var environment = new Dictionary<string, string>();
            environment[SsePortVariable] = bridgePort.HasValue
                ? bridgePort.Value.ToString(CultureInfo.InvariantCulture)
                : null;
            environment[IdeIntegrationVariable] = "true";

            // A session inheriting these from a Claude Code session that started the editor
            // believes it is a nested child session and, among other things, turns transcript
            // saving off, so they are removed.
            foreach (var variable in InheritedSessionVariables)
            {
                environment[variable] = null;
            }

            messageLabel.Visible = false;
            terminal.Visible = true;
            terminal.StartProcess(claudePath, "--ide", Environment.CurrentDirectory, environment);
            sessionActive = true;
        }

        /// <summary>
        /// Moves the keyboard focus into the terminal.
        /// </summary>
        public void FocusTerminal()
        {
            terminal.FocusTerminal();
        }

        void ApplyTheme()
        {
            var dark = themeService == null || themeService.ActiveTheme == EditorColorTheme.Dark;
            var theme = dark ? TerminalTheme.Dark : TerminalTheme.Light;
            terminal.ApplyTheme(theme);
            BackColor = Color.FromArgb(byte.MaxValue, theme.Background);
            ForeColor = Color.FromArgb(byte.MaxValue, theme.Foreground);
            messageLabel.BackColor = BackColor;
            messageLabel.ForeColor = ForeColor;
        }

        void themeService_ThemeChanged(object sender, EventArgs e)
        {
            ApplyTheme();
        }

        void terminal_Exited(object sender, EventArgs e)
        {
            sessionActive = false;
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing && themeService != null)
            {
                themeService.ThemeChanged -= themeService_ThemeChanged;
            }

            base.Dispose(disposing);
        }
    }
}
