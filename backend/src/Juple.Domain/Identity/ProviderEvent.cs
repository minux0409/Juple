namespace Juple.Domain.Identity;

/// <summary>
/// One server-to-server notification from a sign-in provider that was handled, so a repeat does nothing. It holds no subject, email
/// or token - only the provider's event id, the kind, the times and what was done.
/// </summary>
public sealed class ProviderEvent
{
    public const int EventIdMaxLength = 128;
    public const int TypeMaxLength = 32;
    public const int OutcomeMaxLength = 32;
    public const int ResolutionMaxLength = 32;

    private ProviderEvent()
    {
    }

    public ProviderEvent(IdentityProvider provider, string eventId, string type, DateTimeOffset eventAtUtc, DateTimeOffset receivedAtUtc, string outcome)
    {
        Provider = provider;
        EventId = eventId;
        Type = type;
        EventAtUtc = eventAtUtc;
        ReceivedAtUtc = receivedAtUtc;
        Outcome = outcome;
    }

    public long Id { get; private set; }

    public IdentityProvider Provider { get; private set; }

    public string EventId { get; private set; } = null!;

    public string Type { get; private set; } = null!;

    public DateTimeOffset EventAtUtc { get; private set; }

    public DateTimeOffset ReceivedAtUtc { get; private set; }

    public string Outcome { get; private set; } = null!;

    /// <summary>
    /// Set when the notification needs a person to look at it: the internal id of the account (never an Apple subject). Cleared when
    /// that account is deleted. A review is open while this is set and <see cref="ReviewResolvedAtUtc"/> is null.
    /// </summary>
    public long? ReviewUserId { get; private set; }

    public DateTimeOffset? ReviewResolvedAtUtc { get; private set; }

    public string? ReviewResolution { get; private set; }

    public void RequireReview(long userId) => ReviewUserId = userId;
}
