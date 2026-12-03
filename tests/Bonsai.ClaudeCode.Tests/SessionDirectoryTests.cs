using System;
using System.IO;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The folder the panel starts Claude Code in: the workflow folder whenever there is one, and the
    /// environment root while the editor has none yet.
    /// </summary>
    public class SessionDirectoryTests
    {
        const string Documents = @"C:\Users\someone\Documents";
        const string Editor = @"C:\work\rig\.bonsai";
        const string EnvironmentRoot = @"C:\work\rig";

        static readonly Func<string, bool> NoConfig = folder => false;
        static readonly Func<string, bool> AnyConfig = folder => true;

        [Fact]
        public void AnUntitledEditorInMyDocumentsStartsInTheEnvironmentRoot()
        {
            Assert.Equal(EnvironmentRoot, SessionDirectory.Resolve(Documents, Editor, Documents, NoConfig));
        }

        [Fact]
        public void AnEditorStillInItsOwnFolderStartsInTheEnvironmentRoot()
        {
            // The configuration beside the executable belongs to the environment, so it does not
            // make the editor folder a workflow folder.
            Assert.Equal(EnvironmentRoot, SessionDirectory.Resolve(Editor, Editor, Documents, AnyConfig));
        }

        [Fact]
        public void TheFoldersAreComparedHoweverTheyAreWritten()
        {
            Assert.Equal(
                EnvironmentRoot,
                SessionDirectory.Resolve(Documents.ToUpperInvariant() + @"\", Editor + @"\", Documents, NoConfig));
            Assert.Equal(EnvironmentRoot, SessionDirectory.Resolve(Editor.ToLowerInvariant(), Editor + @"\", Documents, NoConfig));
        }

        [Fact]
        public void AWorkflowFolderIsKept()
        {
            const string workflowFolder = @"C:\work\rig\experiments";

            Assert.Equal(workflowFolder, SessionDirectory.Resolve(workflowFolder, Editor, Documents, NoConfig));
            Assert.Equal(workflowFolder, SessionDirectory.Resolve(workflowFolder, Editor, Documents, AnyConfig));
        }

        [Fact]
        public void MyDocumentsInsideAnEnvironmentIsKept()
        {
            Assert.Equal(Documents, SessionDirectory.Resolve(Documents, Editor, Documents, AnyConfig));
        }

        [Fact]
        public void AnEditorOutsideAnEnvironmentFolderChangesNothing()
        {
            const string globalEditor = @"C:\Users\someone\AppData\Local\Bonsai";

            Assert.Equal(Documents, SessionDirectory.Resolve(Documents, globalEditor, Documents, NoConfig));
            Assert.Equal(globalEditor, SessionDirectory.Resolve(globalEditor, globalEditor, Documents, NoConfig));
        }

        [Fact]
        public void MissingInformationChangesNothing()
        {
            Assert.Null(SessionDirectory.Resolve(null, Editor, Documents, NoConfig));
            Assert.Equal(Documents, SessionDirectory.Resolve(Documents, null, Documents, NoConfig));
            Assert.Equal(Documents, SessionDirectory.Resolve(Documents, Editor, null, NoConfig));
        }

        [Fact]
        public void TheProjectConfigIsFoundAtOrAboveAFolder()
        {
            var root = Path.Combine(Path.GetTempPath(), "SessionDirectoryTests", Guid.NewGuid().ToString("N"));
            var nested = Path.Combine(root, "a", "b");
            try
            {
                Directory.CreateDirectory(nested);
                Assert.False(SessionDirectory.HasProjectConfig(nested));

                Directory.CreateDirectory(Path.Combine(root, ".bonsai"));
                File.WriteAllText(Path.Combine(root, ".bonsai", "Bonsai.config"), "<PackageConfiguration />");
                Assert.True(SessionDirectory.HasProjectConfig(nested));
                Assert.True(SessionDirectory.HasProjectConfig(root));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void TheSessionFolderIsAdvertisedBesideTheWorkflowFolder()
        {
            var state = EditorWorkflowState.FromTitle("Bonsai", Documents, EnvironmentRoot);

            Assert.Equal(Documents, state.WorkspaceFolders[0]);
            Assert.Contains(EnvironmentRoot, state.WorkspaceFolders);
        }

        [Fact]
        public void TheWorkflowFolderIsNotAdvertisedTwice()
        {
            const string workflowFolder = @"C:\work\rig\experiments";
            var state = EditorWorkflowState.FromTitle("ticker.bonsai - Bonsai", workflowFolder, workflowFolder.ToUpperInvariant());

            Assert.Single(state.WorkspaceFolders, folder => folder.Equals(workflowFolder, StringComparison.OrdinalIgnoreCase));
        }
    }
}
