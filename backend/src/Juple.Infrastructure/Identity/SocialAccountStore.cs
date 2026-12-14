using System.Security.Cryptography;
using System.Text;
using Juple.Application.Identity;
using Juple.Domain.Billing;
using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Identity;

public sealed class SocialAccountStore(JupleDbContext dbContext) : ISocialAccountStore
{
    public Task<SocialAccount?> FindAsync(IdentityProvider provider, string subject, CancellationToken cancellationToken = default) =>
        QueryAsync(dbContext.SocialIdentities.Where(social => social.Provider == provider && social.Subject == subject), cancellationToken);

    public Task<SocialAccount?> FindByUserIdAsync(long userId, CancellationToken cancellationToken = default) =>
        QueryAsync(dbContext.SocialIdentities.Where(social => social.UserId == userId), cancellationToken);

    public Task<SocialAccount?> FindByObjectIdAsync(Guid objectId, CancellationToken cancellationToken = default) =>
        QueryAsync(
            dbContext.SocialIdentities.Where(social => dbContext.ExternalIdentities.Any(external =>
                external.UserId == social.UserId && external.TenantId == JupleIdentity.TenantId && external.ObjectId == objectId)),
            cancellationToken);

    public async Task<(IdentityProvider Provider, string Subject)?> FindIdentityByObjectIdAsync(Guid objectId, CancellationToken cancellationToken = default)
    {
        var found = await (
            from external in dbContext.ExternalIdentities.AsNoTracking()
            join social in dbContext.SocialIdentities on external.UserId equals social.UserId
            where external.TenantId == JupleIdentity.TenantId && external.ObjectId == objectId
            select new { social.Provider, social.Subject }).FirstOrDefaultAsync(cancellationToken);
        return found is null ? null : (found.Provider, found.Subject);
    }

    public Task<string?> GetEmailAsync(long userId, CancellationToken cancellationToken = default) =>
        dbContext.SocialIdentities.AsNoTracking().Where(social => social.UserId == userId)
            .Select(social => social.Email).SingleOrDefaultAsync(cancellationToken);

    public async Task<SocialAccount> SignInAsync(SocialSignInData data, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // One identity at a time, across replicas: two first sign-ins (two devices, a double redirect) become one account and one
        // trial instead of a unique-key error. The unique indexes stay the final guarantee.
        await LockIdentityAsync(dbContext, data.Provider, data.Subject, cancellationToken);

        var social = await dbContext.SocialIdentities
            .SingleOrDefaultAsync(candidate => candidate.Provider == data.Provider && candidate.Subject == data.Subject, cancellationToken);
        Guid objectId;
        if (social is null)
        {
            var user = new User(data.PreferredLocale, data.TimeZoneId, null, data.NowUtc, data.NowUtc, UserPlan.Free);
            for (var attempt = 0;
                 attempt < 5 && await dbContext.Users.AnyAsync(existing => existing.PublicCode == user.PublicCode, cancellationToken);
                 attempt++)
            {
                user.RegeneratePublicCodeBeforeCreate();
            }

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync(cancellationToken);
            objectId = Guid.NewGuid();
            dbContext.ExternalIdentities.Add(new ExternalIdentity(user.Id, JupleIdentity.TenantId, objectId, data.NowUtc));
            social = new SocialIdentity(user.Id, data.Provider, data.Subject, data.Email, data.NowUtc);
            dbContext.SocialIdentities.Add(social);
            await dbContext.SaveChangesAsync(cancellationToken);

            if (data.TrialIdentityHash is { } hash && data.TrialWindow is { } candidateWindow)
            {
                await SettleTrialAsync(user.Id, hash, candidateWindow, data.NowUtc, cancellationToken);
            }
        }
        else
        {
            objectId = await dbContext.ExternalIdentities.AsNoTracking()
                .Where(external => external.UserId == social.UserId && external.TenantId == JupleIdentity.TenantId)
                .Select(external => external.ObjectId)
                .SingleAsync(cancellationToken);
            social.RecordSignIn(data.Email, data.NowUtc);
            // The person has signed in again, so a notification waiting for a look no longer needs one.
            await dbContext.ProviderEvents
                .Where(seen => seen.Provider == data.Provider && seen.ReviewUserId == social.UserId && seen.ReviewResolvedAtUtc == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(seen => seen.ReviewResolvedAtUtc, data.NowUtc)
                    .SetProperty(seen => seen.ReviewResolution, ProviderReviewResolutions.SignedInAgain), cancellationToken);
        }

        if (data.SealedRefreshToken is { } sealedToken)
        {
            // A revocation still waiting from a deleted account of the same person would end the authorization given just now.
            var subjectHash = SubjectHash(data.Provider, data.Subject);
            await dbContext.ProviderTokens.Where(token => token.SocialIdentityId == null && token.SubjectHash == subjectHash)
                .ExecuteDeleteAsync(cancellationToken);
            var stored = await dbContext.ProviderTokens.SingleOrDefaultAsync(
                token => token.SocialIdentityId == social.Id && token.ClientId == data.ProviderClientId, cancellationToken);
            if (stored is null)
            {
                dbContext.ProviderTokens.Add(new ProviderToken(social.Id, data.Provider, data.ProviderClientId, sealedToken, data.NowUtc));
            }
            else
            {
                stored.Replace(sealedToken, data.NowUtc);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new SocialAccount(social.UserId, objectId, social.Provider);
    }

    /// <summary>A returning identity (deleted and signed up again) gets the ORIGINAL window, never a fresh one.</summary>
    private async Task SettleTrialAsync(long userId, byte[] hash, TrialWindow candidate, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var remembered = await dbContext.Set<MembershipTrialLedgerEntry>().AsNoTracking()
            .SingleOrDefaultAsync(entry => entry.IdentityHash == hash, cancellationToken);
        var window = remembered is null ? candidate : new TrialWindow(remembered.TrialStartedAtUtc, remembered.TrialEndsAtUtc);
        if (remembered is null)
        {
            dbContext.Set<MembershipTrialLedgerEntry>().Add(new MembershipTrialLedgerEntry(hash, window.StartedAtUtc, window.EndsAtUtc, now));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await dbContext.Users.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.MembershipTrialStartedAtUtc, window.StartedAtUtc)
                .SetProperty(user => user.MembershipTrialEndsAtUtc, window.EndsAtUtc), cancellationToken);
    }

    /// <summary>Names one provider identity without holding its subject.</summary>
    public static byte[] SubjectHash(IdentityProvider provider, string subject) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{(int)provider}|{subject}"));

    public static Task LockIdentityAsync(JupleDbContext dbContext, IdentityProvider provider, string subject, CancellationToken cancellationToken)
    {
        var resource = "social-identity:" + Convert.ToHexString(SubjectHash(provider, subject));
        return dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"DECLARE @result int; EXEC @result = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000; IF @result < 0 THROW 51002, 'Sign-in coordination lock unavailable.', 1;",
            cancellationToken);
    }

    private async Task<SocialAccount?> QueryAsync(IQueryable<SocialIdentity> query, CancellationToken cancellationToken)
    {
        var row = await (
            from social in query
            join external in dbContext.ExternalIdentities on social.UserId equals external.UserId
            where external.TenantId == JupleIdentity.TenantId
            select new { social.UserId, external.ObjectId, social.Provider })
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : new SocialAccount(row.UserId, row.ObjectId, row.Provider);
    }
}
