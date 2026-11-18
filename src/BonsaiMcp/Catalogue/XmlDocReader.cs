using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BonsaiMcp.Catalogue;

/// <summary>
/// Reads the compiler-generated <c>&lt;assembly&gt;.xml</c> documentation file shipped next to a package
/// assembly and exposes the <c>summary</c> of each type and property as plain text.
/// </summary>
public sealed partial class XmlDocReader
{
    readonly Dictionary<string, string> summaries = new(StringComparer.Ordinal);

    public static XmlDocReader Empty { get; } = new();

    public int Count => summaries.Count;

    /// <summary>Loads the doc file beside the assembly, or returns <see cref="Empty"/> when there is none.</summary>
    public static XmlDocReader ForAssembly(string assemblyPath)
    {
        var docPath = Path.ChangeExtension(assemblyPath, ".xml");
        if (!File.Exists(docPath))
        {
            return Empty;
        }

        try
        {
            var reader = new XmlDocReader();
            var document = XDocument.Load(docPath);
            foreach (var member in document.Descendants("member"))
            {
                var name = (string?)member.Attribute("name");
                var summary = member.Element("summary");
                if (name != null && summary != null)
                {
                    reader.summaries[name] = ToPlainText(summary);
                }
            }

            return reader;
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException)
        {
            return Empty;
        }
    }

    public string TypeSummary(string typeFullName) =>
        summaries.GetValueOrDefault("T:" + typeFullName, "");

    public string PropertySummary(string typeFullName, string propertyName) =>
        summaries.GetValueOrDefault("P:" + typeFullName + "." + propertyName, "");

    static string ToPlainText(XElement summary)
    {
        var text = new System.Text.StringBuilder();
        foreach (var node in summary.DescendantNodes())
        {
            switch (node)
            {
                case XText t:
                    text.Append(t.Value);
                    break;
                case XElement e when e.Name.LocalName is "see" or "seealso" && !e.Nodes().Any():
                    // <see cref="T:Bonsai.Dsp.Depth"/> -> Depth
                    var cref = (string?)e.Attribute("cref") ?? (string?)e.Attribute("langword") ?? "";
                    var colon = cref.IndexOf(':');
                    var dot = cref.LastIndexOf('.');
                    text.Append(dot > colon ? cref[(dot + 1)..] : cref[(colon + 1)..]);
                    break;
                case XElement e when e.Name.LocalName == "paramref" || e.Name.LocalName == "typeparamref":
                    text.Append((string?)e.Attribute("name"));
                    break;
            }
        }

        return Whitespace().Replace(text.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
