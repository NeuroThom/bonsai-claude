using System.Xml.Linq;

namespace BonsaiMcp.Workflow;

/// <summary>
/// A <c>.bonsai</c> file read at the XML level: the serialised <c>WorkflowBuilder</c> with its
/// namespace table and a recursive graph of nodes and edges. No Bonsai assemblies are involved, so any
/// workflow can be read whether or not its packages are installed.
/// </summary>
public sealed class WorkflowDocument
{
    public static readonly XNamespace Ns = "https://bonsai-rx.org/2018/workflow";
    public static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    WorkflowDocument(string? path, XDocument document)
    {
        Path = path;
        Xml = document;
        var root = document.Root ?? throw new InvalidDataException("empty document");
        if (root.Name != Ns + "WorkflowBuilder")
        {
            throw new InvalidDataException($"not a Bonsai workflow: root element is {root.Name}");
        }

        Version = (string?)root.Attribute("Version");
        Description = (string?)root.Element(Ns + "Description");
        Namespaces = root.Attributes()
            .Where(a => a.IsNamespaceDeclaration && a.Name.LocalName != "xmlns" && a.Name.LocalName != "xsi")
            .ToDictionary(a => a.Name.LocalName, a => a.Value);
        var workflow = root.Element(Ns + "Workflow") ?? throw new InvalidDataException("missing Workflow element");
        Root = WorkflowGraph.Parse(workflow);
    }

    /// <summary>Absolute path of the file, or null when parsed from text.</summary>
    public string? Path { get; }

    public XDocument Xml { get; }

    /// <summary>The <c>Version</c> attribute of the root element (the Bonsai version that saved it).</summary>
    public string? Version { get; }

    public string? Description { get; }

    /// <summary>Prefix to <c>clr-namespace:...;assembly=...</c> declarations on the root element.</summary>
    public IReadOnlyDictionary<string, string> Namespaces { get; }

    public WorkflowGraph Root { get; }

    public static WorkflowDocument Load(string path)
    {
        var fullPath = System.IO.Path.GetFullPath(path);
        using var stream = File.OpenRead(fullPath);
        return new WorkflowDocument(fullPath, XDocument.Load(stream, LoadOptions.None));
    }

    public static WorkflowDocument Parse(string xml, string? path = null)
    {
        return new WorkflowDocument(path, XDocument.Parse(xml));
    }
}

/// <summary>A <c>Workflow</c> element: an ordered node list and the edges between node indices.</summary>
public sealed class WorkflowGraph
{
    WorkflowGraph(IReadOnlyList<WorkflowNode> nodes, IReadOnlyList<WorkflowEdge> edges)
    {
        Nodes = nodes;
        Edges = edges;
    }

    public IReadOnlyList<WorkflowNode> Nodes { get; }

    public IReadOnlyList<WorkflowEdge> Edges { get; }

    /// <summary>All nodes in this graph and every nested graph, depth first. Included files are not followed.</summary>
    public IEnumerable<WorkflowNode> Descendants()
    {
        foreach (var node in Nodes)
        {
            yield return node;
            if (node.Nested != null)
            {
                foreach (var child in node.Nested.Descendants())
                {
                    yield return child;
                }
            }
        }
    }

    internal static WorkflowGraph Parse(XElement workflow)
    {
        var ns = WorkflowDocument.Ns;
        var nodes = new List<WorkflowNode>();
        var nodesElement = workflow.Element(ns + "Nodes");
        if (nodesElement != null)
        {
            var index = 0;
            foreach (var expression in nodesElement.Elements(ns + "Expression"))
            {
                nodes.Add(WorkflowNode.Parse(index++, expression));
            }
        }

        var edges = new List<WorkflowEdge>();
        var edgesElement = workflow.Element(ns + "Edges");
        if (edgesElement != null)
        {
            foreach (var edge in edgesElement.Elements(ns + "Edge"))
            {
                edges.Add(new WorkflowEdge(
                    (int?)edge.Attribute("From") ?? -1,
                    (int?)edge.Attribute("To") ?? -1,
                    (string?)edge.Attribute("Label") ?? ""));
            }
        }

        return new WorkflowGraph(nodes, edges);
    }
}

public readonly record struct WorkflowEdge(int From, int To, string Label)
{
    /// <summary>
    /// Input slot number for the conventional <c>SourceN</c> labels, or null for the first input or an
    /// unconventional label.
    /// </summary>
    public int? Slot => Label.StartsWith("Source", StringComparison.Ordinal)
        && int.TryParse(Label.AsSpan(6), out var slot) && slot > 1 ? slot : null;
}

/// <summary>
/// One <c>Expression</c> element. <see cref="Kind"/> is the <c>xsi:type</c> of the expression and
/// <see cref="Operator"/> is what a user would call the node: for a <c>Combinator</c> wrapper the
/// inner combinator type, for a <c>Disable</c> wrapper the disabled builder, otherwise the kind itself.
/// </summary>
public sealed class WorkflowNode
{
    WorkflowNode(int index, XElement element, XElement builder, string kind, string op, bool disabled)
    {
        Index = index;
        Element = element;
        Builder = builder;
        Kind = kind;
        Operator = op;
        IsDisabled = disabled;

        var ns = WorkflowDocument.Ns;
        Name = (string?)builder.Elements().FirstOrDefault(e => e.Name.LocalName == "Name" && !e.HasElements);
        IncludePath = kind == "IncludeWorkflow" ? (string?)builder.Attribute("Path") : null;
        TypeArguments = (string?)element.Attribute("TypeArguments") ?? (string?)builder.Attribute("TypeArguments");
        var nested = builder.Element(ns + "Workflow");
        Nested = nested != null ? WorkflowGraph.Parse(nested) : null;
    }

    public int Index { get; }

    /// <summary>The <c>Expression</c> element.</summary>
    public XElement Element { get; }

    /// <summary>
    /// The element that carries the node's properties: the <c>Combinator</c> child for combinators, the
    /// <c>Builder</c> child for disabled nodes, otherwise the expression itself.
    /// </summary>
    public XElement Builder { get; }

    /// <summary>The <c>xsi:type</c> of the expression, prefix included (for example <c>rx:SelectMany</c>).</summary>
    public string Kind { get; }

    /// <summary>The operator name shown to users, prefix included (for example <c>dsp:FunctionGenerator</c>).</summary>
    public string Operator { get; }

    public bool IsDisabled { get; }

    /// <summary>The <c>Name</c> child (subjects, groups, workflow inputs) when present.</summary>
    public string? Name { get; }

    /// <summary>The <c>Path</c> attribute of an <c>IncludeWorkflow</c> node.</summary>
    public string? IncludePath { get; }

    public string? TypeArguments { get; }

    /// <summary>Inline nested workflow of groups and other workflow expression builders.</summary>
    public WorkflowGraph? Nested { get; }

    internal static WorkflowNode Parse(int index, XElement expression)
    {
        var xsi = WorkflowDocument.Xsi;
        var kind = (string?)expression.Attribute(xsi + "type") ?? "?";
        var builder = expression;
        var disabled = false;
        if (kind == "Disable")
        {
            var inner = expression.Element(WorkflowDocument.Ns + "Builder");
            if (inner != null)
            {
                builder = inner;
                kind = (string?)inner.Attribute(xsi + "type") ?? "?";
                disabled = true;
            }
        }

        var op = kind;
        if (kind == "Combinator")
        {
            var combinator = builder.Element(WorkflowDocument.Ns + "Combinator");
            if (combinator != null)
            {
                builder = combinator;
                op = (string?)combinator.Attribute(xsi + "type") ?? "Combinator";
            }
        }

        return new WorkflowNode(index, expression, builder, kind, op, disabled);
    }
}
