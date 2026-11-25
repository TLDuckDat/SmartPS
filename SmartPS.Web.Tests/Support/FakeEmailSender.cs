using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Tests.Support;

/// <summary>Giữ email trong bộ nhớ để test đọc mã OTP – không gửi ra ngoài.</summary>
public sealed partial class FakeEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Sent.Enqueue(message);
        return Task.FromResult(true);
    }

    public IReadOnlyList<EmailMessage> To(string address)
        => Sent.Where(m => string.Equals(m.To, address, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Mã 6 số trong email gần nhất gửi tới <paramref name="address"/> với mẫu <paramref name="templateKey"/>.</summary>
    public string LatestCode(string address, string templateKey)
    {
        var message = To(address).Last(m => m.TemplateKey == templateKey);
        return SixDigits().Match(message.TextBody).Value;
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();
}
