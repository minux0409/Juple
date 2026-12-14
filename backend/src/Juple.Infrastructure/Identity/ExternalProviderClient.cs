using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Juple.Application.Identity;
using Juple.Domain.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Juple.Infrastructure.Identity;

/// <summary>
/// Google and Apple over OpenID Connect. A provider token is trusted only after its signature (provider's published keys), issuer,
/// audience, lifetime and our one-time nonce all check out. No token, code or claim value is ever logged.
/// </summary>
public sealed class ExternalProviderClient(
    IHttpClientFactory httpClientFactory,
    JupleAuthOptions options,
    TimeProvider timeProvider,
    ILogger<ExternalProviderClient> logger) : IExternalProviderClient
{
    public const string HttpClientName = "juple-identity-providers";

    private const string GoogleMetadata = "https://accounts.google.com/.well-known/openid-configuration";
    private const string AppleMetadata = "https://appleid.apple.com/.well-known/openid-configuration";
    private const string AppleAudience = AppleClientSecret.Audience;

    private static readonly string[] GoogleIssuers = ["https://accounts.google.com", "accounts.google.com"];

    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _metadata = new();

    public async Task<Uri> BuildAuthorizationUriAsync(
        IdentityProvider provider, string state, string nonce, Uri callbackUri, CancellationToken cancellationToken = default)
    {
        var configuration = await ConfigurationAsync(provider, cancellationToken);
        var query = new Dictionary<string, string>
        {
            ["client_id"] = BrowserClientId(provider),
            ["redirect_uri"] = callbackUri.AbsoluteUri,
            ["response_type"] = "code",
            ["state"] = state,
            ["nonce"] = nonce,
        };
        if (provider == IdentityProvider.Google)
        {
            query["scope"] = "openid email";
            query["prompt"] = "select_account";
        }
        else
        {
            // Apple answers with a form POST whenever a scope is requested.
            query["scope"] = "email";
            query["response_mode"] = "form_post";
        }

        var text = string.Join('&', query.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
        return new Uri($"{configuration.AuthorizationEndpoint}?{text}");
    }

    public async Task<ProviderAuthentication> RedeemCodeAsync(
        IdentityProvider provider, string code, Uri callbackUri, string nonce, CancellationToken cancellationToken = default)
    {
        var clientId = BrowserClientId(provider);
        var response = await ExchangeAsync(provider, clientId, code, callbackUri, cancellationToken);
        var identity = await ValidateAsync(provider, response.IdentityToken, clientId, nonce, cancellationToken);
        return new ProviderAuthentication(
            provider, identity.Subject, identity.Email, provider == IdentityProvider.Apple ? response.RefreshToken : null, clientId);
    }

    public async Task<ProviderAuthentication> RedeemAppleNativeAsync(
        string identityToken, string authorizationCode, string nonce, CancellationToken cancellationToken = default)
    {
        var clientId = options.Apple.BundleId!;
        var identity = await ValidateAsync(IdentityProvider.Apple, identityToken, clientId, nonce, cancellationToken);
        // The code is bound to the same person: exchanging it proves the app holds a live Apple authorization and yields the token
        // that account deletion must revoke.
        var response = await ExchangeAsync(IdentityProvider.Apple, clientId, authorizationCode, null, cancellationToken);
        var exchanged = await ValidateAsync(IdentityProvider.Apple, response.IdentityToken, clientId, null, cancellationToken);
        if (!string.Equals(exchanged.Subject, identity.Subject, StringComparison.Ordinal))
        {
            throw Refuse("subject_mismatch");
        }

        return new ProviderAuthentication(IdentityProvider.Apple, identity.Subject, identity.Email, response.RefreshToken, clientId);
    }

    /// <summary>A JWT Apple signed for us (a server-to-server notification): signature, issuer, audience and expiry when it has one.</summary>
    public async Task<JsonWebToken> ValidateAppleSignedAsync(string signedToken, string[] audiences, CancellationToken cancellationToken = default)
    {
        var result = await ValidateSignatureAsync(IdentityProvider.Apple, signedToken, audiences, requireExpiry: false, cancellationToken);
        if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            Manager(IdentityProvider.Apple).RequestRefresh();
            result = await ValidateSignatureAsync(IdentityProvider.Apple, signedToken, audiences, requireExpiry: false, cancellationToken);
        }

        return result.IsValid && result.SecurityToken is JsonWebToken token ? token : throw Refuse("notification_invalid");
    }

    private string BrowserClientId(IdentityProvider provider) =>
        provider == IdentityProvider.Google ? options.Google.ClientId! : options.Apple.ServicesId!;

    private async Task<OpenIdConnectConfiguration> ConfigurationAsync(IdentityProvider provider, CancellationToken cancellationToken)
    {
        try
        {
            return await Manager(provider).GetConfigurationAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw Refuse("provider_metadata_unavailable");
        }
    }

    private ConfigurationManager<OpenIdConnectConfiguration> Manager(IdentityProvider provider) =>
        _metadata.GetOrAdd(provider == IdentityProvider.Google ? GoogleMetadata : AppleMetadata, address =>
            new ConfigurationManager<OpenIdConnectConfiguration>(
                address,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever(httpClientFactory.CreateClient(HttpClientName))));

    private async Task<(string IdentityToken, string? RefreshToken)> ExchangeAsync(
        IdentityProvider provider, string clientId, string code, Uri? callbackUri, CancellationToken cancellationToken)
    {
        var configuration = await ConfigurationAsync(provider, cancellationToken);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = clientId,
            ["client_secret"] = provider == IdentityProvider.Google
                ? options.Google.ClientSecret!
                : AppleClientSecret.Create(options.Apple, clientId, timeProvider.GetUtcNow()),
        };
        if (callbackUri is not null)
        {
            form["redirect_uri"] = callbackUri.AbsoluteUri;
        }

        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.PostAsync(configuration.TokenEndpoint, new FormUrlEncodedContent(form), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw Refuse($"code_exchange_{(int)response.StatusCode}");
            }

            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var identityToken = body.RootElement.TryGetProperty("id_token", out var id) ? id.GetString() : null;
            var refreshToken = body.RootElement.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null;
            return (identityToken ?? throw Refuse("no_identity_token"), refreshToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw Refuse("code_exchange_unavailable");
        }
    }

    private async Task<(string Subject, string? Email)> ValidateAsync(
        IdentityProvider provider, string identityToken, string audience, string? expectedNonce, CancellationToken cancellationToken)
    {
        var result = await ValidateSignatureAsync(provider, identityToken, [audience], requireExpiry: true, cancellationToken);
        if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // The provider rotated its keys since we last read them.
            Manager(provider).RequestRefresh();
            result = await ValidateSignatureAsync(provider, identityToken, [audience], requireExpiry: true, cancellationToken);
        }

        if (!result.IsValid || result.SecurityToken is not JsonWebToken token)
        {
            throw Refuse("identity_token_invalid");
        }

        if (expectedNonce is not null
            && (!token.TryGetPayloadValue<string>("nonce", out var nonce)
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(nonce), Encoding.UTF8.GetBytes(expectedNonce))))
        {
            throw Refuse("nonce_mismatch");
        }

        var subject = token.Subject;
        if (string.IsNullOrEmpty(subject) || subject.Length > SocialIdentity.SubjectMaxLength)
        {
            throw Refuse("subject_missing");
        }

        // Only an address the provider says it verified (Apple sends the flag as a string).
        var verified = token.TryGetPayloadValue<object>("email_verified", out var flag)
            && string.Equals(flag?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        return (subject, verified && token.TryGetPayloadValue<string>("email", out var email) ? email : null);
    }

    private async Task<TokenValidationResult> ValidateSignatureAsync(
        IdentityProvider provider, string identityToken, string[] audiences, bool requireExpiry, CancellationToken cancellationToken)
    {
        var configuration = await ConfigurationAsync(provider, cancellationToken);
        return await new JsonWebTokenHandler().ValidateTokenAsync(identityToken, new TokenValidationParameters
        {
            ValidIssuers = provider == IdentityProvider.Google ? GoogleIssuers : [AppleAudience],
            ValidAudiences = audiences,
            IssuerSigningKeys = configuration.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = requireExpiry,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
        });
    }

    private ExternalSignInException Refuse(string code)
    {
        logger.LogWarning("auth.provider.refused Code={Code}", code);
        return new ExternalSignInException(code);
    }
}
