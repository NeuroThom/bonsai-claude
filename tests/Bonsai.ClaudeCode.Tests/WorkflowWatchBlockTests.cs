using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The watch block formatter, fed readings built by hand, so every rule of the format is
    /// checked without an editor or a running workflow.
    /// </summary>
    public class WorkflowWatchBlockTests
    {
        static readonly string NewLine = Environment.NewLine;

        static WorkflowWatchNodeReading Node(
            string path,
            string name,
            string type,
            WorkflowWatchStatus status,
            long values = 0,
            double rate = 0,
            string errorType = null,
            string errorMessage = null,
            string valueSize = null)
        {
            var snapshot = new WorkflowWatchCounter.Snapshot(
                status, 1, values, errorType != null ? 1 : 0, 0, 0, rate, null, errorType, errorMessage);
            return new WorkflowWatchNodeReading(path, name, type, true, snapshot, valueSize);
        }

        static WorkflowWatchNodeReading Silent(string path, string name, string type)
        {
            return new WorkflowWatchNodeReading(path, name, type, false, null);
        }

        static WorkflowWatchReading Reading(bool running, double seconds, params WorkflowWatchNodeReading[] nodes)
        {
            return new WorkflowWatchReading(running, TimeSpan.FromSeconds(seconds), nodes);
        }

        static string[] Lines(string block)
        {
            return block.Split(new[] { NewLine }, StringSplitOptions.None);
        }

        /// <summary>Parses the comment inside an element and returns its text.</summary>
        static string ParseComment(string comment)
        {
            using (var reader = XmlReader.Create(new StringReader("<root>" + comment + "</root>")))
            {
                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.Comment)
                    {
                        return reader.Value;
                    }
                }
            }

            throw new InvalidOperationException("No comment was found.");
        }

        [Fact]
        public void TheBlockFollowsTheDocumentedFormat()
        {
            var reading = Reading(
                true,
                12.4,
                Node("0.3", "BinaryRegionAnalysis", "ConnectedComponentCollection", WorkflowWatchStatus.Notifying, 372, 30),
                Node("0.4", "LargestBinaryRegion", "ConnectedComponent", WorkflowWatchStatus.Active),
                Node("0.5", "CsvWriter", "ConnectedComponent", WorkflowWatchStatus.Error, 12,
                    errorType: "InvalidOperationException", errorMessage: "The file already exists."));

            var block = WorkflowWatchBlock.Format(reading, new[] { "0.3", "0.4", "0.5" });

            Assert.Equal(
                "Watch: running, listening for 12.4 s" + NewLine +
                "0.3 BinaryRegionAnalysis: ConnectedComponentCollection, Notifying, 372 values, 30.0 per second" + NewLine +
                "0.4 LargestBinaryRegion: ConnectedComponent, Active, 0 values" + NewLine +
                "0.5 CsvWriter: ConnectedComponent, Error, 12 values, InvalidOperationException: The file already exists.",
                block);
        }

        [Fact]
        public void AStoppedReadingSaysHowLongTheListenerListened()
        {
            var block = WorkflowWatchBlock.Format(Reading(false, 3), null);

            Assert.Equal("Watch: stopped, listened for 3.0 s", block);
        }

        [Fact]
        public void TheRateIsPrintedOnlyForANodeWhichIsNotifying()
        {
            var reading = Reading(
                false,
                1,
                Node("0", "Timer", "long", WorkflowWatchStatus.Completed, 5, 5),
                Node("1", "Sample", "long", WorkflowWatchStatus.Notifying, 1, 0.26));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "0", "1" }));

            Assert.Equal("0 Timer: long, Completed, 5 values", lines[1]);
            Assert.Equal("1 Sample: long, Notifying, 1 value, 0.3 per second", lines[2]);
        }

        [Fact]
        public void ANodeWithNotificationsOffSaysSoInsteadOfItsCounts()
        {
            var reading = Reading(true, 1, Silent("0", "Timer", "long"), Silent("1", "Group", null));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "0", "1" }));

            Assert.Equal("0 Timer: long, notifications off", lines[1]);
            Assert.Equal("1 Group: notifications off", lines[2]);
        }

        [Fact]
        public void ANodeWhichProducesNoSequenceHasNoType()
        {
            var reading = Reading(true, 1, Node("2", "Disabled", null, WorkflowWatchStatus.Ready));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "2" }));

            Assert.Equal("2 Disabled: Ready, 0 values", lines[1]);
        }

        [Fact]
        public void SelectedNodesAreListedInTheOrderOfTheReadingAndOnlyWhenTheyHaveOne()
        {
            var reading = Reading(
                true,
                1,
                Node("0", "A", "int", WorkflowWatchStatus.Active),
                Node("1", "B", "int", WorkflowWatchStatus.Active),
                Node("2", "C", "int", WorkflowWatchStatus.Active));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "2", "0", "9" }));

            Assert.Equal(3, lines.Length);
            Assert.StartsWith("0 A:", lines[1]);
            Assert.StartsWith("2 C:", lines[2]);
        }

        [Fact]
        public void NodesInErrorWhichAreNotSelectedFollowTheSelectedNodesOnce()
        {
            var reading = Reading(
                false,
                2,
                Node("0", "Failing", "int", WorkflowWatchStatus.Error, errorType: "IOException", errorMessage: "Gone."),
                Node("1", "Selected", "int", WorkflowWatchStatus.Completed, 4),
                Node("2", "SelectedFailing", "int", WorkflowWatchStatus.Error, errorType: "IOException"),
                Node("3", "Quiet", "int", WorkflowWatchStatus.Completed));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "1", "2" }));

            Assert.Equal(
                new[]
                {
                    "Watch: stopped, listened for 2.0 s",
                    "1 Selected: int, Completed, 4 values",
                    "2 SelectedFailing: int, Error, 0 values, IOException",
                    "0 Failing: int, Error, 0 values, IOException: Gone.",
                },
                lines);
        }

        [Fact]
        public void WithNothingSelectedTheBlockHoldsTheFirstLineAndTheNodesInError()
        {
            var reading = Reading(
                true,
                0.04,
                Node("0", "Fine", "int", WorkflowWatchStatus.Notifying, 9, 3),
                Node("1", "Failing", "int", WorkflowWatchStatus.Error, errorType: "IOException", errorMessage: "Gone."));

            Assert.Equal(
                "Watch: running, listening for 0.0 s" + NewLine + "1 Failing: int, Error, 0 values, IOException: Gone.",
                WorkflowWatchBlock.Format(reading, null));
            Assert.Equal(
                WorkflowWatchBlock.Format(reading, null),
                WorkflowWatchBlock.Format(reading, new string[0]));
        }

        [Fact]
        public void AtMostTwentySelectedNodesAndTenNodesInErrorAreListed()
        {
            var nodes = new List<WorkflowWatchNodeReading>();
            var selected = new List<string>();
            for (int i = 0; i < 25; i++)
            {
                var path = "0." + i;
                nodes.Add(Node(path, "Selected" + i, "int", WorkflowWatchStatus.Active));
                selected.Add(path);
            }

            for (int i = 0; i < 13; i++)
            {
                nodes.Add(Node("1." + i, "Failing" + i, "int", WorkflowWatchStatus.Error, errorType: "IOException"));
            }

            var lines = Lines(WorkflowWatchBlock.Format(Reading(true, 1, nodes.ToArray()), selected));

            Assert.Equal(1 + 20 + 10 + 1, lines.Length);
            Assert.StartsWith("0.19 Selected19:", lines[20]);
            Assert.StartsWith("1.0 Failing0:", lines[21]);
            Assert.StartsWith("1.9 Failing9:", lines[30]);
            Assert.Equal("Not listed: 5 more selected nodes and 3 more nodes in error.", lines[31]);
        }

        [Fact]
        public void TheLineOfNodesLeftOutCountsInTheSingular()
        {
            var nodes = new List<WorkflowWatchNodeReading>();
            for (int i = 0; i < 11; i++)
            {
                nodes.Add(Node(i.ToString(CultureInfo.InvariantCulture), "Failing", "int", WorkflowWatchStatus.Error));
            }

            var lines = Lines(WorkflowWatchBlock.Format(Reading(true, 1, nodes.ToArray()), null));

            Assert.Equal("Not listed: 1 more node in error.", lines.Last());
        }

        [Fact]
        public void NumbersUseTheInvariantCultureWhateverTheCurrentCulture()
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                var reading = Reading(true, 1234.56, Node("0", "Timer", "long", WorkflowWatchStatus.Notifying, 123456, 2.5));

                var block = WorkflowWatchBlock.Format(reading, new[] { "0" });

                Assert.Equal(
                    "Watch: running, listening for 1234.6 s" + NewLine +
                    "0 Timer: long, Notifying, 123456 values, 2.5 per second",
                    block);
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        [Fact]
        public void AMultiLineErrorMessageIsReducedToOneLineOfAtMostTwoHundredCharacters()
        {
            var message = "The first line.\r\n   The second line,\tafter a tab.\n" + new string('x', 400);
            var reading = Reading(false, 1, Node("0", "Writer", "int", WorkflowWatchStatus.Error,
                errorType: "IOException", errorMessage: message));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "0" }));

            Assert.Equal(2, lines.Length);
            const string prefix = "0 Writer: int, Error, 0 values, IOException: ";
            Assert.StartsWith(prefix + "The first line. The second line, after a tab. xxx", lines[1]);
            var shown = lines[1].Substring(prefix.Length);
            Assert.Equal(WorkflowWatchBlock.MaxErrorMessageLength, shown.Length);
            Assert.EndsWith("...", shown);
        }

        [Fact]
        public void AShortMessageIsKeptWhole()
        {
            var message = new string('y', WorkflowWatchBlock.MaxErrorMessageLength);
            var reading = Reading(false, 1, Node("0", "Writer", "int", WorkflowWatchStatus.Error,
                errorType: "IOException", errorMessage: message));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "0" }));

            Assert.EndsWith(": " + message, lines[1]);
        }

        [Fact]
        public void TheBlockIsAWellFormedCommentWhateverTheNodesAreCalled()
        {
            var reading = Reading(
                false,
                1,
                Node("0", "Double--Hyphen", "Tuple<int, double>", WorkflowWatchStatus.Notifying, 1, 1),
                Node("1", "Trailing-", "int---", WorkflowWatchStatus.Error,
                    errorType: "Bad--Exception", errorMessage: "A -- B --- C\0 \u001b[31m end -"),
                Node("2", "Lone\uD800Surrogate", "int", WorkflowWatchStatus.Active));

            var comment = WorkflowWatchBlock.FormatComment(reading, new[] { "0", "1", "2" });

            Assert.StartsWith("<!-- Watch: stopped, listened for 1.0 s", comment);
            Assert.EndsWith(" -->", comment);
            var body = comment.Substring(4, comment.Length - 7);
            Assert.DoesNotContain("--", body);
            Assert.False(body.EndsWith("-", StringComparison.Ordinal));
            Assert.Equal(body, ParseComment(comment).Replace("\n", NewLine));
            Assert.Contains("0 Double- -Hyphen: Tuple<int, double>, Notifying", comment);
            Assert.Contains("Bad- -Exception: A - - B - - - C", comment);
        }

        [Fact]
        public void AnErrorMessageWithDoubleHyphensStaysWithinTheLimit()
        {
            var message = string.Concat(Enumerable.Repeat("--", 150));
            var reading = Reading(false, 1, Node("0", "Writer", "int", WorkflowWatchStatus.Error,
                errorType: "IOException", errorMessage: message));

            var comment = WorkflowWatchBlock.FormatComment(reading, new[] { "0" });

            var line = Lines(comment)[1];
            const string prefix = "0 Writer: int, Error, 0 values, IOException: ";
            var shown = line.Substring(prefix.Length, line.Length - prefix.Length - " -->".Length);
            Assert.True(shown.Length <= WorkflowWatchBlock.MaxErrorMessageLength);
            Assert.DoesNotContain("--", comment.Substring(4, comment.Length - 7));
            ParseComment(comment);
        }

        [Fact]
        public void AKnownSizeIsPrintedBeforeTheError()
        {
            var reading = Reading(
                true,
                1,
                Node("0.3", "BinaryRegionAnalysis", "ConnectedComponentCollection", WorkflowWatchStatus.Notifying, 372, 30,
                    valueSize: "0 items"),
                Node("0.5", "CsvWriter", "ConnectedComponent", WorkflowWatchStatus.Error, 12,
                    errorType: "InvalidOperationException", errorMessage: "The file already exists.", valueSize: "3 items"));

            var lines = Lines(WorkflowWatchBlock.Format(reading, new[] { "0.3", "0.5" }));

            Assert.Equal(
                "0.3 BinaryRegionAnalysis: ConnectedComponentCollection, Notifying, 372 values, 30.0 per second, last value 0 items",
                lines[1]);
            Assert.Equal(
                "0.5 CsvWriter: ConnectedComponent, Error, 12 values, last value 3 items, InvalidOperationException: The file already exists.",
                lines[2]);
        }

        [Fact]
        public void ASizeIsMadeSafeInsideTheComment()
        {
            var reading = Reading(true, 1, Node("0", "Source", "object", WorkflowWatchStatus.Active,
                valueSize: "Odd--Type-"));

            var comment = WorkflowWatchBlock.FormatComment(reading, new[] { "0" });

            Assert.Contains("0 Source: object, Active, 0 values, last value Odd- -Type-  -->", comment);
            ParseComment(comment);
        }

        [Fact]
        public void TheHeaderForNoSelectionIsAWellFormedCommentNamingTheWorkflow()
        {
            var named = WorkflowWatchBlock.NoSelectionHeader("odd--name-.bonsai");
            var untitled = WorkflowWatchBlock.NoSelectionHeader(null);

            Assert.Equal(
                "<!-- No nodes are currently selected in the Bonsai editor, in odd- -name-.bonsai; " +
                "this is a watch reading of the workflow, not a line range of the file. -->",
                named);
            ParseComment(named);
            Assert.Contains("in the untitled workflow;", untitled);
        }
    }
}
