using Juple.Application.Admin;
using Juple.Application.Images;
using Juple.Domain.Collections;
using Juple.Domain.Images;
using Juple.Domain.Items;
using Juple.Domain.Users;
using Juple.Infrastructure.Admin;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Users.DeleteAccount;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Admin;

/// <summary>The Owner's saved-link view against the real SQL Server schema: scoping, counts, filters, sorting, paging, Collections, photos, no writes.</summary>
public sealed class AdminUserLinkStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Base = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private string _connectionString = null!;
    private readonly List<long> _userIds = [];

    public Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set to run the integration tests against a local SQL Server.");
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await using var db = NewContext();
        foreach (var userId in _userIds)
        {
            await new AccountDeletionStore(db).DeleteAllDataAsync(userId, $"test/admin-links/{userId}/", DateTimeOffset.UtcNow);
        }

        await db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/admin-links/%'");
    }

    private JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private AdminUserLinkService Service(JupleDbContext db) => new(new AdminUserLinkStore(db), new FakeStorage());

    private async Task<User> NewUserAsync()
    {
        await using var db = NewContext();
        var user = new User("ko-KR", "Asia/Seoul", null, Base, Base);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        _userIds.Add(user.Id);
        return user;
    }

    private async Task<Item> NewItemAsync(long userId, string url, int day, string? title = null, string? memo = null, bool trash = false)
    {
        await using var db = NewContext();
        var item = new Item(userId, url, Base.AddDays(day));
        if (title is not null || memo is not null)
        {
            item.UpdateDetails(title, memo);
        }

        if (trash)
        {
            item.SoftDelete(Base.AddDays(day + 1));
        }

        db.Items.Add(item);
        await db.SaveChangesAsync();
        return item;
    }

    [Fact]
    public async Task AMemberWithoutLinks_AndADeletedMember()
    {
        var empty = await NewUserAsync();
        await using var db = NewContext();
        var page = await Service(db).ListAsync(empty.Id, null, null, null, null, null, null);
        Assert.Equal(new AdminUserLinkCounts(0, 0, 0), page.Counts);
        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);

        await new AccountDeletionStore(db).DeleteAllDataAsync(empty.Id, $"test/admin-links/{empty.Id}/", DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<AdminUserNotFoundException>(() => Service(db).ListAsync(empty.Id, null, null, null, null, null, null));
        await Assert.ThrowsAsync<AdminUserNotFoundException>(() => Service(db).GetAsync(empty.Id, 1, false));
    }

    [Fact]
    public async Task ManyLinks_ArePagedOnTheServer_CountedByState_AndSortedBySavedTime()
    {
        var member = await NewUserAsync();
        for (var index = 0; index < 55; index++)
        {
            await NewItemAsync(member.Id, $"https://example.com/p/{index:00}", index, title: $"Link {index:00}", trash: index % 5 == 0);
        }

        await using var db = NewContext();
        var service = Service(db);
        var first = await service.ListAsync(member.Id, null, null, null, null, 1, 20);
        Assert.Equal(new AdminUserLinkCounts(55, 44, 11), first.Counts);
        Assert.Equal(55, first.Total);
        Assert.Equal(20, first.Items.Count);
        Assert.Equal("Link 54", first.Items[0].Title);
        Assert.Equal("Link 35", first.Items[^1].Title);

        var third = await service.ListAsync(member.Id, null, null, null, null, 3, 20);
        Assert.Equal(15, third.Items.Count);
        Assert.Equal("Link 00", third.Items[^1].Title);

        var oldest = await service.ListAsync(member.Id, null, null, null, "savedAsc", 1, 50);
        Assert.Equal(50, oldest.Items.Count);
        Assert.Equal("Link 00", oldest.Items[0].Title);

        var trash = await service.ListAsync(member.Id, null, null, "trash", null, 1, 100);
        Assert.Equal(11, trash.Total);
        Assert.All(trash.Items, item => Assert.True(item.InTrash && item.TrashedAtUtc is not null));
        // The counts above the list do not change with the filter.
        Assert.Equal(new AdminUserLinkCounts(55, 44, 11), trash.Counts);

        var active = await service.ListAsync(member.Id, null, null, "active", null, 1, 100);
        Assert.Equal(44, active.Total);
        Assert.DoesNotContain(active.Items, item => item.InTrash);
    }

    [Fact]
    public async Task Search_TitleUrlAndSite_AreDecidedInSql_AndNeverReachAnotherMembersLinks()
    {
        var member = await NewUserAsync();
        var other = await NewUserAsync();
        await NewItemAsync(member.Id, "https://www.youtube.com/watch?v=abc", 1, title: "Cooking video");
        await NewItemAsync(member.Id, "https://shop.example.com/cooking/pan", 2, title: "A pan");
        await NewItemAsync(member.Id, "https://blog.test/post?site=youtube", 3, title: "Notes");
        await NewItemAsync(other.Id, "https://www.youtube.com/watch?v=other", 4, title: "Cooking video of someone else");

        await using var db = NewContext();
        var service = Service(db);
        Assert.Equal(["Cooking video", "A pan"], (await service.ListAsync(member.Id, "cooking", null, null, "savedAsc", 1, 20)).Items.Select(item => item.Title).ToArray());
        Assert.Equal(["Cooking video"], (await service.ListAsync(member.Id, "cooking", "title", null, null, 1, 20)).Items.Select(item => item.Title).ToArray());
        Assert.Equal(2, (await service.ListAsync(member.Id, "youtube", "url", null, null, 1, 20)).Total);
        // A site is the host only: "youtube" in a query string of another site is not that site, and "cooking" in a path is no site.
        var site = await service.ListAsync(member.Id, "youtube", "site", null, null, 1, 20);
        Assert.Equal(["Cooking video"], site.Items.Select(item => item.Title).ToArray());
        Assert.Empty((await service.ListAsync(member.Id, "cooking", "site", null, null, 1, 20)).Items);
        Assert.Equal("www.youtube.com", site.Items[0].Domain);
        Assert.Equal(1, (await service.ListAsync(other.Id, "cooking", null, null, null, 1, 20)).Total);
    }

    [Fact]
    public async Task ACollectionsLinks_ShowOwnCollectionNames_ButNeverTheNameOfSomeoneElsesCollection()
    {
        var member = await NewUserAsync();
        var other = await NewUserAsync();
        var item = await NewItemAsync(member.Id, "https://example.com/shared", 1, title: "Shared", memo: "my note https://example.com/x?token=abc123");
        long ownA, ownB;
        await using (var db = NewContext())
        {
            var a = new Collection(member.Id, "Recipes", "recipes", CollectionIcon.Folder, Base);
            var b = new Collection(member.Id, "Trips", "trips", CollectionIcon.Folder, Base);
            var foreign = new Collection(other.Id, "Other private name", "other private name", CollectionIcon.Folder, Base);
            var gone = new Collection(member.Id, "Deleted one", "deleted one", CollectionIcon.Folder, Base);
            db.Collections.AddRange(a, b, foreign, gone);
            await db.SaveChangesAsync();
            gone.SoftDelete(Base.AddDays(1));
            foreach (var collection in new[] { a, b, foreign, gone })
            {
                db.CollectionItems.Add(CollectionItem.CreateNew(collection.Id, item.Id, member.Id, Base, 0));
            }

            await db.SaveChangesAsync();
            ownA = a.Id;
            ownB = b.Id;
        }

        await using var read = NewContext();
        var page = await Service(read).ListAsync(member.Id, null, null, null, null, null, null);
        var collections = page.Items.Single().Collections;
        Assert.Equal(3, collections.Count);
        Assert.Equal(["Recipes", "Trips"], collections.Where(collection => collection.OwnedByMember).Select(collection => collection.Name).Order().ToArray());
        Assert.Equal([ownA, ownB], collections.Where(collection => collection.OwnedByMember).Select(collection => collection.CollectionId!.Value).Order().ToArray());
        var foreignEntry = Assert.Single(collections, collection => !collection.OwnedByMember);
        Assert.Null(foreignEntry.Name);
        Assert.Null(foreignEntry.CollectionId);
        Assert.DoesNotContain("Deleted one", collections.Select(collection => collection.Name));
        // The list never carries the memo; the one-link read does, with addresses inside it masked.
        Assert.Null(page.Items.Single().Memo);
        Assert.Equal("my note https://example.com/x?token=•••", (await Service(read).GetAsync(member.Id, item.Id, false)).Memo);
        Assert.Equal("my note https://example.com/x?token=abc123", (await Service(read).GetAsync(member.Id, item.Id, true)).Memo);
    }

    [Fact]
    public async Task OneLinkIsOnlyReadable_ThroughItsOwner_AndAddressesAreMaskedUntilRevealed()
    {
        var member = await NewUserAsync();
        var other = await NewUserAsync();
        var item = await NewItemAsync(member.Id, "https://u:p@example.com/a?access_token=live&page=2", 1, title: "Secret");
        await using var db = NewContext();
        var service = Service(db);

        await Assert.ThrowsAsync<AdminUserNotFoundException>(() => service.GetAsync(other.Id, item.Id, false));
        await Assert.ThrowsAsync<AdminUserNotFoundException>(() => service.GetAsync(member.Id, item.Id + 100_000, false));

        var masked = await service.GetAsync(member.Id, item.Id, false);
        Assert.Equal("https://•••@example.com/a?access_token=•••&page=2", masked.Url);
        Assert.True(masked.UrlMasked);
        Assert.Null(masked.UpdatedAtUtc);
        var listed = (await service.ListAsync(member.Id, null, null, null, null, null, null)).Items.Single();
        Assert.Equal(masked.Url, listed.Url);
        var revealed = await service.GetAsync(member.Id, item.Id, true);
        Assert.Equal("https://u:p@example.com/a?access_token=live&page=2", revealed.Url);
    }

    [Fact]
    public async Task OnlyTheMembersOwnUploadedPhotoBecomesAThumbnail_AndAWebPreviewIsNeverLoaded()
    {
        var member = await NewUserAsync();
        var other = await NewUserAsync();
        var withPhoto = await NewItemAsync(member.Id, "https://example.com/photo", 3, title: "Photo");
        var withPreview = await NewItemAsync(member.Id, "https://example.com/preview", 2, title: "Preview");
        var plain = await NewItemAsync(member.Id, "https://example.com/plain", 1, title: "Plain");
        await using (var db = NewContext())
        {
            var own = new ItemImage(withPhoto.Id, $"items/{member.Id}/{withPhoto.Id}/a.webp", "image/webp", 10, 0, Base);
            // A row that points into somebody else's storage path is never signed for this member.
            var foreign = new ItemImage(plain.Id, $"items/{other.Id}/{plain.Id}/b.webp", "image/webp", 10, 0, Base);
            db.ItemImages.AddRange(own, foreign);
            await db.Items.Where(item => item.Id == withPreview.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.PreviewImageUrl, "https://cdn.example.com/og.jpg"));
            await db.SaveChangesAsync();
        }

        await using var read = NewContext();
        var items = (await Service(read).ListAsync(member.Id, null, null, null, null, null, null)).Items.ToDictionary(item => item.Id);
        Assert.StartsWith("https://storage.test/", items[withPhoto.Id].ThumbnailUrl);
        Assert.Null(items[withPreview.Id].ThumbnailUrl);
        Assert.True(items[withPreview.Id].HasExternalPreview);
        Assert.Null(items[plain.Id].ThumbnailUrl);
    }

    [Fact]
    public async Task ReadingChangesNothing()
    {
        var member = await NewUserAsync();
        var item = await NewItemAsync(member.Id, "https://example.com/stable", 1, title: "Stable", memo: "memo");
        await using var db = NewContext();
        var before = await db.Items.AsNoTracking().SingleAsync(candidate => candidate.Id == item.Id);
        await Service(db).ListAsync(member.Id, "stable", null, null, null, null, null);
        await Service(db).GetAsync(member.Id, item.Id, true);
        Assert.False(db.ChangeTracker.HasChanges());
        var after = await db.Items.AsNoTracking().SingleAsync(candidate => candidate.Id == item.Id);
        Assert.Equal(before.RowVersion, after.RowVersion);
        Assert.Equal(before.Title, after.Title);
    }

    [Theory]
    [InlineData("pageSize", "30")]
    [InlineData("pageSize", "0")]
    [InlineData("status", "deleted")]
    [InlineData("sort", "random")]
    [InlineData("searchField", "memo")]
    public async Task InvalidParameters_AreRefused(string name, string value)
    {
        var member = await NewUserAsync();
        await using var db = NewContext();
        await Assert.ThrowsAsync<InvalidAdminRequestException>(() => Service(db).ListAsync(
            member.Id, null,
            name == "searchField" ? value : null, name == "status" ? value : null, name == "sort" ? value : null, null,
            name == "pageSize" ? int.Parse(value) : null));
    }

    private sealed class FakeStorage : IItemImageStorage
    {
        public Task DeleteItemBlobsAsync(long userId, long itemId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public string GetUserBlobPrefix(long userId) => $"items/{userId}/";

        public Task<bool> DeleteBlobsByPrefixAsync(string prefix, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<Uri?> CreateReadUrlAsync(long userId, string blobName, CancellationToken cancellationToken = default) =>
            Task.FromResult<Uri?>(blobName.StartsWith($"items/{userId}/", StringComparison.Ordinal) ? new Uri("https://storage.test/" + blobName) : null);
    }
}
