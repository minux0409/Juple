using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Juple.Domain.Identity;

namespace Juple.Application.Identity;

/// <summary>A verified identity that is not on the Pilot list tried to sign in. Carries only its pilot key.</summary>
public sealed class PilotAccountRefusedException(string pilotKey) : ExternalSignInException(JupleSignInPilot.RefusedCode)
{
    public string PilotKey { get; } = pilotKey;
}

/// <summary>
/// The server-side Pilot gate. An identity is named by a hash of (provider, subject) - stable for Apple relay addresses, independent
/// of any email, and useless to anyone who cannot sign in as that provider account.
/// </summary>
public sealed partial class JupleSignInPilot(JupleAuthOptions options, ISocialAccountStore accounts)
{
    public const string RefusedCode = "pilot_not_allowed";

    public static string KeyOf(IdentityProvider provider, string subject)
    {
        var name = provider.ToString().ToLowerInvariant();
        return name + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"juple-pilot-v1|{name}|{subject}"))).ToLowerInvariant();
    }

    public static bool IsKey(string? value) => value is not null && KeyPattern().IsMatch(value);

    [GeneratedRegex("^(google|apple):[0-9a-fA-F]{64}$")]
    private static partial Regex KeyPattern();

    public bool Allows(IdentityProvider provider, string subject) =>
        !options.IsPilot || options.PilotSubjects.Contains(KeyOf(provider, subject), StringComparer.OrdinalIgnoreCase);

    /// <summary>For a token already issued: whether its account may still use it.</summary>
    public async Task<bool> AllowsAsync(Guid objectId, CancellationToken cancellationToken = default) =>
        !options.IsPilot
        || (await accounts.FindIdentityByObjectIdAsync(objectId, cancellationToken) is { } identity
            && Allows(identity.Provider, identity.Subject));
}
