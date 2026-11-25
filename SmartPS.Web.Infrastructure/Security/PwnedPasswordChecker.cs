using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Security;

/// <summary>
/// Kiểm tra mật khẩu đã lộ qua Have I Been Pwned – Pwned Passwords theo k-anonymity (SECURITY.md SEC-11):
/// chỉ gửi 5 ký tự hex đầu của SHA-1, so phần đuôi tại server; mật khẩu và hash đầy đủ không rời máy.
/// Khi dịch vụ không truy cập được thì dùng danh sách mật khẩu phổ biến có sẵn (không chặn người dùng vì lỗi mạng).
/// </summary>
internal sealed partial class PwnedPasswordChecker(HttpClient http, ILogger<PwnedPasswordChecker> logger) : IPasswordBreachChecker
{
    public const string HttpClientName = "PwnedPasswords";

    public async Task<bool> IsBreachedAsync(string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (CommonPasswords.Contains(password))
        {
            return true;
        }

#pragma warning disable CA5350 // SHA-1 là định dạng bắt buộc của API Pwned Passwords; chỉ dùng để tra cứu, không dùng để bảo vệ dữ liệu.
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
#pragma warning restore CA5350
        var prefix = hash[..5];
        var suffix = hash[5..];

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"range/{prefix}", UriKind.Relative));
            request.Headers.Add("Add-Padding", "true");
            using var response = await http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return ContainsSuffix(body, suffix);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogServiceUnavailable(logger, ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Mỗi dòng có dạng "SUFFIX:COUNT"; dòng đệm (Add-Padding) có COUNT = 0.</summary>
    internal static bool ContainsSuffix(string body, string suffix)
    {
        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon != suffix.Length || !line.AsSpan(0, colon).Equals(suffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return int.TryParse(line.AsSpan(colon + 1), out var count) && count > 0;
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pwned Passwords service unavailable ({ErrorType}); used the built-in list only.")]
    private static partial void LogServiceUnavailable(ILogger logger, string errorType);
}
