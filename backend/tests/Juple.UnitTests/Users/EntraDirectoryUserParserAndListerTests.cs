using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Identity;
using Juple.Infrastructure.Users.EntraBackfill;

namespace Juple.UnitTests.Users;

/// <summary>What Microsoft Graph's answer may and may not turn into: provider only from what the directory states, never from an address.</summary>
public sealed class EntraDirectoryUserParserAndListerTests
{
    private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static EntraDirectoryUser? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return EntraDirectoryUserParser.ParseUser(document.RootElement);
    }

    [Fact]
    public void AnEmailAccount_IsEmail_WithItsSignInAddress()
    {
        var user = Parse($$"""{"id":"{{A}}","mail":null,"identities":[{"signInType":"emailAddress","issuer":"juple.onmicrosoft.com","issuerAssignedId":"Kim@Example.com"},{"signInType":"userPrincipalName","issuer":"juple.onmicrosoft.com","issuerAssignedId":"x@juple.onmicrosoft.com"}]}""");
        Assert.Equal(new EntraDirectoryUser(A, "Kim@Example.com", EntraSignInProvider.Email), user);
    }

    [Fact]
    public void GoogleAndAppleFederation_AreKnownOnlyByTheirIssuer_AndTakeTheirAddressFromMail()
    {
        var google = Parse($$"""{"id":"{{A}}","mail":"g@gmail.com","identities":[{"signInType":"federated","issuer":"google.com","issuerAssignedId":"1234567890"}]}""");
        var apple = Parse($$"""{"id":"{{B}}","mail":"relay@privaterelay.appleid.com","identities":[{"signInType":"federated","issuer":"https://appleid.apple.com<9cc10dba>","issuerAssignedId":"000.abc"}]}""");
        Assert.Equal(new EntraDirectoryUser(A, "g@gmail.com", EntraSignInProvider.Google), google);
        Assert.Equal(new EntraDirectoryUser(B, "relay@privaterelay.appleid.com", EntraSignInProvider.Apple), apple);
    }

    [Theory]
    [InlineData("""[{"signInType":"federated","issuer":"facebook.com","issuerAssignedId":"1"}]""")]
    [InlineData("""[{"signInType":"emailAddress","issuer":"t","issuerAssignedId":"a@b.c"},{"signInType":"federated","issuer":"google.com","issuerAssignedId":"1"}]""")]
    [InlineData("""[{"signInType":"userPrincipalName","issuer":"t","issuerAssignedId":"x@t"}]""")]
    [InlineData("[]")]
    public void AnUnknownOrConflictingAnswer_IsNotConfirmed_NeverGuessed(string identities)
    {
        // an address that LOOKS like gmail / apple must change nothing
        var user = Parse($$"""{"id":"{{A}}","mail":"someone@gmail.com","identities":{{identities}}}""");
        Assert.NotNull(user);
        Assert.Null(user.Provider);
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("has space@x.com")]
    [InlineData("")]
    public void AnUnusableAddress_IsDropped(string mail)
    {
        Assert.Null(Parse($$"""{"id":"{{A}}","mail":"{{mail}}","identities":[]}""")!.Email);
    }

    [Fact]
    public void AnEntryWithoutAUsableId_IsUnreadable_AndCountedNotGuessed()
    {
        using var page = JsonDocument.Parse($$"""{"value":[{"id":"{{A}}","identities":[]},{"id":"nope"},{"mail":"x@y.z"},{"id":"00000000-0000-0000-0000-000000000000"}],"@odata.nextLink":"https://graph.microsoft.com/v1.0/users?$skiptoken=1"}""");
        var (users, unreadable, next) = EntraDirectoryUserParser.ParsePage(page);
        Assert.Single(users);
        Assert.Equal(3, unreadable);
        Assert.Equal("https://graph.microsoft.com/v1.0/users?$skiptoken=1", next);
    }

    // ---------------------------------------------------------------- lister

    private sealed class Credential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => new("t", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => new(GetToken(requestContext, cancellationToken));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static EntraGraphUserLister Lister(Handler handler) => new(new HttpClient(handler), new EntraAccountDeletionOptions { Enabled = true, TenantId = Guid.NewGuid() }, new Credential());

    [Fact]
    public async Task AllPagesAreFollowed_AndMerged()
    {
        var handler = new Handler(request => request.RequestUri!.Query.Contains("skiptoken", StringComparison.Ordinal)
            ? Json($$"""{"value":[{"id":"{{B}}","identities":[]}]}""")
            : Json($$"""{"value":[{"id":"{{A}}","identities":[]}],"@odata.nextLink":"https://graph.microsoft.com/v1.0/users?$skiptoken=2"}"""));

        var listing = await Lister(handler).ListAllAsync();

        Assert.Equal([A, B], listing.Users.Select(user => user.ObjectId).ToArray());
        Assert.Equal(2, listing.Pages);
        Assert.Equal(2, handler.Urls.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "http_403")]
    [InlineData(HttpStatusCode.TooManyRequests, "http_429")]
    [InlineData(HttpStatusCode.InternalServerError, "http_500")]
    public async Task AFailedPage_FailsTheWholeListing_NoPartialResult(HttpStatusCode status, string code)
    {
        var first = true;
        var handler = new Handler(_ =>
        {
            if (first)
            {
                first = false;
                return Json($$"""{"value":[{"id":"{{A}}","identities":[]}],"@odata.nextLink":"https://graph.microsoft.com/v1.0/users?$skiptoken=2"}""");
            }

            return Json("{}", status);
        });

        var exception = await Assert.ThrowsAsync<EntraDirectoryException>(() => Lister(handler).ListAllAsync());
        Assert.Equal(code, exception.Code);
    }

    [Theory]
    [InlineData("https://evil.example/v1.0/users?$skiptoken=2")]
    [InlineData("http://graph.microsoft.com/v1.0/users?$skiptoken=2")]
    public async Task ANextLinkOutsideGraph_IsNeverFollowed(string link)
    {
        var handler = new Handler(_ => Json($$"""{"value":[],"@odata.nextLink":"{{link}}"}"""));
        var exception = await Assert.ThrowsAsync<EntraDirectoryException>(() => Lister(handler).ListAllAsync());
        Assert.Equal("next_link_not_graph", exception.Code);
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task AMalformedAnswer_IsAFailure_NotAnEmptyDirectory()
    {
        var exception = await Assert.ThrowsAsync<EntraDirectoryException>(() => Lister(new Handler(_ => Json("<html>"))).ListAllAsync());
        Assert.StartsWith("Json", exception.Code, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- the stored values

    [Fact]
    public void RecordingDirectoryInfo_NeverErasesAStoredValue_AndReportsNoChangeOnARepeat()
    {
        var identity = new ExternalIdentity(1, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
        Assert.True(identity.RecordDirectoryInfo("a@b.c", EntraSignInProvider.Google));
        Assert.False(identity.RecordDirectoryInfo("a@b.c", EntraSignInProvider.Google));
        Assert.False(identity.RecordDirectoryInfo(null, null));
        Assert.Equal(("a@b.c", EntraSignInProvider.Google), (identity.Email, identity.SignInProvider));
        Assert.True(identity.RecordDirectoryInfo("new@b.c", null));
        Assert.Equal(("new@b.c", EntraSignInProvider.Google), (identity.Email, identity.SignInProvider));
        Assert.False(identity.RecordDirectoryInfo(new string('a', ExternalIdentity.EmailMaxLength) + "@x.c", null));
    }
}
