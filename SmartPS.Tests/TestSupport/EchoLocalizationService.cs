using System.Globalization;
using SmartPS.Services.Localization;

namespace SmartPS.Tests.TestSupport;

/// <summary>
/// Returns the resource key, followed by ":" and the invariant-formatted arguments when there are any, so tests can assert
/// both which message was chosen and which values it carried. <see cref="RaiseLanguageChanged"/> simulates a language switch.
/// </summary>
public sealed class EchoLocalizationService : ILocalizationService
{
    public string CurrentLanguage => "en-US";

    public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;

    public void SetLanguage(string cultureCode) => RaiseLanguageChanged();

    public void RaiseLanguageChanged() => LanguageChanged?.Invoke();

    public string GetString(string key, params object[] args)
        => args.Length == 0
            ? key
            : key + ":" + string.Join("|", args.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture)));

    public string this[string key] => key;

    public event Action? LanguageChanged;
}
