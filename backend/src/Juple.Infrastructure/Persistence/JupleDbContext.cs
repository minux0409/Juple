using Juple.Domain.Collections;
using Juple.Domain.Friends;
using Juple.Domain.Identity;
using Juple.Domain.Images;
using Juple.Infrastructure.Identity;
using Juple.Domain.Items;
using Juple.Domain.Notifications;
using Juple.Domain.Purchases;
using Juple.Domain.Push;
using Juple.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Persistence;

public sealed class JupleDbContext(DbContextOptions<JupleDbContext> options) : DbContext(options)
{
    public DbSet<Juple.Domain.Notices.Notice> Notices => Set<Juple.Domain.Notices.Notice>();
    public DbSet<Juple.Domain.Notices.NoticeRead> NoticeReads => Set<Juple.Domain.Notices.NoticeRead>();

    public DbSet<User> Users => Set<User>();
    public DbSet<AccountContentTransfer> AccountContentTransfers => Set<AccountContentTransfer>();
    public DbSet<AccountContentTransferChange> AccountContentTransferChanges => Set<AccountContentTransferChange>();

    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();

    public DbSet<SocialIdentity> SocialIdentities => Set<SocialIdentity>();

    public DbSet<ProviderToken> ProviderTokens => Set<ProviderToken>();

    public DbSet<AuthFlow> AuthFlows => Set<AuthFlow>();

    public DbSet<ProviderEvent> ProviderEvents => Set<ProviderEvent>();

    public DbSet<Item> Items => Set<Item>();

    public DbSet<ItemSaveRequest> ItemSaveRequests => Set<ItemSaveRequest>();

    public DbSet<RecentlyOpenedItem> RecentlyOpenedItems => Set<RecentlyOpenedItem>();

    public DbSet<ItemImage> ItemImages => Set<ItemImage>();

    public DbSet<InstagramMetadataRetryTask> InstagramMetadataRetryTasks => Set<InstagramMetadataRetryTask>();

    public DbSet<AccountDeletionBlobCleanup> AccountDeletionBlobCleanups => Set<AccountDeletionBlobCleanup>();

    public DbSet<Purchase> Purchases => Set<Purchase>();

    public DbSet<RepeatPurchase> RepeatPurchases => Set<RepeatPurchase>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<CollectionItem> CollectionItems => Set<CollectionItem>();

    public DbSet<CollectionLinkSubmission> CollectionLinkSubmissions => Set<CollectionLinkSubmission>();

    public DbSet<CollectionItemReaction> CollectionItemReactions => Set<CollectionItemReaction>();

    public DbSet<CollectionItemComment> CollectionItemComments => Set<CollectionItemComment>();
    public DbSet<CollectionItemCommentLike> CollectionItemCommentLikes => Set<CollectionItemCommentLike>();

    public DbSet<CollectionShare> CollectionShares => Set<CollectionShare>();
    public DbSet<CollectionJoinRequest> CollectionJoinRequests => Set<CollectionJoinRequest>();

    public DbSet<CollectionCollaborator> CollectionCollaborators => Set<CollectionCollaborator>();

    public DbSet<CollectionInvitation> CollectionInvitations => Set<CollectionInvitation>();

    public DbSet<CollectionFavorite> CollectionFavorites => Set<CollectionFavorite>();

    public DbSet<CollectionMemberLock> CollectionMemberLocks => Set<CollectionMemberLock>();

    public DbSet<Friendship> Friendships => Set<Friendship>();

    public DbSet<FriendshipNote> FriendshipNotes => Set<FriendshipNote>();

    public DbSet<CollectionUnlockThrottle> CollectionUnlockThrottles => Set<CollectionUnlockThrottle>();

    public DbSet<UserCollectionLockSettings> UserCollectionLockSettings => Set<UserCollectionLockSettings>();

    public DbSet<CollectionSharePassword> CollectionSharePasswords => Set<CollectionSharePassword>();

    public DbSet<CollectionMergeOperation> CollectionMergeOperations => Set<CollectionMergeOperation>();

    public DbSet<CollectionMergeCreatedMembership> CollectionMergeCreatedMemberships => Set<CollectionMergeCreatedMembership>();

    public DbSet<CollectionNotificationPreference> CollectionNotificationPreferences => Set<CollectionNotificationPreference>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();

    public DbSet<NotificationEvent> NotificationEvents => Set<NotificationEvent>();

    public DbSet<PushDeviceRegistration> PushDeviceRegistrations => Set<PushDeviceRegistration>();

    public DbSet<Juple.Domain.Support.SupportInquiry> SupportInquiries => Set<Juple.Domain.Support.SupportInquiry>();

    public DbSet<Juple.Domain.Admin.AdminUser> AdminUsers => Set<Juple.Domain.Admin.AdminUser>();

    public DbSet<Juple.Domain.Admin.AdminIdentity> AdminIdentities => Set<Juple.Domain.Admin.AdminIdentity>();

    public DbSet<Juple.Domain.Retention.LegalRecord> LegalRecords => Set<Juple.Domain.Retention.LegalRecord>();
    public DbSet<Juple.Domain.Retention.LegalHold> LegalHolds => Set<Juple.Domain.Retention.LegalHold>();
    public DbSet<Juple.Domain.Admin.AdminAuditLog> AdminAuditLogs => Set<Juple.Domain.Admin.AdminAuditLog>();

    public DbSet<Juple.Domain.Admin.MemberDeletionRequest> MemberDeletionRequests => Set<Juple.Domain.Admin.MemberDeletionRequest>();

    public DbSet<Juple.Domain.Admin.MobileVersionPolicySetting> MobileVersionPolicySettings => Set<Juple.Domain.Admin.MobileVersionPolicySetting>();

    public DbSet<Juple.Domain.Analytics.UserDailyActivity> UserDailyActivities => Set<Juple.Domain.Analytics.UserDailyActivity>();
    public DbSet<Juple.Domain.Analytics.UserDailyActivityKst> UserDailyActivitiesKst => Set<Juple.Domain.Analytics.UserDailyActivityKst>();

    public DbSet<Juple.Domain.Safety.ContentReport> ContentReports => Set<Juple.Domain.Safety.ContentReport>();

    public DbSet<Juple.Domain.Safety.UserBlock> UserBlocks => Set<Juple.Domain.Safety.UserBlock>();

    public DbSet<Juple.Domain.Safety.ShareRestriction> ShareRestrictions => Set<Juple.Domain.Safety.ShareRestriction>();

    public DbSet<Juple.Domain.Safety.ModerationNotice> ModerationNotices => Set<Juple.Domain.Safety.ModerationNotice>();

    public DbSet<Juple.Domain.Billing.TrialLedgerEntry> TrialLedger => Set<Juple.Domain.Billing.TrialLedgerEntry>();

    public DbSet<Juple.Domain.Billing.StorePurchase> StorePurchases => Set<Juple.Domain.Billing.StorePurchase>();

    public DbSet<Juple.Domain.Billing.StoreEvent> StoreEvents => Set<Juple.Domain.Billing.StoreEvent>();

    public DbSet<Juple.Domain.Billing.GoogleAccountLink> GoogleAccountLinks => Set<Juple.Domain.Billing.GoogleAccountLink>();

    public DbSet<Juple.Domain.Billing.AppleAccountLink> AppleAccountLinks => Set<Juple.Domain.Billing.AppleAccountLink>();

    public DbSet<DataExportLink> DataExportLinks => Set<DataExportLink>();
    public DbSet<Juple.Domain.Expenses.Expense> Expenses => Set<Juple.Domain.Expenses.Expense>();
    public DbSet<Juple.Domain.Expenses.ExpenseAttachment> ExpenseAttachments => Set<Juple.Domain.Expenses.ExpenseAttachment>();
    public DbSet<Juple.Domain.Expenses.ExpenseRecurringSchedule> ExpenseRecurringSchedules => Set<Juple.Domain.Expenses.ExpenseRecurringSchedule>();
    public DbSet<Juple.Domain.Expenses.ExpenseAuditLog> ExpenseAuditLogs => Set<Juple.Domain.Expenses.ExpenseAuditLog>();
    public DbSet<Juple.Domain.Expenses.ExpenseSyncRun> ExpenseSyncRuns => Set<Juple.Domain.Expenses.ExpenseSyncRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Juple's own authorization server (identity.OAuth*). In the model even while the feature is off, so schema and code agree.
        modelBuilder.UseOpenIddict<JupleOAuthClient, JupleOAuthSession, JupleOAuthScope, JupleOAuthToken, long>();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(JupleDbContext).Assembly);
    }
}
