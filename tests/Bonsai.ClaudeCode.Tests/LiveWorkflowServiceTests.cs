using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Bonsai.Design;
using Bonsai.Expressions;
using BonsaiMcp.Bridge.Live;
using BonsaiMcp.Bridge.Mcp;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The live workflow tools as the daemon calls them, against a fake editor. The calls run
    /// inline, because a control with no window handle reports that no marshalling is required,
    /// so none of this needs a message loop or a running editor.
    /// </summary>
    public class LiveWorkflowServiceTests : IDisposable
    {
        const string Title = "main.bonsai* - Bonsai [Dev]";

        readonly FakeEditingService editing = new FakeEditingService();
        readonly FakeSelectionService selection = new FakeSelectionService();
        readonly Control editorForm = new Control { Text = Title };
        readonly LiveWorkflowService service;

        public LiveWorkflowServiceTests()
        {
            var provider = new FakeServiceProvider();
            provider.Add(typeof(IWorkflowSelectionService), selection);
            provider.Add(typeof(WorkflowBuilder), editing.WorkflowBuilder);
            service = new LiveWorkflowService(editing, provider, editorForm);
            service.AllowEdits = true;
        }

        public void Dispose()
        {
            service.Dispose();
            editorForm.Dispose();
            GC.SuppressFinalize(this);
        }

        static JsonElement Arguments(string json)
        {
            using (var document = JsonDocument.Parse(json))
            {
                return document.RootElement.Clone();
            }
        }

        JsonElement Edit(string json)
        {
            using (var document = JsonDocument.Parse(service.EditWorkflow(Arguments(json))))
            {
                return document.RootElement.Clone();
            }
        }

        JsonElement Read(string json = "{}")
        {
            using (var document = JsonDocument.Parse(service.GetWorkflow(Arguments(json))))
            {
                return document.RootElement.Clone();
            }
        }

        static ToolException Refused(Func<object> call)
        {
            return Assert.Throws<ToolException>(call);
        }

        static string[] Strings(JsonElement result, string name)
        {
            return result.GetProperty(name).EnumerateArray().Select(item => item.GetString()).ToArray();
        }

        /// <summary>Two nodes in the root graph, the addresses 0 and 1.</summary>
        void GivenTwoNodes()
        {
            editing.Append(new TestBuilder("first"));
            editing.Append(new TestBuilder("second"));
        }

        #region Reading

        [Fact]
        public void AReadAnswersWithTheStateOfTheOpenWorkflow()
        {
            GivenTwoNodes();
            selection.SelectedWorkflowPath = "2";
            selection.SelectedNodePaths = new[] { "2.0", "2.1" };

            var result = Read();

            Assert.Equal("main.bonsai", result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.FileName).GetString());
            Assert.EndsWith("main.bonsai", result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.FilePath).GetString());
            Assert.True(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.IsDirty).GetBoolean());
            Assert.False(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.IsRunning).GetBoolean());
            Assert.True(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.CanEdit).GetBoolean());
            Assert.True(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.AllowEdits).GetBoolean());
            Assert.Equal("2", result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.SelectedWorkflowPath).GetString());
            Assert.Equal(new[] { "2.0", "2.1" }, Strings(result, LiveWorkflowContract.GetLiveWorkflowResult.SelectedNodePaths));
            Assert.Equal(editing.Xml, result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.Xml).GetString());
        }

        [Fact]
        public void AReadOfANestedWorkflowAsksTheEditorForThatPath()
        {
            var result = Read("{\"workflowPath\":\"2.1\"}");

            Assert.Equal("2.1", result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.WorkflowPath).GetString());
            Assert.Contains("getWorkflowXml '2.1'", editing.Calls);
        }

        [Fact]
        public void ReadsAreServedWhileADialogIsOpenAndSayThatNothingCanBeEdited()
        {
            service.EnterDialog();
            var result = Read();

            Assert.False(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.CanEdit).GetBoolean());
            Assert.Equal(editing.Xml, result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.Xml).GetString());

            service.LeaveDialog();
            Assert.True(Read().GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.CanEdit).GetBoolean());
        }

        [Fact]
        public void ReadsAreServedWhileTheWorkflowIsRunning()
        {
            editorForm.Text = "main.bonsai (Running) - Bonsai [Dev]";
            editing.CanEditValue = false;
            var result = Read();

            Assert.True(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.IsRunning).GetBoolean());
            Assert.False(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.CanEdit).GetBoolean());
        }

        [Fact]
        public void ReadsAreNotGatedByTheConsentSwitch()
        {
            service.AllowEdits = false;
            var result = Read();

            Assert.False(result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.AllowEdits).GetBoolean());
            Assert.Equal(editing.Xml, result.GetProperty(LiveWorkflowContract.GetLiveWorkflowResult.Xml).GetString());
        }

        #endregion

        #region The batch

        [Fact]
        public void AnEmptyBatchIsRefusedBeforeTheEditorIsTouched()
        {
            Assert.Contains("non-empty edits array", Refused(() => Edit("{\"edits\":[]}")).Message);
            Assert.Contains("non-empty edits array", Refused(() => Edit("{}")).Message);
            Assert.Empty(editing.Calls);
        }

        [Fact]
        public void AnUnknownKindIsRefused()
        {
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"rename\"}]}"));

            Assert.Contains("edit 0 has unknown kind 'rename'", error.Message);
            Assert.Contains(LiveWorkflowContract.EditKinds.CreateNode, error.Message);
            Assert.Empty(editing.Calls);
        }

        [Theory]
        [InlineData("{\"kind\":\"createNode\"}", "of kind createNode needs operator")]
        [InlineData("{\"kind\":\"createInclude\"}", "of kind createInclude needs path")]
        [InlineData("{\"kind\":\"createSubject\"}", "of kind createSubject needs name")]
        [InlineData("{\"kind\":\"connect\",\"from\":\"0\"}", "of kind connect needs to")]
        [InlineData("{\"kind\":\"delete\"}", "of kind delete needs target")]
        [InlineData("{\"kind\":\"setProperty\",\"target\":\"0\",\"name\":\"Count\"}", "of kind setProperty needs value")]
        [InlineData("{\"kind\":\"group\",\"targets\":[]}", "of kind group needs targets")]
        [InlineData("{\"kind\":\"enable\"}", "of kind enable needs target")]
        public void AnEditMissingAFieldIsRefused(string edit, string expected)
        {
            var error = Refused(() => Edit("{\"edits\":[" + edit + "]}"));

            Assert.Contains(expected, error.Message);
            Assert.StartsWith("edit 0 ", error.Message);
            Assert.Empty(editing.Calls);
        }

        [Fact]
        public void TheIndexInAMessageNamesTheEditThatIsWrong()
        {
            var error = Refused(() => Edit(
                "{\"edits\":[{\"kind\":\"enable\",\"target\":\"0\"},{\"kind\":\"disable\"}]}"));

            Assert.StartsWith("edit 1 ", error.Message);
        }

        [Fact]
        public void AnUnknownSubjectModeIsRefused()
        {
            var error = Refused(() => Edit(
                "{\"edits\":[{\"kind\":\"createSubject\",\"name\":\"Ticks\",\"mode\":\"shout\"}]}"));

            Assert.Contains("has mode 'shout'", error.Message);
            Assert.Contains("subscribe or multicast", error.Message);
        }

        [Fact]
        public void EveryKindOfEditReachesTheEditor()
        {
            GivenTwoNodes();
            Edit("{\"description\":\"everything\",\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Bonsai.Reactive.Take\",\"after\":\"1\"},"
                + "{\"kind\":\"createInclude\",\"path\":\"Extensions\\\\Logger.bonsai\"},"
                + "{\"kind\":\"createSubject\",\"name\":\"Ticks\",\"mode\":\"multicast\"},"
                + "{\"kind\":\"connect\",\"from\":\"0\",\"to\":\"1\"},"
                + "{\"kind\":\"disconnect\",\"from\":\"0\",\"to\":\"1\"},"
                + "{\"kind\":\"setProperty\",\"target\":\"1\",\"name\":\"Count\",\"value\":\"5\"},"
                + "{\"kind\":\"enable\",\"target\":\"1\"},"
                + "{\"kind\":\"disable\",\"target\":\"1\"},"
                + "{\"kind\":\"ungroup\",\"target\":\"1\"},"
                + "{\"kind\":\"group\",\"targets\":[\"0\",\"1\"],\"name\":\"Pulse\"},"
                + "{\"kind\":\"delete\",\"target\":\"0\"}]}");

            Assert.Equal(
                new[]
                {
                    "beginEdit 'everything'",
                    "createNode 'Bonsai.Reactive.Take' in '' after '1'",
                    "createInclude 'Extensions\\Logger.bonsai' after ''",
                    "createSubject 'Ticks' multicast after ''",
                    "connect '0' to '1'",
                    "disconnect '0' from '1'",
                    "setProperty '1' Count=5",
                    "enable '1'",
                    "disable '1'",
                    "ungroup '1'",
                    "group '0, 1'",
                },
                editing.Calls.Take(11).ToArray());

            // The group lands at the end of the graph it was made from, and naming it is a second
            // command of the same batch.
            Assert.Contains("setProperty '3' Name=Pulse", editing.Calls);
            Assert.Contains("delete '0'", editing.Calls);
            Assert.Contains("commit", editing.Calls);
        }

        [Fact]
        public void TheWholeBatchIsOneTransactionAndIsCommittedOnce()
        {
            Edit("{\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\"},"
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}");

            Assert.Equal(1, editing.Calls.Count(call => call.StartsWith("beginEdit")));
            Assert.True(editing.Transaction.Committed);
            Assert.False(editing.Transaction.RolledBack);
        }

        [Fact]
        public void TheBatchDescriptionReachesTheUndoEntry()
        {
            Edit("{\"description\":\"add a delay\",\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}");
            Assert.Equal("add a delay", editing.Transaction.Description);

            Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}");
            Assert.False(string.IsNullOrEmpty(editing.Transaction.Description));
        }

        [Fact]
        public void TheResultCountsTheEditsAndNamesTheWorkflow()
        {
            GivenTwoNodes();
            var result = Edit("{\"edits\":["
                + "{\"kind\":\"enable\",\"target\":\"0\"},"
                + "{\"kind\":\"disable\",\"target\":\"1\"}]}");

            Assert.Equal(2, result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Applied).GetInt32());
            Assert.False(result.GetProperty(LiveWorkflowContract.EditWorkflowResult.DryRun).GetBoolean());
            Assert.Equal(string.Empty, result.GetProperty(LiveWorkflowContract.EditWorkflowResult.WorkflowPath).GetString());
            Assert.Equal(editing.Xml, result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Xml).GetString());
            Assert.Empty(Strings(result, LiveWorkflowContract.EditWorkflowResult.Created));
        }

        [Fact]
        public void AConnectionTheEditorWouldNotMakeIsReported()
        {
            GivenTwoNodes();

            // A source takes no input, so the editor creates the node and silently leaves the edge
            // out. The node was still wanted, so this is reported rather than refused.
            var result = Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"rx:Timer\",\"after\":\"1\"}]}");

            Assert.Equal(1, result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Applied).GetInt32());
            Assert.Equal(new[] { "2" }, Strings(result, LiveWorkflowContract.EditWorkflowResult.Created));
            Assert.Equal(
                new[] { "edit 0 after 1: the new node takes no input, so no connection was made" },
                Strings(result, LiveWorkflowContract.EditWorkflowResult.Unconnected));
            Assert.True(editing.Transaction.Committed);
        }

        [Fact]
        public void AConnectionThatWasMadeIsNotReported()
        {
            GivenTwoNodes();
            var result = Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\",\"after\":\"1\"}]}");

            Assert.Empty(Strings(result, LiveWorkflowContract.EditWorkflowResult.Unconnected));
        }

        [Fact]
        public void ACreateWithNoAfterAsksForNoConnectionAndReportsNone()
        {
            GivenTwoNodes();
            var result = Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"rx:Timer\"}]}");

            Assert.Empty(Strings(result, LiveWorkflowContract.EditWorkflowResult.Unconnected));
        }

        [Fact]
        public void EveryConnectionTheBatchDidNotGetIsReportedAndTheAliasIsNamedAsItWasWritten()
        {
            GivenTwoNodes();
            editing.ConnectOnCreate = false;

            var result = Edit("{\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\",\"id\":\"lag\",\"after\":\"0\"},"
                + "{\"kind\":\"createInclude\",\"path\":\"sub.bonsai\",\"after\":\"$lag\"},"
                + "{\"kind\":\"createSubject\",\"name\":\"Ticks\",\"mode\":\"multicast\",\"after\":\"1\"}]}");

            Assert.Equal(
                new[]
                {
                    "edit 0 after 0: the editor did not accept the connection, so no connection was made",
                    "edit 1 after $lag: the editor did not accept the connection, so no connection was made",
                    "edit 2 after 1: the editor did not accept the connection, so no connection was made",
                },
                Strings(result, LiveWorkflowContract.EditWorkflowResult.Unconnected));
        }

        [Fact]
        public void ADryRunReportsTheConnectionItWouldNotHaveMadeEither()
        {
            GivenTwoNodes();
            var result = Edit(
                "{\"dryRun\":true,\"edits\":[{\"kind\":\"createNode\",\"operator\":\"rx:Timer\",\"after\":\"1\"}]}");

            Assert.Single(Strings(result, LiveWorkflowContract.EditWorkflowResult.Unconnected));
            Assert.Equal(new[] { "first", "second" }, editing.NodeNames);
        }

        #endregion

        #region Aliases

        [Fact]
        public void AnAliasIsResolvedAgainAfterTheWorkflowIsRenumbered()
        {
            GivenTwoNodes();
            editing.ReorderOnConnect = true;

            // The new node lands at the end, and connecting it moves it to the front, which is
            // what makes the address it was created at wrong for every later edit.
            var result = Edit("{\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\",\"id\":\"lag\"},"
                + "{\"kind\":\"connect\",\"from\":\"$lag\",\"to\":\"0\"},"
                + "{\"kind\":\"setProperty\",\"target\":\"$lag\",\"name\":\"DueTime\",\"value\":\"PT1S\"}]}");

            Assert.Contains("connect '2' to '0'", editing.Calls);
            Assert.Contains("setProperty '0' DueTime=PT1S", editing.Calls);
            Assert.Equal("Delay", editing.NodeNames[0]);
            Assert.Equal("0", result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Aliases).GetProperty("lag").GetString());
            Assert.Equal(new[] { "0" }, Strings(result, LiveWorkflowContract.EditWorkflowResult.Created));
        }

        [Fact]
        public void EveryAliasAndEveryCreatedNodeIsReportedAtItsFinalAddress()
        {
            var result = Edit("{\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\",\"id\":\"one\"},"
                + "{\"kind\":\"createNode\",\"operator\":\"Take\",\"id\":\"two\"},"
                + "{\"kind\":\"createSubject\",\"name\":\"Ticks\"}]}");

            var aliases = result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Aliases);
            Assert.Equal("0", aliases.GetProperty("one").GetString());
            Assert.Equal("1", aliases.GetProperty("two").GetString());
            Assert.Equal(new[] { "0", "1", "2" }, Strings(result, LiveWorkflowContract.EditWorkflowResult.Created));
        }

        [Fact]
        public void AnAliasNoEditCreatedIsRefused()
        {
            GivenTwoNodes();
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"delete\",\"target\":\"$ghost\"}]}"));

            Assert.Contains("there is no node named $ghost in this batch", error.Message);
            Assert.Equal(2, editing.Workflow.Count);
        }

        [Fact]
        public void AnAliasWhoseNodeWasDeletedIsRefused()
        {
            var error = Refused(() => Edit("{\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\",\"id\":\"lag\"},"
                + "{\"kind\":\"delete\",\"target\":\"$lag\"},"
                + "{\"kind\":\"setProperty\",\"target\":\"$lag\",\"name\":\"DueTime\",\"value\":\"PT1S\"}]}"));

            Assert.Contains("the node named $lag is no longer part of the workflow", error.Message);
            Assert.True(editing.Transaction.RolledBack);
        }

        [Fact]
        public void AnAliasNamesTheNodeOfAGroupAsWellAsOfANewNode()
        {
            GivenTwoNodes();
            var result = Edit("{\"edits\":["
                + "{\"kind\":\"group\",\"targets\":[\"0\",\"1\"],\"id\":\"wrap\"},"
                + "{\"kind\":\"setProperty\",\"target\":\"$wrap\",\"name\":\"Name\",\"value\":\"Pulse\"}]}");

            Assert.Equal("0", result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Aliases).GetProperty("wrap").GetString());
            Assert.Contains("setProperty '0' Name=Pulse", editing.Calls);
        }

        #endregion

        #region Saving a group as a workflow

        [Theory]
        [InlineData("{\"kind\":\"saveAsWorkflow\",\"target\":\"0\"}", "of kind saveAsWorkflow needs name")]
        [InlineData("{\"kind\":\"saveAsWorkflow\",\"name\":\"Pulse\"}", "of kind saveAsWorkflow needs target")]
        public void SaveAsWorkflowNeedsATargetAndAName(string edit, string expected)
        {
            var error = Refused(() => Edit("{\"edits\":[" + edit + "]}"));

            Assert.Contains(expected, error.Message);
            Assert.Empty(editing.Calls);
        }

        [Fact]
        public void SaveAsWorkflowReachesTheEditorAndReportsTheIncludeNode()
        {
            GivenTwoNodes();
            editing.Append(new GroupWorkflowBuilder());
            var result = Edit("{\"edits\":[{\"kind\":\"saveAsWorkflow\",\"target\":\"2\",\"name\":\"Pulse\",\"id\":\"pulse\"}]}");

            Assert.Contains("saveAsWorkflow '2' as 'Pulse'", editing.Calls);
            Assert.Contains("commit", editing.Calls);
            Assert.Equal(new[] { "first", "second", "Extensions\\Pulse.bonsai" }, editing.NodeNames);
            Assert.Equal(new[] { "2" }, Strings(result, LiveWorkflowContract.EditWorkflowResult.Created));
            Assert.Equal("2", result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Aliases).GetProperty("pulse").GetString());
        }

        [Fact]
        public void OverwriteIsPassedOnOnlyWhenItIsAskedFor()
        {
            editing.Append(new GroupWorkflowBuilder());
            editing.Append(new GroupWorkflowBuilder());
            Edit("{\"edits\":["
                + "{\"kind\":\"saveAsWorkflow\",\"target\":\"0\",\"name\":\"Kept\"},"
                + "{\"kind\":\"saveAsWorkflow\",\"target\":\"1\",\"name\":\"Replaced\",\"overwrite\":true}]}");

            Assert.Contains("saveAsWorkflow '0' as 'Kept'", editing.Calls);
            Assert.Contains("saveAsWorkflow '1' as 'Replaced' overwrite", editing.Calls);
        }

        /// <summary>
        /// The usual batch for a repeated section: group it and save the group in one call. The alias
        /// of the group then names the include node that replaced it, so a later edit of the same call
        /// can still act on it.
        /// </summary>
        [Fact]
        public void AGroupMadeInTheSameBatchCanBeSavedByItsAliasAndTheAliasFollowsTheInclude()
        {
            GivenTwoNodes();
            var result = Edit("{\"edits\":["
                + "{\"kind\":\"group\",\"targets\":[\"0\",\"1\"],\"id\":\"wrap\"},"
                + "{\"kind\":\"saveAsWorkflow\",\"target\":\"$wrap\",\"name\":\"Pulse\"},"
                + "{\"kind\":\"disable\",\"target\":\"$wrap\"}]}");

            Assert.Contains("saveAsWorkflow '0' as 'Pulse'", editing.Calls);
            Assert.Contains("disable '0'", editing.Calls);
            Assert.Equal(new[] { "Extensions\\Pulse.bonsai" }, editing.NodeNames);
            Assert.Equal("0", result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Aliases).GetProperty("wrap").GetString());
        }

        [Fact]
        public void TheEditorsRefusalToSaveIsPassedOnAndTheBatchRolledBack()
        {
            GivenTwoNodes();
            editing.NextError = new WorkflowEditException(
                "The file 'Extensions\\Pulse.bonsai' already exists. Choose another name, or ask to overwrite the existing file.");
            var error = Refused(() => Edit(
                "{\"edits\":[{\"kind\":\"saveAsWorkflow\",\"target\":\"0\",\"name\":\"Pulse\"}]}"));

            Assert.Contains("already exists", error.Message);
            Assert.True(editing.Transaction.RolledBack);
            Assert.Equal(new[] { "first", "second" }, editing.NodeNames);
        }

        [Fact]
        public void SavingANodeThatIsNotAGroupIsRefused()
        {
            GivenTwoNodes();
            var error = Refused(() => Edit(
                "{\"edits\":[{\"kind\":\"saveAsWorkflow\",\"target\":\"0\",\"name\":\"Pulse\"}]}"));

            Assert.Contains("is not a group", error.Message);
            Assert.True(editing.Transaction.RolledBack);
        }

        /// <summary>
        /// An editor built before saveAsWorkflow existed has no such method on its editing service,
        /// and the runtime says so with a missing method error when the call is made.
        /// </summary>
        [Fact]
        public void AnEditorTooOldToSaveAsWorkflowSaysSoAndChangesNothing()
        {
            GivenTwoNodes();
            editing.Append(new GroupWorkflowBuilder());
            editing.NextError = new MissingMethodException("Bonsai.Design.IWorkflowEditingService", "SaveAsWorkflow");
            var error = Refused(() => Edit(
                "{\"edits\":[{\"kind\":\"saveAsWorkflow\",\"target\":\"2\",\"name\":\"Pulse\"}]}"));

            Assert.Contains("edit 0 is a saveAsWorkflow, which this Bonsai editor is too old to apply", error.Message);
            Assert.Contains("Save As Extension", error.Message);
            Assert.True(editing.Transaction.RolledBack);
            Assert.IsType<GroupWorkflowBuilder>(editing.Workflow.Last().Value);
        }

        #endregion

        #region Dry runs and rollback

        [Fact]
        public void ADryRunAppliesTheBatchAndThenLeavesTheWorkflowAsItWas()
        {
            GivenTwoNodes();
            var result = Edit("{\"dryRun\":true,\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\",\"id\":\"lag\"},"
                + "{\"kind\":\"setProperty\",\"target\":\"$lag\",\"name\":\"DueTime\",\"value\":\"PT1S\"}]}");

            // The preview is made by the editor, so the edits really were applied and then undone.
            Assert.Contains("createNode 'Delay' in '' after ''", editing.Calls);
            Assert.Contains("setProperty '2' DueTime=PT1S", editing.Calls);
            Assert.True(result.GetProperty(LiveWorkflowContract.EditWorkflowResult.DryRun).GetBoolean());
            Assert.Equal(2, result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Applied).GetInt32());
            Assert.Equal(new[] { "2" }, Strings(result, LiveWorkflowContract.EditWorkflowResult.Created));

            Assert.False(editing.Transaction.Committed);
            Assert.True(editing.Transaction.RolledBack);
            Assert.Equal(new[] { "first", "second" }, editing.NodeNames);
        }

        [Fact]
        public void AFailingEditRollsTheWholeBatchBack()
        {
            GivenTwoNodes();
            editing.FailAfter = 1;
            editing.NextError = new WorkflowEditException("the editor said no");

            var error = Refused(() => Edit("{\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\"},"
                + "{\"kind\":\"createNode\",\"operator\":\"Take\"}]}"));

            // The first edit applied before the second failed, and it is gone again.
            Assert.Equal("the editor said no", error.Message);
            Assert.Contains("createNode 'Delay' in '' after ''", editing.Calls);
            Assert.False(editing.Transaction.Committed);
            Assert.True(editing.Transaction.RolledBack);
            Assert.Equal(new[] { "first", "second" }, editing.NodeNames);
        }

        #endregion

        #region Refusals

        [Fact]
        public void EditsAreRefusedWhileTheyAreSwitchedOff()
        {
            service.AllowEdits = false;
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}"));

            Assert.Contains("live editing is switched off in the editor", error.Message);
            Assert.Contains("Allow workflow edits checkbox in the Claude Code panel", error.Message);
            Assert.Empty(editing.Calls);
        }

        [Fact]
        public void EditsAreRefusedWhileTheWorkflowIsRunning()
        {
            editing.CanEditValue = false;
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}"));

            Assert.Contains("the workflow is running in the Bonsai editor", error.Message);
            Assert.Contains("nothing was changed", error.Message);
            Assert.DoesNotContain(editing.Calls, call => call.StartsWith("beginEdit"));
        }

        [Fact]
        public void EditsAreRefusedWhileADialogIsOpenAndAllowedOnceItCloses()
        {
            service.EnterDialog();
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}"));

            Assert.Contains("the Bonsai editor is showing a dialog", error.Message);
            Assert.Contains("nothing was changed", error.Message);
            Assert.Empty(editing.Calls);

            service.LeaveDialog();
            Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}");
            Assert.Single(editing.Workflow);
        }

        [Fact]
        public void TwoDialogsHaveToCloseBeforeAnEditIsAllowed()
        {
            service.EnterDialog();
            service.EnterDialog();
            service.LeaveDialog();
            Assert.Contains("showing a dialog", Refused(
                () => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}")).Message);

            service.LeaveDialog();
            Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}");
            Assert.Single(editing.Workflow);
        }

        [Fact]
        public void ADialogThatWasAlreadyOpenDoesNotLeaveTheCounterNegative()
        {
            // The service is created after the dialog, so it only sees the leave.
            service.LeaveDialog();
            service.EnterDialog();
            Assert.Contains("showing a dialog", Refused(
                () => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}")).Message);
        }

        [Fact]
        public void AnEditInsideAnIncludedWorkflowNamesTheIncludedFile()
        {
            GivenAnIncludeAtAddressOne();

            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"delete\",\"target\":\"1.0\"}]}"));

            Assert.StartsWith(LiveWorkflowContract.IncludedWorkflowRefusalPrefix + "sub.bonsai", error.Message);
            Assert.Contains("node 1.0 cannot be changed here", error.Message);
            Assert.DoesNotContain(editing.Calls, call => call.StartsWith("delete"));
            Assert.Equal(2, editing.Workflow.Count);
        }

        [Fact]
        public void AnEditOfAnIncludedWorkflowItselfNamesTheIncludedFile()
        {
            GivenAnIncludeAtAddressOne();

            var error = Refused(() => Edit(
                "{\"workflowPath\":\"1\",\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}"));

            Assert.StartsWith(LiveWorkflowContract.IncludedWorkflowRefusalPrefix + "sub.bonsai", error.Message);
            Assert.Contains("workflow 1 cannot be changed here", error.Message);
            Assert.Empty(editing.Calls);
        }

        [Fact]
        public void TheNodeHoldingAnIncludeIsItselfEditable()
        {
            GivenAnIncludeAtAddressOne();

            Edit("{\"edits\":[{\"kind\":\"delete\",\"target\":\"1\"}]}");

            Assert.Contains("delete '1'", editing.Calls);
            Assert.Single(editing.Workflow);
        }

        [Fact]
        public void ANodeInsideAGroupIsNotMistakenForAnIncludedOne()
        {
            var nested = new ExpressionBuilderGraph();
            nested.Add(new TestBuilder("inner"));
            editing.Append(new GroupWorkflowBuilder(nested));

            // The fake editor only edits the root graph, so this fails for its own reason. What
            // matters is that the include guard let it through.
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"delete\",\"target\":\"0.0\"}]}"));

            Assert.DoesNotContain(LiveWorkflowContract.IncludedWorkflowRefusalPrefix, error.Message);
            Assert.Contains("delete '0.0'", editing.Calls);
        }

        void GivenAnIncludeAtAddressOne()
        {
            editing.Append(new TestBuilder("first"));
            editing.Append(new IncludeWorkflowBuilder { Path = "sub.bonsai" });
        }

        #endregion

        #region Editor errors

        [Fact]
        public void AnEditorRefusalArrivesWithTheEditorsOwnWords()
        {
            editing.NextError = new WorkflowEditException(
                "No operator named 'Tmer' was found in the toolbox. Candidates: Bonsai.Reactive.Timer.");

            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}"));

            Assert.Equal(
                "No operator named 'Tmer' was found in the toolbox. Candidates: Bonsai.Reactive.Timer.",
                error.Message);
        }

        [Fact]
        public void AnEditorRefusalAboutAnIncludedFileIsRewrittenIntoTheFormTheCallerKnows()
        {
            editing.NextError = new WorkflowEditException(
                "The workflow at the path '1' is included from the file 'Extensions\\Logger.bonsai'. "
                + "Edit that file instead.");

            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"delete\",\"target\":\"0\"}]}"));

            Assert.StartsWith(
                LiveWorkflowContract.IncludedWorkflowRefusalPrefix + "Extensions\\Logger.bonsai",
                error.Message);
            Assert.Contains("read only", error.Message);
        }

        [Fact]
        public void AnUnexpectedEditorFailureIsAToolErrorRatherThanAProtocolError()
        {
            editing.NextError = new InvalidOperationException("the editor fell over");

            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"delete\",\"target\":\"0\"}]}"));

            Assert.Equal("the editor fell over", error.Message);
            Assert.True(editing.Transaction.RolledBack);
        }

        [Fact]
        public void AReadThatTheEditorRefusesIsAToolError()
        {
            var provider = new FakeServiceProvider();
            using (var form = new Control { Text = Title })
            using (var refusing = new LiveWorkflowService(new RefusingEditingService(), provider, form))
            {
                var error = Assert.Throws<ToolException>(() => refusing.GetWorkflow(Arguments("{}")));
                Assert.Equal("there is no workflow open in the editor", error.Message);
            }
        }

        #endregion

        #region Operator names

        [Fact]
        public void AToolboxNameIsPassedToTheEditorUnchanged()
        {
            Edit("{\"edits\":["
                + "{\"kind\":\"createNode\",\"operator\":\"Delay\"},"
                + "{\"kind\":\"createNode\",\"operator\":\"Bonsai.Reactive.Take\"}]}");

            Assert.Contains("createNode 'Delay' in '' after ''", editing.Calls);
            Assert.Contains("createNode 'Bonsai.Reactive.Take' in '' after ''", editing.Calls);
        }

        [Fact]
        public void APrefixedNameIsResolvedAgainstTheNamespacesTheWorkflowDeclares()
        {
            // rx:Timer is what the outline prints, and what a model reading it writes back. The
            // toolbox has never heard of it, so the prefix is resolved from the workflow itself.
            var result = Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"rx:Timer\",\"id\":\"tick\"}]}");

            Assert.Contains("createNode 'Bonsai.Reactive.Timer' in '' after ''", editing.Calls);
            Assert.Equal("0", result.GetProperty(LiveWorkflowContract.EditWorkflowResult.Aliases).GetProperty("tick").GetString());
        }

        [Fact]
        public void APrefixTheWorkflowDoesNotDeclareIsRefusedWithTheFormThatWorks()
        {
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"zz:Timer\"}]}"));

            Assert.Contains(
                "by the xmlns prefix 'zz', which the open workflow does not declare as an operator namespace",
                error.Message);
            Assert.Contains("either 'Timer' or the fully qualified name", error.Message);
            Assert.Contains("Candidates: Bonsai.Reactive.Timer, Bonsai.Dsp.Timer", error.Message);
            Assert.DoesNotContain(editing.Calls, call => call.StartsWith("createNode"));
        }

        [Fact]
        public void APrefixDeclaredForSomethingOtherThanAClrNamespaceIsRefused()
        {
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"xsi:Timer\"}]}"));

            // xsi is declared, but for a schema, not for a CLR namespace holding operators.
            Assert.Contains("does not declare as an operator namespace", error.Message);
        }

        [Fact]
        public void AnAmbiguousNameIsLeftForTheEditorToReportWithItsCandidates()
        {
            // Two operators are called Timer in this toolbox, which is the editor's error to make.
            var error = Refused(() => Edit("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Timer\"}]}"));

            Assert.Contains("The operator name 'Timer' is ambiguous", error.Message);
        }

        #endregion

        #region The tools

        [Fact]
        public void TheToolsCarryTheContractNamesAndSchemasThatParse()
        {
            var tools = LiveWorkflowTools.Create(service);

            Assert.Equal(
                new[] { LiveProtocol.GetLiveWorkflowTool, LiveProtocol.EditWorkflowTool },
                tools.Select(tool => tool.Name).ToArray());
            foreach (var tool in tools)
            {
                using (var schema = JsonDocument.Parse(tool.InputSchemaJson))
                {
                    Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
                }

                Assert.False(string.IsNullOrEmpty(tool.Description));
            }
        }

        [Fact]
        public async Task TheEditToolAnswersThroughTheService()
        {
            var tool = LiveWorkflowTools.Create(service).Single(t => t.Name == LiveProtocol.EditWorkflowTool);
            var text = await tool.Handler(
                Arguments("{\"edits\":[{\"kind\":\"createNode\",\"operator\":\"Delay\"}]}"),
                CancellationToken.None);

            Assert.Contains("\"applied\":1", text);
            Assert.Single(editing.Workflow);
        }

        #endregion

        /// <summary>An editor with no workflow open, which refuses to serialize anything.</summary>
        sealed class RefusingEditingService : IWorkflowEditingService
        {
            public bool CanEdit
            {
                get { return true; }
            }

            public string GetWorkflowXml(string workflowPath)
            {
                throw new WorkflowEditException("there is no workflow open in the editor");
            }

            public System.Collections.Generic.IReadOnlyList<WorkflowOperatorDescriptor> FindOperators(
                string query, int maxResults)
            {
                return new WorkflowOperatorDescriptor[0];
            }

            public IWorkflowEditTransaction BeginEdit(string description)
            {
                throw new NotSupportedException();
            }

            public string CreateNode(string workflowPath, string operatorName, string targetNodePath, bool branch)
            {
                throw new NotSupportedException();
            }

            public string CreateInclude(string workflowPath, string includePath, string targetNodePath, bool branch)
            {
                throw new NotSupportedException();
            }

            public string CreateSubject(string workflowPath, string subjectName, bool multicast, string targetNodePath, bool branch)
            {
                throw new NotSupportedException();
            }

            public void Connect(string sourceNodePath, string targetNodePath)
            {
                throw new NotSupportedException();
            }

            public void Disconnect(string sourceNodePath, string targetNodePath)
            {
                throw new NotSupportedException();
            }

            public void Delete(System.Collections.Generic.IReadOnlyList<string> nodePaths)
            {
                throw new NotSupportedException();
            }

            public void SetProperty(string nodePath, string propertyName, string value)
            {
                throw new NotSupportedException();
            }

            public string Group(System.Collections.Generic.IReadOnlyList<string> nodePaths)
            {
                throw new NotSupportedException();
            }

            public void Ungroup(System.Collections.Generic.IReadOnlyList<string> nodePaths)
            {
                throw new NotSupportedException();
            }

            public void Enable(System.Collections.Generic.IReadOnlyList<string> nodePaths)
            {
                throw new NotSupportedException();
            }

            public void Disable(System.Collections.Generic.IReadOnlyList<string> nodePaths)
            {
                throw new NotSupportedException();
            }

            public string SaveAsWorkflow(string nodePath, string name, bool overwrite)
            {
                throw new NotSupportedException();
            }
        }
    }
}
