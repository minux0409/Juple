using Juple.IntegrationTests.TestSupport;
using Juple.Application.Admin;
using Juple.Application.Collections;
using Juple.Application.Collections.ListCollections;
using Juple.Application.Safety;
using Juple.Domain.Collections;
using Juple.Domain.Safety;
using Juple.Domain.Users;
using Juple.Infrastructure.Admin;
using Juple.Infrastructure.Collections;
using Juple.Infrastructure.Items;
using Juple.Infrastructure.Notifications;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Safety;
using Juple.Infrastructure.Users;
using Juple.Infrastructure.Users.DeleteAccount;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Safety;

/// <summary>
/// The shared-Collection policy against the real schema: a report is separate from a block, a block hides but never removes, and an operator's
/// share restriction shuts members and the public link out while the Owner keeps everything.
/// </summary>
public sealed class SharedContentModerationIntegrationTests : IAsyncLifetime
{
    private const string Marker = "[moderation-test]";

    private string _connectionString = null!;
    private JupleDbContext _db = null!;
    private readonly List<long> _userIds = [];
    private readonly List<long> _collectionIds = [];

    public Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set to run these integration tests.");
        _db = NewContext();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _db.ChangeTracker.Clear();
        await _db.ShareRestrictions.Where(restriction => _collectionIds.Contains(restriction.CollectionId)).ExecuteDeleteAsync();
        await _db.ContentReports.Where(report => report.CollectionId != null && _collectionIds.Contains(report.CollectionId.Value)).ExecuteDeleteAsync();
        await _db.AdminAuditLogs.Where(log => _userIds.Contains(log.AdminUserId)).PurgeAsync(_db);
        foreach (var userId in _userIds)
        {
            await new AccountDeletionStore(_db).DeleteAllDataAsync(userId, $"test/moderation/{userId}/", DateTimeOffset.UtcNow);
        }

        await _db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/moderation/%'");
        await _db.DisposeAsync();
    }

    private JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private async Task<(long Id, string JupleId)> NewUserAsync()
    {
        var user = new User("en-US", "UTC", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        _userIds.Add(user.Id);
        return (user.Id, user.PublicCode);
    }

    private async Task<long> NewCollectionAsync(long owner, params long[] members)
    {
        var collection = await new CollectionStore(_db).CreateAsync(owner, "Moderation " + Guid.NewGuid().ToString("N")[..8], Guid.NewGuid().ToString("N"), CollectionIcon.Folder, DateTimeOffset.UtcNow, null);
        foreach (var member in members)
        {
            _db.CollectionCollaborators.Add(new CollectionCollaborator(collection.Id, member, CollectionCollaboratorRole.Contributor, owner, DateTimeOffset.UtcNow));
        }

        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        _collectionIds.Add(collection.Id);
        return collection.Id;
    }

    private async Task<long> NewItemInAsync(long userId, long collectionId)
    {
        var saved = await new ItemStore(_db).SaveAsync(userId, "https://example.test/" + Guid.NewGuid().ToString("N"), null, DateTimeOffset.UtcNow);
        await new CollectionStore(_db).AddAsync(userId, collectionId, saved.Entry.Id, DateTimeOffset.UtcNow);
        _db.ChangeTracker.Clear();
        return saved.Entry.Id;
    }

    private async Task<string> MakePublicAsync(long collectionId)
    {
        await _db.CollectionShares.Where(share => share.CollectionId == collectionId).ExecuteUpdateAsync(setters => setters.SetProperty(share => share.IsPublic, true));
        return await _db.CollectionShares.Where(share => share.CollectionId == collectionId).Select(share => share.PublicId).FirstAsync();
    }

    private ReportService Reports() => new(new SafetyStore(NewContext()), TimeProvider.System);

    // Wired as in the API: the store and the outbox publisher share one context, so a notice and its send event are one transaction.
    private AdminReportService Admin()
    {
        var db = NewContext();
        return new(new AdminReportStore(db, new SocialNotificationPublisher(db, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<SocialNotificationPublisher>.Instance)), TimeProvider.System);
    }

    private UserBlockService Blocks() => new(new UserDirectoryStore(NewContext()), new SafetyStore(NewContext()), TimeProvider.System);

    private async Task<long> ReportIdAsync(long reporter, ReportTargetType type, long targetId) =>
        await NewContext().ContentReports.Where(report => report.ReporterUserId == reporter && report.TargetType == type && report.TargetId == targetId).Select(report => report.Id).FirstAsync();

    /// <summary>A report of a whole Collection as it existed BEFORE they stopped being accepted (no new one can be made): seeded directly, so Admin's handling of the old ones stays covered.</summary>
    private async Task<long> ReportCollectionAsync(long reporter, long collectionId)
    {
        var collection = await _db.Collections.AsNoTracking().Where(entry => entry.Id == collectionId).Select(entry => new { entry.UserId, entry.Name }).FirstAsync();
        _db.ContentReports.Add(new ContentReport(reporter, ReportTargetType.Collection, collectionId, collection.UserId, collectionId, ReportReason.Spam, Marker, DateTimeOffset.UtcNow, collection.Name));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return await ReportIdAsync(reporter, ReportTargetType.Collection, collectionId);
    }

    private Task<Juple.Application.Collections.Access.CollectionAccess?> AccessAsync(long user, long collectionId) =>
        new CollectionAccessStore(NewContext()).FindAsync(user, collectionId);

    // ---------- reports ----------

    [Fact]
    public async Task Report_KeepsASnapshot_AndIsNotDuplicatedWhileOpenOrInReview()
    {
        var (owner, _) = await NewUserAsync();
        var (member, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, member);

        var link = await NewItemInAsync(owner, collection);

        var first = await Reports().CreateAsync(member, new CreateReportCommand("Item", link.ToString(), collection, "Spam", Marker));
        Assert.False(first.AlreadyReported);
        var id = await ReportIdAsync(member, ReportTargetType.Item, link);
        var stored = await NewContext().ContentReports.SingleAsync(report => report.Id == id);
        // The evidence keeps the address even though the apps show the title and picture instead.
        Assert.StartsWith("https://example.test/", stored.SnapshotUrl);
        Assert.Equal(collection, stored.CollectionId);
        Assert.Equal(owner, stored.TargetUserId);

        Assert.True((await Reports().CreateAsync(member, new CreateReportCommand("Item", link.ToString(), collection, "Other", Marker))).AlreadyReported);
        await Admin().ChangeStatusAsync(owner, id, "InReview", null);
        Assert.True((await Reports().CreateAsync(member, new CreateReportCommand("Item", link.ToString(), collection, "Other", Marker))).AlreadyReported);
        Assert.Equal(1, await NewContext().ContentReports.CountAsync(report => report.ReporterUserId == member && report.TargetId == link));
    }

    [Fact]
    public async Task Report_OwnContentAndUnseenContent_AreRefused()
    {
        var (owner, _) = await NewUserAsync();
        var (member, _) = await NewUserAsync();
        var (stranger, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, member);
        var mine = await NewItemInAsync(member, collection);

        await Assert.ThrowsAsync<ReportOwnContentException>(() => Reports().CreateAsync(member, new CreateReportCommand("Item", mine.ToString(), collection, "Spam", Marker)));
        await Assert.ThrowsAsync<ReportTargetNotFoundException>(() => Reports().CreateAsync(stranger, new CreateReportCommand("Item", mine.ToString(), collection, "Spam", Marker)));
        await Assert.ThrowsAsync<ReportTypeNotAcceptedException>(() => Reports().CreateAsync(owner, new CreateReportCommand("Collection", collection.ToString(), null, "Spam", Marker)));
    }

    [Fact]
    public async Task PublicShareReport_IsNoLongerAccepted_ForAnyone()
    {
        var (owner, _) = await NewUserAsync();
        var (visitor, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner);
        var privateId = await _db.CollectionShares.Where(share => share.CollectionId == collection).Select(share => share.PublicId).FirstAsync();

        await Assert.ThrowsAsync<ReportTypeNotAcceptedException>(() => Reports().CreateForPublicShareAsync(visitor, privateId, "Spam", Marker));

        var publicId = await MakePublicAsync(collection);
        await Assert.ThrowsAsync<ReportTypeNotAcceptedException>(() => Reports().CreateForPublicShareAsync(visitor, publicId, "Spam", Marker));
        await Assert.ThrowsAsync<ReportTypeNotAcceptedException>(() => Reports().CreateForPublicShareAsync(owner, publicId, "Spam", Marker));
        Assert.False(await NewContext().ContentReports.AnyAsync(report => report.CollectionId == collection));
    }

    // ---------- blocks ----------

    [Fact]
    public async Task Block_OfTheOwner_EndsMyMembership_ButKeepsEveryLinkAndMyOwnData()
    {
        var (owner, ownerCode) = await NewUserAsync();
        var (member, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, member);
        var ownersLink = await NewItemInAsync(owner, collection);

        await Blocks().BlockAsync(member, ownerCode);

        // The participant who blocks the OWNER leaves that owner's Collection (in the same transaction as the block); nothing is deleted.
        var list = await new CollectionStore(NewContext()).ListByScopeAsync(member, CollectionListScope.Shared, null, null, null, 50);
        Assert.DoesNotContain(list.Items, entry => entry.Id == collection);
        Assert.False(await NewContext().CollectionCollaborators.AnyAsync(entry => entry.CollectionId == collection && entry.UserId == member));
        Assert.NotNull(await new CollectionStore(NewContext()).GetSharedItemAsync(owner, collection, ownersLink));
        Assert.True(await NewContext().Items.AnyAsync(item => item.Id == ownersLink && item.DeletedAtUtc == null));
        // Nothing is left to be "hidden but still mine to open or leave".
        Assert.Empty(Assert.Single(await Blocks().ListAsync(member)).HiddenCollections);

        // Unblocking never restores the membership.
        await Blocks().UnblockAsync(member, ownerCode);
        list = await new CollectionStore(NewContext()).ListByScopeAsync(member, CollectionListScope.Shared, null, null, null, 50);
        Assert.DoesNotContain(list.Items, entry => entry.Id == collection);
    }

    [Fact]
    public async Task Block_DoesNotHideAnythingFromTheBlockedPerson()
    {
        var (owner, _) = await NewUserAsync();
        var (member, memberCode) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, member);

        await Blocks().BlockAsync(owner, memberCode);

        var list = await new CollectionStore(NewContext()).ListByScopeAsync(member, CollectionListScope.Shared, null, null, null, 50);
        Assert.Contains(list.Items, entry => entry.Id == collection);
        Assert.Empty(await Blocks().ListAsync(member));
    }

    // ---------- share restriction ----------

    [Fact]
    public async Task ARetiredShareRestriction_NoLongerClosesAnything_AndTheRetirementEndsItWithoutDeletingAnyHistory()
    {
        var (owner, _) = await NewUserAsync();
        var (member, _) = await NewUserAsync();
        var (other, _) = await NewUserAsync();
        var (admin, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, member, other);
        var link = await NewItemInAsync(member, collection);
        var publicId = await MakePublicAsync(collection);
        var report = await ReportCollectionAsync(other, collection);
        await Reports().CreateAsync(other, new CreateReportCommand("Item", link.ToString(), collection, "Spam", Marker));
        var linkReport = await ReportIdAsync(other, ReportTargetType.Item, link);

        // Rows as the old feature left them: the whole Collection and one link, both still "in force".
        _db.ShareRestrictions.Add(new ShareRestriction(collection, null, report, admin, DateTimeOffset.UtcNow.AddDays(-1)));
        _db.ShareRestrictions.Add(new ShareRestriction(collection, link, linkReport, admin, DateTimeOffset.UtcNow.AddDays(-1)));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        // Nothing reads them for access: members, the owner and the public link behave as for any Collection.
        Assert.NotNull(await AccessAsync(member, collection));
        Assert.NotNull(await AccessAsync(owner, collection));
        Assert.False((await new CollectionStore(NewContext()).GetAsync(owner, collection)).IsShareRestricted);
        Assert.NotNull(await new PublicShareMembershipStore(NewContext()).GetAsync(publicId, member));
        Assert.NotNull(await new PublicCollectionStore(NewContext()).GetStateAsync(publicId));
        var list = await new CollectionStore(NewContext()).ListByScopeAsync(member, CollectionListScope.Shared, null, null, null, 50);
        Assert.Contains(list.Items, entry => entry.Id == collection);
        Assert.NotNull(await new CollectionStore(NewContext()).GetSharedItemAsync(other, collection, link));
        Assert.NotNull(await new CollectionStore(NewContext()).GetSharedItemAsync(owner, collection, link));
        var page = await new CollectionStore(NewContext()).GetItemsAsync(other, collection, null, 50);
        Assert.Contains(link, page.Page.Items.Select(entry => entry.ItemId));
        // New links, comments and invitations work for members, whatever an old row says.
        var newLink = await NewItemInAsync(other, collection);
        Assert.NotNull(await new CollectionStore(NewContext()).GetSharedItemAsync(member, collection, newLink));
        Assert.NotNull(await new CollectionItemCommentStore(NewContext()).CreateAsync(member, collection, link, "still works", DateTimeOffset.UtcNow));
        var (invited, _) = await NewUserAsync();
        var invitation = await new CollectionCollaborationStore(NewContext()).CreateInvitationAsync(collection, owner, invited, DateTimeOffset.UtcNow);
        Assert.True(invitation.InvitationId > 0);
        // A report is no longer held back by a restriction in force.
        await Admin().ChangeStatusAsync(admin, report, "Dismissed", null);
        // The admin never offers or accepts a new restriction.
        Assert.False((await Admin().GetAsync(report)).CanRestrict);
        Assert.False((await Admin().GetAsync(linkReport)).CanRestrict);

        // The retirement closes what is still open and keeps every row, who set it, when and for which report.
        await _db.Database.ExecuteSqlRawAsync(
            "UPDATE [safety].[ShareRestrictions] SET [LiftedAtUtc] = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00') WHERE [LiftedAtUtc] IS NULL AND [CollectionId] = {0};", collection);
        var rows = await NewContext().ShareRestrictions.AsNoTracking().Where(entry => entry.CollectionId == collection).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, entry =>
        {
            Assert.NotNull(entry.LiftedAtUtc);
            Assert.Null(entry.LiftedByAdminUserId);
            Assert.Equal(admin, entry.RestrictedByAdminUserId);
            Assert.NotNull(entry.ReportId);
        });
        Assert.True(await NewContext().Items.AnyAsync(item => item.Id == link && item.DeletedAtUtc == null));
        Assert.True(await NewContext().CollectionCollaborators.AnyAsync(entry => entry.CollectionId == collection && entry.UserId == member));
    }

    [Fact]
    public async Task AdminList_ShowsTheOpenReport_AndDetailCarriesPriorReports()
    {
        var (owner, _) = await NewUserAsync();
        var (first, _) = await NewUserAsync();
        var (second, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, first, second);
        var a = await ReportCollectionAsync(first, collection);
        var b = await ReportCollectionAsync(second, collection);

        var page = await Admin().ListAsync("Open", null, 100);
        Assert.Contains(page.Items, entry => entry.ReportId == b);
        var detail = await Admin().GetAsync(b);
        Assert.Contains(detail.PriorReports, entry => entry.ReportId == a);
        Assert.Equal(first, (await Admin().GetAsync(a)).Reporter?.UserId);
    }

    // ---------- the automatic check ----------

    [Fact]
    public async Task AutoFilter_RaisesOneOpenReviewReport_WithoutReporterAndWithoutDeleting()
    {
        var (owner, _) = await NewUserAsync();
        var (member, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, member);
        var report = ContentReport.FromAutoFilter(ReportTargetType.Collection, collection, owner, collection, "autoFilter:manyUrls", DateTimeOffset.UtcNow, "name", null);
        var again = ContentReport.FromAutoFilter(ReportTargetType.Collection, collection, owner, collection, "autoFilter:manyUrls", DateTimeOffset.UtcNow, "name", null);

        await new SafetyStore(NewContext()).AddAutoFilterReportAsync(report);
        await new SafetyStore(NewContext()).AddAutoFilterReportAsync(again);

        var rows = await NewContext().ContentReports.Where(entry => entry.CollectionId == collection && entry.Source == ReportSource.AutoFilter).ToListAsync();
        Assert.Null(Assert.Single(rows).ReporterUserId);
    }

    // ---------- account deletion ----------

    [Fact]
    public async Task AccountDeletion_KeepsTheReportAnonymously_AndDropsTheDeletedPersonsSnapshot()
    {
        var (owner, _) = await NewUserAsync();
        var (member, _) = await NewUserAsync();
        var collection = await NewCollectionAsync(owner, member);
        var link = await NewItemInAsync(member, collection);
        await Reports().CreateAsync(owner, new CreateReportCommand("Item", link.ToString(), collection, "Spam", Marker));
        var report = await ReportIdAsync(owner, ReportTargetType.Item, link);

        await new AccountDeletionStore(NewContext()).DeleteAllDataAsync(member, $"test/moderation/{member}/", DateTimeOffset.UtcNow);
        _userIds.Remove(member);

        var stored = await NewContext().ContentReports.SingleAsync(entry => entry.Id == report);
        Assert.Null(stored.TargetUserId);
        Assert.Null(stored.SnapshotUrl);
        Assert.Null(stored.SnapshotTitle);
    }
}
