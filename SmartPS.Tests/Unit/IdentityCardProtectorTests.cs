using System.Security.Cryptography;
using System.Text;
using SmartPS.Services.Security;

namespace SmartPS.Tests.Unit;

/// <summary>T-SEC-17: mã hoá CCCD (ADR-012, ADR-017).</summary>
public sealed class IdentityCardProtectorTests : IDisposable
{
    private readonly InMemoryIdentityCardKeyStore _store = new();

    private IdentityCardProtector Protector => new(_store);

    public void Dispose() => _store.Dispose();

    [Fact]
    public void Round_trips_and_keeps_only_digits()
    {
        var protectedCard = Protector.Protect("001 203-004 567");

        Assert.Equal("001203004567", Protector.Decrypt(protectedCard.Encrypted));
        Assert.Equal("4567", protectedCard.Last4);
        Assert.Equal("********4567", IdentityCardProtector.Mask(protectedCard.Last4));
    }

    [Fact]
    public void Cipher_text_never_contains_the_number_and_differs_each_time()
    {
        var first = Protector.Protect("001203004567");
        var second = Protector.Protect("001203004567");

        Assert.NotEqual(first.Encrypted, second.Encrypted);
        Assert.DoesNotContain("001203004567", Encoding.ASCII.GetString(first.Encrypted), StringComparison.Ordinal);
        Assert.True(first.Encrypted.Length <= 512);
    }

    [Fact]
    public void Blind_index_is_stable_for_the_same_number_and_different_for_others()
    {
        Assert.Equal(Protector.Hash("001203004567"), Protector.Hash("001-203-004-567"));
        Assert.NotEqual(Protector.Hash("001203004567"), Protector.Hash("001203004568"));
    }

    [Fact]
    public void A_public_key_only_machine_can_encrypt_but_not_decrypt()
    {
        using var desktopKeys = IdentityCardKeys.Import(_store.Keys!.Export(includePrivateKey: false));
        using var desktopStore = new InMemoryIdentityCardKeyStore(desktopKeys);
        var desktop = new IdentityCardProtector(desktopStore);

        var fromDesktop = desktop.Protect("079203001234");

        Assert.False(desktop.CanDecrypt);
        Assert.Throws<InvalidOperationException>(() => desktop.Decrypt(fromDesktop.Encrypted));
        Assert.Equal("079203001234", Protector.Decrypt(fromDesktop.Encrypted));
        Assert.Equal(Protector.Hash("079203001234"), desktop.Hash("079203001234"));
    }

    [Fact]
    public void Tampered_cipher_text_is_rejected()
    {
        var protectedCard = Protector.Protect("001203004567");
        protectedCard.Encrypted[^1] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => Protector.Decrypt(protectedCard.Encrypted));
    }

    [Fact]
    public void Without_keys_nothing_can_be_protected()
    {
        using var empty = new InMemoryIdentityCardKeyStore(null);
        var protector = new IdentityCardProtector(empty);

        Assert.False(protector.IsConfigured);
        Assert.Throws<InvalidOperationException>(() => protector.Protect("001203004567"));
    }
}
