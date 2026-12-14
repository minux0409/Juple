using System.Globalization;
using Juple.Application.Billing;
using Juple.Application.Users.DeleteAccount;
using Juple.Application.Collections.Locking;
using Juple.Application.Identity;
using Juple.Domain.Billing;
using Juple.Domain.Identity;
using Juple.Application.Users.CurrentUser;
using Juple.Domain.Users;

namespace Juple.Application.Users.BootstrapCurrentUser;

public sealed class CurrentUserBootstrapService(
    ICurrentUserProvisioningStore provisioningStore,
    IEntitlementService entitlementService,
    TimeProvider timeProvider,
    EntraAccountDeletionOptions entraOptions,
    IEntraIdentityDeletionService entraDeletionService,
    IEntraIdentityDirectory entraDirectory,
    ITrialIdentityHasher trialIdentityHasher,
    BillingOptions billingOptions) : ICurrentUserBootstrapService
{
    private const int PreferredLocaleMaxLength = 35;
    private const int TimeZoneIdMaxLength = 100;

    public async Task<CurrentUserBootstrapResult> BootstrapAsync(
        ExternalIdentityPrincipal externalIdentity,
        BootstrapCurrentUserCommand command,
        CancellationToken cancellationToken = default)
    {
        // timeZoneId is validated unconditionally, before the existing-identity check below -
        // unlike preferredLocale, it's needed either way: to sync an already-provisioned User's
        // timezone (device timezone can legitimately change after first bootstrap - travel, or a
        // stale/placeholder initial value), or to create a brand-new one.
        var timeZoneId = ValidateTimeZoneId(command.TimeZoneId);
        var utcNow = timeProvider.GetUtcNow();

        // Deliberately checked - and returned on - before validating preferredLocale below: an
        // already-provisioned user must keep getting a successful (Plan-carrying) response every
        // time this runs (every app launch/sign-in - see mobile's AuthContext), even if the device
        // happens to report a preferredLocale that would fail validation - only building a new
        // User actually needs a valid locale.
        var existingPlan = await provisioningStore.TrySyncTimeZoneAndGetPlanAsync(
            externalIdentity, timeZoneId, utcNow, cancellationToken);
        // A successful sync stores exactly this validated value (a failed write fails the bootstrap), so it is the
        // canonical zone from here on.
        if (existingPlan is { } plan)
        {
            var existingEntitlement = await entitlementService.GetForIdentityAsync(externalIdentity, cancellationToken);
            // A Google / Apple account was created during sign-in; its first bootstrap is what tells the app it is new.
            var welcomedAccountCreatedAt = externalIdentity.TenantId == JupleIdentity.TenantId
                ? await provisioningStore.TryClaimWelcomeAsync(externalIdentity, utcNow, cancellationToken)
                : null;
            return new CurrentUserBootstrapResult(
                plan,
                timeZoneId,
                existingEntitlement,
                await entitlementService.GetStoreSubscriptionForIdentityAsync(externalIdentity, cancellationToken),
                welcomedAccountCreatedAt is not null,
                welcomedAccountCreatedAt is { } createdAt && TrialPolicy.GrantedFreshTrial(true, existingEntitlement, createdAt));
        }

        // A Juple token without an account belongs to a deleted one. Only signing in with Google / Apple creates a Juple account.
        if (externalIdentity.TenantId == JupleIdentity.TenantId)
        {
            throw new CurrentJupleUserNotFoundException();
        }

        var preferredLocale = NormalizePreferredLocale(command.PreferredLocale);

        // No Juple account exists for this identity. Creating one is an explicit act - a person signing up or signing in
        // again - never a side effect of a stale session. Account deletion also deletes the Entra External ID sign-in account
        // (EntraAccountDeletion:Enabled - after the Juple data, through a durable pending row the retry Job finishes), but until
        // Entra confirms - or wherever the feature is off - a refresh token or browser SSO session that still works would
        // otherwise re-create the account silently, e.g. from a second device or a restored session right after the account
        // was deleted. Account creation therefore
        // needs a sign-in that happened just now (the same server-verified auth_time rule as account deletion). Fail closed:
        // a token with no auth_time, an unreadable one, a stale one or one from the future all refuse creation (DEV and PROD
        // API registrations emit auth_time). The client answers the 403 by asking for the credentials again (prompt=login).
        // An EXISTING account returned above is never gated.
        RecentAuthentication.Require(command.AuthenticatedAtUtc, utcNow);

        // The account this identity used to have is being deleted and its sign-in account is not gone yet: the old password must not
        // yield a fresh account. (A pending deletion is finished here first when it can be - see IsStillPendingAsync.)
        if (entraOptions.Enabled && await entraDeletionService.IsStillPendingAsync(externalIdentity, cancellationToken))
        {
            throw new AccountDeletionPendingException();
        }

        // Resolve the trusted email BEFORE publishing the account. A directory failure must not
        // leave an account visible to another request which could grant a fresh trial instead.
        // No database transaction or lock is held while waiting for the directory.
        var emailHash = entraOptions.Enabled
            ? trialIdentityHasher.HashEmail(await entraDirectory.GetSignInEmailAsync(externalIdentity, cancellationToken))
            : null;
        var officialTrial = billingOptions.ProgramEnabled;
        if (officialTrial && entraOptions.Enabled && emailHash is null)
        {
            throw new InvalidOperationException("A verified sign-in email is required before creating a membership account.");
        }
        var createdPlan = await provisioningStore.CreateAsync(
            new CurrentUserBootstrapData(
                externalIdentity,
                preferredLocale,
                timeZoneId,
                DefaultCurrencyCode: null,
                utcNow,
                emailHash,
                officialTrial ? trialIdentityHasher.Hash(externalIdentity) : null,
                officialTrial ? TrialPolicy.WindowFor(utcNow, billingOptions.ProgramStartAtUtc
                    ?? throw new InvalidOperationException("Billing:ProgramStartAtUtc is required while the program is enabled.")) : null),
            cancellationToken);
        var entitlement = await entitlementService.GetForIdentityAsync(externalIdentity, cancellationToken);
        var createdAccount = provisioningStore.CreatedAccount;
        return new CurrentUserBootstrapResult(
            createdPlan,
            timeZoneId,
            entitlement,
            await entitlementService.GetStoreSubscriptionForIdentityAsync(externalIdentity, cancellationToken),
            createdAccount,
            // The account was created with utcNow as its creation instant (CurrentUserBootstrapData above).
            TrialPolicy.GrantedFreshTrial(createdAccount, entitlement, utcNow));
    }

    private static string NormalizePreferredLocale(string? preferredLocale)
    {
        if (string.IsNullOrWhiteSpace(preferredLocale)
            || preferredLocale.Length > PreferredLocaleMaxLength)
        {
            throw new InvalidCurrentUserBootstrapRequestException(
                "preferredLocale",
                "A valid preferred locale is required.");
        }

        try
        {
            return CultureInfo.GetCultureInfo(preferredLocale.Trim()).Name;
        }
        catch (CultureNotFoundException)
        {
            throw new InvalidCurrentUserBootstrapRequestException(
                "preferredLocale",
                "A valid preferred locale is required.");
        }
    }

    private static string ValidateTimeZoneId(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId)
            || timeZoneId.Length > TimeZoneIdMaxLength)
        {
            throw new InvalidCurrentUserBootstrapRequestException(
                "timeZoneId",
                "A valid IANA time zone ID is required.");
        }

        var normalizedTimeZoneId = timeZoneId.Trim();
        if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(normalizedTimeZoneId, out _))
        {
            throw new InvalidCurrentUserBootstrapRequestException(
                "timeZoneId",
                "A valid IANA time zone ID is required.");
        }

        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(normalizedTimeZoneId);
            return normalizedTimeZoneId;
        }
        catch (TimeZoneNotFoundException)
        {
            throw new InvalidCurrentUserBootstrapRequestException(
                "timeZoneId",
                "A valid IANA time zone ID is required.");
        }
        catch (InvalidTimeZoneException)
        {
            throw new InvalidCurrentUserBootstrapRequestException(
                "timeZoneId",
                "A valid IANA time zone ID is required.");
        }
    }
}
