using Juple.Domain.Admin;
using Juple.Infrastructure.Users.ContentTransfer;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Users;

/// <summary>
/// The operator rules of the transfer: the earlier account may never hold an admin grant; the new account may only when the operator names
/// <c>--allow-operator-target</c>, which is part of the plan hash and of the rollback. A transfer never changes a grant or an operator identity.
/// </summary>
public sealed partial class AccountContentTransferIntegrationTests
{
    private async Task<(long Id, string Code)> OperatorTargetPairAsync(bool operatorTarget)
    {
        var target = await NewSocialAccountAsync();
        if (operatorTarget)
        {
            _db.AdminUsers.Add(new AdminUser(target.Id, AdminRole.Owner, null, DateTimeOffset.UtcNow));
            _db.AdminIdentities.Add(new AdminIdentity(target.Id, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow));
            await _db.SaveChangesAsync();
        }

        return target;
    }

    /// <summary>Everything an operator is: the grants and the identities, as one comparable value.</summary>
    private async Task<string> OperatorStateAsync() =>
        string.Join(";", (await _db.AdminUsers.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).Select(a => $"u{a.UserId}:{a.Role}:{a.IsActive}")
            .Concat((await _db.AdminIdentities.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).Select(a => $"i{a.UserId}:{a.TenantId}:{a.ObjectId}")));

    [Fact]
    public async Task An_operator_target_needs_the_explicit_flag_in_every_step_and_nothing_about_the_operator_changes()
    {
        var old = await NewEarlierAccountAsync();
        var target = await OperatorTargetPairAsync(operatorTarget: true);
        var other = await NewSocialAccountAsync();
        var link = await NewLinkAsync(old.Id);
        var otherLink = await NewLinkAsync(target.Id);   // the new account's own content stays untouched
        var operatorBefore = await OperatorStateAsync();
        var service = NewService();

        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.DryRunAsync(old.Code, target.Code)).Aborts);
        var dry = await service.DryRunAsync(old.Code, target.Code, allowOperatorTarget: true);
        Assert.Equal(TransferOutcome.DryRun, dry.Outcome);
        Assert.Empty(dry.Aborts);

        // Without the flag the same confirmed plan is refused, and nothing is recorded or moved.
        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.ExecuteAsync(old.Code, target.Code, "consent", dry.PlanHash!)).Aborts);
        Assert.Equal(old.Id, await OwnerOfAsync(link));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM users.AccountContentTransfers WHERE SourceUserId = @p0", old.Id));

        var done = await service.ExecuteAsync(old.Code, target.Code, "consent", dry.PlanHash!, allowOperatorTarget: true);
        Assert.Equal(TransferOutcome.Completed, done.Outcome);
        Assert.Equal(target.Id, await OwnerOfAsync(link));
        Assert.Equal(target.Id, await OwnerOfAsync(otherLink));
        Assert.Equal(operatorBefore, await OperatorStateAsync());

        var verify = await service.InspectAsync(done.TransferId!.Value);
        Assert.Contains("rollbackPossible:yes", verify.Notes);

        // Rollback is protected the same way.
        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.RollbackAsync(done.TransferId!.Value, "undo")).Aborts);
        Assert.Equal(target.Id, await OwnerOfAsync(link));
        Assert.Equal(TransferOutcome.RolledBack, (await service.RollbackAsync(done.TransferId!.Value, "undo", allowOperatorTarget: true)).Outcome);
        Assert.Equal(old.Id, await OwnerOfAsync(link));
        Assert.Equal(target.Id, await OwnerOfAsync(otherLink));
        Assert.Equal(operatorBefore, await OperatorStateAsync());
        _ = other;
    }

    [Fact]
    public async Task An_earlier_account_with_an_admin_grant_is_never_transferred_even_with_the_flag()
    {
        var old = await NewEarlierAccountAsync();
        _db.AdminUsers.Add(new AdminUser(old.Id, AdminRole.Owner, null, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        var target = await OperatorTargetPairAsync(operatorTarget: true);
        var link = await NewLinkAsync(old.Id);
        var service = NewService();

        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.DryRunAsync(old.Code, target.Code, allowOperatorTarget: true)).Aborts);
        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.ExecuteAsync(old.Code, target.Code, "consent", new string('a', 64), allowOperatorTarget: true)).Aborts);
        Assert.Equal(old.Id, await OwnerOfAsync(link));

        // Not even a deactivated grant row lets it through.
        await ExecAsync("UPDATE admin.AdminUsers SET IsActive = 0 WHERE UserId = {0}", old.Id);
        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.DryRunAsync(old.Code, target.Code, allowOperatorTarget: true)).Aborts);
    }

    [Fact]
    public async Task The_flag_is_part_of_the_plan_hash_and_changes_nothing_for_an_ordinary_pair()
    {
        var old = await NewEarlierAccountAsync();
        var target = await NewSocialAccountAsync();
        var link = await NewLinkAsync(old.Id);
        var service = NewService();

        var plain = await service.DryRunAsync(old.Code, target.Code);
        var flagged = await service.DryRunAsync(old.Code, target.Code, allowOperatorTarget: true);
        Assert.NotEqual(plain.PlanHash, flagged.PlanHash);
        Assert.Equal(plain.PlanHash, (await service.DryRunAsync(old.Code, target.Code)).PlanHash);   // stable without it, as before

        // A plan confirmed without the flag is not the plan run with it.
        Assert.NotEqual(TransferOutcome.Completed, (await service.ExecuteAsync(old.Code, target.Code, "consent", plain.PlanHash!, allowOperatorTarget: true)).Outcome);
        Assert.Equal(old.Id, await OwnerOfAsync(link));
        Assert.Equal(TransferOutcome.Completed, (await service.ExecuteAsync(old.Code, target.Code, "consent", plain.PlanHash!)).Outcome);
    }

    [Fact]
    public async Task A_grant_given_to_the_earlier_account_after_the_dry_run_stops_Execute()
    {
        var old = await NewEarlierAccountAsync();
        var target = await OperatorTargetPairAsync(operatorTarget: true);
        var link = await NewLinkAsync(old.Id);
        var service = NewService();
        var dry = await service.DryRunAsync(old.Code, target.Code, allowOperatorTarget: true);

        _db.AdminUsers.Add(new AdminUser(old.Id, AdminRole.Admin, null, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();

        Assert.Contains("operatorAccountsCannotBeTransferred", (await service.ExecuteAsync(old.Code, target.Code, "consent", dry.PlanHash!, allowOperatorTarget: true)).Aborts);
        Assert.Equal(old.Id, await OwnerOfAsync(link));
    }
}
