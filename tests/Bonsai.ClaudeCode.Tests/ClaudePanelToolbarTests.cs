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

        bool shareWatch;
        int shareWatchReads;

        ClaudePanelToolbar CreateWatchToolbar()
        {
            return new ClaudePanelToolbar(
                () => allowEdits,
                allow => allowEdits = allow,
                () =>
                {
                    shareWatchReads++;
                    return shareWatch;
                },
                share => shareWatch = share);
        }

        [Fact]
        public void TheWatchToggleFollowsTheConsentToggle()
        {
            var toolbar = CreateWatchToolbar();

            Assert.Equal(
                new[]
                {
                    ClaudePanelToolbar.AllowEditsId,
                    ClaudePanelToolbar.ShareWatchId,
                    ClaudePanelToolbar.NewSessionId,
                    ClaudePanelToolbar.InterruptId,
                    ClaudePanelToolbar.ContextId,
                    ClaudePanelToolbar.StatusId,
                },
                toolbar.Items.Select(item => item.Id).ToArray());
            var toggle = Item(toolbar, ClaudePanelToolbar.ShareWatchId);
            Assert.Equal(TerminalToolbarItemKind.Toggle, toggle.Kind);
            Assert.Equal("Share workflow watch", toggle.Text);
        }

        [Fact]
        public void TheWatchToggleIsAbsentWhenTheEditorCannotServeTheWatch()
        {
            var toolbar = CreateToolbar();
            var withoutGetter = new ClaudePanelToolbar(() => allowEdits, allow => allowEdits = allow, null, share => shareWatch = share);
            var withoutSetter = new ClaudePanelToolbar(() => allowEdits, allow => allowEdits = allow, () => shareWatch, null);

            Assert.Null(Item(toolbar, ClaudePanelToolbar.ShareWatchId));
            Assert.Null(Item(withoutGetter, ClaudePanelToolbar.ShareWatchId));
            Assert.Null(Item(withoutSetter, ClaudePanelToolbar.ShareWatchId));
            Assert.False(toolbar.Activate(ClaudePanelToolbar.ShareWatchId, true));
            Assert.False(shareWatch);
        }

        [Fact]
        public void TheWatchToggleCanStandWithoutTheConsentToggle()
        {
            var toolbar = new ClaudePanelToolbar(null, null, () => shareWatch, share => shareWatch = share);

            Assert.Null(Item(toolbar, ClaudePanelToolbar.AllowEditsId));
            Assert.Equal(ClaudePanelToolbar.ShareWatchId, toolbar.Items[0].Id);
        }

        [Fact]
        public void NothingTicksTheWatchToggleButAnActivation()
        {
            var toolbar = CreateWatchToolbar();
            Assert.False(Item(toolbar, ClaudePanelToolbar.ShareWatchId).Checked);

            allowEdits = true;
            toolbar.Refresh();
            toolbar.Activate(ClaudePanelToolbar.AllowEditsId, true);
            toolbar.SetContext("ticker.bonsai", hasSelection: true, hasWatch: true);

            Assert.False(shareWatch);
            Assert.False(Item(toolbar, ClaudePanelToolbar.ShareWatchId).Checked);
        }

        [Fact]
        public void ActivatingTheWatchToggleSharesTheWatchAndStopsSharingIt()
        {
            var toolbar = CreateWatchToolbar();

            Assert.True(toolbar.Activate(ClaudePanelToolbar.ShareWatchId, true));
            Assert.True(shareWatch);
            Assert.True(Item(toolbar, ClaudePanelToolbar.ShareWatchId).Checked);
            Assert.False(allowEdits);

            Assert.True(toolbar.Activate(ClaudePanelToolbar.ShareWatchId, false));
            Assert.False(shareWatch);
            Assert.False(Item(toolbar, ClaudePanelToolbar.ShareWatchId).Checked);
        }

        [Fact]
        public void RefreshReadsTheWatchStateAgainAndReportsOnlyAChange()
        {
            var toolbar = CreateWatchToolbar();
            var reads = shareWatchReads;
            Assert.Null(toolbar.Refresh());
            Assert.Equal(reads + 1, shareWatchReads);

            shareWatch = true;
            var changed = toolbar.Refresh();

            Assert.NotNull(changed);
            Assert.Equal(ClaudePanelToolbar.ShareWatchId, changed.Id);
            Assert.True(changed.Checked);
            Assert.Null(toolbar.Refresh());
        }

        [Fact]
        public void TheContextSaysWhetherAWatchBlockIsShared()
        {
            var toolbar = CreateWatchToolbar();

            Assert.Equal("ticker.bonsai", toolbar.SetContext("ticker.bonsai", hasSelection: false, hasWatch: false).Text);
            Assert.Equal(
                "ticker.bonsai, selection shared, watch shared",
                toolbar.SetContext("ticker.bonsai", hasSelection: true, hasWatch: true).Text);
            Assert.Equal("ticker.bonsai, watch shared", toolbar.SetContext("ticker.bonsai", hasSelection: false, hasWatch: true).Text);
            Assert.Equal("Untitled workflow, watch shared", toolbar.SetContext(null, hasSelection: false, hasWatch: true).Text);
            Assert.Equal("ticker.bonsai, selection shared", toolbar.SetContext("ticker.bonsai", hasSelection: true).Text);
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
