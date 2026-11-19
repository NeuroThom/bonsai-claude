using System;
using System.Linq;
using System.Windows.Forms;

namespace Bonsai.ClaudeCode.Terminal.Harness
{
    static class Program
    {
        /// <summary>
        /// Runs the harness. With no arguments it starts powershell.exe; with --claude it starts
        /// the Claude Code command line, passing on any remaining arguments; otherwise the first
        /// argument is the application and the rest its arguments.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string application = "powershell.exe";
            string arguments = "-NoLogo";
            if (args.Length > 0 && args[0] == "--claude")
            {
                application = ClaudeLocator.FindClaude();
                arguments = string.Join(" ", args.Skip(1));
                if (application == null)
                {
                    MessageBox.Show("claude.exe was not found.", "Terminal harness");
                    return;
                }
            }
            else if (args.Length > 0)
            {
                application = args[0];
                arguments = string.Join(" ", args.Skip(1));
            }

            Application.Run(new HarnessForm(application, arguments));
        }
    }
}
