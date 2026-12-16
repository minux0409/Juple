using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Users.ContentTransfer;

public sealed class AccountContentTransferOptions
{
    /// <summary>How long a Running transfer is considered alive without a heartbeat; recovery refuses to touch a live one.</summary>
    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How long Execute / Rollback wait for the changes already under way on either account to finish. It is a give-up limit, not a pause:
    /// the run starts as soon as they have finished, and stops without changing anything when they have not.
    /// </summary>
    public TimeSpan WriteDrainTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Test seam: called inside the rollback transaction, after the content check and before anything is restored.</summary>
    public Func<Task>? RollbackContentChecked { get; init; }
}

public enum TransferOutcome
{
    DryRun,
    Completed,
    Aborted,
    Failed,
    Recovered,
    RolledBack,
}

public sealed record TransferOpCount(string Table, string Column, int Moved, int Skipped);

/// <summary>What a run did or would do. Counts and ids only - never titles, URLs, memos or names.</summary>
public sealed class TransferReport
{
    public required TransferOutcome Outcome { get; set; }

    public long? TransferId { get; set; }

    public string? PlanHash { get; set; }

    public List<string> Aborts { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Notes { get; } = [];

    public List<TransferOpCount> Counts { get; } = [];

    public int BlobFiles { get; set; }

    public long BlobBytes { get; set; }
}

public sealed class TransferAbortedException(IReadOnlyList<string> codes) : Exception(string.Join(",", codes))
{
    public IReadOnlyList<string> Codes { get; } = codes;
}

/// <summary>
/// Operator-run, consented transfer of a person's CONTENT from their earlier (email / Entra) Juple account to their new (Google / Apple) one.
/// Never touches authentication, social links, sessions, tokens, push devices, trial / subscription / payment data or operator records; never
/// overwrites anything the new account already has (a conflicting earlier row is left with the earlier account and recorded as Skipped).
/// Design and operating procedure: docs/account-content-transfer.md.
/// </summary>
public sealed class AccountContentTransferService(
    JupleDbContext db,
    IAccountTransferBlobStore blobs,
    TimeProvider clock,
    AccountContentTransferOptions options)
{
    private const string LedgerTable = "users.AccountContentTransferChanges";

    private sealed record UserRef(long Id, string PublicCode);

    private sealed record BlobItem(string Source, string Destination, long? Length);

    private sealed class NamedBlob
    {
        public long Id { get; set; }

        public string Name { get; set; } = "";
    }

    private sealed class NamedCount
    {
        public string TableName { get; set; } = "";

        public string ColumnName { get; set; } = "";

        public string Kind { get; set; } = "";

        public int Cnt { get; set; }
    }

    private sealed class LedgerRow
    {
        public string TableName { get; set; } = "";

        public long RowId { get; set; }

        public string ColumnName { get; set; } = "";

        public string Kind { get; set; } = "";

        public string? PreviousValue { get; set; }

        public string? NewValue { get; set; }
    }

    private sealed class Plan
    {
        public List<TransferOpCount> Counts { get; } = [];

        public List<BlobItem> Blobs { get; } = [];

        public string Hash { get; set; } = "";

        public List<string> Warnings { get; } = [];

        public int Moved => Counts.Sum(count => count.Moved);

        public int Skipped => Counts.Sum(count => count.Skipped);
    }

    // A column of a content table that holds a person's id. MoveWhere (alias t, parameters @old / @new) decides which of the earlier account's
    // rows may move; the rest stay with the earlier account (unique-key duplicates, would-be self references).
    private sealed record Op(string Table, string Column, string MoveWhere)
    {
        public string Key => $"{Table}.{Column}";
    }

    private static string NoSameCollectionRow(string table, string column) =>
        $"NOT EXISTS (SELECT 1 FROM {table} x WHERE x.CollectionId = t.CollectionId AND x.{column} = @new)";

    private static readonly Op[] Ops =
    [
        new("collections.Collections", "UserId", "1=1"),
        new("collections.CollectionItems", "AddedByUserId", "1=1"),
        new("collections.CollectionCollaborators", "UserId",
            NoSameCollectionRow("collections.CollectionCollaborators", "UserId")
            + " AND NOT EXISTS (SELECT 1 FROM collections.Collections c WHERE c.Id = t.CollectionId AND c.UserId = @new)"),
        new("collections.CollectionCollaborators", "CreatedByUserId", "1=1"),
        new("collections.CollectionFavorites", "UserId", NoSameCollectionRow("collections.CollectionFavorites", "UserId")),
        new("collections.CollectionInvitations", "InvitedByUserId", "t.InvitedUserId <> @new"),
        new("collections.CollectionInvitations", "InvitedUserId",
            "t.InvitedByUserId <> @new"
            + " AND NOT EXISTS (SELECT 1 FROM collections.Collections c WHERE c.Id = t.CollectionId AND c.UserId = @new)"
            + " AND NOT (t.Status = 'Pending' AND EXISTS (SELECT 1 FROM collections.CollectionInvitations x WHERE x.CollectionId = t.CollectionId AND x.InvitedUserId = @new AND x.Status = 'Pending'))"),
        new("collections.CollectionJoinRequests", "RequesterUserId",
            "NOT EXISTS (SELECT 1 FROM collections.Collections c WHERE c.Id = t.CollectionId AND c.UserId = @new)"
            + " AND NOT (t.Status = 'Pending' AND EXISTS (SELECT 1 FROM collections.CollectionJoinRequests x WHERE x.CollectionId = t.CollectionId AND x.RequesterUserId = @new AND x.Status = 'Pending'))"),
        new("collections.CollectionJoinRequests", "ResolvedByUserId", "1=1"),
        new("collections.CollectionLinkSubmissions", "SubmittedByUserId", "1=1"),
        new("collections.CollectionItemComments", "UserId", "1=1"),
        new("collections.CollectionItemComments", "ReplyToUserId", "1=1"),
        new("collections.CollectionItemCommentLikes", "UserId",
            "NOT EXISTS (SELECT 1 FROM collections.CollectionItemCommentLikes x WHERE x.CommentId = t.CommentId AND x.UserId = @new)"),
        new("collections.CollectionItemReactions", "UserId",
            "NOT EXISTS (SELECT 1 FROM collections.CollectionItemReactions x WHERE x.CollectionId = t.CollectionId AND x.ItemId = t.ItemId AND x.UserId = @new)"),
        new("collections.CollectionMemberLocks", "UserId", NoSameCollectionRow("collections.CollectionMemberLocks", "UserId")),
        new("collections.CollectionNotificationPreferences", "UserId", NoSameCollectionRow("collections.CollectionNotificationPreferences", "UserId")),
        new("collections.CollectionMergeOperations", "UserId", "1=1"),
        new("items.Items", "UserId", "1=1"),
        new("items.RecentlyOpenedItems", "UserId",
            "NOT EXISTS (SELECT 1 FROM items.RecentlyOpenedItems x WHERE x.ItemId = t.ItemId AND x.UserId = @new)"),
        new("purchases.Purchases", "UserId", "1=1"),
        new("purchases.RepeatPurchases", "UserId", "1=1"),
        // Friendships are handled in code (the canonical Low < High pair is recomputed); notes follow the friendships that moved.
        new("users.FriendshipNotes", "UserId",
            "EXISTS (SELECT 1 FROM users.Friendships f WHERE f.Id = t.FriendshipId AND (f.UserLowId = @new OR f.UserHighId = @new))"
            + " AND NOT EXISTS (SELECT 1 FROM users.FriendshipNotes x WHERE x.FriendshipId = t.FriendshipId AND x.UserId = @new)"),
        new("safety.UserBlocks", "BlockerUserId",
            "t.BlockedUserId <> @new AND NOT EXISTS (SELECT 1 FROM safety.UserBlocks x WHERE x.BlockerUserId = @new AND x.BlockedUserId = t.BlockedUserId)"),
        new("safety.UserBlocks", "BlockedUserId",
            "t.BlockerUserId <> @new AND NOT EXISTS (SELECT 1 FROM safety.UserBlocks x WHERE x.BlockerUserId = t.BlockerUserId AND x.BlockedUserId = @new)"),
    ];

    private const string FriendshipTable = "users.Friendships";
    private const string LockSettingsTable = "collections.UserCollectionLockSettings";
    private const string ItemImagesTable = "images.ItemImages";

    // Everything that must NOT change for the two accounts: authentication, social links, trial / subscription / payment, push devices,
    // inbox, support and moderation, operator links. Compared by row count and checksum of the two accounts' rows.
    private static readonly (string Table, string Column, string Checksum)[] UntouchedTables =
    [
        // Sign-in bookkeeping on the account row (LastLogin etc.) may legitimately move; the identity, plan and trial columns may not.
        ("users.Users", "Id", "CHECKSUM(Id, PublicCode, [Plan], TrialStartedAtUtc, TrialEndsAtUtc, MembershipTrialStartedAtUtc, MembershipTrialEndsAtUtc)"),
        ("[identity].ExternalIdentities", "UserId", "CHECKSUM(*)"),
        ("[identity].SocialIdentities", "UserId", "CHECKSUM(*)"),
        ("billing.StorePurchases", "UserId", "CHECKSUM(*)"),
        ("billing.MembershipGrants", "UserId", "CHECKSUM(*)"),
        ("billing.AppleAccountLinks", "UserId", "CHECKSUM(*)"),
        ("billing.GoogleAccountLinks", "UserId", "CHECKSUM(*)"),
        ("safety.ContentReports", "ReporterUserId", "CHECKSUM(*)"),
        ("safety.ModerationNotices", "RecipientUserId", "CHECKSUM(*)"),
        ("admin.AdminUsers", "UserId", "CHECKSUM(*)"),
        ("admin.AdminIdentities", "UserId", "CHECKSUM(*)"),
        ("items.ItemSaveRequests", "UserId", "CHECKSUM(*)"),
    ];

    // ---------------------------------------------------------------- public entry points

    public async Task<TransferReport> DryRunAsync(string fromJupleId, string toJupleId, CancellationToken cancellationToken = default, bool allowOperatorTarget = false)
    {
        var report = new TransferReport { Outcome = TransferOutcome.DryRun };
        var (source, target) = await ResolveAsync(fromJupleId, toJupleId, report, cancellationToken);
        if (source is null || target is null || !await ValidateAsync(source, target, report, allowOperatorTarget, cancellationToken))
        {
            report.Outcome = TransferOutcome.Aborted;
            return report;
        }

        var lengths = await ResolveBlobLengthsAsync(source.Id, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var plan = await ApplyAsync(0, source, target, lengths, expectedHash: null, allowOperatorTarget, cancellationToken);
            FillReport(report, plan);
        }
        catch (TransferAbortedException aborted)
        {
            report.Aborts.AddRange(aborted.Codes);
            report.Outcome = TransferOutcome.Aborted;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            report.Outcome = TransferOutcome.Failed;
            report.Warnings.Add("dryRunFailed:" + exception.GetType().Name);
        }
        finally
        {
            // A dry run is the real run followed by a rollback: nothing it did stays.
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
        }

        return report;
    }

    public async Task<TransferReport> ExecuteAsync(
        string fromJupleId, string toJupleId, string operatorNote, string confirmHash, CancellationToken cancellationToken = default, bool allowOperatorTarget = false)
    {
        var report = new TransferReport { Outcome = TransferOutcome.Completed };
        if (string.IsNullOrWhiteSpace(operatorNote) || operatorNote.Trim().Length > 500)
        {
            return Abort(report, "operatorConsentNoteRequired");
        }

        if (string.IsNullOrWhiteSpace(confirmHash))
        {
            return Abort(report, "confirmHashRequired");
        }

        var (source, target) = await ResolveAsync(fromJupleId, toJupleId, report, cancellationToken);
        if (source is null || target is null || !await ValidateAsync(source, target, report, allowOperatorTarget, cancellationToken))
        {
            return Abort(report, null);
        }

        var now = clock.GetUtcNow();
        var transfer = new AccountContentTransfer(source.Id, source.PublicCode, target.Id, target.PublicCode, operatorNote.Trim(), now, now + options.Lease);
        try
        {
            db.AccountContentTransfers.Add(transfer);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return Abort(report, "transferAlreadyExists");
        }

        var transferId = transfer.Id;
        report.TransferId = transferId;
        db.ChangeTracker.Clear();

        try
        {
            // 1) The server-side write protection of both accounts, independent of the general account restriction. The Running record
            //    refuses new changes from now on; the exclusive write locks are granted only once the changes already under way have finished.
            await using var writeLocks = await AccountWriteLease.TryAcquireAsync(
                    db, [source.Id, target.Id], exclusive: true, options.WriteDrainTimeout, cancellationToken)
                ?? throw new TransferAbortedException(["accountWritesStillInFlight"]);

            // 2) Blob copies (never moves). Each intended copy is recorded BEFORE it is made so a crash leaves a trail for recovery.
            var lengths = await CopyBlobsAsync(transferId, source, target, cancellationToken);

            // 3) One SERIALIZABLE transaction: apply, verify, compare with the operator's confirmed plan, mark Completed - or roll back all of it.
            await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken))
            {
                // The grant situation as of NOW, inside the transaction: an admin grant given to the earlier account since the check stops the run.
                if (await OperatorProblemAsync(source.Id, target.Id, allowOperatorTarget, cancellationToken))
                {
                    throw new TransferAbortedException(["operatorAccountsCannotBeTransferred"]);
                }

                var plan = await ApplyAsync(transferId, source, target, lengths, confirmHash.Trim(), allowOperatorTarget, cancellationToken);
                await RecordContentStateAsync(transferId, target.Id, cancellationToken);
                await RequireWriteLocksAsync(source.Id, target.Id, cancellationToken);
                var summary = string.Create(CultureInfo.InvariantCulture, $"{{\"moved\":{plan.Moved},\"skipped\":{plan.Skipped},\"blobs\":{plan.Blobs.Count}}}");
                // The earlier account leaves the transfer write-restricted, in the same transaction as the completion (no reuse, no writes).
                var restricted = await db.Database.ExecuteSqlRawAsync(
                    "UPDATE users.Users SET UsageRestrictedAtUtc = @n WHERE Id = @id AND UsageRestrictedAtUtc IS NULL",
                    [new SqlParameter("@n", clock.GetUtcNow()), new SqlParameter("@id", source.Id)], cancellationToken);
                if (restricted != 1)
                {
                    throw new TransferAbortedException(["accountAlreadyRestricted"]);
                }

                var updated = await db.Database.ExecuteSqlRawAsync(
                    "UPDATE users.AccountContentTransfers SET Status = 'Completed', PlanHash = @h, SummaryJson = @s, CompletedAtUtc = @n, SourceRestrictedByTransfer = 1 WHERE Id = @id AND Status = 'Running'",
                    [new SqlParameter("@h", plan.Hash), new SqlParameter("@s", summary), new SqlParameter("@n", clock.GetUtcNow()), new SqlParameter("@id", transferId)],
                    cancellationToken);
                if (updated != 1)
                {
                    throw new InvalidOperationException("transferNoLongerRunning");
                }

                await transaction.CommitAsync(cancellationToken);
                FillReport(report, plan);
            }

            // 4) The guard ends with the status change: the new account is usable at once; the earlier account stays restricted.
            report.Notes.Add("earlierAccountStaysRestricted");
            return report;
        }
        catch (TransferAbortedException aborted)
        {
            await FinalizeFailureAsync(transferId, aborted.Codes.FirstOrDefault() ?? "aborted");
            report.Aborts.AddRange(aborted.Codes);
            report.Outcome = TransferOutcome.Aborted;
            return report;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await FinalizeFailureAsync(transferId, "failed");
            report.Outcome = TransferOutcome.Failed;
            report.Warnings.Add("unexpectedFailure:" + exception.GetType().Name);
            return report;
        }
    }

    /// <summary>
    /// Recovery after a crash or a failure: a Running transfer whose lease expired never committed (its transaction was lost with the process), so
    /// the copies it made are removed (only those no row references) and the restrictions it set are lifted. A Completed transfer only has its new
    /// account's restriction lifted if that step was missed. A live (unexpired) Running transfer is refused.
    /// </summary>
    public async Task<TransferReport> RecoverAsync(long transferId, CancellationToken cancellationToken = default)
    {
        var report = new TransferReport { Outcome = TransferOutcome.Recovered, TransferId = transferId };
        var transfer = await db.AccountContentTransfers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == transferId, cancellationToken);
        if (transfer is null)
        {
            return Abort(report, "transferNotFound");
        }

        switch (transfer.Status)
        {
            case AccountContentTransfer.StatusRunning when transfer.LeaseExpiresAtUtc > clock.GetUtcNow():
                return Abort(report, "transferStillRunning");
            case AccountContentTransfer.StatusRunning:
                // A run that is still alive (only late with its heartbeat) holds the locks: it is not recovered under its feet.
                await using (var writeLocks = await AccountWriteLease.TryAcquireAsync(
                    db, [transfer.SourceUserId, transfer.TargetUserId], exclusive: true, TimeSpan.FromSeconds(Math.Min(10, options.WriteDrainTimeout.TotalSeconds)), cancellationToken))
                {
                    if (writeLocks is null)
                    {
                        return Abort(report, "transferStillRunning");
                    }

                    await FinalizeFailureAsync(transferId, "recoveredAfterCrash");
                }

                report.Notes.Add("failedAndCleanedUp");
                break;
            case AccountContentTransfer.StatusFailed:
                await FinalizeFailureAsync(transferId, transfer.FailureCode ?? "failed");
                report.Notes.Add("cleanedUpAgain");
                break;
            default:
                return Abort(report, "nothingToRecover");
        }

        return report;
    }

    /// <summary>
    /// Read-only check of a COMPLETED transfer, to be run before the earlier account is deleted: are the moved values still where the transfer left
    /// them, do the new copies exist, do the earlier originals still exist (so a rollback stays possible), does the earlier account still exist and
    /// is it still restricted. Changes nothing.
    /// </summary>
    public async Task<TransferReport> InspectAsync(long transferId, CancellationToken cancellationToken = default)
    {
        var report = new TransferReport { Outcome = TransferOutcome.DryRun, TransferId = transferId };
        var transfer = await db.AccountContentTransfers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == transferId, cancellationToken);
        if (transfer is null || transfer.Status != AccountContentTransfer.StatusCompleted)
        {
            return Abort(report, "transferNotCompleted");
        }

        var problems = await FindRollbackProblemsAsync(transfer, cancellationToken);
        report.Notes.Add("rollbackPossible:" + (problems.Count == 0 ? "yes" : "no"));
        if (problems.Count > 0)
        {
            report.Warnings.AddRange((await FindContentChangesAsync(transfer, cancellationToken) ?? []).Select(table => "contentChangedSinceTransfer:" + table));
        }
        report.Aborts.AddRange(problems);
        var sourceExists = await db.Users.AsNoTracking().AnyAsync(user => user.Id == transfer.SourceUserId, cancellationToken);
        report.Notes.Add("earlierAccountExists:" + (sourceExists ? "yes" : "no"));
        if (sourceExists)
        {
            var restricted = await db.Users.AsNoTracking().AnyAsync(user => user.Id == transfer.SourceUserId && user.UsageRestrictedAtUtc != null, cancellationToken);
            report.Notes.Add("earlierAccountRestricted:" + (restricted ? "yes" : "no"));
        }

        var newImages = await db.Database.SqlQueryRaw<string>(
            $"SELECT NewValue AS Value FROM {LedgerTable} WHERE TransferId = @t AND Kind = 'Moved' AND ColumnName IN ('BlobName', 'IconImageBlobName')",
            new SqlParameter("@t", transferId)).ToListAsync(cancellationToken);
        var missingNew = 0;
        foreach (var name in newImages)
        {
            if (await blobs.GetLengthAsync(name, cancellationToken) is null)
            {
                missingNew++;
            }
        }

        report.Notes.Add("newImagesMissing:" + missingNew.ToString(CultureInfo.InvariantCulture));
        if (missingNew > 0)
        {
            report.Aborts.Add("newAccountImagesMissing");
        }

        if (report.Aborts.Count > 0)
        {
            report.Outcome = TransferOutcome.Aborted;
        }

        return report;
    }

    /// <summary>What would stop a rollback right now (empty = it could run): accounts gone, values changed since, originals cleaned up.</summary>
    private async Task<List<string>> FindRollbackProblemsAsync(AccountContentTransfer transfer, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var present = await db.Users.AsNoTracking().CountAsync(user => user.Id == transfer.SourceUserId || user.Id == transfer.TargetUserId, cancellationToken);
        if (present != 2)
        {
            // The earlier account row is the target of every restored reference: without it nothing can go back. Only the record remains.
            problems.Add("earlierOrNewAccountDeleted");
            return problems;
        }

        var moved = await db.Database.SqlQueryRaw<LedgerRow>(
            $"SELECT TableName, RowId, ColumnName, Kind, PreviousValue, NewValue FROM {LedgerTable} WHERE TransferId = @t AND Kind = 'Moved'",
            new SqlParameter("@t", transfer.Id)).ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var change in moved)
        {
            var keyColumn = change.TableName == LockSettingsTable ? "UserId" : "Id";
            var keyValue = change.TableName == LockSettingsTable ? long.Parse(change.NewValue!, CultureInfo.InvariantCulture) : change.RowId;
            var current = await db.Database.SqlQueryRaw<string>(
                $"SELECT CAST(t.{change.ColumnName} AS nvarchar(400)) AS Value FROM {change.TableName} t WHERE t.{keyColumn} = @k",
                new SqlParameter("@k", keyValue)).ToListAsync(cancellationToken);
            if (current.Count != 1 || !string.Equals(current[0], change.NewValue, StringComparison.Ordinal))
            {
                changed++;
            }
        }

        var contentChanges = await FindContentChangesAsync(transfer, cancellationToken);
        if (contentChanges is null)
        {
            problems.Add("rollbackBlockedNoContentRecord");
        }

        if (changed > 0 || contentChanges is { Count: > 0 })
        {
            problems.Add("rollbackBlockedByLaterChanges");
        }

        var missingOriginals = 0;
        foreach (var original in moved.Where(change => IsBlobColumn(change.ColumnName)).Select(change => change.PreviousValue!).Distinct(StringComparer.Ordinal))
        {
            if (await blobs.GetLengthAsync(original, cancellationToken) is null)
            {
                missingOriginals++;
            }
        }

        if (missingOriginals > 0)
        {
            // Restoring the old names would point rows at files that no longer exist; refuse instead.
            problems.Add("earlierImagesNoLongerExist");
        }

        return problems;
    }

    /// <summary>
    /// Undoes ONE completed transfer from its own record: every moved value goes back to the earlier account, but only when it is still exactly what
    /// the transfer left, the earlier account and its image originals still exist, and nothing else changed - otherwise it stops and changes nothing.
    /// It runs in one SERIALIZABLE transaction holding both account rows, so concurrent writers wait instead of racing it. Copies at the new prefix
    /// stay (the earlier originals were never deleted by the transfer).
    /// </summary>
    public async Task<TransferReport> RollbackAsync(long transferId, string operatorNote, CancellationToken cancellationToken = default, bool allowOperatorTarget = false)
    {
        var report = new TransferReport { Outcome = TransferOutcome.RolledBack, TransferId = transferId };
        if (string.IsNullOrWhiteSpace(operatorNote))
        {
            return Abort(report, "operatorConsentNoteRequired");
        }

        var transfer = await db.AccountContentTransfers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == transferId, cancellationToken);
        if (transfer is null || transfer.Status != AccountContentTransfer.StatusCompleted)
        {
            return Abort(report, "transferNotCompleted");
        }

        // The same operator rule as the transfer itself: content never goes back to (or leaves) an account that holds an admin grant unless named.
        if (await OperatorProblemAsync(transfer.SourceUserId, transfer.TargetUserId, allowOperatorTarget, cancellationToken))
        {
            return Abort(report, "operatorAccountsCannotBeTransferred");
        }

        // Both accounts stop changing for the whole rollback (refused with 423), after the changes already under way have finished.
        await using var writeLocks = await AccountWriteLease.TryAcquireAsync(
            db, [transfer.SourceUserId, transfer.TargetUserId], exclusive: true, options.WriteDrainTimeout, cancellationToken);
        if (writeLocks is null)
        {
            return Abort(report, "accountWritesStillInFlight");
        }

        // Read again: another run may have ended this transfer while this one waited.
        if (!await db.AccountContentTransfers.AsNoTracking().AnyAsync(row => row.Id == transferId && row.Status == AccountContentTransfer.StatusCompleted, cancellationToken))
        {
            return Abort(report, "transferNotCompleted");
        }

        // Blob existence is checked before the transaction (no network call while row locks are held), the values again inside it.
        var early = await FindRollbackProblemsAsync(transfer, cancellationToken);
        if (early.Count > 0)
        {
            report.Warnings.AddRange((await FindContentChangesAsync(transfer, cancellationToken) ?? []).Select(table => "contentChangedSinceTransfer:" + table));
            report.Aborts.AddRange(early);
            report.Outcome = TransferOutcome.Aborted;
            return report;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            await AcquireLocksAsync(transfer.SourceUserId, transfer.TargetUserId, cancellationToken);
            var moved = await db.Database.SqlQueryRaw<LedgerRow>(
                $"SELECT TableName, RowId, ColumnName, Kind, PreviousValue, NewValue FROM {LedgerTable} WHERE TransferId = @t AND Kind = 'Moved'",
                new SqlParameter("@t", transferId)).ToListAsync(cancellationToken);

            await RequireWriteLocksAsync(transfer.SourceUserId, transfer.TargetUserId, cancellationToken);
            var groups = moved.GroupBy(row => (row.TableName, row.RowId)).ToList();
            var mismatched = 0;
            foreach (var group in groups)
            {
                var keyColumn = group.Key.TableName == LockSettingsTable ? "UserId" : "Id";
                var keyValue = group.Key.TableName == LockSettingsTable ? long.Parse(group.First().NewValue!, CultureInfo.InvariantCulture) : group.Key.RowId;
                foreach (var change in group)
                {
                    var current = await db.Database.SqlQueryRaw<string>(
                        $"SELECT CAST(t.{change.ColumnName} AS nvarchar(400)) AS Value FROM {change.TableName} t WHERE t.{keyColumn} = @k",
                        new SqlParameter("@k", keyValue)).ToListAsync(cancellationToken);
                    if (current.Count != 1 || !string.Equals(current[0], change.NewValue, StringComparison.Ordinal))
                    {
                        mismatched++;
                    }
                }
            }

            if (mismatched > 0)
            {
                report.Warnings.Add("changedSinceTransfer:" + mismatched.ToString(CultureInfo.InvariantCulture));
                throw new TransferAbortedException(["rollbackBlockedByLaterChanges"]);
            }

            // Inside the SERIALIZABLE transaction: these reads also hold back anything added to the same content until this commits or rolls back.
            var contentChanges = await FindContentChangesAsync(transfer, cancellationToken);
            if (contentChanges is null)
            {
                throw new TransferAbortedException(["rollbackBlockedNoContentRecord"]);
            }

            if (contentChanges.Count > 0)
            {
                report.Warnings.AddRange(contentChanges.Select(table => "contentChangedSinceTransfer:" + table));
                throw new TransferAbortedException(["rollbackBlockedByLaterChanges"]);
            }

            if (options.RollbackContentChecked is not null)
            {
                await options.RollbackContentChecked();
            }

            foreach (var group in groups)
            {
                var keyColumn = group.Key.TableName == LockSettingsTable ? "UserId" : "Id";
                var keyValue = group.Key.TableName == LockSettingsTable ? long.Parse(group.First().NewValue!, CultureInfo.InvariantCulture) : group.Key.RowId;
                var assignments = new List<string>();
                var parameters = new List<SqlParameter> { new("@k", keyValue) };
                var index = 0;
                foreach (var change in group)
                {
                    var name = "@v" + index++.ToString(CultureInfo.InvariantCulture);
                    assignments.Add($"{change.ColumnName} = {name}");
                    parameters.Add(IsBlobColumn(change.ColumnName)
                        ? new SqlParameter(name, change.PreviousValue ?? (object)DBNull.Value)
                        : new SqlParameter(name, long.Parse(change.PreviousValue!, CultureInfo.InvariantCulture)));
                }

                await db.Database.ExecuteSqlRawAsync(
                    $"UPDATE {group.Key.TableName} SET {string.Join(", ", assignments)} WHERE {keyColumn} = @k", [.. parameters], cancellationToken);
            }

            // The undone transfer no longer justifies the restriction it put on the earlier account (only that one, only if it set it).
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE u SET u.UsageRestrictedAtUtc = NULL FROM users.Users u JOIN users.AccountContentTransfers t ON t.SourceUserId = u.Id WHERE t.Id = @id AND t.SourceRestrictedByTransfer = 1",
                [new SqlParameter("@id", transferId)], cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE users.AccountContentTransfers SET Status = 'RolledBack', CompletedAtUtc = @n, SourceRestrictedByTransfer = 0 WHERE Id = @id AND Status = 'Completed'",
                [new SqlParameter("@n", clock.GetUtcNow()), new SqlParameter("@id", transferId)], cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            report.Notes.Add("movedValuesRestored:" + moved.Count.ToString(CultureInfo.InvariantCulture));
        }
        catch (TransferAbortedException aborted)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            report.Aborts.AddRange(aborted.Codes);
            report.Outcome = TransferOutcome.Aborted;
        }
        catch (SqlException exception) when (exception.Number == 1205)
        {
            // Another member of a shared Collection was writing at the same moment and SQL Server ended this side: nothing was restored.
            report.Aborts.Add("rollbackConflictTryAgain");
            report.Outcome = TransferOutcome.Aborted;
        }

        db.ChangeTracker.Clear();
        return report;
    }

    // ---------------------------------------------------------------- content state (what a rollback would take back with it)

    private static string MovedIds(string table) =>
        $"(SELECT l.RowId FROM {LedgerTable} l WHERE l.TransferId = @t AND l.Kind = 'Moved' AND l.TableName = '{table}' AND l.ColumnName = 'UserId')";

    /// <summary>
    /// Every row hanging off the links and Collections the transfer handed over (alias t, @t transfer, @new new account). A rollback only gives
    /// back the recorded values, so anything added, changed or removed here since would be left half-moved: an image under the new account's
    /// prefix on a returned link, or a new account's link inside a returned Collection. Passive data (recently opened) is deliberately absent.
    /// </summary>
    private static IEnumerable<(string Table, string Where)> ContentScope()
    {
        var items = MovedIds("items.Items");
        var collections = MovedIds("collections.Collections");
        var itemOrCollection = $"t.CollectionId IN {collections} OR t.ItemId IN {items}";
        var comments = $"{itemOrCollection} OR t.Id IN {MovedIds("collections.CollectionItemComments")}";

        yield return ("items.Items", $"t.Id IN {items}");
        yield return ("images.ItemImages", $"t.ItemId IN {items}");
        yield return ("collections.Collections", $"t.Id IN {collections}");
        yield return ("collections.CollectionItems", itemOrCollection);
        yield return ("collections.CollectionItemComments", comments);
        yield return ("collections.CollectionItemCommentLikes",
            $"t.CommentId IN (SELECT c.Id FROM collections.CollectionItemComments c WHERE c.CollectionId IN {collections} OR c.ItemId IN {items})");
        yield return ("collections.CollectionItemReactions", itemOrCollection);
        foreach (var table in new[]
        {
            "collections.CollectionCollaborators", "collections.CollectionShares", "collections.CollectionInvitations",
            "collections.CollectionJoinRequests", "collections.CollectionLinkSubmissions", "collections.CollectionFavorites",
            "collections.CollectionMemberLocks", "collections.CollectionNotificationPreferences",
        })
        {
            yield return (table, $"t.CollectionId IN {collections}");
        }

        yield return ("purchases.Purchases", $"t.ItemId IN {items}");
        yield return ("purchases.RepeatPurchases", $"t.ItemId IN {items}");
        yield return (LockSettingsTable, $"t.UserId = @new AND EXISTS (SELECT 1 FROM {LedgerTable} l WHERE l.TransferId = @t AND l.Kind = 'Moved' AND l.TableName = '{LockSettingsTable}')");
        yield return ("users.FriendshipNotes", $"t.Id IN {MovedIds("users.FriendshipNotes")}");
    }

    /// <summary>One digest per table of the whole rows in scope (row versions aside), so a change that is later put back reads as unchanged.</summary>
    private async Task<Dictionary<string, string>> ReadContentStateAsync(long transferId, long targetUserId, CancellationToken cancellationToken)
    {
        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (table, where) in ContentScope())
        {
            var columns = await db.Database.SqlQueryRaw<string>(
                "SELECT c.name AS Value FROM sys.columns c JOIN sys.types y ON y.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(@o) AND y.name <> 'timestamp' ORDER BY c.column_id",
                new SqlParameter("@o", table)).ToListAsync(cancellationToken);
            var select = string.Join(", ", columns.Select(column => $"t.[{column}]"));
            var rows = await db.Database.SqlQueryRaw<string>(
                $"SELECT (SELECT {select} FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER) AS Value FROM {table} t WHERE {where}",
                new SqlParameter("@t", transferId), new SqlParameter("@new", targetUserId)).ToListAsync(cancellationToken);
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', rows.Order(StringComparer.Ordinal))));
            state[table] = rows.Count.ToString(CultureInfo.InvariantCulture) + ":" + Convert.ToHexString(digest);
        }

        return state;
    }

    private async Task RecordContentStateAsync(long transferId, long targetUserId, CancellationToken cancellationToken)
    {
        foreach (var (table, digest) in await ReadContentStateAsync(transferId, targetUserId, cancellationToken))
        {
            await db.Database.ExecuteSqlRawAsync(
                $"INSERT INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) VALUES (@t, @tb, 0, 'content', 'State', NULL, @v)",
                [new SqlParameter("@t", transferId), new SqlParameter("@tb", table), new SqlParameter("@v", digest)], cancellationToken);
        }
    }

    /// <summary>The tables whose content differs from what the transfer left; null when the transfer recorded none (it cannot be proven unchanged).</summary>
    private async Task<List<string>?> FindContentChangesAsync(AccountContentTransfer transfer, CancellationToken cancellationToken)
    {
        var recorded = await db.Database.SqlQueryRaw<LedgerRow>(
            $"SELECT TableName, RowId, ColumnName, Kind, PreviousValue, NewValue FROM {LedgerTable} WHERE TransferId = @t AND Kind = 'State'",
            new SqlParameter("@t", transfer.Id)).ToListAsync(cancellationToken);
        if (recorded.Count == 0)
        {
            return null;
        }

        var current = await ReadContentStateAsync(transfer.Id, transfer.TargetUserId, cancellationToken);
        var before = recorded.ToDictionary(row => row.TableName, row => row.NewValue, StringComparer.Ordinal);
        return current.Where(pair => !before.TryGetValue(pair.Key, out var value) || value != pair.Value)
            .Select(pair => pair.Key).Order(StringComparer.Ordinal).ToList();
    }

    // ---------------------------------------------------------------- validation and resolution

    private static TransferReport Abort(TransferReport report, string? code)
    {
        if (code is not null)
        {
            report.Aborts.Add(code);
        }

        report.Outcome = TransferOutcome.Aborted;
        return report;
    }

    private async Task<(UserRef? Source, UserRef? Target)> ResolveAsync(string from, string to, TransferReport report, CancellationToken cancellationToken)
    {
        var fromCode = (from ?? string.Empty).Trim().ToUpperInvariant();
        var toCode = (to ?? string.Empty).Trim().ToUpperInvariant();
        if (fromCode.Length == 0 || toCode.Length == 0)
        {
            report.Aborts.Add("jupleIdsRequired");
            return (null, null);
        }

        if (string.Equals(fromCode, toCode, StringComparison.Ordinal))
        {
            report.Aborts.Add("sameAccount");
            return (null, null);
        }

        var users = await db.Users.AsNoTracking()
            .Where(user => user.PublicCode == fromCode || user.PublicCode == toCode)
            .Select(user => new UserRef(user.Id, user.PublicCode))
            .ToListAsync(cancellationToken);
        var source = users.FirstOrDefault(user => user.PublicCode == fromCode);
        var target = users.FirstOrDefault(user => user.PublicCode == toCode);
        if (source is null)
        {
            report.Aborts.Add("sourceNotFound");
        }

        if (target is null)
        {
            report.Aborts.Add("targetNotFound");
        }

        return (source, target);
    }

    /// <summary>The wrong-pair guards. Everything here reads; nothing is changed.</summary>
    /// <summary>
    /// True when the pair is not allowed because of an admin grant: the earlier account (the source) may NEVER hold one; the new account (the
    /// target) may only when the operator named <c>--allow-operator-target</c>. The grant rows and operator identities are never changed by a transfer.
    /// </summary>
    private async Task<bool> OperatorProblemAsync(long sourceId, long targetId, bool allowOperatorTarget, CancellationToken cancellationToken)
    {
        if (await db.AdminUsers.AsNoTracking().AnyAsync(admin => admin.UserId == sourceId, cancellationToken))
        {
            return true;
        }

        return !allowOperatorTarget && await db.AdminUsers.AsNoTracking().AnyAsync(admin => admin.UserId == targetId, cancellationToken);
    }

    private async Task<bool> ValidateAsync(UserRef source, UserRef target, TransferReport report, bool allowOperatorTarget, CancellationToken cancellationToken)
    {
        if (await OperatorProblemAsync(source.Id, target.Id, allowOperatorTarget, cancellationToken))
        {
            report.Aborts.Add("operatorAccountsCannotBeTransferred");
        }

        if (await db.SocialIdentities.AsNoTracking().AnyAsync(identity => identity.UserId == source.Id, cancellationToken))
        {
            report.Aborts.Add("sourceIsNotAnEarlierAccount");
        }

        if (!await db.ExternalIdentities.AsNoTracking().AnyAsync(identity => identity.UserId == source.Id && identity.TenantId != JupleIdentity.TenantId, cancellationToken))
        {
            report.Aborts.Add("sourceHasNoEarlierSignIn");
        }

        if (!await db.SocialIdentities.AsNoTracking().AnyAsync(identity => identity.UserId == target.Id, cancellationToken))
        {
            report.Aborts.Add("targetIsNotASocialAccount");
        }

        if (await db.ExternalIdentities.AsNoTracking().AnyAsync(identity => identity.UserId == target.Id && identity.TenantId != JupleIdentity.TenantId, cancellationToken))
        {
            report.Aborts.Add("targetHasAnEarlierSignIn");
        }

        if (await db.Users.AsNoTracking().AnyAsync(user => new[] { source.Id, target.Id }.Contains(user.Id) && user.UsageRestrictedAtUtc != null, cancellationToken))
        {
            report.Aborts.Add("accountAlreadyRestricted");
        }

        if (await db.AccountContentTransfers.AsNoTracking().AnyAsync(
                transfer => (transfer.Status == AccountContentTransfer.StatusRunning || transfer.Status == AccountContentTransfer.StatusCompleted)
                    && (new[] { source.Id, target.Id }.Contains(transfer.SourceUserId) || new[] { source.Id, target.Id }.Contains(transfer.TargetUserId)), cancellationToken))
        {
            report.Aborts.Add("transferAlreadyExists");
        }

        return report.Aborts.Count == 0;
    }

    private async Task RequireWriteLocksAsync(long firstUserId, long secondUserId, CancellationToken cancellationToken)
    {
        // A lost session takes its locks with it: nothing is committed on a reconnected one.
        if (!await AccountWriteLease.HoldsExclusiveAsync(db, [firstUserId, secondUserId], cancellationToken))
        {
            throw new TransferAbortedException(["accountWriteLockLost"]);
        }
    }

    // ---------------------------------------------------------------- failure cleanup

    private async Task FinalizeFailureAsync(long transferId, string failureCode)
    {
        db.ChangeTracker.Clear();

        // Remove only the copies this transfer made (the blob itself proves it, whatever the record says), and only when nothing references them.
        var copies = await db.Database.SqlQueryRaw<LedgerRow>(
            $"SELECT TableName, RowId, ColumnName, Kind, PreviousValue, NewValue FROM {LedgerTable} WHERE TransferId = @t AND Kind = 'BlobCopied'",
            new SqlParameter("@t", transferId)).ToListAsync();
        foreach (var copy in copies)
        {
            var name = copy.NewValue!;
            // A thumbnail has no row of its own: it is in use when its main image is.
            var main = name.EndsWith(ThumbSuffix, StringComparison.Ordinal) ? name[..^ThumbSuffix.Length] + MainSuffix : name;
            var referenced = await db.Database.SqlQueryRaw<int>(
                "SELECT (SELECT COUNT(*) FROM images.ItemImages WHERE BlobName = @b OR BlobName = @m) + (SELECT COUNT(*) FROM collections.Collections WHERE IconImageBlobName = @b) AS Value",
                new SqlParameter("@b", name), new SqlParameter("@m", main)).SingleAsync();
            if (referenced == 0)
            {
                await blobs.DeleteIfCreatedByAsync(name, MarkerOf(transferId, copy.RowId), CancellationToken.None);
            }
        }

        await db.Database.ExecuteSqlRawAsync(
            "UPDATE users.AccountContentTransfers SET Status = 'Failed', FailureCode = @c, CompletedAtUtc = @n WHERE Id = @id AND Status IN ('Running', 'Failed')",
            new SqlParameter("@c", failureCode), new SqlParameter("@n", clock.GetUtcNow()), new SqlParameter("@id", transferId));
    }

    // ---------------------------------------------------------------- blobs

    private static bool IsBlobColumn(string column) => column is "BlobName" or "IconImageBlobName";

    private static string Prefix(long userId) => $"items/{userId.ToString(CultureInfo.InvariantCulture)}/";

    private static string DestinationOf(string sourceName, long sourceUserId, long targetUserId) =>
        Prefix(targetUserId) + sourceName[Prefix(sourceUserId).Length..];

    private const string MainSuffix = ".main.webp";
    private const string ThumbSuffix = ".thumb.webp";

    private async Task<List<string>> ReadBlobNamesAsync(long sourceId)
    {
        var names = await db.Database.SqlQueryRaw<string>(
            "SELECT ii.BlobName AS Value FROM images.ItemImages ii JOIN items.Items i ON i.Id = ii.ItemId WHERE i.UserId = @old "
            + "UNION SELECT c.IconImageBlobName FROM collections.Collections c WHERE c.UserId = @old AND c.IconImageBlobName IS NOT NULL",
            new SqlParameter("@old", sourceId)).ToListAsync();
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            all.Add(name);
            if (name.EndsWith(MainSuffix, StringComparison.Ordinal))
            {
                all.Add(name[..^MainSuffix.Length] + ThumbSuffix);
            }
        }

        return all.OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    private async Task<Dictionary<string, long?>> ResolveBlobLengthsAsync(long sourceId, CancellationToken cancellationToken)
    {
        var lengths = new Dictionary<string, long?>(StringComparer.Ordinal);
        foreach (var name in await ReadBlobNamesAsync(sourceId))
        {
            lengths[name] = await blobs.GetLengthAsync(name, cancellationToken);
        }

        return lengths;
    }

    /// <summary>
    /// An image a row points at (a link image or a Collection icon) must exist: moving the row of a lost file would complete a transfer that
    /// can neither be verified nor undone. Only ids are reported. A missing thumbnail has no row of its own and stays a warning.
    /// </summary>
    private async Task RequireOriginalImagesAsync(long sourceId, IReadOnlyDictionary<string, long?> lengths, CancellationToken cancellationToken)
    {
        var missing = new List<string>();
        var images = await db.Database.SqlQueryRaw<NamedBlob>(
            "SELECT ii.Id, ii.BlobName AS Name FROM images.ItemImages ii JOIN items.Items i ON i.Id = ii.ItemId WHERE i.UserId = @old",
            new SqlParameter("@old", sourceId)).ToListAsync(cancellationToken);
        missing.AddRange(images.Where(row => lengths.TryGetValue(row.Name, out var length) && length is null)
            .Select(row => "missingItemImage:" + row.Id.ToString(CultureInfo.InvariantCulture)));
        var icons = await db.Database.SqlQueryRaw<NamedBlob>(
            "SELECT Id, IconImageBlobName AS Name FROM collections.Collections WHERE UserId = @old AND IconImageBlobName IS NOT NULL",
            new SqlParameter("@old", sourceId)).ToListAsync(cancellationToken);
        missing.AddRange(icons.Where(row => lengths.TryGetValue(row.Name, out var length) && length is null)
            .Select(row => "missingCollectionIcon:" + row.Id.ToString(CultureInfo.InvariantCulture)));

        if (missing.Count > 0)
        {
            throw new TransferAbortedException(["sourceImageMissing", .. missing.Order(StringComparer.Ordinal).Take(20)]);
        }
    }

    private static string MarkerOf(long transferId, long token) =>
        string.Create(CultureInfo.InvariantCulture, $"{transferId}-{token}");

    private async Task<Dictionary<string, long?>> CopyBlobsAsync(long transferId, UserRef source, UserRef target, CancellationToken cancellationToken)
    {
        // Every original is looked up again before the first copy: a missing image stops the run with nothing copied.
        var lengths = await ResolveBlobLengthsAsync(source.Id, cancellationToken);
        await RequireOriginalImagesAsync(source.Id, lengths, cancellationToken);

        foreach (var (name, length) in lengths.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (length is null)
            {
                continue; // a thumbnail that never existed: nothing to copy, reported as a warning by the plan
            }

            if (!name.StartsWith(Prefix(source.Id), StringComparison.Ordinal))
            {
                throw new TransferAbortedException(["unexpectedBlobPrefix"]);
            }

            var destination = DestinationOf(name, source.Id, target.Id);
            // The intent (with the random part of the marker the copy will carry) is committed BEFORE the copy, so a crash leaves a trail.
            var token = RandomNumberGenerator.GetInt32(1, int.MaxValue);
            await db.Database.ExecuteSqlRawAsync(
                $"INSERT INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) VALUES (@t, 'blob', @k, 'copy', 'BlobCopied', @s, @d)",
                [new SqlParameter("@t", transferId), new SqlParameter("@k", (long)token), new SqlParameter("@s", name), new SqlParameter("@d", destination)], cancellationToken);

            var outcome = await blobs.CopyVerifiedAsync(name, destination, MarkerOf(transferId, token), cancellationToken);
            if (outcome.Length != length)
            {
                throw new InvalidOperationException("blobLengthChangedDuringCopy");
            }

            if (!outcome.CreatedNew)
            {
                // An identical file was already there: recorded as such, never a candidate for this run's cleanup.
                await db.Database.ExecuteSqlRawAsync(
                    $"UPDATE {LedgerTable} SET Kind = 'BlobReused' WHERE TransferId = @t AND Kind = 'BlobCopied' AND NewValue = @d",
                    [new SqlParameter("@t", transferId), new SqlParameter("@d", destination)], cancellationToken);
            }

            await db.Database.ExecuteSqlRawAsync(
                "UPDATE users.AccountContentTransfers SET LeaseExpiresAtUtc = @l WHERE Id = @id",
                [new SqlParameter("@l", clock.GetUtcNow() + options.Lease), new SqlParameter("@id", transferId)], cancellationToken);
        }

        return lengths;
    }

    // ---------------------------------------------------------------- the transactional core (shared by dry run and execute)

    private SqlParameter[] Ps(long transferId, long old, long @new) =>
        [new SqlParameter("@t", transferId), new SqlParameter("@old", old), new SqlParameter("@new", @new)];

    private Task<int> ExecAsync(string sql, long transferId, long old, long @new, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(sql, Ps(transferId, old, @new), cancellationToken);

    private async Task<long> ScalarAsync(string sql, long transferId, long old, long @new, CancellationToken cancellationToken) =>
        await db.Database.SqlQueryRaw<long>(sql, Ps(transferId, old, @new)).SingleAsync(cancellationToken);

    private async Task AcquireLocksAsync(long firstUserId, long secondUserId, CancellationToken cancellationToken)
    {
        // One transfer at a time, system-wide, for the length of the transaction (released at commit / rollback).
        // Not composable SQL (DECLARE / EXEC): materialised with ToListAsync, never composed over.
        var granted = (await db.Database.SqlQueryRaw<int>(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'juple-account-content-transfer', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0; SELECT @r AS Value").ToListAsync(cancellationToken)).Single();
        if (granted < 0)
        {
            throw new TransferAbortedException(["anotherTransferIsRunning"]);
        }

        // Both account rows are held for the whole transaction, so nothing can change them (or sign-in bookkeeping on them) meanwhile.
        var present = await db.Database.SqlQueryRaw<long>(
            "SELECT Id AS Value FROM users.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id IN (@a, @b)",
            new SqlParameter("@a", firstUserId), new SqlParameter("@b", secondUserId)).ToListAsync(cancellationToken);
        if (present.Count != 2)
        {
            throw new TransferAbortedException(["accountNoLongerExists"]); // deleted before the transaction took its locks
        }
    }

    private async Task<Plan> ApplyAsync(
        long transferId, UserRef source, UserRef target, IReadOnlyDictionary<string, long?> blobLengths, string? expectedHash, bool allowOperatorTarget, CancellationToken cancellationToken)
    {
        long old = source.Id, @new = target.Id;
        await AcquireLocksAsync(old, @new, cancellationToken);

        var plan = new Plan();
        var (lockDecisionMoves, lockFingerprint) = await PreflightAsync(source, target, cancellationToken);

        var before = await SnapshotAsync(old, @new, cancellationToken);

        // Blob manifest as of NOW (inside the transaction). Anything that is not in the copy set means the person changed images since.
        foreach (var name in await ReadBlobNamesAsync(old))
        {
            if (!blobLengths.TryGetValue(name, out var length))
            {
                throw new TransferAbortedException(["imagesChangedSincePlan"]);
            }

            plan.Blobs.Add(new BlobItem(name, DestinationOf(name, old, @new), length));
            if (length is null)
            {
                plan.Warnings.Add("sourceBlobMissing");
            }
        }

        await RequireOriginalImagesAsync(old, blobLengths, cancellationToken);

        foreach (var op in Ops)
        {
            if (op.Table == "users.FriendshipNotes")
            {
                await MoveFriendshipsAsync(transferId, old, @new, cancellationToken);
            }

            var skipped = await ExecAsync(
                $"INSERT INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) "
                + $"SELECT @t, '{op.Table}', t.Id, '{op.Column}', 'Skipped', CAST(@old AS nvarchar(20)), 'leftWithEarlierAccount' FROM {op.Table} t WHERE t.{op.Column} = @old AND NOT ({op.MoveWhere})",
                transferId, old, @new, cancellationToken);
            var moved = await ExecAsync(
                $"UPDATE t SET t.{op.Column} = @new OUTPUT @t, '{op.Table}', inserted.Id, '{op.Column}', 'Moved', CAST(@old AS nvarchar(20)), CAST(@new AS nvarchar(20)) "
                + $"INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) FROM {op.Table} t WHERE t.{op.Column} = @old AND ({op.MoveWhere})",
                transferId, old, @new, cancellationToken);
            plan.Counts.Add(new TransferOpCount(op.Table, op.Column, moved, skipped));
        }

        var friendshipCounts = await db.Database.SqlQueryRaw<NamedCount>(
            $"SELECT TableName, ColumnName, Kind, COUNT(*) AS Cnt FROM {LedgerTable} WHERE TransferId = @t AND TableName = '{FriendshipTable}' GROUP BY TableName, ColumnName, Kind",
            new SqlParameter("@t", transferId)).ToListAsync(cancellationToken);
        foreach (var column in friendshipCounts.Select(row => row.ColumnName).Distinct())
        {
            plan.Counts.Add(new TransferOpCount(
                FriendshipTable, column,
                friendshipCounts.Where(row => row.ColumnName == column && row.Kind == "Moved").Sum(row => row.Cnt),
                friendshipCounts.Where(row => row.ColumnName == column && row.Kind == "Skipped").Sum(row => row.Cnt)));
        }

        if (lockDecisionMoves)
        {
            var movedLock = await ExecAsync(
                $"UPDATE t SET t.UserId = @new OUTPUT @t, '{LockSettingsTable}', deleted.UserId, 'UserId', 'Moved', CAST(@old AS nvarchar(20)), CAST(@new AS nvarchar(20)) "
                + $"INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) FROM {LockSettingsTable} t WHERE t.UserId = @old",
                transferId, old, @new, cancellationToken);
            plan.Counts.Add(new TransferOpCount(LockSettingsTable, "UserId", movedLock, 0));
        }

        // Image rows follow the items / collections that moved: only their NAME changes to the new account's prefix (the copies already exist).
        var oldPrefix = Prefix(old);
        var newPrefix = Prefix(@new);
        var imagesRenamed = await db.Database.ExecuteSqlRawAsync(
            $"UPDATE ii SET ii.BlobName = @np + SUBSTRING(ii.BlobName, LEN(@op) + 1, 400) "
            + $"OUTPUT @t, '{ItemImagesTable}', inserted.Id, 'BlobName', 'Moved', deleted.BlobName, inserted.BlobName INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) "
            + "FROM images.ItemImages ii JOIN items.Items i ON i.Id = ii.ItemId "
            + $"WHERE i.UserId = @new AND LEFT(ii.BlobName, LEN(@op)) = @op AND EXISTS (SELECT 1 FROM {LedgerTable} c WHERE c.TransferId = @t AND c.TableName = 'items.Items' AND c.RowId = i.Id AND c.Kind = 'Moved')",
            [new SqlParameter("@t", transferId), new SqlParameter("@new", @new), new SqlParameter("@op", oldPrefix), new SqlParameter("@np", newPrefix)], cancellationToken);
        plan.Counts.Add(new TransferOpCount(ItemImagesTable, "BlobName", imagesRenamed, 0));

        var iconsRenamed = await db.Database.ExecuteSqlRawAsync(
            $"UPDATE c SET c.IconImageBlobName = @np + SUBSTRING(c.IconImageBlobName, LEN(@op) + 1, 400) "
            + $"OUTPUT @t, 'collections.Collections', inserted.Id, 'IconImageBlobName', 'Moved', deleted.IconImageBlobName, inserted.IconImageBlobName INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) "
            + $"FROM collections.Collections c WHERE c.UserId = @new AND c.IconImageBlobName IS NOT NULL AND LEFT(c.IconImageBlobName, LEN(@op)) = @op "
            + $"AND EXISTS (SELECT 1 FROM {LedgerTable} l WHERE l.TransferId = @t AND l.TableName = 'collections.Collections' AND l.ColumnName = 'UserId' AND l.RowId = c.Id AND l.Kind = 'Moved')",
            [new SqlParameter("@t", transferId), new SqlParameter("@new", @new), new SqlParameter("@op", oldPrefix), new SqlParameter("@np", newPrefix)], cancellationToken);
        plan.Counts.Add(new TransferOpCount("collections.Collections", "IconImageBlobName", iconsRenamed, 0));

        await VerifyAsync(transferId, old, @new, plan, before, lockDecisionMoves, cancellationToken);
        plan.Hash = await ComputeHashAsync(transferId, source, target, plan, lockDecisionMoves, lockFingerprint, allowOperatorTarget, cancellationToken);

        if (expectedHash is not null && !string.Equals(expectedHash, plan.Hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new TransferAbortedException(["dataChangedSinceDryRun"]);
        }

        return plan;
    }

    /// <summary>Conflicts that cannot be resolved without touching the new account's data or the earlier account's locks: the transfer stops.</summary>
    private async Task<(bool MoveSettings, string Fingerprint)> PreflightAsync(UserRef source, UserRef target, CancellationToken cancellationToken)
    {
        long old = source.Id, @new = target.Id;
        var aborts = new List<string>();

        if (await ScalarAsync(
                "SELECT COUNT_BIG(*) AS Value FROM collections.Collections a JOIN collections.Collections b ON b.UserId = @new AND b.NameNormalized = a.NameNormalized WHERE a.UserId = @old",
                0, old, @new, cancellationToken) > 0)
        {
            aborts.Add("collectionNameConflict");
        }

        if (await ScalarAsync(
                "SELECT (SELECT COUNT_BIG(*) FROM collections.CollectionCollaborators m JOIN collections.Collections c ON c.Id = m.CollectionId WHERE c.UserId = @old AND m.UserId = @new)"
                + " + (SELECT COUNT_BIG(*) FROM collections.CollectionInvitations i JOIN collections.Collections c ON c.Id = i.CollectionId WHERE c.UserId = @old AND i.InvitedUserId = @new AND i.Status = 'Pending')"
                + " + (SELECT COUNT_BIG(*) FROM collections.CollectionJoinRequests r JOIN collections.Collections c ON c.Id = r.CollectionId WHERE c.UserId = @old AND r.RequesterUserId = @new AND r.Status = 'Pending') AS Value",
                0, old, @new, cancellationToken) > 0)
        {
            aborts.Add("newAccountParticipatesInEarlierCollections");
        }

        var unexpected = await ScalarAsync(
            "SELECT (SELECT COUNT_BIG(*) FROM images.ItemImages ii JOIN items.Items i ON i.Id = ii.ItemId WHERE i.UserId = @old AND LEFT(ii.BlobName, LEN(@p)) <> @p)"
            + " + (SELECT COUNT_BIG(*) FROM collections.Collections c WHERE c.UserId = @old AND c.IconImageBlobName IS NOT NULL AND LEFT(c.IconImageBlobName, LEN(@p)) <> @p) AS Value",
            0, old, @new, cancellationToken, Prefix(old));
        if (unexpected > 0)
        {
            aborts.Add("unexpectedBlobPrefix");
        }

        // Lock passwords: the hash is user independent (ASP.NET Identity V3, salt inside), so it can move unchanged. It may only move when
        // that does not silently change what opens a locked Collection - the owner's password always wins over a Collection's own legacy hash.
        var oldHash = (await db.Database.SqlQueryRaw<string>(
            $"SELECT PasswordHash AS Value FROM {LockSettingsTable} WHERE UserId = @id", new SqlParameter("@id", old)).ToListAsync(cancellationToken)).FirstOrDefault();
        var newHash = (await db.Database.SqlQueryRaw<string>(
            $"SELECT PasswordHash AS Value FROM {LockSettingsTable} WHERE UserId = @id", new SqlParameter("@id", @new)).ToListAsync(cancellationToken)).FirstOrDefault();
        var oldLocks = await ScalarAsync(
            "SELECT (SELECT COUNT_BIG(*) FROM collections.Collections WHERE UserId = @old AND IsLocked = 1)"
            + " + (SELECT COUNT_BIG(*) FROM collections.CollectionMemberLocks WHERE UserId = @old AND IsLocked = 1) AS Value",
            0, old, @new, cancellationToken);

        var moveSettings = false;
        if (oldHash is null)
        {
            if (newHash is not null && oldLocks > 0)
            {
                aborts.Add("lockPasswordConflict");
            }
        }
        else if (newHash is null)
        {
            moveSettings = true;
        }
        else if (!string.Equals(oldHash, newHash, StringComparison.Ordinal) && oldLocks > 0)
        {
            aborts.Add("lockPasswordConflict");
        }

        if (aborts.Count > 0)
        {
            throw new TransferAbortedException(aborts);
        }

        // A digest of the earlier account's lock hash (never the hash itself) goes into the plan hash: changing the lock password after the dry run changes the plan.
        var fingerprint = oldHash is null ? "none" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(oldHash)));
        return (moveSettings, fingerprint);
    }

    private async Task<long> ScalarAsync(string sql, long transferId, long old, long @new, CancellationToken cancellationToken, string prefix)
    {
        var parameters = Ps(transferId, old, @new).Append(new SqlParameter("@p", prefix)).ToArray();
        return await db.Database.SqlQueryRaw<long>(sql, parameters).SingleAsync(cancellationToken);
    }

    private async Task MoveFriendshipsAsync(long transferId, long old, long @new, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQueryRaw<FriendshipRow>(
            $"SELECT Id, UserLowId, UserHighId, RequestedByUserId FROM {FriendshipTable} WHERE UserLowId = @old OR UserHighId = @old",
            new SqlParameter("@old", old)).ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            var other = row.UserLowId == old ? row.UserHighId : row.UserLowId;
            var newLow = Math.Min(@new, other);
            var newHigh = Math.Max(@new, other);
            var exists = other != @new && await db.Database.SqlQueryRaw<long>(
                $"SELECT COUNT_BIG(*) AS Value FROM {FriendshipTable} WHERE UserLowId = @a AND UserHighId = @b",
                new SqlParameter("@a", newLow), new SqlParameter("@b", newHigh)).SingleAsync(cancellationToken) > 0;

            if (other == @new || exists)
            {
                await db.Database.ExecuteSqlRawAsync(
                    $"INSERT INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) VALUES (@t, '{FriendshipTable}', @id, 'UserLowId', 'Skipped', @o, 'leftWithEarlierAccount')",
                    [new SqlParameter("@t", transferId), new SqlParameter("@id", row.Id), new SqlParameter("@o", old.ToString(CultureInfo.InvariantCulture))], cancellationToken);
                continue;
            }

            var newRequestedBy = row.RequestedByUserId == old ? @new : row.RequestedByUserId;
            await db.Database.ExecuteSqlRawAsync(
                $"UPDATE {FriendshipTable} SET UserLowId = @l, UserHighId = @h, RequestedByUserId = @r WHERE Id = @id",
                [new SqlParameter("@l", newLow), new SqlParameter("@h", newHigh), new SqlParameter("@r", newRequestedBy), new SqlParameter("@id", row.Id)], cancellationToken);

            await RecordMovedAsync(transferId, FriendshipTable, row.Id, "UserLowId", row.UserLowId, newLow, cancellationToken);
            await RecordMovedAsync(transferId, FriendshipTable, row.Id, "UserHighId", row.UserHighId, newHigh, cancellationToken);
            await RecordMovedAsync(transferId, FriendshipTable, row.Id, "RequestedByUserId", row.RequestedByUserId, newRequestedBy, cancellationToken);
        }
    }

    private sealed class FriendshipRow
    {
        public long Id { get; set; }

        public long UserLowId { get; set; }

        public long UserHighId { get; set; }

        public long RequestedByUserId { get; set; }
    }

    private async Task RecordMovedAsync(long transferId, string table, long rowId, string column, long previous, long current, CancellationToken cancellationToken)
    {
        if (previous == current)
        {
            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {LedgerTable} (TransferId, TableName, RowId, ColumnName, Kind, PreviousValue, NewValue) VALUES (@t, @tb, @id, @c, 'Moved', @p, @n)",
            [
                new SqlParameter("@t", transferId), new SqlParameter("@tb", table), new SqlParameter("@id", rowId), new SqlParameter("@c", column),
                new SqlParameter("@p", previous.ToString(CultureInfo.InvariantCulture)), new SqlParameter("@n", current.ToString(CultureInfo.InvariantCulture)),
            ], cancellationToken);
    }

    // ---------------------------------------------------------------- verification and hash

    private sealed record Snapshot(Dictionary<string, string> Checksums);

    private async Task<Snapshot> SnapshotAsync(long old, long @new, CancellationToken cancellationToken)
    {
        var sums = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (table, column, checksum) in UntouchedTables)
        {
            // READCOMMITTED: a read-only comparison must not hold range locks on other people's activity.
            var value = await db.Database.SqlQueryRaw<string>(
                $"SELECT CAST(COUNT_BIG(*) AS varchar(20)) + ':' + CAST(ISNULL(CHECKSUM_AGG({checksum}), 0) AS varchar(20)) AS Value FROM {table} WITH (READCOMMITTED) WHERE {column} IN (@a, @b)",
                new SqlParameter("@a", old), new SqlParameter("@b", @new)).SingleAsync(cancellationToken);
            sums[table] = value;
        }

        return new Snapshot(sums);
    }

    private async Task VerifyAsync(
        long transferId, long old, long @new, Plan plan, Snapshot before, bool lockMoved, CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        var after = await SnapshotAsync(old, @new, cancellationToken);

        foreach (var (table, checksum) in before.Checksums)
        {
            if (!string.Equals(after.Checksums[table], checksum, StringComparison.Ordinal))
            {
                failures.Add("untouchedDataChanged:" + table);
            }
        }

        foreach (var op in Ops)
        {
            var counted = plan.Counts.First(count => count.Table == op.Table && count.Column == op.Column);
            var remaining = await ScalarAsync($"SELECT COUNT_BIG(*) AS Value FROM {op.Table} t WHERE t.{op.Column} = @old", transferId, old, @new, cancellationToken);
            if (remaining != counted.Skipped)
            {
                failures.Add($"remainingReferences:{op.Key}");
            }

            var landed = await ScalarAsync(
                $"SELECT COUNT_BIG(*) AS Value FROM {op.Table} t WHERE t.{op.Column} = @new AND EXISTS (SELECT 1 FROM {LedgerTable} c WHERE c.TransferId = @t AND c.TableName = '{op.Table}' AND c.ColumnName = '{op.Column}' AND c.Kind = 'Moved' AND c.RowId = t.Id)",
                transferId, old, @new, cancellationToken);
            if (landed != counted.Moved)
            {
                failures.Add($"movedRowsNotInPlace:{op.Key}");
            }
        }

        var remainingFriendships = await ScalarAsync(
            $"SELECT COUNT_BIG(*) AS Value FROM {FriendshipTable} WHERE UserLowId = @old OR UserHighId = @old", transferId, old, @new, cancellationToken);
        var skippedFriendships = plan.Counts.Where(count => count.Table == FriendshipTable).Select(count => count.Skipped).DefaultIfEmpty(0).Max();
        if (remainingFriendships != skippedFriendships)
        {
            failures.Add("remainingReferences:" + FriendshipTable);
        }

        // Image rows of moved items all point at the new account's prefix; none is left pointing at the earlier one.
        var staleImages = await ScalarAsync(
            "SELECT COUNT_BIG(*) AS Value FROM images.ItemImages ii JOIN items.Items i ON i.Id = ii.ItemId WHERE i.UserId = @new AND LEFT(ii.BlobName, LEN(@p)) = @p",
            transferId, old, @new, cancellationToken, Prefix(old));
        if (staleImages != 0)
        {
            failures.Add("imageRowsStillOnEarlierPath");
        }

        if (lockMoved && await ScalarAsync($"SELECT COUNT_BIG(*) AS Value FROM {LockSettingsTable} WHERE UserId = @old", transferId, old, @new, cancellationToken) != 0)
        {
            failures.Add("lockSettingsNotMoved");
        }

        if (failures.Count > 0)
        {
            throw new TransferAbortedException(failures.Select(failure => "verificationFailed:" + failure).ToList());
        }
    }

    private async Task<string> ComputeHashAsync(long transferId, UserRef source, UserRef target, Plan plan, bool lockMoved, string lockFingerprint, bool allowOperatorTarget, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQueryRaw<LedgerRow>(
            $"SELECT TableName, RowId, ColumnName, Kind, PreviousValue, NewValue FROM {LedgerTable} WHERE TransferId = @t AND Kind IN ('Moved', 'Skipped')",
            new SqlParameter("@t", transferId)).ToListAsync(cancellationToken);
        var lines = rows
            .Select(row => string.Join('|', row.Kind, row.TableName, row.RowId.ToString(CultureInfo.InvariantCulture), row.ColumnName, row.PreviousValue, row.NewValue))
            .Concat(plan.Blobs.Select(blob => "blob|" + blob.Source + "|" + (blob.Length?.ToString(CultureInfo.InvariantCulture) ?? "missing")))
            .Append("lock|" + (lockMoved ? "move" : "keep") + "|" + lockFingerprint)
            .Append($"pair|{source.PublicCode}|{target.PublicCode}")
            // Only when the operator explicitly allowed an operator target, so every plan without the flag keeps its hash.
            .Concat(allowOperatorTarget ? ["operatorTarget|allowed"] : [])
            .OrderBy(line => line, StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)))).ToLowerInvariant();
    }

    private static void FillReport(TransferReport report, Plan plan)
    {
        report.PlanHash = plan.Hash;
        report.Counts.AddRange(plan.Counts.Where(count => count.Moved > 0 || count.Skipped > 0));
        report.BlobFiles = plan.Blobs.Count(blob => blob.Length is not null);
        report.BlobBytes = plan.Blobs.Sum(blob => blob.Length ?? 0);
        report.Warnings.AddRange(plan.Warnings.Distinct());
    }
}
