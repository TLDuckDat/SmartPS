using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Security;

/// <summary>Mã hoá bí mật lưu DB bằng ASP.NET Data Protection (khoá lưu trên server, mã hoá DPAPI theo máy).</summary>
internal sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("SmartPS.Web.Secrets.v1");

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string? Unprotect(string protectedText)
    {
        try
        {
            return _protector.Unprotect(protectedText);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
