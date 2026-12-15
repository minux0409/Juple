using Juple.Application.Admin;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure.Analytics;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Users.DeleteAccount;
using Juple.Infrastructure.Users.EntraBackfill;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Users;

/// <summary>The one-time directory backfill and the Admin list it feeds, against the real schema (never PROD data).</summary>
public sealed class EntraIdentityBackfillIntegrationTests : IAsyncLifetime
{
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly string _marker = "bf" + Guid.NewGuid().ToString("N")[..8];
    private readonly List<long> _userIds = [];
    private string _connectionString = null!;

    public Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set to run these integration tests.");
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await using var db = NewContext();
        foreach (var userId in _userIds)
        {
            await new AccountDeletionStore(db).DeleteAllDataAsync(userId, $"test/bf/{userId}/", DateTimeOffset.UtcNow);
        }

        await db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/bf/%'");
    }

    private JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private EntraAccountDeletionOptions Options() => new() { Enabled = true, TenantId = _tenant };

    private sealed class FakeLister(Func<EntraUserListing> list) : IEntraUserLister
    {
        public int Calls { get; private set; }

        public Task<EntraUserListing> ListAllAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(list());
        }
    }

    private async Task<(long UserId, Guid ObjectId)> MemberAsync(Guid? tenant = null)
    {
        await using var db = NewContext();
        var user = new User("ko-KR", "Asia/Seoul", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        _userIds.Add(user.Id);
        var objectId = Guid.NewGuid();
        db.ExternalIdentities.Add(new ExternalIdentity(user.Id, tenant ?? _tenant, objectId, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
        return (user.Id, objectId);
    }

    private async Task<(string? Email, EntraSignInProvider? Provider)> StoredAsync(long userId)
    {
        await using var db = NewContext();
        var row = await db.ExternalIdentities.AsNoTracking().SingleAsync(identity => identity.UserId == userId);
        return (row.Email, row.SignInProvider);
    }

    private async Task<BackfillReport> RunAsync(bool execute, IEntraUserLister lister)
    {
        await using var db = NewContext();
        return await new EntraIdentityBackfillService(db, lister, Options()).RunAsync(execute);
    }

    private static EntraUserListing Listing(params EntraDirectoryUser[] users) => new(users, 0, 1);

    [Fact]
    public async Task ADryRunReportsButWritesNothing_AndExecuteStoresExactlyWhatTheDirectoryGave_AndARepeatChangesNothing()
    {
        var email = await MemberAsync();
        var google = await MemberAsync();
        var unknown = await MemberAsync();
        var missing = await MemberAsync(); // in our table, not in the directory
        var otherTenant = await MemberAsync(Guid.NewGuid());
        var lister = new FakeLister(() => Listing(
            new EntraDirectoryUser(email.ObjectId, $"{_marker}.kim@example.com", EntraSignInProvider.Email),
            new EntraDirectoryUser(google.ObjectId, $"{_marker}.g@gmail.com", EntraSignInProvider.Google),
            new EntraDirectoryUser(unknown.ObjectId, null, null),
            new EntraDirectoryUser(otherTenant.ObjectId, "must-not-be-used@example.com", EntraSignInProvider.Email), // same object id, but our row is another tenant's
            new EntraDirectoryUser(Guid.NewGuid(), "not-ours@example.com", EntraSignInProvider.Email)));

        var dry = await RunAsync(false, lister);

        Assert.Equal(BackfillOutcome.DryRun, dry.Outcome);
        Assert.Equal(2, dry.WouldChange);
        Assert.Equal(0, dry.Changed);
        Assert.All(new[] { email, google, unknown }, member => Assert.Equal((null, null), StoredAsync(member.UserId).Result));

        var executed = await RunAsync(true, lister);

        Assert.Equal(BackfillOutcome.Completed, executed.Outcome);
        Assert.Equal((4, 3, 1), (executed.RowsInTenant, executed.Matched, executed.NotInDirectory));
        Assert.Equal(2, executed.Changed);
        Assert.Equal(1, executed.ProviderNotConfirmed);
        Assert.Equal(1, executed.EmailNotAvailable);
        Assert.True(executed.DirectoryOnly >= 1);
        Assert.Equal(($"{_marker}.kim@example.com", EntraSignInProvider.Email), await StoredAsync(email.UserId));
        Assert.Equal(($"{_marker}.g@gmail.com", EntraSignInProvider.Google), await StoredAsync(google.UserId));
        Assert.Equal((null, null), await StoredAsync(unknown.UserId));
        Assert.Equal((null, null), await StoredAsync(missing.UserId));
        // matched by (tenant, object id): the other tenant's row is untouched even though the directory listed its object id
        Assert.Equal((null, null), await StoredAsync(otherTenant.UserId));

        var again = await RunAsync(true, lister);
        Assert.Equal((0, 0), (again.Changed, again.WouldChange));
        Assert.Equal(await StoredAsync(email.UserId), ($"{_marker}.kim@example.com", EntraSignInProvider.Email));
    }

    [Fact]
    public async Task TheSameAddressForTwoMembers_IsNeverMerged_EachKeepsItsOwnAccount()
    {
        var first = await MemberAsync();
        var second = await MemberAsync();
        var shared = $"{_marker}.same@example.com";
        await RunAsync(true, new FakeLister(() => Listing(
            new EntraDirectoryUser(first.ObjectId, shared, EntraSignInProvider.Email),
            new EntraDirectoryUser(second.ObjectId, shared, EntraSignInProvider.Google))));

        await using var db = NewContext();
        Assert.Equal(2, await db.ExternalIdentities.CountAsync(identity => identity.Email == shared));
        Assert.Equal(first.UserId, (await db.ExternalIdentities.SingleAsync(identity => identity.ObjectId == first.ObjectId)).UserId);
        Assert.Equal(second.UserId, (await db.ExternalIdentities.SingleAsync(identity => identity.ObjectId == second.ObjectId)).UserId);
        Assert.NotEqual(first.UserId, second.UserId);
    }

    [Fact]
    public async Task AFailedDirectoryRead_WritesNothing_AndDeletesNothing()
    {
        var member = await MemberAsync();
        await RunAsync(true, new FakeLister(() => Listing(new EntraDirectoryUser(member.ObjectId, $"{_marker}@example.com", EntraSignInProvider.Apple))));

        var failing = new FakeLister(() => throw new EntraDirectoryException("http_429"));
        var dry = await RunAsync(false, failing);
        var executed = await RunAsync(true, failing);

        Assert.Equal((BackfillOutcome.Failed, "http_429"), (executed.Outcome, executed.FailureCode));
        Assert.Equal(BackfillOutcome.Failed, dry.Outcome);
        Assert.Equal(($"{_marker}@example.com", EntraSignInProvider.Apple), await StoredAsync(member.UserId));
    }

    [Fact]
    public async Task ADirectoryThatNowLacksTheAddress_DoesNotEraseTheStoredOne()
    {
        var member = await MemberAsync();
        await RunAsync(true, new FakeLister(() => Listing(new EntraDirectoryUser(member.ObjectId, $"{_marker}@example.com", EntraSignInProvider.Email))));

        var report = await RunAsync(true, new FakeLister(() => Listing(new EntraDirectoryUser(member.ObjectId, null, null))));

        Assert.Equal(0, report.Changed);
        Assert.Equal(($"{_marker}@example.com", EntraSignInProvider.Email), await StoredAsync(member.UserId));
    }

    [Fact]
    public async Task WithoutADirectoryConfiguration_NothingIsAsked()
    {
        await using var db = NewContext();
        var lister = new FakeLister(() => Listing());
        var report = await new EntraIdentityBackfillService(db, lister, new EntraAccountDeletionOptions { Enabled = false }).RunAsync(true);
        Assert.Equal((BackfillOutcome.Failed, "directoryNotConfigured", 0), (report.Outcome, report.FailureCode, lister.Calls));
    }

    [Fact]
    public async Task AuthenticationDataIsNeverTouched()
    {
        var member = await MemberAsync();
        async Task<string> AuthAsync()
        {
            await using var db = NewContext();
            var row = await db.ExternalIdentities.AsNoTracking().SingleAsync(identity => identity.UserId == member.UserId);
            return $"{row.Id}|{row.UserId}|{row.TenantId}|{row.ObjectId}|{row.CreatedAtUtc:O}";
        }

        var before = await AuthAsync();
        await RunAsync(true, new FakeLister(() => Listing(new EntraDirectoryUser(member.ObjectId, $"{_marker}@example.com", EntraSignInProvider.Google))));
        Assert.Equal(before, await AuthAsync());
    }

    // ---------------------------------------------------------------- Admin list

    [Fact]
    public async Task TheAdminList_ShowsEarlierMembersByTheirConfirmedProvider_AndSearchesTheirAddressesWithTheNewOnes()
    {
        var plain = await MemberAsync();
        var emailMember = await MemberAsync();
        var googleMember = await MemberAsync();
        var appleMember = await MemberAsync();
        var social = await MemberAsync(JupleIdentity.TenantId); // the pseudo-tenant row Juple's own sign-in creates
        await using (var db = NewContext())
        {
            db.SocialIdentities.Add(new SocialIdentity(social.UserId, IdentityProvider.Google, "g-" + _marker, $"{_marker}.new@gmail.com", DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        await RunAsync(true, new FakeLister(() => Listing(
            new EntraDirectoryUser(emailMember.ObjectId, $"{_marker}.old@Example.com", EntraSignInProvider.Email),
            new EntraDirectoryUser(googleMember.ObjectId, $"{_marker}.og@gmail.com", EntraSignInProvider.Google),
            new EntraDirectoryUser(appleMember.ObjectId, $"{_marker}.relay@privaterelay.appleid.com", EntraSignInProvider.Apple))));

        await using var context = NewContext();
        var service = new AdminInsightsService(new AdminInsightsStore(context), TimeProvider.System);
        async Task<IReadOnlyList<AdminUserLogin>> LoginsAsync(long userId) =>
            Assert.Single((await service.UsersAsync("@" + (await context.Users.AsNoTracking().SingleAsync(user => user.Id == userId)).PublicCode, "jupleId", null, null, 1, 5)).Items.Where(row => row.UserId == userId)).Logins;

        Assert.Equal([new AdminUserLogin("entra", null)], await LoginsAsync(plain.UserId));
        Assert.Equal([new AdminUserLogin("entraEmail", $"{_marker}.old@Example.com")], await LoginsAsync(emailMember.UserId));
        Assert.Equal([new AdminUserLogin("entraGoogle", $"{_marker}.og@gmail.com")], await LoginsAsync(googleMember.UserId));
        Assert.Equal([new AdminUserLogin("entraApple", $"{_marker}.relay@privaterelay.appleid.com")], await LoginsAsync(appleMember.UserId));
        // a Google / Apple account is ONE login: its pseudo-tenant identity row is not shown as an earlier sign-in
        Assert.Equal([new AdminUserLogin("google", $"{_marker}.new@gmail.com")], await LoginsAsync(social.UserId));

        // one search over new and earlier members, partial and case-insensitive, decided in SQL
        var found = await service.UsersAsync(_marker.ToUpperInvariant(), "email", null, "createdAsc", 1, 20);
        Assert.Equal(
            new[] { emailMember.UserId, googleMember.UserId, appleMember.UserId, social.UserId }.Order(),
            found.Items.Select(row => row.UserId).Order());
        Assert.Equal(4, found.Total);
        Assert.Equal(emailMember.UserId, Assert.Single((await service.UsersAsync($"{_marker}.OLD@example", "email", null, null, 1, 20)).Items).UserId);
        Assert.Empty((await service.UsersAsync("%" + _marker, "email", null, null, 1, 20)).Items);
        // the stored addresses of earlier members are NOT found by id or nickname searches (no accidental widening)
        Assert.Empty((await service.UsersAsync(_marker, "nickname", null, null, 1, 20)).Items);
    }
}
