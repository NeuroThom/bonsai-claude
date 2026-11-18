using System.Diagnostics;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Tests;

public class EditorDetectionTests
{
    static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    /// <summary>A settings file in the editor's format whose entries point at this test's fixtures.</summary>
    static string WriteSettingsFixture()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bonsai-mcp-tests-{Guid.NewGuid():N}", "Bonsai.exe.settings");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <EditorSettings>
              <WindowState>Maximized</WindowState>
              <RecentlyUsedFiles>
                <RecentlyUsedFile>
                  <Timestamp>2026-09-01T10:00:00.0000000+01:00</Timestamp>
                  <Name>{Path.Combine(Fixtures, "includes.bonsai")}</Name>
                </RecentlyUsedFile>
                <RecentlyUsedFile>
                  <Timestamp>2026-09-17T20:30:45.0748644+01:00</Timestamp>
                  <Name>{Path.Combine(Fixtures, "multi-speaker.bonsai")}</Name>
                </RecentlyUsedFile>
                <RecentlyUsedFile>
                  <Timestamp>2026-09-10T12:00:00.0000000+01:00</Timestamp>
                  <Name>C:\gone\includes.bonsai</Name>
                </RecentlyUsedFile>
              </RecentlyUsedFiles>
            </EditorSettings>
            """);
        return path;
    }

    [Fact]
    public void ReadsOwnCurrentDirectoryAndCommandLineFromThePeb()
    {
        var parameters = ProcessInspector.TryRead(Environment.ProcessId);
        Assert.NotNull(parameters);
        Assert.Equal(
            Environment.CurrentDirectory.TrimEnd(Path.DirectorySeparatorChar),
            parameters.CurrentDirectory.TrimEnd(Path.DirectorySeparatorChar),
            ignoreCase: true);
        Assert.NotEmpty(parameters.Arguments);
        Assert.Contains(Process.GetCurrentProcess().ProcessName, parameters.CommandLine, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Process.GetCurrentProcess().ProcessName, parameters.Arguments[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReturnsNullForAProcessThatDoesNotExist()
    {
        // Pid 4 is System: access is denied to a normal user, so the PEB read must fail cleanly.
        Assert.Null(ProcessInspector.TryRead(4));
        Assert.Null(ProcessInspector.TryRead(int.MaxValue - 1));
    }

    [Fact]
    public void SplitsCommandLinesLikeTheCRuntime()
    {
        var args = ProcessInspector.SplitCommandLine(@"""C:\Program Files\Bonsai\Bonsai.exe"" --no-boot ""C:\dev\my lab\main.bonsai"" --@pipe abc");
        Assert.Equal([@"C:\Program Files\Bonsai\Bonsai.exe", "--no-boot", @"C:\dev\my lab\main.bonsai", "--@pipe", "abc"], args);
        Assert.Empty(ProcessInspector.SplitCommandLine(""));
    }

    [Theory]
    [InlineData(new[] { "Bonsai.exe", "--no-boot", "x.bonsai", "--@pipe", "guid" }, true)]
    [InlineData(new[] { "Bonsai.exe", "--reload-editor", "--@pipe", "guid" }, true)]
    [InlineData(new[] { "Bonsai.exe", "x.bonsai" }, false)]
    [InlineData(new[] { "Bonsai.exe", "--package-manager", "--@pipe", "guid" }, false)]
    [InlineData(new[] { "Bonsai.exe", "--package-manager:updates", "--@pipe", "guid" }, false)]
    [InlineData(new[] { "Bonsai.exe", "--gallery", "--@pipe", "guid" }, false)]
    [InlineData(new[] { "Bonsai.exe", "x.bonsai", "--export-image", "x.svg", "--@pipe", "guid" }, false)]
    [InlineData(new[] { "Bonsai.exe", "x.bonsai", "--no-editor", "--start" }, false)]
    public void RecognisesEditorCommandLines(string[] arguments, bool expected)
    {
        Assert.Equal(expected, EditorDetector.IsEditorCommandLine(arguments));
    }

    [Fact]
    public void ReadsRecentFilesMostRecentFirst()
    {
        var settings = WriteSettingsFixture();
        var recent = RecentFilesFallback.Read(settings);
        Assert.Equal(3, recent.Count);
        Assert.EndsWith("multi-speaker.bonsai", recent[0].Path);
        Assert.True(recent[0].Timestamp > recent[1].Timestamp);
        Assert.True(recent[1].Timestamp > recent[2].Timestamp);
        Assert.Empty(RecentFilesFallback.Read(Path.Combine(AppContext.BaseDirectory, "missing.settings")));
    }

    [Fact]
    public void FindsAnExistingRecentFileByName()
    {
        // Two includes.bonsai entries: the newer one no longer exists, so the fixture copy wins.
        var settings = WriteSettingsFixture();
        var found = RecentFilesFallback.FindByFileName(settings, "includes.bonsai");
        Assert.NotNull(found);
        Assert.Equal(Path.Combine(Fixtures, "includes.bonsai"), found, ignoreCase: true);
        Assert.Equal(Path.Combine(Fixtures, "includes.bonsai"), RecentFilesFallback.FindByFileName(settings, "INCLUDES.bonsai", Fixtures), ignoreCase: true);
        Assert.Null(RecentFilesFallback.FindByFileName(settings, "nope.bonsai"));
    }

    [Fact]
    public void SettingsPathSitsNextToTheExecutable()
    {
        Assert.Equal(@"C:\lab\.bonsai\Bonsai.exe.settings", RecentFilesFallback.SettingsPathFor(@"C:\lab\.bonsai\Bonsai.exe"));
        Assert.EndsWith(@"\Bonsai\Bonsai.exe.settings", RecentFilesFallback.SettingsPathFor(null));
    }

    [Fact]
    public void SnapshotRunsWithoutErrorsAndOnlyReportsEditors()
    {
        foreach (var editor in EditorDetector.Snapshot())
        {
            Assert.True(editor.Pid > 0);
            Assert.NotNull(TitleParser.TryParse(editor.Title));
        }
    }

    [Fact]
    public void MonitorAppliesTheStickyActiveFlag()
    {
        using var monitor = new EditorMonitor(TimeSpan.FromMinutes(1));
        var editors = monitor.Refresh();
        Assert.Equal(editors.Count > 0, monitor.ActiveEditor != null);
        Assert.True(editors.Count(e => e.IsActive) <= 1);
    }
}
