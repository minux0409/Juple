using System.Text.Json;
using Azure.Core;
using Juple.Application.Users.DeleteAccount;
using Juple.Infrastructure.Users.DeleteAccount;

namespace Juple.Infrastructure.Users.EntraBackfill;

public interface IEntraUserLister
{
    /// <summary>Every user of the configured tenant, all pages; any failure throws <see cref="EntraDirectoryException"/> (never a partial list).</summary>
    Task<EntraUserListing> ListAllAsync(CancellationToken cancellationToken = default);
}

public sealed record EntraUserListing(IReadOnlyList<EntraDirectoryUser> Users, int Unreadable, int Pages);

/// <summary>
/// One read-only bulk query to Microsoft Graph with the permission the API already holds for account deletion (no new app, no new permission).
/// The first page is requested by this code; a next-page link is followed only when it stays on graph.microsoft.com over https.
/// </summary>
public sealed class EntraGraphUserLister : IEntraUserLister
{
    private const string FirstPage = "https://graph.microsoft.com/v1.0/users?$select=id,mail,identities&$top=999";
    private const int MaxPages = 100;
    private static readonly string[] GraphScope = ["https://graph.microsoft.com/.default"];

    private readonly HttpClient _http;
    private readonly TokenCredential _credential;

    public EntraGraphUserLister(HttpClient http, EntraAccountDeletionOptions options, TokenCredential? credential = null)
    {
        _http = http;
        _credential = credential ?? EntraGraphIdentityDirectory.CreateFederatedCredential(options);
    }

    public async Task<EntraUserListing> ListAllAsync(CancellationToken cancellationToken = default)
    {
        var users = new List<EntraDirectoryUser>();
        var unreadable = 0;
        var pages = 0;
        var url = FirstPage;
        try
        {
            var token = await _credential.GetTokenAsync(new TokenRequestContext(GraphScope), cancellationToken);
            while (url is not null)
            {
                if (++pages > MaxPages)
                {
                    throw new EntraDirectoryException("too_many_pages");
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.Token);
                using var response = await _http.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    throw new EntraDirectoryException("http_" + (int)response.StatusCode);
                }

                using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                var (pageUsers, pageUnreadable, next) = EntraDirectoryUserParser.ParsePage(document);
                users.AddRange(pageUsers);
                unreadable += pageUnreadable;
                url = next is null ? null : RequireGraphUrl(next);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or Azure.Identity.AuthenticationFailedException or Azure.Identity.CredentialUnavailableException or TaskCanceledException)
        {
            throw new EntraDirectoryException(EntraGraphIdentityDirectory.SanitizedCodeOf(exception));
        }

        return new EntraUserListing(users, unreadable, pages);
    }

    private static string RequireGraphUrl(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "graph.microsoft.com"
            ? link
            : throw new EntraDirectoryException("next_link_not_graph");
}
