namespace Juple.Domain.Identity;

public sealed class ExternalIdentity
{
    private ExternalIdentity()
    {
    }

    public ExternalIdentity(
        long userId,
        Guid tenantId,
        Guid objectId,
        DateTimeOffset createdAtUtc)
    {
        UserId = userId;
        TenantId = tenantId;
        ObjectId = objectId;
        CreatedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }

    public long UserId { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid ObjectId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public const int EmailMaxLength = 320;

    /// <summary>
    /// The sign-in address of an EARLIER (Entra) member, copied by the operator-run directory backfill from Microsoft Graph for exactly
    /// this (TenantId, ObjectId). Null = never read. Display and Admin search only - never an authentication or matching input.
    /// </summary>
    public string? Email { get; private set; }

    /// <summary>The provider the directory reported for this earlier member; null = not confirmed.</summary>
    public EntraSignInProvider? SignInProvider { get; private set; }

    /// <summary>
    /// Records what the directory reported. A missing value never erases a stored one (a failed or partial read must not delete
    /// data). Returns true when something changed, so a repeated run reports no change.
    /// </summary>
    public bool RecordDirectoryInfo(string? email, EntraSignInProvider? provider)
    {
        var newEmail = string.IsNullOrWhiteSpace(email) || email.Length > EmailMaxLength ? Email : email.Trim();
        var newProvider = provider ?? SignInProvider;
        if (newEmail == Email && newProvider == SignInProvider)
        {
            return false;
        }

        Email = newEmail;
        SignInProvider = newProvider;
        return true;
    }
}
