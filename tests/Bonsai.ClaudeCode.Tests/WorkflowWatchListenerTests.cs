using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Xml;
using Bonsai.Design;
using Bonsai.Expressions;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The watch listener against real workflows, built from Bonsai.Core operators, decorated the
    /// way the editor decorates them, and run here. The editor is stood in for by a fake running
    /// state, raised in the order the editor raises it, and a fake service provider which serves
    /// the open workflow.
    /// </summary>
    public class WorkflowWatchListenerTests : IDisposable
    {
        static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

        readonly FakeEditorState editorState = new FakeEditorState();
        readonly FakeServiceProvider provider = new FakeServiceProvider();
        readonly WorkflowWatchListener listener;
        readonly List<string> temporaryFiles = new List<string>();

        public WorkflowWatchListenerTests()
        {
            provider.Add(typeof(IWorkflowEditorState), editorState);
            listener = new WorkflowWatchListener(provider);
            listener.Enabled = true;
        }

        public void Dispose()
        {
            listener.Dispose();
            foreach (var path in temporaryFiles)
            {
                File.Delete(path);
            }

            GC.SuppressFinalize(this);
        }

        #region Workflows

        static ExpressionBuilder RangeOf(int count)
        {
            return new CombinatorBuilder { Combinator = new Bonsai.Reactive.Range { Count = count } };
        }

        static ExpressionBuilder SourceOf(Func<IObservable<int>> generate)
        {
            return new CombinatorBuilder { Combinator = new TestSource(generate) };
        }

        static ExpressionBuilder ArraysOf(Func<IObservable<double[]>> generate)
        {
            return new CombinatorBuilder { Combinator = new TestArraySource(generate) };
        }

        static ExpressionBuilder ObjectsOf(Func<IObservable<object>> generate)
        {
            return new CombinatorBuilder { Combinator = new TestObjectSource(generate) };
        }

        static ExpressionBuilderGraph Workflow(params ExpressionBuilder[] builders)
        {
            var workflow = new ExpressionBuilderGraph();
            foreach (var builder in builders)
            {
                workflow.Add(builder);
            }

            return workflow;
        }

        /// <summary>A group holding a source connected to the group output.</summary>
        static GroupWorkflowBuilder GroupOf(ExpressionBuilder source)
        {
            var nested = new ExpressionBuilderGraph();
            var sourceNode = nested.Add(source);
            var outputNode = nested.Add(new WorkflowOutputBuilder());
            nested.AddEdge(sourceNode, outputNode, new ExpressionBuilderArgument());
            return new GroupWorkflowBuilder(nested);
        }

        /// <summary>Opens the workflow in the fake editor, decorated as the editor decorates it.</summary>
        WorkflowBuilder Open(ExpressionBuilderGraph workflow)
        {
            var workflowBuilder = new WorkflowBuilder(workflow.ToInspectableGraph());
            provider.Add(typeof(WorkflowBuilder), workflowBuilder);
            return workflowBuilder;
        }

        /// <summary>
        /// Builds the open workflow, raises the start the way the editor does, between the build
        /// and the subscription, and subscribes.
        /// </summary>
        TestRun Start(WorkflowBuilder workflowBuilder)
        {
            var observable = workflowBuilder.Workflow.BuildObservable();
            editorState.Start();
            return new TestRun(observable);
        }

        /// <summary>Runs the open workflow to its end and stops it, as the editor does.</summary>
        void RunToEnd(WorkflowBuilder workflowBuilder)
        {
            using (var run = Start(workflowBuilder))
            {
                run.WaitForEnd();
            }

            editorState.Stop();
        }

        static InspectBuilder NodeAt(WorkflowBuilder workflowBuilder, string path)
        {
            return WorkflowNodePaths.GetInspectBuilders(workflowBuilder).Single(entry => entry.Key == path).Value;
        }

        static WorkflowWatchNodeReading ReadingAt(WorkflowWatchReading reading, string path)
        {
            return reading.Nodes.Single(node => node.Path == path);
        }

        string WriteIncludedWorkflow(ExpressionBuilderGraph workflow)
        {
            var path = Path.Combine(Path.GetTempPath(), "watch-include-" + Guid.NewGuid().ToString("N") + ".bonsai");
            using (var writer = XmlWriter.Create(path, new XmlWriterSettings { Indent = true }))
            {
                WorkflowBuilder.Serializer.Serialize(writer, new WorkflowBuilder(workflow));
            }

            temporaryFiles.Add(path);
            return path;
        }

        #endregion

        #region Termination

        [Fact]
        public void ASequenceThatCompletesIsCountedAndReportsCompleted()
        {
            var workflowBuilder = Open(Workflow(RangeOf(5)));

            using (var run = Start(workflowBuilder))
            {
                run.WaitForEnd();
                var node = ReadingAt(listener.GetReading(), "0");

                Assert.Equal("Range", node.Name);
                Assert.Equal("int", node.ObservableType);
                Assert.True(node.PublishNotifications);
                Assert.Equal(WorkflowWatchStatus.Completed, node.Status);
                Assert.Equal(1, node.SubscribeCount);
                Assert.Equal(5, node.OnNextCount);
                Assert.Equal(0, node.OnErrorCount);
                Assert.Equal(1, node.OnCompletedCount);
                Assert.Equal(1, node.UnsubscribeCount);
                Assert.True(node.Rate > 0);
                Assert.NotNull(node.TimeSinceLastValue);
                Assert.Null(node.ErrorType);
                Assert.Null(node.ErrorMessage);
            }

            editorState.Stop();
        }

        [Fact]
        public void ASequenceThatFailsReportsErrorWithTheTypeNameAndMessage()
        {
            var workflowBuilder = Open(Workflow(
                SourceOf(() => Observable.Throw<int>(new InvalidOperationException("The camera was disconnected.")))));

            RunToEnd(workflowBuilder);
            var node = ReadingAt(listener.GetReading(), "0");

            Assert.Equal(WorkflowWatchStatus.Error, node.Status);
            Assert.Equal(1, node.OnErrorCount);
            Assert.Equal(0, node.OnCompletedCount);
            Assert.Equal(1, node.UnsubscribeCount);
            Assert.Equal("InvalidOperationException", node.ErrorType);
            Assert.Equal("The camera was disconnected.", node.ErrorMessage);
        }

        [Fact]
        public void ASequenceDisposedBeforeItEndsReportsCanceled()
        {
            var workflowBuilder = Open(Workflow(SourceOf(() => Observable.Never<int>())));

            var run = Start(workflowBuilder);
            var active = ReadingAt(listener.GetReading(), "0");
            run.Dispose();
            var canceled = ReadingAt(listener.GetReading(), "0");
            editorState.Stop();

            Assert.Equal(WorkflowWatchStatus.Active, active.Status);
            Assert.Null(active.TimeSinceLastValue);
            Assert.Equal(WorkflowWatchStatus.Canceled, canceled.Status);
            Assert.Equal(0, canceled.OnCompletedCount);
            Assert.Equal(0, canceled.OnErrorCount);
            Assert.Equal(1, canceled.UnsubscribeCount);
        }

        [Fact]
        public void ANodeWhichEmittedWithinTheLastSecondIsNotifying()
        {
            var values = new Subject<int>();
            var workflowBuilder = Open(Workflow(SourceOf(() => values)));

            using (Start(workflowBuilder))
            {
                values.OnNext(1);
                var node = ReadingAt(listener.GetReading(), "0");

                Assert.Equal(WorkflowWatchStatus.Notifying, node.Status);
                Assert.Equal(1, node.OnNextCount);
            }

            editorState.Stop();
        }

        #endregion

        #region Nodes

        [Fact]
        public void ANodeInsideANestedGroupIsFoundCountedAndHasItsPath()
        {
            var workflowBuilder = Open(Workflow(RangeOf(2), GroupOf(RangeOf(3))));

            RunToEnd(workflowBuilder);
            var reading = listener.GetReading();

            Assert.Equal(new[] { "0", "1", "1.0", "1.1" }, reading.Nodes.Select(node => node.Path).ToArray());
            var nested = ReadingAt(reading, "1.0");
            Assert.Equal("Range", nested.Name);
            Assert.Equal(3, nested.OnNextCount);
            Assert.Equal(WorkflowWatchStatus.Completed, nested.Status);
        }

        [Fact]
        public void TwoNodesSharingAWatchSequenceShareTheirCounts()
        {
            var workflowBuilder = Open(Workflow(GroupOf(RangeOf(3))));
            var observable = workflowBuilder.Workflow.BuildObservable();

            // The group output passes on the inspected output of the source, and with it the
            // same watch sequence.
            Assert.Same(NodeAt(workflowBuilder, "0.0").Watch, NodeAt(workflowBuilder, "0.1").Watch);

            editorState.Start();
            using (var run = new TestRun(observable))
            {
                run.WaitForEnd();
            }

            editorState.Stop();
            var reading = listener.GetReading();
            var source = ReadingAt(reading, "0.0");
            var output = ReadingAt(reading, "0.1");
            Assert.Equal(3, source.OnNextCount);
            Assert.Equal(source.OnNextCount, output.OnNextCount);
            Assert.Equal(source.SubscribeCount, output.SubscribeCount);
            Assert.Equal(source.UnsubscribeCount, output.UnsubscribeCount);
            Assert.Equal(source.Status, output.Status);
        }

        [Fact]
        public void ANodeWhoseNotificationsAreOffReportsThatWithZeroCounts()
        {
            var workflowBuilder = Open(Workflow(RangeOf(3), RangeOf(2)));
            NodeAt(workflowBuilder, "0").PublishNotifications = false;

            RunToEnd(workflowBuilder);
            var reading = listener.GetReading();
            var silent = ReadingAt(reading, "0");
            var counted = ReadingAt(reading, "1");

            Assert.False(silent.PublishNotifications);
            Assert.Equal(WorkflowWatchStatus.Ready, silent.Status);
            Assert.Equal(0, silent.SubscribeCount);
            Assert.Equal(0, silent.OnNextCount);
            Assert.Equal(0, silent.OnCompletedCount);
            Assert.Equal(0, silent.UnsubscribeCount);
            Assert.Equal(0, silent.Rate);
            Assert.Null(silent.TimeSinceLastValue);
            Assert.True(counted.PublishNotifications);
            Assert.Equal(2, counted.OnNextCount);
        }

        [Fact]
        public void ANodeInsideAnIncludedWorkflowIsFoundWithTheEditorPath()
        {
            var included = new ExpressionBuilderGraph();
            var sourceNode = included.Add(RangeOf(4));
            var outputNode = included.Add(new WorkflowOutputBuilder());
            included.AddEdge(sourceNode, outputNode, new ExpressionBuilderArgument());
            var include = new IncludeWorkflowBuilder { Path = WriteIncludedWorkflow(included) };
            var workflowBuilder = Open(Workflow(include));

            RunToEnd(workflowBuilder);
            var reading = listener.GetReading();

            // The editor enters an included workflow, read only, and numbers its nodes like those
            // of a group.
            Assert.Equal(new[] { "0", "0.0", "0.1" }, reading.Nodes.Select(node => node.Path).ToArray());
            var nested = ReadingAt(reading, "0.0");
            Assert.Equal("Range", nested.Name);
            Assert.Equal(4, nested.OnNextCount);
            Assert.Equal(WorkflowWatchStatus.Completed, nested.Status);
        }

        [Fact]
        public void TheWalkGivesEveryNodeThePathTheLiveWorkflowServiceGivesIt()
        {
            var workflowBuilder = Open(Workflow(
                RangeOf(1),
                GroupOf(RangeOf(1)),
                new GroupWorkflowBuilder(Workflow(RangeOf(1), GroupOf(RangeOf(1)), RangeOf(1))),
                RangeOf(1)));

            var entries = WorkflowNodePaths.GetInspectBuilders(workflowBuilder);

            Assert.Equal(11, entries.Count);
            foreach (var entry in entries)
            {
                var builder = ExpressionBuilder.Unwrap(entry.Value);
                Assert.Equal(LiveWorkflowService.NodePaths.GetPath(workflowBuilder, builder), entry.Key);
                Assert.Same(builder, LiveWorkflowService.NodePaths.Resolve(workflowBuilder, entry.Key));
            }
        }

        #endregion

        #region Enabling

        [Fact]
        public void NothingIsSubscribedAndThereIsNoReadingWhileTheListenerIsDisabled()
        {
            listener.Enabled = false;
            var workflowBuilder = Open(Workflow(RangeOf(3)));

            using (var run = Start(workflowBuilder))
            {
                run.WaitForEnd();
                Assert.False(listener.Listening);
                Assert.Null(listener.GetReading());
            }

            editorState.Stop();
            Assert.False(listener.Listening);
            Assert.Null(listener.GetReading());
        }

        [Fact]
        public void EnablingTheListenerDuringARunStartsCountingFromThatMoment()
        {
            listener.Enabled = false;
            var values = new Subject<int>();
            var workflowBuilder = Open(Workflow(SourceOf(() => values)));
            var runTime = Stopwatch.StartNew();

            using (Start(workflowBuilder))
            {
                values.OnNext(1);
                values.OnNext(2);
                values.OnNext(3);
                Thread.Sleep(100);

                listener.Enabled = true;
                Assert.True(listener.Listening);
                values.OnNext(4);
                values.OnNext(5);
                var reading = listener.GetReading();
                var elapsed = runTime.Elapsed;
                var node = ReadingAt(reading, "0");

                Assert.True(reading.WorkflowRunning);
                Assert.True(reading.ListeningTime < elapsed);
                Assert.True(elapsed - reading.ListeningTime >= TimeSpan.FromMilliseconds(90));
                Assert.Equal(2, node.OnNextCount);
                Assert.Equal(1, node.SubscribeCount);
                Assert.Equal(WorkflowWatchStatus.Notifying, node.Status);
            }

            editorState.Stop();
        }

        [Fact]
        public void DisablingTheListenerReleasesItsSubscriptionsAndDiscardsTheLastRun()
        {
            var workflowBuilder = Open(Workflow(RangeOf(3)));
            RunToEnd(workflowBuilder);
            Assert.NotNull(listener.GetReading());

            listener.Enabled = false;

            Assert.Null(listener.GetReading());
            var values = new Subject<int>();
            var running = Open(Workflow(SourceOf(() => values)));
            listener.Enabled = true;
            using (Start(running))
            {
                Assert.True(listener.Listening);
                listener.Enabled = false;
                Assert.False(listener.Listening);
                Assert.Null(listener.GetReading());
            }

            editorState.Stop();
            Assert.Null(listener.GetReading());
        }

        #endregion

        #region Runs

        [Fact]
        public void TheReadingIsKeptAsStoppedAfterTheWorkflowStopsUntilItIsInvalidated()
        {
            var workflowBuilder = Open(Workflow(RangeOf(3)));

            RunToEnd(workflowBuilder);
            var reading = listener.GetReading();

            Assert.False(listener.Listening);
            Assert.NotNull(reading);
            Assert.False(reading.WorkflowRunning);
            Assert.Equal(3, ReadingAt(reading, "0").OnNextCount);
            Assert.Same(reading, listener.GetReading());

            listener.Invalidate();

            Assert.Null(listener.GetReading());
        }

        [Fact]
        public void ANewStartReplacesTheLastRun()
        {
            var values = new Subject<int>();
            var workflowBuilder = Open(Workflow(SourceOf(() => values)));
            using (Start(workflowBuilder))
            {
                values.OnNext(1);
                values.OnNext(2);
            }

            editorState.Stop();
            var lastRun = listener.GetReading();

            using (Start(workflowBuilder))
            {
                values.OnNext(3);
                var reading = listener.GetReading();

                Assert.NotSame(lastRun, reading);
                Assert.True(reading.WorkflowRunning);
                Assert.Equal(1, ReadingAt(reading, "0").OnNextCount);
            }

            editorState.Stop();
            Assert.Equal(1, ReadingAt(listener.GetReading(), "0").OnNextCount);
        }

        [Fact]
        public void AStopWithoutAStartDoesNothing()
        {
            Open(Workflow(RangeOf(3)));

            editorState.WorkflowRunning = true;
            editorState.Stop();

            Assert.False(listener.Listening);
            Assert.Null(listener.GetReading());
        }

        [Fact]
        public void TheWorkflowIsFetchedFromTheEditorAtEveryStart()
        {
            RunToEnd(Open(Workflow(RangeOf(2))));
            Assert.Single(listener.GetReading().Nodes);

            RunToEnd(Open(Workflow(RangeOf(4), RangeOf(1))));
            var reading = listener.GetReading();

            Assert.Equal(2, reading.Nodes.Count);
            Assert.Equal(4, ReadingAt(reading, "0").OnNextCount);
            Assert.Equal(1, ReadingAt(reading, "1").OnNextCount);
        }

        [Fact]
        public void DisposingTheListenerUnhooksTheEditorEvents()
        {
            Assert.Equal(2, editorState.HandlerCount);

            listener.Dispose();

            Assert.Equal(0, editorState.HandlerCount);
        }

        [Fact]
        public void AnEditorWithoutTheRunningStateLeavesTheListenerSilent()
        {
            using (var silent = new WorkflowWatchListener(new FakeServiceProvider()))
            {
                silent.Enabled = true;

                Assert.False(silent.Listening);
                Assert.Null(silent.GetReading());
            }
        }

        #endregion

        #region Value sizes

        [Fact]
        public void ASelectedNodeCarriesTheSizeOfItsLastValueInTheReadingAndTheBlock()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values), RangeOf(3)));
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                values.OnNext(new double[512]);
                var reading = listener.GetReading();

                Assert.Equal("double[512]", ReadingAt(reading, "0").ValueSize);
                Assert.Null(ReadingAt(reading, "1").ValueSize);
                Assert.Equal(1, listener.ValueSizeSubscriptionCount);
                Assert.True(listener.IsDescribingValueSize("0"));
                Assert.False(listener.IsDescribingValueSize("1"));
                var lines = WorkflowWatchBlock.Format(reading, new[] { "0" })
                    .Split(new[] { Environment.NewLine }, StringSplitOptions.None);
                Assert.StartsWith("0 TestArraySource: double[], Notifying, 1 value, ", lines[1]);
                Assert.EndsWith(" per second, last value double[512]", lines[1]);
            }

            editorState.Stop();
        }

        [Fact]
        public void NoOutputIsSubscribedWhileNothingIsSelected()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));

            using (Start(workflowBuilder))
            {
                values.OnNext(new double[2]);

                Assert.Equal(0, listener.ValueSizeSubscriptionCount);
                Assert.Null(ReadingAt(listener.GetReading(), "0").ValueSize);

                listener.SetValueSizePaths(new string[0]);
                Assert.Equal(0, listener.ValueSizeSubscriptionCount);
            }

            editorState.Stop();
        }

        [Fact]
        public void NoOutputIsSubscribedWhileTheListenerIsDisabledWhateverIsSelected()
        {
            listener.Enabled = false;
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                values.OnNext(new double[2]);
                Assert.Equal(0, listener.ValueSizeSubscriptionCount);

                // Paths set while disabled are not kept, so enabling the listener describes
                // nothing until the selection is given again.
                listener.Enabled = true;
                Assert.Equal(0, listener.ValueSizeSubscriptionCount);
            }

            editorState.Stop();
        }

        [Fact]
        public void SelectingANodeDuringARunDescribesItsNextValue()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));

            using (Start(workflowBuilder))
            {
                values.OnNext(new double[1]);
                listener.SetValueSizePaths(new[] { "0" });
                Assert.Null(ReadingAt(listener.GetReading(), "0").ValueSize);

                values.OnNext(new double[7]);

                Assert.Equal("double[7]", ReadingAt(listener.GetReading(), "0").ValueSize);
            }

            editorState.Stop();
        }

        [Fact]
        public void OnlyTheFirstValueInASecondIsDescribed()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                for (int i = 1; i <= 100; i++)
                {
                    values.OnNext(new double[i]);
                }

                var node = ReadingAt(listener.GetReading(), "0");
                Assert.Equal(100, node.OnNextCount);
                Assert.Equal("double[1]", node.ValueSize);
            }

            editorState.Stop();
        }

        [Fact]
        public void DeselectingANodeReleasesItsOutput()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                values.OnNext(new double[4]);
                Assert.Equal(1, listener.ValueSizeSubscriptionCount);

                listener.SetValueSizePaths(null);

                Assert.Equal(0, listener.ValueSizeSubscriptionCount);
                Assert.False(listener.IsDescribingValueSize("0"));
                Assert.Null(ReadingAt(listener.GetReading(), "0").ValueSize);
            }

            editorState.Stop();
        }

        [Fact]
        public void StoppingTheRunReleasesTheOutputAndTheFinalReadingKeepsTheLastSize()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                values.OnNext(new double[16]);
            }

            editorState.Stop();

            Assert.Equal(0, listener.ValueSizeSubscriptionCount);
            Assert.False(listener.IsDescribingValueSize("0"));
            var node = ReadingAt(listener.GetReading(), "0");
            Assert.Equal("double[16]", node.ValueSize);
            Assert.False(listener.GetReading().WorkflowRunning);
        }

        [Fact]
        public void DisablingTheListenerReleasesTheOutput()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                Assert.Equal(1, listener.ValueSizeSubscriptionCount);

                listener.Enabled = false;

                Assert.Equal(0, listener.ValueSizeSubscriptionCount);
                Assert.Null(listener.GetReading());
            }

            editorState.Stop();
        }

        [Fact]
        public void AtMostTenSelectedNodesAreDescribed()
        {
            var builders = new List<ExpressionBuilder>();
            var paths = new List<string>();
            for (int i = 0; i < 12; i++)
            {
                builders.Add(RangeOf(1));
                paths.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            var workflowBuilder = Open(Workflow(builders.ToArray()));
            listener.SetValueSizePaths(paths);

            using (Start(workflowBuilder))
            {
                Assert.Equal(WorkflowWatchListener.MaxValueSizeNodes, listener.ValueSizeSubscriptionCount);
                Assert.True(listener.IsDescribingValueSize("9"));
                Assert.False(listener.IsDescribingValueSize("10"));
                Assert.False(listener.IsDescribingValueSize("11"));
            }

            editorState.Stop();
        }

        [Fact]
        public void NodesSharingAnOutputShareOneSubscriptionAndTheSize()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(GroupOf(ArraysOf(() => values))));
            listener.SetValueSizePaths(new[] { "0.0", "0.1" });

            using (Start(workflowBuilder))
            {
                Assert.Same(NodeAt(workflowBuilder, "0.0").Output, NodeAt(workflowBuilder, "0.1").Output);
                values.OnNext(new double[8]);
                var reading = listener.GetReading();

                Assert.Equal(1, listener.ValueSizeSubscriptionCount);
                Assert.Equal("double[8]", ReadingAt(reading, "0.0").ValueSize);
                Assert.Equal("double[8]", ReadingAt(reading, "0.1").ValueSize);
            }

            editorState.Stop();
        }

        [Fact]
        public void ANodeWhoseNotificationsAreOffIsNeverDescribed()
        {
            var values = new Subject<double[]>();
            var workflowBuilder = Open(Workflow(ArraysOf(() => values)));
            NodeAt(workflowBuilder, "0").PublishNotifications = false;
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                values.OnNext(new double[3]);

                Assert.Equal(0, listener.ValueSizeSubscriptionCount);
                Assert.Null(ReadingAt(listener.GetReading(), "0").ValueSize);
            }

            editorState.Stop();
        }

        [Fact]
        public void NoValueIsKeptAfterItHasBeenDescribed()
        {
            var values = new Subject<object>();
            var workflowBuilder = Open(Workflow(ObjectsOf(() => values)));
            listener.SetValueSizePaths(new[] { "0" });

            using (Start(workflowBuilder))
            {
                var emitted = WorkflowWatchSizeTests.Emit(values, 1000);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                Assert.False(emitted.IsAlive);
                Assert.Equal("byte[1000]", ReadingAt(listener.GetReading(), "0").ValueSize);
            }

            editorState.Stop();
        }

        [Fact]
        public void AValueWhichCannotBeDescribedDoesNotBreakTheWorkflow()
        {
            var values = new Subject<object>();
            var workflowBuilder = Open(Workflow(ObjectsOf(() => values)));
            listener.SetValueSizePaths(new[] { "0" });

            using (var run = Start(workflowBuilder))
            {
                values.OnNext(new WorkflowWatchSizeTests.ThrowingImage());
                values.OnNext(new WorkflowWatchSizeTests.ThrowingCollection());
                values.OnCompleted();
                run.WaitForEnd();

                var node = ReadingAt(listener.GetReading(), "0");
                Assert.Equal(WorkflowWatchStatus.Completed, node.Status);
                Assert.Equal(2, node.OnNextCount);
                Assert.Null(node.ErrorType);
                Assert.Equal("ThrowingImage", node.ValueSize);
            }

            editorState.Stop();
        }

        #endregion

        #region Invalidation

        [Fact]
        public void TheStoppedReadingIsKeptWhileTheWorkflowKeepsItsShape()
        {
            var workflowBuilder = Open(Workflow(RangeOf(3), GroupOf(RangeOf(2))));
            RunToEnd(workflowBuilder);
            var reading = listener.GetReading();

            // Navigating, or editing a property, changes no node and no path.
            listener.InvalidateIfChanged();
            var range = (Bonsai.Reactive.Range)((CombinatorBuilder)ExpressionBuilder.Unwrap(NodeAt(workflowBuilder, "0"))).Combinator;
            range.Count = 7;
            listener.InvalidateIfChanged();

            Assert.Same(reading, listener.GetReading());
        }

        [Fact]
        public void AddingANodeDiscardsTheStoppedReading()
        {
            var workflowBuilder = Open(Workflow(RangeOf(3)));
            RunToEnd(workflowBuilder);

            workflowBuilder.Workflow.Add(new InspectBuilder(RangeOf(1)));
            listener.InvalidateIfChanged();

            Assert.Null(listener.GetReading());
        }

        [Fact]
        public void RemovingANodeInsideAGroupDiscardsTheStoppedReading()
        {
            var workflowBuilder = Open(Workflow(RangeOf(3), GroupOf(RangeOf(2))));
            RunToEnd(workflowBuilder);

            var group = (GroupWorkflowBuilder)ExpressionBuilder.Unwrap(NodeAt(workflowBuilder, "1"));
            group.Workflow.RemoveAt(0);
            listener.InvalidateIfChanged();

            Assert.Null(listener.GetReading());
        }

        [Fact]
        public void ReplacingANodeAtTheSamePathDiscardsTheStoppedReading()
        {
            var workflowBuilder = Open(Workflow(RangeOf(3)));
            RunToEnd(workflowBuilder);

            workflowBuilder.Workflow.RemoveAt(0);
            workflowBuilder.Workflow.Add(new InspectBuilder(RangeOf(3)));
            listener.InvalidateIfChanged();

            Assert.Null(listener.GetReading());
        }

        [Fact]
        public void ADifferentWorkflowDiscardsTheStoppedReading()
        {
            RunToEnd(Open(Workflow(RangeOf(3))));

            Open(Workflow(RangeOf(3)));
            listener.InvalidateIfChanged();

            Assert.Null(listener.GetReading());
        }

        #endregion

        #region Counter

        [Fact]
        public void DisposingACounterReleasesTheWatchEveryInnerSequenceAndTheErrors()
        {
            var watch = new Subject<IObservable<WatchNotification>>();
            var first = new Subject<WatchNotification>();
            var second = new Subject<WatchNotification>();
            var errors = new Subject<Exception>();
            var counter = new WorkflowWatchCounter(watch, Stopwatch.GetTimestamp());
            counter.AddErrors(errors);

            watch.OnNext(first);
            watch.OnNext(second);
            Assert.Equal(2, counter.SubscriptionCount);

            counter.Dispose();

            Assert.False(watch.HasObservers);
            Assert.False(first.HasObservers);
            Assert.False(second.HasObservers);
            Assert.False(errors.HasObservers);
            Assert.Equal(0, counter.SubscriptionCount);
        }

        [Fact]
        public void ACounterLetsGoOfAnInnerSequenceOnceItUnsubscribes()
        {
            var watch = new Subject<IObservable<WatchNotification>>();
            var first = new Subject<WatchNotification>();
            using (var counter = new WorkflowWatchCounter(watch, Stopwatch.GetTimestamp()))
            {
                watch.OnNext(first);
                first.OnNext(WatchNotification.Subscribe);
                first.OnNext(WatchNotification.OnNext);
                Assert.Equal(1, counter.SubscriptionCount);

                first.OnNext(WatchNotification.Unsubscribe);

                Assert.Equal(0, counter.SubscriptionCount);
                var snapshot = counter.Read(Stopwatch.GetTimestamp(), final: false);
                Assert.Equal(WorkflowWatchStatus.Canceled, snapshot.Status);
                Assert.Equal(1, snapshot.OnNextCount);
            }
        }

        [Fact]
        public void ACounterKeepsOnlyTheTextOfTheMostRecentError()
        {
            var watch = new Subject<IObservable<WatchNotification>>();
            var errors = new Subject<Exception>();
            using (var counter = new WorkflowWatchCounter(watch, Stopwatch.GetTimestamp()))
            {
                counter.AddErrors(errors);
                errors.OnNext(new TimeoutException("first"));
                errors.OnNext(new ArgumentException("second"));

                var snapshot = counter.Read(Stopwatch.GetTimestamp(), final: false);

                Assert.Equal("ArgumentException", snapshot.ErrorType);
                Assert.Equal("second", snapshot.ErrorMessage);
                Assert.Equal(WorkflowWatchStatus.Ready, snapshot.Status);
            }
        }

        #endregion

        #region Type names

        [Theory]
        [InlineData(typeof(int), "int")]
        [InlineData(typeof(string), "string")]
        [InlineData(typeof(IObservable<int>), "IObservable<int>")]
        [InlineData(typeof(Tuple<InspectBuilder, double>), "Tuple<InspectBuilder, double>")]
        [InlineData(typeof(IList<Tuple<int, string>>), "IList<Tuple<int, string>>")]
        [InlineData(typeof(int[]), "int[]")]
        [InlineData(typeof(double[,]), "double[,]")]
        [InlineData(typeof(int?), "int?")]
        [InlineData(typeof(Unit), "Unit")]
        public void DeclaredTypesAreNamedTheWayCSharpWritesThem(Type type, string name)
        {
            Assert.Equal(name, WorkflowWatchListener.GetTypeName(type));
        }

        #endregion

        /// <summary>One subscription to a built workflow, which records how it ended.</summary>
        sealed class TestRun : IDisposable
        {
            readonly ManualResetEventSlim ended = new ManualResetEventSlim();
            readonly IDisposable subscription;

            public TestRun(IObservable<Unit> observable)
            {
                subscription = observable.Subscribe(
                    value => { },
                    error => ended.Set(),
                    () => ended.Set());
            }

            public void WaitForEnd()
            {
                Assert.True(ended.Wait(RunTimeout), "The workflow did not end.");
            }

            public void Dispose()
            {
                subscription.Dispose();
                ended.Dispose();
            }
        }
    }

    /// <summary>A source whose sequence the test provides.</summary>
    public sealed class TestSource : Source<int>
    {
        readonly Func<IObservable<int>> generate;

        public TestSource(Func<IObservable<int>> generate)
        {
            this.generate = generate;
        }

        public override IObservable<int> Generate()
        {
            return generate();
        }
    }
}
