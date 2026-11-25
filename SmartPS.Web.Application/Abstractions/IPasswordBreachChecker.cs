namespace SmartPS.Web.Application.Abstractions;

/// <summary>Kiểm tra mật khẩu có nằm trong danh sách đã bị lộ hay không (SECURITY.md SEC-11).</summary>
public interface IPasswordBreachChecker
{
    Task<bool> IsBreachedAsync(string password, CancellationToken cancellationToken);
}
