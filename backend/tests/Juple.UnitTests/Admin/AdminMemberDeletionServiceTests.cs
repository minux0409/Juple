using Juple.Application.Admin;
using Juple.Application.Identity;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Admin;

namespace Juple.UnitTests.Admin;

public sealed class AdminMemberDeletionServiceTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private const long AdminId = 13;

    [Fact]
    public async Task TheRightCodeAndJupleId_DeleteExactlyThatAccount()
    {
        var world = new World();
        var started = await world.Service.StartAsync(AdminId, true, "k7mp-4q8n", "inquiry 12");

        Assert.Equal("member@example.com", started.SignInEmail);
        await world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode.ToLowerInvariant(), "K7MP4Q8N", true);

        Assert.Equal([7L], world.Deleted);
        Assert.NotNull(world.Store.Request!.CompletedAtUtc);
        // One request deletes once.
        await Refused(MemberDeletionException.RequestClosed,
            world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true));
        Assert.Single(world.Deleted);
    }

    [Fact]
    public async Task AnAccountInAContentTransfer_IsNotDeletedUntilItEnds()
    {
        var guard = new Guard { InProgress = true };
        var world = new World(guard: guard);
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");

        await Refused(MemberDeletionException.TransferInProgress,
            world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true));
        Assert.Empty(world.Deleted);

        guard.InProgress = false; // the request stayed open, so it can be finished afterwards
        await world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true);
        Assert.Equal([7L], world.Deleted);
    }

    [Fact]
    public async Task OnlyAnOwner_MayStartOrFinish()
    {
        var world = new World();
        await Refused(MemberDeletionException.OwnerRequired, world.Service.StartAsync(AdminId, false, "K7MP4Q8N", "inquiry 12"));
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");
        await Refused(MemberDeletionException.OwnerRequired,
            world.Service.CompleteAsync(AdminId, false, started.RequestId, started.VerificationCode, "K7MP4Q8N", true));
        Assert.Empty(world.Deleted);
    }

    [Theory]
    [InlineData(true, false, true, MemberDeletionException.OperatorAccount)]
    [InlineData(false, true, true, MemberDeletionException.SelfServiceAccount)]
    [InlineData(false, false, false, MemberDeletionException.DirectoryDeletionDisabled)]
    public async Task OperatorSocialAndDirectorylessAccounts_AreRefused(bool isOperator, bool social, bool directoryDeletion, string code)
    {
        var world = new World(isOperator, social, directoryDeletion);
        await Refused(code, world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12"));
        Assert.Null(world.Store.Request);
    }

    [Fact]
    public async Task AnAccountThatBecameAnOperatorAfterTheCodeWasSent_IsNotDeleted()
    {
        var world = new World();
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");
        world.Store.Target = world.Store.Target with { IsOperator = true };

        await Refused(MemberDeletionException.OperatorAccount,
            world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true));
        Assert.Empty(world.Deleted);
    }

    [Fact]
    public async Task WrongCodes_CloseTheRequest_AndAJupleIdAloneDeletesNothing()
    {
        var world = new World();
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Refused(MemberDeletionException.WrongCode,
                world.Service.CompleteAsync(AdminId, true, started.RequestId, "AAAAAAAAAA", "K7MP4Q8N", true));
        }

        await Refused(MemberDeletionException.RequestClosed,
            world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true));
        Assert.Empty(world.Deleted);
        Assert.Equal(5, world.Store.WrongCodes.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task NoCode_DeletesNothing_HoweverOftenTheOwnerConfirms(string? code)
    {
        var world = new World();
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");

        await Refused(MemberDeletionException.WrongCode,
            world.Service.CompleteAsync(AdminId, true, started.RequestId, code, "K7MP4Q8N", true));
        Assert.Empty(world.Deleted);
    }

    [Fact]
    public async Task ADeletionThatFailed_LeavesTheCodeUsable()
    {
        var world = new World();
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");
        world.Deletion.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true));
        Assert.Null(world.Store.Request!.CompletedAtUtc);

        world.Deletion.Fail = false;
        await world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true);
        Assert.Equal([7L], world.Deleted);
    }

    [Theory]
    [InlineData("OTHER123", true)]
    [InlineData("K7MP4Q8N", false)]
    public async Task AnotherJupleIdOrNoConfirmation_DeletesNothing(string confirmId, bool confirm)
    {
        var world = new World();
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");

        await Refused(MemberDeletionException.ConfirmationMismatch,
            world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, confirmId, confirm));
        Assert.Empty(world.Deleted);
    }

    [Fact]
    public async Task AnExpiredRequest_IsClosed()
    {
        var world = new World();
        var started = await world.Service.StartAsync(AdminId, true, "K7MP4Q8N", "inquiry 12");
        world.Clock.Now += TimeSpan.FromDays(14);

        await Refused(MemberDeletionException.RequestClosed,
            world.Service.CompleteAsync(AdminId, true, started.RequestId, started.VerificationCode, "K7MP4Q8N", true));
        Assert.Empty(world.Deleted);
    }

    private static async Task Refused(string code, Task action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<MemberDeletionException>(() => action)).Code);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class World
    {
        public World(bool isOperator = false, bool social = false, bool directoryDeletion = true, Guard? guard = null)
        {
            Store = new FakeStore
            {
                Target = new MemberDeletionTarget(7, new ExternalIdentityPrincipal(Tenant, Guid.NewGuid()), isOperator, social, Clock.Now, 3, 1, false),
            };
            Deletion = new Deletion(Deleted);
            Service = new AdminMemberDeletionService(
                Store, new Directory(), Deletion,
                new EntraAccountDeletionOptions { Enabled = directoryDeletion, TenantId = Tenant }, Clock, guard);
        }

        public Clock Clock { get; } = new();
        public Deletion Deletion { get; }
        public FakeStore Store { get; }
        public List<long> Deleted { get; } = [];
        public AdminMemberDeletionService Service { get; }
    }

    private sealed class FakeStore : IMemberDeletionStore
    {
        public MemberDeletionTarget Target { get; set; } = null!;
        public MemberDeletionRequest? Request { get; private set; }

        public Task<MemberDeletionTarget?> FindTargetByJupleIdAsync(string jupleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(jupleId == "K7MP4Q8N" ? Target : null);

        public Task<MemberDeletionTarget?> FindTargetByUserIdAsync(long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<MemberDeletionTarget?>(Target);

        public Task<long> CreateAsync(MemberDeletionRequest request, long adminUserId, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(1L);
        }

        public Task<MemberDeletionRequest?> FindAsync(long requestId, CancellationToken cancellationToken = default) => Task.FromResult(Request);

        // The counting and claiming rules live in SQL (MemberDeletionStoreIntegrationTests); this stands in for them.
        public int Attempts { get; private set; }

        public bool Claimed { get; private set; }

        public List<long> WrongCodes { get; } = [];

        public Task<bool> TryReserveAttemptAsync(long requestId, DateTimeOffset nowUtc, int maxAttempts, CancellationToken cancellationToken = default)
        {
            var open = !Claimed && Request!.CompletedAtUtc is null && Request.ExpiresAtUtc > nowUtc && Attempts < maxAttempts;
            Attempts += open ? 1 : 0;
            return Task.FromResult(open);
        }

        public Task RefundAttemptAsync(long requestId, CancellationToken cancellationToken = default)
        {
            Attempts--;
            return Task.CompletedTask;
        }

        public Task RecordWrongCodeAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            WrongCodes.Add(requestId);
            return Task.CompletedTask;
        }

        public Task<bool> TryClaimAsync(long requestId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            var claimed = !Claimed;
            Claimed = true;
            return Task.FromResult(claimed);
        }

        public Task ReleaseClaimAsync(long requestId, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default)
        {
            Claimed = false;
            return Task.CompletedTask;
        }

        public Task RecordConfirmedAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task CompleteAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            Request!.Complete(adminUserId, nowUtc);
            return Task.CompletedTask;
        }
    }

    private sealed class Directory : IEntraIdentityDirectory
    {
        public Task<string?> GetSignInEmailAsync(ExternalIdentityPrincipal identity, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("member@example.com");

        public Task<EntraIdentityDeletionOutcome> DeleteUserAsync(ExternalIdentityPrincipal identity, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The service deletes through the account deletion, never the directory directly.");
    }

    private sealed class Guard : Juple.Application.Users.IAccountTransferGuard
    {
        public bool InProgress { get; set; }

        public Task<bool> IsTransferInProgressAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult(InProgress);

        public Task<IAsyncDisposable?> TryBeginWriteAsync(long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IAsyncDisposable?>(InProgress ? null : new Lease());

        private sealed class Lease : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class Deletion(List<long> deleted) : IDeleteAccountService
    {
        public bool Fail { get; set; }

        public Task DeleteAsync(long userId, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                return Task.FromException(new InvalidOperationException("The database is unavailable."));
            }

            deleted.Add(userId);
            return Task.CompletedTask;
        }

        public Task<bool> DeleteRecentlyAuthenticatedAsync(long userId, DateTimeOffset? authenticatedAtUtc, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException();
    }
}
