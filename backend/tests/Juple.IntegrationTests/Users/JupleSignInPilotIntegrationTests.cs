using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Juple.Api.Authentication;
using Juple.Application.Identity;
using Juple.Domain.Admin;
using Juple.Domain.Identity;
using Juple.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Users;

/// <summary>Pilot mode through the real HTTP pipeline: only listed identities get a Juple account or token, on every path.</summary>
public sealed class JupleSignInPilotIntegrationTests(JupleSignInFixture fixture) : IClassFixture<JupleSignInFixture>
{
    private JupleSignInFixture Fixture => fixture;

    [Theory]
    [InlineData("google")]
    [InlineData("apple")]
    public async Task AListedAccount_SignsInAndUsesTheApi(string provider)
    {
        var subject = NewSubject();
        await using var pilot = Pilot(Key(provider, subject));
        var client = JupleSignInFixture.ClientOf(pilot);

        var tokens = await Fixture.SignInAsync(client, subject, "relay@privaterelay.appleid.com", provider);
        await client.BootstrapAsync(tokens.Access);

        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.RefreshAsync(tokens.Refresh)).Status);
    }

    [Theory]
    [InlineData("google")]
    [InlineData("apple")]
    public async Task AnUnlistedAccount_GetsAPageWithItsKey_AndNothingIsCreated(string provider)
    {
        var subject = NewSubject();
        await using var pilot = Pilot(Key(provider, NewSubject()), Key(provider == "google" ? "apple" : "google", subject));
        var client = JupleSignInFixture.ClientOf(pilot);
        var before = await CountsAsync();

        var refused = await CallbackAsync(client, provider, subject, "stranger@example.test");

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Null(refused.Headers.Location);
        var page = await refused.Content.ReadAsStringAsync();
        Assert.Equal(Key(provider, subject), Regex.Match(page, "<code>([^<]+)</code>").Groups[1].Value);
        Assert.DoesNotContain(subject, page);
        Assert.DoesNotContain("stranger@example.test", page);
        Assert.Equal(before, await CountsAsync());
    }

    [Fact]
    public async Task TheKeyFromTheRefusal_AddedToTheList_IsHowATesterIsEnrolled()
    {
        var subject = NewSubject();
        await using var closed = Pilot();
        var page = await (await CallbackAsync(JupleSignInFixture.ClientOf(closed), "google", subject, null)).Content.ReadAsStringAsync();
        var key = Regex.Match(page, "<code>([^<]+)</code>").Groups[1].Value;

        await using var opened = Pilot(key.ToUpperInvariant().Replace("GOOGLE", "google"));
        var client = JupleSignInFixture.ClientOf(opened);
        var tokens = await Fixture.SignInAsync(client, subject, null);

        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
    }

    [Fact]
    public async Task TheNativeAppleGrant_IsGatedTheSameWay_HoweverItIsCalled()
    {
        var listed = NewSubject();
        var unlisted = NewSubject();
        await using var pilot = Pilot(Key("apple", listed));
        var client = JupleSignInFixture.ClientOf(pilot);
        var before = await CountsAsync();

        var refused = await NativeAsync(client, unlisted);

        Assert.Equal(HttpStatusCode.BadRequest, refused.Status);
        Assert.Equal(JupleSignInPilot.RefusedCode, refused.Body.GetProperty("error_description").GetString());
        Assert.False(refused.Body.TryGetProperty("access_token", out _));
        Assert.Equal(before, await CountsAsync());
        Assert.Equal(HttpStatusCode.OK, (await NativeAsync(client, listed)).Status);
    }

    [Fact]
    public async Task NoCallbackOrDirectCall_GetsAroundTheGate()
    {
        await using var pilot = Pilot();
        var client = JupleSignInFixture.ClientOf(pilot);
        var before = await CountsAsync();
        var attempt = await Fixture.StartAsync(client, "google");
        var code = Fixture.Provider.Issue("google", NewSubject(), null, attempt.Nonce);
        var url = $"api/v1/auth/google/callback?state={attempt.State}&code={code}";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);

        // Replaying the callback, inventing a ticket, or trading invented codes and tokens.
        var replay = await client.GetAsync(url);
        Assert.DoesNotContain("juple_ticket", replay.Headers.Location?.OriginalString ?? string.Empty);
        var forged = await client.GetAsync("connect/authorize?client_id=juple-android&response_type=code"
            + $"&redirect_uri={Uri.EscapeDataString(JupleSignInFixture.Redirect)}&scope=offline_access%20juple.api"
            + "&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&provider=google&juple_ticket=invented");
        Assert.DoesNotContain("code=", forged.Headers.Location?.OriginalString ?? string.Empty);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.RefreshAsync("invented")).Status);
        var share = await client.TokenAsync(
            ("grant_type", JupleTokens.ShareSessionGrant), ("client_id", "juple-ios"), ("subject_token", "invented"));
        Assert.Equal(HttpStatusCode.BadRequest, share.Status);
        Assert.Equal(before, await CountsAsync());
    }

    [Fact]
    public async Task TakingAnAccountOffTheList_EndsEveryTokenItHolds()
    {
        var subject = NewSubject();
        await using var open = Pilot(Key("google", subject));
        var client = JupleSignInFixture.ClientOf(open);
        var tokens = await Fixture.SignInAsync(client, subject, null, clientId: "juple-ios");
        await client.BootstrapAsync(tokens.Access);
        var share = await client.TokenAsync(
            ("grant_type", JupleTokens.ShareSessionGrant), ("client_id", "juple-ios"), ("subject_token", tokens.Access));
        var shareAccess = share.Body.GetProperty("access_token").GetString()!;
        var shareRefresh = share.Body.GetProperty("refresh_token").GetString()!;

        await using var removed = Pilot();
        var after = JupleSignInFixture.ClientOf(removed);

        foreach (var access in new[] { tokens.Access, shareAccess })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await after.GetWithAsync("api/v1/collections", access)).StatusCode);
        }

        var again = await after.TokenAsync(
            ("grant_type", JupleTokens.ShareSessionGrant), ("client_id", "juple-ios"), ("subject_token", tokens.Access));
        Assert.Equal(HttpStatusCode.BadRequest, again.Status);
        foreach (var refresh in new[] { tokens.Refresh, shareRefresh })
        {
            var answer = await after.RefreshAsync(refresh, "juple-ios");
            Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
            Assert.Equal("session_ended", answer.Body.GetProperty("juple_reason").GetString());
        }

        // Listed again, the ended session stays ended.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/collections", tokens.Access)).StatusCode);
        // The account itself is kept.
        await using var db = Fixture.NewContext();
        Assert.True(await db.SocialIdentities.AnyAsync(identity => identity.Subject == subject));
    }

    [Fact]
    public async Task ChangingTheMode_DecidesWhoAnExistingAccountsTokensWorkFor()
    {
        var subject = NewSubject();
        var everyone = Fixture.Client();
        var tokens = await Fixture.SignInAsync(everyone, subject, null);
        await everyone.BootstrapAsync(tokens.Access);

        await using var pilot = Pilot();
        await using var off = Server("Disabled");
        await using var on = Server("Enabled");

        Assert.Equal(HttpStatusCode.Unauthorized, (await JupleSignInFixture.ClientOf(pilot).GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await JupleSignInFixture.ClientOf(off).GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await JupleSignInFixture.ClientOf(off).PostAsync("api/v1/auth/apple/nonce", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await JupleSignInFixture.ClientOf(on).GetWithAsync("api/v1/auth/session", tokens.Access)).StatusCode);
    }

    [Fact]
    public async Task ExistingEntraCustomersAndOperators_AreUntouched()
    {
        await using var pilot = Pilot();
        var client = JupleSignInFixture.ClientOf(pilot);
        var tenant = Guid.NewGuid();
        var operatorId = Guid.NewGuid();
        var operatorToken = JupleSignInFixture.EntraToken(tenant, operatorId);
        var customerToken = JupleSignInFixture.EntraToken(tenant, Guid.NewGuid());

        await client.BootstrapAsync(operatorToken);
        await client.BootstrapAsync(customerToken);
        await using (var db = Fixture.NewContext())
        {
            var userId = await db.ExternalIdentities.Where(identity => identity.ObjectId == operatorId).Select(identity => identity.UserId).SingleAsync();
            db.AdminUsers.Add(new AdminUser(userId, AdminRole.Owner, null, DateTimeOffset.UtcNow));
            db.AdminIdentities.Add(new AdminIdentity(userId, tenant, operatorId, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await client.GetWithAsync("api/v1/admin/me", operatorToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetWithAsync("api/v1/auth/session", customerToken)).StatusCode);
    }

    [Fact]
    public async Task ATesterWhoDeletesAndReturns_GetsNoSecondTrial()
    {
        var subject = NewSubject();
        await using var pilot = Pilot(Key("google", subject));
        var client = JupleSignInFixture.ClientOf(pilot);
        var tokens = await Fixture.SignInAsync(client, subject, null);
        await client.BootstrapAsync(tokens.Access);
        var trials = (await CountsAsync()).Trials;
        var proved = await Fixture.ReauthenticateAsync(client, tokens.Access, subject, "deleteAccount");
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendWithAsync(HttpMethod.Delete, "api/v1/account", proved.Access)).StatusCode);

        await Fixture.SignInAsync(client, subject, null);

        Assert.Equal(trials, (await CountsAsync()).Trials);
    }

    [Theory]
    [InlineData("tester@example.test")]
    [InlineData("google:abc")]
    [InlineData("github:0000000000000000000000000000000000000000000000000000000000000000")]
    public void AnythingButAPilotKey_InTheList_StopsStartup(string entry)
    {
        var options = new JupleAuthOptions { Mode = JupleSignInMode.Pilot, PilotSubjects = [entry] };

        Assert.Contains("PilotSubjects", options.Validate());
    }

    private sealed record Counts(int Users, int Social, int External, int ProviderTokens, int Trials, int Sessions, int Tokens);

    private async Task<Counts> CountsAsync()
    {
        await using var db = Fixture.NewContext();
        return new Counts(
            await db.Users.CountAsync(), await db.SocialIdentities.CountAsync(), await db.ExternalIdentities.CountAsync(),
            await db.ProviderTokens.CountAsync(), await db.Set<Juple.Domain.Billing.MembershipTrialLedgerEntry>().CountAsync(),
            await db.Set<JupleOAuthSession>().CountAsync(), await db.Set<JupleOAuthToken>().CountAsync());
    }

    private WebApplicationFactory<Program> Server(string mode, params string[] keys)
    {
        var settings = new Dictionary<string, string> { ["Authentication:Juple:Mode"] = mode };
        for (var index = 0; index < keys.Length; index++)
        {
            settings[$"Authentication:Juple:PilotSubjects:{index}"] = keys[index];
        }

        return Fixture.Server(extra: settings);
    }

    private WebApplicationFactory<Program> Pilot(params string[] keys) => Server("Pilot", keys);

    private async Task<HttpResponseMessage> CallbackAsync(HttpClient client, string provider, string subject, string? email)
    {
        var attempt = await Fixture.StartAsync(client, provider);
        var code = Fixture.Provider.Issue(provider, subject, email, attempt.Nonce);
        return provider == "google"
            ? await client.GetAsync($"api/v1/auth/google/callback?state={attempt.State}&code={code}")
            : await client.PostAsync("api/v1/auth/apple/callback", new FormUrlEncodedContent(
                new Dictionary<string, string> { ["state"] = attempt.State, ["code"] = code }));
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> NativeAsync(HttpClient client, string subject)
    {
        var nonce = (await (await client.PostAsync("api/v1/auth/apple/nonce", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("nonce").GetString()!;
        var identityToken = Fixture.Provider.IdentityToken("apple", subject, null, nonce, JupleSignInFixture.AppleBundle);
        var code = Fixture.Provider.Issue("apple", subject, null, nonce);
        return await client.TokenAsync(
            ("grant_type", JupleTokens.AppleNativeGrant), ("client_id", "juple-ios"), ("scope", "offline_access juple.api"),
            ("identity_token", identityToken), ("apple_code", code), ("nonce", nonce));
    }

    private static string Key(string provider, string subject) =>
        JupleSignInPilot.KeyOf(provider == "google" ? IdentityProvider.Google : IdentityProvider.Apple, subject);

    private static string NewSubject() => Guid.NewGuid().ToString("N");
}
