namespace BonsaiMcp.Catalogue;

/// <summary>How an operator is written in workflow XML.</summary>
public enum OperatorKind
{
    /// <summary>An <c>ExpressionBuilder</c> subclass: <c>&lt;Expression xsi:type="p:Name"&gt;</c>.</summary>
    Builder,

    /// <summary>A <c>[Combinator]</c> class: <c>&lt;Expression xsi:type="Combinator"&gt;&lt;Combinator xsi:type="p:Name"&gt;</c>.</summary>
    Combinator,

    /// <summary>A legacy <c>[Source]</c> class, written like a combinator.</summary>
    Source,

    /// <summary>A workflow embedded in a package or found in <c>Extensions</c>: <c>&lt;Expression xsi:type="IncludeWorkflow" Path="..."&gt;</c>.</summary>
    Workflow,
}

public sealed record OperatorInfo
{
    /// <summary>Display name in the toolbox (the <c>[DisplayName]</c>, or the type name without the <c>Builder</c> suffix).</summary>
    public required string Name { get; init; }

    /// <summary>The name used in <c>xsi:type</c>: <c>[XmlType]</c> name when present, else the CLR type name.</summary>
    public required string XmlName { get; init; }

    public required string Namespace { get; init; }

    public required string TypeFullName { get; init; }

    public required string Assembly { get; init; }

    public string? Package { get; init; }

    public required OperatorKind Kind { get; init; }

    public required IReadOnlyList<string> Categories { get; init; }

    public string Summary { get; init; } = "";

    /// <summary>
    /// The namespace declaration to put on <c>WorkflowBuilder</c>, for example
    /// <c>clr-namespace:Bonsai.Dsp;assembly=Bonsai.Dsp</c>. Empty for the workflow's default namespace.
    /// </summary>
    public required string Xmlns { get; init; }

    /// <summary>Conventional prefix (<c>rx</c>, <c>dsp</c>, ...), empty for the default namespace, or <c>p1</c> style when none is declared.</summary>
    public required string Prefix { get; init; }

    public IReadOnlyList<PropertyInfo> Properties { get; init; } = [];

    /// <summary>The include path for <see cref="OperatorKind.Workflow"/> operators.</summary>
    public string? IncludePath { get; init; }
}

public sealed record PropertyInfo
{
    public required string Name { get; init; }

    public required string Type { get; init; }

    public IReadOnlyList<string>? EnumValues { get; init; }

    public string? DefaultValue { get; init; }

    public string Summary { get; init; } = "";

    public string? Category { get; init; }

    public bool IsReadOnly { get; init; }
}

public sealed record Catalogue
{
    public const int FormatVersion = 2;

    public int Version { get; init; } = FormatVersion;

    public required string ConfigPath { get; init; }

    public required string ProjectRoot { get; init; }

    /// <summary>Which core assembly set was used to read the packages (for example <c>net472</c>).</summary>
    public required string Framework { get; init; }

    public DateTimeOffset ScannedAt { get; init; } = DateTimeOffset.Now;

    public TimeSpan ScanDuration { get; init; }

    public IReadOnlyList<string> ScannedAssemblies { get; init; } = [];

    public IReadOnlyList<string> Errors { get; init; } = [];

    public required IReadOnlyList<OperatorInfo> Operators { get; init; }
}
