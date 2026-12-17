using Juple.Application.Admin;
using Juple.Application.Retention;
using Juple.Domain.Admin;
using Juple.Domain.Billing;
using Juple.Domain.Retention;
using Juple.Domain.Safety;
using Juple.Domain.Support;
using Juple.Domain.Users;
using Juple.Infrastructure.Admin;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Retention;
using Juple.Infrastructure.Users.DeleteAccount;
using Juple.IntegrationTests.TestSupport;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Retention;

public sealed class LegalRetentionIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private string _connectionString = null!;
    private JupleDbContext _db = null!;
    private readonly List<long> _userIds = [];
    private readonly List<string> _publicCodes = [];
    private readonly long _adminId = Random.Shared.NextInt64(1_000_000_000, long.MaxValue / 2);

    public Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set for integration tests.");
        _db = NewContext();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await using var db = NewContext();
        foreach (var userId in _userIds)
        {
            await db.LegalHolds.Where(hold => db.SupportInquiries.Any(inquiry => inquiry.UserId == userId && inquiry.Id == hold.RecordId)).ExecuteDeleteAsync();
            await new AccountDeletionStore(db).DeleteAllDataAsync(userId, $"test/legal/{userId}/", Now);
        }

        await db.LegalHolds.Where(hold => hold.CreatedByAdminUserId == _adminId).ExecuteDeleteAsync();
        await db.LegalRecords.Where(record => _publicCodes.Contains(record.SubjectPublicCode)).ExecuteDeleteAsync();
        await db.AdminAuditLogs.Where(log => log.AdminUserId == _adminId).PurgeAsync(db);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM images.AccountDeletionBlobCleanups WHERE BlobPrefix LIKE 'test/legal/%'");
        await _db.DisposeAsync();
    }

    private JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private async Task<User> NewUserAsync()
    {
        var user = new User("en-US", "UTC", null, Now, Now);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        _userIds.Add(user.Id);
        _publicCodes.Add(user.PublicCode);
        return user;
    }

    private async Task<SupportInquiry> NewInquiryAsync(long userId, SupportInquiryType type, string content, DateTimeOffset? answeredAt = null, bool? dispute = null)
    {
        var created = (answeredAt ?? Now).AddDays(-1);
        var inquiry = new SupportInquiry(userId, Guid.NewGuid(), type, content,
            new SupportInquiryDiagnostics("1.0.10", "51", "android", "16", "Secret Device", "ko-KR"), created);
        inquiry.ClassifyAsConsumerDispute(dispute);
        if (answeredAt is { } at)
        {
            inquiry.RecordAnswer("answer to " + content, at);
        }

        _db.SupportInquiries.Add(inquiry);
        await _db.SaveChangesAsync();
        return inquiry;
    }

    [Fact]
    public async Task Deletion_KeepsOnlyComplaintsAndTheContract_WithoutDeviceOrAccountData()
    {
        var user = await NewUserAsync();
        await NewInquiryAsync(user.Id, SupportInquiryType.Subscription, "charged twice", Now.AddDays(-10), dispute: true);
        await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "marked as a complaint", dispute: true);
        await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "just a bug", Now.AddDays(-10));
        await NewInquiryAsync(user.Id, SupportInquiryType.Subscription, "decided general", Now.AddDays(-10), dispute: false);
        await NewInquiryAsync(user.Id, SupportInquiryType.Subscription, "a subscription question, not classified", Now.AddDays(-10));
        await NewInquiryAsync(user.Id, SupportInquiryType.Subscription, "older than three years", Now.AddYears(-4), dispute: true);
        var purchase = new StorePurchase(user.Id, StoreSource.GooglePlay, "juple_monthly",
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32), [1, 2, 3], Now);
        _db.StorePurchases.Add(purchase);
        await _db.SaveChangesAsync();

        await new AccountDeletionStore(NewContext()).DeleteAllDataAsync(user.Id, $"test/legal/{user.Id}/", Now);

        await using var db = NewContext();
        var records = await db.LegalRecords.AsNoTracking().Where(record => record.SubjectPublicCode == user.PublicCode).ToListAsync();
        var complaints = records.Where(record => record.Category == LegalRecordCategory.ComplaintOrDispute).ToList();
        Assert.Equal(2, complaints.Count);
        // Not classified: kept apart for a bounded time, whatever its type. Classified general ones are not among these.
        var pending = records.Where(record => record.Category == LegalRecordCategory.UnclassifiedInquiry).ToList();
        Assert.Equal(2, pending.Count);
        Assert.DoesNotContain(records, record => record.PayloadJson.Contains("decided general"));
        Assert.Contains(complaints, record => record.PayloadJson.Contains("charged twice"));
        Assert.Contains(complaints, record => record.PayloadJson.Contains("marked as a complaint"));
        Assert.All(complaints, record => Assert.DoesNotContain("Secret Device", record.PayloadJson));
        var contract = Assert.Single(records, record => record.Category == LegalRecordCategory.ContractAndPayment);
        Assert.Contains(purchase.Id.ToString(), contract.PayloadJson);
        Assert.True(contract.RetainUntilUtc >= Now.AddYears(LegalRecord.ContractYears).AddMinutes(-1));
        // Member data is gone; the purchase is detached, not copied.
        Assert.False(await db.SupportInquiries.AnyAsync(inquiry => inquiry.UserId == user.Id));
        Assert.False(await db.Users.AnyAsync(candidate => candidate.Id == user.Id));
        Assert.Null((await db.StorePurchases.AsNoTracking().SingleAsync(row => row.Id == purchase.Id)).UserId);
        await db.StorePurchases.Where(row => row.Id == purchase.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Deletion_OfAHeldInquiry_KeepsItAndMovesTheHold()
    {
        var user = await NewUserAsync();
        var inquiry = await NewInquiryAsync(user.Id, SupportInquiryType.Other, "under dispute");
        await new AdminRecordRetentionStore(NewContext()).PlaceHoldAsync(_adminId, LegalHold.SupportInquiry, inquiry.Id, "open dispute", Now);

        await new AccountDeletionStore(NewContext()).DeleteAllDataAsync(user.Id, $"test/legal/{user.Id}/", Now);

        await using var db = NewContext();
        var record = await db.LegalRecords.SingleAsync(candidate => candidate.SubjectPublicCode == user.PublicCode);
        Assert.True(await db.LegalHolds.AnyAsync(hold => hold.RecordType == LegalHold.LegalRecordType && hold.RecordId == record.Id && hold.ReleasedAtUtc == null));
        // Held: an expiry far in the future still does not remove it.
        var removed = await new RetentionStore(db).DeleteExpiredLegalRecordsAsync(Now.AddYears(20), 10_000);
        Assert.True(await NewContext().LegalRecords.AnyAsync(candidate => candidate.Id == record.Id), $"held record removed ({removed})");
    }

    [Fact]
    public async Task UnclassifiedRecords_AreClassifiedOnce_AndExpireUnlessHeld()
    {
        var user = await NewUserAsync();
        await NewInquiryAsync(user.Id, SupportInquiryType.Subscription, "to dispute", Now.AddDays(-10));
        await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "to general");
        await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "left undecided");
        await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "undecided and held");
        await new AccountDeletionStore(NewContext()).DeleteAllDataAsync(user.Id, $"test/legal/{user.Id}/", Now);

        var reads = new AdminRetentionReadStore(NewContext());
        var listed = await reads.ListRecordsAsync("unclassified", user.PublicCode.ToLowerInvariant(), null, 50);
        Assert.Equal(4, listed.Count);
        Assert.All(listed, item => Assert.Equal(item.CreatedAtUtc.AddDays(LegalRecord.UnclassifiedReviewDays), item.ReviewDueAtUtc));
        async Task<long> IdOf(string words) => (await NewContext().LegalRecords.AsNoTracking()
            .SingleAsync(record => record.SubjectPublicCode == user.PublicCode && record.PayloadJson.Contains(words))).Id;
        var (dispute, general, undecided, held) = (await IdOf("to dispute"), await IdOf("to general"), await IdOf("left undecided"), await IdOf("undecided and held"));
        var store = new AdminRecordRetentionStore(NewContext());
        await store.PlaceHoldAsync(_adminId, LegalHold.LegalRecordType, held, "open dispute", Now);

        Assert.Equal(AdminRecordClassification.Done, await store.ClassifyRecordAsync(_adminId, dispute, true, Now));
        Assert.Equal(AdminRecordClassification.NotUnclassified, await store.ClassifyRecordAsync(_adminId, dispute, false, Now));
        Assert.Equal(AdminRecordClassification.Done, await store.ClassifyRecordAsync(_adminId, general, false, Now));
        Assert.Equal(AdminRecordClassification.NotFound, await store.ClassifyRecordAsync(_adminId, general, false, Now));
        Assert.Equal(AdminRecordClassification.Held, await store.ClassifyRecordAsync(_adminId, held, false, Now));

        var kept = await NewContext().LegalRecords.AsNoTracking().SingleAsync(record => record.Id == dispute);
        Assert.Equal(LegalRecordCategory.ComplaintOrDispute, kept.Category);
        Assert.True(kept.RetainUntilUtc >= Now.AddDays(-10).AddYears(LegalRecord.ComplaintYears).AddMinutes(-1));

        await new RetentionStore(NewContext()).DeleteExpiredLegalRecordsAsync(Now.AddYears(20), 10_000);
        var left = await NewContext().LegalRecords.Where(record => record.SubjectPublicCode == user.PublicCode).Select(record => record.Id).ToListAsync();
        Assert.Contains(undecided, left); // never purged while unclassified, however old
        Assert.DoesNotContain(dispute, left); // classified: its own 3 years have passed
        Assert.Contains(held, left);
    }

    [Fact]
    public async Task UnclassifiedInquiryOfAMember_IsNeverPurged_UntilClassified()
    {
        var user = await NewUserAsync();
        var open = await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "unclassified old", Now.AddYears(-5));
        var general = await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "general old", Now.AddYears(-5), dispute: false);
        await new RetentionStore(NewContext()).DeleteProcessedInquiriesAsync(Now.AddYears(-1), Now.AddYears(-3), 10_000);
        var left = await NewContext().SupportInquiries.Where(inquiry => inquiry.UserId == user.Id).Select(inquiry => inquiry.Id).ToListAsync();
        Assert.Contains(open.Id, left);
        Assert.DoesNotContain(general.Id, left);
    }

    [Fact]
    public async Task PurchaseLookup_FindsADeletedMembersContract_ByAnyRenewalOrderId_OrAppStoreOriginalId()
    {
        var user = await NewUserAsync();
        var digits = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString();
        var google = new StorePurchase(user.Id, StoreSource.GooglePlay, "juple_monthly",
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32), [1], Now);
        var apple = new StorePurchase(user.Id, StoreSource.AppStore, "juple_monthly",
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(digits)), [1], Now);
        _db.StorePurchases.AddRange(google, apple);
        await _db.SaveChangesAsync();
        _db.Entry(google).Property(purchase => purchase.StoreOrderReference).CurrentValue = $"GPA.{digits}..4";
        await _db.SaveChangesAsync();
        await new AccountDeletionStore(NewContext()).DeleteAllDataAsync(user.Id, $"test/legal/{user.Id}/", Now);

        var reads = new AdminRetentionReadStore(NewContext());
        var byOrder = Assert.Single(await reads.LookupPurchasesAsync($"GPA.{digits}..1", 10));
        Assert.Equal(google.Id, byOrder.PurchaseId);
        Assert.Null(byOrder.JupleId);
        Assert.NotNull(byOrder.LegalRecordId);
        var byTransaction = Assert.Single(await reads.LookupPurchasesAsync(digits, 10));
        Assert.Equal((apple.Id, byOrder.LegalRecordId), (byTransaction.PurchaseId, byTransaction.LegalRecordId));
        Assert.Empty(await reads.LookupPurchasesAsync("GPA.0000-none", 10));
        await NewContext().StorePurchases.Where(row => row.Id == google.Id || row.Id == apple.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task ProcessedInquiryPurge_FollowsTheClassAndSkipsHeldAndUnanswered()
    {
        var user = await NewUserAsync();
        var general = await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "old general", Now.AddYears(-2), dispute: false);
        var dispute = await NewInquiryAsync(user.Id, SupportInquiryType.Subscription, "old dispute", Now.AddYears(-2), dispute: true);
        var held = await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "old held", Now.AddYears(-2), dispute: false);
        var unanswered = await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "never answered");
        await new AdminRecordRetentionStore(NewContext()).PlaceHoldAsync(_adminId, LegalHold.SupportInquiry, held.Id, "keep", Now);

        await new RetentionStore(NewContext()).DeleteProcessedInquiriesAsync(Now.AddYears(-1), Now.AddYears(-3), 10_000);

        var left = await NewContext().SupportInquiries.Where(inquiry => inquiry.UserId == user.Id).Select(inquiry => inquiry.Id).ToListAsync();
        Assert.DoesNotContain(general.Id, left);
        Assert.Contains(dispute.Id, left);
        Assert.Contains(held.Id, left);
        Assert.Contains(unanswered.Id, left);
    }

    [Fact]
    public async Task ClosedReportPurge_RemovesOnlyOldClosedReports()
    {
        var reporter = await NewUserAsync();
        var target = await NewUserAsync();
        ContentReport Report(ReportStatus? close, DateTimeOffset at)
        {
            var report = new ContentReport(reporter.Id, ReportTargetType.User, target.Id, target.Id, null, ReportReason.Spam, null, at);
            if (close is { } status)
            {
                report.Review(status, _adminId, null, at);
            }

            _db.ContentReports.Add(report);
            return report;
        }

        var old = Report(ReportStatus.Dismissed, Now.AddYears(-4));
        var recent = Report(ReportStatus.Actioned, Now.AddYears(-1));
        var open = Report(null, Now.AddYears(-4));
        await _db.SaveChangesAsync();

        await new RetentionStore(NewContext()).DeleteClosedReportsAsync(Now.AddYears(-3), 10_000);

        var left = await NewContext().ContentReports.Where(report => report.Id == old.Id || report.Id == recent.Id || report.Id == open.Id)
            .Select(report => report.Id).ToListAsync();
        Assert.Equal(new[] { recent.Id, open.Id }.Order(), left.Order());
        await NewContext().ContentReports.Where(report => report.Id == recent.Id || report.Id == open.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task AuditRecords_CannotBeChangedOrDeleted_ExceptByThePurge()
    {
        var log = new AdminAuditLog(_adminId, "pii.test", "User", "1", null, Now.AddYears(-3));
        var held = new AdminAuditLog(_adminId, "pii.test", "User", "2", null, Now.AddYears(-3));
        _db.AdminAuditLogs.AddRange(log, held);
        await _db.SaveChangesAsync();

        await using var db = NewContext();
        await Assert.ThrowsAsync<SqlException>(() => db.AdminAuditLogs.Where(row => row.Id == log.Id).ExecuteDeleteAsync());
        await Assert.ThrowsAsync<SqlException>(() => db.AdminAuditLogs.Where(row => row.Id == log.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Detail, "changed")));

        await new AdminRecordRetentionStore(NewContext()).PlaceHoldAsync(_adminId, LegalHold.AdminAuditLog, held.Id, "keep", Now);
        await new RetentionStore(NewContext()).DeleteAdminAuditLogsAsync(Now.AddYears(-2), 10_000);

        Assert.False(await NewContext().AdminAuditLogs.AnyAsync(row => row.Id == log.Id));
        Assert.True(await NewContext().AdminAuditLogs.AnyAsync(row => row.Id == held.Id));
        // The permission ended with the purge: the same connection pool cannot delete afterwards.
        await Assert.ThrowsAsync<SqlException>(() => NewContext().AdminAuditLogs.Where(row => row.Id == held.Id).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Deletion_OfAHeldReport_KeepsTheEvidenceBeforeAnonymising()
    {
        var reporter = await NewUserAsync();
        var target = await NewUserAsync();
        var report = new ContentReport(reporter.Id, ReportTargetType.User, target.Id, target.Id, null, ReportReason.Harassment, "what happened", Now, "their title", null);
        _db.ContentReports.Add(report);
        await _db.SaveChangesAsync();
        await new AdminRecordRetentionStore(NewContext()).PlaceHoldAsync(_adminId, LegalHold.ContentReport, report.Id, "police request", Now);

        await new AccountDeletionStore(NewContext()).DeleteAllDataAsync(target.Id, $"test/legal/{target.Id}/", Now);

        await using var db = NewContext();
        var record = await db.LegalRecords.SingleAsync(candidate => candidate.SubjectPublicCode == target.PublicCode);
        Assert.Equal(LegalRecord.ContentReportSource, record.SourceType);
        Assert.Contains("their title", record.PayloadJson);
        Assert.True(await db.LegalHolds.AnyAsync(hold => hold.RecordType == LegalHold.LegalRecordType && hold.RecordId == record.Id));
        await db.ContentReports.Where(candidate => candidate.Id == report.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Views_ShowWhatIsKeptHeldAndEligible_AndTheJobsOwnRun()
    {
        var user = await NewUserAsync();
        var unclassified = await NewInquiryAsync(user.Id, SupportInquiryType.Subscription, "unclassified", Now.AddDays(-5));
        var old = await NewInquiryAsync(user.Id, SupportInquiryType.Bug, "eligible", Now.AddYears(-2), dispute: false);
        var cutoffs = OperationalPurgeCutoffs.From(new RetentionOptions(), Now);
        var store = new RetentionStore(NewContext());
        var before = (await store.CountOperationalEligibleAsync(cutoffs)).Single(row => row.Category == "processedInquiries").Eligible;
        var hold = await new AdminRecordRetentionStore(NewContext()).PlaceHoldAsync(_adminId, LegalHold.SupportInquiry, old.Id, "keep", Now);
        var after = (await new RetentionStore(NewContext()).CountOperationalEligibleAsync(cutoffs)).Single(row => row.Category == "processedInquiries").Eligible;
        Assert.Equal(before - 1, after);

        var reads = new AdminRetentionReadStore(NewContext());
        Assert.Contains(await reads.ListUnclassifiedSubscriptionInquiriesAsync(500), row => row.InquiryId == unclassified.Id);
        Assert.Equal(hold, (await reads.GetInquiryRetentionAsync(old.Id))!.OpenHoldId);
        Assert.Contains(await reads.ListHoldsAsync(openOnly: true, null, null, null, 500), row => row.Id == hold && row.Reason == "keep");
        await new AdminRecordRetentionStore(NewContext()).ReleaseHoldAsync(_adminId, hold, Now);
        Assert.DoesNotContain(await new AdminRetentionReadStore(NewContext()).ListHoldsAsync(openOnly: true, null, null, null, 500), row => row.Id == hold);
        Assert.Contains(await new AdminRetentionReadStore(NewContext()).ListHoldsAsync(openOnly: false, null, null, null, 500), row => row.Id == hold && row.ReleasedAtUtc != null);
        Assert.Contains(await new AdminRetentionReadStore(NewContext()).ListAuditLogsAsync("retention.hold", null, null, 500),
            row => row.AdminUserId == _adminId && row.Action == "retention.hold.released");

        var at = DateTimeOffset.UtcNow;
        await new RetentionStore(NewContext()).RecordRunAsync(at, operationalPurgeEnabled: false, purged: 3, hasFailures: false);
        var run = await new AdminRetentionReadStore(NewContext()).GetLastRunAsync();
        Assert.Equal("operationalPurge=off;purged=3;failures=no", run!.Detail);
        await using var cleanup = NewContext();
        await cleanup.AdminAuditLogs.Where(log => log.Action == RetentionRun.Action && log.CreatedAtUtc == at).PurgeAsync(cleanup);
    }

    [Fact]
    public void OperationalPurge_IsOffByDefault()
    {
        var options = new RetentionOptions();
        Assert.False(options.OperationalPurgeEnabled);
        Assert.Equal((1, 3, 3, 3, 2), (options.GeneralInquiryYears, options.ReportYears, options.ContentTransferYears, options.DeletionRecordYears, options.AdminAuditYears));
    }
}
