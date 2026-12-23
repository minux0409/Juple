namespace Juple.Application.Items.GetRecentlyOpenedLinks;

public sealed class GetRecentlyOpenedLinksService(IRecentlyOpenedItemStore recentlyOpenedItemStore, TimeProvider timeProvider)
    : IGetRecentlyOpenedLinksService
{
    public Task<RecentlyOpenedItemPage> GetAsync(
        long userId,
        RecentlyOpenedItemPageCursor? cursor,
        int limit,
        CancellationToken cancellationToken = default) =>
        // An entry older than the retention window is not listed even before the retention Job has deleted the row.
        recentlyOpenedItemStore.GetPageAsync(
            userId, cursor, limit, timeProvider.GetUtcNow().AddDays(-RecentlyOpenedLimits.RetentionDays), cancellationToken);
}
