using System.Text.RegularExpressions;

namespace BonsaiMcp.Editors;

/// <summary>What the editor's window title says about the workflow it shows.</summary>
/// <param name="FileName">File name of the open workflow, or null for an untitled workflow.</param>
/// <param name="IsDirty">True when the title carries the unsaved-changes asterisk.</param>
/// <param name="IsRunning">True when the workflow is running.</param>
/// <param name="BuildKind">The bracketed build suffix (<c>Dev</c>, <c>Unstable</c>), or null for a release build.</param>
public sealed record EditorTitle(string? FileName, bool IsDirty, bool IsRunning, string? BuildKind)
{
    public bool IsUntitled => FileName == null;
}

/// <summary>
/// Parses the Bonsai editor window title, which <c>EditorForm.UpdateTitle</c> builds as
/// <c>&lt;file&gt;.bonsai[*][ (Running)] - Bonsai[ [Dev]]</c>, or just <c>Bonsai[*][ (Running)][ [Dev]]</c>
/// for an untitled workflow.
/// </summary>
public static partial class TitleParser
{
    const string ProductName = "Bonsai";

    [GeneratedRegex(@"^(?<name>.+?)(?<dirty>\*)?(?<running> \(Running\))?(?<suffix> - Bonsai)?(?: \[(?<kind>[^\]]+)\])?$", RegexOptions.CultureInvariant)]
    private static partial Regex Grammar();

    /// <summary>Parses a window title; null when it is not an editor main window title.</summary>
    public static EditorTitle? TryParse(string title)
    {
        var match = Grammar().Match(title);
        if (!match.Success)
        {
            return null;
        }

        var name = match.Groups["name"].Value;
        var isDirty = match.Groups["dirty"].Success;
        var isRunning = match.Groups["running"].Success;
        var kind = match.Groups["kind"].Success ? match.Groups["kind"].Value : null;

        if (!match.Groups["suffix"].Success)
        {
            // Without the " - Bonsai" suffix the only editor title is the untitled one.
            return name == ProductName ? new EditorTitle(null, isDirty, isRunning, kind) : null;
        }

        return new EditorTitle(name, isDirty, isRunning, kind);
    }
}
