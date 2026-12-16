using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Juple.Api.Authentication;
using Juple.Application.Billing;
using Juple.Domain.Admin;
using Juple.Domain.Billing;
using Juple.Domain.Identity;
using Juple.Infrastructure.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Juple.IntegrationTests.Users;

/// <summary>
/// Juple's Google / Apple sign-in through the real HTTP pipeline, on its own database. Google and Apple are a stand-in that signs
/// with test keys, so this proves OUR side only: nothing here says the real providers behave as assumed.
/// </summary>
public sealed class JupleSignInIntegrationTests(JupleSignInFixture fixture) : IClassFixture<JupleSignInFixture>
{
    private JupleSignInFixture Fixture => fixture;

    [Fact]
    public async Task Google_SignsIn_AndTheTokenWorksOnTheCustomerApi()
    {
        var client = Fixture.Client();
        var tokens = await Fixture.SignInAsync(client, subject: NewSubject(), email: "person@example.test");

        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        var bootstrap = await client.BootstrapAsync(tokens.Access);
        Assert.True(bootstrap.GetProperty("isNewAccount").GetBoolean());
        // Told once, not on every later start.
        Assert.False((await client.BootstrapAsync(tokens.Access)).GetProperty("isNewAccount").GetBoolean());
        var profile = await client.JsonAsync(HttpMethod.Get, "api/v1/users/me/profile", tokens.Access);
        Assert.Equal("person@example.test", profile.GetProperty("signInEmail").GetString());
        Assert.Equal("google", profile.GetProperty("signInMethod").GetString());
    }

    [Fact]
    public async Task TheSameSubject_IsTheSameAccount_AnEmailNeverIs_AndAMissingEmailKeepsTheStoredOne()
    {
        var client = Fixture.Client();
        var subject = "Case-" + NewSubject();
        var first = await Fixture.SignInAsync(client, subject, "same@example.test");
        var again = await Fixture.SignInAsync(client, subject, email: null);
        var otherCase = await Fixture.SignInAsync(client, subject.ToUpperInvariant(), "same@example.test");
        var apple = await Fixture.SignInAsync(client, subject, "same@example.test", provider: "apple");

        var user = await Fixture.UserIdAsync(IdentityProvider.Google, subject);
        Assert.Equal(user, await Fixture.UserIdAsync(IdentityProvider.Google, subject));
        Assert.NotEqual(user, await Fixture.UserIdAsync(IdentityProvider.Google, subject.ToUpperInvariant()));
        Assert.NotEqual(user, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
        Assert.Equal("same@example.test", (await client.JsonAsync(HttpMethod.Get, "api/v1/users/me/profile", again.Access))
            .GetProperty("signInEmail").GetString());
        Assert.NotNull(first.Refresh);
        Assert.NotNull(otherCase.Refresh);
        Assert.NotNull(apple.Refresh);
    }

    [Fact]
    public async Task SimultaneousFirstSignIns_CreateOneAccountAndOneTrial()
    {
        var subject = NewSubject();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Fixture.SignInAsync(Fixture.Client(), subject, null)));

        await using var db = Fixture.NewContext();
        Assert.Equal(1, await db.SocialIdentities.CountAsync(identity => identity.Subject == subject));
        var hash = Fixture.TrialHash(IdentityProvider.Google, subject);
        Assert.Equal(1, await db.Set<MembershipTrialLedgerEntry>().CountAsync(entry => entry.IdentityHash == hash));
    }

    [Fact]
    public async Task DeletingAndSigningUpAgain_EndsEverySession_AndGivesNoSecondTrial()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var tokens = await Fixture.SignInAsync(client, subject, "gone@example.test", provider: "apple");
        var firstUser = await Fixture.UserIdAsync(IdentityProvider.Apple, subject);
        var firstTrial = (await client.BootstrapAsync(tokens.Access)).GetProperty("entitlement").GetProperty("trialEndsAtUtc").GetString();

        tokens = await Fixture.ReauthenticateAsync(client, tokens.Access, subject, "deleteAccount", "apple", "gone@example.test");
        // Apple cannot be reached here: the deletion succeeds anyway and the token waits.
        Fixture.Provider.RevokeStatus = HttpStatusCode.ServiceUnavailable;
        // 200 rather than 204: deleted, and the person is told to remove Juple at Apple since that could not be done here.
        Assert.Equal(HttpStatusCode.OK, (await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", tokens.Access)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.RefreshAsync(tokens.Refresh)).Status);
        await using (var db = Fixture.NewContext())
        {
            Assert.False(await db.SocialIdentities.AnyAsync(identity => identity.Subject == subject));
            // The Apple token stays, detached and marked, until it has been revoked at Apple.
            Assert.True(await db.ProviderTokens.AnyAsync(token => token.SocialIdentityId == null && token.RevocationRequestedAtUtc != null));
        }

        var again = await Fixture.SignInAsync(client, subject, "gone@example.test", provider: "apple");
        Assert.NotEqual(firstUser, await Fixture.UserIdAsync(IdentityProvider.Apple, subject));
        var secondTrial = (await client.BootstrapAsync(again.Access)).GetProperty("entitlement").GetProperty("trialEndsAtUtc").GetString();
        Assert.Equal(firstTrial, secondTrial);
    }

    [Fact]
    public async Task ReplayedOrForeignRequests_AreRefused()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var attempt = await Fixture.StartAsync(client, "google");
        var code = Fixture.Provider.Issue("google", subject, null, attempt.Nonce);

        // Another browser (no binder cookie) cannot complete this attempt, and an unknown state is nothing at all.
        var callback = $"api/v1/auth/google/callback?state={attempt.State}&code={code}";
        Assert.Equal(Dead, (await Fixture.Client().GetAsync(callback)).Headers.Location!.OriginalString);
        Assert.Equal(Dead, (await client.GetAsync("api/v1/auth/google/callback?state=nope&code=x")).Headers.Location!.OriginalString);

        var back = await client.GetAsync(callback);
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        Assert.Equal(Dead, (await client.GetAsync(callback)).Headers.Location!.OriginalString);

        var resume = back.Headers.Location!.OriginalString;
        var authorized = await client.GetAsync(resume);
        var authorizationCode = QueryOf(authorized)["code"];
        // The ticket is single use.
        Assert.Equal("access_denied", QueryOf(await client.GetAsync(resume))["error"]);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.ExchangeAsync(authorizationCode, "wrong-verifier-wrong-verifier-wrong-verifier")).Status);
        Assert.Equal(HttpStatusCode.OK, (await client.ExchangeAsync(authorizationCode, attempt.Verifier)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.ExchangeAsync(authorizationCode, attempt.Verifier)).Status);
    }

    [Theory]
    [InlineData("signature")]
    [InlineData("nonce")]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("expired")]
    public async Task ABadProviderToken_SignsNobodyIn(string flaw)
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var attempt = await Fixture.StartAsync(client, "google");
        var code = Fixture.Provider.Issue("google", subject, null, attempt.Nonce, flaw);

        var back = await client.GetAsync($"api/v1/auth/google/callback?state={attempt.State}&code={code}");
        var refused = await client.GetAsync(back.Headers.Location!.OriginalString);

        Assert.Equal("access_denied", QueryOf(refused)["error"]);
        await using var db = Fixture.NewContext();
        Assert.False(await db.SocialIdentities.AnyAsync(identity => identity.Subject == subject));
    }

    [Fact]
    public async Task AnUnregisteredRedirectUri_OrMissingPkce_NeverReachesAProvider()
    {
        var client = Fixture.Client();
        var foreign = await client.GetAsync(
            "connect/authorize?client_id=juple-web&response_type=code&scope=juple.api&provider=google&code_challenge=x&code_challenge_method=S256"
            + "&redirect_uri=https%3A%2F%2Fevil.example%2Fcallback");
        var noPkce = await client.GetAsync(
            "connect/authorize?client_id=juple-web&response_type=code&scope=juple.api&provider=google&redirect_uri="
            + Uri.EscapeDataString(JupleSignInFixture.Redirect));

        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.DoesNotContain("accounts.google.com", noPkce.Headers.Location?.OriginalString ?? string.Empty);
    }

    [Fact]
    public async Task Refreshing_Rotates_AndSimultaneousRefreshKeepsTheSession()
    {
        var client = Fixture.Client();
        var tokens = await Fixture.SignInAsync(client, NewSubject(), null);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(index =>
            (index % 2 == 0 ? Fixture.Client() : Fixture.SecondClient()).RefreshAsync(tokens.Refresh)));

        var winners = results.Where(result => result.Status == HttpStatusCode.OK).ToArray();
        // Single use: one request gets new tokens, however many present the old one, on either replica.
        Assert.Single(winners);
        Assert.All(results.Where(result => result.Status != HttpStatusCode.OK), result =>
        {
            Assert.Equal(HttpStatusCode.BadRequest, result.Status);
            Assert.Equal("refresh_conflict", result.Body.GetProperty("juple_reason").GetString());
        });
        var next = winners[0].Body.GetProperty("refresh_token").GetString()!;
        Assert.NotEqual(tokens.Refresh, next);
        // Replaying the used token inside the leeway gives nothing, again and again, and leaves the session alone.
        for (var replay = 0; replay < 3; replay++)
        {
            var again = await client.RefreshAsync(tokens.Refresh);
            Assert.Equal("refresh_conflict", again.Body.GetProperty("juple_reason").GetString());
            Assert.False(again.Body.TryGetProperty("access_token", out _));
        }

        Assert.Equal(HttpStatusCode.OK, (await client.RefreshAsync(next)).Status);
    }

    [Fact]
    public async Task ReusingARotatedToken_EndsTheSessionEverywhere()
    {
        await using var strict = Fixture.Server(leewaySeconds: 0);
        var client = JupleSignInFixture.ClientOf(strict);
        var tokens = await Fixture.SignInAsync(client, NewSubject(), null);
        var rotated = await client.RefreshAsync(tokens.Refresh);
        await Task.Delay(1100);

        var reuse = await client.RefreshAsync(tokens.Refresh);

        Assert.Equal("session_ended", reuse.Body.GetProperty("juple_reason").GetString());
        var successor = await client.RefreshAsync(rotated.Body.GetProperty("refresh_token").GetString()!);
        Assert.Equal("session_ended", successor.Body.GetProperty("juple_reason").GetString());
        var newAccess = rotated.Body.GetProperty("access_token").GetString()!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await Fixture.SecondClient().GetWithAsync("api/v1/auth/session", newAccess)).StatusCode);
    }

    [Fact]
    public async Task TheShareSession_IsRestricted_AndEndsWithTheAppSession_OnEveryReplica()
    {
        var app = Fixture.Client();
        var other = Fixture.SecondClient();
        var tokens = await Fixture.SignInAsync(app, NewSubject(), null, clientId: "juple-ios");
        await app.BootstrapAsync(tokens.Access);
        var share = await app.TokenAsync(
            ("grant_type", JupleTokens.ShareSessionGrant), ("client_id", "juple-ios"), ("subject_token", tokens.Access));
        Assert.Equal(HttpStatusCode.OK, share.Status);
        var shareAccess = share.Body.GetProperty("access_token").GetString()!;
        var shareRefresh = share.Body.GetProperty("refresh_token").GetString()!;

        Assert.Equal(HttpStatusCode.OK, (await other.GetWithAsync("api/v1/collections", shareAccess)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetWithAsync("api/v1/users/me/profile", shareAccess)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.SendWithAsync(HttpMethod.Delete, "api/v1/account", shareAccess)).StatusCode);
        // A share session cannot mint another one, and its refresh token stays restricted.
        var again = await app.TokenAsync(("grant_type", JupleTokens.ShareSessionGrant), ("client_id", "juple-ios"), ("subject_token", shareAccess));
        Assert.Equal(HttpStatusCode.BadRequest, again.Status);
        var refreshed = await other.RefreshAsync(shareRefresh, "juple-ios");
        var refreshedAccess = refreshed.Body.GetProperty("access_token").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetWithAsync("api/v1/users/me/profile", refreshedAccess)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await app.SendWithAsync(HttpMethod.Post, "api/v1/auth/logout", tokens.Access)).StatusCode);

        foreach (var access in new[] { tokens.Access, shareAccess, refreshedAccess })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetWithAsync("api/v1/collections", access)).StatusCode);
        }

        Assert.Equal("session_ended", (await other.RefreshAsync(tokens.Refresh, "juple-ios")).Body.GetProperty("juple_reason").GetString());
        Assert.Equal(
            "session_ended",
            (await other.RefreshAsync(refreshed.Body.GetProperty("refresh_token").GetString()!, "juple-ios"))
                .Body.GetProperty("juple_reason").GetString());
    }

    [Fact]
    public async Task CustomerAndAdminSignIns_StayApart()
    {
        var client = Fixture.Client();
        var juple = await Fixture.SignInAsync(client, NewSubject(), null);
        await client.BootstrapAsync(juple.Access);
        var tenant = Guid.NewGuid();
        var operatorId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var operatorToken = JupleSignInFixture.EntraToken(tenant, operatorId);
        var customerToken = JupleSignInFixture.EntraToken(tenant, customerId);
        // An existing Entra customer keeps working during the transition, account creation included.
        await client.BootstrapAsync(operatorToken);
        await client.BootstrapAsync(customerToken);
        await using (var db = Fixture.NewContext())
        {
            var userId = await db.ExternalIdentities.Where(identity => identity.ObjectId == operatorId).Select(identity => identity.UserId).SingleAsync();
            db.AdminUsers.Add(new AdminUser(userId, AdminRole.Owner, null, DateTimeOffset.UtcNow));
            // The operator's own Entra sign-in is registered; the customer's is not, even though its user also holds a grant row.
            db.AdminIdentities.Add(new AdminIdentity(userId, tenant, operatorId, DateTimeOffset.UtcNow));
            var customerUserId = await db.ExternalIdentities.Where(identity => identity.ObjectId == customerId).Select(identity => identity.UserId).SingleAsync();
            db.AdminUsers.Add(new AdminUser(customerUserId, AdminRole.Owner, null, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
            // Even an operator grant on a social account does not open the Admin API to a Juple token.
            var social = await db.ExternalIdentities.Where(identity => identity.TenantId == JupleIdentity.TenantId)
                .OrderByDescending(identity => identity.Id).Select(identity => identity.UserId).FirstAsync();
            db.AdminUsers.Add(new AdminUser(social, AdminRole.Admin, null, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await client.GetWithAsync("api/v1/admin/me", operatorToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetWithAsync("api/v1/admin/me", customerToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/admin/me", juple.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", customerToken)).StatusCode);
        // An Entra-signed token cannot claim to be a Juple one, and a wrongly signed or addressed one is nothing.
        var spoof = JupleSignInFixture.EntraToken(JupleIdentity.TenantId, operatorId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetWithAsync("api/v1/auth/session", spoof)).StatusCode);
        foreach (var bad in new[]
        {
            JupleSignInFixture.EntraToken(tenant, operatorId, audience: "someone-else"),
            JupleSignInFixture.EntraToken(tenant, operatorId, issuer: "https://evil.example/"),
            JupleSignInFixture.EntraToken(tenant, operatorId, lifetime: TimeSpan.FromMinutes(-30)),
            operatorToken[..^6] + "AAAAAA",
            juple.Access[..^6] + "AAAAAA",
        })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", bad)).StatusCode);
        }
    }

    [Fact]
    public async Task AnOperatorWhoIsAlsoAGoogleCustomer_UsesEachSignInIndependently_AndTheGoogleOneNeverReachesTheAdminApi()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var google = await Fixture.SignInAsync(client, subject, null);
        await client.BootstrapAsync(google.Access);
        var tenant = Guid.NewGuid();
        var operatorObject = Guid.NewGuid();
        long userId;
        await using (var db = Fixture.NewContext())
        {
            userId = await db.SocialIdentities.Where(identity => identity.Subject == subject).Select(identity => identity.UserId).SingleAsync();
            // The state after the handover: one account, its Google sign-in, its operator grant, and the operator's Entra sign-in registered
            // both as an operator identity and (the Admin Web's Terms calls resolve through it) as the account's Entra sign-in.
            db.AdminUsers.Add(new AdminUser(userId, AdminRole.Owner, null, DateTimeOffset.UtcNow));
            db.AdminIdentities.Add(new AdminIdentity(userId, tenant, operatorObject, DateTimeOffset.UtcNow));
            db.ExternalIdentities.Add(new ExternalIdentity(userId, tenant, operatorObject, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        var entra = JupleSignInFixture.EntraToken(tenant, operatorObject);
        var usersBefore = await Fixture.NewContext().Users.CountAsync();

        // The Admin Web: the operator's Entra token is the operator; the same person's Google token is never the Admin API.
        var me = await client.JsonAsync(HttpMethod.Get, "api/v1/admin/me", entra);
        Assert.Equal(userId, me.GetProperty("userId").GetInt64());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/admin/me", google.Access)).StatusCode);
        // The calls the Admin Web also makes (the Terms gate) resolve to the SAME account, and do not create another.
        Assert.Equal(HttpStatusCode.OK, (await client.GetWithAsync("api/v1/users/me/terms", entra)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetWithAsync("api/v1/users/me/terms", google.Access)).StatusCode);
        Assert.Equal(usersBefore, await Fixture.NewContext().Users.CountAsync());

        // The grant puts no constraint on ordinary use through the Google sign-in.
        Assert.Equal(HttpStatusCode.OK, (await client.GetWithAsync("api/v1/collections", google.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.SendWithBodyAsync(HttpMethod.Post, "api/v1/collections", google.Access, new { name = "mine " + Guid.NewGuid().ToString("N")[..6] })).StatusCode);

        // The single, deliberate exception: the account cannot be deleted while it holds an admin grant (the Entra credential is the Admin Web's).
        var proved = await Fixture.ReauthenticateAsync(client, google.Access, subject, "deleteAccount");
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", proved.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetWithAsync("api/v1/admin/me", entra)).StatusCode);
        await using (var db = Fixture.NewContext())
        {
            await db.AdminIdentities.Where(identity => identity.UserId == userId).ExecuteDeleteAsync();
            await db.AdminUsers.Where(grant => grant.UserId == userId).ExecuteDeleteAsync();
        }

        // Handed over: the same account deletes normally, and the registered Entra identity was never queued for deletion from Entra.
        proved = await Fixture.ReauthenticateAsync(client, proved.Access, subject, "deleteAccount");
        Assert.True((await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", proved.Access)).IsSuccessStatusCode);
        Assert.False(await Fixture.NewContext().Set<Juple.Domain.Users.PendingEntraIdentityDeletion>().AnyAsync(task => task.ObjectId == operatorObject));
    }

    [Fact]
    public async Task TokensSurviveAKeyRotation_UntilTheOldKeyIsRemoved()
    {
        var oldKeys = JupleSignInFixture.NewKeys();
        var newKeys = JupleSignInFixture.NewKeys();
        await using var before = Fixture.Server(keys: [oldKeys]);
        var tokens = await Fixture.SignInAsync(JupleSignInFixture.ClientOf(before), NewSubject(), null);

        await using var during = Fixture.Server(keys: [newKeys, oldKeys]);
        var rotating = JupleSignInFixture.ClientOf(during);
        Assert.Equal(HttpStatusCode.NoContent, (await rotating.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        var renewed = await rotating.RefreshAsync(tokens.Refresh);
        Assert.Equal(HttpStatusCode.OK, renewed.Status);

        await using var after = Fixture.Server(keys: [newKeys]);
        var rotated = JupleSignInFixture.ClientOf(after);
        Assert.Equal(HttpStatusCode.Unauthorized, (await rotated.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        var renewedAccess = renewed.Body.GetProperty("access_token").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await rotated.GetWithAsync("api/v1/auth/session", renewedAccess)).StatusCode);
    }

    [Fact]
    public async Task NativeApple_NeedsAFreshNonce_AndTheSameSubjectInBothTokens()
    {
        var client = Fixture.Client();
        var subject = NewSubject();

        async Task<(HttpStatusCode Status, JsonElement Body)> SignIn(string nonce, string codeSubject)
        {
            var identityToken = Fixture.Provider.IdentityToken("apple", subject, null, nonce, JupleSignInFixture.AppleBundle);
            var code = Fixture.Provider.Issue("apple", codeSubject, null, nonce);
            return await client.TokenAsync(
                ("grant_type", JupleTokens.AppleNativeGrant), ("client_id", "juple-ios"), ("scope", "offline_access juple.api"),
                ("identity_token", identityToken), ("apple_code", code), ("nonce", nonce));
        }

        async Task<string> Nonce() => (await (await client.PostAsync("api/v1/auth/apple/nonce", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("nonce").GetString()!;

        var nonce = await Nonce();
        Assert.Equal(HttpStatusCode.OK, (await SignIn(nonce, subject)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignIn(nonce, subject)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignIn("never-issued", subject)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignIn(await Nonce(), "somebody-else")).Status);
        // The web client may not use the native grant.
        var web = await client.TokenAsync(("grant_type", JupleTokens.AppleNativeGrant), ("client_id", "juple-web"));
        Assert.Equal(HttpStatusCode.BadRequest, web.Status);
    }

    [Fact]
    public async Task Reauthentication_MustBeTheSameAccount_AndReplacesTheOldSession()
    {
        var client = Fixture.Client();
        var subject = NewSubject();
        var tokens = await Fixture.SignInAsync(client, subject, null);

        Task<string> Ticket() => Fixture.TicketAsync(client, tokens.Access, "deleteAccount");

        var intruder = NewSubject();
        var attempt = await Fixture.StartAsync(client, "google", reauthenticationTicket: await Ticket());
        var back = await client.GetAsync(
            $"api/v1/auth/google/callback?state={attempt.State}&code={Fixture.Provider.Issue("google", intruder, null, attempt.Nonce)}");
        Assert.Equal("access_denied", QueryOf(await client.GetAsync(back.Headers.Location!.OriginalString))["error"]);
        await using (var db = Fixture.NewContext())
        {
            Assert.False(await db.SocialIdentities.AnyAsync(identity => identity.Subject == intruder));
        }

        var renewed = await Fixture.SignInAsync(client, subject, null, reauthenticationTicket: await Ticket());

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", renewed.Access)).StatusCode);
    }

    [Fact]
    public async Task WhenSwitchedOff_TheSignInEndpointsDoNotExist_AndEntraWorksAsBefore()
    {
        await using var off = Fixture.Server(enabled: false);
        var client = JupleSignInFixture.ClientOf(off);
        var token = JupleSignInFixture.EntraToken(Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("api/v1/auth/apple/nonce", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("api/v1/auth/google/callback?state=x&code=y")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("connect/authorize")).StatusCode);
        await client.BootstrapAsync(token);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendWithAsync(HttpMethod.Post, "api/v1/auth/logout", token)).StatusCode);
    }

    [Fact]
    public async Task RetentionRemovesOnlyWhatHasExpired()
    {
        var client = Fixture.Client();
        var tokens = await Fixture.SignInAsync(client, NewSubject(), null);
        await using var db = Fixture.NewContext();
        var store = new Juple.Infrastructure.Retention.RetentionStore(db);
        var now = DateTimeOffset.UtcNow;

        // A day ago nothing of this live session had expired.
        await store.DeleteExpiredSessionTokensAsync(now.AddDays(-1), 1000);
        await store.DeleteEmptySessionsAsync(now.AddDays(-1), 1000);
        await store.DeleteExpiredAuthFlowsAsync(now.AddDays(-1), 1000);
        var renewed = await client.RefreshAsync(tokens.Refresh);
        Assert.Equal(HttpStatusCode.OK, renewed.Status);

        // Far enough ahead everything has: tokens first, then the sessions they leave empty, and the sign-in attempts.
        var later = now.AddDays(365);
        while (await store.DeleteExpiredSessionTokensAsync(later, 1000) > 0)
        {
        }

        while (await store.DeleteEmptySessionsAsync(later, 1000) > 0)
        {
        }

        while (await store.DeleteExpiredAuthFlowsAsync(later, 1000) > 0)
        {
        }

        Assert.Equal(0, await db.Set<JupleOAuthToken>().CountAsync());
        Assert.Equal(0, await db.Set<JupleOAuthSession>().CountAsync());
        Assert.Equal(0, await db.AuthFlows.CountAsync());
    }

    private const string Dead = JupleSignInFixture.Redirect + "?error=expired_request";

    private static string NewSubject() => Guid.NewGuid().ToString("N");

    private static Dictionary<string, string> QueryOf(HttpResponseMessage response) =>
        QueryHelpers.ParseQuery(new Uri(response.Headers.Location!.OriginalString, UriKind.RelativeOrAbsolute) is { IsAbsoluteUri: true } uri
                ? uri.Query
                : response.Headers.Location!.OriginalString[response.Headers.Location!.OriginalString.IndexOf('?')..])
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
}

internal static class SignInHttp
{
    public static Task<HttpResponseMessage> SendWithAsync(this HttpClient client, HttpMethod method, string url, string access)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> GetWithAsync(this HttpClient client, string url, string access) =>
        client.SendWithAsync(HttpMethod.Get, url, access);

    public static Task<HttpResponseMessage> SendWithBodyAsync(this HttpClient client, HttpMethod method, string url, string access, object body)
    {
        var request = new HttpRequestMessage(method, url) { Content = System.Net.Http.Json.JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return client.SendAsync(request);
    }

    public static async Task<JsonElement> JsonAsync(this HttpClient client, HttpMethod method, string url, string access)
    {
        var response = await client.SendWithAsync(method, url, access);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<JsonElement> BootstrapAsync(this HttpClient client, string access)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/users/me/bootstrap")
        {
            Content = JsonContent.Create(new { preferredLocale = "en-US", timeZoneId = "UTC" }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"bootstrap: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<(HttpStatusCode Status, JsonElement Body)> TokenAsync(this HttpClient client, params (string Key, string Value)[] form)
    {
        var response = await client.PostAsync("connect/token", new FormUrlEncodedContent(form.ToDictionary(pair => pair.Key, pair => pair.Value)));
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.StartsWith('{') ? JsonDocument.Parse(text).RootElement.Clone() : default);
    }

    public static Task<(HttpStatusCode Status, JsonElement Body)> RefreshAsync(this HttpClient client, string refresh, string clientId = "juple-android") =>
        client.TokenAsync(("grant_type", "refresh_token"), ("client_id", clientId), ("refresh_token", refresh));

    public static Task<(HttpStatusCode Status, JsonElement Body)> ExchangeAsync(
        this HttpClient client, string code, string verifier, string clientId = "juple-android") =>
        client.TokenAsync(
            ("grant_type", "authorization_code"), ("client_id", clientId), ("code", code), ("code_verifier", verifier),
            ("redirect_uri", JupleSignInFixture.Redirect));
}

public sealed record SignedIn(string Access, string Refresh);

public sealed record SignInAttempt(string State, string Nonce, string Verifier);

public sealed record JupleKeys(string Signing, string Encryption);

/// <summary>A throwaway database, two API servers over it (two replicas) and the stand-in providers.</summary>
public sealed class JupleSignInFixture : IAsyncLifetime
{
    public const string Redirect = "https://app.juple.test/callback";
    public const string AppleBundle = "com.juple.app";
    private const string Issuer = "https://api.juple.test/";
    private const string EntraIssuer = "https://login.juple.test/tenant/v2.0";
    private const string EntraAudience = "entra-test-api";

    private static readonly RSA EntraKey = RSA.Create(2048);

    private readonly string _trialKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private readonly string _providerTokenKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private readonly string _applePrivateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256).ExportPkcs8PrivateKeyPem();
    private readonly JupleKeys _keys = NewKeys();
    private string _connectionString = null!;
    private string _database = null!;
    private WebApplicationFactory<Program> _first = null!;
    private WebApplicationFactory<Program> _second = null!;

    public FakeProviders Provider { get; } = new();

    public static JupleKeys NewKeys()
    {
        using var rsa = RSA.Create(2048);
        return new JupleKeys(rsa.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    public async Task InitializeAsync()
    {
        var baseConnection = Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set to run the sign-in integration tests.");
        _database = "JupleSignIn_" + Guid.NewGuid().ToString("N");
        _connectionString = new SqlConnectionStringBuilder(baseConnection) { InitialCatalog = _database }.ConnectionString;
        await using (var db = NewContext())
        {
            await db.Database.MigrateAsync();
        }

        _first = Server();
        _second = Server();
    }

    public async Task DisposeAsync()
    {
        await _first.DisposeAsync();
        await _second.DisposeAsync();
        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
    }

    public JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    public HttpClient Client() => ClientOf(_first);

    public HttpClient SecondClient() => ClientOf(_second);

    public static HttpClient ClientOf(WebApplicationFactory<Program> server) => server.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri(Issuer),
    });

    public byte[] TrialHash(IdentityProvider provider, string subject) =>
        new TrialIdentityHasher(new BillingOptions { TrialIdentityHashKey = _trialKey }).HashSocial(provider, subject);

    public async Task<long> UserIdAsync(IdentityProvider provider, string subject)
    {
        await using var db = NewContext();
        return await db.SocialIdentities.Where(identity => identity.Provider == provider && identity.Subject == subject)
            .Select(identity => identity.UserId).SingleAsync();
    }

    public WebApplicationFactory<Program> Server(int leewaySeconds = 30, JupleKeys[]? keys = null, bool enabled = true,
        TimeProvider? clock = null, IReadOnlyDictionary<string, string>? extra = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:JupleDatabase"] = _connectionString,
                // The Terms gate is its own feature (tested with it); here it would only hide what these tests are about.
                ["Terms:EnforceAcceptance"] = "false",
                ["Billing:ProgramEnabled"] = "true",
                ["Billing:ProgramStartAtUtc"] = "2026-01-01T00:00:00Z",
                ["Billing:TrialIdentityHashKey"] = _trialKey,
                ["Authentication:Juple:Enabled"] = enabled ? "true" : "false",
                ["Authentication:Juple:Issuer"] = Issuer,
                ["Authentication:Juple:RefreshReuseLeewaySeconds"] = leewaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["Authentication:Juple:ProviderTokenKeys:0:Id"] = "1",
                ["Authentication:Juple:ProviderTokenKeys:0:Key"] = _providerTokenKey,
                ["Authentication:Juple:Google:ClientId"] = "google-client",
                ["Authentication:Juple:Google:ClientSecret"] = "google-secret",
                ["Authentication:Juple:Apple:ServicesId"] = "com.juple.web",
                ["Authentication:Juple:Apple:BundleId"] = AppleBundle,
                ["Authentication:Juple:Apple:TeamId"] = "TEAM000000",
                ["Authentication:Juple:Apple:KeyId"] = "KEY0000000",
                ["Authentication:Juple:Apple:PrivateKeyPem"] = _applePrivateKey,
                ["Authentication:Juple:WebRedirectUris:0"] = Redirect,
                ["Authentication:Juple:AndroidRedirectUris:0"] = Redirect,
                ["Authentication:Juple:IosRedirectUris:0"] = Redirect,
            };
            var list = keys ?? [_keys];
            for (var index = 0; index < list.Length; index++)
            {
                settings[$"Authentication:Juple:SigningKeys:{index}"] = list[index].Signing;
                settings[$"Authentication:Juple:EncryptionKeys:{index}"] = list[index].Encryption;
            }

            // Every test shares one caller address: the limits have their own tests.
            foreach (var limit in new[]
            {
                "AuthorizePerAddressPerMinute", "CallbackPerAddressPerMinute", "NoncePerAddressPerMinute", "TokenPerAddressPerMinute",
                "RefreshPerSessionPerMinute", "SharePerSessionPer10Minutes", "ReauthenticationPerAccountPer10Minutes",
            })
            {
                settings[$"Authentication:Juple:RateLimits:{limit}"] = "100000";
            }

            foreach (var (key, value) in extra ?? new Dictionary<string, string>())
            {
                settings[key] = value;
            }

            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            // Several servers live in this one test process, and IdentityModel's logger is process-wide: it stays bound to
            // the first of them. Once that one is disposed, its Windows Event Log provider throws, which fails token
            // validation in every later server. No server logs anywhere here.
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                if (clock is not null)
                {
                    services.AddSingleton(clock);
                }

                services.AddHttpClient(ExternalProviderClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Provider);
                services.AddHttpClient(AppleTokenRevoker.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Provider);
                // Stand-in for the Entra tenant's published keys, so Entra-shaped tokens can be issued here.
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = EntraIssuer };
                    configuration.SigningKeys.Add(new RsaSecurityKey(EntraKey));
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                    options.TokenValidationParameters.IssuerValidator = null;
                    options.TokenValidationParameters.ValidIssuer = EntraIssuer;
                    options.TokenValidationParameters.ValidAudience = EntraAudience;
                    options.TokenValidationParameters.ValidAudiences = null;
                    options.TokenValidationParameters.AudienceValidator = null;
                });
            });
        });

    public static string EntraToken(
        Guid tenant, Guid objectId, string issuer = EntraIssuer, string audience = EntraAudience, TimeSpan? lifetime = null)
    {
        var expires = DateTime.UtcNow + (lifetime ?? TimeSpan.FromMinutes(10));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expires.AddMinutes(-15),
            NotBefore = expires.AddMinutes(-15),
            Expires = expires,
            Claims = new Dictionary<string, object>
            {
                ["tid"] = tenant.ToString("D"),
                ["oid"] = objectId.ToString("D"),
                ["sub"] = objectId.ToString("N"),
                ["scp"] = "access_as_user",
                ["auth_time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            },
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(EntraKey), SecurityAlgorithms.RsaSha256),
        });
    }

    public async Task<SignInAttempt> StartAsync(
        HttpClient client, string provider, string clientId = "juple-android", string? reauthenticationTicket = null)
    {
        var verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var url = $"connect/authorize?client_id={clientId}&response_type=code&redirect_uri={Uri.EscapeDataString(Redirect)}"
            + $"&scope=offline_access%20juple.api&state=app-state&code_challenge={challenge}&code_challenge_method=S256&provider={provider}"
            + (reauthenticationTicket is null ? string.Empty : $"&juple_reauth={reauthenticationTicket}");
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.Redirect, $"authorize: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
        return new SignInAttempt(query["state"]!, query["nonce"]!, verifier);
    }

    public async Task<string> TicketAsync(HttpClient client, string access, string purpose)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/reauthentication") { Content = JsonContent.Create(new { purpose }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"reauthentication: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("ticket").GetString()!;
    }

    /// <summary>"Sign in again as the same account" for one sensitive action.</summary>
    public async Task<SignedIn> ReauthenticateAsync(
        HttpClient client, string access, string subject, string purpose, string provider = "google", string? email = null) =>
        await SignInAsync(client, subject, email, provider, reauthenticationTicket: await TicketAsync(client, access, purpose));

    public IServiceProvider Services() => _first.Services;

    public async Task<SignedIn> SignInAsync(
        HttpClient client, string subject, string? email, string provider = "google", string clientId = "juple-android",
        string? reauthenticationTicket = null)
    {
        var attempt = await StartAsync(client, provider, clientId, reauthenticationTicket);
        var code = Provider.Issue(provider, subject, email, attempt.Nonce);
        var back = provider == "google"
            ? await client.GetAsync($"api/v1/auth/google/callback?state={attempt.State}&code={code}")
            : await client.PostAsync("api/v1/auth/apple/callback", new FormUrlEncodedContent(
                new Dictionary<string, string> { ["state"] = attempt.State, ["code"] = code }));
        Assert.True(back.StatusCode == HttpStatusCode.Redirect, $"callback: {(int)back.StatusCode} {await back.Content.ReadAsStringAsync()}");
        var authorized = await client.GetAsync(back.Headers.Location!.OriginalString);
        var location = authorized.Headers.Location?.OriginalString ?? string.Empty;
        Assert.True(location.StartsWith(Redirect + "?code=", StringComparison.Ordinal), $"resume: {(int)authorized.StatusCode} {location}");
        var (status, body) = await client.ExchangeAsync(
            QueryHelpers.ParseQuery(new Uri(location).Query)["code"]!, attempt.Verifier, clientId);
        Assert.True(status == HttpStatusCode.OK, $"token: {(int)status} {body}");
        return new SignedIn(body.GetProperty("access_token").GetString()!, body.GetProperty("refresh_token").GetString()!);
    }
}

/// <summary>Google's and Apple's discovery, keys and token endpoints, signed with a test key.</summary>
public sealed class FakeProviders : HttpMessageHandler
{
    private readonly RSA _key = RSA.Create(2048);
    private readonly RSA _wrongKey = RSA.Create(2048);
    private readonly ConcurrentDictionary<string, (string Provider, string IdentityToken)> _codes = new();

    /// <summary>What Apple's revoke endpoint answers, and what it was asked.</summary>
    public HttpStatusCode RevokeStatus { get; set; } = HttpStatusCode.OK;

    public ConcurrentQueue<Dictionary<string, string>> Revocations { get; } = new();

    /// <summary>What Apple says when asked about a refresh token: "valid", "revoked", or anything else for an outage.</summary>
    public string Authorization { get; set; } = "valid";

    public ConcurrentQueue<Dictionary<string, string>> AuthorizationChecks { get; } = new();

    /// <summary>A server-to-server notification shaped as Apple documents it.</summary>
    public string Notification(string type, string subject, DateTimeOffset eventAt, string? flaw = null, bool eventsAsText = false)
    {
        var issued = DateTime.UtcNow.Add(flaw switch { "old" => TimeSpan.FromDays(-8), "future" => TimeSpan.FromHours(1), _ => TimeSpan.Zero });
        var events = new Dictionary<string, object> { ["type"] = type, ["sub"] = subject, ["event_time"] = eventAt.ToUnixTimeMilliseconds() };
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = flaw == "issuer" ? "https://evil.example" : "https://appleid.apple.com",
            Audience = flaw == "audience" ? "another-app" : JupleSignInFixture.AppleBundle,
            IssuedAt = issued,
            Claims = new Dictionary<string, object>
            {
                ["jti"] = Guid.NewGuid().ToString("N"),
                ["events"] = eventsAsText ? JsonSerializer.Serialize(events) : events,
            },
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(flaw == "signature" ? _wrongKey : _key) { KeyId = "test", CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } },
                SecurityAlgorithms.RsaSha256),
        });
    }

    public string IdentityToken(string provider, string subject, string? email, string nonce, string audience, string? flaw = null)
    {
        var issuer = provider == "google" ? "https://accounts.google.com" : "https://appleid.apple.com";
        var expires = DateTime.UtcNow.AddMinutes(flaw == "expired" ? -10 : 5);
        var claims = new Dictionary<string, object> { ["sub"] = subject, ["nonce"] = flaw == "nonce" ? "another" : nonce };
        if (email is not null)
        {
            claims["email"] = email;
            claims["email_verified"] = "true";
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = flaw == "issuer" ? "https://evil.example" : issuer,
            Audience = flaw == "audience" ? "another-app" : audience,
            IssuedAt = expires.AddMinutes(-10),
            NotBefore = expires.AddMinutes(-10),
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(flaw == "signature" ? _wrongKey : _key) { KeyId = "test", CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } },
                SecurityAlgorithms.RsaSha256),
        });
    }

    /// <summary>A provider authorization code that will answer with the given identity, for the browser audience of that provider.</summary>
    public string Issue(string provider, string subject, string? email, string nonce, string? flaw = null)
    {
        var code = Guid.NewGuid().ToString("N");
        var audience = provider == "google" ? "google-client" : "com.juple.web";
        _codes[code] = (provider, IdentityToken(provider, subject, email, nonce, audience, flaw));
        // The native exchange asks with the bundle id as audience.
        _codes["bundle:" + code] = (provider, IdentityToken(provider, subject, email, nonce, JupleSignInFixture.AppleBundle, flaw));
        return code;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var host = request.RequestUri!.Host;
        var origin = $"https://{host}";
        var issuer = host == "appleid.apple.com" ? origin : "https://accounts.google.com";
        switch (request.RequestUri.AbsolutePath)
        {
            case "/.well-known/openid-configuration":
                return Json(new
                {
                    issuer,
                    authorization_endpoint = $"{origin}/auth",
                    token_endpoint = $"{origin}/token",
                    jwks_uri = $"{origin}/keys",
                });
            case "/keys":
                var key = _key.ExportParameters(false);
                return Json(new
                {
                    keys = new[]
                    {
                        new { kty = "RSA", use = "sig", kid = "test", alg = "RS256", n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent) },
                    },
                });
            case "/auth/revoke":
                Revocations.Enqueue(QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken))
                    .ToDictionary(pair => pair.Key, pair => pair.Value.ToString()));
                return new HttpResponseMessage(RevokeStatus);
            case "/auth/token":
                AuthorizationChecks.Enqueue(QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken))
                    .ToDictionary(pair => pair.Key, pair => pair.Value.ToString()));
                return Authorization switch
                {
                    "valid" => Json(new { access_token = "apple-access" }),
                    "revoked" => new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent("{\"error\":\"invalid_grant\"}", Encoding.UTF8, "application/json"),
                    },
                    _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                };
            case "/token":
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                var code = form["client_id"] == JupleSignInFixture.AppleBundle ? "bundle:" + form["code"] : form["code"].ToString();
                return _codes.TryRemove(code, out var issued)
                    ? Json(new { id_token = issued.IdentityToken, refresh_token = "provider-refresh-" + Guid.NewGuid().ToString("N") })
                    : new HttpResponseMessage(HttpStatusCode.BadRequest);
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json"),
    };
}
