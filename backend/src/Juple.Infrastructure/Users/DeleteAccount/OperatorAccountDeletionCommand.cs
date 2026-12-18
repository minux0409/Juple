using System.Security.Cryptography;
using System.Text;
using Juple.Application.Billing;
using Juple.Application.Identity;
using Juple.Application.Users;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Admin;
using Juple.Domain.Billing;
using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Juple.Infrastructure.Users.DeleteAccount;

/// <summary>
/// The one-shot runtime mode <c>--delete-accounts-by-operator</c> (same image as the API, started by hand as a Container Apps Job execution;
/// never an HTTP endpoint). For abandoned accounts an Owner has decided to remove, including ones that can no longer sign in at all.
/// Only the named Juple IDs, on a database with every migration of this build; the deletion itself is <see cref="IDeleteAccountService"/>, the same one a member's own deletion runs.
/// Default is a dry run; <c>--execute</c> needs the plan hash that dry run printed. Output carries codes, counts and ids only.
/// Exit codes: 0 done / dry run clean, 2 stopped by a check, 1 failure.
/// </summary>
public static class OperatorAccountDeletionCommand
{
    private const int MaxTargets = 50;
    private const int MaxReasonLength = 200;
    private const int MinProviderReasonLength = 20;

    /// <summary>
    /// Why an Owner may remove a Google / Apple account without the person doing it in the app. An operator cannot verify consent by
    /// itself: the Owner states the basis and the reason, both are part of the confirmed plan and of every audit record.
    /// </summary>
    private static readonly string[] ProviderBases = ["ownerConsent", "operatorTestAccount", "policyOrSafety"];

    /// <param name="KeptRecords">What stays behind for a paid account, for the audit record: ids, terms version and date only.</param>
    private sealed record Target(
        string Code, long UserId, bool HasIdentity, string Line, IReadOnlyList<string> Blockers, IReadOnlyList<string> Warnings,
        string? KeptRecords = null, IReadOnlyList<string>? Info = null);

    public static async Task<int> RunAsync(string[] args, IServiceProvider services, TextWriter output, CancellationToken cancellationToken = default)
    {
        string? Value(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        var operatorCode = (Value("--operator") ?? string.Empty).Trim().ToUpperInvariant();
        var codes = (Value("--ids") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(code => code.Replace("-", string.Empty).ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (codes.Count is 0 or > MaxTargets)
        {
            output.WriteLine("delete.stop idsRequired");
            return 2;
        }

        // Why these accounts go and on whose approval, in the operator's words; kept with every audit record and part of the plan.
        var reason = (Value("--reason") ?? string.Empty).Trim();
        if (reason.Length > MaxReasonLength || reason.Any(char.IsControl))
        {
            output.WriteLine("delete.stop reasonTooLong");
            return 2;
        }

        // Only for Juple Google / Apple sign-in accounts; Entra accounts and accounts without any sign-in never need it.
        var providerBasis = (Value("--provider-basis") ?? string.Empty).Trim();

        long operatorId;
        var targets = new List<Target>();
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JupleDbContext>();
            // A build ahead of its database would delete with rules the schema cannot hold (legal retention, for one): stop first.
            if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
            {
                output.WriteLine("delete.stop databaseBehindBuild");
                return 2;
            }

            var owner = await (
                from user in db.Users.AsNoTracking()
                join admin in db.AdminUsers on user.Id equals admin.UserId
                where user.PublicCode == operatorCode && admin.IsActive && admin.Role == AdminRole.Owner
                select (long?)user.Id).SingleOrDefaultAsync(cancellationToken);
            if (owner is null)
            {
                output.WriteLine("delete.stop operatorIsNotAnActiveOwner");
                return 2;
            }

            operatorId = owner.Value;
            // Built already in the dry run: a job that cannot run the deletion must say so before anyone confirms a plan.
            _ = scope.ServiceProvider.GetRequiredService<IDeleteAccountService>();
            foreach (var code in codes)
            {
                targets.Add(await InspectAsync(scope.ServiceProvider, code, operatorId, providerBasis, reason, cancellationToken));
            }
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"operator={operatorId}\nreason={reason}\nproviderBasis={providerBasis}\n" + string.Join('\n', targets.Select(target => target.Line))))).ToLowerInvariant();
        foreach (var target in targets)
        {
            output.WriteLine($"delete.account {target.Line}");
            foreach (var info in target.Info ?? [])
            {
                output.WriteLine($"delete.info {target.Code} {info}");
            }
            foreach (var warning in target.Warnings)
            {
                output.WriteLine($"delete.warning {target.Code} {warning}");
            }

            foreach (var blocker in target.Blockers)
            {
                output.WriteLine($"delete.stop {target.Code} {blocker}");
            }
        }

        output.WriteLine($"delete.summary accounts={targets.Count} blocked={targets.Count(target => target.Blockers.Count > 0)}");
        output.WriteLine($"delete.planHash {hash}");

        // One blocked account stops the whole run: the confirmed plan is the whole list or nothing.
        if (targets.Any(target => target.Blockers.Count > 0))
        {
            output.WriteLine("delete.outcome Aborted");
            return 2;
        }

        if (!args.Contains("--execute", StringComparer.Ordinal))
        {
            output.WriteLine("delete.outcome DryRun");
            return 0;
        }

        if (!string.Equals(Value("--confirm-hash"), hash, StringComparison.Ordinal))
        {
            output.WriteLine("delete.stop dataChangedSinceDryRun");
            output.WriteLine("delete.outcome Aborted");
            return 2;
        }

        var deleted = 0;
        foreach (var target in targets)
        {
            await using var scope = services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            var db = provider.GetRequiredService<JupleDbContext>();
            var clock = provider.GetRequiredService<TimeProvider>();
            var guard = provider.GetRequiredService<IAccountTransferGuard>();
            await using var write = await guard.TryBeginWriteAsync(target.UserId, cancellationToken);
            // Read again under the lock: the account may have changed since the plan was printed (someone signed in, bought, was granted a role).
            var again = write is null ? null : await InspectAsync(provider, target.Code, operatorId, providerBasis, reason, cancellationToken);
            if (again is null || again.Blockers.Count > 0 || again.Line != target.Line)
            {
                output.WriteLine($"delete.stop {target.Code} changedDuringRun");
                output.WriteLine($"delete.outcome Aborted deleted={deleted}");
                return 2;
            }

            await AuditAsync(db, operatorId, AdminAuditActions.OperatorDeletionStarted, target, reason, clock, cancellationToken);
            try
            {
                await provider.GetRequiredService<IDeleteAccountService>().DeleteAsync(target.UserId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                output.WriteLine($"delete.stop {target.Code} failed:{exception.GetType().Name}");
                output.WriteLine($"delete.outcome Failed deleted={deleted}");
                return 1;
            }

            db.ChangeTracker.Clear();
            await AuditAsync(db, operatorId, AdminAuditActions.OperatorDeletionCompleted, target, reason, clock, cancellationToken);
            deleted++;
            output.WriteLine($"delete.done {target.Code} id={target.UserId}");
        }

        output.WriteLine($"delete.outcome Completed deleted={deleted}");
        return 0;
    }

    private static async Task AuditAsync(JupleDbContext db, long operatorId, string action, Target target, string reason, TimeProvider clock, CancellationToken cancellationToken)
    {
        var detail = string.Join("; ", new[] { $"User {target.UserId} operator cleanup", target.KeptRecords, reason }
            .Where(part => !string.IsNullOrEmpty(part)));
        db.AdminAuditLogs.Add(new AdminAuditLog(
            operatorId, action, AdminAuditTargets.Account, target.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            detail.Length > AdminAuditLog.MaxDetailLength ? detail[..AdminAuditLog.MaxDetailLength] : detail, clock.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<Target> InspectAsync(
        IServiceProvider services, string code, long operatorId, string providerBasis, string reason, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<JupleDbContext>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var user = await db.Users.AsNoTracking().Where(candidate => candidate.PublicCode == code)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.AcceptedTermsVersion,
                candidate.TermsAcceptedAtUtc,
                HasTrialWindow = candidate.MembershipTrialStartedAtUtc != null || candidate.TrialStartedAtUtc != null,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return new Target(code, 0, false, $"{code} missing", ["memberNotFound"], []);
        }

        var id = user.Id;
        var blockers = new List<string>();
        var warnings = new List<string>();

        if (id == operatorId
            || await db.AdminUsers.AnyAsync(admin => admin.UserId == id, cancellationToken)
            || await services.GetRequiredService<Juple.Application.Admin.IAdminIdentityStore>().IsOperatorAsync(id, cancellationToken))
        {
            blockers.Add("operatorAccount");
        }

        var identities = await db.ExternalIdentities.AsNoTracking().Where(identity => identity.UserId == id)
            .Select(identity => new { identity.TenantId, identity.ObjectId, identity.SignInProvider })
            .ToListAsync(cancellationToken);
        var social = await db.SocialIdentities.AsNoTracking().Where(identity => identity.UserId == id)
            .Select(identity => new { identity.Id, identity.Provider, identity.CreatedAtUtc, identity.LastSignInAtUtc })
            .SingleOrDefaultAsync(cancellationToken);
        var hasJupleTenant = identities.Any(identity => identity.TenantId == JupleIdentity.TenantId);
        var info = new List<string>();

        // A Google / Apple account normally ends by the person's own deletion in the app. An Owner may remove one only with a stated basis
        // and reason (both in the plan hash and the audit record); the deletion itself is the same service as the person's own, which ends
        // every Juple session and refresh token, removes the sign-in link and queues the Apple token revocation. Content transfer
        // destinations stay protected below, and so do operator accounts above.
        var providerLabel = social is not null ? social.Provider.ToString() : hasJupleTenant ? "JupleTenantOnly" : identities.Count > 0 ? "Entra" : "none";
        if (social is not null || hasJupleTenant)
        {
            if (social is null || !hasJupleTenant)
            {
                // Half a sign-in account: do not guess which half is right.
                blockers.Add("providerIdentityInconsistent");
            }
            else if (!ProviderBases.Contains(providerBasis, StringComparer.Ordinal))
            {
                blockers.Add("providerAccountBasisRequired");
            }
            else if (reason.Length < MinProviderReasonLength)
            {
                blockers.Add("providerAccountReasonRequired");
            }

            if (social is not null)
            {
                info.Add($"provider={social.Provider} created={social.CreatedAtUtc:O} lastSignIn={social.LastSignInAtUtc:O}");
                info.Add($"providerTokens={await db.ProviderTokens.CountAsync(token => token.SocialIdentityId == social.Id, cancellationToken)}");
                if (social.Provider == IdentityProvider.Apple)
                {
                    warnings.Add("appleTokenRevocationFollowsDeletion");
                }
            }
        }

        if (await db.AccountContentTransfers.AnyAsync(
                transfer => transfer.TargetUserId == id && transfer.Status == "Completed", cancellationToken))
        {
            blockers.Add("contentTransferDestination");
        }

        if (await db.AccountContentTransfers.AnyAsync(
                transfer => (transfer.SourceUserId == id || transfer.TargetUserId == id) && transfer.Status == "Running", cancellationToken))
        {
            blockers.Add("accountTransferInProgress");
        }

        var purchases = await db.StorePurchases.AsNoTracking().Where(purchase => purchase.UserId == id)
            .Select(purchase => new { purchase.Id, purchase.State, purchase.AccessEndsAtUtc, purchase.AutoRenews })
            .ToListAsync(cancellationToken);
        if (purchases.Any(purchase => purchase.State is StorePurchaseState.Pending or StorePurchaseState.Active
                    or StorePurchaseState.GracePeriod or StorePurchaseState.OnHold or StorePurchaseState.Paused
                || (purchase.State != StorePurchaseState.Revoked && (purchase.AutoRenews == true || purchase.AccessEndsAtUtc > now))))
        {
            blockers.Add("activePaidSubscription");
        }

        if (purchases.Count > 0)
        {
            warnings.Add("storeRecordsKeptDetached");
        }

        var grants = await db.Set<MembershipGrant>().CountAsync(grant => grant.UserId == id && grant.RevokedAtUtc == null, cancellationToken);
        if (grants > 0)
        {
            warnings.Add("membershipGrantRemoved");
        }

        // Other members' data must not go with it: people in this account's Collections, what they put or wrote there, and rows this
        // account created for other people elsewhere.
        var owned = db.Collections.Where(collection => collection.UserId == id).Select(collection => collection.Id);
        var otherMembers = await db.CollectionCollaborators.CountAsync(
            member => member.UserId != id && (owned.Contains(member.CollectionId) || member.CreatedByUserId == id), cancellationToken);
        var otherLinks = await db.CollectionItems.CountAsync(
            entry => owned.Contains(entry.CollectionId) && entry.AddedByUserId != id, cancellationToken);
        var otherComments = await db.CollectionItemComments.CountAsync(
            comment => owned.Contains(comment.CollectionId) && comment.UserId != null && comment.UserId != id, cancellationToken);
        var otherProposals = await db.CollectionLinkSubmissions.CountAsync(
            proposal => owned.Contains(proposal.CollectionId) && proposal.SubmittedByUserId != id, cancellationToken);
        if (otherMembers + otherLinks + otherComments + otherProposals > 0)
        {
            blockers.Add("otherMembersDataAffected");
        }

        var prefix = $"items/{id}/";
        if (await db.ItemImages.AnyAsync(
                image => image.BlobName.StartsWith(prefix) && db.Items.Any(item => item.Id == image.ItemId && item.UserId != id), cancellationToken)
            || await db.Collections.AnyAsync(
                collection => collection.UserId != id && collection.IconImageBlobName != null && collection.IconImageBlobName.StartsWith(prefix),
                cancellationToken))
        {
            blockers.Add("imagesUsedByAnotherAccount");
        }

        // The Entra sign-in account must go with the data, and the free-trial memory must be writable.
        var identity = identities.FirstOrDefault(candidate => candidate.TenantId != JupleIdentity.TenantId);
        if (identity is null)
        {
            // A Google / Apple account has its sign-in in the Juple tenant, not in a directory: nothing to delete there, nothing missing.
            if (identities.Count == 0 && social is null)
            {
                warnings.Add("noSignInIdentity");
            }
        }
        else
        {
            var entra = services.GetRequiredService<EntraAccountDeletionOptions>();
            // A sign-in of a tenant this API no longer accepts cannot reach Juple any more. The data goes; that directory is not ours to
            // touch from here (the same outcome the member's own deletion would have), and the plan says so.
            var acceptedTenant = services.GetRequiredService<IConfiguration>()["Authentication:EntraExternalId:TenantId"];
            if (Guid.TryParse(acceptedTenant, out var accepted) && identity.TenantId != accepted && identity.TenantId != entra.TenantId)
            {
                warnings.Add("retiredTenantSignInNotDeleted");
            }
            else if (!entra.Enabled || identity.TenantId != entra.TenantId)
            {
                blockers.Add("directoryDeletionDisabled");
            }
            else
            {
                var email = await services.GetRequiredService<IEntraIdentityDirectory>()
                    .GetSignInEmailAsync(new ExternalIdentityPrincipal(identity.TenantId, identity.ObjectId), cancellationToken);
                if (services.GetRequiredService<ITrialIdentityHasher>().HashEmail(email) is null)
                {
                    if (user.HasTrialWindow && identity.SignInProvider == EntraSignInProvider.Email)
                    {
                        blockers.Add("trialMemoryUnavailable");
                    }
                    else
                    {
                        warnings.Add("signInEmailUnavailable");
                    }
                }
            }
        }

        var links = await db.Items.CountAsync(item => item.UserId == id, cancellationToken);
        var collections = await owned.CountAsync(cancellationToken);
        var comments = await db.CollectionItemComments.CountAsync(comment => comment.UserId == id, cancellationToken);
        var friends = await db.Friendships.CountAsync(friendship => friendship.UserLowId == id || friendship.UserHighId == id, cancellationToken);
        var inquiries = await db.SupportInquiries.CountAsync(inquiry => inquiry.UserId == id, cancellationToken);
        var line = $"{code} id={id} provider={providerLabel} identities={identities.Count} links={links} collections={collections} comments={comments} inquiries={inquiries} "
            + $"friends={friends} purchases={purchases.Count} grants={grants}";
        // The payment rows stay (detached); this keeps whose contract they were, under which terms.
        var keptRecords = purchases.Count == 0
            ? null
            : $"juple={code} storePurchases={string.Join(',', purchases.Select(purchase => purchase.Id).Order())} "
                + $"terms={user.AcceptedTermsVersion}@{user.TermsAcceptedAtUtc:O}";
        if (social is not null)
        {
            keptRecords = string.Join(' ', new[] { keptRecords, $"providerAccount={social.Provider} basis={providerBasis}" }.Where(part => part is not null));
        }

        return new Target(code, id, identity is not null, line, blockers, warnings, keptRecords, info);
    }
}
