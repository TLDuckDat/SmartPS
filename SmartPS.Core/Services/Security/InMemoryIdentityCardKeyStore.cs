namespace SmartPS.Services.Security;

/// <summary>Bộ khoá CCCD giữ trong bộ nhớ (test, công cụ chuyển khoá); không bao giờ dùng cho máy chạy thật.</summary>
public sealed class InMemoryIdentityCardKeyStore(IdentityCardKeys? keys) : IIdentityCardKeyStore, IDisposable
{
    /// <summary>Tạo bộ khoá mới có đủ khoá bí mật.</summary>
    public InMemoryIdentityCardKeyStore()
        : this(IdentityCardKeys.Generate())
    {
    }

    public IdentityCardKeys? Keys { get; } = keys;

    public void Dispose() => Keys?.Dispose();
}
