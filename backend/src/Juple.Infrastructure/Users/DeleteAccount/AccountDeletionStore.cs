using Juple.Application.Identity;
using Juple.Domain.Retention;
using System.Text.Json;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Billing;
using Juple.Domain.Identity;
using Juple.Domain.Images;
using Juple.Domain.Users;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Users.BootstrapCurrentUser;
using Juple.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Users.DeleteAccount;

public sealed class AccountDeletionStore(JupleDbContext dbContext, TimeProvider? timeProvider = null) : IAccountDeletionStore
{
    public async Task<ExternalIdentityPrincipal?> GetExternalIdentityAsync(long userId, CancellationToken cancellationToken = default)
    {
        var identity = await dbContext.Set<ExternalIdentity>().AsNoTracking()
            .Where(candidate => candidate.UserId == userId)
            .Select(candidate => new { candidate.TenantId, candidate.ObjectId })
            .FirstOrDefaultAsync(cancellationToken);
        return identity is null ? null : new ExternalIdentityPrincipal(identity.TenantId, identity.ObjectId);
    }

    public async Task<long> DeleteAllDataAsync(
        long userId,
        string blobCleanupPrefix,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default) =>
        (await DeleteAllDataAsync(userId, new AccountDeletionPlan(blobCleanupPrefix, createdAtUtc, false, null), cancellationToken)).BlobCleanupTaskId;

    public async Task<AccountDeletionResult> DeleteAllDataAsync(
        long userId,
        AccountDeletionPlan plan,
        CancellationToken cancellationToken = default)
    {
        var blobCleanupPrefix = plan.BlobCleanupPrefix;
        var createdAtUtc = plan.CreatedAtUtc;
        // A caller that already holds a transaction (a provider notification, which records the event with the deletion) keeps it:
        // it commits or rolls back everything together. Otherwise this deletion is its own transaction.
        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            if (plan.TrialEmailHash is { } coordinationHash)
                await MembershipTrialSqlLock.AcquireAsync(dbContext, coordinationHash, cancellationToken);
            // Read the final trial projection only after excluding concurrent settlement. If
            // settlement wins, deletion remembers its committed window; if deletion wins,
            // settlement fails for a missing account instead of leaving an orphan fresh grant.
            _ = await dbContext.Database.SqlQuery<long>(
                $"SELECT [Id] AS [Value] FROM [users].[Users] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {userId}")
                .ToListAsync(cancellationToken);
            // Registered FIRST, in the same transaction as the data deletion below - if that
            // deletion fails and rolls back, this task row rolls back with it too, so a failed
            // account deletion never leaves an orphan Blob cleanup task. Carries no UserId - see
            // AccountDeletionBlobCleanup's own remarks.
            var cleanupTask = new AccountDeletionBlobCleanup(blobCleanupPrefix, createdAtUtc);
            dbContext.AccountDeletionBlobCleanups.Add(cleanupTask);
            await dbContext.SaveChangesAsync(cancellationToken);

            // The Entra sign-in account to delete after this commit: registered in the same transaction, from the stored identity of
            // THIS user (so it rolls back with a failed deletion, and no id ever comes from a request).
            PendingEntraIdentityDeletion? entraTask = null;
            if (plan.RegisterEntraIdentityDeletion)
            {
                var identity = await dbContext.Set<ExternalIdentity>().AsNoTracking()
                    .Where(candidate => candidate.UserId == userId)
                    .Select(candidate => new { candidate.TenantId, candidate.ObjectId })
                    .FirstOrDefaultAsync(cancellationToken);
                if (identity is not null)
                {
                    entraTask = new PendingEntraIdentityDeletion(identity.TenantId, identity.ObjectId, createdAtUtc);
                    dbContext.Set<PendingEntraIdentityDeletion>().Add(entraTask);
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
            }

            // Free-trial memory: the Entra object id will not survive the deletion above, the email does. Only a keyed hash and the
            // window are kept (the same ledger, so the same retention); an existing entry for this hash is never overwritten.
            if (plan.TrialEmailHash is { } emailHash)
            {
                var window = await dbContext.Users.AsNoTracking()
                    .Where(user => user.Id == userId && user.TrialStartedAtUtc != null && user.TrialEndsAtUtc != null)
                    .Select(user => new { Start = user.TrialStartedAtUtc!.Value, End = user.TrialEndsAtUtc!.Value })
                    .FirstOrDefaultAsync(cancellationToken);
                if (window is not null
                    && !await dbContext.Set<TrialLedgerEntry>().AnyAsync(entry => entry.IdentityHash == emailHash, cancellationToken))
                {
                    dbContext.Set<TrialLedgerEntry>().Add(new TrialLedgerEntry(emailHash, window.Start, window.End, createdAtUtc));
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
            }

            // Every direct UserId FK in the schema is DeleteBehavior.NoAction except
            // ExternalIdentity (Cascade from User) - so each of these tables must be explicitly
            // cleared before the User row can be deleted. Each ExecuteDeleteAsync issues a single
            // real SQL DELETE, so SQL Server's own ON DELETE CASCADE constraints still fire for
            // the leaf tables below (NotificationDeliveries, ItemImages, CollectionItems,
            // CollectionShares) - they are never touched explicitly here.

            var (appleRevocationIds, hadAppleSignIn) = await DeleteSignInDataAsync(userId, createdAtUtc, cancellationToken);

            await dbContext.NoticeReads.Where(read => read.UserId == userId).ExecuteDeleteAsync(cancellationToken);

            // Preserve the official trial under the existing email-HMAC policy, independently of legacy test records.
            if (plan.TrialEmailHash is { } officialEmailHash)
            {
                var official = await dbContext.Users.AsNoTracking()
                    .Where(user => user.Id == userId && user.MembershipTrialStartedAtUtc != null && user.MembershipTrialEndsAtUtc != null)
                    .Select(user => new { Start = user.MembershipTrialStartedAtUtc!.Value, End = user.MembershipTrialEndsAtUtc!.Value })
                    .FirstOrDefaultAsync(cancellationToken);
                if (official is not null && !await dbContext.Set<MembershipTrialLedgerEntry>()
                    .AnyAsync(entry => entry.IdentityHash == officialEmailHash, cancellationToken))
                {
                    dbContext.Set<MembershipTrialLedgerEntry>().Add(new MembershipTrialLedgerEntry(
                        officialEmailHash, official.Start, official.End, createdAtUtc));
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
            }

            // Notifications -> cascades NotificationDeliveries. Also the ones this user caused for
            // other people (friend requests, invitations) - nothing about them stays behind.
            await dbContext.Notifications
                .Where(notification => notification.UserId == userId || notification.ActorUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Not-yet-processed (or kept for diagnosis) outbox events this user caused or is the one
            // recipient of - so nothing about them is materialized after the account is gone. Events
            // about their Collections are harmless (processing finds the Collection gone).
            await dbContext.NotificationEvents
                .Where(notificationEvent => notificationEvent.ActorUserId == userId
                    || notificationEvent.RecipientUserId == userId
                    || notificationEvent.SkipUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // PushDeviceRegistrations -> cascades any remaining NotificationDeliveries.
            await dbContext.PushDeviceRegistrations
                .Where(registration => registration.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // RepeatPurchases -> SetNulls any remaining Purchases.RepeatPurchaseId.
            await dbContext.RepeatPurchases
                .Where(repeatPurchase => repeatPurchase.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.Purchases
                .Where(purchase => purchase.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.RecentlyOpenedItems
                .Where(entry => entry.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Support inquiries and their answers are the deleted user's own content (UserId is NoAction). What the law requires
            // to be kept (complaints and disputes, the membership contract) is first copied, minimised, into retention.
            await RetainLegalRecordsAsync(userId, createdAtUtc, cancellationToken);
            await dbContext.SupportInquiries
                .Where(inquiry => inquiry.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Safety. A block is a relation that belongs to the two accounts: it goes when either is deleted. Reports are moderation
            // evidence and are NOT deleted with their reporter or their subject: the reporter's user id is cleared (the report stays,
            // anonymously) and so is the id of the person it was about. The terms acceptance lives on the user row and goes with it.
            // Retention of the remaining report rows is an open review item (docs/ugc-moderation.md, docs/data-retention.md).
            await dbContext.UserBlocks
                .Where(block => block.BlockerUserId == userId || block.BlockedUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);
            // Operator messages (이용 안내 / 신고 처리 결과) are the recipient's own inbox: they go with the account. The audit trail of what an
            // operator did stays in the admin audit log (ids only); the report keeps no words of the warning.
            await dbContext.ModerationNotices
                .Where(notice => notice.RecipientUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext.ContentReports
                .Where(report => report.ReporterUserId == userId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(report => report.ReporterUserId, (long?)null), cancellationToken);
            await dbContext.ContentReports
                .Where(report => report.TargetUserId == userId)
                // The snapshot is that person's own words, title or address: it goes with them; the report itself stays.
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(report => report.TargetUserId, (long?)null)
                        .SetProperty(report => report.SnapshotTitle, (string?)null)
                        .SetProperty(report => report.SnapshotUrl, (string?)null),
                    cancellationToken);
            await dbContext.ContentReports
                .Where(report => report.ReviewedByAdminUserId == userId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(report => report.ReviewedByAdminUserId, (long?)null), cancellationToken);

            // Billing. Deleting a Juple account does NOT cancel a store subscription, so its store purchases are DETACHED, not
            // deleted: UserId becomes null and DetachedAtUtc records when, keeping only the minimal identity (the token hash and its
            // sealed handle) needed to stop token reuse, reconcile with the store and allow a verified restore. The opaque Google
            // account id mapping is removed with the account. Nothing about the person remains on a purchase. (Detached purchases are
            // purged on schedule by the retention cleanup - see docs/data-retention.md.) billing.TrialLedger is untouched.
            await dbContext.GoogleAccountLinks
                .Where(link => link.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext.AppleAccountLinks
                .Where(link => link.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext.StorePurchases
                .Where(purchase => purchase.UserId == userId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(purchase => purchase.UserId, (long?)null)
                        .SetProperty(purchase => purchase.DetachedAtUtc, createdAtUtc)
                        .SetProperty(purchase => purchase.UpdatedAtUtc, createdAtUtc),
                    cancellationToken);

            // CollectionMergeOperations has NoAction FKs to both Users and Collections (see
            // CollectionMergeOperationConfiguration) - must be cleared before either delete below,
            // or a user who ever merged a Collection could never delete their account. Cascades
            // away any remaining CollectionMergeCreatedMemberships rows with it.
            await dbContext.CollectionMergeOperations
                .Where(operation => operation.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Collaboration rows referencing this user through NoAction FKs, in either direction
            // (as the invitee/member, or as the Owner who invited/added someone). Rows of this
            // user's own Collections would also go with the Collections cascade below; clearing
            // them explicitly here keeps the User delete free of FK blockers either way.
            await dbContext.CollectionInvitations
                .Where(invitation => invitation.InvitedUserId == userId || invitation.InvitedByUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.CollectionCollaborators
                .Where(collaborator => collaborator.UserId == userId || collaborator.CreatedByUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Links this user added to anyone's Collection (AddedByUserId is NoAction). Their own
            // Items' associations would also cascade with the Items delete below.
            await dbContext.CollectionItems
                .Where(membership => membership.AddedByUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Links this user proposed to anyone's Collection and still waiting (SubmittedByUserId is
            // NoAction); proposals to their own Collections would also cascade below.
            await dbContext.CollectionLinkSubmissions
                .Where(submission => submission.SubmittedByUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Join requests this user made to anyone's Collection (RequesterUserId is NoAction); requests to their own Collections cascade below.
            await dbContext.CollectionJoinRequests
                .Where(request => request.RequesterUserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // This user's comments on anyone's links (UserId is NoAction); comments on their own
            // Collections' links would also cascade below. Leaving a Collection does NOT remove a
            // comment - only deleting the account does.
            // Replies by other people to this user's comments keep their thread: the comment becomes a
            // placeholder with no author instead of being deleted, and replies that answered this person
            // forget who (ReplyToUserId is NoAction). Their hearts go first (UserId is NoAction).
            await dbContext.CollectionItemCommentLikes
                .Where(like => like.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext.CollectionItemComments
                .Where(comment => comment.ReplyToUserId == userId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(comment => comment.ReplyToUserId, (long?)null), cancellationToken);
            // Leaves first: a comment of theirs nobody answers goes for good; repeat until only those that others (or their own
            // placeholders) still answer are left - the thread's depth bounds the passes.
            while (await dbContext.CollectionItemComments
                .Where(comment => comment.UserId == userId
                    && !dbContext.CollectionItemComments.Any(reply => reply.ParentCommentId == comment.Id))
                .ExecuteDeleteAsync(cancellationToken) > 0)
            {
            }

            var deletedAtUtc = (timeProvider ?? TimeProvider.System).GetUtcNow();
            await dbContext.CollectionItemCommentLikes
                .Where(like => dbContext.CollectionItemComments.Any(comment => comment.Id == like.CommentId && comment.UserId == userId))
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext.CollectionItemComments
                .Where(comment => comment.UserId == userId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(comment => comment.Body, string.Empty)
                        .SetProperty(comment => comment.UserId, (long?)null)
                        .SetProperty(comment => comment.DeletedAtUtc, deletedAtUtc),
                    cancellationToken);

            // This user's emoji reactions on anyone's links (UserId is NoAction); reactions on their own
            // Collections' links would also cascade below.
            await dbContext.CollectionItemReactions
                .Where(reaction => reaction.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // This user's personal favorite marks, including on other people's Collections (marks on
            // their own Collections would also cascade with the Collections delete below).
            await dbContext.CollectionFavorites
                .Where(favorite => favorite.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // This user's personal locks on other people's Collections (locks on their own Collections would also cascade below).
            await dbContext.CollectionMemberLocks
                .Where(memberLock => memberLock.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // This user's own per-Collection notification settings, including on other people's
            // Collections (settings on their own Collections would also cascade below).
            await dbContext.CollectionNotificationPreferences
                .Where(preference => preference.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Friend requests and friendships in either direction; both private notes on each go
            // with them (Cascade). The other people's accounts and Collections are untouched -
            // unlike removing one friend, this clears every friendship of the deleted user.
            await dbContext.Friendships
                .Where(friendship => friendship.UserLowId == userId || friendship.UserHighId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Failed-unlock counters keyed to this user on other people's Collections (their own
            // Collections' counters cascade with the Collections delete).
            var userThrottleKey = $"u:{userId}";
            await dbContext.CollectionUnlockThrottles
                .Where(throttle => throttle.SubjectKey == userThrottleKey)
                .ExecuteDeleteAsync(cancellationToken);

            // This user's single Collection lock password (NoAction FK to Users).
            await dbContext.UserCollectionLockSettings
                .Where(settings => settings.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Collections -> cascades CollectionItems, CollectionShares, CollectionCollaborators,
            // CollectionInvitations, CollectionUnlockThrottles and other people's CollectionFavorites. This is what makes this user's
            // public share links stop resolving.
            await dbContext.Collections
                .Where(collection => collection.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // Items -> cascades ItemImages and any remaining CollectionItems/RecentlyOpenedItems.
            await dbContext.Items
                .Where(item => item.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // ItemSaveRequests.ItemId is a historical value, not an FK - order relative to Items
            // above does not matter.
            await dbContext.ItemSaveRequests
                .Where(request => request.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            // User -> cascades ExternalIdentities. Every other owned table has already been
            // emptied above, so this cannot violate any FK.
            await dbContext.Users
                .Where(user => user.Id == userId)
                .ExecuteDeleteAsync(cancellationToken);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return new AccountDeletionResult(cleanupTask.Id, entraTask?.Id, appleRevocationIds, hadAppleSignIn);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            throw;
        }
    }

    /// <summary>
    /// Google / Apple sign-in data, in the same transaction as the account: every session ends with it, and a provider token waiting
    /// to be revoked is detached (not deleted) so the revocation cannot be lost. The trial ledger is deliberately untouched.
    /// </summary>
    private async Task<(IReadOnlyList<long> RevocationIds, bool HadApple)> DeleteSignInDataAsync(long userId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var subjects = (await dbContext.ExternalIdentities.AsNoTracking()
            .Where(identity => identity.UserId == userId && identity.TenantId == JupleIdentity.TenantId)
            .Select(identity => identity.ObjectId)
            .ToListAsync(cancellationToken))
            .Select(objectId => objectId.ToString("D"))
            .ToList();
        if (subjects.Count > 0)
        {
            await dbContext.Set<JupleOAuthToken>().Where(token => subjects.Contains(token.Subject!)).ExecuteDeleteAsync(cancellationToken);
            await dbContext.Set<JupleOAuthSession>().Where(session => subjects.Contains(session.Subject!)).ExecuteDeleteAsync(cancellationToken);
        }

        var revocationIds = new List<long>();
        var social = await dbContext.SocialIdentities.AsNoTracking()
            .Where(identity => identity.UserId == userId)
            .Select(identity => new { identity.Id, identity.Provider, identity.Subject })
            .SingleOrDefaultAsync(cancellationToken);
        if (social is not null)
        {
            var subjectHash = SocialAccountStore.SubjectHash(social.Provider, social.Subject);
            revocationIds = await dbContext.ProviderTokens.Where(token => token.SocialIdentityId == social.Id)
                .Select(token => token.Id).ToListAsync(cancellationToken);
            await dbContext.ProviderTokens.Where(token => token.SocialIdentityId == social.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(token => token.SocialIdentityId, (long?)null)
                    .SetProperty(token => token.SubjectHash, subjectHash)
                    .SetProperty(token => token.RevocationRequestedAtUtc, nowUtc), cancellationToken);
        }

        // A handled notification keeps no link to a deleted account.
        await dbContext.ProviderEvents.Where(seen => seen.ReviewUserId == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(seen => seen.ReviewUserId, (long?)null)
                .SetProperty(seen => seen.ReviewResolvedAtUtc, seen => seen.ReviewResolvedAtUtc ?? nowUtc)
                .SetProperty(seen => seen.ReviewResolution, seen => seen.ReviewResolution ?? ProviderReviewResolutions.AccountDeleted), cancellationToken);
        await dbContext.AuthFlows.Where(flow => flow.UserId == userId || flow.ResultUserId == userId).ExecuteDeleteAsync(cancellationToken);
        await dbContext.SocialIdentities.Where(identity => identity.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        return (revocationIds, social?.Provider == IdentityProvider.Apple);
    }

    private async Task RetainLegalRecordsAsync(long userId, DateTimeOffset deletedAtUtc, CancellationToken cancellationToken)
    {
        var publicCode = await dbContext.Users.Where(user => user.Id == userId)
            .Select(user => user.PublicCode).SingleOrDefaultAsync(cancellationToken);
        if (publicCode is null)
        {
            return;
        }

        var heldInquiryIds = await dbContext.LegalHolds.AsNoTracking()
            .Where(hold => hold.RecordType == LegalHold.SupportInquiry && hold.ReleasedAtUtc == null)
            .Select(hold => hold.RecordId)
            .Where(id => dbContext.SupportInquiries.Any(inquiry => inquiry.Id == id && inquiry.UserId == userId))
            .ToListAsync(cancellationToken);
        var inquiries = await dbContext.SupportInquiries.AsNoTracking()
            .Where(inquiry => inquiry.UserId == userId)
            .ToListAsync(cancellationToken);

        var retained = new List<(LegalRecord Record, bool Held)>();
        foreach (var inquiry in inquiries)
        {
            var held = heldInquiryIds.Contains(inquiry.Id);
            var retainUntil = (inquiry.AnsweredAtUtc ?? deletedAtUtc).AddYears(LegalRecord.ComplaintYears);
            // Classified as general goes with the account. Not classified yet is kept apart for an Owner to decide, with no automatic
            // purge: deleting it now could destroy a complaint, and the deletion itself never waits for that decision.
            if (!held && (inquiry.IsConsumerDispute == false || (inquiry.IsConsumerDispute == true && retainUntil <= deletedAtUtc)))
            {
                continue;
            }

            var category = LegalRecordCategory.ComplaintOrDispute;
            if (!held && inquiry.IsConsumerDispute is null)
            {
                category = LegalRecordCategory.UnclassifiedInquiry;
            }

            // The words and the dates only: no diagnostics, device, locale, translations or internal ids of the person.
            var payload = JsonSerializer.Serialize(new
            {
                type = inquiry.Type.ToString(),
                content = inquiry.Content,
                answer = inquiry.Answer,
                createdAtUtc = inquiry.CreatedAtUtc,
                answeredAtUtc = inquiry.AnsweredAtUtc,
            });
            retained.Add((new LegalRecord(category, LegalRecord.SupportInquirySource, inquiry.Id,
                publicCode, payload, deletedAtUtc, retainUntil), held));
        }

        // A report under a hold is evidence of an open matter: it would otherwise lose who it concerned below.
        var heldReports = await dbContext.ContentReports.AsNoTracking()
            .Where(report => (report.ReporterUserId == userId || report.TargetUserId == userId)
                && dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.ContentReport && hold.RecordId == report.Id && hold.ReleasedAtUtc == null))
            .ToListAsync(cancellationToken);
        foreach (var report in heldReports)
        {
            var notices = await dbContext.ModerationNotices.AsNoTracking()
                .Where(notice => notice.ReportId == report.Id)
                .Select(notice => new { notice.Kind, notice.Reason, notice.Guidance, notice.CreatedAtUtc })
                .ToListAsync(cancellationToken);
            var payload = JsonSerializer.Serialize(new
            {
                targetType = report.TargetType.ToString(),
                reason = report.Reason.ToString(),
                details = report.Details,
                status = report.Status.ToString(),
                resolution = report.Resolution,
                snapshotTitle = report.SnapshotTitle,
                snapshotUrl = report.SnapshotUrl,
                createdAtUtc = report.CreatedAtUtc,
                subjectWasReporter = report.ReporterUserId == userId,
                notices,
            });
            retained.Add((new LegalRecord(LegalRecordCategory.ComplaintOrDispute, LegalRecord.ContentReportSource, report.Id,
                publicCode, payload, deletedAtUtc, deletedAtUtc.AddYears(LegalRecord.ComplaintYears)), true));
        }

        // A member who bought the membership: the contract record. The payment facts are not copied - they stay in the
        // detached billing.StorePurchases rows this record names.
        var purchases = await dbContext.StorePurchases.AsNoTracking()
            .Where(purchase => purchase.UserId == userId)
            .Select(purchase => new { purchase.Id, purchase.AccessEndsAtUtc })
            .ToListAsync(cancellationToken);
        if (purchases.Count > 0)
        {
            var terms = await dbContext.Users.Where(user => user.Id == userId)
                .Select(user => new { user.AcceptedTermsVersion, user.TermsAcceptedAtUtc })
                .SingleAsync(cancellationToken);
            var lastAccess = purchases.Max(purchase => purchase.AccessEndsAtUtc) ?? deletedAtUtc;
            var payload = JsonSerializer.Serialize(new
            {
                termsVersion = terms.AcceptedTermsVersion,
                termsAcceptedAtUtc = terms.TermsAcceptedAtUtc,
                storePurchaseIds = purchases.Select(purchase => purchase.Id).ToArray(),
                accountDeletedAtUtc = deletedAtUtc,
            });
            retained.Add((new LegalRecord(LegalRecordCategory.ContractAndPayment, LegalRecord.SubscriptionSource, purchases.Max(purchase => purchase.Id),
                publicCode, payload, deletedAtUtc, (lastAccess > deletedAtUtc ? lastAccess : deletedAtUtc).AddYears(LegalRecord.ContractYears)), false));
        }

        if (retained.Count == 0)
        {
            return;
        }

        dbContext.LegalRecords.AddRange(retained.Select(entry => entry.Record));
        await dbContext.SaveChangesAsync(cancellationToken);

        // A hold follows the words to where they are kept now.
        foreach (var (record, _) in retained.Where(entry => entry.Held))
        {
            var heldType = record.SourceType == LegalRecord.ContentReportSource ? LegalHold.ContentReport : LegalHold.SupportInquiry;
            var hold = await dbContext.LegalHolds.SingleAsync(
                candidate => candidate.RecordType == heldType && candidate.RecordId == record.SourceId && candidate.ReleasedAtUtc == null,
                cancellationToken);
            dbContext.LegalHolds.Add(new LegalHold(LegalHold.LegalRecordType, record.Id, hold.Reason, hold.CreatedByAdminUserId, deletedAtUtc));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
