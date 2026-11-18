namespace BonsaiMcp.Tests;

/// <summary>
/// A test that reads the real packages installed in the av-dome project on the development machine.
/// Skipped where that project is not present, so the suite still runs elsewhere.
/// </summary>
public sealed class AvDomeFactAttribute : FactAttribute
{
    public const string ProjectRoot = @"C:\dev\CoenLab\av-dome";

    public AvDomeFactAttribute()
    {
        if (!File.Exists(Path.Combine(ProjectRoot, ".bonsai", "Bonsai.config")))
        {
            Skip = $"{ProjectRoot} with installed packages is not available";
        }
    }
}
