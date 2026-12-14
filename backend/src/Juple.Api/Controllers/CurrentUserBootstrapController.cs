using Juple.Api.Authentication;
using Juple.Api.Billing;
using System.Text.Json.Serialization;
using Juple.Api.Collections;
using Juple.Api.Configuration;
using Juple.Application.Collections.Locking;
using Juple.Domain.Billing;
using Juple.Application.Identity;
using Juple.Application.Users.CurrentUser;
using Juple.Application.Users.BootstrapCurrentUser;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Juple.Api.Controllers;

[ApiController]
[Route("api/v1/users/me")]
[Authorize(Policy = AuthorizationPolicies.JupleUser)]
[Juple.Api.Safety.AllowWithoutTermsAcceptance]
[AllowWhenSubscriptionExpired]
public sealed class CurrentUserBootstrapController : ControllerBase
{
    [HttpPost("bootstrap")]
    public async Task<IActionResult> BootstrapAsync(
        BootstrapCurrentUserRequest request,
        [FromServices] IExternalIdentityAccessor externalIdentityAccessor,
        [FromServices] ICurrentUserBootstrapService bootstrapService,
        [FromServices] MobileVersionPolicySource versionPolicy,
        [FromServices] ICurrentJupleUserAccessor currentUserAccessor,
        [FromServices] Juple.Application.Safety.ITermsConsentService termsService,
        [FromServices] Juple.Application.Billing.IDataRetentionService dataRetentionService,
        [FromServices] Juple.Application.DataExport.DataExportOptions dataExportOptions,
        [FromServices] TimeProvider timeProvider,
        [FromServices] Juple.Application.Billing.BillingOptions billingOptions,
        [FromServices] Juple.Application.Billing.IMembershipGrantReader membershipGrants,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await bootstrapService.BootstrapAsync(
                externalIdentityAccessor.GetRequired(),
                new BootstrapCurrentUserCommand(request.PreferredLocale, request.TimeZoneId, AuthenticationTimeClaim.Read(User)),
                cancellationToken);
            // Return Terms status for clients that cache it. Mobile asks for acceptance at the first social/UGC write,
            // never during startup; the API remains the source of truth for protected writes.
            var currentUser = await currentUserAccessor.GetRequiredAsync(externalIdentityAccessor.GetRequired(), cancellationToken);
            var terms = await termsService.GetStatusAsync(currentUser.UserId, cancellationToken);
            // After the entitlement above (which settled the trial): the retention schedule reads the same account facts. Off / not in
            // effect = nothing is read and the block is omitted, so the apps show no retention date at all.
            var retention = await dataRetentionService.GetForUserAsync(currentUser.UserId, cancellationToken);
            return Ok(new BootstrapCurrentUserResponse(
                result.Plan.ToString(),
                result.TimeZoneId,
                EntitlementResponse.From(result.Entitlement),
                MobileVersionPolicyResponse.From(await versionPolicy.GetAsync(cancellationToken)),
                StoreSubscriptionResponse.From(result.StoreSubscription),
                TermsStatusResponse.From(terms),
                DataRetentionResponse.From(retention, timeProvider.GetUtcNow()),
                new DataExportAvailabilityResponse(dataExportOptions.Enabled), result.IsNewAccount, result.NewAccountTrialGranted,
                await Juple.Application.Billing.MembershipOffer.IsOfferedAsync(billingOptions, membershipGrants, currentUser.UserId, cancellationToken)));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            // A Juple token whose account no longer exists: the session is over.
            return Unauthorized();
        }
        catch (AccountDeletionPendingException)
        {
            return CollectionProblems.Create(StatusCodes.Status409Conflict, "The previous account is still being deleted.", "accountDeletionPending");
        }
        catch (RecentAuthenticationRequiredException)
        {
            // Creating the account needs a sign-in that just happened - see CurrentUserBootstrapService.
            return CollectionProblems.RecentAuthenticationRequired();
        }
        catch (InvalidCurrentUserBootstrapRequestException exception)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [exception.Field] = [exception.Message],
            }));
        }
    }

    public sealed record BootstrapCurrentUserRequest(string? PreferredLocale, string? TimeZoneId);

    /// <summary>Plan is "Free" or "Plus" (UserPlan.ToString(), matching how it's persisted - see UserConfiguration). Reuses this existing bootstrap call (already made on every app launch/sign-in) rather than adding a separate profile/entitlement endpoint.</summary>
    /// <param name="TimeZoneId">The user's stored IANA time zone - the one the server's date filters and calendar use; clients use it for the same "today" (additive field).</param>
    /// <param name="Plan">LEGACY compatibility only (old installed clients still read it) - never the entitlement source; see UserPlan.</param>
    /// <param name="Entitlement">The account's effective access (additive). Computed from server time; the app only presents it - the backend decides every write.</param>
    /// <param name="NewAccountTrialGranted">Additive: true only on the response of the request that created the account AND gave it its own fresh
    /// free period (program live, trial running from the creation instant - never an inherited or pre-launch window). The apps show their
    /// one-time welcome from it; every later bootstrap, on any device, answers false.</param>
    /// <param name="MembershipOffered">Additive: whether this account is offered the membership purchase (MembershipOffer) - true for everyone once
    /// the program is launched, and before that for configured preview users and active admin previews. It never starts a trial; an older
    /// app ignores it and keeps showing the membership only while the program is launched.</param>
    public sealed record BootstrapCurrentUserResponse(
        string Plan,
        string TimeZoneId,
        EntitlementResponse Entitlement,
        MobileVersionPolicyResponse MobileVersionPolicy,
        StoreSubscriptionResponse StoreSubscription,
        TermsStatusResponse? Terms = null,
        DataRetentionResponse? DataRetention = null,
        DataExportAvailabilityResponse? DataExport = null,
        bool IsNewAccount = false,
        bool NewAccountTrialGranted = false,
        bool MembershipOffered = false);

    /// <summary>
    /// The account's place in the post-subscription data retention policy (additive; an older client ignores it). Derived from the same
    /// facts as <see cref="EntitlementResponse"/> - not a second subscription model. Omitted (null) whenever nothing is scheduled: billing
    /// program off, policy not in effect, live access, or no ended access to count from - so no retention date is ever shown then.
    /// Phase is billingHold (a payment is being retried or the subscription is paused: read-only, the clock waits) | readOnly | deletionDue.
    /// Basis is paidAccessEnded | trialEnded. ReadOnly is always true here (writes are refused by the server's write gate, not by this).
    /// DeletionScheduledAtUtc is when the account's own content becomes ELIGIBLE for deletion under the policy; nothing is deleted by it.
    /// </summary>
    public sealed record DataRetentionResponse(
        string Phase,
        string? Basis,
        DateTimeOffset? AccessEndedAtUtc,
        DateTimeOffset? DeletionScheduledAtUtc,
        DateTimeOffset? NextNoticeAtUtc,
        bool ReadOnly)
    {
        public static DataRetentionResponse? From(DataRetentionState state, DateTimeOffset nowUtc) => state.Phase switch
        {
            DataRetentionPhase.BillingHold => new("billingHold", null, null, null, null, true),
            DataRetentionPhase.ReadOnly or DataRetentionPhase.DeletionDue => new(
                state.Phase == DataRetentionPhase.ReadOnly ? "readOnly" : "deletionDue",
                state.Basis switch
                {
                    DataRetentionBasis.PaidAccessEnded => "paidAccessEnded",
                    DataRetentionBasis.TrialEnded => "trialEnded",
                    _ => null,
                },
                state.RetentionStartedAtUtc,
                state.DeletionDueAtUtc,
                DataRetentionPolicy.NextNoticeAtUtc(state, nowUtc),
                true),
            _ => null,
        };
    }

    /// <summary>Whether the person can download their data (DataExport:Enabled) - the apps show the export entry only then (additive).</summary>
    public sealed record DataExportAvailabilityResponse(bool Enabled);

    /// <summary>Which Terms of Service version is current and whether this person accepted it (additive; an older client ignores it).</summary>
    public sealed record TermsStatusResponse(string CurrentVersion, string? AcceptedVersion, DateTimeOffset? AcceptedAtUtc, bool IsAccepted, bool EnforceAcceptance)
    {
        public static TermsStatusResponse From(Juple.Application.Safety.TermsStatusDto status) =>
            new(status.CurrentVersion, status.AcceptedVersion, status.AcceptedAtUtc, status.IsAccepted, status.EnforceAcceptance);
    }

    /// <summary>
    /// Whether the account owns a verified store subscription (additive; an older client ignores it) - NOT the same as Entitlement: with the
    /// program off, Entitlement.Status is null ("not required") while this can still be "active". State is none | active | gracePeriod.
    /// Platform is "google" (Google Play) or "apple" (App Store) while owned; null for a source this build does not name (additive: an older
    /// client that only knows "google" reads "apple" as unknown, as before). CurrentPeriodEndsAtUtc is when the paid period ends; AutoRenewing false means it was cancelled and
    /// will not renew. StartedAtUtc is the store's own subscription start time; EndedState ("expired"/"revoked") and EndedAtUtc describe how the
    /// last subscription ended when none is owned now (descriptive only). No purchase token, order id, internal id or raw store response is ever exposed.
    /// </summary>
    public sealed record StoreSubscriptionResponse(
        string State,
        string? Platform,
        string? ProductId,
        DateTimeOffset? CurrentPeriodEndsAtUtc,
        bool? AutoRenewing,
        DateTimeOffset? StartedAtUtc = null,
        string? EndedState = null,
        DateTimeOffset? EndedAtUtc = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BasePlanId = null)
    {
        public static StoreSubscriptionResponse From(StoreSubscriptionOwnership? ownership)
        {
            if (ownership is null)
            {
                return new("none", null, null, null, null);
            }

            if (ownership.State == StoreSubscriptionState.None)
            {
                // Nothing is owned now; EndedState/EndedAtUtc (when there ever was one) only tell the app how it ended - they grant nothing.
                return new(
                    "none",
                    null,
                    null,
                    null,
                    null,
                    ownership.StartedAtUtc,
                    ownership.EndState switch { StoreSubscriptionEnd.Expired => "expired", StoreSubscriptionEnd.Revoked => "revoked", _ => null },
                    ownership.EndedAtUtc);
            }

            return new(
                ownership.State == StoreSubscriptionState.GracePeriod ? "gracePeriod" : "active",
                ownership.Source switch { StoreSource.GooglePlay => "google", StoreSource.AppStore => "apple", _ => null },
                ownership.ProductId,
                ownership.CurrentPeriodEndsAtUtc,
                ownership.AutoRenewing,
                ownership.StartedAtUtc,
                BasePlanId: ownership.Source == StoreSource.GooglePlay ? ownership.BasePlanId : null);
        }
    }

    /// <summary>
    /// Which installed builds are current / still supported, per platform (additive; an older client ignores it). Build numbers are
    /// authoritative. A platform with LatestBuild 0 has no policy. StoreUrl is null when not configured.
    /// </summary>
    public sealed record MobileVersionPolicyResponse(MobilePlatformVersionPolicyResponse Android, MobilePlatformVersionPolicyResponse Ios)
    {
        public static MobileVersionPolicyResponse From(MobileVersionPolicyOptions options) => new(
            MobilePlatformVersionPolicyResponse.From(options.Android),
            MobilePlatformVersionPolicyResponse.From(options.Ios));
    }

    public sealed record MobilePlatformVersionPolicyResponse(int LatestBuild, int MinimumSupportedBuild, string? StoreUrl)
    {
        public static MobilePlatformVersionPolicyResponse From(MobilePlatformVersionPolicy policy) => new(
            policy.LatestBuild,
            policy.MinimumSupportedBuild,
            string.IsNullOrWhiteSpace(policy.StoreUrl) ? null : policy.StoreUrl.Trim());
    }

    /// <summary>
    /// ProgramEnabled false = the subscription program is not launched: Status/Reason are null, CanWrite is true, nothing is restricted
    /// (this is NOT "active"). Otherwise Status is trial | active | gracePeriod | expired and Reason none | cancelled | billingIssue | refunded.
    /// AccessFrozenAtUtc is set only while expired. No store token, transaction id or identity hash is ever exposed.
    /// </summary>
    public sealed record EntitlementResponse(
        bool ProgramEnabled,
        string? Status,
        string? Reason,
        DateTimeOffset? TrialStartedAtUtc,
        DateTimeOffset? TrialEndsAtUtc,
        DateTimeOffset? CurrentPeriodEndsAtUtc,
        DateTimeOffset? AccessFrozenAtUtc,
        bool CanWrite,
        DateTimeOffset VerifiedAtUtc,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ComplimentaryAccessEndsAtUtc = null)
    {
        public static EntitlementResponse From(Entitlement entitlement) => new(
            entitlement.ProgramEnabled,
            entitlement.Status switch
            {
                EntitlementStatus.Trial => "trial",
                EntitlementStatus.Active => "active",
                EntitlementStatus.GracePeriod => "gracePeriod",
                EntitlementStatus.Expired => "expired",
                _ => null,
            },
            entitlement.Reason switch
            {
                EntitlementReason.None => "none",
                EntitlementReason.Cancelled => "cancelled",
                EntitlementReason.BillingIssue => "billingIssue",
                EntitlementReason.Refunded => "refunded",
                EntitlementReason.Paused => "paused",
                _ => null,
            },
            entitlement.TrialStartedAtUtc,
            entitlement.TrialEndsAtUtc,
            entitlement.CurrentPeriodEndsAtUtc,
            entitlement.AccessFrozenAtUtc,
            entitlement.CanWrite,
            entitlement.VerifiedAtUtc,
            entitlement.ComplimentaryAccessEndsAtUtc);
    }
}
