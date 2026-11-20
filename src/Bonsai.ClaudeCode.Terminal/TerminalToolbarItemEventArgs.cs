using System;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Provides data for the <see cref="TerminalControl.ToolbarItemActivated"/> event.
    /// </summary>
    public class TerminalToolbarItemEventArgs : EventArgs
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TerminalToolbarItemEventArgs"/> class.
        /// </summary>
        /// <param name="id">The identifier of the item which was activated.</param>
        /// <param name="isChecked">The checked state of the item after the activation.</param>
        public TerminalToolbarItemEventArgs(string id, bool isChecked)
        {
            Id = id;
            Checked = isChecked;
        }

        /// <summary>
        /// Gets the identifier of the item which was activated.
        /// </summary>
        public string Id { get; private set; }

        /// <summary>
        /// Gets the checked state of the item after the activation. The value is meaningful only
        /// for a <see cref="TerminalToolbarItemKind.Toggle"/>.
        /// </summary>
        public bool Checked { get; private set; }
    }
}
