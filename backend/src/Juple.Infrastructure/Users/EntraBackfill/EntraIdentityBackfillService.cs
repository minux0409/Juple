using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Users.EntraBackfill;

public enum BackfillOutcome { DryRun, Completed, Failed }

/// <summary>Counts only - never an address, an object id or a name.</summary>
public sealed record BackfillReport(
    BackfillOutcome Outcome,
    string? FailureCode,
    int DirectoryUsers,
    int DirectoryUsersUnreadable,
    int RowsInTenant,
    int Matched,
    int NotInDirectory,
    int WouldChange,
    int Changed,
    int Unchanged,
    int ProviderNotConfirmed,
    int EmailNotAvailable,
    int DirectoryOnly,
    int RowsOfOtherTenants,
    int RowsOfJupleSignIn);

/// <summary>
/// One-time, operator-run copy of what Microsoft Graph reports about the EARLIER members of the configured tenant onto their
/// <c>ExternalIdentities</c> row: the address and the real provider. Rows match ONLY on (TenantId = the configured tenant, ObjectId =
/// the directory user's id) - never on an address, so two members sharing one address are never joined. Default is a dry run (nothing is
/// written). The whole directory is read first: a failure writes nothing and deletes nothing, and a value the directory did not give never
/// overwrites a stored one, so a repeat run is a no-op. Authentication data (TenantId, ObjectId, UserId) is never touched; rows of any
/// other tenant, and the rows Juple's own sign-in creates, are only counted.
/// </summary>
public sealed class EntraIdentityBackfillService(JupleDbContext db, IEntraUserLister lister, EntraAccountDeletionOptions options)
{
    public async Task<BackfillReport> RunAsync(bool execute, CancellationToken cancellationToken = default)
    {
        if (!options.Enabled || options.TenantId == Guid.Empty)
        {
            return Empty(BackfillOutcome.Failed, "directoryNotConfigured");
        }

        EntraUserListing listing;
        try
        {
            listing = await lister.ListAllAsync(cancellationToken);
        }
        catch (EntraDirectoryException exception)
        {
            return Empty(BackfillOutcome.Failed, exception.Code);
        }

        var byId = new Dictionary<Guid, EntraDirectoryUser>();
        foreach (var user in listing.Users)
        {
            byId[user.ObjectId] = user;
        }

        var inTenant = await db.ExternalIdentities.Where(identity => identity.TenantId == options.TenantId).ToListAsync(cancellationToken);
        var otherTenants = await db.ExternalIdentities.CountAsync(identity => identity.TenantId != options.TenantId && identity.TenantId != JupleIdentity.TenantId, cancellationToken);
        var juple = await db.ExternalIdentities.CountAsync(identity => identity.TenantId == JupleIdentity.TenantId, cancellationToken);

        int matched = 0, missing = 0, wouldChange = 0, unchanged = 0, noProvider = 0, noEmail = 0;
        var matchedIds = new HashSet<Guid>();
        foreach (var row in inTenant)
        {
            if (!byId.TryGetValue(row.ObjectId, out var user))
            {
                missing++;
                continue;
            }

            matched++;
            matchedIds.Add(row.ObjectId);
            if (user.Provider is null && row.SignInProvider is null)
            {
                noProvider++;
            }

            if (user.Email is null && row.Email is null)
            {
                noEmail++;
            }

            if (row.RecordDirectoryInfo(user.Email, user.Provider))
            {
                wouldChange++;
            }
            else
            {
                unchanged++;
            }
        }

        var changed = 0;
        if (execute)
        {
            changed = await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            // The dry run read the same rows into the change tracker; nothing is saved.
            db.ChangeTracker.Clear();
        }

        return new BackfillReport(
            execute ? BackfillOutcome.Completed : BackfillOutcome.DryRun, null, listing.Users.Count, listing.Unreadable, inTenant.Count, matched, missing,
            wouldChange, changed, unchanged, noProvider, noEmail, listing.Users.Count(user => !inTenant.Any(row => row.ObjectId == user.ObjectId)),
            otherTenants, juple);
    }

    private static BackfillReport Empty(BackfillOutcome outcome, string code) =>
        new(outcome, code, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
