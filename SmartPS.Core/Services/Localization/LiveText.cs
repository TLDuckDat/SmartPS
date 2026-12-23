using System.Globalization;
using System.Runtime.CompilerServices;

namespace SmartPS.Services.Localization;

/// <summary>
/// Nhớ cách tạo ra từng chuỗi đã dịch (khoá và tham số) để dựng lại đúng câu đó khi đổi ngôn ngữ hoặc tỷ giá.
/// Dùng cho dòng trạng thái, chi tiết phí… đang nằm trên màn hình: chỉ dựng lại chữ, không tính lại nghiệp vụ.
/// </summary>
public static class LiveText
{
    // Khoá theo tham chiếu chuỗi; chuỗi không còn dùng thì mục tương ứng tự mất
    private static readonly ConditionalWeakTable<string, Func<string>> s_sources = new();

    /// <summary>Ghi nhận cách dựng lại <paramref name="text"/>.</summary>
    public static string Track(string text, Func<string> rebuild)
    {
        if (text.Length > 0)
        {
            s_sources.TryAdd(text, rebuild);
        }

        return text;
    }

    /// <summary>Câu tương ứng theo ngôn ngữ hiện tại; chuỗi không do bản dịch tạo ra (biển số, tên người…) giữ nguyên.</summary>
    public static string Again(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return s_sources.TryGetValue(text, out var rebuild) ? rebuild() : text;
    }

    /// <summary>Tham số của một câu: phần nào là chuỗi đã dịch thì dịch lại.</summary>
    public static object?[] AgainArgs(object?[] args) => Array.ConvertAll(args, a => a is string s ? Again(s) : a);

    /// <summary>Chuỗi tính từ hàm; dựng lại bằng cách gọi lại hàm.</summary>
    public static string Of(Func<string> build)
    {
        // Bản sao riêng: hàm có thể trả về đúng một chuỗi thành phần, ghi nhận trên chính nó sẽ gọi vòng vô tận
        var text = new string(build().AsSpan());
        return Track(text, () => Of(build));
    }

    /// <summary>Ghép nhiều phần đã dịch bằng chuỗi nội suy.</summary>
    public static string Compose(FormattableString text) =>
        Of(() => string.Format(CultureInfo.CurrentCulture, text.Format, AgainArgs(text.GetArguments())));

    /// <summary>Nối nhiều phần đã dịch.</summary>
    public static string Join(string separator, IEnumerable<string> parts)
    {
        var items = parts.ToArray();
        return Of(() => string.Join(separator, items.Select(Again)));
    }
}
