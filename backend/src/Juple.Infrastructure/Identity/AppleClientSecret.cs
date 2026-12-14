using System.Security.Cryptography;
using Juple.Application.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Juple.Infrastructure.Identity;

/// <summary>Apple's client secret: a short-lived ES256 JWT signed with the Sign in with Apple key, naming the client it is used for.</summary>
public static class AppleClientSecret
{
    public const string Audience = "https://appleid.apple.com";

    public static string Create(JupleAuthOptions.AppleSignInOptions apple, string clientId, DateTimeOffset nowUtc)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(apple.PrivateKeyPem);
        var now = nowUtc.UtcDateTime;
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = apple.TeamId,
            Audience = Audience,
            IssuedAt = now,
            Expires = now.AddMinutes(5),
            Claims = new Dictionary<string, object> { ["sub"] = clientId },
            SigningCredentials = new SigningCredentials(
                new ECDsaSecurityKey(ecdsa) { KeyId = apple.KeyId, CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } },
                SecurityAlgorithms.EcdsaSha256),
        });
    }
}
