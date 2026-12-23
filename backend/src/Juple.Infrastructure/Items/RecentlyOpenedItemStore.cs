using Juple.Application.Items;
using Juple.Domain.Collections;
using Juple.Domain.Items;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Persistence.SqlServer;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Items;

public sealed class RecentlyOpenedItemStore(JupleDbContext dbContext) : IRecentlyOpenedItemStore
{
    /// <summary>
    /// The alreadyExists pre-check below is a fast path only, not the actual duplicate-prevention
    /// mechanism - two concurrent RecordOpenAsync calls for the same (userId, itemId) can both pass
    /// it (a genuine TOCTOU race), so the real guarantee is UX_RecentlyOpenedItems_UserId_ItemId
    /// (see RecentlyOpenedItemConfiguration): whichever INSERT loses the race hits that unique
    /// constraint, which the catch below absorbs by updating the winner's LastOpenedAtUtc instead -
    /// unlike CollectionStore.AddAsync's equivalent race (a plain no-op there), this open's
    /// timestamp must still be applied even when it loses the insert race.
    /// </summary>
    public async Task RecordOpenAsync(
        long userId,
        long itemId,
        DateTimeOffset openedAtUtc,
        CancellationToken cancellationToken = default)
    {
        // The person's own link is always theirs to record (as before; the list still hides it while a gate they set stands before it). Someone
        // else's link is recorded only if the SAME predicate the list applies says the caller may see it right now: a member of a live
        // Collection that holds it, no lock / share password / member lock, no block - never "someone else's Item" by id alone.
        var allowed = await dbContext.Items.AsNoTracking().AnyAsync(item => item.Id == itemId && item.UserId == userId, cancellationToken)
            || await VisibleItems(userId).AnyAsync(item => item.Id == itemId, cancellationToken);
        if (!allowed)
        {
            throw new ItemNotFoundException();
        }

        var existing = await dbContext.RecentlyOpenedItems
            .FirstOrDefaultAsync(entry => entry.UserId == userId && entry.ItemId == itemId, cancellationToken);
        if (existing is not null)
        {
            existing.Touch(openedAtUtc);
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        dbContext.RecentlyOpenedItems.Add(new RecentlyOpenedItem(userId, itemId, openedAtUtc));

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            SqlServerUniqueConstraintViolationDetector.IsUniqueConstraintViolation(exception))
        {
            dbContext.ChangeTracker.Clear();
            var winner = await dbContext.RecentlyOpenedItems
                .FirstOrDefaultAsync(entry => entry.UserId == userId && entry.ItemId == itemId, cancellationToken);
            if (winner is not null)
            {
                winner.Touch(openedAtUtc);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        await TrimToLimitAsync(userId, cancellationToken);
    }

    /// <summary>
    /// Keeps at most <see cref="RecentlyOpenedLimits.MaxEntries"/> rows per person - the newest by (LastOpenedAtUtc, ItemId). It runs after the
    /// insert commits, so of any number of concurrent first-time opens the last one to finish sees every committed row and trims to the
    /// limit: the table may exceed it for an instant, never settle above it (and the list never returns more than the limit anyway).
    /// </summary>
    private async Task TrimToLimitAsync(long userId, CancellationToken cancellationToken)
    {
        var keep = dbContext.RecentlyOpenedItems.AsNoTracking()
            .Where(entry => entry.UserId == userId)
            .OrderByDescending(entry => entry.LastOpenedAtUtc).ThenByDescending(entry => entry.ItemId)
            .Select(entry => entry.Id)
            .Take(RecentlyOpenedLimits.MaxEntries);
        await dbContext.RecentlyOpenedItems
            .Where(entry => entry.UserId == userId && !keep.Contains(entry.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// The links this person may currently have in their "recently opened" history. Re-evaluated on every record and every list read, so
    /// leaving or being removed from a Collection, a revoked share, a block, a lock or a trashed link takes the link out at once - nothing
    /// about it (URL, title, picture) is returned once it is not visible. Their OWN links: not in the trash and not in a Collection
    /// they added it to that is still behind a gate (the same condition Home / Archive redact a card by). SOMEONE ELSE'S links: only through
    /// a membership in a live Collection the person owns or collaborates on, with no lock / share password / member lock standing before it
    /// and without a block between the person who added the link and the viewer.
    /// </summary>
    private IQueryable<Item> VisibleItems(long userId)
    {
        var gatedOwn = GatedOwnItemIds(userId);
        var readable = ReadableMemberships(userId);
        return dbContext.Items.AsNoTracking()
            .Where(item => item.DeletedAtUtc == null
                && (item.UserId == userId
                    ? !gatedOwn.Contains(item.Id)
                    : readable.Any(membership => membership.ItemId == item.Id)));
    }

    /// <summary>The person's own links that sit in a Collection (added by them) still behind its lock / share password / their member lock.</summary>
    private IQueryable<long> GatedOwnItemIds(long userId) =>
        dbContext.CollectionItems.AsNoTracking()
            .Where(membership => membership.AddedByUserId == userId
                && dbContext.Collections.Any(collection => collection.Id == membership.CollectionId
                    && collection.DeletedAtUtc == null
                    && (collection.UserId == userId || dbContext.CollectionCollaborators.Any(member =>
                        member.CollectionId == collection.Id && member.UserId == userId))
                    && (collection.UserId == userId
                        ? collection.IsLocked
                        : (dbContext.CollectionSharePasswords.Any(password => password.CollectionId == collection.Id
                            && (password.Mode == CollectionSharePasswordMode.PerCollection
                                || (password.Mode == CollectionSharePasswordMode.LegacyCommonLock && collection.IsLocked)))
                        || dbContext.CollectionMemberLocks.Any(memberLock => memberLock.CollectionId == collection.Id && memberLock.UserId == userId && memberLock.IsLocked)))))
            .Select(membership => membership.ItemId);

    /// <summary>
    /// The memberships this person may read right now: in a live Collection they own (not locked) or belong to (no share password, legacy
    /// lock or member lock standing before it), not added by someone they block or who blocks them.
    /// </summary>
    private IQueryable<CollectionItem> ReadableMemberships(long userId) =>
        dbContext.CollectionItems.AsNoTracking()
            .Where(membership => !dbContext.UserBlocks.Any(block =>
                    (block.BlockerUserId == userId && block.BlockedUserId == membership.AddedByUserId)
                    || (block.BlockedUserId == userId && block.BlockerUserId == membership.AddedByUserId))
                && dbContext.Collections.Any(collection => collection.Id == membership.CollectionId
                    && collection.DeletedAtUtc == null
                    && ((collection.UserId == userId && !collection.IsLocked)
                        || (collection.UserId != userId
                            && dbContext.CollectionCollaborators.Any(member => member.CollectionId == collection.Id && member.UserId == userId)
                            && !dbContext.CollectionSharePasswords.Any(password => password.CollectionId == collection.Id
                                && (password.Mode == CollectionSharePasswordMode.PerCollection
                                    || (password.Mode == CollectionSharePasswordMode.LegacyCommonLock && collection.IsLocked)))
                            && !dbContext.CollectionMemberLocks.Any(memberLock => memberLock.CollectionId == collection.Id && memberLock.UserId == userId && memberLock.IsLocked)))));

    public async Task<RecentlyOpenedItemPage> GetPageAsync(
        long userId,
        RecentlyOpenedItemPageCursor? cursor,
        int limit,
        DateTimeOffset? notBeforeUtc = null,
        CancellationToken cancellationToken = default)
    {
        var entriesQuery = dbContext.RecentlyOpenedItems
            .AsNoTracking()
            .Where(entry => entry.UserId == userId);

        if (cursor is not null)
        {
            entriesQuery = entriesQuery.Where(entry =>
                entry.LastOpenedAtUtc < cursor.LastOpenedAtUtc
                || (entry.LastOpenedAtUtc == cursor.LastOpenedAtUtc && entry.ItemId < cursor.ItemId));
        }

        if (notBeforeUtc is { } notBefore)
        {
            entriesQuery = entriesQuery.Where(entry => entry.LastOpenedAtUtc >= notBefore);
        }

        // Access is re-checked on every read (see VisibleItems): a link whose access is gone, or that sits behind a lock / share
        // password (this list has no unlock step), is simply absent and appears again once nothing stands before it.
        var readable = ReadableMemberships(userId);
        var pagedQuery =
            from entry in entriesQuery
            join item in VisibleItems(userId) on entry.ItemId equals item.Id
            orderby entry.LastOpenedAtUtc descending, entry.ItemId descending
            select new
            {
                item.Id,
                item.Url,
                item.Title,
                entry.LastOpenedAtUtc,
                item.PreviewImageUrl,
                item.SavedAtUtc,
                IsMine = item.UserId == userId,
                // Someone else's link: ONE Collection through which the person may read it now (so the apps can open it in that Collection's
                // read-only view). Never returned for their own link.
                CollectionId = item.UserId == userId
                    ? (long?)null
                    : readable.Where(membership => membership.ItemId == item.Id).OrderBy(membership => membership.CollectionId).Select(membership => (long?)membership.CollectionId).FirstOrDefault(),
            };

        var page = await pagedQuery.Take(limit + 1).ToListAsync(cancellationToken);

        var hasMore = page.Count > limit;
        var pageRows = hasMore ? page.GetRange(0, limit) : page;

        var items = pageRows
            .Select(row => new RecentlyOpenedItemEntryDto(row.Id, row.Url, row.Title, row.LastOpenedAtUtc, row.PreviewImageUrl, row.SavedAtUtc, row.IsMine, row.CollectionId))
            .ToList();

        var nextCursor = hasMore
            ? new RecentlyOpenedItemPageCursor(pageRows[^1].LastOpenedAtUtc, pageRows[^1].Id)
            : null;

        return new RecentlyOpenedItemPage(items, nextCursor);
    }

    public async Task DeleteAsync(long userId, long itemId, CancellationToken cancellationToken = default)
    {
        var entry = await dbContext.RecentlyOpenedItems
            .FirstOrDefaultAsync(entry => entry.UserId == userId && entry.ItemId == itemId, cancellationToken);
        if (entry is null)
        {
            return;
        }

        dbContext.RecentlyOpenedItems.Remove(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task DeleteAllAsync(long userId, CancellationToken cancellationToken = default) =>
        dbContext.RecentlyOpenedItems
            .Where(entry => entry.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
}
