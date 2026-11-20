using System;
using System.Collections.Generic;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Keeps every command which opens the Claude Code panel agreeing with the panel itself. The
    /// editor toolbar button and the Tools menu item both toggle the panel, and both are drawn
    /// checked exactly while the panel is on screen.
    /// </summary>
    /// <remarks>
    /// The panel appears and disappears in ways no command can see, and in ways the panel itself
    /// does not report: closing it from its own caption takes it off screen without raising any
    /// event on it, and an editor theme switch tears the whole dock layout down and builds it
    /// again. So no command keeps a state of its own, and nothing here waits to be told. Every
    /// command is refreshed from the panel whenever the editor goes idle, which is after anything
    /// the user has just done, and the panel is the one thing that knows whether it is visible.
    /// </remarks>
    sealed class ClaudePanelCommands
    {
        readonly Func<bool> isPanelShowing;
        readonly Action showPanel;
        readonly Action hidePanel;
        readonly List<Action<bool>> commands = new List<Action<bool>>();

        /// <summary>
        /// Initializes a new instance of the <see cref="ClaudePanelCommands"/> class.
        /// </summary>
        /// <param name="isPanelShowing">Reads whether the panel is on screen.</param>
        /// <param name="showPanel">Shows the panel.</param>
        /// <param name="hidePanel">Hides the panel.</param>
        public ClaudePanelCommands(Func<bool> isPanelShowing, Action showPanel, Action hidePanel)
        {
            this.isPanelShowing = isPanelShowing ?? throw new ArgumentNullException(nameof(isPanelShowing));
            this.showPanel = showPanel ?? throw new ArgumentNullException(nameof(showPanel));
            this.hidePanel = hidePanel ?? throw new ArgumentNullException(nameof(hidePanel));
        }

        /// <summary>
        /// Gets the state the commands are drawn in, which is whether the panel was on screen the
        /// last time they were refreshed.
        /// </summary>
        public bool Checked { get; private set; }

        /// <summary>
        /// Adds a command whose checked state follows the panel, and draws it in the state of the
        /// panel right away, so a command added while the panel is already open is not stale.
        /// </summary>
        /// <param name="setChecked">Draws the command checked or unchecked.</param>
        public void Add(Action<bool> setChecked)
        {
            if (setChecked == null)
            {
                throw new ArgumentNullException(nameof(setChecked));
            }

            commands.Add(setChecked);
            Checked = isPanelShowing();
            setChecked(Checked);
        }

        /// <summary>
        /// Hides the panel if it is on screen and shows it if it is not, then draws every command
        /// in the state the panel ended up in.
        /// </summary>
        public void Toggle()
        {
            if (isPanelShowing())
            {
                hidePanel();
            }
            else
            {
                showPanel();
            }

            Refresh();
        }

        /// <summary>
        /// Reads whether the panel is on screen and draws every command to match. The editor calls
        /// this whenever it goes idle, so it returns without touching a command unless the panel
        /// has appeared or disappeared since the last call.
        /// </summary>
        public void Refresh()
        {
            var showing = isPanelShowing();
            if (showing == Checked)
            {
                return;
            }

            Checked = showing;
            for (int i = 0; i < commands.Count; i++)
            {
                commands[i](Checked);
            }
        }
    }
}
