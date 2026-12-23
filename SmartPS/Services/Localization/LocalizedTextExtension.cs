using System.ComponentModel;
using System.Windows.Data;

namespace SmartPS.Services.Localization;

// DataGridColumn does not inherit resource updates from the visual tree.
public sealed class LocalizedTextExtension : Binding
{
    private sealed class Catalog : INotifyPropertyChanged
    {
        public Catalog() => AppText.Changed += () =>
        {
            Version++;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Version)));
        };

        /// <summary>Tăng mỗi lần đổi ngôn ngữ hoặc tỷ giá.</summary>
        public int Version { get; private set; }

        public string this[string key] => AppText.Get(key);
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static readonly Catalog Strings = new();

    /// <summary>Binding phụ để giá trị đã chuyển đổi được tính lại khi đổi ngôn ngữ hoặc tỷ giá.</summary>
    internal static Binding CreateVersionBinding() => new(nameof(Catalog.Version)) { Source = Strings, Mode = BindingMode.OneWay };

    public LocalizedTextExtension(string key) : base($"[{key}]")
    {
        Source = Strings;
        Mode = BindingMode.OneWay;
    }
}
