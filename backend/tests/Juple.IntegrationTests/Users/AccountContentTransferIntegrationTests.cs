using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Juple.Api.Safety;
using Juple.Application.Identity;
using Juple.Application.Users;
using Juple.Application.Users.CurrentUser;
using Juple.Domain.Admin;
using Juple.Domain.Billing;
using Juple.Domain.Collections;
using Juple.Domain.Friends;
using Juple.Domain.Identity;
using Juple.Domain.Images;
using Juple.Domain.Purchases;
using Juple.Domain.Safety;
using Juple.Domain.Users;
using Juple.Infrastructure.Collections;
using Juple.Infrastructure.Images;
using Juple.Infrastructure.Items;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Users.ContentTransfer;
using Juple.Infrastructure.Users.DeleteAccount;
using Juple.IntegrationTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juple.IntegrationTests.Users;

/// <summary>
/// The operator-run content transfer against the real schema and a real Azurite container (never PROD data): what moves, what is left with the
/// earlier account, what is refused, and how every failure path leaves things. See docs/account-content-transfer.md.
/// </summary>
public sealed partial class AccountContentTransferIntegrationTests : IAsyncLifetime
{
    private const string Password = "correct horse battery staple";

    private string _connectionString = null!;
    private JupleDbContext _db = null!;
    private BlobContainerClient _container = null!;
    private readonly List<long> _userIds = [];
    private readonly ManualClock _clock = new();

    public Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set to run these integration tests.");
        _db = NewContext();
        _container = TestBlobContainerClientFactory.Create();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _db.ChangeTracker.Clear();
        if (_userIds.Count > 0)
        {
            var ids = string.Join(",", _userIds);
            await _db.Database.ExecuteSqlRawAsync(
                "DELETE FROM users.AccountContentTransferChanges WHERE TransferId IN (SELECT Id FROM users.AccountContentTransfers WHERE SourceUserId IN (" + ids + ") OR TargetUserId IN (" + ids + "))");
            await _db.Database.ExecuteSqlRawAsync(
                "DELETE FROM users.AccountContentTransfers WHERE SourceUserId IN (" + ids + ") OR TargetUserId IN (" + ids + ")");
        }

        foreach (var userId in _userIds)
        {
            await new AccountDeletionStore(_db).DeleteAllDataAsync(userId, $"test/xfer/{userId}/", DateTimeOffset.UtcNow);
            await foreach (var blob in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"items/{userId}/", CancellationToken.None))
            {
                await _container.DeleteBlobIfExistsAsync(blob.Name);
            }
        }

        await _db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/xfer/%'");
        await _db.DisposeAsync();
    }

    private JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>The real Azure store with test hooks: fail a copy, observe state mid-copy, or simulate the process dying.</summary>
    private sealed class HookedBlobStore(IAccountTransferBlobStore inner) : IAccountTransferBlobStore
    {
        public int Copies { get; private set; }

        public int Deletes { get; private set; }

        public int Lengths { get; private set; }

        public Func<Task>? OnLength { get; set; }

        public Func<int, Task>? BeforeCopy { get; set; }

        public Func<int, Task>? AfterCopy { get; set; }

        public async Task<long?> GetLengthAsync(string blobName, CancellationToken cancellationToken)
        {
            Lengths++;
            if (OnLength is not null)
            {
                await OnLength();
            }

            return await inner.GetLengthAsync(blobName, cancellationToken);
        }

        public async Task<BlobCopyOutcome> CopyVerifiedAsync(string source, string destination, string ownerMarker, CancellationToken cancellationToken)
        {
            var number = ++Copies;
            if (BeforeCopy is not null)
            {
                await BeforeCopy(number);
            }

            var outcome = await inner.CopyVerifiedAsync(source, destination, ownerMarker, cancellationToken);
            if (AfterCopy is not null)
            {
                await AfterCopy(number);
            }

            return outcome;
        }

        public Task<bool> DeleteIfCreatedByAsync(string blobName, string ownerMarker, CancellationToken cancellationToken)
        {
            Deletes++;
            return inner.DeleteIfCreatedByAsync(blobName, ownerMarker, cancellationToken);
        }
    }

    private HookedBlobStore NewStore() => new(new AzureAccountTransferBlobStore(_container));

    private static AccountContentTransferOptions Options() => new() { WriteDrainTimeout = TimeSpan.FromSeconds(5) };

    private AccountContentTransferService NewService(IAccountTransferBlobStore? store = null, JupleDbContext? db = null) =>
        new(db ?? _db, store ?? NewStore(), _clock, Options());

    // ---------------------------------------------------------------- data builders

    private async Task<(long Id, string Code)> NewUserAsync()
    {
        var user = new User("en-US", "UTC", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        _userIds.Add(user.Id);
        return (user.Id, user.PublicCode);
    }

    private async Task<(long Id, string Code)> NewEarlierAccountAsync()
    {
        var user = await NewUserAsync();
        _db.ExternalIdentities.Add(new ExternalIdentity(user.Id, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        return user;
    }

    private async Task<(long Id, string Code)> NewSocialAccountAsync()
    {
        var user = await NewUserAsync();
        _db.SocialIdentities.Add(new SocialIdentity(user.Id, IdentityProvider.Google, "test-" + Guid.NewGuid().ToString("N"), null, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        return user;
    }

    private async Task<long> NewCollectionAsync(long owner, string? name = null)
    {
        name ??= "Xfer " + Guid.NewGuid().ToString("N")[..10];
        var collection = await new CollectionStore(_db).CreateAsync(owner, name, name.ToLowerInvariant(), CollectionIcon.Folder, DateTimeOffset.UtcNow, null);
        _db.ChangeTracker.Clear();
        return collection.Id;
    }

    private async Task<long> NewLinkAsync(long userId, long? collectionId = null)
    {
        await Task.Delay(15);
        var saved = await new ItemStore(_db).SaveAsync(userId, "https://example.test/" + Guid.NewGuid().ToString("N"), null, DateTimeOffset.UtcNow);
        if (collectionId is { } id)
        {
            await new CollectionStore(_db).AddAsync(userId, id, saved.Entry.Id, DateTimeOffset.UtcNow);
        }

        _db.ChangeTracker.Clear();
        return saved.Entry.Id;
    }

    private async Task<(string Main, string Thumb, byte[] Bytes)> AddImageAsync(long ownerId, long itemId)
    {
        var stem = $"items/{ownerId}/{itemId}/{Guid.NewGuid():N}";
        var bytes = Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray();
        await _container.GetBlobClient(stem + ".main.webp").UploadAsync(new BinaryData(bytes), overwrite: true);
        await _container.GetBlobClient(stem + ".thumb.webp").UploadAsync(new BinaryData(bytes.Reverse().ToArray()), overwrite: true);
        _db.ItemImages.Add(new ItemImage(itemId, stem + ".main.webp", "image/webp", bytes.Length, 0, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return (stem + ".main.webp", stem + ".thumb.webp", bytes);
    }

    private async Task<long> ScalarAsync(string sql, params object[] parameters)
    {
        await using var db = NewContext();
        return await db.Database.SqlQueryRaw<long>(sql, parameters).SingleAsync();
    }

    private Task ExecAsync(string sql, params object[] parameters) => _db.Database.ExecuteSqlRawAsync(sql, parameters);

    private async Task<string> FingerprintAsync(string table, string column, long userId) =>
        (await ScalarAsync($"SELECT CAST(ISNULL(CHECKSUM_AGG(CHECKSUM(*)), 0) AS bigint) AS Value FROM {table} WHERE {column} = @p0", userId)).ToString();

    private async Task<string> IdsAsync(string select, string from, string where, params object[] parameters)
    {
        await using var db = NewContext();
        return (await db.Database.SqlQueryRaw<string>($"SELECT ISNULL(STRING_AGG(CAST({select} AS nvarchar(100)), ',') WITHIN GROUP (ORDER BY {select}), '') AS Value FROM {from} WHERE {where}", parameters).ToListAsync()).Single();
    }

    private async Task<bool> RestrictedAsync(long userId) =>
        await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.Users WHERE Id = @p0 AND UsageRestrictedAtUtc IS NOT NULL", userId) == 1;


    private async Task<bool> InProgressAsync(long userId)
    {
        await using var db = NewContext();
        return await new AccountTransferGuard(db).IsTransferInProgressAsync(userId);
    }

    private sealed class FixedIdentity : IExternalIdentityAccessor
    {
        public ExternalIdentityPrincipal GetRequired() => new(Guid.Empty, Guid.Empty);
    }

    private sealed class FixedUser(long userId) : ICurrentJupleUserAccessor
    {
        public Task<CurrentJupleUser> GetRequiredAsync(ExternalIdentityPrincipal externalIdentity, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CurrentJupleUser(userId, "UTC", UserPlan.Free));
    }

    /// <summary>Runs the real filter for a signed-in caller; returns the HTTP status it answered, or null when the request went on to the action.</summary>
    private async Task<int?> FilterAsync(long userId, string method, string path, bool authenticated = true)
    {
        await using var db = NewContext();
        var filter = new AccountTransferGuardFilter(new FixedIdentity(), new FixedUser(userId), new AccountTransferGuard(db));
        var http = new DefaultHttpContext();
        http.Request.Method = method;
        http.Request.Path = path;
        if (authenticated)
        {
            http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity("test"));
        }

        var context = new ActionExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [], new Dictionary<string, object?>(), new object());
        var reached = false;
        await filter.OnActionExecutionAsync(context, () =>
        {
            reached = true;
            return Task.FromResult(new ActionExecutedContext(context, [], new object()));
        });
        return reached ? null : (context.Result as ObjectResult)?.StatusCode;
    }

    private static readonly (string Method, string Path)[] GapPaths =
    [
        ("PUT", "/api/v1/users/me/collection-lock"), ("POST", "/api/v1/users/me/collection-lock/remove"), ("PUT", "/api/v1/users/me/profile"),
        ("POST", "/api/v1/push/devices"), ("POST", "/api/v1/support/inquiries"), ("POST", "/api/v1/billing/google/verify"),
        ("DELETE", "/api/v1/account"), ("POST", "/api/v1/items"), ("PUT", "/api/v1/collections/5/member-lock"),
    ];

    private async Task AssertWritesBlockedAsync(long userId)
    {
        foreach (var (method, path) in GapPaths)
        {
            Assert.Equal(StatusCodes.Status423Locked, await FilterAsync(userId, method, path));
        }

        // reading, signing out and the session bootstrap stay available; anonymous callers (store notifications) are not touched
        Assert.Null(await FilterAsync(userId, "GET", "/api/v1/items"));
        Assert.Null(await FilterAsync(userId, "POST", "/api/v1/auth/sign-out"));
        Assert.Null(await FilterAsync(userId, "POST", "/api/v1/users/me/bootstrap"));
        Assert.Null(await FilterAsync(userId, "POST", "/api/v1/billing/google/rtdn", authenticated: false));
    }

    private async Task<bool> BlobExistsAsync(string name) => await _container.GetBlobClient(name).ExistsAsync();

    private sealed record Seed(
        (long Id, string Code) Old, (long Id, string Code) New, (long Id, string Code) Other,
        long CollectionA, long CollectionB, long OtherCollection, long ItemWithImage, long ItemPlain, long ItemInOtherCollection,
        (string Main, string Thumb, byte[] Bytes) Image, string IconBlob);

    /// <summary>One earlier account with a bit of everything, a bystander it relates to, and an empty new account.</summary>
    private async Task<Seed> SeedRichAsync()
    {
        var old = await NewEarlierAccountAsync();
        var @new = await NewSocialAccountAsync();
        var other = await NewUserAsync();

        var a = await NewCollectionAsync(old.Id);
        var b = await NewCollectionAsync(old.Id);
        var otherCollection = await NewCollectionAsync(other.Id);
        // Sharing: the other person contributes to A; the earlier account contributes to the other person's Collection.
        _db.CollectionCollaborators.Add(new CollectionCollaborator(a, other.Id, CollectionCollaboratorRole.Contributor, old.Id, DateTimeOffset.UtcNow));
        _db.CollectionCollaborators.Add(new CollectionCollaborator(otherCollection, old.Id, CollectionCollaboratorRole.Contributor, other.Id, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();

        var itemWithImage = await NewLinkAsync(old.Id, a);
        var itemPlain = await NewLinkAsync(old.Id, b);
        var itemInOther = await NewLinkAsync(old.Id, otherCollection);
        var image = await AddImageAsync(old.Id, itemWithImage);
        var icon = $"items/{old.Id}/collections/{b}/{Guid.NewGuid():N}.webp";
        await _container.GetBlobClient(icon).UploadAsync(new BinaryData(new byte[] { 1, 2, 3, 4, 5 }), overwrite: true);
        await ExecAsync("UPDATE collections.Collections SET IconImageBlobName = @p0 WHERE Id = @p1", icon, b);

        // Comments, a reply addressed to the earlier account, hearts, a like, favorites.
        var comment = new CollectionItemComment(a, itemWithImage, old.Id, "mine", DateTimeOffset.UtcNow);
        var othersComment = new CollectionItemComment(otherCollection, itemInOther, other.Id, "theirs", DateTimeOffset.UtcNow);
        _db.CollectionItemComments.AddRange(comment, othersComment);
        await _db.SaveChangesAsync();
        await ExecAsync("UPDATE collections.CollectionItemComments SET ReplyToUserId = @p0 WHERE Id = @p1", old.Id, othersComment.Id);
        _db.CollectionItemCommentLikes.Add(new CollectionItemCommentLike(othersComment.Id, old.Id, DateTimeOffset.UtcNow));
        _db.CollectionItemReactions.Add(new CollectionItemReaction(otherCollection, itemInOther, old.Id, "heart", DateTimeOffset.UtcNow));
        _db.CollectionFavorites.Add(new CollectionFavorite(old.Id, a, DateTimeOffset.UtcNow));
        _db.CollectionFavorites.Add(new CollectionFavorite(old.Id, otherCollection, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();

        // Friends (with a note), a block, a purchase record.
        var friendship = Friendship.Request(old.Id, other.Id, DateTimeOffset.UtcNow);
        friendship.Accept(DateTimeOffset.UtcNow);
        _db.Friendships.Add(friendship);
        await _db.SaveChangesAsync();
        _db.FriendshipNotes.Add(new FriendshipNote(friendship.Id, old.Id, "a note", DateTimeOffset.UtcNow));
        var blocked = await NewUserAsync();
        _db.UserBlocks.Add(new UserBlock(old.Id, blocked.Id, DateTimeOffset.UtcNow));
        _db.Purchases.Add(new Purchase(old.Id, itemPlain, new DateOnly(2026, 1, 2), "A thing", 1200m, "KRW", null, null, null, null, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        return new Seed(old, @new, other, a, b, otherCollection, itemWithImage, itemPlain, itemInOther, image, icon);
    }

    private static string HashPassword(string password) =>
        new PasswordHasher<object>(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3, IterationCount = 1000 }))
            .HashPassword(new object(), password);

    private static bool Verifies(string hash, string password) =>
        new PasswordHasher<object>().VerifyHashedPassword(new object(), hash, password) is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;

    private async Task<TransferReport> DryThenExecuteAsync(Seed seed, AccountContentTransferService? service = null, string note = "consent confirmed by phone, operator A")
    {
        service ??= NewService();
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.Equal(TransferOutcome.DryRun, dry.Outcome);
        Assert.NotNull(dry.PlanHash);
        return await service.ExecuteAsync(seed.Old.Code, seed.New.Code, note, dry.PlanHash!);
    }

    // ---------------------------------------------------------------- the happy path

    [Fact]
    public async Task Moves_links_images_collections_and_relations_and_keeps_originals_and_identity_data()
    {
        var seed = await SeedRichAsync();
        var oldIdentityBefore = await FingerprintAsync("[identity].ExternalIdentities", "UserId", seed.Old.Id);
        var newIdentityBefore = await FingerprintAsync("[identity].SocialIdentities", "UserId", seed.New.Id);
        var otherItemsBefore = await FingerprintAsync("items.Items", "UserId", seed.Other.Id);
        var otherCollectionBefore = await FingerprintAsync("collections.Collections", "UserId", seed.Other.Id);
        var sharesBefore = await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionShares WHERE CollectionId IN (@p0, @p1)", seed.CollectionA, seed.CollectionB);

        var report = await DryThenExecuteAsync(seed);

        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        Assert.Empty(report.Aborts);

        // links and collections are the new account's now; nothing is left with the earlier one
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(2, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.Collections WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(sharesBefore, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionShares WHERE CollectionId IN (@p0, @p1)", seed.CollectionA, seed.CollectionB));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM purchases.Purchases WHERE UserId = @p0", seed.New.Id));

        // images: rows point at the new prefix, copies are byte-identical, the originals are still there
        var newMain = $"items/{seed.New.Id}/" + seed.Image.Main[$"items/{seed.Old.Id}/".Length..];
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM images.ItemImages WHERE BlobName = @p0", newMain));
        Assert.True(await BlobExistsAsync(newMain));
        Assert.True(await BlobExistsAsync(newMain.Replace(".main.webp", ".thumb.webp", StringComparison.Ordinal)));
        Assert.Equal(seed.Image.Bytes, (await _container.GetBlobClient(newMain).DownloadContentAsync()).Value.Content.ToArray());
        Assert.True(await BlobExistsAsync(seed.Image.Main));
        Assert.True(await BlobExistsAsync(seed.Image.Thumb));
        var newIcon = $"items/{seed.New.Id}/" + seed.IconBlob[$"items/{seed.Old.Id}/".Length..];
        Assert.True(await BlobExistsAsync(newIcon));
        Assert.True(await BlobExistsAsync(seed.IconBlob));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.Collections WHERE IconImageBlobName = @p0", newIcon));

        // sharing, comments, hearts, favorites
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionCollaborators WHERE CollectionId = @p0 AND UserId = @p1", seed.CollectionA, seed.Other.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionCollaborators WHERE CollectionId = @p0 AND UserId = @p1", seed.OtherCollection, seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionCollaborators WHERE CollectionId = @p0 AND UserId = @p1 AND CreatedByUserId = @p2", seed.CollectionA, seed.Other.Id, seed.New.Id));
        Assert.Equal(2, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItemComments WHERE UserId = @p0 OR ReplyToUserId = @p0", seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItemCommentLikes WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItemReactions WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(2, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionFavorites WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItems WHERE AddedByUserId = @p0", seed.New.Id));

        // friends (canonical pair), their note, the block
        Assert.Equal(1, await ScalarAsync(
            "SELECT COUNT_BIG(*) AS Value FROM users.Friendships WHERE UserLowId = @p0 AND UserHighId = @p1 AND UserLowId < UserHighId", Math.Min(seed.New.Id, seed.Other.Id), Math.Max(seed.New.Id, seed.Other.Id)));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.FriendshipNotes WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM safety.UserBlocks WHERE BlockerUserId = @p0", seed.New.Id));

        // identity data is untouched, and so is everything of the bystander that is not a reference to the earlier account
        Assert.Equal(oldIdentityBefore, await FingerprintAsync("[identity].ExternalIdentities", "UserId", seed.Old.Id));
        Assert.Equal(newIdentityBefore, await FingerprintAsync("[identity].SocialIdentities", "UserId", seed.New.Id));
        Assert.Equal(otherItemsBefore, await FingerprintAsync("items.Items", "UserId", seed.Other.Id));
        Assert.Equal(otherCollectionBefore, await FingerprintAsync("collections.Collections", "UserId", seed.Other.Id));

        // the earlier account is read-only for good; the new account is usable again; the record says what happened
        Assert.True(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE Id = @p0 AND Status = 'Completed' AND PlanHash IS NOT NULL", report.TransferId!.Value));
        Assert.True(await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransferChanges WHERE TransferId = @p0 AND Kind = 'Moved'", report.TransferId!.Value) > 20);
    }

    [Fact]
    public async Task A_dry_run_changes_nothing_and_is_repeatable()
    {
        var seed = await SeedRichAsync();
        var service = NewService();

        var first = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        var second = await service.DryRunAsync(seed.Old.Code.ToLowerInvariant(), seed.New.Code);

        Assert.Equal(TransferOutcome.DryRun, first.Outcome);
        Assert.Equal(first.PlanHash, second.PlanHash);
        Assert.Contains(first.Counts, count => count.Table == "items.Items" && count.Moved == 3);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransferChanges WHERE TransferId = 0"));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.False(await BlobExistsAsync($"items/{seed.New.Id}/" + seed.Image.Main[$"items/{seed.Old.Id}/".Length..]));
    }

    // ---------------------------------------------------------------- guards

    [Fact]
    public async Task Refuses_wrong_pairs_without_touching_anything()
    {
        var seed = await SeedRichAsync();
        var admin = await NewEarlierAccountAsync();
        _db.AdminUsers.Add(new AdminUser(admin.Id, AdminRole.Admin, null, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        var anotherSocial = await NewSocialAccountAsync();
        var service = NewService();

        Assert.Contains("sameAccount", (await service.DryRunAsync(seed.Old.Code, seed.Old.Code)).Aborts);
        Assert.Contains("sourceNotFound", (await service.DryRunAsync("ZZZZZZZZ", seed.New.Code)).Aborts);
        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.DryRunAsync(admin.Code, seed.New.Code)).Aborts);
        Assert.Contains("sourceIsNotAnEarlierAccount", (await service.DryRunAsync(seed.New.Code, anotherSocial.Code)).Aborts);
        Assert.Contains("targetIsNotASocialAccount", (await service.DryRunAsync(seed.Old.Code, seed.Other.Code)).Aborts);
        var execute = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "", "abc");
        Assert.Contains("operatorConsentNoteRequired", execute.Aborts);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0", seed.Old.Id));
    }

    [Fact]
    public async Task Execute_needs_the_hash_of_the_dry_run_and_stops_when_data_changed_since()
    {
        var seed = await SeedRichAsync();
        var service = NewService();
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);

        await NewLinkAsync(seed.Old.Id); // the person saved one more link after the dry run
        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.Equal(TransferOutcome.Aborted, report.Outcome);
        Assert.Contains("dataChangedSinceDryRun", report.Aborts);
        Assert.Equal(4, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0 AND Status = 'Failed'", seed.Old.Id));

        // the corrected plan goes through
        var fresh = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.NotEqual(dry.PlanHash, fresh.PlanHash);
        Assert.Equal(TransferOutcome.Completed, (await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", fresh.PlanHash!)).Outcome);
    }

    [Fact]
    public async Task A_wrong_hash_changes_nothing()
    {
        var seed = await SeedRichAsync();
        var report = await NewService().ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", new string('0', 64));
        Assert.Contains("dataChangedSinceDryRun", report.Aborts);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
    }

    [Fact]
    public async Task Runs_only_once_and_two_runs_at_the_same_time_cannot_both_win()
    {
        var seed = await SeedRichAsync();
        var dry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);

        await using var secondDb = NewContext();
        var results = await Task.WhenAll(
            Task.Run(() => NewService().ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!)),
            Task.Run(() => NewService(db: secondDb).ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!)));

        Assert.Equal(1, results.Count(result => result.Outcome == TransferOutcome.Completed));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));

        var again = await NewService().ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);
        Assert.Contains("transferAlreadyExists", again.Aborts);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0", seed.Old.Id));
    }

    // ---------------------------------------------------------------- the new account already has data

    [Fact]
    public async Task Never_overwrites_the_new_accounts_data_duplicates_stay_with_the_earlier_account()
    {
        var seed = await SeedRichAsync();
        // the new account hearted and favorited the same things and is already friends with the same person
        _db.CollectionItemReactions.Add(new CollectionItemReaction(seed.OtherCollection, seed.ItemInOtherCollection, seed.New.Id, "heart", DateTimeOffset.UtcNow));
        _db.CollectionFavorites.Add(new CollectionFavorite(seed.New.Id, seed.OtherCollection, DateTimeOffset.UtcNow));
        var existingFriendship = Friendship.Request(seed.New.Id, seed.Other.Id, DateTimeOffset.UtcNow);
        existingFriendship.Accept(DateTimeOffset.UtcNow);
        _db.Friendships.Add(existingFriendship);
        var ownItem = await NewLinkAsync(seed.New.Id);
        await _db.SaveChangesAsync();
        var newOwnBefore = await FingerprintAsync("items.Items", "UserId", seed.New.Id);

        var report = await DryThenExecuteAsync(seed);

        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        Assert.Contains(report.Counts, count => count.Table == "collections.CollectionItemReactions" && count.Skipped == 1 && count.Moved == 0);
        Assert.Contains(report.Counts, count => count.Table == "users.Friendships" && count.Skipped == 1);
        // the earlier account's duplicate rows are still there, still the earlier account's
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItemReactions WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItemReactions WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.Friendships WHERE UserLowId = @p0 OR UserHighId = @p0", seed.Old.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE Id = @p0 AND UserId = @p1", ownItem, seed.New.Id));
        Assert.NotEqual(newOwnBefore, await FingerprintAsync("items.Items", "UserId", seed.New.Id)); // it gained the moved links...
        Assert.Equal(4, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id)); // ...and lost nothing
    }

    [Fact]
    public async Task Stops_on_a_collection_name_the_new_account_already_uses()
    {
        var seed = await SeedRichAsync();
        var name = await ScalarNameAsync(seed.CollectionA);
        await NewCollectionAsync(seed.New.Id, name);

        var dry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);
        var report = await NewService().ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", "0000");

        Assert.Equal(TransferOutcome.Aborted, dry.Outcome);
        Assert.Contains("collectionNameConflict", dry.Aborts);
        Assert.Contains("collectionNameConflict", report.Aborts);
        Assert.Equal(2, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.Collections WHERE UserId = @p0", seed.Old.Id));
    }

    private async Task<string> ScalarNameAsync(long collectionId)
    {
        await using var db = NewContext();
        return await db.Collections.AsNoTracking().Where(collection => collection.Id == collectionId).Select(collection => collection.Name).SingleAsync();
    }

    [Fact]
    public async Task Stops_when_the_new_account_is_a_member_of_a_collection_being_handed_over()
    {
        var seed = await SeedRichAsync();
        _db.CollectionCollaborators.Add(new CollectionCollaborator(seed.CollectionA, seed.New.Id, CollectionCollaboratorRole.Viewer, seed.Old.Id, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();

        var dry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);

        Assert.Contains("newAccountParticipatesInEarlierCollections", dry.Aborts);
    }

    // ---------------------------------------------------------------- locked collections

    [Fact]
    public async Task A_locked_collection_keeps_its_lock_and_the_same_password_opens_it()
    {
        var seed = await SeedRichAsync();
        var hash = HashPassword(Password);
        _db.UserCollectionLockSettings.Add(new UserCollectionLockSettings(seed.Old.Id, hash, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        await ExecAsync("UPDATE collections.Collections SET IsLocked = 1, LockVersion = 3 WHERE Id = @p0", seed.CollectionA);

        var report = await DryThenExecuteAsync(seed);

        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        await using var db = NewContext();
        var settings = await db.UserCollectionLockSettings.AsNoTracking().SingleAsync(row => row.UserId == seed.New.Id);
        Assert.Equal(hash, settings.PasswordHash);
        Assert.True(Verifies(settings.PasswordHash, Password));
        Assert.False(Verifies(settings.PasswordHash, "wrong"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.UserCollectionLockSettings WHERE UserId = @p0", seed.Old.Id));
        var collection = await db.Collections.AsNoTracking().SingleAsync(row => row.Id == seed.CollectionA);
        Assert.True(collection.IsLocked);
        Assert.Equal(3, collection.LockVersion);
        Assert.Equal(seed.New.Id, collection.UserId);
    }

    [Fact]
    public async Task Changing_the_lock_password_after_the_dry_run_stops_the_execute()
    {
        var seed = await SeedRichAsync();
        _db.UserCollectionLockSettings.Add(new UserCollectionLockSettings(seed.Old.Id, HashPassword(Password), DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        var service = NewService();
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);

        await ExecAsync("UPDATE collections.UserCollectionLockSettings SET PasswordHash = @p0 WHERE UserId = @p1", HashPassword("changed meanwhile"), seed.Old.Id);
        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.Contains("dataChangedSinceDryRun", report.Aborts);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.UserCollectionLockSettings WHERE UserId = @p0", seed.Old.Id));
    }

    [Fact]
    public async Task Stops_when_the_new_account_has_a_different_lock_password_and_something_is_locked()
    {
        var seed = await SeedRichAsync();
        _db.UserCollectionLockSettings.Add(new UserCollectionLockSettings(seed.Old.Id, HashPassword(Password), DateTimeOffset.UtcNow));
        _db.UserCollectionLockSettings.Add(new UserCollectionLockSettings(seed.New.Id, HashPassword("another"), DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        await ExecAsync("UPDATE collections.Collections SET IsLocked = 1 WHERE Id = @p0", seed.CollectionA);

        var dry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);

        Assert.Contains("lockPasswordConflict", dry.Aborts);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.Collections WHERE Id = @p0 AND IsLocked = 1 AND UserId = @p1", seed.CollectionA, seed.Old.Id));
    }

    [Fact]
    public async Task A_locked_collection_with_only_its_own_legacy_hash_cannot_move_under_a_different_owner_password()
    {
        var seed = await SeedRichAsync();
        _db.UserCollectionLockSettings.Add(new UserCollectionLockSettings(seed.New.Id, HashPassword("another"), DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        await ExecAsync("UPDATE collections.Collections SET IsLocked = 1, LockPasswordHash = @p1 WHERE Id = @p0", seed.CollectionA, HashPassword(Password));

        var dry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);

        Assert.Contains("lockPasswordConflict", dry.Aborts);
    }

    // ---------------------------------------------------------------- failures

    [Fact]
    public async Task A_failed_image_copy_changes_no_row_and_removes_only_the_copies_this_run_made()
    {
        var seed = await SeedRichAsync();
        var store = NewStore();
        var newMain = $"items/{seed.New.Id}/" + seed.Image.Main[$"items/{seed.Old.Id}/".Length..];
        store.BeforeCopy = number => number == 3 ? throw new InvalidOperationException("storage down") : Task.CompletedTask;
        var service = NewService(store);
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);

        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.Equal(TransferOutcome.Failed, report.Outcome);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM images.ItemImages WHERE BlobName = @p0", seed.Image.Main));
        Assert.False(await BlobExistsAsync(newMain));
        await foreach (var blob in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"items/{seed.New.Id}/", CancellationToken.None))
        {
            Assert.Fail("a copy made by the failed run was left behind: " + blob.Name);
        }

        Assert.True(await BlobExistsAsync(seed.Image.Main)); // originals untouched
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0 AND Status = 'Failed'", seed.Old.Id));

        // and it can simply be run again
        store.BeforeCopy = null;
        var retry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.Equal(TransferOutcome.Completed, (await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", retry.PlanHash!)).Outcome);
    }

    [Fact]
    public async Task A_sql_failure_in_the_transaction_rolls_everything_back()
    {
        var seed = await SeedRichAsync();
        // someone else's image row already uses the name the copy would get: the rename hits the unique index inside the transaction
        var collidingName = $"items/{seed.New.Id}/" + seed.Image.Main[$"items/{seed.Old.Id}/".Length..];
        var othersItem = await NewLinkAsync(seed.Other.Id);
        _db.ItemImages.Add(new ItemImage(othersItem, collidingName, "image/webp", 1, 0, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        var service = NewService();
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.Equal(TransferOutcome.Failed, dry.Outcome); // the dry run is the same transaction, so it meets the same error and reports it

        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", new string('a', 64));

        Assert.Equal(TransferOutcome.Failed, report.Outcome);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(2, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.Collections WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransferChanges c JOIN users.AccountContentTransfers t ON t.Id = c.TransferId WHERE t.SourceUserId = @p0 AND c.Kind IN ('Moved', 'Skipped')", seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
    }

    [Fact]
    public async Task A_process_that_dies_mid_transfer_is_recovered_without_touching_data()
    {
        var seed = await SeedRichAsync();
        var store = NewStore();
        store.AfterCopy = number => number == 2 ? throw new OperationCanceledException("process killed") : Task.CompletedTask;
        var service = NewService(store);
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!));

        // what a crash leaves: a Running record (the write guard for both accounts), two copies, no data change, no general restriction
        Assert.True(await InProgressAsync(seed.Old.Id));
        Assert.True(await InProgressAsync(seed.New.Id));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        var transferId = await ScalarAsync("SELECT Id AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0 AND Status = 'Running'", seed.Old.Id);

        // a live transfer is never taken over; a retry meanwhile is refused
        Assert.Contains("transferStillRunning", (await NewService().RecoverAsync(transferId)).Aborts);
        Assert.Contains("transferAlreadyExists", (await NewService().DryRunAsync(seed.Old.Code, seed.New.Code)).Aborts);

        _clock.Now = _clock.Now.AddHours(1); // the lease runs out
        var recovered = await NewService().RecoverAsync(transferId);

        Assert.Equal(TransferOutcome.Recovered, recovered.Outcome);
        Assert.False(await InProgressAsync(seed.Old.Id));
        Assert.False(await InProgressAsync(seed.New.Id));
        Assert.Null(await FilterAsync(seed.Old.Id, "PUT", "/api/v1/users/me/collection-lock"));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE Id = @p0 AND Status = 'Failed'", transferId));
        await foreach (var blob in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"items/{seed.New.Id}/", CancellationToken.None))
        {
            Assert.Fail("a copy was left behind: " + blob.Name);
        }

        var retry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.Equal(TransferOutcome.Completed, (await NewService().ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", retry.PlanHash!)).Outcome);
    }

    [Fact]
    public async Task Both_accounts_are_write_blocked_for_the_whole_run_including_the_paths_the_general_restriction_allows()
    {
        var seed = await SeedRichAsync();
        var bystander = await NewUserAsync();
        var store = NewStore();
        var checks = 0;
        store.BeforeCopy = async _ =>
        {
            checks++;
            Assert.True(await InProgressAsync(seed.Old.Id) && await InProgressAsync(seed.New.Id));
            await AssertWritesBlockedAsync(seed.Old.Id);
            await AssertWritesBlockedAsync(seed.New.Id);
            // nobody else is affected
            Assert.Null(await FilterAsync(bystander.Id, "PUT", "/api/v1/users/me/collection-lock"));
            Assert.Null(await FilterAsync(seed.Other.Id, "DELETE", "/api/v1/account"));
        };
        var service = NewService(store);
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0 AND Status = 'Running'", seed.Old.Id));

        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        Assert.True(checks > 0);
        // finished: the guard is gone, the NEW account works again, the earlier one stays restricted
        Assert.False(await InProgressAsync(seed.Old.Id));
        Assert.False(await InProgressAsync(seed.New.Id));
        Assert.Null(await FilterAsync(seed.New.Id, "PUT", "/api/v1/users/me/collection-lock"));
        Assert.Null(await FilterAsync(seed.New.Id, "DELETE", "/api/v1/account"));
        Assert.True(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
    }

    [Fact]
    public async Task A_write_that_slipped_in_during_the_run_is_caught_and_nothing_moves()
    {
        var seed = await SeedRichAsync();
        var store = NewStore();
        await using var serviceDb = NewContext();
        var service = NewService(store, serviceDb);
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        // a request that was already past the guard when the run started: a new link of the earlier account
        store.AfterCopy = async number =>
        {
            if (number == 1)
            {
                await NewLinkAsync(seed.Old.Id);
            }
        };

        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.True(store.Copies > 0);
        Assert.NotEqual(TransferOutcome.Completed, report.Outcome);
        Assert.Equal(4, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        Assert.False(await InProgressAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.Old.Id));
    }

    [Fact]
    public async Task An_account_deleted_during_the_run_stops_the_transfer_before_any_row_moves()
    {
        var seed = await SeedRichAsync();
        var store = NewStore();
        var service = NewService(store);
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        store.AfterCopy = async number =>
        {
            if (number == 1)
            {
                // a deletion that won the race (the HTTP and admin paths refuse it; this is the provider-initiated path, which must not be blocked)
                await using var db = NewContext();
                await new AccountDeletionStore(db).DeleteAllDataAsync(seed.New.Id, $"test/xfer/{seed.New.Id}/", DateTimeOffset.UtcNow);
            }
        };

        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.NotEqual(TransferOutcome.Completed, report.Outcome);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0 AND Status IN ('Running','Completed')", seed.Old.Id));
    }

    [Fact]
    public async Task A_dry_run_creates_and_deletes_no_blob_and_leaves_nothing_behind_even_when_it_dies()
    {
        var seed = await SeedRichAsync();
        var store = NewStore();
        var listedBefore = new List<string>();
        await foreach (var blob in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, "items/", CancellationToken.None))
        {
            listedBefore.Add(blob.Name);
        }

        var report = await NewService(store).DryRunAsync(seed.Old.Code, seed.New.Code);

        Assert.Equal(TransferOutcome.DryRun, report.Outcome);
        Assert.Equal(0, store.Copies);
        Assert.Equal(0, store.Deletes);
        Assert.True(store.Lengths > 0); // only HEAD requests
        var listedAfter = new List<string>();
        await foreach (var blob in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, "items/", CancellationToken.None))
        {
            listedAfter.Add(blob.Name);
        }

        Assert.Equal(listedBefore.Order(), listedAfter.Order());
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0", seed.Old.Id));
        Assert.False(await InProgressAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.Old.Id));

        // a dry run killed in the middle (after its transaction took locks) leaves the same nothing
        var killing = NewStore();
        killing.OnLength = () => throw new OperationCanceledException("process killed");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewService(killing).DryRunAsync(seed.Old.Code, seed.New.Code));
        Assert.Equal(0, killing.Copies + killing.Deletes);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransferChanges c WHERE NOT EXISTS (SELECT 1 FROM users.AccountContentTransfers t WHERE t.Id = c.TransferId) AND c.TransferId <> 0"));
        Assert.False(await InProgressAsync(seed.Old.Id));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        // and the account can still be planned and moved afterwards
        Assert.Equal(TransferOutcome.DryRun, (await NewService().DryRunAsync(seed.Old.Code, seed.New.Code)).Outcome);
    }

    [Fact]
    public async Task Verify_reports_whether_a_rollback_is_possible_and_rollback_is_refused_once_it_is_not()
    {
        var seed = await SeedRichAsync();
        var report = await DryThenExecuteAsync(seed);
        var transferId = report.TransferId!.Value;

        var inspected = await NewService().InspectAsync(transferId);
        Assert.Contains(inspected.Notes, note => note.Contains("rollbackPossible:yes", StringComparison.Ordinal));
        Assert.Empty(inspected.Aborts);

        // the earlier account's image originals are cleaned up: the copies stay, but the rows could not be pointed back
        await foreach (var blob in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"items/{seed.Old.Id}/", CancellationToken.None))
        {
            await _container.DeleteBlobIfExistsAsync(blob.Name);
        }

        Assert.Contains("earlierImagesNoLongerExist", (await NewService().InspectAsync(transferId)).Aborts);
        Assert.Contains("earlierImagesNoLongerExist", (await NewService().RollbackAsync(transferId, "operator A")).Aborts);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE Id = @p0 AND Status = 'Completed'", transferId));
    }

    [Fact]
    public async Task Rollback_is_refused_after_the_earlier_account_was_deleted()
    {
        var seed = await SeedRichAsync();
        var report = await DryThenExecuteAsync(seed);

        await new AccountDeletionStore(_db).DeleteAllDataAsync(seed.Old.Id, $"test/xfer/{seed.Old.Id}/", DateTimeOffset.UtcNow);
        _db.ChangeTracker.Clear();

        var inspected = await NewService().InspectAsync(report.TransferId!.Value);
        Assert.Contains("earlierOrNewAccountDeleted", inspected.Aborts);
        Assert.Contains("earlierOrNewAccountDeleted", (await NewService().RollbackAsync(report.TransferId!.Value, "operator A")).Aborts);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
    }

    // ---------------------------------------------------------------- after the transfer

    [Fact]
    public async Task Deleting_the_earlier_account_and_cleaning_its_images_leaves_the_new_accounts_images()
    {
        var seed = await SeedRichAsync();
        var report = await DryThenExecuteAsync(seed);
        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        var newMain = $"items/{seed.New.Id}/" + seed.Image.Main[$"items/{seed.Old.Id}/".Length..];

        await new AccountDeletionStore(_db).DeleteAllDataAsync(seed.Old.Id, $"items/{seed.Old.Id}/", DateTimeOffset.UtcNow);
        var imageStore = new ItemImageStore(_db, TestBlobContainerClientFactory.Service, _container, TestBlobContainerClientFactory.CreateUserDelegationKeyCache(), NullLogger<ItemImageStore>.Instance);
        Assert.True(await imageStore.DeleteBlobsByPrefixAsync($"items/{seed.Old.Id}/"));

        Assert.False(await BlobExistsAsync(seed.Image.Main));
        Assert.True(await BlobExistsAsync(newMain));
        Assert.True(await BlobExistsAsync(newMain.Replace(".main.webp", ".thumb.webp", StringComparison.Ordinal)));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM images.ItemImages WHERE BlobName = @p0", newMain));
        Assert.Equal(2, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.Collections WHERE UserId = @p0", seed.New.Id));
        // the record of the transfer outlives the deleted account
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE Id = @p0 AND Status = 'Completed'", report.TransferId!.Value));
    }

    [Fact]
    public async Task One_transfer_can_be_rolled_back_from_its_own_record_but_not_over_later_changes()
    {
        var seed = await SeedRichAsync();
        var oldItems = await IdsAsync("Id", "items.Items", "UserId = @p0", seed.Old.Id);
        var oldCollections = await IdsAsync("Id", "collections.Collections", "UserId = @p0", seed.Old.Id);
        var oldFriendships = await IdsAsync("CONCAT(Id, ':', UserLowId, ':', UserHighId, ':', RequestedByUserId)", "users.Friendships", "UserLowId = @p0 OR UserHighId = @p0", seed.Old.Id);
        var oldMemberships = await IdsAsync("Id", "collections.CollectionCollaborators", "UserId = @p0 OR CreatedByUserId = @p0", seed.Old.Id);
        var report = await DryThenExecuteAsync(seed);
        Assert.Equal(TransferOutcome.Completed, report.Outcome);

        // a later change by the person blocks the rollback and changes nothing
        var movedItem = await ScalarAsync("SELECT TOP 1 RowId AS Value FROM users.AccountContentTransferChanges WHERE TransferId = @p0 AND TableName = 'items.Items'", report.TransferId!.Value);
        await ExecAsync("UPDATE items.Items SET UserId = @p0 WHERE Id = @p1", seed.Other.Id, movedItem);
        var blocked = await NewService().RollbackAsync(report.TransferId!.Value, "operator A");
        Assert.Contains("rollbackBlockedByLaterChanges", blocked.Aborts);
        Assert.Equal(3 - 1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        await ExecAsync("UPDATE items.Items SET UserId = @p0 WHERE Id = @p1", seed.New.Id, movedItem);

        var rolledBack = await NewService().RollbackAsync(report.TransferId!.Value, "operator A");

        Assert.Equal(TransferOutcome.RolledBack, rolledBack.Outcome);
        Assert.Equal(oldItems, await IdsAsync("Id", "items.Items", "UserId = @p0", seed.Old.Id));
        Assert.Equal(oldCollections, await IdsAsync("Id", "collections.Collections", "UserId = @p0", seed.Old.Id));
        Assert.Equal(oldFriendships, await IdsAsync("CONCAT(Id, ':', UserLowId, ':', UserHighId, ':', RequestedByUserId)", "users.Friendships", "UserLowId = @p0 OR UserHighId = @p0", seed.Old.Id));
        Assert.Equal(oldMemberships, await IdsAsync("Id", "collections.CollectionCollaborators", "UserId = @p0 OR CreatedByUserId = @p0", seed.Old.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM images.ItemImages WHERE BlobName = @p0", seed.Image.Main));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE Id = @p0 AND Status = 'RolledBack'", report.TransferId!.Value));

        // the rolled back pair can be planned again
        Assert.Equal(TransferOutcome.DryRun, (await NewService().DryRunAsync(seed.Old.Code, seed.New.Code)).Outcome);
    }

    [Fact]
    public async Task Other_members_data_is_left_alone()
    {
        var seed = await SeedRichAsync();
        var bystander = await NewUserAsync();
        var bystanderCollection = await NewCollectionAsync(bystander.Id);
        var bystanderItem = await NewLinkAsync(bystander.Id, bystanderCollection);
        await AddImageAsync(bystander.Id, bystanderItem);
        var items = await FingerprintAsync("items.Items", "UserId", bystander.Id);
        var collections = await FingerprintAsync("collections.Collections", "UserId", bystander.Id);
        var images = await ScalarAsync("SELECT CAST(ISNULL(CHECKSUM_AGG(CHECKSUM(*)), 0) AS bigint) AS Value FROM images.ItemImages WHERE ItemId = @p0", bystanderItem);
        var members = await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItems WHERE CollectionId = @p0", bystanderCollection);

        var report = await DryThenExecuteAsync(seed);

        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        Assert.Equal(items, await FingerprintAsync("items.Items", "UserId", bystander.Id));
        Assert.Equal(collections, await FingerprintAsync("collections.Collections", "UserId", bystander.Id));
        Assert.Equal(images, await ScalarAsync("SELECT CAST(ISNULL(CHECKSUM_AGG(CHECKSUM(*)), 0) AS bigint) AS Value FROM images.ItemImages WHERE ItemId = @p0", bystanderItem));
        Assert.Equal(members, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItems WHERE CollectionId = @p0", bystanderCollection));
        Assert.False(await RestrictedAsync(bystander.Id));
        Assert.False(await RestrictedAsync(seed.Other.Id));
    }

    [Fact]
    public async Task A_missing_source_thumbnail_is_reported_and_does_not_stop_the_transfer()
    {
        var seed = await SeedRichAsync();
        await _container.DeleteBlobIfExistsAsync(seed.Image.Thumb);

        var dry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);
        var report = await NewService().ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.Contains("sourceBlobMissing", dry.Warnings);
        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        var newMain = $"items/{seed.New.Id}/" + seed.Image.Main[$"items/{seed.Old.Id}/".Length..];
        Assert.True(await BlobExistsAsync(newMain));
        Assert.False(await BlobExistsAsync(newMain.Replace(".main.webp", ".thumb.webp", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_blob_copy_is_verified_idempotent_and_never_overwrites_different_content()
    {
        var store = new AzureAccountTransferBlobStore(_container);
        var stem = $"items/{Guid.NewGuid():N}/xfer";
        var source = stem + "/a.main.webp";
        var destination = stem + "/b.main.webp";
        var bytes = new byte[] { 9, 8, 7, 6 };
        await _container.GetBlobClient(source).UploadAsync(new BinaryData(bytes), overwrite: true);

        var first = await store.CopyVerifiedAsync(source, destination, "1-1", CancellationToken.None);
        var second = await store.CopyVerifiedAsync(source, destination, "2-1", CancellationToken.None);
        var retried = await store.CopyVerifiedAsync(source, destination, "1-1", CancellationToken.None);

        Assert.True(first.CreatedNew);
        Assert.False(second.CreatedNew);
        Assert.True(retried.CreatedNew); // an upload that had already succeeded is still recognised as ours
        Assert.False(await store.DeleteIfCreatedByAsync(destination, "2-1", CancellationToken.None));
        Assert.False(await store.DeleteIfCreatedByAsync(source, "1-1", CancellationToken.None)); // no marker: never deletable
        Assert.False(await store.DeleteIfCreatedByAsync(stem + "/missing", "1-1", CancellationToken.None));
        Assert.Equal(bytes.Length, first.Length);
        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal(bytes.Length, await store.GetLengthAsync(destination, CancellationToken.None));

        await _container.GetBlobClient(destination).UploadAsync(new BinaryData(new byte[] { 1 }), overwrite: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.CopyVerifiedAsync(source, destination, "3-1", CancellationToken.None));
        Assert.Equal(1, await store.GetLengthAsync(destination, CancellationToken.None)); // the different content was left as it was
        Assert.Equal(bytes.Length, await store.GetLengthAsync(source, CancellationToken.None));
        Assert.Null(await store.GetLengthAsync(stem + "/missing", CancellationToken.None));

        await _container.DeleteBlobIfExistsAsync(source);
        await _container.DeleteBlobIfExistsAsync(destination);
    }

    // ---------------------------------------------------------------- rollback never splits content changed after the transfer

    private async Task<byte[]> BytesAsync(string name) => (await _container.GetBlobClient(name).DownloadContentAsync()).Value.Content.ToArray();

    private static string Moved(Seed seed, string name) => $"items/{seed.New.Id}/" + name[$"items/{seed.Old.Id}/".Length..];

    private async Task<List<string>> BlobNamesAsync(long userId)
    {
        var names = new List<string>();
        await foreach (var blob in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"items/{userId}/", CancellationToken.None))
        {
            names.Add(blob.Name);
        }

        return names.Order(StringComparer.Ordinal).ToList();
    }

    [Theory]
    [InlineData("imageAdded", "images.ItemImages")]
    [InlineData("imageModified", "images.ItemImages")]
    [InlineData("imageDeleted", "images.ItemImages")]
    [InlineData("linkAddedToMovedCollection", "collections.CollectionItems")]
    [InlineData("linkRemovedFromMovedCollection", "collections.CollectionItems")]
    [InlineData("movedLinkAddedToNewCollection", "collections.CollectionItems")]
    [InlineData("linkEdited", "items.Items")]
    [InlineData("commentAdded", "collections.CollectionItemComments")]
    [InlineData("purchaseAdded", "purchases.Purchases")]
    public async Task Rollback_is_refused_when_the_handed_over_content_changed_afterwards(string change, string table)
    {
        var seed = await SeedRichAsync();
        var report = await DryThenExecuteAsync(seed);
        Assert.Equal(TransferOutcome.Completed, report.Outcome);
        var transferId = report.TransferId!.Value;

        switch (change)
        {
            case "imageAdded":
                await AddImageAsync(seed.New.Id, seed.ItemPlain);
                break;
            case "imageModified":
                await ExecAsync("UPDATE images.ItemImages SET SortOrder = SortOrder + 1 WHERE ItemId = @p0", seed.ItemWithImage);
                break;
            case "imageDeleted":
                await ExecAsync("DELETE FROM images.ItemImages WHERE ItemId = @p0", seed.ItemWithImage);
                break;
            case "linkAddedToMovedCollection":
                await NewLinkAsync(seed.New.Id, seed.CollectionA);
                break;
            case "linkRemovedFromMovedCollection":
                await ExecAsync("DELETE FROM collections.CollectionItems WHERE CollectionId = @p0", seed.CollectionA);
                break;
            case "movedLinkAddedToNewCollection":
                var own = await NewCollectionAsync(seed.New.Id);
                await new CollectionStore(_db).AddAsync(seed.New.Id, own, seed.ItemPlain, DateTimeOffset.UtcNow);
                _db.ChangeTracker.Clear();
                break;
            case "linkEdited":
                await ExecAsync("UPDATE items.Items SET Title = N'changed afterwards' WHERE Id = @p0", seed.ItemPlain);
                break;
            case "commentAdded":
                _db.CollectionItemComments.Add(new CollectionItemComment(seed.CollectionA, seed.ItemWithImage, seed.New.Id, "later", DateTimeOffset.UtcNow));
                await _db.SaveChangesAsync();
                _db.ChangeTracker.Clear();
                break;
            case "purchaseAdded":
                _db.Purchases.Add(new Purchase(seed.New.Id, seed.ItemPlain, new DateOnly(2026, 2, 3), "Later", 10m, "USD", null, null, null, null, DateTimeOffset.UtcNow));
                await _db.SaveChangesAsync();
                _db.ChangeTracker.Clear();
                break;
        }

        var itemsBefore = await IdsAsync("Id", "items.Items", "UserId = @p0", seed.New.Id);
        var blobsBefore = await BlobNamesAsync(seed.New.Id);

        var inspected = await NewService().InspectAsync(transferId);
        Assert.Contains("rollbackPossible:no", inspected.Notes);
        var rollback = await NewService().RollbackAsync(transferId, "operator A");

        Assert.Equal(TransferOutcome.Aborted, rollback.Outcome);
        Assert.Contains("rollbackBlockedByLaterChanges", rollback.Aborts);
        Assert.Contains("contentChangedSinceTransfer:" + table, rollback.Warnings);
        // nothing moved back, nothing of the new account was touched or deleted
        Assert.Equal(itemsBefore, await IdsAsync("Id", "items.Items", "UserId = @p0", seed.New.Id));
        Assert.Equal(blobsBefore, await BlobNamesAsync(seed.New.Id));
        Assert.True(await RestrictedAsync(seed.Old.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE Id = @p0 AND Status = 'Completed'", transferId));
    }

    [Fact]
    public async Task Opening_links_or_saving_something_unrelated_does_not_block_a_rollback()
    {
        var seed = await SeedRichAsync();
        var report = await DryThenExecuteAsync(seed);
        var unrelated = await NewLinkAsync(seed.New.Id);
        await new RecentlyOpenedItemStore(_db).RecordOpenAsync(seed.New.Id, seed.ItemPlain, DateTimeOffset.UtcNow);
        _db.ChangeTracker.Clear();

        var rollback = await NewService().RollbackAsync(report.TransferId!.Value, "operator A");

        Assert.Equal(TransferOutcome.RolledBack, rollback.Outcome);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE Id = @p0 AND UserId = @p1", unrelated, seed.New.Id));
    }

    [Fact]
    public async Task A_transfer_without_a_content_record_cannot_be_rolled_back()
    {
        var seed = await SeedRichAsync();
        var report = await DryThenExecuteAsync(seed);
        await ExecAsync("DELETE FROM users.AccountContentTransferChanges WHERE TransferId = @p0 AND Kind = 'State'", report.TransferId!.Value);

        var rollback = await NewService().RollbackAsync(report.TransferId!.Value, "operator A");

        Assert.Contains("rollbackBlockedNoContentRecord", rollback.Aborts);
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
    }

    // ---------------------------------------------------------------- a missing original stops the transfer

    private async Task AssertNothingMovedAsync(Seed seed)
    {
        Assert.Equal(3, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.Old.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM items.Items WHERE UserId = @p0", seed.New.Id));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0 AND Status IN ('Running','Completed')", seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.Old.Id));
        Assert.False(await RestrictedAsync(seed.New.Id));
        Assert.Empty(await BlobNamesAsync(seed.New.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_missing_original_image_stops_both_the_dry_run_and_the_execute(bool icon)
    {
        var seed = await SeedRichAsync();
        await _container.DeleteBlobIfExistsAsync(icon ? seed.IconBlob : seed.Image.Main);
        var expected = icon ? "missingCollectionIcon:" + seed.CollectionB : "missingItemImage:";

        var dry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);
        var store = NewStore();
        var execute = await NewService(store).ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", new string('0', 64));

        foreach (var report in new[] { dry, execute })
        {
            Assert.Equal(TransferOutcome.Aborted, report.Outcome);
            Assert.Equal("sourceImageMissing", report.Aborts[0]);
            Assert.Contains(report.Aborts, code => code.StartsWith(expected, StringComparison.Ordinal));
        }

        Assert.Equal(0, store.Copies);
        await AssertNothingMovedAsync(seed);
    }

    [Fact]
    public async Task An_original_that_vanishes_after_the_dry_run_stops_the_execute()
    {
        var seed = await SeedRichAsync();
        var service = NewService();
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.Equal(TransferOutcome.DryRun, dry.Outcome);

        await _container.DeleteBlobIfExistsAsync(seed.Image.Main);
        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.Equal(TransferOutcome.Aborted, report.Outcome);
        Assert.Contains("sourceImageMissing", report.Aborts);
        await AssertNothingMovedAsync(seed);
    }

    // ---------------------------------------------------------------- blobs this run did not create are never deleted or overwritten

    [Fact]
    public async Task A_different_file_at_a_destination_is_kept_and_only_this_runs_copies_are_removed()
    {
        var seed = await SeedRichAsync();
        var store = NewStore();
        var service = NewService(store);
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);
        var foreign = Moved(seed, seed.Image.Main);
        await _container.GetBlobClient(foreign).UploadAsync(new BinaryData(new byte[] { 42 }), overwrite: true);

        var report = await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!);

        Assert.Equal(TransferOutcome.Failed, report.Outcome);
        Assert.Equal(new[] { foreign }, await BlobNamesAsync(seed.New.Id));
        Assert.Equal(new byte[] { 42 }, await BytesAsync(foreign));
        Assert.Equal(seed.Image.Bytes, await BytesAsync(seed.Image.Main));

        // recover applies the same rule
        var transferId = await ScalarAsync("SELECT Id AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0", seed.Old.Id);
        Assert.Equal(TransferOutcome.Recovered, (await NewService().RecoverAsync(transferId)).Outcome);
        Assert.Equal(new byte[] { 42 }, await BytesAsync(foreign));
    }

    [Theory]
    [InlineData(false)] // a failure later in the run: cleaned up at once
    [InlineData(true)] // the process dies right after touching it: cleaned up by recover
    public async Task An_identical_file_that_was_already_there_is_reused_and_survives_a_failed_run(bool processDies)
    {
        var seed = await SeedRichAsync();
        var existing = Moved(seed, seed.Image.Main);
        await _container.GetBlobClient(existing).UploadAsync(new BinaryData(seed.Image.Bytes), overwrite: true);
        var store = NewStore();
        // originals are copied in name order: fail only after the pre-placed one has been dealt with (and at least two more copies exist)
        var all = await BlobNamesAsync(seed.Old.Id);
        var failAt = Math.Max(all.IndexOf(seed.Image.Main) + 1, 3);
        store.AfterCopy = number => number == failAt
            ? throw (processDies ? new OperationCanceledException("process killed") : new InvalidOperationException("storage down"))
            : Task.CompletedTask;
        var service = NewService(store);
        var dry = await service.DryRunAsync(seed.Old.Code, seed.New.Code);

        if (processDies)
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!));
            var transferId = await ScalarAsync("SELECT Id AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0 AND Status = 'Running'", seed.Old.Id);
            _clock.Now = _clock.Now.AddHours(1);
            Assert.Equal(TransferOutcome.Recovered, (await NewService().RecoverAsync(transferId)).Outcome);
        }
        else
        {
            Assert.Equal(TransferOutcome.Failed, (await service.ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", dry.PlanHash!)).Outcome);
        }

        Assert.Equal(new[] { existing }, await BlobNamesAsync(seed.New.Id));
        Assert.Equal(seed.Image.Bytes, await BytesAsync(existing));

        // and the next run reuses it and completes
        var retry = await NewService().DryRunAsync(seed.Old.Code, seed.New.Code);
        Assert.Equal(TransferOutcome.Completed, (await NewService().ExecuteAsync(seed.Old.Code, seed.New.Code, "consent", retry.PlanHash!)).Outcome);
    }

    [Fact]
    public async Task Execute_rollback_and_run_again_leaves_sign_in_purchase_and_trial_data_alone()
    {
        var seed = await SeedRichAsync();
        await ExecAsync("UPDATE users.Users SET MembershipTrialStartedAtUtc = SYSDATETIMEOFFSET(), MembershipTrialEndsAtUtc = DATEADD(day, 30, SYSDATETIMEOFFSET()) WHERE Id = @p0", seed.Old.Id);
        _db.GoogleAccountLinks.Add(new GoogleAccountLink(seed.Old.Id, Guid.NewGuid().ToString("N") + "abcdefghijk", DateTimeOffset.UtcNow));
        _db.StorePurchases.Add(new StorePurchase(seed.Old.Id, StoreSource.GooglePlay, "synthetic.product", Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray(), new byte[] { 1, 2, 3 }, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        async Task<string> Protected() => string.Join(";",
            await FingerprintAsync("[identity].ExternalIdentities", "UserId", seed.Old.Id),
            await FingerprintAsync("[identity].SocialIdentities", "UserId", seed.New.Id),
            await FingerprintAsync("billing.StorePurchases", "UserId", seed.Old.Id),
            await FingerprintAsync("billing.GoogleAccountLinks", "UserId", seed.Old.Id),
            await IdsAsync("CONCAT(Id, ':', [Plan], ':', MembershipTrialStartedAtUtc, ':', MembershipTrialEndsAtUtc)", "users.Users", "Id IN (@p0, @p1)", seed.Old.Id, seed.New.Id));
        var before = await Protected();

        var first = await DryThenExecuteAsync(seed);
        Assert.Equal(TransferOutcome.RolledBack, (await NewService().RollbackAsync(first.TransferId!.Value, "operator A")).Outcome);
        var again = await DryThenExecuteAsync(seed);

        Assert.Equal(TransferOutcome.Completed, again.Outcome);
        Assert.Equal("rollbackPossible:yes", (await NewService().InspectAsync(again.TransferId!.Value)).Notes[0]);
        Assert.Equal(before, await Protected());
    }
}
