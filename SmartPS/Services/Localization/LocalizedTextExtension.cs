using System.ComponentModel;
using System.Windows.Data;

namespace SmartPS.Services.Localization;

// DataGridColumn does not inherit resource updates from the visual tree.
public sealed class LocalizedTextExtension : Binding
{
    private sealed class Catalog : INotifyPropertyChanged
    {
        public Catalog() => AppText.Changed += () =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));

        public string this[string key] => AppText.Get(key);
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static readonly Catalog Strings = new();

    public LocalizedTextExtension(string key) : base($"[{key}]")
    {
        Source = Strings;
        Mode = BindingMode.OneWay;
    }
}
