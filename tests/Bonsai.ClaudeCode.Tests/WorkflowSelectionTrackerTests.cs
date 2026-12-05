using System;
using System.Linq;
using Bonsai.Design;
using Bonsai.Expressions;
using BonsaiMcp.Bridge.Ide;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The text shared with the session, as the selection tracker builds it from a real workflow
    /// decorated the way the editor decorates it, with and without the workflow watch. The editor
    /// is stood in for by a fake selection, a fake running state and a real command executor.
    /// Runs are started and stopped the way the editor raises them, without subscribing to the
    /// workflow, which is all the watch block needs to be present.
    /// </summary>
    public class WorkflowSelectionTrackerTests : IDisposable
    {
        const string FileName = "ticker.bonsai";

        readonly FakeEditorState editorState = new FakeEditorState();
        readonly FakeServiceProvider provider = new FakeServiceProvider();
        readonly FakeNodeSelection selection = new FakeNodeSelection();
        readonly CommandExecutor commandExecutor = new CommandExecutor();
        readonly ClaudePanelToolbar toolbar = new ClaudePanelToolbar(null, null);
        readonly WorkflowBuilder workflowBuilder;
        readonly WorkflowWatchListener listener;
        readonly WorkflowSelectionTracker tracker;
        string sharedText = string.Empty;
        bool sharedSelection;
        bool sharedWatch;
        int changeCount;

        public WorkflowSelectionTrackerTests()
        {
            var workflow = new ExpressionBuilderGraph();
            workflow.Add(new CombinatorBuilder { Combinator = new Bonsai.Reactive.Range { Count = 3 } });
            workflow.Add(new CombinatorBuilder { Combinator = new Bonsai.Reactive.Range { Count = 5 } });
            workflowBuilder = new WorkflowBuilder(workflow.ToInspectableGraph());
            provider.Add(typeof(IWorkflowEditorState), editorState);
            provider.Add(typeof(WorkflowBuilder), workflowBuilder);
            provider.Add(typeof(ExpressionBuilderGraph), workflowBuilder.Workflow);
            provider.Add(typeof(CommandExecutor), commandExecutor);
            listener = new WorkflowWatchListener(provider);
            tracker = new WorkflowSelectionTracker(selection, provider, listener, OnSelectionChanged);
        }

        public void Dispose()
        {
            tracker.Dispose();
            listener.Dispose();
            commandExecutor.Dispose();
            GC.SuppressFinalize(this);
        }

        void OnSelectionChanged(string text, bool hasSelection, bool hasWatch)
        {
            sharedText = text;
            sharedSelection = hasSelection;
            sharedWatch = hasWatch;
            changeCount++;
            toolbar.SetContext(FileName, hasSelection, hasWatch);
        }

        string Label
        {
            get { return toolbar.Items.Single(item => item.Id == ClaudePanelToolbar.ContextId).Text; }
        }

        void Select(params string[] nodePaths)
        {
            selection.Select(workflowBuilder.Workflow, nodePaths);
        }

        /// <summary>Builds the workflow and raises its start, as the editor does.</summary>
        void StartWorkflow()
        {
            workflowBuilder.Workflow.BuildObservable();
            editorState.Start();
        }

        /// <summary>The text the tracker shared before the watch existed, for the same selection.</summary>
        string SelectionAlone()
        {
            return WorkflowSelectionSerializer.Serialize(
                workflowBuilder.Workflow,
                selection.GetSelectedBuilders(),
                selection.SelectedNodePaths,
                null,
                IdeSelection.DefaultMaxLength);
        }

        static string[] Lines(string text)
        {
            return text.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
        }

        [Fact]
        public void WithTheWatchUnsharedTheTextIsTheSelectionAloneEvenWhileTheWorkflowRuns()
        {
            Select("0");
            StartWorkflow();

            tracker.Refresh();

            Assert.Equal(SelectionAlone(), sharedText);
            Assert.StartsWith("<!-- This is the 1 node currently selected", sharedText);
            Assert.DoesNotContain("Watch:", sharedText);
            Assert.True(sharedSelection);
            Assert.False(sharedWatch);
            Assert.False(listener.Enabled);
            Assert.False(listener.Listening);
            Assert.False(tracker.WatchTimerRunning);
            Assert.Equal(FileName + ", selection shared", Label);
        }

        [Fact]
        public void WithNothingSelectedAndTheWatchUnsharedNothingIsShared()
        {
            StartWorkflow();

            tracker.Refresh();

            Assert.Equal(0, changeCount);
            Assert.Equal(string.Empty, sharedText);
            Assert.False(sharedWatch);
            Assert.False(tracker.WatchTimerRunning);
        }

        [Fact]
        public void SharingTheWatchWhileTheWorkflowRunsAddsTheBlockAfterTheHeaderAtOnce()
        {
            Select("1");
            StartWorkflow();
            tracker.Refresh();
            var before = changeCount;

            tracker.ShareWatch = true;

            Assert.Equal(before + 1, changeCount);
            Assert.True(listener.Enabled);
            Assert.True(listener.Listening);
            var lines = Lines(sharedText);
            Assert.StartsWith("<!-- This is the 1 node currently selected", lines[0]);
            Assert.StartsWith("<!-- Watch: running, listening for ", lines[1]);
            Assert.Equal("1 Range: int, Ready, 0 values -->", lines[2]);
            Assert.StartsWith("<WorkflowBuilder", lines[3]);
            Assert.True(sharedSelection);
            Assert.True(sharedWatch);
            Assert.True(tracker.WatchTimerRunning);
            Assert.Equal(FileName + ", selection shared, watch shared", Label);
        }

        [Fact]
        public void SharingTheWatchBeforeAnyRunLeavesTheTextAsItWas()
        {
            Select("0");
            tracker.Refresh();
            var before = sharedText;

            tracker.ShareWatch = true;

            Assert.Equal(before, sharedText);
            Assert.Equal(SelectionAlone(), sharedText);
            Assert.False(sharedWatch);
            Assert.False(tracker.WatchTimerRunning);
            Assert.Equal(FileName + ", selection shared", Label);
        }

        [Fact]
        public void WithNothingSelectedTheBlockIsSharedAloneUnderAHeaderOfItsOwn()
        {
            tracker.ShareWatch = true;
            StartWorkflow();

            tracker.Refresh();

            var lines = Lines(sharedText);
            Assert.Equal(
                "<!-- No nodes are currently selected in the Bonsai editor, in the untitled workflow; " +
                "this is a watch reading of the workflow, not a line range of the file. -->",
                lines[0]);
            Assert.StartsWith("<!-- Watch: running, listening for ", lines[1]);
            Assert.EndsWith(" s -->", lines[1]);
            Assert.Equal(2, lines.Length);
            Assert.False(sharedSelection);
            Assert.True(sharedWatch);
            Assert.Equal(FileName + ", watch shared", Label);
        }

        [Fact]
        public void UnsharingTheWatchRemovesTheBlockAtOnceAndDisablesTheListener()
        {
            Select("0");
            tracker.ShareWatch = true;
            StartWorkflow();
            tracker.Refresh();
            Assert.True(sharedWatch);

            tracker.ShareWatch = false;

            Assert.Equal(SelectionAlone(), sharedText);
            Assert.False(sharedWatch);
            Assert.False(listener.Enabled);
            Assert.False(listener.Listening);
            Assert.False(tracker.WatchTimerRunning);
            Assert.Equal(FileName + ", selection shared", Label);
        }

        [Fact]
        public void TheWatchTimerRunsOnlyWhileTheWatchIsSharedAndTheWorkflowRuns()
        {
            Assert.False(tracker.WatchTimerRunning);
            tracker.ShareWatch = true;
            Assert.False(tracker.WatchTimerRunning);

            StartWorkflow();
            Assert.True(tracker.WatchTimerRunning);
            tracker.OnWatchTimerTick();
            Assert.True(tracker.WatchTimerRunning);

            editorState.Stop();
            Assert.False(tracker.WatchTimerRunning);
        }

        [Fact]
        public void TheTimerTickWhichFindsTheRunOverSharesTheFinalReadingAndStops()
        {
            Select("0");
            tracker.ShareWatch = true;
            StartWorkflow();
            tracker.OnWatchTimerTick();
            Assert.Contains("<!-- Watch: running, listening for ", sharedText);

            editorState.Stop();
            tracker.OnWatchTimerTick();

            Assert.Contains("<!-- Watch: stopped, listened for ", sharedText);
            Assert.False(tracker.WatchTimerRunning);
        }

        [Fact]
        public void StoppingTheWorkflowKeepsTheBlockOfTheLastRun()
        {
            Select("0");
            tracker.ShareWatch = true;
            StartWorkflow();
            editorState.Stop();

            tracker.Refresh();

            Assert.Contains("<!-- Watch: stopped, listened for ", sharedText);
            Assert.Contains(Environment.NewLine + "0 Range: int, Ready, 0 values -->" + Environment.NewLine, sharedText);
            Assert.True(sharedWatch);
            Assert.Equal(FileName + ", selection shared, watch shared", Label);
        }

        /// <summary>Executes a command which adds a node to the workflow, as the editor does.</summary>
        void AddNode()
        {
            var node = new InspectBuilder(new CombinatorBuilder { Combinator = new Bonsai.Reactive.Range { Count = 1 } });
            commandExecutor.Execute(
                () => workflowBuilder.Workflow.Add(node),
                () => workflowBuilder.Workflow.Remove(workflowBuilder.Workflow.Single(n => n.Value == node)));
        }

        /// <summary>Runs the workflow, stops it and shares the block of that run.</summary>
        void RunAndStop()
        {
            StartWorkflow();
            editorState.Stop();
            tracker.Refresh();
            Assert.True(sharedWatch);
        }

        [Fact]
        public void EditingTheStructureOfTheWorkflowRemovesTheBlockOfTheLastRun()
        {
            Select("0");
            tracker.ShareWatch = true;
            RunAndStop();

            AddNode();
            tracker.Refresh();

            Assert.Equal(SelectionAlone(), sharedText);
            Assert.False(sharedWatch);
            Assert.Equal(FileName + ", selection shared", Label);
        }

        [Fact]
        public void UndoingAStructuralEditRemovesTheBlockOfTheLastRun()
        {
            Select("0");
            AddNode();
            tracker.ShareWatch = true;
            RunAndStop();

            commandExecutor.Undo();
            tracker.Refresh();

            Assert.Equal(SelectionAlone(), sharedText);
            Assert.False(sharedWatch);
        }

        [Fact]
        public void OpeningAnotherWorkflowRemovesTheBlockOfTheLastRun()
        {
            tracker.ShareWatch = true;
            RunAndStop();

            // The editor serves a new workflow and clears the command history when it opens or
            // creates one.
            var workflow = new ExpressionBuilderGraph();
            workflow.Add(new CombinatorBuilder { Combinator = new Bonsai.Reactive.Range { Count = 3 } });
            var opened = new WorkflowBuilder(workflow.ToInspectableGraph());
            provider.Add(typeof(WorkflowBuilder), opened);
            provider.Add(typeof(ExpressionBuilderGraph), opened.Workflow);
            commandExecutor.Clear();
            tracker.Refresh();

            Assert.Equal(string.Empty, sharedText);
            Assert.False(sharedWatch);
            Assert.Equal(FileName, Label);
        }

        [Fact]
        public void NavigatingTheWorkflowKeepsTheBlockOfTheLastRun()
        {
            Select("0");
            tracker.ShareWatch = true;
            RunAndStop();
            var before = sharedText;

            // Going into or out of a group, or opening a workflow tab, is a command which changes
            // no node.
            commandExecutor.Execute(() => { }, () => { });
            commandExecutor.Undo();
            tracker.Refresh();

            Assert.Equal(before, sharedText);
            Assert.True(sharedWatch);
        }

        [Fact]
        public void ChangingAPropertyKeepsTheBlockOfTheLastRun()
        {
            Select("0");
            tracker.ShareWatch = true;
            RunAndStop();
            var range = (Bonsai.Reactive.Range)((CombinatorBuilder)ExpressionBuilder.Unwrap(workflowBuilder.Workflow[0].Value)).Combinator;

            commandExecutor.Execute(() => range.Count = 7, () => range.Count = 3);
            tracker.Refresh();

            Assert.Contains("<!-- Watch: stopped, listened for ", sharedText);
            Assert.True(sharedWatch);
        }

        [Fact]
        public void TheLineOfASelectedNodeCarriesTheSizeOfItsLastValue()
        {
            var running = OpenRangeToArray();
            selection.Select(running.Workflow, "1");
            tracker.ShareWatch = true;
            var observable = running.Workflow.BuildObservable();
            editorState.Start();
            tracker.Refresh();
            Assert.Equal(1, listener.ValueSizeSubscriptionCount);

            using (observable.Subscribe(unit => { }))
            {
                tracker.Refresh();

                var lines = Lines(sharedText);
                Assert.StartsWith("<!-- Watch: running, listening for ", lines[1]);
                Assert.Equal("1 ToArray: int[], Completed, 1 value, last value int[3] -->", lines[2]);
            }

            editorState.Stop();
            tracker.Refresh();

            Assert.Equal(0, listener.ValueSizeSubscriptionCount);
            Assert.StartsWith("<!-- Watch: stopped, listened for ", Lines(sharedText)[1]);
            Assert.Equal("1 ToArray: int[], Completed, 1 value, last value int[3] -->", Lines(sharedText)[2]);
        }

        [Fact]
        public void UntickingTheWatchOrDeselectingTheNodeReleasesItsOutput()
        {
            var running = OpenRangeToArray();
            selection.Select(running.Workflow, "1");
            tracker.ShareWatch = true;
            running.Workflow.BuildObservable();
            editorState.Start();
            tracker.Refresh();
            Assert.Equal(1, listener.ValueSizeSubscriptionCount);

            selection.Select(running.Workflow);
            tracker.Refresh();
            Assert.Equal(0, listener.ValueSizeSubscriptionCount);

            selection.Select(running.Workflow, "1");
            tracker.Refresh();
            Assert.Equal(1, listener.ValueSizeSubscriptionCount);

            tracker.ShareWatch = false;
            Assert.Equal(0, listener.ValueSizeSubscriptionCount);
            Assert.DoesNotContain("Watch:", sharedText);

            editorState.Stop();
        }

        [Fact]
        public void WithTheWatchUnsharedNoOutputIsSubscribedWhateverIsSelected()
        {
            var running = OpenRangeToArray();
            selection.Select(running.Workflow, "0", "1");
            running.Workflow.BuildObservable();
            editorState.Start();

            tracker.Refresh();

            Assert.True(sharedSelection);
            Assert.Equal(0, listener.ValueSizeSubscriptionCount);
            editorState.Stop();
        }

        /// <summary>
        /// Opens, in place of the default workflow, a workflow where a range of three numbers is
        /// connected to an operator which collects them into one array.
        /// </summary>
        WorkflowBuilder OpenRangeToArray()
        {
            var workflow = new ExpressionBuilderGraph();
            var range = workflow.Add(new CombinatorBuilder { Combinator = new Bonsai.Reactive.Range { Count = 3 } });
            var toArray = workflow.Add(new CombinatorBuilder { Combinator = new Bonsai.Reactive.ToArray() });
            workflow.AddEdge(range, toArray, new ExpressionBuilderArgument());
            var opened = new WorkflowBuilder(workflow.ToInspectableGraph());
            provider.Add(typeof(WorkflowBuilder), opened);
            provider.Add(typeof(ExpressionBuilderGraph), opened.Workflow);
            return opened;
        }

        [Fact]
        public void AChangeToTheCommandHistoryWhileTheWorkflowRunsKeepsTheRunningBlock()
        {
            tracker.ShareWatch = true;
            StartWorkflow();

            commandExecutor.Execute(() => { }, () => { });
            tracker.Refresh();

            Assert.Contains("<!-- Watch: running, listening for ", sharedText);
            Assert.True(sharedWatch);
        }

        [Fact]
        public void TheSharedTextStaysWithinTheLimitWithTheBlockKeptWhole()
        {
            var workflow = new ExpressionBuilderGraph();
            for (int i = 0; i < 40; i++)
            {
                workflow.Add(new CombinatorBuilder { Combinator = new Bonsai.Reactive.Range { Count = i } });
            }

            var inspectable = workflow.ToInspectableGraph();
            var builders = inspectable.Select(node => ExpressionBuilder.Unwrap(node.Value)).ToArray();
            var paths = Enumerable.Range(0, builders.Length).Select(i => i.ToString()).ToArray();
            var watchComment = "<!-- Watch: running, listening for 1.0 s" + Environment.NewLine + "0 Range: int, Ready, 0 values -->";
            const int maxLength = 4000;

            var full = WorkflowSelectionSerializer.Serialize(inspectable, builders, paths, FileName, int.MaxValue, watchComment);
            var text = WorkflowSelectionSerializer.Serialize(inspectable, builders, paths, FileName, maxLength, watchComment);

            Assert.True(full.Length > maxLength);
            Assert.True(text.Length <= maxLength);
            Assert.Equal(watchComment, string.Join(Environment.NewLine, Lines(text).Skip(1).Take(2)));
            Assert.Contains("<!-- Selection truncated to fit the size limit: showing ", text);
        }

        [Fact]
        public void TheBlockSharedAloneIsDroppedRatherThanExceedTheLimit()
        {
            var watchComment = "<!-- Watch: running, listening for 1.0 s -->";

            var text = WorkflowSelectionSerializer.SerializeWatch(FileName, watchComment, 2000);
            var tooLong = WorkflowSelectionSerializer.SerializeWatch(FileName, watchComment, 50);

            Assert.EndsWith(Environment.NewLine + watchComment, text);
            Assert.Equal(string.Empty, tooLong);
            Assert.Equal(string.Empty, WorkflowSelectionSerializer.SerializeWatch(FileName, null, 2000));
        }

        [Fact]
        public void WithoutAListenerTheWatchCannotBeShared()
        {
            using (var plain = new WorkflowSelectionTracker(selection, provider, null, (text, hasSelection, hasWatch) => { }))
            {
                plain.ShareWatch = true;

                Assert.False(plain.ShareWatch);
                Assert.False(listener.Enabled);
                Assert.False(plain.WatchTimerRunning);
            }
        }
    }
}
