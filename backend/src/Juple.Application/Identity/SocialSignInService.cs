using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Juple.Application.Billing;
using Juple.Domain.Billing;
using Juple.Domain.Identity;

namespace Juple.Application.Identity;

public sealed record BrowserSignInStart(Uri ProviderUri, long FlowId, string Binder);

/// <summary>Where the browser goes next: back to the app's own authorization request, with a one-time ticket.</summary>
/// <summary>PilotRefusedKey: a Pilot-mode refusal - nothing to resume; the key is shown to the person.</summary>
public sealed record BrowserSignInCallback(string AuthorizeQuery, string Ticket, string? PilotRefusedKey = null);

/// <summary>Exactly one of Account and Failure is set. ReplacesSessionId: the session a re-authentication supersedes.</summary>
public sealed record SignInOutcome(
    SocialAccount? Account, string? Failure, long? ReplacesSessionId, SensitiveAction? Purpose = null, string? PilotRefusedKey = null);

public static class SignInFailures
{
    public const string AccessDenied = "access_denied";
    public const string ProviderError = "provider_error";
    public const string AccountMismatch = "account_mismatch";
    public const string ExpiredRequest = "expired_request";
    public const string ReauthenticationExpired = "reauthentication_expired";
}

/// <summary>
/// Sign-in with Google or Apple. The identity is (provider, subject) from a verified provider token; an email never finds, links or
/// merges an account and never carries a trial or a membership.
/// </summary>
public sealed class SocialSignInService(
    IExternalProviderClient providers,
    IAuthFlowStore flows,
    ISocialAccountStore accounts,
    IProviderTokenProtector tokenProtector,
    ITrialIdentityHasher trialHasher,
    BillingOptions billingOptions,
    JupleSignInPilot pilot,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan BrowserLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ShortLifetime = TimeSpan.FromMinutes(5);

    public async Task<BrowserSignInStart> StartBrowserAsync(
        IdentityProvider provider, string authorizeQuery, string? reauthenticationTicket, Uri callbackUri, CancellationToken cancellationToken = default)
    {
        if (authorizeQuery.Length > AuthFlow.AuthorizeQueryMaxLength)
        {
            throw new ExternalSignInException("request_too_long");
        }

        var reauthentication = await ConsumeReauthenticationAsync(reauthenticationTicket, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var state = NewSecret();
        var binder = NewSecret();
        var nonce = NewSecret();
        var providerUri = await providers.BuildAuthorizationUriAsync(provider, state, nonce, callbackUri, cancellationToken);
        var flow = await flows.CreateAsync(
            new AuthFlow(AuthFlowKind.Browser, HashOf(state), now, now + BrowserLifetime)
            {
                Provider = provider,
                BinderHash = HashOf(binder),
                Nonce = nonce,
                AuthorizeQuery = authorizeQuery,
                UserId = reauthentication?.UserId,
                SessionId = reauthentication?.SessionId,
                Purpose = reauthentication?.Purpose,
            },
            cancellationToken);
        return new BrowserSignInStart(providerUri, flow.Id, binder);
    }

    /// <summary>Handles the provider's redirect. Null = nothing to resume (unknown, expired, replayed or foreign state).</summary>
    public async Task<BrowserSignInCallback?> CompleteBrowserAsync(
        IdentityProvider provider, string? state, string? code, string? providerError, Func<long, string?> readBinder, Uri callbackUri,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(state))
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var flow = await flows.FindByKeyAsync(AuthFlowKind.Browser, HashOf(state), now, cancellationToken);
        if (flow is null || flow.Provider != provider || !BinderMatches(flow, readBinder(flow.Id))
            || !await flows.TryConsumeAsync(flow.Id, now, cancellationToken))
        {
            return null;
        }

        long? userId = null;
        string? failure = null;
        if (!string.IsNullOrEmpty(providerError) || string.IsNullOrEmpty(code))
        {
            failure = SignInFailures.AccessDenied;
        }
        else
        {
            try
            {
                var authentication = await providers.RedeemCodeAsync(provider, code, callbackUri, flow.Nonce!, cancellationToken);
                var query = ParseQuery(flow.AuthorizeQuery!);
                var account = await SignInAsync(
                    authentication, flow.UserId, query.GetValueOrDefault("ui_locales"), query.GetValueOrDefault("juple_tz"), cancellationToken);
                if (account is null)
                {
                    failure = SignInFailures.AccountMismatch;
                }
                else
                {
                    userId = account.UserId;
                }
            }
            catch (PilotAccountRefusedException refused)
            {
                return new BrowserSignInCallback(flow.AuthorizeQuery!, string.Empty, refused.PilotKey);
            }
            catch (ExternalSignInException)
            {
                failure = SignInFailures.ProviderError;
            }
        }

        var ticket = NewSecret();
        await flows.SetResultAsync(flow.Id, HashOf(ticket), userId, failure, cancellationToken);
        return new BrowserSignInCallback(flow.AuthorizeQuery!, ticket);
    }

    /// <summary>The resumed authorization request: one ticket, one use, same browser, same request.</summary>
    public async Task<SignInOutcome> RedeemTicketAsync(
        string ticket, Func<long, string?> readBinder, string authorizeQuery, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var flow = await flows.FindByTicketAsync(HashOf(ticket), now, cancellationToken);
        if (flow is null || !BinderMatches(flow, readBinder(flow.Id))
            || !string.Equals(flow.AuthorizeQuery, authorizeQuery, StringComparison.Ordinal)
            || !await flows.TryConsumeTicketAsync(flow.Id, now, cancellationToken))
        {
            return new SignInOutcome(null, SignInFailures.ExpiredRequest, null);
        }

        if (flow.ResultUserId is not { } userId)
        {
            return new SignInOutcome(null, flow.Failure ?? SignInFailures.ProviderError, null);
        }

        var account = await accounts.FindByUserIdAsync(userId, cancellationToken);
        return account is null
            ? new SignInOutcome(null, SignInFailures.ExpiredRequest, null)
            : new SignInOutcome(account, null, flow.SessionId, flow.Purpose);
    }

    public async Task<(string Nonce, DateTimeOffset ExpiresAtUtc)> CreateAppleNonceAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var nonce = NewSecret();
        await flows.CreateAsync(new AuthFlow(AuthFlowKind.AppleNonce, HashOf(nonce), now, now + ShortLifetime), cancellationToken);
        return (nonce, now + ShortLifetime);
    }

    public async Task<SignInOutcome> SignInWithAppleNativeAsync(
        string? identityToken, string? authorizationCode, string? nonce, string? reauthenticationTicket,
        string? preferredLocale, string? timeZoneId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(identityToken) || string.IsNullOrEmpty(authorizationCode) || string.IsNullOrEmpty(nonce))
        {
            return new SignInOutcome(null, SignInFailures.ProviderError, null);
        }

        var now = timeProvider.GetUtcNow();
        var issued = await flows.FindByKeyAsync(AuthFlowKind.AppleNonce, HashOf(nonce), now, cancellationToken);
        if (issued is null || !await flows.TryConsumeAsync(issued.Id, now, cancellationToken))
        {
            return new SignInOutcome(null, SignInFailures.ExpiredRequest, null);
        }

        try
        {
            var reauthentication = await ConsumeReauthenticationAsync(reauthenticationTicket, cancellationToken);
            var authentication = await providers.RedeemAppleNativeAsync(identityToken, authorizationCode, nonce, cancellationToken);
            var account = await SignInAsync(authentication, reauthentication?.UserId, preferredLocale, timeZoneId, cancellationToken);
            return account is null
                ? new SignInOutcome(null, SignInFailures.AccountMismatch, null)
                : new SignInOutcome(account, null, reauthentication?.SessionId, reauthentication?.Purpose);
        }
        catch (PilotAccountRefusedException refused)
        {
            return new SignInOutcome(null, JupleSignInPilot.RefusedCode, null, PilotRefusedKey: refused.PilotKey);
        }
        catch (ExternalSignInException exception)
        {
            return new SignInOutcome(
                null,
                exception.Code == SignInFailures.ReauthenticationExpired ? SignInFailures.ReauthenticationExpired : SignInFailures.ProviderError,
                null);
        }
    }

    /// <summary>The one-time proof a completed re-authentication carries into the action it was made for.</summary>
    public async Task<string> CreateActionProofAsync(long userId, SensitiveAction purpose, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var proof = NewSecret();
        await flows.CreateAsync(
            new AuthFlow(AuthFlowKind.ActionProof, HashOf(proof), now, now + ShortLifetime) { UserId = userId, Purpose = purpose },
            cancellationToken);
        return proof;
    }

    public async Task<string> CreateReauthenticationTicketAsync(long userId, long sessionId, SensitiveAction purpose, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var ticket = NewSecret();
        await flows.CreateAsync(
            new AuthFlow(AuthFlowKind.Reauthentication, HashOf(ticket), now, now + ShortLifetime) { UserId = userId, SessionId = sessionId, Purpose = purpose },
            cancellationToken);
        return ticket;
    }

    private async Task<AuthFlow?> ConsumeReauthenticationAsync(string? ticket, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ticket))
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var flow = await flows.FindByKeyAsync(AuthFlowKind.Reauthentication, HashOf(ticket), now, cancellationToken);
        return flow is not null && await flows.TryConsumeAsync(flow.Id, now, cancellationToken)
            ? flow
            // Fail closed: a dead ticket must not quietly become an ordinary sign-in (possibly into another account).
            : throw new ExternalSignInException(SignInFailures.ReauthenticationExpired);
    }

    /// <returns>Null when a re-authentication came back as a different account (nothing is created then).</returns>
    private async Task<SocialAccount?> SignInAsync(
        ProviderAuthentication authentication, long? expectedUserId, string? preferredLocale, string? timeZoneId, CancellationToken cancellationToken)
    {
        // Before anything is written: no account, trial, identity or provider token exists for a refused Pilot sign-in.
        if (!pilot.Allows(authentication.Provider, authentication.Subject))
        {
            throw new PilotAccountRefusedException(JupleSignInPilot.KeyOf(authentication.Provider, authentication.Subject));
        }

        if (expectedUserId is { } expected)
        {
            var existing = await accounts.FindAsync(authentication.Provider, authentication.Subject, cancellationToken);
            if (existing?.UserId != expected)
            {
                return null;
            }
        }

        var now = timeProvider.GetUtcNow();
        var trial = billingOptions.ProgramEnabled;
        return await accounts.SignInAsync(
            new SocialSignInData(
                authentication.Provider,
                authentication.Subject,
                NormalizeEmail(authentication.Email),
                NormalizeLocale(preferredLocale),
                NormalizeTimeZone(timeZoneId),
                now,
                trial ? trialHasher.HashSocial(authentication.Provider, authentication.Subject) : null,
                trial ? TrialPolicy.WindowFor(now, billingOptions.ProgramStartAtUtc
                    ?? throw new InvalidOperationException("Billing:ProgramStartAtUtc is required while the program is enabled.")) : null,
                authentication.ClientId,
                authentication.RefreshToken is { Length: > 0 } token ? tokenProtector.Seal(token) : null),
            cancellationToken);
    }

    private static string? NormalizeEmail(string? email)
    {
        var trimmed = email?.Trim();
        return trimmed is { Length: > 0 and <= SocialIdentity.EmailMaxLength } && trimmed.Contains('@') ? trimmed : null;
    }

    /// <summary>A first value only - the app's bootstrap keeps the time zone in step afterwards.</summary>
    private static string NormalizeLocale(string? locale)
    {
        var first = locale?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (first is null || first.Length > 35)
        {
            return "en";
        }

        try
        {
            return CultureInfo.GetCultureInfo(first, predefinedOnly: true).Name is { Length: > 0 } name ? name : "en";
        }
        catch (CultureNotFoundException)
        {
            return "en";
        }
    }

    private static string NormalizeTimeZone(string? timeZoneId) =>
        timeZoneId is { Length: > 0 and <= 100 } && TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZoneId, out _) ? timeZoneId : "UTC";

    private static bool BinderMatches(AuthFlow flow, string? binder) =>
        flow.BinderHash is { } expected && binder is { Length: > 0 } && CryptographicOperations.FixedTimeEquals(expected, HashOf(binder));

    private static Dictionary<string, string> ParseQuery(string query) =>
        query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .GroupBy(parts => Uri.UnescapeDataString(parts[0]))
            .ToDictionary(group => group.Key, group => Uri.UnescapeDataString(group.First()[1].Replace('+', ' ')));

    private static string NewSecret() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] HashOf(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
