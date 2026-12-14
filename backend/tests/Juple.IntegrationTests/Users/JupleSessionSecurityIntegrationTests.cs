using System.Net;
using System.Text.Json;
using Juple.Api.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;

namespace Juple.IntegrationTests.Users;

/// <summary>The session's absolute end, the Web app's cookie, and the request limits.</summary>
public sealed class JupleSessionSecurityIntegrationTests(JupleSignInFixture fixture) : IClassFixture<JupleSignInFixture>
{
    private const string WebOrigin = "https://app.juple.test";
    private const string Cookie = "__Secure-juple-web-rt";

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }

        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Ahead;
    }

    [Fact]
    public async Task ASessionEndsAYearAfterSignIn_HoweverOftenItIsRefreshed_AndItsShareSessionWithIt()
    {
        var clock = new Clock();
        await using var server = fixture.Server(clock: clock);
        var client = JupleSignInFixture.ClientOf(server);
        var tokens = await fixture.SignInAsync(client, NewSubject(), null, clientId: "juple-ios");
        await client.BootstrapAsync(tokens.Access);
        var share = await client.TokenAsync(
            ("grant_type", JupleTokens.ShareSessionGrant), ("client_id", "juple-ios"), ("subject_token", tokens.Access));
        var (app, extension) = (tokens.Refresh, share.Body.GetProperty("refresh_token").GetString()!);

        async Task<string> Renew(string refresh)
        {
            var (status, body) = await client.RefreshAsync(refresh, "juple-ios");
            Assert.True(status == HttpStatusCode.OK, $"day {clock.Ahead.TotalDays}: {body}");
            return body.GetProperty("refresh_token").GetString()!;
        }

        // Used every 59 days: the 60-day window keeps sliding...
        foreach (var day in new[] { 59, 118, 177, 236, 295, 354, 364 })
        {
            clock.Ahead = TimeSpan.FromDays(day);
            (app, extension) = (await Renew(app), await Renew(extension));
        }

        // ...but not past a year from the sign-in.
        clock.Ahead = TimeSpan.FromDays(365.01);
        foreach (var refresh in new[] { app, extension })
        {
            var refused = await client.RefreshAsync(refresh, "juple-ios");
            Assert.Equal(HttpStatusCode.BadRequest, refused.Status);
            Assert.Equal("session_ended", refused.Body.GetProperty("juple_reason").GetString());
        }
    }

    [Fact]
    public async Task SixtyDaysUnused_EndsTheSession_NotARefreshConflict()
    {
        var clock = new Clock();
        await using var server = fixture.Server(clock: clock);
        var client = JupleSignInFixture.ClientOf(server);
        var tokens = await fixture.SignInAsync(client, NewSubject(), null);
        clock.Ahead = TimeSpan.FromDays(61);

        var refused = await client.RefreshAsync(tokens.Refresh);

        Assert.Equal("session_ended", refused.Body.GetProperty("juple_reason").GetString());
    }

    [Fact]
    public async Task TheWebApp_GetsItsRefreshTokenOnlyAsAnHttpOnlyCookie_AndOnlyFromItsOwnOrigin()
    {
        await using var server = fixture.Server();
        var client = JupleSignInFixture.ClientOf(server);
        var bare = server.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("https://api.juple.test/"),
        });
        var subject = NewSubject();
        var attempt = await fixture.StartAsync(client, "google", "juple-web");
        var code = fixture.Provider.Issue("google", subject, null, attempt.Nonce);
        var back = await client.GetAsync($"api/v1/auth/google/callback?state={attempt.State}&code={code}");
        var authorized = await client.GetAsync(back.Headers.Location!.OriginalString);
        var authorizationCode = QueryHelpers.ParseQuery(authorized.Headers.Location!.Query)["code"].ToString();
        (string, string)[] exchange =
        [
            ("grant_type", "authorization_code"), ("client_id", "juple-web"), ("code", authorizationCode),
            ("code_verifier", attempt.Verifier), ("redirect_uri", JupleSignInFixture.Redirect),
        ];
        (string, string)[] refresh = [("grant_type", "refresh_token"), ("client_id", "juple-web")];

        // No page of another origin can finish a sign-in here (nor one that sends no Origin).
        Assert.Equal("invalid_request", (await Send(bare, "https://evil.example", null, exchange)).Body.GetProperty("error").GetString());
        Assert.Equal("invalid_request", (await Send(bare, null, null, exchange)).Body.GetProperty("error").GetString());

        var signedIn = await Send(bare, WebOrigin, null, exchange);
        Assert.Equal(HttpStatusCode.OK, signedIn.Status);
        Assert.False(signedIn.Body.TryGetProperty("refresh_token", out _));
        Assert.Equal("google", signedIn.Body.GetProperty("juple_provider").GetString());
        var account = signedIn.Body.GetProperty("juple_account").GetString();
        var set = signedIn.SetCookie!.ToLowerInvariant();
        Assert.StartsWith(Cookie.ToLowerInvariant() + "=", set);
        foreach (var attribute in new[] { "; httponly", "; secure", "; samesite=strict", "; path=/connect/token", "; max-age=5184000" })
        {
            Assert.Contains(attribute, set);
        }

        Assert.DoesNotContain("domain=", set);
        Assert.Equal(WebOrigin, signedIn.AllowedOrigin);
        Assert.Equal("true", signedIn.AllowsCredentials);
        var cookie = CookieOf(signedIn.SetCookie);

        // Cross-site pages get neither tokens nor a readable answer; a token in the body is ignored in favour of the cookie.
        var foreign = await Send(bare, "https://evil.example", cookie, refresh);
        Assert.Equal(HttpStatusCode.BadRequest, foreign.Status);
        Assert.Null(foreign.AllowedOrigin);
        Assert.Null(foreign.SetCookie);
        var bodyOnly = await Send(bare, WebOrigin, null, [.. refresh, ("refresh_token", cookie.Split('=', 2)[1])]);
        Assert.Equal("session_ended", bodyOnly.Body.GetProperty("juple_reason").GetString());

        var renewed = await Send(bare, WebOrigin, cookie, refresh);
        Assert.Equal(HttpStatusCode.OK, renewed.Status);
        Assert.Equal(account, renewed.Body.GetProperty("juple_account").GetString());
        Assert.False(renewed.Body.TryGetProperty("refresh_token", out _));
        var next = CookieOf(renewed.SetCookie!);
        Assert.NotEqual(cookie, next);
        // The replaced cookie: a conflict, and the browser's (newer) cookie is left alone.
        var stale = await Send(bare, WebOrigin, cookie, refresh);
        Assert.Equal("refresh_conflict", stale.Body.GetProperty("juple_reason").GetString());
        Assert.Null(stale.SetCookie);

        var access = renewed.Body.GetProperty("access_token").GetString()!;
        var logout = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/logout");
        logout.Headers.Add("Origin", WebOrigin);
        logout.Headers.Authorization = new("Bearer", access);
        var loggedOut = await client.SendAsync(logout);
        Assert.Equal(HttpStatusCode.NoContent, loggedOut.StatusCode);
        var cleared = string.Join('\n', loggedOut.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("expires=thu, 01 jan 1970", cleared);
        Assert.Contains("path=/connect/token", cleared);

        var after = await Send(bare, WebOrigin, next, refresh);
        Assert.Equal("session_ended", after.Body.GetProperty("juple_reason").GetString());
        Assert.Contains("expires=thu, 01 jan 1970", after.SetCookie!.ToLowerInvariant());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetWithAsync("api/v1/auth/session", access)).StatusCode);
    }

    [Fact]
    public async Task RequestsAreLimitedByTheAddressTheIngressSaw_AndRefreshingByTheSession()
    {
        var extra = new Dictionary<string, string>
        {
            ["Authentication:Juple:TrustForwardedClientIp"] = "true",
            ["Authentication:Juple:RateLimits:NoncePerAddressPerMinute"] = "3",
            ["Authentication:Juple:RateLimits:RefreshPerSessionPerMinute"] = "2",
        };
        await using var server = fixture.Server(extra: extra);
        var client = JupleSignInFixture.ClientOf(server);

        async Task<HttpResponseMessage> Nonce(string forwardedFor)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/apple/nonce");
            request.Headers.Add("X-Forwarded-For", forwardedFor);
            return await client.SendAsync(request);
        }

        for (var index = 0; index < 3; index++)
        {
            // Whatever the caller writes on the left changes nothing.
            Assert.Equal(HttpStatusCode.OK, (await Nonce($"10.0.0.{index}, 203.0.113.7")).StatusCode);
        }

        var refused = await Nonce("198.51.100.1, 203.0.113.7");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.NotNull(refused.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, (await Nonce("203.0.113.8")).StatusCode);

        var one = await fixture.SignInAsync(client, NewSubject(), null);
        var other = await fixture.SignInAsync(client, NewSubject(), null);
        var first = await client.RefreshAsync(one.Refresh);
        var second = await client.RefreshAsync(first.Body.GetProperty("refresh_token").GetString()!);
        var third = await client.RefreshAsync(second.Body.GetProperty("refresh_token").GetString()!);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.Status);
        Assert.Equal(HttpStatusCode.OK, (await client.RefreshAsync(other.Refresh)).Status);
    }

    private static string NewSubject() => Guid.NewGuid().ToString("N");

    private static string CookieOf(string setCookie) => setCookie.Split(';')[0];

    private sealed record Answer(HttpStatusCode Status, JsonElement Body, string? SetCookie, string? AllowedOrigin, string? AllowsCredentials);

    private static async Task<Answer> Send(HttpClient client, string? origin, string? cookie, (string Key, string Value)[] form)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "connect/token")
        {
            Content = new FormUrlEncodedContent(form.ToDictionary(pair => pair.Key, pair => pair.Value)),
        };
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return new Answer(
            response.StatusCode,
            text.StartsWith('{') ? JsonDocument.Parse(text).RootElement.Clone() : default,
            Header(response, "Set-Cookie"),
            Header(response, "Access-Control-Allow-Origin"),
            Header(response, "Access-Control-Allow-Credentials"));
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join('\n', values) : null;
}
