using System.Text;

namespace BonsaiMcp.Catalogue;

/// <summary>Text renderings of a catalogue for a language model: a compact list and a full operator card.</summary>
public static class CatalogueFormatter
{
    /// <summary>
    /// One line per namespace: package, xmlns and operator count. A full project lists hundreds of
    /// operators (around 20k tokens), so this index is what an unfiltered request returns.
    /// </summary>
    public static string FormatIndex(Catalogue catalogue)
    {
        var text = new StringBuilder();
        AppendHeader(text, catalogue, catalogue.Operators.Count);
        text.AppendLine("namespaces (pass namespace or filter to list operators)");
        foreach (var group in catalogue.Operators.GroupBy(o => o.Namespace).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var first = group.First();
            text.Append("  ").Append(group.Key.Length > 0 ? group.Key : "(default)")
                .Append("  ").Append(group.Count());
            if (first.Xmlns.Length > 0)
            {
                text.Append("  ").Append(first.Prefix.Length > 0 ? first.Prefix : "pN");
            }
            else if (first.Kind != OperatorKind.Workflow)
            {
                text.Append("  (default xmlns)");
            }
            else
            {
                text.Append("  (workflows)");
            }

            if (first.Package != null)
            {
                text.Append("  ").Append(first.Package);
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    /// <summary>
    /// One line per operator grouped by namespace, with the xmlns declaration once per group. Filters
    /// are case-insensitive substring matches on name, namespace and summary. With no filter at all the
    /// namespace index is returned instead.
    /// </summary>
    public static string FormatList(Catalogue catalogue, string? filter = null, string? ns = null, string? category = null, bool all = false)
    {
        if (!all && string.IsNullOrEmpty(filter) && string.IsNullOrEmpty(ns) && string.IsNullOrEmpty(category))
        {
            return FormatIndex(catalogue);
        }

        var operators = catalogue.Operators.AsEnumerable();
        if (!string.IsNullOrEmpty(ns))
        {
            operators = operators.Where(o => o.Namespace.Contains(ns, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(category))
        {
            operators = operators.Where(o => o.Categories.Any(c => c.Equals(category, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrEmpty(filter))
        {
            operators = operators.Where(o =>
                o.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || o.Namespace.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || o.Summary.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        var list = operators.ToList();
        var text = new StringBuilder();
        AppendHeader(text, catalogue, list.Count);
        foreach (var group in list.GroupBy(o => o.Namespace).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var first = group.First();
            text.AppendLine();
            text.Append(group.Key.Length > 0 ? group.Key : "(default)");
            if (first.Xmlns.Length > 0)
            {
                text.Append("  xmlns:").Append(first.Prefix.Length > 0 ? first.Prefix : "pN").Append("=\"").Append(first.Xmlns).Append('"');
            }
            else if (first.Kind != OperatorKind.Workflow)
            {
                text.Append("  (default xmlns, no prefix)");
            }

            if (first.Package != null)
            {
                text.Append("  package ").Append(first.Package);
            }

            text.AppendLine();
            foreach (var op in group)
            {
                text.Append("  ").Append(op.Name);
                if (op.XmlName != op.Name && op.Kind != OperatorKind.Workflow)
                {
                    text.Append(" (xsi:type ").Append(op.XmlName).Append(')');
                }

                text.Append(" [").Append(string.Join(", ", op.Categories)).Append(']');
                if (op.Summary.Length > 0)
                {
                    text.Append(": ").Append(Truncate(op.Summary, 160));
                }

                text.AppendLine();
            }
        }

        return text.ToString();
    }

    /// <summary>Everything known about one operator, including the XML to paste into a workflow.</summary>
    public static string FormatOperator(OperatorInfo op)
    {
        var text = new StringBuilder();
        text.Append(op.Name).Append("  (").Append(op.Kind.ToString().ToLowerInvariant()).Append("; ")
            .Append(string.Join(", ", op.Categories)).Append(')').AppendLine();
        text.Append("type      ").Append(op.TypeFullName).Append(", ").Append(op.Assembly);
        if (op.Package != null)
        {
            text.Append(" (package ").Append(op.Package).Append(')');
        }

        text.AppendLine();
        if (op.Summary.Length > 0)
        {
            text.Append("summary   ").AppendLine(op.Summary);
        }

        if (op.Xmlns.Length > 0)
        {
            text.Append("xmlns     xmlns:").Append(op.Prefix.Length > 0 ? op.Prefix : "p1").Append("=\"").Append(op.Xmlns).AppendLine("\"");
        }

        text.AppendLine("xml");
        text.AppendLine(XmlForm(op));

        if (op.Properties.Count > 0)
        {
            text.AppendLine("properties");
            foreach (var property in op.Properties)
            {
                text.Append("  ").Append(property.Name).Append(": ").Append(property.Type);
                if (property.EnumValues != null)
                {
                    text.Append(" {").Append(string.Join(", ", property.EnumValues)).Append('}');
                }

                if (property.DefaultValue != null)
                {
                    text.Append(" = ").Append(property.DefaultValue);
                }

                if (property.IsReadOnly)
                {
                    text.Append(" (collection)");
                }

                if (property.Summary.Length > 0)
                {
                    text.Append(": ").Append(property.Summary);
                }

                text.AppendLine();
            }
        }

        return text.ToString();
    }

    static string XmlForm(OperatorInfo op)
    {
        var prefix = op.Prefix.Length > 0 ? op.Prefix : op.Xmlns.Length > 0 ? "p1" : "";
        var qualified = prefix.Length > 0 ? prefix + ":" + op.XmlName : op.XmlName;
        var properties = string.Join("", op.Properties
            .Where(p => !p.IsReadOnly && p.EnumValues == null)
            .Take(3)
            .Select(p => $"\n    <{(prefix.Length > 0 ? prefix + ":" : "")}{p.Name}>{p.DefaultValue ?? "..."}</{(prefix.Length > 0 ? prefix + ":" : "")}{p.Name}>"));
        return op.Kind switch
        {
            OperatorKind.Workflow => $"  <Expression xsi:type=\"IncludeWorkflow\" Path=\"{op.IncludePath}\" />",
            OperatorKind.Builder => $"  <Expression xsi:type=\"{qualified}\">{properties.Replace("\n    ", "\n    ")}\n  </Expression>",
            _ => $"  <Expression xsi:type=\"Combinator\">\n    <Combinator xsi:type=\"{qualified}\">{properties.Replace("\n    ", "\n      ")}\n    </Combinator>\n  </Expression>",
        };
    }

    static void AppendHeader(StringBuilder text, Catalogue catalogue, int shown)
    {
        text.Append("catalogue ").Append(catalogue.ProjectRoot)
            .Append("  (").Append(catalogue.Framework).Append("; ")
            .Append(catalogue.ScannedAssemblies.Count).Append(" assemblies, ")
            .Append(catalogue.Operators.Count).Append(" operators");
        if (shown != catalogue.Operators.Count)
        {
            text.Append(", ").Append(shown).Append(" shown");
        }

        text.AppendLine(")");
        if (catalogue.Errors.Count > 0)
        {
            text.Append("errors ").Append(catalogue.Errors.Count).AppendLine(" (run `bonsai-mcp scan --errors` for details)");
        }
    }

    static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
