using System.Text.Json;
using Juple.Application.Identity;
using Juple.Domain.Identity;
using Microsoft.IdentityModel.Tokens;

namespace Juple.Infrastructure.Identity;

/// <summary>
/// The signed payload Apple posts for server-to-server notifications: signature against Apple's published keys (the same cached
/// document as sign-in), issuer, audience (our App ID or Services ID), issue time, and expiry when present.
/// </summary>
public sealed class AppleNotificationReader(ExternalProviderClient providers, JupleAuthOptions options, TimeProvider timeProvider) : IAppleNotificationReader
{
    public const int MaxPayloadLength = 16 * 1024;

    /// <summary>Older than this is refused. Repeats inside it are stopped by the event id.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    private static readonly TimeSpan Skew = TimeSpan.FromMinutes(5);

    public async Task<AppleNotification> ReadAsync(string signedPayload, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(signedPayload) || signedPayload.Length > MaxPayloadLength)
        {
            throw new ExternalSignInException("notification_invalid");
        }

        var token = await providers.ValidateAppleSignedAsync(signedPayload, [options.Apple.BundleId!, options.Apple.ServicesId!], cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (token.IssuedAt == DateTime.MinValue || token.IssuedAt > now + Skew || token.IssuedAt < now - MaxAge)
        {
            throw new ExternalSignInException("notification_stale");
        }

        if (token.Id is not { Length: > 0 and <= ProviderEvent.EventIdMaxLength } eventId)
        {
            throw new ExternalSignInException("notification_invalid");
        }

        // Apple has sent "events" both as a JSON object and as a string holding one, so it is read from the verified payload itself.
        try
        {
            using var payload = JsonDocument.Parse(Base64UrlEncoder.Decode(token.EncodedPayload));
            var events = payload.RootElement.GetProperty("events");
            using var parsed = events.ValueKind == JsonValueKind.String ? JsonDocument.Parse(events.GetString()!) : null;
            var body = parsed?.RootElement ?? events;
            var type = body.GetProperty("type").GetString();
            var subject = body.GetProperty("sub").GetString();
            if (type is not { Length: > 0 and <= ProviderEvent.TypeMaxLength }
                || subject is not { Length: > 0 and <= SocialIdentity.SubjectMaxLength })
            {
                throw new ExternalSignInException("notification_invalid");
            }

            var time = body.GetProperty("event_time").GetInt64();
            // Seconds in Apple's documentation, milliseconds in observed payloads.
            var eventAtUtc = time > 100_000_000_000
                ? DateTimeOffset.FromUnixTimeMilliseconds(time)
                : DateTimeOffset.FromUnixTimeSeconds(time);
            return new AppleNotification(eventId, type, subject, eventAtUtc);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException
            or FormatException or ArgumentOutOfRangeException)
        {
            throw new ExternalSignInException("notification_invalid");
        }
    }
}
