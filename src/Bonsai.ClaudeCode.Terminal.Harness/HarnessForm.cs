using System;
using System.Drawing;
using System.Windows.Forms;

namespace Bonsai.ClaudeCode.Terminal.Harness
{
    /// <summary>
    /// Represents a form hosting a <see cref="TerminalControl"/> for manual testing, with a
    /// theme toggle, a float toggle which re-parents the live terminal, and two host menu shortcuts (Ctrl+C and F5, as in the Bonsai editor) which
    /// must not fire while the terminal has the keyboard focus.
    /// </summary>
    class HarnessForm : Form
    {
        readonly TerminalControl terminal;
        readonly ToolStripButton themeButton;
        readonly ToolStripButton floatButton;
        readonly ToolStripLabel statusLabel;
        Form floatingForm;
        readonly string application;
        readonly string arguments;
        bool darkTheme = true;

        public HarnessForm(string application, string arguments)
        {
            this.application = application;
            this.arguments = arguments;
            Text = "Terminal harness: " + application;
            ClientSize = new Size(1000, 600);

            var menu = new MenuStrip();
            var hostMenu = new ToolStripMenuItem("Host");
            var copyItem = new ToolStripMenuItem("Host copy");
            copyItem.ShortcutKeys = Keys.Control | Keys.C;
            copyItem.Click += (sender, e) => ReportHostShortcut("Ctrl+C");
            var startItem = new ToolStripMenuItem("Host start");
            startItem.ShortcutKeys = Keys.F5;
            startItem.Click += (sender, e) => ReportHostShortcut("F5");
            hostMenu.DropDownItems.Add(copyItem);
            hostMenu.DropDownItems.Add(startItem);
            menu.Items.Add(hostMenu);

            var toolStrip = new ToolStrip();
            toolStrip.GripStyle = ToolStripGripStyle.Hidden;
            themeButton = new ToolStripButton("Light theme");
            themeButton.Click += themeButton_Click;
            var restartButton = new ToolStripButton("Restart");
            restartButton.Click += (sender, e) => StartTerminalProcess();
            floatButton = new ToolStripButton("Float");
            floatButton.Click += floatButton_Click;
            statusLabel = new ToolStripLabel("Starting");
            toolStrip.Items.Add(themeButton);
            toolStrip.Items.Add(restartButton);
            toolStrip.Items.Add(floatButton);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(statusLabel);

            terminal = new TerminalControl();
            terminal.Dock = DockStyle.Fill;
            terminal.Exited += terminal_Exited;

            Controls.Add(terminal);
            Controls.Add(toolStrip);
            Controls.Add(menu);
            MainMenuStrip = menu;
            ActiveControl = terminal;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            StartTerminalProcess();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Let an open floating form close along with its owner, disposing the terminal.
            floatingForm = null;
            base.OnFormClosing(e);
        }

        void StartTerminalProcess()
        {
            terminal.StartProcess(application, arguments, Environment.CurrentDirectory);
            statusLabel.Text = "Running";
            terminal.FocusTerminal();
        }

        void themeButton_Click(object sender, EventArgs e)
        {
            darkTheme = !darkTheme;
            terminal.ApplyTheme(darkTheme ? TerminalTheme.Dark : TerminalTheme.Light);
            themeButton.Text = darkTheme ? "Light theme" : "Dark theme";
            terminal.FocusTerminal();
        }

        /// <summary>
        /// Moves the live terminal between this form and a floating form, the way a docking
        /// host re-parents a tool window, to check the WebView2 survives the move.
        /// </summary>
        void floatButton_Click(object sender, EventArgs e)
        {
            if (floatingForm == null)
            {
                floatingForm = new Form();
                floatingForm.Text = "Floating terminal";
                floatingForm.ClientSize = new Size(700, 400);
                floatingForm.StartPosition = FormStartPosition.Manual;
                floatingForm.Location = new Point(Right + 8, Top);
                floatingForm.FormClosing += (s, args) =>
                {
                    if (floatingForm != null)
                    {
                        args.Cancel = true;
                        floatButton.PerformClick();
                    }
                };
                floatingForm.Controls.Add(terminal);
                floatingForm.Show(this);
                floatButton.Text = "Dock";
            }
            else
            {
                var form = floatingForm;
                floatingForm = null;
                Controls.Add(terminal);
                terminal.BringToFront();
                form.Close();
                floatButton.Text = "Float";
            }

            terminal.FocusTerminal();
        }

        void terminal_Exited(object sender, EventArgs e)
        {
            statusLabel.Text = "Exited with code " + terminal.ExitCode;
        }

        void ReportHostShortcut(string shortcut)
        {
            statusLabel.Text = "Host shortcut " + shortcut + " fired at " + DateTime.Now.ToLongTimeString();
        }
    }
}
