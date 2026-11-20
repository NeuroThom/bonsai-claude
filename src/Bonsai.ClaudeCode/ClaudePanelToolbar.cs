using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Bonsai.ClaudeCode.Terminal;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Describes the state of the session shown by the panel status indicator.
    /// </summary>
    enum ClaudeSessionStatus
    {
        /// <summary>No session is running, or the session has not reached the editor bridge.</summary>
        Disconnected,

        /// <summary>A session is running and connected to the editor bridge.</summary>
        Connected,

        /// <summary>A connected session is working, which it shows by writing to the terminal.</summary>
        Busy
    }

    /// <summary>
    /// The model behind the toolbar of the Claude Code panel: the items it shows, the text each
    /// one carries, and what activating one does. The consent toggle is wired to the live
    /// workflow service through delegates, the same way the plugin holds every editor service,
    /// so this class loads on editors which do not have that service.
    /// </summary>
    /// <remarks>
    /// The model outlives the panel, which is created when the panel is first shown and keeps
    /// the context and the consent state it already knows. Each mutator returns the item it
    /// changed, so the caller pushes only that item to the terminal, or null when nothing changed.
    /// </remarks>
    sealed class ClaudePanelToolbar
    {
        /// <summary>The identifier of the workflow editing consent toggle.</summary>
        public const string AllowEditsId = "allowEdits";

        /// <summary>The identifier of the button which starts a new session.</summary>
        public const string NewSessionId = "newSession";

        /// <summary>The identifier of the button which interrupts the session.</summary>
        public const string InterruptId = "interrupt";

        /// <summary>The identifier of the label naming the workflow the session is attached to.</summary>
        public const string ContextId = "context";

        /// <summary>The identifier of the session status label.</summary>
        public const string StatusId = "status";

        const string AllowEditsText = "Allow workflow edits";
        const string NewSessionText = "New session";
        const string InterruptText = "Interrupt";
        const string UntitledText = "Untitled workflow";
        const string SelectionText = ", selection shared";
        const string StatusGlyph = "● ";

        readonly Func<bool> getAllowEdits;
        readonly Action<bool> setAllowEdits;
        readonly TerminalToolbarItem allowEditsItem;
        readonly TerminalToolbarItem contextItem;
        readonly TerminalToolbarItem statusItem;
        readonly ReadOnlyCollection<TerminalToolbarItem> items;
        string workflowName;
        bool hasSelection;
        ClaudeSessionStatus status;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClaudePanelToolbar"/> class.
        /// </summary>
        /// <param name="getAllowEdits">
        /// Reads whether the editor currently allows workflow edits, or <see langword="null"/> if
        /// this editor cannot serve the live workflow tools, in which case the toggle is not shown.
        /// </param>
        /// <param name="setAllowEdits">
        /// Allows or refuses workflow edits, or <see langword="null"/> as above.
        /// </param>
        public ClaudePanelToolbar(Func<bool> getAllowEdits, Action<bool> setAllowEdits)
        {
            this.getAllowEdits = getAllowEdits;
            this.setAllowEdits = setAllowEdits;
            var list = new List<TerminalToolbarItem>();
            if (getAllowEdits != null && setAllowEdits != null)
            {
                allowEditsItem = new TerminalToolbarItem(
                    AllowEditsId, TerminalToolbarItemKind.Toggle, AllowEditsText);
                allowEditsItem.Checked = getAllowEdits();
                list.Add(allowEditsItem);
            }

            list.Add(new TerminalToolbarItem(NewSessionId, TerminalToolbarItemKind.Button, NewSessionText));
            list.Add(new TerminalToolbarItem(InterruptId, TerminalToolbarItemKind.Button, InterruptText));
            contextItem = new TerminalToolbarItem(ContextId, TerminalToolbarItemKind.Label, ContextText());
            list.Add(contextItem);
            statusItem = new TerminalToolbarItem(StatusId, TerminalToolbarItemKind.Label, StatusText());
            list.Add(statusItem);
            items = new ReadOnlyCollection<TerminalToolbarItem>(list);
        }

        /// <summary>
        /// Gets the items of the toolbar, in the order they are shown in.
        /// </summary>
        public IList<TerminalToolbarItem> Items
        {
            get { return items; }
        }

        /// <summary>
        /// Reads the consent state from the editor again, so the toggle shows what the service
        /// really holds rather than what the panel last saw.
        /// </summary>
        /// <returns>The toggle if its state changed, otherwise <see langword="null"/>.</returns>
        public TerminalToolbarItem Refresh()
        {
            if (allowEditsItem == null)
            {
                return null;
            }

            var allowed = getAllowEdits();
            if (allowed == allowEditsItem.Checked)
            {
                return null;
            }

            allowEditsItem.Checked = allowed;
            return allowEditsItem;
        }

        /// <summary>
        /// Names the workflow the session is attached to, and says whether the nodes selected in
        /// it are being shared.
        /// </summary>
        /// <param name="fileName">
        /// The file name of the open workflow, or <see langword="null"/> if it is untitled.
        /// </param>
        /// <param name="hasSelection">Whether a selection is being shared with the session.</param>
        /// <returns>The context label if its text changed, otherwise <see langword="null"/>.</returns>
        public TerminalToolbarItem SetContext(string fileName, bool hasSelection)
        {
            workflowName = fileName;
            this.hasSelection = hasSelection;
            return Retext(contextItem, ContextText());
        }

        /// <summary>
        /// Sets the state shown by the status indicator.
        /// </summary>
        /// <param name="status">The state of the session.</param>
        /// <returns>The status label if its text changed, otherwise <see langword="null"/>.</returns>
        public TerminalToolbarItem SetStatus(ClaudeSessionStatus status)
        {
            this.status = status;
            return Retext(statusItem, StatusText());
        }

        /// <summary>
        /// Carries out the activation of a toolbar item the panel does not handle itself, which
        /// today is the consent toggle alone.
        /// </summary>
        /// <param name="id">The identifier of the activated item.</param>
        /// <param name="isChecked">The state of the item after the activation.</param>
        /// <returns><see langword="true"/> if the activation was handled.</returns>
        public bool Activate(string id, bool isChecked)
        {
            if (allowEditsItem == null || id != AllowEditsId)
            {
                return false;
            }

            allowEditsItem.Checked = isChecked;
            setAllowEdits(isChecked);
            return true;
        }

        static TerminalToolbarItem Retext(TerminalToolbarItem item, string text)
        {
            if (item.Text == text)
            {
                return null;
            }

            item.Text = text;
            return item;
        }

        string ContextText()
        {
            var name = string.IsNullOrEmpty(workflowName) ? UntitledText : workflowName;
            return hasSelection ? name + SelectionText : name;
        }

        string StatusText()
        {
            switch (status)
            {
                case ClaudeSessionStatus.Connected: return StatusGlyph + "Connected";
                case ClaudeSessionStatus.Busy: return StatusGlyph + "Busy";
                default: return StatusGlyph + "Disconnected";
            }
        }
    }
}
