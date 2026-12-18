using System.Security.Cryptography;
using Juple.Application.Billing;
using Juple.Application.Identity;
using Juple.Application.Images.BlobCleanup;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Admin;
using Juple.Domain.Billing;
using Juple.Domain.Retention;
using Juple.Domain.Support;
using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure;
using Juple.Infrastructure.Collections;
using Juple.Infrastructure.Items;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Users.DeleteAccount;
using Juple.IntegrationTests.TestSupport;
using Juple.Domain.Collections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Juple.IntegrationTests.Users;

/// <summary>The operator's cleanup of named abandoned accounts against the real schema (never PROD data).</summary>
public sealed class OperatorAccountDeletionCommandTests : IAsyncLifetime
{
    private static readonly Guid CustomerTenant = Guid.NewGuid();

    private readonly SilentEntraDirectory _directory = new() { Email = "ghost@example.test" };
    private readonly List<long> _userIds = [];
    private ServiceProvider _services = null!;
    private JupleDbContext _db = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["BlobStorage:ContainerName"] = TestBlobContainerClientFactory.Create().Name,
                ["Authentication:EntraExternalId:TenantId"] = CustomerTenant.ToString() })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddInfrastructure(configuration);
        services.AddSingleton(TimeProvider.System);
        var billing = new BillingOptions { TrialIdentityHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };
        services.AddSingleton(billing);
        services.AddSingleton(new JupleAuthOptions());
        services.AddSingleton(new EntraAccountDeletionOptions { Enabled = true, TenantId = CustomerTenant, ClientId = "test", ClientSecret = "test" });
        services.AddSingleton<IEntraIdentityDirectory>(_directory);
        services.AddScoped<ITrialIdentityHasher, TrialIdentityHasher>();
        services.AddScoped<IEntitlementService, EntitlementService>();
        services.AddScoped<IDeleteAccountService, DeleteAccountService>();
        _services = services.BuildServiceProvider();
        _db = new JupleDbContext(new DbContextOptionsBuilder<JupleDbContext>()
            .UseSqlServer(configuration.GetConnectionString("JupleDatabase")).Options);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _db.ChangeTracker.Clear();
        foreach (var id in _userIds)
        {
            await new AccountDeletionStore(_db).DeleteAllDataAsync(id, $"test/opdel/{id}/", DateTimeOffset.UtcNow);
            await _db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM users.AccountContentTransfers WHERE TargetUserId = {id}");
        }

        await _db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/opdel/%'");
        await _db.DisposeAsync();
        await _services.DisposeAsync();
    }

    private async Task<(long Id, string Code)> NewUserAsync(bool entra = false, bool social = false)
    {
        var user = new User("en-US", "UTC", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        _userIds.Add(user.Id);
        if (entra)
        {
            _db.ExternalIdentities.Add(new ExternalIdentity(user.Id, CustomerTenant, Guid.NewGuid(), DateTimeOffset.UtcNow));
        }

        if (social)
        {
            _db.SocialIdentities.Add(new SocialIdentity(user.Id, IdentityProvider.Google, "test-" + Guid.NewGuid().ToString("N"), null, DateTimeOffset.UtcNow));
        }

        await _db.SaveChangesAsync();
        return (user.Id, user.PublicCode);
    }

    private async Task<(long Id, string Code)> NewOwnerAsync()
    {
        var owner = await NewUserAsync();
        _db.AdminUsers.Add(new AdminUser(owner.Id, AdminRole.Owner, null, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        return owner;
    }

    private async Task<(int Exit, string Output)> RunAsync(string operatorCode, IEnumerable<string> ids, params string[] extra)
    {
        var output = new StringWriter();
        var exit = await OperatorAccountDeletionCommand.RunAsync(
            ["--operator", operatorCode, "--ids", string.Join(',', ids), .. extra], _services, output);
        return (exit, output.ToString());
    }

    private static string HashOf(string output) =>
        output.Split('\n').Single(line => line.StartsWith("delete.planHash ", StringComparison.Ordinal)).Split(' ')[1].Trim();

    private Task<bool> ExistsAsync(long id) => _db.Users.AsNoTracking().AnyAsync(user => user.Id == id);

    [Fact]
    public async Task DryRunChangesNothing_ExecuteDeletesOnlyTheNamedAccounts_WithAuditAndDirectoryDeletion()
    {
        var owner = await NewOwnerAsync();
        var noIdentity = await NewUserAsync();
        var entra = await NewUserAsync(entra: true);
        var bystander = await NewUserAsync(entra: true);
        var retired = await NewUserAsync();
        _db.ExternalIdentities.Add(new ExternalIdentity(retired.Id, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        await new CollectionStore(_db).CreateAsync(noIdentity.Id, "ghost", "ghost", CollectionIcon.Folder, DateTimeOffset.UtcNow, null);
        await new ItemStore(_db).SaveAsync(entra.Id, "https://example.test/x", null, DateTimeOffset.UtcNow);
        _db.ChangeTracker.Clear();

        var dry = await RunAsync(owner.Code, [noIdentity.Code, entra.Code, retired.Code]);
        Assert.Equal(0, dry.Exit);
        Assert.True(await ExistsAsync(noIdentity.Id));
        Assert.Empty(_directory.Deleted);

        var wrong = await RunAsync(owner.Code, [noIdentity.Code, entra.Code, retired.Code], "--execute", "--confirm-hash", "0");
        Assert.Equal(2, wrong.Exit);
        Assert.True(await ExistsAsync(entra.Id));

        var done = await RunAsync(owner.Code, [noIdentity.Code, entra.Code, retired.Code], "--execute", "--confirm-hash", HashOf(dry.Output));
        Assert.True(done.Exit == 0, done.Output);
        Assert.False(await ExistsAsync(noIdentity.Id));
        Assert.False(await ExistsAsync(entra.Id));
        Assert.False(await ExistsAsync(retired.Id));
        Assert.Contains($"delete.warning {retired.Code} retiredTenantSignInNotDeleted", done.Output);
        Assert.True(await ExistsAsync(bystander.Id));
        Assert.True(await ExistsAsync(owner.Id));
        Assert.Single(_directory.Deleted);
        var deleted = new[] { noIdentity.Id.ToString(), entra.Id.ToString() };
        Assert.Equal(4, await _db.AdminAuditLogs.AsNoTracking()
            .CountAsync(log => log.AdminUserId == owner.Id && log.TargetType == AdminAuditTargets.Account && deleted.Contains(log.TargetId)));
    }

    [Fact]
    public async Task LegalRecordsSurvive_AndALiveSubscriptionIsProtected()
    {
        var owner = await NewOwnerAsync();
        var former = await NewUserAsync();
        var subscriber = await NewUserAsync();
        var now = DateTimeOffset.UtcNow;
        var inquiry = new SupportInquiry(former.Id, Guid.NewGuid(), SupportInquiryType.Subscription, "charged twice",
            new SupportInquiryDiagnostics("1.0.10", "51", "android", "16", "Device", "ko-KR"), now);
        inquiry.ClassifyAsConsumerDispute(true);
        _db.SupportInquiries.Add(inquiry);
        var ended = new StorePurchase(former.Id, StoreSource.GooglePlay, "juple_monthly", RandomNumberGenerator.GetBytes(32), [1, 2, 3], now);
        var running = new StorePurchase(subscriber.Id, StoreSource.GooglePlay, "juple_monthly", RandomNumberGenerator.GetBytes(32), [1, 2, 3], now);
        _db.StorePurchases.AddRange(ended, running);
        await _db.SaveChangesAsync();
        // As the store would have reported it: one long over (its handle stays), one still a pending payment.
        await _db.StorePurchases.Where(purchase => purchase.Id == ended.Id).ExecuteUpdateAsync(setters => setters
            .SetProperty(purchase => purchase.State, StorePurchaseState.Expired)
            .SetProperty(purchase => purchase.AccessEndsAtUtc, now.AddDays(-30)));
        _db.ChangeTracker.Clear();

        var refused = await RunAsync(owner.Code, [subscriber.Code]);
        Assert.Contains($"delete.stop {subscriber.Code} activePaidSubscription", refused.Output);

        const string reason = "operator test account; deletion approved";
        var dry = await RunAsync(owner.Code, [former.Code], "--reason", reason);
        // The reason is part of the confirmed plan: it cannot be swapped between the dry run and the execution.
        var swapped = await RunAsync(owner.Code, [former.Code], "--reason", "other", "--execute", "--confirm-hash", HashOf(dry.Output));
        Assert.Equal(2, swapped.Exit);
        var done = await RunAsync(owner.Code, [former.Code], "--reason", reason, "--execute", "--confirm-hash", HashOf(dry.Output));
        Assert.True(done.Exit == 0, done.Output);
        var details = await _db.AdminAuditLogs.AsNoTracking()
            .Where(log => log.AdminUserId == owner.Id && log.TargetId == former.Id.ToString()).Select(log => log.Detail).ToListAsync();
        Assert.Equal(2, details.Count);
        Assert.All(details, detail =>
        {
            Assert.Contains(reason, detail);
            Assert.Contains($"juple={former.Code} storePurchases={ended.Id}", detail);
        });
        var records = await _db.LegalRecords.AsNoTracking().Where(record => record.SubjectPublicCode == former.Code).ToListAsync();
        Assert.Contains(records, record => record.Category == LegalRecordCategory.ComplaintOrDispute && record.PayloadJson.Contains("charged twice"));
        Assert.Contains(records, record => record.Category == LegalRecordCategory.ContractAndPayment);
        Assert.Null((await _db.StorePurchases.AsNoTracking().SingleAsync(purchase => purchase.Id == ended.Id)).UserId);

        await _db.LegalRecords.Where(record => record.SubjectPublicCode == former.Code).ExecuteDeleteAsync();
        await _db.StorePurchases.Where(purchase => purchase.Id == ended.Id || purchase.Id == running.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task ProtectedAccountsStopTheWholeRun()
    {
        var owner = await NewOwnerAsync();
        var otherOwner = await NewOwnerAsync();
        var social = await NewUserAsync(social: true);
        var ghost = await NewUserAsync();
        var shared = await NewUserAsync();
        var member = await NewUserAsync();
        var collection = await new CollectionStore(_db).CreateAsync(shared.Id, "shared", "shared", CollectionIcon.Folder, DateTimeOffset.UtcNow, null);
        _db.ChangeTracker.Clear();
        _db.CollectionCollaborators.Add(new CollectionCollaborator(collection.Id, member.Id, CollectionCollaboratorRole.Viewer, shared.Id, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();

        foreach (var (target, code) in new[]
        {
            (otherOwner, "operatorAccount"), (social, "selfServiceAccount"), (shared, "otherMembersDataAffected"),
        })
        {
            var result = await RunAsync(owner.Code, [ghost.Code, target.Code]);
            Assert.Equal(2, result.Exit);
            Assert.Contains($"delete.stop {target.Code} {code}", result.Output);
            var forced = await RunAsync(owner.Code, [ghost.Code, target.Code], "--execute", "--confirm-hash", HashOf(result.Output));
            Assert.Equal(2, forced.Exit);
            Assert.True(await ExistsAsync(ghost.Id));
            Assert.True(await ExistsAsync(target.Id));
        }

        var notOwner = await RunAsync(ghost.Code, [member.Code]);
        Assert.Equal(2, notOwner.Exit);
        Assert.Contains("operatorIsNotAnActiveOwner", notOwner.Output);
    }
}
