using Juple.Application.Admin;
using Juple.Application.Images;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Admin;

/// <summary>
/// The Owner's read-only view of one member's saved links. Every query starts from <c>Items.UserId == member</c> inside SQL, so another
/// member's link cannot be returned however an id is supplied; paging, filtering and sorting are done in SQL and only one page of rows is
/// loaded. Nothing is written, nothing outside the database is contacted (no address is fetched, no metadata collected).
/// </summary>
public sealed class AdminUserLinkStore(JupleDbContext db) : IAdminUserLinkStore
{
    public async Task<AdminUserLinkRows?> ListAsync(AdminUserLinkQuery query, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.AsNoTracking().Where(candidate => candidate.Id == query.UserId)
            .Select(candidate => new { candidate.Id, candidate.PublicCode, candidate.DisplayName })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return null;
        }

        var own = db.Items.AsNoTracking().Where(item => item.UserId == user.Id);
        var counts = await own.GroupBy(_ => 1)
            .Select(group => new { Total = group.Count(), Trash = group.Count(item => item.DeletedAtUtc != null) })
            .SingleOrDefaultAsync(cancellationToken);
        var total = counts?.Total ?? 0;
        var trash = counts?.Trash ?? 0;

        var filtered = query.Status switch
        {
            AdminLinkStatus.Active => own.Where(item => item.DeletedAtUtc == null),
            AdminLinkStatus.Trash => own.Where(item => item.DeletedAtUtc != null),
            _ => own,
        };
        if (query.Search is { } search)
        {
            filtered = query.SearchField switch
            {
                AdminLinkSearchField.Title => filtered.Where(item => item.Title != null && item.Title.Contains(search)),
                AdminLinkSearchField.Url => filtered.Where(item => item.Url.Contains(search)),
                // The host part only (between "://" and the next "/"): a word in the path or the query is not a site.
                AdminLinkSearchField.Site => filtered.Where(item =>
                    item.Url.Substring(item.Url.IndexOf("://") + 3).Substring(
                        0,
                        item.Url.Substring(item.Url.IndexOf("://") + 3).IndexOf("/") >= 0
                            ? item.Url.Substring(item.Url.IndexOf("://") + 3).IndexOf("/")
                            : item.Url.Substring(item.Url.IndexOf("://") + 3).Length).Contains(search)),
                _ => filtered.Where(item => (item.Title != null && item.Title.Contains(search)) || item.Url.Contains(search)),
            };
        }

        var matching = await filtered.CountAsync(cancellationToken);
        filtered = query.Sort == AdminLinkSort.SavedAsc
            ? filtered.OrderBy(item => item.SavedAtUtc).ThenBy(item => item.Id)
            : filtered.OrderByDescending(item => item.SavedAtUtc).ThenByDescending(item => item.Id);
        var page = await filtered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(item => new Row(item.Id, item.Title, item.Url, item.SavedAtUtc, item.DeletedAtUtc, null, item.PreviewImageUrl != null, item.CoverImageId))
            .ToListAsync(cancellationToken);

        return new AdminUserLinkRows(
            user.Id, user.PublicCode, user.DisplayName, new AdminUserLinkCounts(total, total - trash, trash), matching,
            await ShapeAsync(user.Id, page, cancellationToken));
    }

    public async Task<AdminUserLinkRow?> GetAsync(long userId, long linkId, CancellationToken cancellationToken = default)
    {
        var row = await db.Items.AsNoTracking().Where(item => item.UserId == userId && item.Id == linkId)
            .Select(item => new Row(item.Id, item.Title, item.Url, item.SavedAtUtc, item.DeletedAtUtc, item.Memo, item.PreviewImageUrl != null, item.CoverImageId))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : (await ShapeAsync(userId, [row], cancellationToken))[0];
    }

    private sealed record Row(
        long Id, string? Title, string Url, DateTimeOffset SavedAtUtc, DateTimeOffset? DeletedAtUtc, string? Memo, bool HasExternalPreview, long? CoverImageId);

    /// <summary>Collections and the photo of exactly these rows: two more queries however many rows (no per-row lookups).</summary>
    private async Task<IReadOnlyList<AdminUserLinkRow>> ShapeAsync(long userId, IReadOnlyList<Row> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(row => row.Id).ToArray();
        var memberships = await (
            from entry in db.CollectionItems.AsNoTracking()
            join collection in db.Collections.AsNoTracking() on entry.CollectionId equals collection.Id
            where ids.Contains(entry.ItemId) && collection.DeletedAtUtc == null
            orderby collection.Id
            select new { entry.ItemId, collection.Id, collection.Name, collection.UserId }).ToListAsync(cancellationToken);
        var photos = await db.ItemImages.AsNoTracking().Where(image => ids.Contains(image.ItemId))
            .OrderBy(image => image.SortOrder).ThenBy(image => image.Id)
            .Select(image => new { image.ItemId, image.Id, image.BlobName }).ToListAsync(cancellationToken);
        var ownPrefix = $"items/{userId}/";

        return rows.Select(row =>
        {
            var mine = photos.Where(photo => photo.ItemId == row.Id && photo.BlobName.StartsWith(ownPrefix, StringComparison.Ordinal)).ToList();
            var chosen = mine.FirstOrDefault(photo => photo.Id == row.CoverImageId) ?? mine.FirstOrDefault();
            return new AdminUserLinkRow(
                row.Id, row.Title, row.Url, row.SavedAtUtc, row.DeletedAtUtc, row.Memo, row.HasExternalPreview,
                chosen is null ? null : new ItemRepresentativeImageRef(chosen.Id, chosen.BlobName),
                memberships.Where(entry => entry.ItemId == row.Id)
                    // A Collection somebody else owns is not named here: it is that person's data.
                    .Select(entry => entry.UserId == userId
                        ? new AdminLinkCollection(entry.Id, entry.Name, true)
                        : new AdminLinkCollection(null, null, false))
                    .ToList());
        }).ToList();
    }
}
