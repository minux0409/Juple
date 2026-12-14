using System.Security.Cryptography;
using Juple.Application.Identity;
using Juple.Infrastructure.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Juple.Api.Authentication;

/// <summary>Registers Juple's own authorization server and token validation (only when Authentication:Juple:Enabled).</summary>
public static class JupleSignIn
{
    /// <summary>The default scheme while enabled: Juple tokens and, during the transition, Entra tokens.</summary>
    public const string CustomerScheme = "JupleCustomer";

    public static void AddJupleSignIn(this IServiceCollection services, JupleAuthOptions options)
    {
        services.AddHttpClient(ExternalProviderClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<ExternalProviderClient>();
        services.AddSingleton<IExternalProviderClient>(provider => provider.GetRequiredService<ExternalProviderClient>());
        services.AddSingleton<IAppleNotificationReader, AppleNotificationReader>();
        services.AddScoped<SocialSignInService>();
        services.AddScoped<JupleSignInPilot>();
        services.AddHostedService<JupleClientRegistration>();
        services.AddSingleton<JupleOAuthParseCache>();
        services.AddSingleton<JupleSignInThrottle>();

        services.AddOpenIddict()
            .AddCore(core =>
            {
                core.UseEntityFrameworkCore()
                    .UseDbContext<JupleDbContext>()
                    .ReplaceDefaultEntities<JupleOAuthClient, JupleOAuthSession, JupleOAuthScope, JupleOAuthToken, long>();
                core.ReplaceApplicationStore<JupleOAuthClient, JupleClientStore>();
                core.ReplaceAuthorizationStore<JupleOAuthSession, JupleSessionStore>();
                core.ReplaceTokenStore<JupleOAuthToken, JupleTokenStore>();
                core.ReplaceScopeStore<JupleOAuthScope, JupleScopeStore>();
                // Ending a session must take effect on every replica at once: nothing about sessions is cached in process memory.
                core.DisableEntityCaching();
            })
            .AddServer(server =>
            {
                server.SetIssuer(new Uri(options.Issuer!));
                server.SetAuthorizationEndpointUris("connect/authorize");
                server.SetTokenEndpointUris("connect/token");
                server.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow()
                    .AllowCustomFlow(JupleTokens.AppleNativeGrant).AllowCustomFlow(JupleTokens.ShareSessionGrant)
                    .RequireProofKeyForCodeExchange();
                server.RegisterScopes(Scopes.OfflineAccess, JupleTokens.ApiScope, JupleTokens.ShareScope);
                // The first key of each list is the one in use; the rest keep older tokens readable during a rotation.
                foreach (var pem in options.SigningKeys)
                {
                    var rsa = RSA.Create();
                    rsa.ImportFromPem(pem);
                    server.AddSigningKey(new RsaSecurityKey(rsa));
                }

                foreach (var key in options.EncryptionKeys)
                {
                    server.AddEncryptionKey(new SymmetricSecurityKey(Convert.FromBase64String(key)));
                }

                server.SetAccessTokenLifetime(TimeSpan.FromMinutes(JupleAuthOptions.AccessTokenMinutes));
                server.SetRefreshTokenLifetime(TimeSpan.FromDays(JupleAuthOptions.RefreshTokenDays));
                server.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(2));
                server.SetRefreshTokenReuseLeeway(TimeSpan.FromSeconds(options.RefreshReuseLeewaySeconds));
                server.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough();

                // Says whether a refused refresh is a race between two requests or the end of the session.
                server.AddEventHandler<ApplyTokenResponseContext>(handler => handler
                    .UseSingletonHandler<RefreshFailureReason>()
                    .SetOrder(int.MinValue + 100_000));
                services.AddSingleton<RefreshFailureReason>();

                // The Web app's refresh token travels only in its HttpOnly cookie.
                server.AddEventHandler<ExtractTokenRequestContext>(handler => handler
                    .UseScopedHandler<JupleWebSession.ReadCookie>()
                    .SetOrder(int.MaxValue - 100_000));
                server.AddEventHandler<ApplyTokenResponseContext>(handler => handler
                    .UseSingletonHandler<JupleWebSession.WriteCookie>()
                    .SetOrder(int.MinValue + 100_001));
                services.AddScoped<JupleWebSession.ReadCookie>();
                services.AddSingleton<JupleWebSession.WriteCookie>();
            })
            .AddValidation(validation =>
            {
                validation.UseLocalServer();
                validation.UseAspNetCore();
                validation.AddAudiences(JupleTokens.Audience);
                // Every request checks that its token and session were not revoked.
                validation.EnableAuthorizationEntryValidation();
                validation.EnableTokenEntryValidation();
                if (options.IsPilot)
                {
                    // After every built-in check, so only a genuine, unrevoked token reaches it.
                    validation.AddEventHandler<OpenIddict.Validation.OpenIddictValidationEvents.ProcessAuthenticationContext>(handler => handler
                        .UseScopedHandler<JupleSignInPilotTokenGate>()
                        .SetOrder(int.MaxValue - 100_000));
                    services.AddScoped<JupleSignInPilotTokenGate>();
                }
            });

        services.AddAuthentication().AddPolicyScheme(CustomerScheme, null, scheme =>
            scheme.ForwardDefaultSelector = context => IsJupleBearer(context.Request)
                ? OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme
                : JwtBearerDefaults.AuthenticationScheme);
    }

    /// <summary>A Juple access token is encrypted (five parts); an Entra one is signed (three). Each is then fully validated by its own scheme.</summary>
    private static bool IsJupleBearer(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && header.AsSpan("Bearer ".Length).Count('.') == 4;
    }
}

/// <summary>
/// Adds <c>juple_reason</c> to a refused refresh. "refresh_conflict": this token was already used by another request and the session
/// is alive - re-read the stored token and retry once if it changed. "session_ended": anything else the server refuses (revoked,
/// expired, past the absolute end, unknown): sign in again. A client signs out on nothing else.
/// </summary>
public sealed class RefreshFailureReason : IOpenIddictServerHandler<ApplyTokenResponseContext>
{
    public const string ConflictItem = "juple.refresh.already-used";
    public const string Parameter = "juple_reason";
    public const string Conflict = "refresh_conflict";
    public const string Ended = "session_ended";

    public ValueTask HandleAsync(ApplyTokenResponseContext context)
    {
        if (context.Response.Error == Errors.InvalidGrant && context.Request?.IsRefreshTokenGrantType() == true)
        {
            context.Response[Parameter] =
                context.Transaction.GetHttpRequest()?.HttpContext.Items.ContainsKey(ConflictItem) == true ? Conflict : Ended;
        }

        return default;
    }
}

/// <summary>Keeps the three public clients in step with configuration (idempotent; any replica may do it).</summary>
public sealed class JupleClientRegistration(
    IServiceScopeFactory scopes, JupleAuthOptions options, ILogger<JupleClientRegistration> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await RegisterAsync(JupleTokens.WebClient, options.WebRedirectUris, [], cancellationToken);
        await RegisterAsync(JupleTokens.AndroidClient, options.AndroidRedirectUris, [JupleTokens.ShareSessionGrant], cancellationToken);
        await RegisterAsync(
            JupleTokens.IosClient, options.IosRedirectUris, [JupleTokens.AppleNativeGrant, JupleTokens.ShareSessionGrant], cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task RegisterAsync(string clientId, IEnumerable<string> redirectUris, string[] extraGrants, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var clients = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var descriptor = new OpenIddictApplicationDescriptor { ClientId = clientId, ClientType = ClientTypes.Public };
        descriptor.RedirectUris.UnionWith(redirectUris.Select(uri => new Uri(uri)));
        descriptor.Permissions.UnionWith(
        [
            Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.ResponseTypes.Code,
            Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
            Permissions.Prefixes.Scope + JupleTokens.ApiScope,
        ]);
        descriptor.Permissions.UnionWith(extraGrants.Select(grant => Permissions.Prefixes.GrantType + grant));
        try
        {
            if (await clients.FindByClientIdAsync(clientId, cancellationToken) is { } existing)
            {
                await clients.UpdateAsync(existing, descriptor, cancellationToken);
            }
            else
            {
                await clients.CreateAsync(descriptor, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is OpenIddictExceptions.ConcurrencyException
            or Microsoft.EntityFrameworkCore.DbUpdateException or OpenIddictExceptions.ValidationException)
        {
            // Another replica registering the same client at the same moment.
            if (await clients.FindByClientIdAsync(clientId, cancellationToken) is null)
            {
                throw;
            }

            logger.LogInformation("auth.client.registration.raced Client={Client}", clientId);
        }
    }
}

/// <summary>The sign-in endpoints do not exist while Juple sign-in is off.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequiresJupleSignInAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (context.HttpContext.RequestServices.GetService<JupleAuthOptions>() is not { Enabled: true })
        {
            context.Result = new NotFoundResult();
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
