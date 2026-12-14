using System.Security.Cryptography;
using Juple.Application.Identity;
using Juple.Infrastructure.Identity;

namespace Juple.UnitTests.Users;

public sealed class JupleAuthSecurityTests
{
    private static JupleAuthOptions.ProviderTokenKey Key(byte id) => new() { Id = id, Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };

    [Fact]
    public void ProviderTokens_RoundTrip_SurviveAKeyRotation_AndRefuseTamperingOrARemovedKey()
    {
        var oldKey = Key(1);
        var newKey = Key(2);
        var sealedOld = new ProviderTokenProtector(new JupleAuthOptions { ProviderTokenKeys = [oldKey] }).Seal("refresh-token");
        var rotated = new ProviderTokenProtector(new JupleAuthOptions { ProviderTokenKeys = [newKey, oldKey] });

        Assert.Equal("refresh-token", rotated.Open(sealedOld));
        Assert.Equal(2, rotated.Seal("refresh-token")[1]);
        Assert.Throws<CryptographicException>(
            () => new ProviderTokenProtector(new JupleAuthOptions { ProviderTokenKeys = [newKey] }).Open(sealedOld));
        sealedOld[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => rotated.Open(sealedOld));
    }

    [Fact]
    public void Options_AreNotCheckedWhileOff_AndNameTheSettingWithoutItsValueWhenOn()
    {
        Assert.Null(new JupleAuthOptions().Validate());
        var incomplete = new JupleAuthOptions { Enabled = true, Issuer = "http://api.example.test/secret-path" };
        var problem = incomplete.Validate();
        Assert.Contains("Authentication:Juple:Issuer", problem);
        Assert.DoesNotContain("secret-path", problem);
        incomplete.Issuer = "https://api.example.test/";
        Assert.Contains("SigningKeys", incomplete.Validate());
    }
}
