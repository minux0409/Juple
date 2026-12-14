using System.Text.Json;
using Juple.Application.Identity;

namespace Juple.Infrastructure.Identity;

/// <summary>
/// Apple's revoke endpoint. 200 means revoked - or already invalid, which Apple answers the same way; anything else is a failure to
/// retry. Neither the token nor the client secret is ever logged.
/// </summary>
public sealed class AppleTokenRevoker(IHttpClientFactory httpClientFactory, JupleAuthOptions options, TimeProvider timeProvider) : IAppleTokenRevoker
{
    public const string HttpClientName = "juple-apple-revocation";

    private static readonly Uri Endpoint = new("https://appleid.apple.com/auth/revoke");

    private static readonly Uri TokenEndpoint = new("https://appleid.apple.com/auth/token");

    public async Task<AppleAuthorizationState> CheckAsync(string refreshToken, string clientId, CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = AppleClientSecret.Create(options.Apple, clientId, timeProvider.GetUtcNow()),
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        };
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.OK)
            {
                return AppleAuthorizationState.Valid;
            }

            // Only "invalid_grant" means the person's authorization is gone; a wrong key or an outage must never read as that.
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var error = JsonDocument.Parse(body);
            return response.StatusCode == System.Net.HttpStatusCode.BadRequest
                && error.RootElement.TryGetProperty("error", out var code) && code.ValueEquals("invalid_grant")
                    ? AppleAuthorizationState.Revoked
                    : AppleAuthorizationState.Unknown;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidOperationException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return AppleAuthorizationState.Unknown;
        }
    }

    public async Task RevokeAsync(string refreshToken, string clientId, CancellationToken cancellationToken = default)
    {
        // The client id is the one stored with the token, and the endpoint is fixed: a stored value can never aim the secret elsewhere.
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = AppleClientSecret.Create(options.Apple, clientId, timeProvider.GetUtcNow()),
            ["token"] = refreshToken,
            ["token_type_hint"] = "refresh_token",
        };
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.PostAsync(Endpoint, new FormUrlEncodedContent(form), cancellationToken);
            if (response.StatusCode != System.Net.HttpStatusCode.OK)
            {
                throw new ExternalSignInException($"revoke_{(int)response.StatusCode}");
            }
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ExternalSignInException("revoke_unavailable");
        }
    }
}
