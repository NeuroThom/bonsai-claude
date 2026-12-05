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

        /// <summary>The identifier of the toggle which shares the workflow watch.</summary>
        public const string ShareWatchId = "shareWatch";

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

        /// <summary>The text of the toggle which shares the workflow watch.</summary>
        const string ShareWatchText = "Share workflow watch";

        /// <summary>The text added to the context label while a watch block is shared.</summary>
        const string WatchText = ", watch shared";

        readonly Func<bool> getAllowEdits;
        readonly Action<bool> setAllowEdits;

        /// <summary>
        /// Reads whether the workflow watch is shared, or <see langword="null"/> if the toggle is
        /// not shown.
        /// </summary>
        readonly Func<bool> getShareWatch;

        /// <summary>
        /// Shares the workflow watch or stops sharing it, or <see langword="null"/> if the toggle
        /// is not shown.
        /// </summary>
        readonly Action<bool> setShareWatch;

        readonly TerminalToolbarItem allowEditsItem;

        /// <summary>
        /// The toggle which shares the workflow watch, or <see langword="null"/> if it is not shown.
        /// </summary>
        readonly TerminalToolbarItem shareWatchItem;

        readonly TerminalToolbarItem contextItem;
        readonly TerminalToolbarItem statusItem;
        readonly ReadOnlyCollection<TerminalToolbarItem> items;
        string workflowName;
        bool hasSelection;

        /// <summary>
        /// A value indicating whether the shared text holds a watch block.
        /// </summary>
        bool hasWatch;

        ClaudeSessionStatus status;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClaudePanelToolbar"/> class without the
        /// toggle which shares the workflow watch.
        /// </summary>
        /// <param name="getAllowEdits">
        /// Reads whether the editor currently allows workflow edits, or <see langword="null"/> if
        /// this editor cannot serve the live workflow tools, in which case the toggle is not shown.
        /// </param>
        /// <param name="setAllowEdits">
        /// Allows or refuses workflow edits, or <see langword="null"/> as above.
        /// </param>
        public ClaudePanelToolbar(Func<bool> getAllowEdits, Action<bool> setAllowEdits)
            : this(getAllowEdits, setAllowEdits, null, null)
        {
        }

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
        /// <param name="getShareWatch">
        /// Reads whether the workflow watch is shared, or <see langword="null"/> if this editor
        /// cannot serve the workflow watch, in which case its toggle is not shown.
        /// </param>
        /// <param name="setShareWatch">
        /// Shares the workflow watch or stops sharing it, or <see langword="null"/> as above.
        /// </param>
        public ClaudePanelToolbar(
            Func<bool> getAllowEdits,
            Action<bool> setAllowEdits,
            Func<bool> getShareWatch,
            Action<bool> setShareWatch)
        {
            this.getAllowEdits = getAllowEdits;
            this.setAllowEdits = setAllowEdits;
            this.getShareWatch = getShareWatch;
            this.setShareWatch = setShareWatch;
            var list = new List<TerminalToolbarItem>();
            if (getAllowEdits != null && setAllowEdits != null)
            {
                allowEditsItem = new TerminalToolbarItem(
                    AllowEditsId, TerminalToolbarItemKind.Toggle, AllowEditsText);
                allowEditsItem.Checked = getAllowEdits();
                list.Add(allowEditsItem);
            }

            if (getShareWatch != null && setShareWatch != null)
            {
                shareWatchItem = new TerminalToolbarItem(
                    ShareWatchId, TerminalToolbarItemKind.Toggle, ShareWatchText);
                shareWatchItem.Checked = getShareWatch();
                list.Add(shareWatchItem);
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
        /// Reads the consent state, and whether the workflow watch is shared, from the editor
        /// again, so each toggle shows what the editor really holds rather than what the panel
        /// last saw.
        /// </summary>
        /// <remarks>
        /// The watch is shared or not only through its own toggle, whose activation already
        /// records the new state, so at most the consent toggle is found changed in practice.
        /// </remarks>
        /// <returns>
        /// The first toggle whose state changed, in toolbar order, otherwise <see langword="null"/>.
        /// </returns>
        public TerminalToolbarItem Refresh()
        {
            var changed = default(TerminalToolbarItem);
            if (allowEditsItem != null)
            {
                var allowed = getAllowEdits();
                if (allowed != allowEditsItem.Checked)
                {
                    allowEditsItem.Checked = allowed;
                    changed = allowEditsItem;
                }
            }

            if (shareWatchItem != null)
            {
                var shared = getShareWatch();
                if (shared != shareWatchItem.Checked)
                {
                    shareWatchItem.Checked = shared;
                    changed = changed ?? shareWatchItem;
                }
            }

            return changed;
        }

        /// <summary>
        /// Names the workflow the session is attached to, and says whether the nodes selected in
        /// it are being shared.
        /// </summary>
        /// <param name="fileName">
        /// The file name of the open workflow, or <see langword="null"/> if it is untitled.
        /// </param>
        /// <param name="hasSelection">Whether a selection is being shared with the session.</param>
        /// <param name="hasWatch">Whether a watch block is being shared with the session.</param>
        /// <returns>The context label if its text changed, otherwise <see langword="null"/>.</returns>
        public TerminalToolbarItem SetContext(string fileName, bool hasSelection, bool hasWatch = false)
        {
            workflowName = fileName;
            this.hasSelection = hasSelection;
            this.hasWatch = hasWatch;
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
        /// is the consent toggle or the toggle which shares the workflow watch.
        /// </summary>
        /// <param name="id">The identifier of the activated item.</param>
        /// <param name="isChecked">The state of the item after the activation.</param>
        /// <returns><see langword="true"/> if the activation was handled.</returns>
        public bool Activate(string id, bool isChecked)
        {
            if (allowEditsItem != null && id == AllowEditsId)
            {
                allowEditsItem.Checked = isChecked;
                setAllowEdits(isChecked);
                return true;
            }

            if (shareWatchItem != null && id == ShareWatchId)
            {
                shareWatchItem.Checked = isChecked;
                setShareWatch(isChecked);
                return true;
            }

            return false;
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
            var text = hasSelection ? name + SelectionText : name;
            return hasWatch ? text + WatchText : text;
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
