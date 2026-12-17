using Juple.IntegrationTests.TestSupport;
using Juple.Domain.Admin;
using Juple.Domain.Users;
using Juple.Infrastructure.Admin;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Users.DeleteAccount;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Admin;

/// <summary>
/// The one-time code rules of an operator-handled deletion that only the database can keep: the attempt limit under parallel
/// requests, one claim per request, and only the newest code of an account staying open.
/// </summary>
public sealed class MemberDeletionStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
    private string _connectionString = null!;
    private long _adminId;
    private long _targetId;

    public async Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set to run the integration tests against a local SQL Server.");
        await using var db = NewContext();
        var admin = new User("ko-KR", "Asia/Seoul", null, Now, Now);
        var target = new User("ko-KR", "Asia/Seoul", null, Now, Now);
        db.Users.AddRange(admin, target);
        await db.SaveChangesAsync();
        (_adminId, _targetId) = (admin.Id, target.Id);
        db.AdminUsers.Add(new AdminUser(_adminId, AdminRole.Owner, null, Now));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = NewContext();
        await db.MemberDeletionRequests.Where(request => request.TargetUserId == _targetId).ExecuteDeleteAsync();
        await db.AdminAuditLogs.Where(log => log.AdminUserId == _adminId).PurgeAsync(db);
        foreach (var userId in new[] { _targetId, _adminId })
        {
            await new AccountDeletionStore(db).DeleteAllDataAsync(userId, $"test/member-deletion/{userId}/", Now);
        }

        await db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/member-deletion/%'");
    }

    [Fact]
    public async Task ParallelGuesses_CannotPassTheAttemptLimit()
    {
        var requestId = await CreateAsync();

        var reserved = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = NewContext();
            return await new MemberDeletionStore(db).TryReserveAttemptAsync(requestId, Now, 5);
        }));

        Assert.Equal(5, reserved.Count(open => open));
        await using var read = NewContext();
        Assert.Equal(5, (await new MemberDeletionStore(read).FindAsync(requestId))!.FailedAttempts);
        await new MemberDeletionStore(read).RefundAttemptAsync(requestId);
        Assert.True(await new MemberDeletionStore(read).TryReserveAttemptAsync(requestId, Now, 5));
    }

    [Fact]
    public async Task ARequest_IsClaimedByOneCallerOnly_AndReopensWhenReleased()
    {
        var requestId = await CreateAsync();

        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = NewContext();
            return await new MemberDeletionStore(db).TryClaimAsync(requestId, Now);
        }));

        Assert.Single(claims, claimed => claimed);
        await using var context = NewContext();
        var store = new MemberDeletionStore(context);
        Assert.False(await store.TryReserveAttemptAsync(requestId, Now, 5));
        await store.ReleaseClaimAsync(requestId, Now.AddDays(14));
        Assert.True(await store.TryReserveAttemptAsync(requestId, Now, 5));
    }

    [Fact]
    public async Task ANewCode_ClosesTheEarlierOne_AndAWrongCodeIsAudited()
    {
        var first = await CreateAsync();
        var second = await CreateAsync();

        await using var db = NewContext();
        var store = new MemberDeletionStore(db);
        Assert.False(await store.TryReserveAttemptAsync(first, Now, 5));
        Assert.True(await store.TryReserveAttemptAsync(second, Now, 5));
        await store.RecordWrongCodeAsync(second, _adminId, Now);
        Assert.Equal(1, await db.AdminAuditLogs.CountAsync(
            log => log.AdminUserId == _adminId && log.Action == AdminAuditActions.MemberDeletionCodeRejected));
    }

    private JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private async Task<long> CreateAsync()
    {
        await using var db = NewContext();
        return await new MemberDeletionStore(db).CreateAsync(
            new MemberDeletionRequest(_targetId, _adminId, "inquiry test", new byte[MemberDeletionRequest.CodeHashLength], Now, Now.AddDays(14)),
            _adminId);
    }
}
