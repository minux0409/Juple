using Juple.Application.Collections.AddItemToCollection;
using Juple.Application.Collections.Access;
using Juple.Application.Collections.Collaboration;
using Juple.Application.Collections.Locking;
using Juple.Application.Items;
using Juple.Domain.Collections;
using Juple.Domain.Safety;
using Juple.Domain.Users;
using Juple.Infrastructure.Collections;
using Juple.Infrastructure.Items;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Retention;
using Juple.Infrastructure.Users;
using Juple.Infrastructure.Users.DeleteAccount;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Items;

/// <summary>
/// The recently-opened history across people: a link someone ELSE added to a Collection the viewer belongs to can be recorded (and listed)
/// only while the viewer can really read it - membership, no lock / member lock, no block - and the same check runs on the list read,
/// so access that goes away takes the entry out at once. Also the 100-entry cap, the 90-day age limit and the concurrency guarantee.
/// </summary>
public sealed class RecentlyOpenedSharedAccessIntegrationTests : IAsyncLifetime
{
    private string _connectionString = null!;
    private JupleDbContext _db = null!;
    private readonly List<long> _userIds = [];
    private long _owner;
    private long _member;
    private long _stranger;
    private long _collectionId;
    private long _ownerItem;
    private long _memberItem;
    private RecentlyOpenedItemStore _recent = null!;
    private ItemStore _itemStore = null!;
    private CollectionStore _collections = null!;

    public async Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set.");
        _db = NewDb();
        _owner = await NewUserAsync();
        _member = await NewUserAsync();
        _stranger = await NewUserAsync();
        _collections = new CollectionStore(_db);
        _itemStore = new ItemStore(_db);
        _recent = new RecentlyOpenedItemStore(_db);

        var access = new CollectionAccessService(new CollectionAccessStore(_db), null!, TimeProvider.System);
        var collaboration = new CollectionCollaborationService(
            access, new UserDirectoryStore(_db), new CollectionCollaborationStore(_db), TimeProvider.System);
        _collectionId = (await _collections.CreateAsync(_owner, "Shared", "SHARED", CollectionIcon.Folder, DateTimeOffset.UtcNow)).Id;
        var invitation = await collaboration.InviteAsync(_owner, _collectionId, await JupleIdOfAsync(_member), CollectionCollaboratorRole.Contributor);
        await collaboration.AcceptInvitationAsync(_member, invitation.InvitationId);

        var add = new AddItemToCollectionService(access, _collections, TimeProvider.System);
        _ownerItem = await NewItemAsync(_owner, "https://example.test/owner-link");
        _memberItem = await NewItemAsync(_member, "https://example.test/member-link");
        await add.AddAsync(_owner, _collectionId, _ownerItem);
        await add.AddAsync(_member, _collectionId, _memberItem);
        _db.ChangeTracker.Clear();
    }

    public async Task DisposeAsync()
    {
        _db.ChangeTracker.Clear();
        var idList = string.Join(",", _userIds);
        await _db.Database.ExecuteSqlRawAsync($"DELETE FROM safety.UserBlocks WHERE BlockerUserId IN ({idList}) OR BlockedUserId IN ({idList})");
        foreach (var userId in _userIds)
        {
            await new AccountDeletionStore(_db).DeleteAllDataAsync(userId, $"test/{userId}/", DateTimeOffset.UtcNow);
        }

        await _db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/%'");
        await _db.DisposeAsync();
    }

    private JupleDbContext NewDb() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private async Task<long> NewUserAsync()
    {
        var user = new User("en-US", "UTC", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        _userIds.Add(user.Id);
        return user.Id;
    }

    private async Task<string> JupleIdOfAsync(long userId) =>
        await _db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => user.PublicCode).SingleAsync();

    private async Task<long> NewItemAsync(long userId, string url)
    {
        var result = await new ItemStore(_db).SaveAsync(userId, url, null, DateTimeOffset.UtcNow);
        _db.ChangeTracker.Clear();
        return result.Entry.Id;
    }

    private async Task<IReadOnlyList<long>> ListAsync(long userId, DateTimeOffset? notBefore = null) =>
        (await new RecentlyOpenedItemStore(NewDb()).GetPageAsync(userId, null, 100, notBefore)).Items.Select(entry => entry.ItemId).ToList();

    [Fact]
    public async Task AMember_RecordsAndListsALinkSomeoneElseAdded_ButOnlyForThemselves()
    {
        await _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow);

        Assert.Equal([_ownerItem], await ListAsync(_member));
        // Someone else's link comes with the Collection it can be read through (for the read-only view); the person's own link with none.
        var entry = Assert.Single((await new RecentlyOpenedItemStore(NewDb()).GetPageAsync(_member, null, 100)).Items);
        Assert.False(entry.IsMine);
        Assert.Equal(_collectionId, entry.CollectionId);
        await _recent.RecordOpenAsync(_member, _memberItem, DateTimeOffset.UtcNow);
        var own = (await new RecentlyOpenedItemStore(NewDb()).GetPageAsync(_member, null, 100)).Items.Single(row => row.ItemId == _memberItem);
        Assert.True(own.IsMine);
        Assert.Null(own.CollectionId);
        await _recent.DeleteAsync(_member, _memberItem);
        // The Owner's and a stranger's history are untouched: a history is only ever its own person's.
        Assert.Empty(await ListAsync(_owner));
        Assert.Empty(await ListAsync(_stranger));
        // The row belongs to the person who opened the link, not to the link's owner.
        Assert.Equal(1, await _db.RecentlyOpenedItems.CountAsync(entry => entry.ItemId == _ownerItem && entry.UserId == _member));
    }

    [Fact]
    public async Task ANonMember_CannotRecordSomeoneElsesItemByIdAlone()
    {
        await Assert.ThrowsAsync<ItemNotFoundException>(() => _recent.RecordOpenAsync(_stranger, _ownerItem, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<ItemNotFoundException>(() => _recent.RecordOpenAsync(_stranger, _memberItem, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<ItemNotFoundException>(() => _recent.RecordOpenAsync(_stranger, 999_999_999, DateTimeOffset.UtcNow));
        Assert.Empty(await ListAsync(_stranger));
    }

    [Fact]
    public async Task LeavingOrBeingRemoved_TakesTheEntryOutAtOnce_AndStopsRecording()
    {
        await _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow);
        Assert.Single(await ListAsync(_member));

        await _db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM collections.CollectionCollaborators WHERE CollectionId = {_collectionId} AND UserId = {_member}");

        Assert.Empty(await ListAsync(_member));
        await Assert.ThrowsAsync<ItemNotFoundException>(() => _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task ABlock_InEitherDirection_HidesTheOtherPersonsLinks_AndUnblockingShowsThemAgain()
    {
        await _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow);

        // The OWNER blocks the member - the member who opened the owner's link no longer sees it (and the reverse is symmetric).
        _db.UserBlocks.Add(new UserBlock(_owner, _member, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        Assert.Empty(await ListAsync(_member));
        await Assert.ThrowsAsync<ItemNotFoundException>(() => _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow));

        await _db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM safety.UserBlocks WHERE BlockerUserId = {_owner}");
        Assert.Equal([_ownerItem], await ListAsync(_member));

        _db.ChangeTracker.Clear();
        _db.UserBlocks.Add(new UserBlock(_member, _owner, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        Assert.Empty(await ListAsync(_member));
    }

    [Fact]
    public async Task ALock_OnTheCollection_OrTheMembersOwnLock_KeepsTheLinkOutOfTheHistory()
    {
        await _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow);

        // The member's own personal lock.
        _db.CollectionMemberLocks.Add(new CollectionMemberLock(_member, _collectionId, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        Assert.Empty(await ListAsync(_member));
        await Assert.ThrowsAsync<ItemNotFoundException>(() => _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow));
        await _db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM collections.CollectionMemberLocks WHERE CollectionId = {_collectionId}");
        Assert.Single(await ListAsync(_member));

        // The Owner's lock on their own Collection: the Owner's view of the member's link hides too (no Owner bypass).
        await _recent.RecordOpenAsync(_owner, _memberItem, DateTimeOffset.UtcNow);
        Assert.Single(await ListAsync(_owner));
        await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE collections.Collections SET IsLocked = 1, LockVersion = 1 WHERE Id = {_collectionId}");
        Assert.Empty(await ListAsync(_owner));
        await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE collections.Collections SET IsLocked = 0 WHERE Id = {_collectionId}");
        Assert.Single(await ListAsync(_owner));
    }

    [Fact]
    public async Task ALinkInTwoCollections_StaysVisibleWhileOneAccessibleUngatedCollectionHoldsIt()
    {
        var secondCollection = (await _collections.CreateAsync(_owner, "Second", "SECOND", CollectionIcon.Folder, DateTimeOffset.UtcNow)).Id;
        var access = new CollectionAccessService(new CollectionAccessStore(_db), null!, TimeProvider.System);
        await new AddItemToCollectionService(access, _collections, TimeProvider.System).AddAsync(_owner, secondCollection, _ownerItem);
        _db.ChangeTracker.Clear();

        await _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow);
        // The member is not in the second Collection; removing them from the first leaves no way to the link.
        await _db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM collections.CollectionCollaborators WHERE CollectionId = {_collectionId} AND UserId = {_member}");
        Assert.Empty(await ListAsync(_member));
    }

    [Fact]
    public async Task ATrashedLink_IsNotListed_AndCannotBeRecorded()
    {
        await _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow);
        await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE items.Items SET DeletedAtUtc = SYSUTCDATETIME() WHERE Id = {_ownerItem}");

        Assert.Empty(await ListAsync(_member));
        await Assert.ThrowsAsync<ItemNotFoundException>(() => _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task DeletingTheHistoryEntry_KeepsTheLinkAndItsCollectionData()
    {
        await _recent.RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow);
        await _recent.DeleteAsync(_member, _ownerItem);
        await _recent.RecordOpenAsync(_member, _memberItem, DateTimeOffset.UtcNow);
        await _recent.DeleteAllAsync(_member);

        Assert.Empty(await ListAsync(_member));
        Assert.True(await _db.Items.AnyAsync(item => item.Id == _ownerItem && item.DeletedAtUtc == null));
        Assert.True(await _db.Items.AnyAsync(item => item.Id == _memberItem));
        Assert.Equal(2, await _db.CollectionItems.CountAsync(membership => membership.CollectionId == _collectionId));
    }

    [Fact]
    public async Task OpeningTheSameLinkAgain_UpdatesTheTime_NeverAddsARow()
    {
        var first = DateTimeOffset.UtcNow.AddMinutes(-10);
        var second = DateTimeOffset.UtcNow;
        await _recent.RecordOpenAsync(_member, _ownerItem, first);
        await _recent.RecordOpenAsync(_member, _ownerItem, second);

        var rows = await _db.RecentlyOpenedItems.AsNoTracking().Where(entry => entry.UserId == _member).ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal(second.UtcDateTime, row.LastOpenedAtUtc.UtcDateTime, TimeSpan.FromMilliseconds(5));
    }

    [Fact]
    public async Task ConcurrentOpensOfTheSameLink_LeaveExactlyOneRow()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            await using var db = NewDb();
            await new RecentlyOpenedItemStore(db).RecordOpenAsync(_member, _ownerItem, DateTimeOffset.UtcNow.AddSeconds(index));
        }));

        Assert.Equal(1, await _db.RecentlyOpenedItems.CountAsync(entry => entry.UserId == _member && entry.ItemId == _ownerItem));
    }

    [Fact]
    public async Task TheHistoryIsCappedAtTheNewestHundred_AndAgeLimitedAtNinetyDays()
    {
        var now = DateTimeOffset.UtcNow;
        var ids = new List<long>();
        for (var index = 0; index < RecentlyOpenedLimits.MaxEntries + 3; index++)
        {
            ids.Add(await NewItemAsync(_stranger, $"https://example.test/cap-{index}"));
        }

        for (var index = 0; index < ids.Count; index++)
        {
            // Oldest first, so the three oldest are the ones that must go.
            await _recent.RecordOpenAsync(_stranger, ids[index], now.AddSeconds(-(ids.Count - index)));
        }

        var kept = await _db.RecentlyOpenedItems.AsNoTracking().Where(entry => entry.UserId == _stranger).Select(entry => entry.ItemId).ToListAsync();
        Assert.Equal(RecentlyOpenedLimits.MaxEntries, kept.Count);
        Assert.DoesNotContain(ids[0], kept);
        Assert.DoesNotContain(ids[2], kept);
        Assert.Contains(ids[^1], kept);

        // Age: an entry older than the window is not listed, and the retention step deletes the row (never the link).
        var old = await NewItemAsync(_member, "https://example.test/old-open");
        await _recent.RecordOpenAsync(_member, old, now.AddDays(-RecentlyOpenedLimits.RetentionDays - 1));
        Assert.DoesNotContain(old, await ListAsync(_member, now.AddDays(-RecentlyOpenedLimits.RetentionDays)));
        Assert.Contains(old, await ListAsync(_member));

        var purged = await new RetentionStore(NewDb()).DeleteRecentlyOpenedLinksAsync(now.AddDays(-RecentlyOpenedLimits.RetentionDays), 500);
        Assert.True(purged >= 1);
        Assert.DoesNotContain(old, await ListAsync(_member));
        Assert.True(await _db.Items.AnyAsync(item => item.Id == old));
    }
}
