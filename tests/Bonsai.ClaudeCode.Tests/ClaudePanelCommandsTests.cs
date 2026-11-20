using System;
using System.Collections.Generic;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The agreement between the panel and the commands which open it: the editor toolbar button
    /// and the Tools menu item both toggle the panel, and both are drawn checked exactly while
    /// the panel is on screen, however the panel came to be shown or hidden.
    /// </summary>
    public class ClaudePanelCommandsTests
    {
        /// <summary>
        /// A stand in for the panel, which is on screen or not, and which can be made to ignore a
        /// request to hide the way a panel pinned away as an auto hidden tab does.
        /// </summary>
        sealed class FakePanel
        {
            public bool Showing { get; set; }

            public bool IgnoreHide { get; set; }

            public int ShowCalls { get; private set; }

            public int HideCalls { get; private set; }

            public void Show()
            {
                ShowCalls++;
                Showing = true;
            }

            public void Hide()
            {
                HideCalls++;
                if (!IgnoreHide)
                {
                    Showing = false;
                }
            }
        }

        /// <summary>A stand in for one command, which records every state it was drawn in.</summary>
        sealed class FakeCommand
        {
            public List<bool> States { get; } = new List<bool>();

            public bool Checked
            {
                get { return States[States.Count - 1]; }
            }

            public void SetChecked(bool value)
            {
                States.Add(value);
            }
        }

        readonly FakePanel panel = new FakePanel();
        readonly FakeCommand toolbarButton = new FakeCommand();
        readonly FakeCommand menuItem = new FakeCommand();

        ClaudePanelCommands CreateCommands()
        {
            var commands = new ClaudePanelCommands(() => panel.Showing, panel.Show, panel.Hide);
            commands.Add(toolbarButton.SetChecked);
            commands.Add(menuItem.SetChecked);
            return commands;
        }

        [Fact]
        public void ACommandAddedWhileThePanelIsHiddenIsDrawnUnchecked()
        {
            CreateCommands();

            Assert.False(toolbarButton.Checked);
            Assert.False(menuItem.Checked);
        }

        [Fact]
        public void ACommandAddedWhileThePanelIsOpenIsDrawnCheckedRightAway()
        {
            panel.Showing = true;

            var commands = CreateCommands();

            Assert.True(commands.Checked);
            Assert.True(toolbarButton.Checked);
            Assert.True(menuItem.Checked);
        }

        [Fact]
        public void TogglingAClosedPanelShowsItAndChecksEveryCommand()
        {
            var commands = CreateCommands();

            commands.Toggle();

            Assert.Equal(1, panel.ShowCalls);
            Assert.Equal(0, panel.HideCalls);
            Assert.True(panel.Showing);
            Assert.True(commands.Checked);
            Assert.True(toolbarButton.Checked);
            Assert.True(menuItem.Checked);
        }

        [Fact]
        public void TogglingAnOpenPanelHidesItAndUnchecksEveryCommand()
        {
            panel.Showing = true;
            var commands = CreateCommands();

            commands.Toggle();

            Assert.Equal(1, panel.HideCalls);
            Assert.Equal(0, panel.ShowCalls);
            Assert.False(panel.Showing);
            Assert.False(commands.Checked);
            Assert.False(toolbarButton.Checked);
            Assert.False(menuItem.Checked);
        }

        [Fact]
        public void TogglingTwiceLeavesThePanelAndEveryCommandWhereTheyStarted()
        {
            var commands = CreateCommands();

            commands.Toggle();
            commands.Toggle();

            Assert.False(panel.Showing);
            Assert.False(commands.Checked);
            Assert.False(toolbarButton.Checked);
            Assert.False(menuItem.Checked);
        }

        [Fact]
        public void ClosingThePanelFromItsCaptionUnchecksEveryCommandOnTheNextRefresh()
        {
            var commands = CreateCommands();
            commands.Toggle();

            panel.Showing = false;
            commands.Refresh();

            Assert.False(commands.Checked);
            Assert.False(toolbarButton.Checked);
            Assert.False(menuItem.Checked);
        }

        [Fact]
        public void APanelClosedFromItsCaptionIsOpenedAgainByTheNextToggle()
        {
            var commands = CreateCommands();
            commands.Toggle();
            panel.Showing = false;
            commands.Refresh();

            commands.Toggle();

            Assert.Equal(2, panel.ShowCalls);
            Assert.True(panel.Showing);
            Assert.True(toolbarButton.Checked);
            Assert.True(menuItem.Checked);
        }

        [Fact]
        public void APanelRebuiltByAThemeSwitchLeavesEveryCommandCheckedAgain()
        {
            var commands = CreateCommands();
            commands.Toggle();

            // The editor closes every tool window, swaps the theme and reopens them, which the
            // panel reports as going off screen and coming back.
            panel.Showing = false;
            commands.Refresh();
            panel.Showing = true;
            commands.Refresh();

            Assert.True(commands.Checked);
            Assert.True(toolbarButton.Checked);
            Assert.True(menuItem.Checked);
        }

        [Fact]
        public void RefreshingWithNothingChangedLeavesEveryCommandAlone()
        {
            var commands = CreateCommands();
            commands.Toggle();
            var drawn = toolbarButton.States.Count;

            // The editor goes idle constantly, so a refresh which changes nothing has to cost
            // nothing: no command is drawn again.
            for (int i = 0; i < 50; i++)
            {
                commands.Refresh();
            }

            Assert.Equal(drawn, toolbarButton.States.Count);
            Assert.True(commands.Checked);
        }

        [Fact]
        public void APanelWhichGoesOffScreenWithoutSayingSoIsCaughtByTheNextRefresh()
        {
            var commands = CreateCommands();
            commands.Toggle();

            // Closing the panel from its own caption takes it off screen without raising anything
            // on it, so nothing but a refresh can notice.
            panel.Showing = false;
            commands.Refresh();

            Assert.False(toolbarButton.Checked);
            Assert.False(menuItem.Checked);
        }

        [Fact]
        public void ACommandFollowsThePanelRatherThanTheRequestWhenThePanelRefusesToHide()
        {
            panel.Showing = true;
            panel.IgnoreHide = true;
            var commands = CreateCommands();

            commands.Toggle();

            Assert.Equal(1, panel.HideCalls);
            Assert.True(commands.Checked);
            Assert.True(toolbarButton.Checked);
            Assert.True(menuItem.Checked);
        }

        [Fact]
        public void EveryCommandIsDrawnInTheSameStateAfterAnyRouteToTheSamePanel()
        {
            var commands = CreateCommands();

            commands.Toggle();
            commands.Toggle();
            commands.Toggle();
            panel.Showing = false;
            commands.Refresh();

            Assert.Equal(toolbarButton.States, menuItem.States);
        }

        [Fact]
        public void TheCommandsRefuseToBeBuiltWithoutAPanel()
        {
            Assert.Throws<ArgumentNullException>(
                () => new ClaudePanelCommands(null, panel.Show, panel.Hide));
            Assert.Throws<ArgumentNullException>(
                () => new ClaudePanelCommands(() => panel.Showing, null, panel.Hide));
            Assert.Throws<ArgumentNullException>(
                () => new ClaudePanelCommands(() => panel.Showing, panel.Show, null));
            Assert.Throws<ArgumentNullException>(
                () => new ClaudePanelCommands(() => panel.Showing, panel.Show, panel.Hide).Add(null));
        }
    }

    /// <summary>
    /// The image the plugin puts on its editor toolbar button, which has to be the shape and the
    /// kind of image the editor toolbar draws.
    /// </summary>
    public class ToolbarIconTests
    {
        [Fact]
        public void TheToolbarImageIsASixteenPixelBitmapWithAnAlphaChannel()
        {
            using (var image = ToolbarIcon.Create())
            {
                Assert.Equal(16, image.Width);
                Assert.Equal(16, image.Height);
                Assert.Equal(System.Drawing.Imaging.PixelFormat.Format32bppArgb, image.PixelFormat);
            }
        }

        [Fact]
        public void TheToolbarImageIsDrawnForTheLightThemeWhichTheDarkRendererInverts()
        {
            using (var image = (System.Drawing.Bitmap)ToolbarIcon.Create())
            {
                var opaque = 0;
                var total = 0;
                for (int y = 0; y < image.Height; y++)
                {
                    for (int x = 0; x < image.Width; x++)
                    {
                        var pixel = image.GetPixel(x, y);
                        if (pixel.A == 0)
                        {
                            continue;
                        }

                        opaque++;
                        total += pixel.R + pixel.G + pixel.B;
                    }
                }

                // Something is drawn, and what is drawn is dark enough to read on the light
                // toolbar, which is what the editor inverts to draw it on the dark one.
                Assert.True(opaque > 0);
                Assert.True(total / (opaque * 3) < 96);
            }
        }

        [Fact]
        public void EachToolbarImageIsIndependentOfTheLast()
        {
            var first = ToolbarIcon.Create();
            first.Dispose();

            using (var second = ToolbarIcon.Create())
            {
                Assert.Equal(16, second.Width);
            }
        }
    }
}
