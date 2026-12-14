using System.Security.Cryptography;
using System.Text;
using Juple.Application.Identity;

namespace Juple.Infrastructure.Identity;

/// <summary>
/// AES-256-GCM: version | key id | 12-byte nonce | 16-byte tag | ciphertext, with a fixed purpose as associated data. The keys are
/// configuration shared by every replica. Rotation: put a new key first and keep the old one until nothing sealed with it remains.
/// </summary>
public sealed class ProviderTokenProtector(JupleAuthOptions options) : IProviderTokenProtector
{
    private const byte Version = 1;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int HeaderLength = 2 + NonceLength + TagLength;
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("juple-provider-refresh-token");

    public byte[] Seal(string refreshToken)
    {
        var key = options.ProviderTokenKeys[0];
        var plain = Encoding.UTF8.GetBytes(refreshToken);
        var result = new byte[HeaderLength + plain.Length];
        result[0] = Version;
        result[1] = key.Id;
        var nonce = result.AsSpan(2, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(Convert.FromBase64String(key.Key!), TagLength);
        aes.Encrypt(nonce, plain, result.AsSpan(HeaderLength), result.AsSpan(2 + NonceLength, TagLength), Purpose);
        return result;
    }

    public string Open(byte[] sealedToken)
    {
        if (sealedToken.Length < HeaderLength || sealedToken[0] != Version)
        {
            throw new CryptographicException("Unreadable provider token.");
        }

        var key = options.ProviderTokenKeys.FirstOrDefault(candidate => candidate.Id == sealedToken[1])
            ?? throw new CryptographicException("The provider token was sealed with a key that is no longer configured.");
        var plain = new byte[sealedToken.Length - HeaderLength];
        using var aes = new AesGcm(Convert.FromBase64String(key.Key!), TagLength);
        aes.Decrypt(sealedToken.AsSpan(2, NonceLength), sealedToken.AsSpan(HeaderLength), sealedToken.AsSpan(2 + NonceLength, TagLength), plain, Purpose);
        return Encoding.UTF8.GetString(plain);
    }
}
