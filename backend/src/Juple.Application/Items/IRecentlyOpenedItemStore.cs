namespace Juple.Application.Items;

/// <summary>
/// My Page's "최근 본 링크" (Recently opened links) persistence - a user opening their own saved
/// Item's original URL, never a click-analytics event log (see RecentlyOpenedItem). Every method
/// is scoped to the given userId; a missing/other-user Item never leaks through any of them.
/// </summary>
public interface IRecentlyOpenedItemStore
{
    /// <summary>
    /// Race-safe upsert: creates the (userId, itemId) row if none exists yet, otherwise advances
    /// its LastOpenedAtUtc - never adds a second row for the same pair - then keeps only the newest
    /// <see cref="RecentlyOpenedLimits.MaxEntries"/>. Throws <see cref="ItemNotFoundException"/> unless the caller may currently see the
    /// link: their own live link, or a link in a Collection they may read right now (member, not locked / password-protected, no block).
    /// </summary>
    Task RecordOpenAsync(
        long userId,
        long itemId,
        DateTimeOffset openedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// LastOpenedAtUtc DESC, ItemId DESC - see RecentlyOpenedItemPageCursor. Entries last opened before <paramref name="notBeforeUtc"/> are
    /// left out, and so is every link the caller can no longer see.
    /// </summary>
    Task<RecentlyOpenedItemPage> GetPageAsync(
        long userId,
        RecentlyOpenedItemPageCursor? cursor,
        int limit,
        DateTimeOffset? notBeforeUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>Idempotent - a missing/already-deleted (userId, itemId) row succeeds too.</summary>
    Task DeleteAsync(long userId, long itemId, CancellationToken cancellationToken = default);

    /// <summary>Idempotent - removes every row for userId; already having none succeeds too.</summary>
    Task DeleteAllAsync(long userId, CancellationToken cancellationToken = default);
}

/// <summary>The recently-opened history policy: one place for the per-person cap and the age limit.</summary>
public static class RecentlyOpenedLimits
{
    /// <summary>At most this many links are kept per person (the newest).</summary>
    public const int MaxEntries = 100;

    /// <summary>A link last opened more than this many days ago is not listed and is purged by the retention Job.</summary>
    public const int RetentionDays = 90;
}
