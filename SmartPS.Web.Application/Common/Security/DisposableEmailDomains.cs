namespace SmartPS.Web.Application.Common.Security;

/// <summary>
/// Chặn domain email dùng một lần (SECURITY.md §4.6): những hộp thư này hay bị dùng để tạo tài khoản rác và làm hỏng
/// uy tín gửi thư của domain. Danh sách nhúng sẵn các dịch vụ phổ biến; khớp cả domain con.
/// </summary>
public static class DisposableEmailDomains
{
    public const string ErrorCode = "Contact.DisposableEmail";

    private static readonly HashSet<string> s_domains = new(StringComparer.OrdinalIgnoreCase)
    {
        "10minutemail.com", "10minutemail.net", "20minutemail.com", "33mail.com", "anonaddy.me", "burnermail.io",
        "discard.email", "dispostable.com", "emailondeck.com", "fakeinbox.com", "fakemail.net", "getairmail.com",
        "getnada.com", "guerrillamail.biz", "guerrillamail.com", "guerrillamail.de", "guerrillamail.info",
        "guerrillamail.net", "guerrillamail.org", "guerrillamailblock.com", "harakirimail.com", "inboxbear.com",
        "incognitomail.org", "jetable.org", "mailcatch.com", "maildrop.cc", "mailinator.com", "mailinator.net",
        "mailnesia.com", "mailpoof.com", "mailsac.com", "mintemail.com", "mohmal.com", "moakt.com", "mytemp.email",
        "nada.email", "sharklasers.com", "spam4.me", "spambox.us", "spamgourmet.com", "temp-mail.io", "temp-mail.org",
        "tempail.com", "tempmail.com", "tempmail.dev", "tempmail.net", "tempmailo.com", "tempr.email", "throwawaymail.com",
        "trashmail.com", "trashmail.de", "trashmail.net", "yopmail.com", "yopmail.fr", "yopmail.net",
    };

    public static bool IsDisposable(string email)
    {
        var at = (email ?? string.Empty).LastIndexOf('@');
        if (at < 0)
        {
            return false;
        }

        var domain = email![(at + 1)..].Trim().TrimEnd('.');
        while (domain.Length > 0)
        {
            if (s_domains.Contains(domain))
            {
                return true;
            }

            var dot = domain.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0)
            {
                break;
            }

            domain = domain[(dot + 1)..];
        }

        return false;
    }
}
