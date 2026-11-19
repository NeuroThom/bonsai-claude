using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Bonsai.ClaudeCode;
using Bonsai.Design;
using BonsaiMcp.Bridge.Mcp;

[assembly: EditorPlugin(typeof(ClaudeCodePlugin))]

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Adds a Claude Code command to the editor Tools menu which toggles a docked panel
    /// running the Claude Code command line interface, and hosts the Claude Code IDE bridge
    /// inside the editor process. The session connects to the bridge, so the open workflow,
    /// and the workflow XML of any selected nodes, is attached to every prompt without any
    /// external daemon.
    /// </summary>
    public class ClaudeCodePlugin : IEditorPlugin
    {
        const string ToolWindowTitle = "Claude Code";
        const string ShowPanelText = "Show Panel";
        const string AllowEditsText = "Allow workflow edits";

        // Services added to the editor after the plugin extension point are held as delegates
        // and disposables, never as fields of their own types, so this class still loads on
        // editors that predate them.
        Form editorForm;
        Action<string, Control> showToolWindow;
        Action<Control> hideToolWindow;
        IDisposable themeTracker;
        bool darkTheme = true;
        EditorIdeBridge ideBridge;
        IDisposable selectionTracker;
        IDisposable liveWorkflowService;
        IReadOnlyList<ToolDefinition> liveWorkflowTools;
        Action<bool> setAllowEdits;
        bool allowedEditsOnce;
        ToolStripSeparator menuSeparator;
        ToolStripSeparator claudeMenuSeparator;
        ToolStripMenuItem claudeMenuItem;
        ToolStripMenuItem showPanelMenuItem;
        ToolStripMenuItem allowEditsMenuItem;
        ClaudeCodeView view;
        Form floatingForm;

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

            try
            {
                themeTracker = CreateThemeTracker(provider, OnThemeChanged);
            }
            catch (TypeLoadException ex)
            {
                // Editors built before the theme service existed cannot resolve it; the panel
                // then keeps the dark terminal theme.
                Trace.TraceWarning("{0}", ex.Message);
            }

            try
            {
                InitializeToolWindowService(provider);
            }
            catch (TypeLoadException ex)
            {
                // Editors built before the tool window service existed cannot resolve it; the
                // panel then opens in a floating window.
                Trace.TraceWarning("{0}", ex.Message);
            }

            try
            {
                InitializeLiveWorkflowService(provider);
            }
            catch (TypeLoadException ex)
            {
                // Editors built before the workflow editing service existed cannot resolve it; the
                // bridge then serves the IDE protocol alone and live editing is unavailable.
                Trace.TraceWarning("{0}", ex.Message);
            }

            try
            {
                ideBridge = new EditorIdeBridge(editorForm, liveWorkflowTools);
            }
            catch (HttpListenerException ex)
            {
                // Without a bridge the terminal still works, only without the editor context.
                Trace.TraceError("{0}", ex);
            }

            if (ideBridge != null)
            {
                try
                {
                    selectionTracker = CreateSelectionTracker(provider, ideBridge);
                }
                catch (TypeLoadException ex)
                {
                    // Editors built before the selection service existed cannot resolve it;
                    // the bridge then keeps sending the open workflow without a selection.
                    Trace.TraceWarning("{0}", ex.Message);
                }
            }

            var toolsMenu = FindToolsMenu(editorForm);
            if (toolsMenu == null)
            {
                return;
            }

            claudeMenuItem = new ToolStripMenuItem(ToolWindowTitle);
            showPanelMenuItem = new ToolStripMenuItem(ShowPanelText);
            showPanelMenuItem.Click += delegate { ToggleView(); };
            claudeMenuItem.DropDownItems.Add(showPanelMenuItem);
            if (setAllowEdits != null)
            {
                allowEditsMenuItem = new ToolStripMenuItem(AllowEditsText);
                allowEditsMenuItem.CheckOnClick = true;
                allowEditsMenuItem.Click += allowEditsMenuItem_Click;
                claudeMenuSeparator = new ToolStripSeparator();
                claudeMenuItem.DropDownItems.Add(claudeMenuSeparator);
                claudeMenuItem.DropDownItems.Add(allowEditsMenuItem);
            }

            menuSeparator = new ToolStripSeparator();
            toolsMenu.DropDownItems.Add(menuSeparator);
            toolsMenu.DropDownItems.Add(claudeMenuItem);
        }

        // Kept out of line for the same reason as CreateSelectionTracker.
        [MethodImpl(MethodImplOptions.NoInlining)]
        void InitializeLiveWorkflowService(IServiceProvider provider)
        {
            var editingService = provider.GetService(typeof(IWorkflowEditingService)) as IWorkflowEditingService;
            if (editingService == null)
            {
                return;
            }

            var service = new LiveWorkflowService(editingService, provider, editorForm);
            liveWorkflowService = service;
            liveWorkflowTools = LiveWorkflowTools.Create(service);
            setAllowEdits = allow => service.AllowEdits = allow;
        }

        void allowEditsMenuItem_Click(object sender, EventArgs e)
        {
            setAllowEdits(allowEditsMenuItem.Checked);
        }

        /// <summary>
        /// Allows live edits the first time the user opens the panel in this editor, and only then,
        /// so that the choice survives closing the panel but never survives a restart.
        /// </summary>
        void AllowEditsOnce()
        {
            if (allowEditsMenuItem == null || allowedEditsOnce)
            {
                return;
            }

            allowedEditsOnce = true;
            allowEditsMenuItem.Checked = true;
            setAllowEdits(true);
        }

        // Kept out of line so a missing selection service type surfaces as a TypeLoadException
        // when this method is compiled, inside the caller's try block.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static IDisposable CreateSelectionTracker(IServiceProvider provider, EditorIdeBridge ideBridge)
        {
            var selectionService = provider.GetService(typeof(IWorkflowSelectionService)) as IWorkflowSelectionService;
            if (selectionService == null)
            {
                return null;
            }

            return new WorkflowSelectionTracker(selectionService, provider, ideBridge.UpdateSelection);
        }

        // Kept out of line for the same reason as CreateSelectionTracker.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static IDisposable CreateThemeTracker(IServiceProvider provider, Action<bool> themeChanged)
        {
            var themeService = provider.GetService(typeof(IEditorThemeService)) as IEditorThemeService;
            if (themeService == null)
            {
                return null;
            }

            return new EditorThemeTracker(themeService, themeChanged);
        }

        // Kept out of line for the same reason as CreateSelectionTracker.
        [MethodImpl(MethodImplOptions.NoInlining)]
        void InitializeToolWindowService(IServiceProvider provider)
        {
            var toolWindowService = provider.GetService(typeof(IEditorToolWindowService)) as IEditorToolWindowService;
            if (toolWindowService != null)
            {
                showToolWindow = toolWindowService.ShowToolWindow;
                hideToolWindow = toolWindowService.HideToolWindow;
            }
        }

        void OnThemeChanged(bool dark)
        {
            darkTheme = dark;
            view?.ApplyTheme(dark);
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

        bool IsViewShowing
        {
            get
            {
                // A docked view stays inside its tool window while hidden, or behind another
                // tab, so only its effective visibility tells whether the user can see it.
                return view != null && view.Visible;
            }
        }

        void ToggleView()
        {
            if (IsViewShowing)
            {
                HideView();
            }
            else ShowView();
        }

        void ShowView()
        {
            AllowEditsOnce();
            if (view == null)
            {
                view = new ClaudeCodeView(ideBridge?.Port);
                view.ApplyTheme(darkTheme);
            }

            if (!view.IsSessionActive)
            {
                view.StartSession();
            }

            if (showToolWindow != null)
            {
                showToolWindow(ToolWindowTitle, view);
            }
            else ShowFloatingForm();

            view.FocusTerminal();
        }

        void HideView()
        {
            if (floatingForm != null)
            {
                floatingForm.Hide();
            }
            else hideToolWindow(view);
        }

        /// <summary>
        /// Editors without the tool window service host the view in a floating window owned
        /// by the editor, which hides instead of closing so the session survives.
        /// </summary>
        void ShowFloatingForm()
        {
            if (floatingForm == null)
            {
                floatingForm = new Form();
                floatingForm.Text = ToolWindowTitle;
                floatingForm.ClientSize = new Size(960, 600);
                floatingForm.MinimumSize = new Size(400, 300);
                floatingForm.ShowInTaskbar = false;
                view.Dock = DockStyle.Fill;
                floatingForm.Controls.Add(view);
                floatingForm.FormClosing += floatingForm_FormClosing;
                floatingForm.Show(editorForm);
            }
            else
            {
                floatingForm.Show();
                floatingForm.Activate();
            }
        }

        void floatingForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                floatingForm.Hide();
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (floatingForm != null)
            {
                floatingForm.FormClosing -= floatingForm_FormClosing;
                floatingForm.Dispose();
                floatingForm = null;
            }

            view?.Dispose();
            view = null;
            allowEditsMenuItem?.Dispose();
            claudeMenuSeparator?.Dispose();
            showPanelMenuItem?.Dispose();
            claudeMenuItem?.Dispose();
            menuSeparator?.Dispose();
            themeTracker?.Dispose();
            themeTracker = null;
            selectionTracker?.Dispose();
            selectionTracker = null;
            ideBridge?.Dispose();
            ideBridge = null;
            liveWorkflowService?.Dispose();
            liveWorkflowService = null;
        }
    }
}
