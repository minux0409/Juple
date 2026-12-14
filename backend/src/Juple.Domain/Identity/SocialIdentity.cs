namespace Juple.Domain.Identity;

/// <summary>
/// Who an account is at its sign-in provider: (Provider, Subject) is the identity - never the email, which is kept only to show the
/// person which account they use (it may be an Apple relay address, or absent). One account has exactly one sign-in provider (the
/// unique UserId index): there is no account linking or merging.
/// </summary>
public sealed class SocialIdentity
{
    public const int SubjectMaxLength = 255;
    public const int EmailMaxLength = 320;

    private SocialIdentity()
    {
    }

    public SocialIdentity(long userId, IdentityProvider provider, string subject, string? email, DateTimeOffset createdAtUtc)
    {
        UserId = userId;
        Provider = provider;
        Subject = subject;
        Email = email;
        CreatedAtUtc = createdAtUtc;
        LastSignInAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }

    public long UserId { get; private set; }

    public IdentityProvider Provider { get; private set; }

    public string Subject { get; private set; } = null!;

    public string? Email { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset LastSignInAtUtc { get; private set; }

    /// <summary>When the first bootstrap after account creation told the app "this is a new account" (at most once).</summary>
    public DateTimeOffset? WelcomedAtUtc { get; private set; }

    /// <summary>Apple told us that mail to the relay address is no longer forwarded. The address is still how the account is shown.</summary>
    public bool EmailForwardingDisabled { get; private set; }

    /// <summary>When the newest applied email-forwarding notification happened; an older one arriving later is ignored.</summary>
    public DateTimeOffset? EmailEventAtUtc { get; private set; }

    /// <summary>Apple told us the person deleted their Apple Account. The Juple data stays until it is deleted on request.</summary>
    public DateTimeOffset? ProviderAccountDeletedAtUtc { get; private set; }

    public bool TryRecordEmailForwarding(bool disabled, DateTimeOffset eventAtUtc)
    {
        if (ProviderAccountDeletedAtUtc is not null || (EmailEventAtUtc is { } applied && eventAtUtc <= applied))
        {
            return false;
        }

        EmailForwardingDisabled = disabled;
        EmailEventAtUtc = eventAtUtc;
        return true;
    }

    public void RecordProviderAccountDeleted(DateTimeOffset eventAtUtc)
    {
        ProviderAccountDeletedAtUtc ??= eventAtUtc;
        // The address belonged to an account that no longer exists.
        Email = null;
    }

    /// <summary>A provider that returns no email this time never clears the one already stored.</summary>
    public void RecordSignIn(string? email, DateTimeOffset signedInAtUtc)
    {
        if (email is not null)
        {
            Email = email;
        }

        LastSignInAtUtc = signedInAtUtc;
    }
}
