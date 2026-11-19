using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Hosts the Claude Code command line interface in an embedded console. The console is
    /// created by conhost.exe, the classic host which is never redirected to Windows Terminal,
    /// and its window is re-parented into the form client area once it appears.
    /// </summary>
    public class ClaudeTerminalForm : Form
    {
        const int EmbedPollInterval = 100;
        const int EmbedPollMaxAttempts = 100;

        readonly string workingDirectory;
        readonly Label statusLabel;
        readonly Timer embedTimer;
        Process process;
        DateTime processStartTime;
        IntPtr consoleWindow;
        int embedAttempts;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClaudeTerminalForm"/> class which
        /// runs Claude Code in the specified working directory.
        /// </summary>
        /// <param name="workingDirectory">The working directory of the Claude Code session.</param>
        public ClaudeTerminalForm(string workingDirectory)
        {
            this.workingDirectory = workingDirectory;
            Text = "Claude Code";
            ClientSize = new Size(960, 600);
            MinimumSize = new Size(400, 300);
            statusLabel = new Label();
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.TextAlign = ContentAlignment.MiddleCenter;
            statusLabel.Text = "Starting Claude Code...";
            Controls.Add(statusLabel);
            embedTimer = new Timer();
            embedTimer.Interval = EmbedPollInterval;
            embedTimer.Tick += embedTimer_Tick;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            try
            {
                StartClaude();
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Failed to start Claude Code: " + ex.Message;
            }
        }

        void StartClaude()
        {
            var claudePath = ClaudeLocator.FindClaude();
            if (claudePath == null)
            {
                statusLabel.Text = "claude.exe was not found. Install Claude Code or set the "
                    + ClaudeLocator.ExeEnvironmentVariable + " environment variable.";
                return;
            }

            var startInfo = new ProcessStartInfo();
            startInfo.FileName = "conhost.exe";
            startInfo.Arguments = "\"" + claudePath + "\" --ide";
            startInfo.WorkingDirectory = workingDirectory;
            startInfo.UseShellExecute = true;
            startInfo.WindowStyle = ProcessWindowStyle.Minimized;
            processStartTime = DateTime.Now;
            process = Process.Start(startInfo);
            embedAttempts = 0;
            embedTimer.Start();
        }

        void embedTimer_Tick(object sender, EventArgs e)
        {
            if (++embedAttempts > EmbedPollMaxAttempts)
            {
                embedTimer.Stop();
                statusLabel.Text = "The Claude Code console window never appeared.";
                return;
            }

            var window = FindConsoleWindow();
            if (window != IntPtr.Zero)
            {
                embedTimer.Stop();
                EmbedConsoleWindow(window);
            }
        }

        /// <summary>
        /// The console window may be owned by the conhost process or associated with the
        /// claude child process, depending on how the host hands the session off, so both
        /// are polled and recently started claude processes are matched by start time.
        /// </summary>
        IntPtr FindConsoleWindow()
        {
            if (process != null)
            {
                process.Refresh();
                if (!process.HasExited && process.MainWindowHandle != IntPtr.Zero)
                {
                    return process.MainWindowHandle;
                }
            }

            foreach (var candidate in Process.GetProcessesByName("claude"))
            {
                using (candidate)
                {
                    try
                    {
                        if (candidate.StartTime >= processStartTime.AddSeconds(-1) &&
                            candidate.MainWindowHandle != IntPtr.Zero)
                        {
                            return candidate.MainWindowHandle;
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                    }
                }
            }

            return IntPtr.Zero;
        }

        void EmbedConsoleWindow(IntPtr window)
        {
            consoleWindow = window;
            NativeMethods.SetParent(window, Handle);
            var style = NativeMethods.GetWindowLong(window, NativeMethods.GWL_STYLE);
            style &= ~(NativeMethods.WS_POPUP | NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME |
                       NativeMethods.WS_SYSMENU | NativeMethods.WS_MINIMIZEBOX | NativeMethods.WS_MAXIMIZEBOX);
            style |= NativeMethods.WS_CHILD;
            NativeMethods.SetWindowLong(window, NativeMethods.GWL_STYLE, style);
            NativeMethods.ShowWindow(window, NativeMethods.SW_RESTORE);
            AttachConsoleInput(true);
            ResizeConsoleWindow();
            statusLabel.Visible = false;
            NativeMethods.SetFocus(window);
        }

        /// <summary>
        /// Keyboard input only reaches a re-parented window of another process while the two
        /// threads share an input queue, so the form thread attaches to the console thread for
        /// the lifetime of the embedding.
        /// </summary>
        void AttachConsoleInput(bool attach)
        {
            if (consoleWindow == IntPtr.Zero) return;
            var consoleThread = NativeMethods.GetWindowThreadProcessId(consoleWindow, out _);
            if (consoleThread != 0)
            {
                NativeMethods.AttachThreadInput(NativeMethods.GetCurrentThreadId(), consoleThread, attach);
            }
        }

        void ResizeConsoleWindow()
        {
            if (consoleWindow != IntPtr.Zero)
            {
                NativeMethods.MoveWindow(consoleWindow, 0, 0, ClientSize.Width, ClientSize.Height, true);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ResizeConsoleWindow();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (consoleWindow != IntPtr.Zero)
            {
                NativeMethods.SetFocus(consoleWindow);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            embedTimer.Stop();
            embedTimer.Dispose();
            AttachConsoleInput(false);
            consoleWindow = IntPtr.Zero;
            if (process != null)
            {
                KillProcessTree(process);
                process.Dispose();
                process = null;
            }

            base.OnFormClosed(e);
        }

        /// <summary>
        /// Process.Kill on .NET Framework cannot kill the process tree, and conhost leaves
        /// the claude child running, so the tree is terminated through taskkill.
        /// </summary>
        static void KillProcessTree(Process process)
        {
            try
            {
                if (process.HasExited) return;
                var killInfo = new ProcessStartInfo();
                killInfo.FileName = "taskkill.exe";
                killInfo.Arguments = "/PID " + process.Id + " /T /F";
                killInfo.UseShellExecute = false;
                killInfo.CreateNoWindow = true;
                using (var killer = Process.Start(killInfo))
                {
                    killer.WaitForExit(5000);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        }
    }
}
