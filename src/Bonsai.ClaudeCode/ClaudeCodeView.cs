using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Bonsai.ClaudeCode.Terminal;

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
            "CLAUDE_CODE_CHILD_SESSION",
            "CLAUDE_CODE_MESSAGING_SOCKET",
            "CLAUDE_CODE_MESSAGING_TOKEN",
            "CLAUDE_CODE_ENTRYPOINT"
        };

        readonly int? bridgePort;
        readonly TerminalControl terminal;
        readonly Label messageLabel;
        bool sessionActive;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClaudeCodeView"/> class, using the dark
        /// theme until <see cref="ApplyTheme"/> is called.
        /// </summary>
        /// <param name="bridgePort">
        /// The port of the IDE bridge hosted by the editor, or <see langword="null"/> if the
        /// bridge is not running.
        /// </param>
        public ClaudeCodeView(int? bridgePort)
        {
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
            ApplyTheme(darkTheme: true);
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
            // saving off (the CLAUDE_CODE_CHILD_SESSION marker), so they are removed.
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

        /// <summary>
        /// Applies the dark or light terminal theme to match the editor color theme.
        /// </summary>
        /// <param name="darkTheme">
        /// <see langword="true"/> to apply the dark theme; <see langword="false"/> to apply the
        /// light theme.
        /// </param>
        public void ApplyTheme(bool darkTheme)
        {
            var theme = darkTheme ? TerminalTheme.Dark : TerminalTheme.Light;
            terminal.ApplyTheme(theme);
            BackColor = Color.FromArgb(byte.MaxValue, theme.Background);
            ForeColor = Color.FromArgb(byte.MaxValue, theme.Foreground);
            messageLabel.BackColor = BackColor;
            messageLabel.ForeColor = ForeColor;
        }

        void terminal_Exited(object sender, EventArgs e)
        {
            sessionActive = false;
        }
    }
}
