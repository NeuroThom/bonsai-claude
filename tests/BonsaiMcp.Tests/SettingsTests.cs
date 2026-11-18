using BonsaiMcp.Cli.Hosting;

namespace BonsaiMcp.Tests;

public class SettingsTests
{
    [Fact]
    public void DefaultPortIs35701()
    {
        var settings = Settings.Parse([]);
        Assert.Equal(35701, settings.Port);
    }

    [Fact]
    public void PortArgumentOverridesDefault()
    {
        var settings = Settings.Parse(["--port", "40000"]);
        Assert.Equal(40000, settings.Port);
    }

    [Fact]
    public void InvalidPortThrows()
    {
        Assert.Throws<ArgumentException>(() => Settings.Parse(["--port", "abc"]));
    }

    [Fact]
    public void LockDirectoryEndsWithIde()
    {
        var settings = Settings.Parse([]);
        Assert.Equal("ide", Path.GetFileName(settings.LockDirectory));
    }
}
