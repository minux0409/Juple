using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Juple.Application.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Juple.Api.Authentication;

/// <summary>
/// Request limits of the sign-in endpoints. Before anything is validated: per client address and endpoint group (this also covers
/// requests OpenIddict refuses on its own). After the caller is known: per session or account. Counters are per replica and in
/// memory, so N replicas allow up to N times as much - these stop floods and guessing loops; they are not an exact quota.
/// </summary>
public sealed class JupleSignInThrottle : IDisposable
{
    private readonly JupleAuthOptions _options;
    private readonly PartitionedRateLimiter<(string Group, string Key)> _limiter;

    public JupleSignInThrottle(JupleAuthOptions options)
    {
        _options = options;
        _limiter = PartitionedRateLimiter.Create<(string Group, string Key), (string, string)>(resource =>
            RateLimitPartition.GetFixedWindowLimiter(resource, key =>
            {
                var limits = options.RateLimits;
                var (permits, window) = key.Item1 switch
                {
                    "authorize" => (limits.AuthorizePerAddressPerMinute, TimeSpan.FromMinutes(1)),
                    "callback" => (limits.CallbackPerAddressPerMinute, TimeSpan.FromMinutes(1)),
                    "nonce" => (limits.NoncePerAddressPerMinute, TimeSpan.FromMinutes(1)),
                    "token" => (limits.TokenPerAddressPerMinute, TimeSpan.FromMinutes(1)),
                    "notification" => (limits.NotificationPerAddressPerMinute, TimeSpan.FromMinutes(1)),
                    "refresh" => (limits.RefreshPerSessionPerMinute, TimeSpan.FromMinutes(1)),
                    "share" => (limits.SharePerSessionPer10Minutes, TimeSpan.FromMinutes(10)),
                    _ => (limits.ReauthenticationPerAccountPer10Minutes, TimeSpan.FromMinutes(10)),
                };
                return new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 };
            }));
    }

    /// <returns>Null when allowed; otherwise how long to wait.</returns>
    public TimeSpan? Refuse(string group, string key)
    {
        using var lease = _limiter.AttemptAcquire((group, key));
        return lease.IsAcquired ? null : lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : TimeSpan.FromMinutes(1);
    }

    public static string? GroupOf(PathString path) => path.Value?.ToLowerInvariant() switch
    {
        "/connect/authorize" => "authorize",
        "/connect/token" => "token",
        "/api/v1/auth/google/callback" or "/api/v1/auth/apple/callback" => "callback",
        "/api/v1/auth/apple/nonce" => "nonce",
        "/api/v1/auth/apple/notifications" => "notification",
        _ => null,
    };

    /// <summary>
    /// The caller's address. Behind the Container Apps ingress the socket is the ingress itself; the ingress APPENDS the address it
    /// saw to X-Forwarded-For, so only the right-most entry is trustworthy (anything left of it is whatever the caller sent).
    /// </summary>
    public string ClientAddress(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (_options.TrustForwardedClientIp
            && context.Request.Headers["X-Forwarded-For"].ToString().Split(',').LastOrDefault()?.Trim() is { Length: > 0 } last
            && IPEndPoint.TryParse(last, out var forwarded))
        {
            address = forwarded.Address;
        }

        if (address?.IsIPv4MappedToIPv6 == true)
        {
            address = address.MapToIPv4();
        }

        if (address?.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            Array.Clear(bytes, 8, 8); // one /64 is one caller
            address = new IPAddress(bytes);
        }

        return address?.ToString() ?? "unknown";
    }

    public static Task WriteRefusalAsync(HttpContext context, TimeSpan wait)
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        var problem = new ProblemDetails { Status = 429, Title = "Too many sign-in requests. Try again shortly." };
        problem.Extensions["code"] = "rateLimited";
        return context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
    }

    public void Dispose() => _limiter.Dispose();
}
