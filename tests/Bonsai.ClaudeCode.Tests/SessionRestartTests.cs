using System;
using System.IO;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The conversation survives an editor restart: the panel resumes it when the next editor starts
    /// in the same folder soon after, and starts a fresh one in every other case.
    /// </summary>
    public class SessionRestartTests : IDisposable
    {
        const string Folder = @"C:\work\rig";
        const string SessionId = "6f1c2d3e-4a5b-4c6d-8e9f-0a1b2c3d4e5f";
        static readonly DateTime Closed = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        static readonly Func<string, bool> Kept = id => true;

        readonly string records = Path.Combine(Path.GetTempPath(), "bonsai-claude-restart-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(records))
            {
                Directory.Delete(records, recursive: true);
            }
        }

        static RestartRecord Record(string folder = Folder, DateTime? saved = null, string sessionId = SessionId)
        {
            return new RestartRecord(sessionId, folder, saved ?? Closed, panelShowing: true);
        }

        #region Capturing at close

        [Fact]
        public void AConversationCapturedAtCloseIsRecordedOnRestart()
        {
            var capture = new RestartCapture();
            capture.OnClosing(cancelled: false, sessionActive: true, sessionId: SessionId, sessionFolder: Folder, showing: true);

            // the terminal may report the end of the session before the plugin is disposed, and the
            // record is made from what was captured all the same
            var record = capture.CreateRecord("InstallPackage", Closed);
            Assert.NotNull(record);
            Assert.Equal(SessionId, record.SessionId);
            Assert.Equal(Folder, record.Folder);
            Assert.Equal(Closed, record.SavedUtc);
            Assert.True(record.PanelShowing);
        }

        [Fact]
        public void ACancelledCloseLeavesNothingCaptured()
        {
            var capture = new RestartCapture();
            capture.OnClosing(cancelled: false, sessionActive: true, sessionId: SessionId, sessionFolder: Folder, showing: true);
            capture.OnClosing(cancelled: true, sessionActive: true, sessionId: SessionId, sessionFolder: Folder, showing: true);

            Assert.False(capture.HasConversation);
            Assert.Null(capture.CreateRecord("InstallPackage", Closed));
        }

        [Fact]
        public void ALaterCloseReplacesWhatAnEarlierOneCaptured()
        {
            const string NewSessionId = "11111111-2222-4333-8444-555555555555";
            var capture = new RestartCapture();
            capture.OnClosing(cancelled: false, sessionActive: true, sessionId: SessionId, sessionFolder: Folder, showing: true);
            capture.OnClosing(cancelled: false, sessionActive: true, sessionId: NewSessionId, sessionFolder: Folder, showing: false);

            var record = capture.CreateRecord("ReloadEditor", Closed);
            Assert.Equal(NewSessionId, record.SessionId);
            Assert.False(record.PanelShowing);
        }

        [Fact]
        public void NoConversationOrALastExitRecordsNothing()
        {
            var inactive = new RestartCapture();
            inactive.OnClosing(cancelled: false, sessionActive: false, sessionId: SessionId, sessionFolder: Folder, showing: true);
            Assert.Null(inactive.CreateRecord("InstallPackage", Closed));

            var notStarted = new RestartCapture();
            notStarted.OnClosing(cancelled: false, sessionActive: true, sessionId: null, sessionFolder: null, showing: false);
            Assert.Null(notStarted.CreateRecord("InstallPackage", Closed));

            var leaving = new RestartCapture();
            leaving.OnClosing(cancelled: false, sessionActive: true, sessionId: SessionId, sessionFolder: Folder, showing: true);
            Assert.Null(leaving.CreateRecord("Exit", Closed));
            Assert.Null(leaving.CreateRecord(null, Closed));

            Assert.Null(new RestartCapture().CreateRecord("InstallPackage", Closed));
        }

        #endregion

        #region Deciding

        [Fact]
        public void AStartInTheSameFolderSoonAfterResumesTheConversation()
        {
            Assert.Equal(SessionId, SessionRestart.Decide(Record(), Folder, Closed.AddSeconds(20), Kept));
            Assert.Equal(SessionId, SessionRestart.Decide(Record(), Folder, Closed + SessionRestart.MaxAge, Kept));
        }

        [Fact]
        public void TheFolderIsComparedHoweverItIsWritten()
        {
            Assert.Equal(SessionId, SessionRestart.Decide(Record(), Folder.ToUpperInvariant() + @"\", Closed.AddSeconds(5), Kept));
        }

        [Fact]
        public void AStartInAnotherFolderStartsFresh()
        {
            Assert.Null(SessionRestart.Decide(Record(), @"C:\work\other", Closed.AddSeconds(5), Kept));
        }

        [Fact]
        public void AStartTooLongAfterStartsFresh()
        {
            Assert.Null(SessionRestart.Decide(Record(), Folder, Closed + SessionRestart.MaxAge + TimeSpan.FromSeconds(1), Kept));
        }

        [Fact]
        public void ARecordFromTheFutureIsNotTrusted()
        {
            // A clock that went backwards says nothing about how recently the editor closed.
            Assert.Null(SessionRestart.Decide(Record(), Folder, Closed.AddMinutes(-1), Kept));
        }

        [Fact]
        public void NoRecordOrABrokenOneStartsFresh()
        {
            Assert.Null(SessionRestart.Decide(null, Folder, Closed, Kept));
            Assert.Null(SessionRestart.Decide(Record(sessionId: "not a session"), Folder, Closed, Kept));
            Assert.Null(SessionRestart.Decide(Record(folder: string.Empty), Folder, Closed, Kept));
        }

        [Fact]
        public void AConversationWithNothingSaidStartsFresh()
        {
            // Claude Code writes no transcript until something is said, and resuming an id it
            // never saved fails, which would leave the panel with a session that exited at once.
            Assert.Null(SessionRestart.Decide(Record(), Folder, Closed.AddSeconds(5), id => false));
        }

        [Theory]
        [InlineData("ReloadEditor", true)]
        [InlineData("ManagePackages", true)]
        [InlineData("OpenGallery", true)]
        [InlineData("InstallPackage", true)]
        [InlineData("Exit", false)]
        [InlineData(null, false)]
        [InlineData("", false)]
        public void OnlyAnEditorThatIsComingBackLeavesARecord(string editorResult, bool restart)
        {
            Assert.Equal(restart, SessionRestart.IsRestart(editorResult));
        }

        #endregion

        #region Storing

        [Fact]
        public void ARecordIsFoundUntilItIsTakenAndTakenOnce()
        {
            SessionRestart.Save(records, Record());

            var found = SessionRestart.Find(records, Folder, Closed.AddSeconds(5));
            Assert.NotNull(found);
            Assert.Equal(SessionId, found.SessionId);
            Assert.Equal(Folder, found.Folder);
            Assert.Equal(Closed, found.SavedUtc);
            Assert.True(found.PanelShowing);

            Assert.NotNull(SessionRestart.Take(records, Folder, Closed.AddSeconds(6)));
            Assert.Null(SessionRestart.Take(records, Folder, Closed.AddSeconds(7)));
            Assert.Null(SessionRestart.Find(records, Folder, Closed.AddSeconds(8)));
        }

        [Fact]
        public void EachFolderHasARecordOfItsOwn()
        {
            SessionRestart.Save(records, Record());
            SessionRestart.Save(records, Record(folder: @"C:\work\other", sessionId: Guid.NewGuid().ToString()));

            Assert.Equal(SessionId, SessionRestart.Take(records, Folder, Closed).SessionId);
            Assert.NotNull(SessionRestart.Take(records, @"C:\work\other", Closed));
        }

        [Fact]
        public void AnExpiredRecordIsDeletedWhenItIsFoundAndWhenAnotherIsWritten()
        {
            SessionRestart.Save(records, Record());
            Assert.Null(SessionRestart.Find(records, Folder, Closed.AddHours(1)));
            Assert.Empty(Directory.GetFiles(records));

            SessionRestart.Save(records, Record());
            SessionRestart.Save(records, Record(folder: @"C:\work\other", saved: Closed.AddHours(1)));
            Assert.Single(Directory.GetFiles(records));
        }

        [Fact]
        public void TheRecordIsKeptUnderLocalApplicationData()
        {
            Assert.Equal(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Bonsai.ClaudeCode",
                    "Restart"),
                SessionRestart.RecordFolder);
        }

        [Fact]
        public void ATranscriptIsLookedForInEveryProjectFolder()
        {
            var projects = Path.Combine(records, "projects");
            Directory.CreateDirectory(Path.Combine(projects, "C--work-rig"));
            Assert.False(SessionRestart.TranscriptExists(projects, SessionId));

            File.WriteAllText(Path.Combine(projects, "C--work-rig", SessionId + ".jsonl"), "{}");
            Assert.True(SessionRestart.TranscriptExists(projects, SessionId));
            Assert.False(SessionRestart.TranscriptExists(Path.Combine(records, "missing"), SessionId));
        }

        #endregion

        #region Command line

        [Fact]
        public void ANewConversationIsStartedUnderItsOwnId()
        {
            var arguments = ClaudeSessionOptions.WithSession(
                ClaudeSessionOptions.BuildArguments(@"C:\s\mcp.json", @"C:\s\primer.md"), SessionId, resume: false);

            Assert.StartsWith("--ide --session-id " + SessionId + " --mcp-config ", arguments);
            Assert.EndsWith("--append-system-prompt-file \"C:\\s\\primer.md\"", arguments);
        }

        [Fact]
        public void AConversationLeftByARestartIsResumed()
        {
            Assert.Equal(
                "--ide --resume " + SessionId,
                ClaudeSessionOptions.WithSession(ClaudeSessionOptions.IdeArgument, SessionId, resume: true));
        }

        [Fact]
        public void NoIdLeavesTheCommandLineAsItWas()
        {
            Assert.Equal(ClaudeSessionOptions.IdeArgument, ClaudeSessionOptions.WithSession(ClaudeSessionOptions.IdeArgument, null, resume: false));
        }

        [Fact]
        public void EveryNewConversationGetsADifferentWellFormedId()
        {
            var first = SessionRestart.NewSessionId();
            var second = SessionRestart.NewSessionId();
            Guid parsed;
            Assert.True(Guid.TryParse(first, out parsed));
            Assert.NotEqual(first, second);
            Assert.Equal(36, first.Length);
        }

        #endregion
    }
}
