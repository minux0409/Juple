using Juple.Application.Admin;
using Juple.Application.Identity;
using Juple.Domain.Admin;
using Juple.Domain.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Admin;

public sealed class MemberDeletionStore(JupleDbContext dbContext) : IMemberDeletionStore
{
    public async Task<MemberDeletionTarget?> FindTargetByJupleIdAsync(string jupleId, CancellationToken cancellationToken = default)
    {
        var userId = await dbContext.Users.AsNoTracking().Where(user => user.PublicCode == jupleId)
            .Select(user => (long?)user.Id).SingleOrDefaultAsync(cancellationToken);
        return userId is { } id ? await FindTargetByUserIdAsync(id, cancellationToken) : null;
    }

    public async Task<MemberDeletionTarget?> FindTargetByUserIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        var row = await (
            from user in dbContext.Users.AsNoTracking()
            join external in dbContext.ExternalIdentities on user.Id equals external.UserId
            where user.Id == userId
            select new
            {
                user.CreatedAtUtc,
                external.TenantId,
                external.ObjectId,
                // Any operator record, active or not: an operator's account is never removed through this.
                IsOperator = dbContext.AdminUsers.Any(admin => admin.UserId == userId),
                IsSocial = dbContext.SocialIdentities.Any(social => social.UserId == userId),
                Links = dbContext.Items.Count(item => item.UserId == userId),
                Collections = dbContext.Collections.Count(collection => collection.UserId == userId),
                HasPurchase = dbContext.StorePurchases.Any(purchase => purchase.UserId == userId),
            }).FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new MemberDeletionTarget(
                userId, new ExternalIdentityPrincipal(row.TenantId, row.ObjectId), row.IsOperator,
                row.IsSocial || row.TenantId == JupleIdentity.TenantId, row.CreatedAtUtc, row.Links, row.Collections, row.HasPurchase);
    }

    public async Task<long> CreateAsync(MemberDeletionRequest request, long adminUserId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // Only the newest code of an account works.
        await dbContext.MemberDeletionRequests
            .Where(open => open.TargetUserId == request.TargetUserId && open.CompletedAtUtc == null && open.ExpiresAtUtc > request.CreatedAtUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(open => open.ExpiresAtUtc, request.CreatedAtUtc), cancellationToken);
        dbContext.MemberDeletionRequests.Add(request);
        await dbContext.SaveChangesAsync(cancellationToken);
        Audit(adminUserId, AdminAuditActions.MemberDeletionStarted, request.Id, $"User {request.TargetUserId}", request.CreatedAtUtc);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return request.Id;
    }

    public Task<MemberDeletionRequest?> FindAsync(long requestId, CancellationToken cancellationToken = default) =>
        dbContext.MemberDeletionRequests.AsNoTracking().SingleOrDefaultAsync(request => request.Id == requestId, cancellationToken);

    public async Task<bool> TryReserveAttemptAsync(long requestId, DateTimeOffset nowUtc, int maxAttempts, CancellationToken cancellationToken = default) =>
        await Open(requestId, nowUtc).Where(request => request.FailedAttempts < maxAttempts)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(request => request.FailedAttempts, request => request.FailedAttempts + 1), cancellationToken) == 1;

    public Task RefundAttemptAsync(long requestId, CancellationToken cancellationToken = default) =>
        dbContext.MemberDeletionRequests.Where(request => request.Id == requestId && request.FailedAttempts > 0)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(request => request.FailedAttempts, request => request.FailedAttempts - 1), cancellationToken);

    public async Task RecordWrongCodeAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        Audit(adminUserId, AdminAuditActions.MemberDeletionCodeRejected, requestId, null, nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> TryClaimAsync(long requestId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
        await Open(requestId, nowUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(request => request.ExpiresAtUtc, nowUtc), cancellationToken) == 1;

    public Task ReleaseClaimAsync(long requestId, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default) =>
        dbContext.MemberDeletionRequests.Where(request => request.Id == requestId && request.CompletedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(request => request.ExpiresAtUtc, expiresAtUtc), cancellationToken);

    private IQueryable<MemberDeletionRequest> Open(long requestId, DateTimeOffset nowUtc) =>
        dbContext.MemberDeletionRequests.Where(request => request.Id == requestId && request.CompletedAtUtc == null && request.ExpiresAtUtc > nowUtc);

    public async Task RecordConfirmedAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        Audit(adminUserId, AdminAuditActions.MemberDeletionConfirmed, requestId, null, nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task CompleteAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        // The deletion ran in this scope with bulk statements: start from the database, not from anything still tracked.
        dbContext.ChangeTracker.Clear();
        var request = await dbContext.MemberDeletionRequests.SingleAsync(candidate => candidate.Id == requestId, cancellationToken);
        request.Complete(adminUserId, nowUtc);
        Audit(adminUserId, AdminAuditActions.MemberDeletionCompleted, requestId, $"User {request.TargetUserId}", nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private void Audit(long adminUserId, string action, long requestId, string? detail, DateTimeOffset nowUtc) =>
        dbContext.AdminAuditLogs.Add(new AdminAuditLog(
            adminUserId, action, AdminAuditTargets.MemberDeletionRequest,
            requestId.ToString(System.Globalization.CultureInfo.InvariantCulture), detail, nowUtc));
}
