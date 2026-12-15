using System.Text.Json;
using Juple.Domain.Identity;

namespace Juple.Infrastructure.Users.EntraBackfill;

/// <summary>One directory user, reduced to what the backfill may use: the object id, the provider the directory reports and the address.</summary>
public sealed record EntraDirectoryUser(Guid ObjectId, string? Email, EntraSignInProvider? Provider);

/// <summary>Reads Microsoft Graph's <c>/users?$select=id,mail,identities</c> pages. Pure: no I/O, so every rule here is unit-testable.</summary>
public static class EntraDirectoryUserParser
{
    /// <summary>
    /// Provider rule (only what the directory states): a <c>federated</c> identity with issuer <c>google.com</c> is Google, one whose
    /// issuer starts with <c>https://appleid.apple.com</c> is Apple, an <c>emailAddress</c> identity is Email. Several different
    /// answers, or an issuer this code does not know, mean "not confirmed" (null) - never a guess from the address.
    /// The address is the <c>emailAddress</c> identity's value, otherwise <c>mail</c> (a federated user has no sign-in address of its own).
    /// </summary>
    public static EntraDirectoryUser? ParseUser(JsonElement user)
    {
        if (!user.TryGetProperty("id", out var idElement) || !Guid.TryParse(idElement.GetString(), out var objectId) || objectId == Guid.Empty)
        {
            return null;
        }

        var providers = new HashSet<EntraSignInProvider?>();
        string? signInAddress = null;
        if (user.TryGetProperty("identities", out var identities) && identities.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in identities.EnumerateArray())
            {
                var type = entry.TryGetProperty("signInType", out var t) ? t.GetString() : null;
                var issuer = entry.TryGetProperty("issuer", out var i) ? i.GetString() : null;
                switch (type)
                {
                    case "emailAddress":
                        providers.Add(EntraSignInProvider.Email);
                        signInAddress ??= entry.TryGetProperty("issuerAssignedId", out var a) ? a.GetString() : null;
                        break;
                    case "federated" when string.Equals(issuer, "google.com", StringComparison.OrdinalIgnoreCase):
                        providers.Add(EntraSignInProvider.Google);
                        break;
                    case "federated" when issuer is not null && issuer.StartsWith("https://appleid.apple.com", StringComparison.OrdinalIgnoreCase):
                        providers.Add(EntraSignInProvider.Apple);
                        break;
                    case "federated":
                        providers.Add(null); // a federation this code does not know: not confirmed
                        break;
                    // userPrincipalName is the tenant's technical account name, not a sign-in method.
                }
            }
        }

        var provider = providers.Count == 1 ? providers.Single() : null;
        var mail = user.TryGetProperty("mail", out var m) ? m.GetString() : null;
        var email = Clean(signInAddress) ?? Clean(mail);
        return new EntraDirectoryUser(objectId, email, provider);
    }

    /// <summary>One page: its users and the next-page link (null on the last page). Entries without a usable id are skipped and counted by the caller as unreadable.</summary>
    public static (IReadOnlyList<EntraDirectoryUser> Users, int Unreadable, string? NextLink) ParsePage(JsonDocument page)
    {
        var users = new List<EntraDirectoryUser>();
        var unreadable = 0;
        if (page.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in value.EnumerateArray())
            {
                if (ParseUser(element) is { } parsed)
                {
                    users.Add(parsed);
                }
                else
                {
                    unreadable++;
                }
            }
        }

        var next = page.RootElement.TryGetProperty("@odata.nextLink", out var link) ? link.GetString() : null;
        return (users, unreadable, next);
    }

    private static string? Clean(string? address)
    {
        var trimmed = address?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > ExternalIdentity.EmailMaxLength || trimmed.Any(char.IsWhiteSpace) || !trimmed.Contains('@', StringComparison.Ordinal)
            ? null
            : trimmed;
    }
}
