using System.Reflection;
using System.Windows;
using System.Windows.Media;

namespace SmartPS.UiTests.Support;

/// <summary>
/// Dùng chung luồng STA và Application với AllViewsAndActorsXamlFlowTests (mỗi tiến trình chỉ được có một Application).
/// </summary>
internal static class UiHost
{
    private static readonly Action<Action> s_runOnSta = Bind();

    private static Action<Action> Bind()
    {
        var type = typeof(SmartPS.Tests.Unit.AllViewsAndActorsXamlFlowTests);
        var method = type.GetMethod("RunOnSta", BindingFlags.NonPublic | BindingFlags.Static)
                     ?? throw new MissingMethodException(type.FullName, "RunOnSta");
        return (Action<Action>)Delegate.CreateDelegate(typeof(Action<Action>), method);
    }

    public static void Run(Action action) => s_runOnSta(action);

    public static readonly string[] Languages = ["vi-VN", "en-US", "ja-JP"];

    /// <summary>Thay từ điển chuỗi ngôn ngữ trong Application.Resources và trả về hàm khôi phục.</summary>
    public static IDisposable UseLanguage(string culture)
    {
        var app = Application.Current;
        var merged = app.Resources.MergedDictionaries;
        var previous = merged.FirstOrDefault(IsLanguageDictionary);
        var index = previous == null ? merged.Count : merged.IndexOf(previous);
        if (previous != null) merged.Remove(previous);
        var next = new ResourceDictionary { Source = new Uri($"pack://application:,,,/SmartPS;component/Resources/Languages/Strings.{culture}.xaml", UriKind.Absolute) };
        merged.Insert(index, next);
        SmartPS.Services.Localization.AppText.Load(next);
        return new Restore(() =>
        {
            merged.Remove(next);
            if (previous != null)
            {
                merged.Insert(Math.Min(index, merged.Count), previous);
                SmartPS.Services.Localization.AppText.Load(previous);
            }
        });
    }

    private static bool IsLanguageDictionary(ResourceDictionary d) =>
        d.Source?.OriginalString.Contains("Resources/Languages/Strings.", StringComparison.OrdinalIgnoreCase) == true;

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    public static void Layout(FrameworkElement element, double width = 1360, double height = 860)
    {
        element.Width = width;
        element.Height = height;
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    /// <summary>Tìm mọi tệp XAML của view (không gồm obj/bin).</summary>
    public static IReadOnlyList<string> ViewXamlFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepoPaths.AppProject, "Views"), "*.xaml", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).ToList();
}
