using Juple.IntegrationTests.TestSupport;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Juple.Api.Authentication;
using Juple.Application.Identity;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Admin;
using Juple.Domain.Identity;
using Juple.Infrastructure.Admin;
using Juple.Infrastructure.DataExport;
using Juple.Infrastructure.Retention;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Juple.IntegrationTests.Users;

/// <summary>
/// Account deletion, one-time re-authentication proofs, Apple token revocation and Apple's notifications through the real HTTP
/// pipeline. Apple is a stand-in that signs with test keys: nothing here says what the real Apple service sends or answers.
/// </summary>
public sealed class JupleAccountLifecycleIntegrationTests(JupleSignInFixture fixture) : IClassFixture<JupleSignInFixture>
{
    private JupleSignInFixture Fixture => fixture;

    [Fact]
    public async Task ASignInAlone_CannotDelete_AndNeitherCanAProofForSomethingElse()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var tokens = await Fixture.SignInAsync(client, subject, null);
        await client.BootstrapAsync(tokens.Access);

        // Signed in seconds ago, and a refreshed token of that sign-in: neither is a re-authentication.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", tokens.Access)).StatusCode);
        var refreshed = (await client.RefreshAsync(tokens.Refresh)).Body.GetProperty("access_token").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", refreshed)).StatusCode);

        var other = await Fixture.ReauthenticateAsync(client, refreshed, subject, "dataExport");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", other.Access)).StatusCode);

        await using var db = Fixture.NewContext();
        Assert.True(await db.SocialIdentities.AnyAsync(identity => identity.Subject == subject));
    }

    [Fact]
    public async Task AProof_WorksOnce_ForItsOwnAction_AndNotAfterItExpired()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var tokens = await Fixture.SignInAsync(client, subject, null);
        await client.BootstrapAsync(tokens.Access);

        var proved = await Fixture.ReauthenticateAsync(client, tokens.Access, subject, "collectionLockReset");
        // A typing mistake does not use the proof up.
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetLock(client, proved.Access, "123456", "999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ResetLock(client, proved.Access, "123456", "123456")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ResetLock(client, proved.Access, "567890", "567890")).StatusCode);

        var again = await Fixture.ReauthenticateAsync(client, proved.Access, subject, "collectionLockReset");
        await using (var db = Fixture.NewContext())
        {
            var past = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.AuthFlows.Where(flow => flow.Kind == AuthFlowKind.ActionProof && flow.ConsumedAtUtc == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(flow => flow.ExpiresAtUtc, past));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await ResetLock(client, again.Access, "567890", "567890")).StatusCode);
    }

    [Fact]
    public async Task Reauthentication_NeedsAKnownPurpose()
    {
        var client = Fixture.Client();
        var tokens = await Fixture.SignInAsync(client, NewSubject(), null);

        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/reauthentication")
        {
            Content = JsonContent.Create(new { purpose = "everything" }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Access);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Deletion_RevokesTheAppleToken_AsTheClientItWasIssuedTo()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        Fixture.Provider.RevokeStatus = HttpStatusCode.OK;
        var before = Fixture.Provider.Revocations.Count;

        Assert.False(await DeleteAsync(client, subject, "apple"));

        var revocation = Assert.Single(Fixture.Provider.Revocations.Skip(before));
        Assert.Equal("com.juple.web", revocation["client_id"]);
        Assert.StartsWith("provider-refresh-", revocation["token"]);
        Assert.False(string.IsNullOrEmpty(revocation["client_secret"]));
        await using var db = Fixture.NewContext();
        Assert.False(await db.ProviderTokens.AnyAsync(token => token.SubjectHash == SubjectHash(subject)));
    }

    [Fact]
    public async Task Deletion_WithoutAStoredAppleToken_AdvisesRemovingItByHand()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        Fixture.Provider.RevokeStatus = HttpStatusCode.OK;
        var before = Fixture.Provider.Revocations.Count;

        var advised = await DeleteAsync(client, subject, "apple", async () =>
        {
            await using var db = Fixture.NewContext();
            var identityIds = db.SocialIdentities.Where(identity => identity.Subject == subject).Select(identity => (long?)identity.Id);
            Assert.True(await db.ProviderTokens.Where(token => identityIds.Contains(token.SocialIdentityId)).ExecuteDeleteAsync() > 0);
        });

        Assert.True(advised);
        Assert.Equal(before, Fixture.Provider.Revocations.Count);
    }

    [Fact]
    public async Task Deletion_OfAGoogleAccount_SaysNothingAboutApple()
    {
        Assert.False(await DeleteAsync(Fixture.Client(), NewSubject(), "google"));
    }

    [Fact]
    public async Task WhenAppleIsDown_DeletionStillSucceeds_AndTheJobFinishesLater()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        Fixture.Provider.RevokeStatus = HttpStatusCode.ServiceUnavailable;

        // The deletion is complete, but the revocation is not: the person is told so.
        Assert.True(await DeleteAsync(client, subject, "apple"));

        long id;
        await using (var db = Fixture.NewContext())
        {
            var waiting = await db.ProviderTokens.SingleAsync(token => token.SubjectHash == SubjectHash(subject));
            Assert.Equal((1, "revoke_503"), (waiting.RevocationAttemptCount, waiting.LastRevocationErrorCode));
            Assert.NotNull(waiting.NextRevocationAttemptAtUtc);
            Assert.NotEmpty(waiting.SealedRefreshToken);
            id = waiting.Id;
        }

        Fixture.Provider.RevokeStatus = HttpStatusCode.OK;
        await using var scope = Fixture.Services().CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IAppleRevocationService>();
        // Not due yet.
        await service.RunPendingAsync();
        Assert.True(await ExistsAsync(id));
        Assert.True(await service.TryRevokeAsync(id));
        Assert.False(await ExistsAsync(id));
        // A second request for the same token does nothing and reports success.
        Assert.True(await service.TryRevokeAsync(id));
    }

    [Fact]
    public async Task AfterTheDeadline_TheTokenIsErased_AndTheRevocationIsNotRecordedAsDone()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        Fixture.Provider.RevokeStatus = HttpStatusCode.BadRequest;
        await DeleteAsync(client, subject, "apple");
        long id;
        await using (var db = Fixture.NewContext())
        {
            var old = DateTimeOffset.UtcNow.AddDays(-31);
            id = await db.ProviderTokens.Where(token => token.SubjectHash == SubjectHash(subject)).Select(token => token.Id).SingleAsync();
            await db.ProviderTokens.Where(token => token.Id == id).ExecuteUpdateAsync(setters => setters
                .SetProperty(token => token.RevocationRequestedAtUtc, old)
                .SetProperty(token => token.NextRevocationAttemptAtUtc, old));
        }

        await using var scope = Fixture.Services().CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAppleRevocationService>().RunPendingAsync();

        Assert.Equal(1, result.Abandoned);
        await using var check = Fixture.NewContext();
        var abandoned = await check.ProviderTokens.SingleAsync(token => token.Id == id);
        Assert.Empty(abandoned.SealedRefreshToken);
        Assert.Null(abandoned.SubjectHash);
        Assert.NotNull(abandoned.RevocationAbandonedAtUtc);
        Fixture.Provider.RevokeStatus = HttpStatusCode.OK;
    }

    [Fact]
    public async Task SigningInAgain_DropsTheWaitingRevocation()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        Fixture.Provider.RevokeStatus = HttpStatusCode.ServiceUnavailable;
        await DeleteAsync(client, subject, "apple");

        await Fixture.SignInAsync(client, subject, null, provider: "apple");

        await using var db = Fixture.NewContext();
        Assert.False(await db.ProviderTokens.AnyAsync(token => token.SubjectHash == SubjectHash(subject)));
        Fixture.Provider.RevokeStatus = HttpStatusCode.OK;
    }

    [Theory]
    [InlineData("signature")]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("old")]
    [InlineData("future")]
    public async Task ANotificationThatDoesNotCheckOut_ChangesNothing(string flaw)
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var tokens = await Fixture.SignInAsync(client, subject, null, provider: "apple");

        var response = await Notify(client, Fixture.Provider.Notification("consent-revoked", subject, DateTimeOffset.UtcNow.AddMinutes(1), flaw: flaw));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        await using var db = Fixture.NewContext();
        Assert.True(await db.SocialIdentities.AnyAsync(identity => identity.Subject == subject));
    }

    [Fact]
    public async Task ConsentRevoked_ThatAppleConfirms_DeletesTheAccountAndEverySession_AndIsAppliedOnce()
    {
        var client = Fixture.Client();
        var (subject, tokens, user) = await AppleAccountAsync(client, clientId: "juple-ios");
        var share = await client.TokenAsync(
            ("grant_type", JupleTokens.ShareSessionGrant), ("client_id", "juple-ios"), ("subject_token", tokens.Access));
        var shareAccess = share.Body.GetProperty("access_token").GetString()!;
        var revocations = Fixture.Provider.Revocations.Count;
        Fixture.Provider.Authorization = "revoked";
        var payload = Fixture.Provider.Notification("consent-revoked", subject, DateTimeOffset.UtcNow.AddSeconds(1));

        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);

        await AssertDeletedAsync(subject, user);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/collections", shareAccess)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.RefreshAsync(tokens.Refresh, "juple-ios")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.RefreshAsync(share.Body.GetProperty("refresh_token").GetString()!, "juple-ios")).Status);
        // Apple already dropped its tokens: nothing is revoked again, now or later.
        Assert.Equal(revocations, Fixture.Provider.Revocations.Count);
        await using (var db = Fixture.NewContext())
        {
            Assert.False(await db.ProviderTokens.AnyAsync(token => token.SubjectHash == SubjectHash(subject)));
        }

        // Signing up again is a new account; neither the same message nor another one about the old account touches it.
        Fixture.Provider.Authorization = "valid";
        var again = await Fixture.SignInAsync(client, subject, null, provider: "apple");
        await client.BootstrapAsync(again.Access);
        var rejoined = await Fixture.UserIdAsync(IdentityProvider.Apple, subject);
        Assert.NotEqual(user, rejoined);
        Fixture.Provider.Authorization = "revoked";
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);
        foreach (var type in new[] { "consent-revoked", "account-deleted" })
        {
            var late = Fixture.Provider.Notification(type, subject, DateTimeOffset.UtcNow.AddHours(-1));
            Assert.Equal(HttpStatusCode.OK, (await Notify(client, late)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", again.Access)).StatusCode);
        Assert.Equal(rejoined, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
        Fixture.Provider.Authorization = "valid";
    }

    [Fact]
    public async Task ARevocationAfterTheLastSignIn_NeedsNoQuestionToApple()
    {
        var client = Fixture.Client();
        var (subject, _, user) = await AppleAccountAsync(client);
        await AgeAsync(subject, TimeSpan.FromHours(2));
        var checks = Fixture.Provider.AuthorizationChecks.Count;

        var payload = Fixture.Provider.Notification("consent-revoked", subject, DateTimeOffset.UtcNow.AddHours(-1));
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);

        await AssertDeletedAsync(subject, user);
        Assert.Equal(checks, Fixture.Provider.AuthorizationChecks.Count);
    }

    [Fact]
    public async Task ARevocationOlderThanANewConsent_ChangesNothing()
    {
        var client = Fixture.Client();
        var (subject, tokens, user) = await AppleAccountAsync(client);
        await AgeAsync(subject, TimeSpan.FromHours(3));
        await Fixture.SignInAsync(client, subject, null, provider: "apple");
        var checks = Fixture.Provider.AuthorizationChecks.Count;
        Fixture.Provider.Authorization = "valid";

        // It happened before the sign-in that followed, and Apple says the authorization stands.
        var payload = Fixture.Provider.Notification("consent-revoked", subject, DateTimeOffset.UtcNow.AddHours(-1));
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);

        Assert.True(Fixture.Provider.AuthorizationChecks.Count > checks);
        Assert.Equal("refresh_token", Fixture.Provider.AuthorizationChecks.Last()["grant_type"]);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(user, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
    }

    [Fact]
    public async Task WhileAppleCannotSay_NothingIsChangedOrRecorded_SoTheMessageCanComeAgain()
    {
        var client = Fixture.Client();
        var (subject, tokens, user) = await AppleAccountAsync(client);
        Fixture.Provider.Authorization = "down";
        var payload = Fixture.Provider.Notification("consent-revoked", subject, DateTimeOffset.UtcNow.AddSeconds(1));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Notify(client, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);

        Fixture.Provider.Authorization = "revoked";
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);
        await AssertDeletedAsync(subject, user);
        Fixture.Provider.Authorization = "valid";
    }

    [Fact]
    public async Task WithNoTokenToAskWith_AnUnclearRevocationEndsSessions_ButKeepsTheData()
    {
        var client = Fixture.Client();
        var (subject, tokens, user) = await AppleAccountAsync(client);
        await using (var db = Fixture.NewContext())
        {
            var identity = await db.SocialIdentities.Where(candidate => candidate.Subject == subject).Select(candidate => candidate.Id).SingleAsync();
            Assert.Equal(1, await db.ProviderTokens.Where(token => token.SocialIdentityId == identity).ExecuteDeleteAsync());
        }

        var payload = Fixture.Provider.Notification("consent-revoked", subject, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(user, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
        await using var check = Fixture.NewContext();
        Assert.True(await check.Users.AnyAsync(candidate => candidate.Id == user));
    }

    [Fact]
    public async Task ANotificationForReview_IsListedOnce_KeptByRetention_AndClosedOnlyByAnOperator()
    {
        var client = Fixture.Client();
        var (subject, _, user) = await AppleAccountAsync(client);
        var payload = await UnclearRevocationAsync(subject);
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);
        // Apple sends it again: one review, not two.
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, payload)).StatusCode);

        await using var db = Fixture.NewContext();
        var jupleId = await db.Users.Where(candidate => candidate.Id == user).Select(candidate => candidate.PublicCode).SingleAsync();
        var reviews = new AppleReviewStore(db);
        var item = Assert.Single(await reviews.ListOpenAsync(1000), open => open.JupleId == jupleId);
        Assert.Equal(("consent-revoked", AppleNotificationOutcomes.ReviewRequired), (item.Type, item.Outcome));
        Assert.True((await reviews.GetOpenStatsAsync()).Count >= 1);

        // However old, an unchecked one is not purged.
        var retention = new RetentionStore(db);
        await retention.DeleteProviderEventsAsync(DateTimeOffset.UtcNow.AddDays(1), 1000);
        Assert.True(await db.ProviderEvents.AnyAsync(seen => seen.Id == item.Id));

        Assert.True(await reviews.ResolveAsync(item.Id, user, DateTimeOffset.UtcNow));
        Assert.False(await reviews.ResolveAsync(item.Id, user, DateTimeOffset.UtcNow));
        Assert.DoesNotContain(await reviews.ListOpenAsync(1000), open => open.Id == item.Id);
        Assert.Equal(1, await db.AdminAuditLogs.CountAsync(
            log => log.Action == AdminAuditActions.AppleReviewResolved && log.TargetId == item.Id.ToString()));
        // Checking it deleted nothing.
        Assert.True(await db.Users.AnyAsync(candidate => candidate.Id == user));
        await db.AdminAuditLogs.Where(log => log.AdminUserId == user).PurgeAsync(db);
    }

    [Theory]
    [InlineData(true, ProviderReviewResolutions.SignedInAgain)]
    [InlineData(false, ProviderReviewResolutions.AccountDeleted)]
    public async Task AReview_ClosesItself_WhenThePersonSignsInAgainOrTheAccountIsDeleted(bool signsIn, string resolution)
    {
        var client = Fixture.Client();
        var (subject, _, user) = await AppleAccountAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, await UnclearRevocationAsync(subject))).StatusCode);
        long id;
        await using (var db = Fixture.NewContext())
        {
            id = await db.ProviderEvents.Where(seen => seen.ReviewUserId == user).Select(seen => seen.Id).SingleAsync();
        }

        if (signsIn)
        {
            await Fixture.SignInAsync(client, subject, null, provider: "apple");
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, (await Notify(client, Fixture.Provider.Notification("account-deleted", subject, DateTimeOffset.UtcNow))).StatusCode);
        }

        await using var check = Fixture.NewContext();
        var handled = await check.ProviderEvents.SingleAsync(seen => seen.Id == id);
        Assert.Equal(resolution, handled.ReviewResolution);
        Assert.NotNull(handled.ReviewResolvedAtUtc);
        // No link to a deleted account remains.
        Assert.Equal(signsIn ? user : null, handled.ReviewUserId);
    }

    [Theory]
    [InlineData("account-deleted")]
    [InlineData("account-delete")]
    public async Task AppleAccountDeleted_DeletesTheJupleAccount_AndOnlyThatOne(string type)
    {
        var client = Fixture.Client();
        var (subject, tokens, user) = await AppleAccountAsync(client);
        var (otherSubject, otherTokens, otherUser) = await AppleAccountAsync(client);
        // The same subject text at Google is somebody else.
        var google = await Fixture.SignInAsync(client, subject, null);
        await client.BootstrapAsync(google.Access);
        var googleUser = await Fixture.UserIdAsync(IdentityProvider.Google, subject);
        var revocations = Fixture.Provider.Revocations.Count;

        Assert.Equal(HttpStatusCode.OK, (await Notify(client, Fixture.Provider.Notification(type, subject, DateTimeOffset.UtcNow))).StatusCode);

        await AssertDeletedAsync(subject, user);
        Assert.Equal(revocations, Fixture.Provider.Revocations.Count);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        foreach (var kept in new[] { otherTokens, google })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", kept.Access)).StatusCode);
        }

        await using var db = Fixture.NewContext();
        Assert.Equal(2, await db.Users.CountAsync(candidate => candidate.Id == otherUser || candidate.Id == googleUser));
        Assert.True(await db.SocialIdentities.AnyAsync(identity => identity.Subject == otherSubject));
    }

    [Theory]
    [InlineData("account-deleted", AppleNotificationOutcomes.OperatorProtected)]
    [InlineData("consent-revoked", AppleNotificationOutcomes.OperatorProtected)]
    public async Task AnOperatorsAccount_IsNeverDeletedByANotification(string type, string outcome)
    {
        var client = Fixture.Client();
        var (subject, tokens, user) = await AppleAccountAsync(client);
        await using (var db = Fixture.NewContext())
        {
            db.AdminUsers.Add(new AdminUser(user, AdminRole.Owner, null, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        Fixture.Provider.Authorization = "revoked";
        var eventAt = DateTimeOffset.UtcNow.AddSeconds(1);
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, Fixture.Provider.Notification(type, subject, eventAt))).StatusCode);
        Fixture.Provider.Authorization = "valid";

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(user, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
        await using var check = Fixture.NewContext();
        Assert.True(await check.ProviderEvents.AnyAsync(seen => seen.Outcome == outcome && seen.Type == type));
    }

    [Fact]
    public async Task WhenTheDeletionFails_NothingIsKeptOfIt_AndTheMessageCanComeAgain()
    {
        var client = Fixture.Client();
        var (subject, tokens, user) = await AppleAccountAsync(client);
        var payload = Fixture.Provider.Notification("account-deleted", subject, DateTimeOffset.UtcNow);
        await using var broken = Fixture.Server().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IProviderAccountDeletion>(provider =>
                new FailsAfterDeleting(ActivatorUtilities.CreateInstance<DeleteAccountService>(provider)))));

        var failed = await Notify(JupleSignInFixture.ClientOf(broken), payload);

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(user, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
        await using (var db = Fixture.NewContext())
        {
            Assert.True(await db.ProviderTokens.AnyAsync(token =>
                db.SocialIdentities.Any(identity => identity.Subject == subject && identity.Id == token.SocialIdentityId)));
        }

        // Delivered twice at once afterwards: one deletion, both acknowledged.
        var answers = await Task.WhenAll(Notify(client, payload), Notify(Fixture.SecondClient(), payload));
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        await AssertDeletedAsync(subject, user);
    }

    private sealed class FailsAfterDeleting(IProviderAccountDeletion inner) : IProviderAccountDeletion
    {
        public async Task<AccountDeletionResult> DeleteDataAsync(long userId, CancellationToken cancellationToken = default)
        {
            await inner.DeleteDataAsync(userId, cancellationToken);
            throw new InvalidOperationException("the deletion failed on its last step");
        }

        public Task FinishAsync(AccountDeletionResult result, CancellationToken cancellationToken = default) =>
            inner.FinishAsync(result, cancellationToken);
    }

    private async Task<(string Subject, SignedIn Tokens, long UserId)> AppleAccountAsync(HttpClient client, string clientId = "juple-android")
    {
        var subject = NewSubject();
        var tokens = await Fixture.SignInAsync(client, subject, null, provider: "apple", clientId: clientId);
        await client.BootstrapAsync(tokens.Access);
        return (subject, tokens, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
    }

    /// <summary>As if the account and its last sign-in were this old.</summary>
    private async Task AgeAsync(string subject, TimeSpan age)
    {
        var then = DateTimeOffset.UtcNow - age;
        await using var db = Fixture.NewContext();
        await db.SocialIdentities.Where(identity => identity.Subject == subject).ExecuteUpdateAsync(setters => setters
            .SetProperty(identity => identity.CreatedAtUtc, then)
            .SetProperty(identity => identity.LastSignInAtUtc, then));
    }

    private async Task AssertDeletedAsync(string subject, long user)
    {
        await using var db = Fixture.NewContext();
        Assert.False(await db.SocialIdentities.AnyAsync(identity => identity.Provider == IdentityProvider.Apple && identity.Subject == subject));
        Assert.False(await db.Users.AnyAsync(candidate => candidate.Id == user));
        Assert.False(await db.ExternalIdentities.AnyAsync(identity => identity.UserId == user));
    }

    [Fact]
    public async Task EmailEvents_OnlyRecordForwarding_InTheOrderTheyHappened()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var tokens = await Fixture.SignInAsync(client, subject, "relay@privaterelay.appleid.com", provider: "apple");
        var now = DateTimeOffset.UtcNow;

        // The string form of "events", as Apple has also sent it.
        Assert.Equal(HttpStatusCode.OK, (await Notify(client, Fixture.Provider.Notification("email-disabled", subject, now, eventsAsText: true))).StatusCode);
        await Notify(client, Fixture.Provider.Notification("email-enabled", subject, now.AddMinutes(-5)));

        await using var db = Fixture.NewContext();
        var identity = await db.SocialIdentities.SingleAsync(candidate => candidate.Subject == subject);
        Assert.True(identity.EmailForwardingDisabled);
        Assert.Equal("relay@privaterelay.appleid.com", identity.Email);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
    }

    [Fact]
    public async Task UnknownAccountsAndTypes_AreAcknowledged()
    {
        var client = Fixture.Client();

        Assert.Equal(HttpStatusCode.OK,
            (await Notify(client, Fixture.Provider.Notification("consent-revoked", NewSubject(), DateTimeOffset.UtcNow))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Notify(client, Fixture.Provider.Notification("something-new", NewSubject(), DateTimeOffset.UtcNow))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Notify(client, "not-a-token")).StatusCode);
    }

    [Fact]
    public async Task TheExportedAccount_NamesTheSignInMethodAndAddress_AndNothingSecret()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        await Fixture.SignInAsync(client, subject, "export@example.test", provider: "apple");

        await using var db = Fixture.NewContext();
        var account = await new DataExportReader(db).GetAccountAsync(await Fixture.UserIdAsync(IdentityProvider.Apple, subject));

        Assert.Equal(("apple", "export@example.test"), (account!.SignInProvider, account.SignInEmail));
        Assert.DoesNotContain(subject, account.ToString());
    }

    /// <returns>Whether the answer told the person to remove Juple in their Apple Account themselves.</returns>
    private async Task<bool> DeleteAsync(HttpClient client, string subject, string provider, Func<Task>? beforeDeleting = null)
    {
        var tokens = await Fixture.SignInAsync(client, subject, null, provider: provider);
        await client.BootstrapAsync(tokens.Access);
        var proved = await Fixture.ReauthenticateAsync(client, tokens.Access, subject, "deleteAccount", provider);
        if (beforeDeleting is not null)
        {
            await beforeDeleting();
        }

        var response = await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", proved.Access);
        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return false;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Nothing about the deleted person comes back: only the instruction flag.
        Assert.Equal("{\"appleManualRevocationAdvised\":true}", await response.Content.ReadAsStringAsync());
        return true;
    }

    private async Task<bool> ExistsAsync(long id)
    {
        await using var db = Fixture.NewContext();
        return await db.ProviderTokens.AnyAsync(token => token.Id == id);
    }

    private static Task<HttpResponseMessage> ResetLock(HttpClient client, string access, string password, string confirm)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/users/me/collection-lock/reset")
        {
            Content = JsonContent.Create(new { newPassword = password, confirmPassword = confirm }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return client.SendAsync(request);
    }

    /// <summary>Consent revoked, and no stored token to ask Apple with: the notification left for an operator.</summary>
    private async Task<string> UnclearRevocationAsync(string subject)
    {
        await using var db = Fixture.NewContext();
        var identity = await db.SocialIdentities.Where(candidate => candidate.Subject == subject).Select(candidate => candidate.Id).SingleAsync();
        await db.ProviderTokens.Where(token => token.SocialIdentityId == identity).ExecuteDeleteAsync();
        return Fixture.Provider.Notification("consent-revoked", subject, DateTimeOffset.UtcNow.AddSeconds(1));
    }

    private static Task<HttpResponseMessage> Notify(HttpClient client, string payload) =>
        client.PostAsJsonAsync("api/v1/auth/apple/notifications", new { payload });

    private static byte[] SubjectHash(string subject) =>
        Juple.Infrastructure.Identity.SocialAccountStore.SubjectHash(IdentityProvider.Apple, subject);

    private static string NewSubject() => Guid.NewGuid().ToString("N");
}
