using System.Reflection;
using SmartPS.Data;

namespace SmartPS.Tests.Unit;

/// <summary>
/// SmartPS.Core được dùng chung cho desktop và cổng web, nên không được phụ thuộc WPF/Windows Forms
/// hay bất kỳ assembly giao diện nào (docs/web/ARCHITECTURE.md §2.1).
/// </summary>
public class CoreAssemblyBoundaryTests
{
    private static readonly Assembly Core = typeof(SmartPsDbContext).Assembly;

    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "PresentationFramework",
        "PresentationCore",
        "WindowsBase",
        "System.Windows",
        "System.Xaml",
        "LiveChartsCore",
        "SkiaSharp",
        "SmartPS.Tests",
    ];

    [Fact]
    public void Core_types_live_in_the_SmartPS_Core_assembly()
    {
        Assert.Equal("SmartPS.Core", Core.GetName().Name);
    }

    [Fact]
    public void Core_does_not_reference_ui_assemblies()
    {
        var offenders = Core.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => ForbiddenAssemblyPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                           || string.Equals(name, "SmartPS", StringComparison.Ordinal))
            .ToList();

        Assert.True(offenders.Count == 0, $"SmartPS.Core references UI/app assemblies: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void Core_sources_do_not_use_wpf_namespaces()
    {
        var offenders = RepoPaths.CSharpFiles(RepoPaths.CoreProject)
            .Where(f => File.ReadAllText(f).Contains("System.Windows", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .ToList();

        Assert.True(offenders.Count == 0, $"System.Windows used in core sources: {string.Join(", ", offenders)}");
    }
}
