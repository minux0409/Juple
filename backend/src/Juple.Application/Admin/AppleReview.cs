namespace Juple.Application.Admin;

/// <summary>
/// A verified Apple notification that changed nothing by itself and waits for an operator. No Apple subject, address or payload:
/// only the account's Juple ID, the kind, what was done and when.
/// </summary>
public sealed record AppleReviewItem(
    long Id, string JupleId, string Type, string Outcome, DateTimeOffset EventAtUtc, DateTimeOffset ReceivedAtUtc);

public interface IAppleReviewStore
{
    /// <summary>Open reviews, oldest first.</summary>
    Task<IReadOnlyList<AppleReviewItem>> ListOpenAsync(int limit, CancellationToken cancellationToken = default);

    Task<(int Count, DateTimeOffset? OldestReceivedAtUtc)> GetOpenStatsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks an open review as checked and records it in the audit log. False when there is no open review with this id. Nothing
    /// about the account is changed.
    /// </summary>
    Task<bool> ResolveAsync(long id, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
}
