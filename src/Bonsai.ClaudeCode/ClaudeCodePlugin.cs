using System;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using Bonsai.ClaudeCode;
using Bonsai.Design;

[assembly: EditorPlugin(typeof(ClaudeCodePlugin))]

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Adds a Claude Code command to the editor Tools menu which opens an embedded
    /// terminal running the Claude Code command line interface. The session connects to
    /// the Bonsai IDE bridge, so the active workflow is attached to every prompt.
    /// </summary>
    public class ClaudeCodePlugin : IEditorPlugin
    {
        Form editorForm;
        ToolStripSeparator menuSeparator;
        ToolStripMenuItem openClaudeMenuItem;
        ClaudeTerminalForm terminalForm;

        /// <inheritdoc/>
        public void Initialize(IServiceProvider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            editorForm = provider.GetService(typeof(ISynchronizeInvoke)) as Form;
            if (editorForm == null)
            {
                return;
            }

            var toolsMenu = FindToolsMenu(editorForm);
            if (toolsMenu == null)
            {
                return;
            }

            openClaudeMenuItem = new ToolStripMenuItem("Claude Code");
            openClaudeMenuItem.Click += delegate { ShowTerminal(); };
            menuSeparator = new ToolStripSeparator();
            toolsMenu.DropDownItems.Add(menuSeparator);
            toolsMenu.DropDownItems.Add(openClaudeMenuItem);
        }

        static ToolStripMenuItem FindToolsMenu(Form form)
        {
            var menuStrip = form.MainMenuStrip;
            if (menuStrip == null)
            {
                menuStrip = form.Controls.OfType<MenuStrip>().FirstOrDefault();
            }

            return menuStrip?.Items.OfType<ToolStripMenuItem>().FirstOrDefault(
                item => item.Text.Replace("&", string.Empty) == "Tools");
        }

        void ShowTerminal()
        {
            if (terminalForm == null || terminalForm.IsDisposed)
            {
                terminalForm = new ClaudeTerminalForm(Environment.CurrentDirectory);
                terminalForm.Owner = editorForm;
                terminalForm.Show();
            }
            else
            {
                terminalForm.Activate();
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (terminalForm != null && !terminalForm.IsDisposed)
            {
                terminalForm.Close();
            }

            openClaudeMenuItem?.Dispose();
            menuSeparator?.Dispose();
        }
    }
}
