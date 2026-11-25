using System.Xml.Linq;

namespace SmartPS.Web.Infrastructure.Localization;

/// <summary>
/// Đọc file chuỗi <c>Strings.{culture}.xaml</c> của app desktop như XML thuần (không cần WPF):
/// desktop và web dùng chung một nguồn chuỗi (PLAN.md – ghi chú task 0.3).
/// </summary>
internal static class XamlStringCatalog
{
    private static readonly XNamespace s_xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static IReadOnlyDictionary<string, string> Load(string path)
    {
        var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = System.Xml.XmlReader.Create(path, settings);
        var root = XDocument.Load(reader).Root
            ?? throw new InvalidDataException($"Empty string catalog: {path}");

        return root.Elements()
            .Select(e => (Key: (string?)e.Attribute(s_xaml + "Key"), e.Value))
            .Where(e => e.Key is not null)
            .ToDictionary(e => e.Key!, e => e.Value, StringComparer.Ordinal);
    }
}
