using System.Security.Cryptography;
using SmartPS.Services.Security;

namespace SmartPS.Tests.Unit;

/// <summary>Gói khoá CCCD chuyển sang máy trạm / sao lưu (ADR-017, PLAN 6.8b–6.9).</summary>
public sealed class IdentityCardKeyPackageTests : IDisposable
{
    private const string Password = "mot-mat-khau-goi-khoa-dai";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smartps-keypkg-" + Guid.NewGuid().ToString("N"));

    public IdentityCardKeyPackageTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathOf(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Desktop_package_lets_the_workstation_encrypt_and_search_but_not_decrypt()
    {
        var serverKeys = PathOf("server.keys");
        FileIdentityCardKeyStore.CreateNew(serverKeys);
        IdentityCardKeyPackage.Export(serverKeys, PathOf("desktop.pkg"), Password, includePrivateKey: false);

        var hasPrivate = IdentityCardKeyPackage.Import(PathOf("desktop.pkg"), Password, PathOf("desktop.keys"));

        Assert.False(hasPrivate);
        using var server = FileIdentityCardKeyStore.LoadExisting(serverKeys)!;
        using var desktop = FileIdentityCardKeyStore.LoadExisting(PathOf("desktop.keys"))!;
        Assert.False(desktop.CanDecrypt);
        Assert.Equal(server.Pepper, desktop.Pepper);
    }

    [Fact]
    public void Backup_package_restores_the_private_key()
    {
        var serverKeys = PathOf("server.keys");
        FileIdentityCardKeyStore.CreateNew(serverKeys);
        IdentityCardKeyPackage.Export(serverKeys, PathOf("backup.pkg"), Password, includePrivateKey: true);

        Assert.True(IdentityCardKeyPackage.Import(PathOf("backup.pkg"), Password, PathOf("restored.keys")));
    }

    [Fact]
    public void Wrong_password_short_password_and_overwrite_are_refused()
    {
        var serverKeys = PathOf("server.keys");
        FileIdentityCardKeyStore.CreateNew(serverKeys);

        Assert.Throws<ArgumentException>(() => IdentityCardKeyPackage.Export(serverKeys, PathOf("weak.pkg"), "short", false));
        IdentityCardKeyPackage.Export(serverKeys, PathOf("ok.pkg"), Password, false);
        Assert.Throws<IOException>(() => IdentityCardKeyPackage.Export(serverKeys, PathOf("ok.pkg"), Password, false));
        Assert.Throws<CryptographicException>(() => IdentityCardKeyPackage.Import(PathOf("ok.pkg"), "mat-khau-sai-hoan-toan", PathOf("x.keys")));
        Assert.Throws<IOException>(() => IdentityCardKeyPackage.Import(PathOf("ok.pkg"), Password, serverKeys));
    }

    [Fact]
    public void A_workstation_cannot_produce_a_full_backup()
    {
        var serverKeys = PathOf("server.keys");
        FileIdentityCardKeyStore.CreateNew(serverKeys);
        IdentityCardKeyPackage.Export(serverKeys, PathOf("desktop.pkg"), Password, false);
        IdentityCardKeyPackage.Import(PathOf("desktop.pkg"), Password, PathOf("desktop.keys"));

        Assert.Throws<InvalidOperationException>(() =>
            IdentityCardKeyPackage.Export(PathOf("desktop.keys"), PathOf("backup.pkg"), Password, includePrivateKey: true));
    }
}
