using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SmartPS.UiTests.Support;

/// <summary>Đọc tệp XAML của view dưới dạng XML để quét nội dung (không cần dựng giao diện).</summary>
internal static class XamlScan
{
    public static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static XDocument Load(string path) => XDocument.Load(path, LoadOptions.SetLineInfo);

    public static int Line(XObject node) => node is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 0;

    public static string RelativeName(string path) =>
        Path.GetRelativePath(RepoPaths.AppProject, path).Replace('\\', '/');

    private static readonly Regex ResourceRef = new(
        @"\{\s*(?<kind>StaticResource|DynamicResource)\s+(?:ResourceKey\s*=\s*)?(?<key>[^}\s,]+)",
        RegexOptions.Compiled);

    /// <summary>Mọi tham chiếu {StaticResource k} / {DynamicResource k} trong giá trị thuộc tính.</summary>
    public static IEnumerable<(string Kind, string Key, int Line)> ResourceReferences(XDocument doc)
    {
        foreach (var element in doc.Descendants())
        {
            foreach (var attribute in element.Attributes())
            {
                if (!attribute.Value.Contains("Resource", StringComparison.Ordinal)) continue;
                foreach (Match m in ResourceRef.Matches(attribute.Value))
                {
                    yield return (m.Groups["kind"].Value, m.Groups["key"].Value, Line(attribute));
                }
            }
        }
    }

    /// <summary>Các x:Key khai báo trong tệp.</summary>
    public static HashSet<string> DefinedKeys(XDocument doc) =>
        doc.Descendants().Select(e => e.Attribute(X + "Key")?.Value).Where(v => v != null).Select(v => v!).ToHashSet(StringComparer.Ordinal);

    private static readonly Regex BindingExpr = new(@"^\{\s*Binding(?<body>(?:\s[^{}]*|(?:\{[^{}]*\}|[^{}])*)?)\}$", RegexOptions.Compiled);

    /// <summary>
    /// Đường dẫn Binding đơn giản (không ElementName/RelativeSource/Source) hoặc null nếu không phải loại này.
    /// </summary>
    public static string? SimpleBindingPath(string value)
    {
        value = value.Trim();
        var m = BindingExpr.Match(value);
        if (!m.Success) return null;

        var parts = SplitTopLevel(m.Groups["body"].Value);
        string? path = null;
        foreach (var raw in parts)
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;
            var eq = part.IndexOf('=');
            if (eq < 0)
            {
                path ??= part;
                continue;
            }

            var name = part[..eq].Trim();
            var val = part[(eq + 1)..].Trim();
            if (name is "ElementName" or "RelativeSource" or "Source") return null;
            if (name == "Path") path = val;
        }

        return path;
    }

    private static List<string> SplitTopLevel(string text)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}') depth--;
            else if (text[i] == ',' && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }

        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>Phần tử nằm trong template, style, resources hoặc cột DataGrid (DataContext khác ViewModel của view).</summary>
    public static bool InNestedContext(XElement element)
    {
        for (var e = element; e != null; e = e.Parent)
        {
            var name = e.Name.LocalName;
            if (name.Contains('.') || name is "DataTemplate" or "ControlTemplate" or "HierarchicalDataTemplate" or "Style")
            {
                // Thuộc tính con (Grid.RowDefinitions...) vẫn cùng ngữ cảnh; chỉ loại Resources/Template/Style/Columns.
                var prop = name[(name.IndexOf('.') + 1)..];
                if (name is "DataTemplate" or "ControlTemplate" or "HierarchicalDataTemplate" or "Style") return true;
                if (prop is "Resources" or "Columns" or "ItemTemplate" or "Template" or "ContentTemplate" or "CellTemplate"
                    or "RowDetailsTemplate" or "ItemContainerStyle" or "Triggers" or "ToolTip" or "ItemsPanel" or "Style")
                    return true;
            }

            if (e.Attribute("DataContext") != null && e != element) return true;
            if (e.Attribute("DataContext") != null && e == element) { /* chính nó đặt DataContext: Binding của nó vẫn theo cha */ }
        }

        return false;
    }
}
