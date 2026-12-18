using System.Text.RegularExpressions;
using Juple.Application.Images;

namespace Juple.Application.Admin;

/// <summary>Where one saved link sits. A Collection of another member is never named: only that the link is in one.</summary>
public sealed record AdminLinkCollection(long? CollectionId, string? Name, bool OwnedByMember);

/// <summary>
/// One saved link as the Owner sees it. <see cref="Url"/> is masked (credentials and secret-looking parts replaced); the raw address is only
/// ever returned by the audited reveal. <see cref="UpdatedAtUtc"/> is always null: Juple does not record when a link was edited, and the
/// Admin never guesses one. <see cref="ThumbnailUrl"/> is a short-lived read URL of the member's OWN uploaded photo; an automatic preview
/// address found on the web is never loaded by the Admin (<see cref="HasExternalPreview"/> only says one is stored).
/// </summary>
public sealed record AdminUserLinkItem(
    long Id,
    string? Title,
    string Url,
    bool UrlMasked,
    string Domain,
    DateTimeOffset SavedAtUtc,
    DateTimeOffset? UpdatedAtUtc,
    bool InTrash,
    DateTimeOffset? TrashedAtUtc,
    IReadOnlyList<AdminLinkCollection> Collections,
    string? ThumbnailUrl,
    bool HasExternalPreview,
    string? Memo);

public sealed record AdminUserLinkCounts(int Total, int Active, int Trash);

public sealed record AdminUserLinksPage(
    long UserId,
    string JupleId,
    string? DisplayName,
    AdminUserLinkCounts Counts,
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<AdminUserLinkItem> Items);

public enum AdminLinkStatus { All, Active, Trash }

public enum AdminLinkSearchField { All, Title, Url, Site }

public enum AdminLinkSort { SavedDesc, SavedAsc }

public sealed record AdminUserLinkQuery(
    long UserId, string? Search, AdminLinkSearchField SearchField, AdminLinkStatus Status, AdminLinkSort Sort, int Page, int PageSize);

/// <summary>A row read from SQL with the stored address; the service masks it before anything leaves the Application layer.</summary>
public sealed record AdminUserLinkRow(
    long Id,
    string? Title,
    string Url,
    DateTimeOffset SavedAtUtc,
    DateTimeOffset? DeletedAtUtc,
    string? Memo,
    bool HasExternalPreview,
    ItemRepresentativeImageRef? Image,
    IReadOnlyList<AdminLinkCollection> Collections);

public sealed record AdminUserLinkRows(
    long UserId, string JupleId, string? DisplayName, AdminUserLinkCounts Counts, int Total, IReadOnlyList<AdminUserLinkRow> Items);

/// <summary>Read-only. Every query is scoped by the member's id inside SQL; nothing is written and no external address is contacted.</summary>
public interface IAdminUserLinkStore
{
    /// <summary>Null when the account does not exist (deleted accounts included).</summary>
    Task<AdminUserLinkRows?> ListAsync(AdminUserLinkQuery query, CancellationToken cancellationToken = default);

    /// <summary>Null when the account does not exist or the link is not that member's.</summary>
    Task<AdminUserLinkRow?> GetAsync(long userId, long linkId, CancellationToken cancellationToken = default);
}

/// <summary>Validation, masking and thumbnails for the Admin Web's saved-link screens.</summary>
public sealed class AdminUserLinkService(IAdminUserLinkStore store, IItemImageStorage images)
{
    public static readonly IReadOnlyList<int> PageSizes = [20, 50, 100];

    public const int MaxSearchLength = 100;
    public const int MaxPage = 10_000;

    public async Task<AdminUserLinksPage> ListAsync(
        long userId, string? search, string? searchField, string? status, string? sort, int? page, int? pageSize, CancellationToken cancellationToken = default)
    {
        var field = searchField switch
        {
            null or "" or "all" => AdminLinkSearchField.All,
            "title" => AdminLinkSearchField.Title,
            "url" => AdminLinkSearchField.Url,
            "site" => AdminLinkSearchField.Site,
            _ => throw new InvalidAdminRequestException("searchField", "Use all, title, url or site."),
        };
        var state = status switch
        {
            null or "" or "all" => AdminLinkStatus.All,
            "active" => AdminLinkStatus.Active,
            "trash" => AdminLinkStatus.Trash,
            _ => throw new InvalidAdminRequestException("status", "Use all, active or trash."),
        };
        var order = sort switch
        {
            null or "" or "savedDesc" => AdminLinkSort.SavedDesc,
            "savedAsc" => AdminLinkSort.SavedAsc,
            _ => throw new InvalidAdminRequestException("sort", "Use savedDesc or savedAsc."),
        };
        var text = search?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            text = null;
        }
        else if (text.Length > MaxSearchLength)
        {
            throw new InvalidAdminRequestException("search", $"Search at most {MaxSearchLength} characters.");
        }

        var resolvedPage = page is null or < 1 ? 1 : page.Value;
        if (resolvedPage > MaxPage)
        {
            throw new InvalidAdminRequestException("page", $"page must be at most {MaxPage}.");
        }

        var size = pageSize ?? PageSizes[0];
        if (!PageSizes.Contains(size))
        {
            throw new InvalidAdminRequestException("pageSize", "Use 20, 50 or 100.");
        }

        var rows = await store.ListAsync(new AdminUserLinkQuery(userId, text, field, state, order, resolvedPage, size), cancellationToken)
            ?? throw new AdminUserNotFoundException();
        var items = new List<AdminUserLinkItem>(rows.Items.Count);
        foreach (var row in rows.Items)
        {
            // List rows carry no memo: the words a member wrote are read one link at a time (and audited as such).
            items.Add(await ToItemAsync(rows.UserId, row, includeMemo: false, reveal: false, cancellationToken));
        }

        return new AdminUserLinksPage(rows.UserId, rows.JupleId, rows.DisplayName, rows.Counts, rows.Total, resolvedPage, size, items);
    }

    public async Task<AdminUserLinkItem> GetAsync(long userId, long linkId, bool reveal, CancellationToken cancellationToken = default)
    {
        var row = await store.GetAsync(userId, linkId, cancellationToken) ?? throw new AdminUserNotFoundException();
        return await ToItemAsync(userId, row, includeMemo: true, reveal, cancellationToken);
    }

    private async Task<AdminUserLinkItem> ToItemAsync(long userId, AdminUserLinkRow row, bool includeMemo, bool reveal, CancellationToken cancellationToken)
    {
        string? thumbnail = null;
        if (row.Image is { } image)
        {
            // The same signed, short-lived, per-owner read URL the apps use; null (never an exception) when it cannot be made.
            var uri = await images.CreateThumbnailReadUrlAsync(userId, image.BlobName, cancellationToken)
                ?? await images.CreateReadUrlAsync(userId, image.BlobName, cancellationToken);
            thumbnail = uri?.ToString();
        }

        var masked = UrlMasking.Mask(row.Url);
        return new AdminUserLinkItem(
            row.Id,
            row.Title,
            reveal ? row.Url : masked.Value,
            !reveal && masked.Changed,
            UrlMasking.Domain(row.Url),
            row.SavedAtUtc,
            null,
            row.DeletedAtUtc is not null,
            row.DeletedAtUtc,
            row.Collections,
            thumbnail,
            row.HasExternalPreview,
            includeMemo ? (reveal || row.Memo is null ? row.Memo : UrlMasking.MaskInText(row.Memo)) : null);
    }
}

/// <summary>
/// Masks what a stored address may carry besides where it points: credentials before the host, the value of query/fragment parameters that
/// look like secrets, and opaque token-like path segments. Pure text work - nothing is fetched and no address is resolved.
/// </summary>
public static partial class UrlMasking
{
    public const string Placeholder = "•••";

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "access_token", "id_token", "refresh_token", "auth", "authorization", "bearer", "key", "api_key", "apikey", "secret",
        "client_secret", "password", "passwd", "pwd", "pass", "sig", "signature", "sign", "code", "session", "sessionid", "sid", "jwt",
        "otp", "ticket", "credential", "credentials", "x-amz-signature", "x-amz-credential", "x-amz-security-token", "x-goog-signature",
        "x-goog-credential", "sas", "se", "sp", "sv", "sr", "skoid", "sktid", "private_token", "oauth_token", "oauth_signature", "hash",
        "auth_token", "authtoken", "accesskey", "access_key", "secret_key", "magic", "reset", "invite",
    };

    public readonly record struct Masked(string Value, bool Changed);

    /// <summary>The address with credentials, sensitive parameter values and token-like path segments replaced. Not an address: returned as is.</summary>
    public static Masked Mask(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return new Masked(url, false);
        }

        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return new Masked(url, false);
        }

        var rest = url[(schemeEnd + 3)..];
        var fragmentAt = rest.IndexOf('#');
        var fragment = fragmentAt >= 0 ? rest[(fragmentAt + 1)..] : null;
        var beforeFragment = fragmentAt >= 0 ? rest[..fragmentAt] : rest;
        var queryAt = beforeFragment.IndexOf('?');
        var query = queryAt >= 0 ? beforeFragment[(queryAt + 1)..] : null;
        var authorityAndPath = queryAt >= 0 ? beforeFragment[..queryAt] : beforeFragment;
        var slash = authorityAndPath.IndexOf('/');
        var authority = slash >= 0 ? authorityAndPath[..slash] : authorityAndPath;
        var path = slash >= 0 ? authorityAndPath[slash..] : string.Empty;
        var changed = false;

        var at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            authority = Placeholder + "@" + authority[(at + 1)..];
            changed = true;
        }

        if (path.Length > 0)
        {
            var segments = path.Split('/');
            for (var index = 0; index < segments.Length; index++)
            {
                if (TokenLikeSegment().IsMatch(segments[index]))
                {
                    segments[index] = Placeholder;
                    changed = true;
                }
            }

            path = string.Join('/', segments);
        }

        var result = url[..(schemeEnd + 3)] + authority + path;
        if (query is not null)
        {
            result += "?" + MaskPairs(query, ref changed);
        }

        if (fragment is not null)
        {
            result += "#" + (fragment.Contains('=') ? MaskPairs(fragment, ref changed) : fragment);
        }

        return new Masked(result, changed);
    }

    /// <summary>Masks every address inside free text (a member's memo); the words around it stay.</summary>
    public static string MaskInText(string text) =>
        EmbeddedAddress().Replace(text, match => Mask(match.Value).Value);

    /// <summary>The host of the stored address (lower case, no port or credentials); empty when it is not an address.</summary>
    public static string Domain(string url)
    {
        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return string.Empty;
        }

        var authority = url[(schemeEnd + 3)..];
        var end = authority.IndexOfAny(['/', '?', '#']);
        if (end >= 0)
        {
            authority = authority[..end];
        }

        authority = authority[(authority.LastIndexOf('@') + 1)..];
        var colon = authority.LastIndexOf(':');
        if (colon > 0 && !authority.EndsWith(']'))
        {
            authority = authority[..colon];
        }

        return authority.ToLowerInvariant();
    }

    private static string MaskPairs(string pairs, ref bool changed)
    {
        var parts = pairs.Split('&');
        for (var index = 0; index < parts.Length; index++)
        {
            var equals = parts[index].IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            var key = parts[index][..equals];
            var value = parts[index][(equals + 1)..];
            if (value.Length > 0 && (SensitiveKeys.Contains(Uri.UnescapeDataString(key)) || TokenLikeValue().IsMatch(value)))
            {
                parts[index] = key + "=" + Placeholder;
                changed = true;
            }
        }

        return string.Join('&', parts);
    }

    // 40+ characters of base64url / hex with no word-like structure: a bearer value, a signature or a one-time link, never a readable slug.
    [GeneratedRegex("^[A-Za-z0-9_\\-]{40,}$")]
    private static partial Regex TokenLikeSegment();

    [GeneratedRegex("^[A-Za-z0-9_\\-.~+/=%]{40,}$")]
    private static partial Regex TokenLikeValue();

    [GeneratedRegex("https?://[^\\s<>\"']+", RegexOptions.IgnoreCase)]
    private static partial Regex EmbeddedAddress();
}
