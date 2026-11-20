using System.Linq;
using Bonsai.ClaudeCode.Terminal;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The model behind the panel toolbar: which items it offers, the text they carry, and the
    /// consent state it reads from and writes back to the editor.
    /// </summary>
    public class ClaudePanelToolbarTests
    {
        bool allowEdits;

        ClaudePanelToolbar CreateToolbar()
        {
            return new ClaudePanelToolbar(() => allowEdits, allow => allowEdits = allow);
        }

        static TerminalToolbarItem Item(ClaudePanelToolbar toolbar, string id)
        {
            return toolbar.Items.FirstOrDefault(item => item.Id == id);
        }

        [Fact]
        public void TheToolbarOffersTheConsentToggleTheSessionButtonsAndTheTwoLabels()
        {
            var toolbar = CreateToolbar();

            Assert.Equal(
                new[]
                {
                    ClaudePanelToolbar.AllowEditsId,
                    ClaudePanelToolbar.NewSessionId,
                    ClaudePanelToolbar.InterruptId,
                    ClaudePanelToolbar.ContextId,
                    ClaudePanelToolbar.StatusId,
                },
                toolbar.Items.Select(item => item.Id).ToArray());
            Assert.Equal(TerminalToolbarItemKind.Toggle, Item(toolbar, ClaudePanelToolbar.AllowEditsId).Kind);
            Assert.Equal(TerminalToolbarItemKind.Button, Item(toolbar, ClaudePanelToolbar.NewSessionId).Kind);
            Assert.Equal(TerminalToolbarItemKind.Label, Item(toolbar, ClaudePanelToolbar.ContextId).Kind);
        }

        [Fact]
        public void TheConsentToggleIsAbsentWhenTheEditorCannotServeTheLiveTools()
        {
            var toolbar = new ClaudePanelToolbar(null, null);

            Assert.Null(Item(toolbar, ClaudePanelToolbar.AllowEditsId));
            Assert.NotNull(Item(toolbar, ClaudePanelToolbar.NewSessionId));
            Assert.False(toolbar.Activate(ClaudePanelToolbar.AllowEditsId, true));
        }

        [Fact]
        public void TheConsentToggleShowsTheStateTheEditorAlreadyHolds()
        {
            allowEdits = true;
            var toolbar = CreateToolbar();

            Assert.True(Item(toolbar, ClaudePanelToolbar.AllowEditsId).Checked);
        }

        [Fact]
        public void RefreshReadsTheConsentStateAgainAndReportsOnlyAChange()
        {
            var toolbar = CreateToolbar();
            Assert.False(Item(toolbar, ClaudePanelToolbar.AllowEditsId).Checked);
            Assert.Null(toolbar.Refresh());

            allowEdits = true;
            var changed = toolbar.Refresh();

            Assert.NotNull(changed);
            Assert.Equal(ClaudePanelToolbar.AllowEditsId, changed.Id);
            Assert.True(changed.Checked);
            Assert.Null(toolbar.Refresh());
        }

        [Fact]
        public void ActivatingTheConsentToggleSwitchesEditingOnAndOffInTheEditor()
        {
            var toolbar = CreateToolbar();

            Assert.True(toolbar.Activate(ClaudePanelToolbar.AllowEditsId, true));
            Assert.True(allowEdits);
            Assert.True(Item(toolbar, ClaudePanelToolbar.AllowEditsId).Checked);

            Assert.True(toolbar.Activate(ClaudePanelToolbar.AllowEditsId, false));
            Assert.False(allowEdits);
            Assert.False(Item(toolbar, ClaudePanelToolbar.AllowEditsId).Checked);
        }

        [Fact]
        public void ActivationsOfOtherItemsAreLeftToThePanel()
        {
            var toolbar = CreateToolbar();

            Assert.False(toolbar.Activate(ClaudePanelToolbar.NewSessionId, false));
            Assert.False(toolbar.Activate("somethingElse", true));
            Assert.False(allowEdits);
        }

        [Fact]
        public void TheContextNamesTheWorkflowAndWhetherASelectionIsShared()
        {
            var toolbar = CreateToolbar();
            Assert.Equal("Untitled workflow", Item(toolbar, ClaudePanelToolbar.ContextId).Text);

            var changed = toolbar.SetContext("ticker.bonsai", hasSelection: false);
            Assert.Equal("ticker.bonsai", changed.Text);

            changed = toolbar.SetContext("ticker.bonsai", hasSelection: true);
            Assert.Equal("ticker.bonsai, selection shared", changed.Text);

            changed = toolbar.SetContext(null, hasSelection: false);
            Assert.Equal("Untitled workflow", changed.Text);
        }

        [Fact]
        public void TheContextReportsOnlyAChange()
        {
            var toolbar = CreateToolbar();
            toolbar.SetContext("ticker.bonsai", hasSelection: true);

            Assert.Null(toolbar.SetContext("ticker.bonsai", hasSelection: true));
        }

        [Fact]
        public void TheStatusShowsEachStateAndReportsOnlyAChange()
        {
            var toolbar = CreateToolbar();
            Assert.Equal("● Disconnected", Item(toolbar, ClaudePanelToolbar.StatusId).Text);
            Assert.Null(toolbar.SetStatus(ClaudeSessionStatus.Disconnected));

            Assert.Equal("● Connected", toolbar.SetStatus(ClaudeSessionStatus.Connected).Text);
            Assert.Equal("● Busy", toolbar.SetStatus(ClaudeSessionStatus.Busy).Text);
            Assert.Null(toolbar.SetStatus(ClaudeSessionStatus.Busy));
        }
    }
}
