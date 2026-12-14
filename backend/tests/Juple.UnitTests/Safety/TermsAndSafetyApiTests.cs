using System.Reflection;
using Juple.Api.Safety;
using Juple.Application.Identity;
using Juple.Application.Safety;
using Juple.Application.Users.CurrentUser;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;

namespace Juple.UnitTests.Safety;

/// <summary>The server-side Terms gate (every authenticated endpoint except the pinned allowlist) and the block mapping.</summary>
public sealed class TermsAndSafetyApiTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    [InlineData(null, true)]
    [InlineData(false, true)]
    public async Task AgeRestrictedTerms_RefuseMissingOrFalseAgeDeclaration(bool? confirmation, bool padded)
    {
        // Rejection happens before any account/store access; old clients cannot accept the new policy silently.
        var controller = new Juple.Api.Controllers.SafetyController(null!, null!, null!, null!, null!);
        var result = await controller.AcceptTermsAsync(
            new(padded ? $" {TermsOptions.DefaultVersion} " : TermsOptions.DefaultVersion, confirmation), CancellationToken.None);
        var response = Assert.IsType<ObjectResult>(result);
        Assert.Equal(400, response.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Equal("minimumAgeConfirmationRequired", problem.Extensions["code"]);
    }

    [Theory]
    [InlineData("2026-11-27", true)]
    public async Task CompatibleClients_CanAcceptTheirCurrentPolicy(string currentVersion, bool? confirmation)
    {
        var controller = new Juple.Api.Controllers.SafetyController(new Identity(), new Users(), new AcceptingTerms(currentVersion), null!, null!);
        var result = await controller.AcceptTermsAsync(new(currentVersion, confirmation, PublishedTerms.ContentHash, "ko"), CancellationToken.None);
        var response = Assert.IsType<OkObjectResult>(result);
        Assert.True(Assert.IsType<Juple.Api.Controllers.SafetyController.TermsResponse>(response.Value).IsAccepted);
    }

    [Theory]
    [InlineData("2099-01-01", null)]
    [InlineData("2099-01-01", false)]
    [InlineData("2026-10-14", null)]
    public async Task EveryVersionRequiresAgeBeforeAnyStoreAccess(string version, bool? age)
    {
        var controller = new Juple.Api.Controllers.SafetyController(null!, null!, null!, null!, null!);
        var result = Assert.IsType<ObjectResult>(await controller.AcceptTermsAsync(new(version, age), CancellationToken.None));
        Assert.Equal("minimumAgeConfirmationRequired", Assert.IsType<ProblemDetails>(result.Value).Extensions["code"]);
    }

    [Theory]
    [InlineData("2026-10-25", null)]
    [InlineData("2026-10-25", "wrong")]
    [InlineData("2099-01-01", "wrong")]
    public async Task UnknownOrUndisplayedDocumentCannotBeAccepted(string version, string? hash)
    {
        var controller = new Juple.Api.Controllers.SafetyController(null!, null!, null!, null!, null!);
        var result = Assert.IsType<ObjectResult>(await controller.AcceptTermsAsync(new(version, true, hash), CancellationToken.None));
        Assert.Equal("termsDocumentMismatch", Assert.IsType<ProblemDetails>(result.Value).Extensions["code"]);
    }

    [Fact]
    public void PublishedDocumentHasExplicitMappingForAll17LanguagesButNoFutureDraft()
    {
        string[] languages = ["ko", "en", "ja", "zh-Hans", "zh-Hant", "es", "fr", "de", "it", "pt-BR", "vi", "th", "id", "ru", "tr", "ar", "hi"];
        foreach (var language in languages)
        {
            var document = System.Text.Json.JsonSerializer.SerializeToElement(PublishedTerms.GetDocument(PublishedTerms.Version, language));
            Assert.Equal(language, document.GetProperty("requestedLanguage").GetString());
            Assert.Equal("ko", document.GetProperty("language").GetString());
            Assert.Equal(language == "ko", document.GetProperty("canAccept").GetBoolean());
            Assert.Equal(PublishedTerms.ContentHash, document.GetProperty("contentHash").GetString());
        }
        Assert.Null(PublishedTerms.GetDocument("2099-01-01", "ko"));
        Assert.Null(PublishedTerms.GetDocument(PublishedTerms.Version, "invalid"));
        Assert.False(PublishedTerms.Matches("2026-10-14", PublishedTerms.ContentHash, "ko"));
        Assert.False(PublishedTerms.Matches(PublishedTerms.Version, PublishedTerms.ContentHash, "en"));
        Assert.False(PublishedTerms.Matches(PublishedTerms.Version, PublishedTerms.ContentHash, null));
    }

    [Fact]
    public async Task ATranslatedDraftCannotBeAcceptedByReplayingThePublicKoreanHash()
    {
        var controller = new Juple.Api.Controllers.SafetyController(null!, null!, null!, null!, null!);
        var result = Assert.IsType<ObjectResult>(await controller.AcceptTermsAsync(new(PublishedTerms.Version, true, PublishedTerms.ContentHash, "en"), default));
        Assert.Equal("termsDocumentMismatch", Assert.IsType<ProblemDetails>(result.Value).Extensions["code"]);
    }

    [Fact]
    public async Task PurchaseRequiresConsentEvenWhenGeneralLegacyGateIsOff()
    {
        var result = await RunAsync(new FakeTerms(accepted: false), Context(true, new RequireCurrentTermsAcceptanceAttribute()), enforce: false);
        Assert.False(result.NextCalled);
        Assert.Equal(403, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    private sealed class AcceptingTerms(string version) : ITermsConsentService
    {
        public Task<TermsStatusDto> AcceptAsync(long userId, string? requested, CancellationToken cancellationToken = default) =>
            requested == version ? Task.FromResult(new TermsStatusDto(version, version, DateTimeOffset.UtcNow, true)) : throw new InvalidTermsVersionException();
        public Task<TermsStatusDto> GetStatusAsync(long userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RequireAcceptedAsync(long userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Identity : IExternalIdentityAccessor
    {
        public ExternalIdentityPrincipal GetRequired() => new(Guid.NewGuid(), Guid.NewGuid());
    }

    private sealed class Users(bool bootstrapped = true) : ICurrentJupleUserAccessor
    {
        public Task<CurrentJupleUser> GetRequiredAsync(ExternalIdentityPrincipal externalIdentity, CancellationToken cancellationToken = default) =>
            bootstrapped
                ? Task.FromResult(new CurrentJupleUser(7, "UTC", default))
                : throw new CurrentJupleUserNotFoundException();
    }

    private sealed class FakeTerms(bool accepted) : ITermsConsentService
    {
        public int Checks { get; private set; }

        public Task<TermsStatusDto> GetStatusAsync(long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TermsStatusDto(TermsOptions.DefaultVersion, accepted ? TermsOptions.DefaultVersion : null, null, accepted));

        public Task<TermsStatusDto> AcceptAsync(long userId, string? version, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task RequireAcceptedAsync(long userId, CancellationToken cancellationToken = default)
        {
            Checks++;
            return accepted ? Task.CompletedTask : throw new TermsAcceptanceRequiredException();
        }
    }

    private static ActionExecutingContext Context(bool authenticated = true, params object[] endpointMetadata)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = "GET";
        if (authenticated)
        {
            httpContext.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity("test"));
        }

        return new ActionExecutingContext(
            new ActionContext(httpContext, new RouteData(), new ActionDescriptor { EndpointMetadata = endpointMetadata }),
            new List<IFilterMetadata>(),
            new Dictionary<string, object?>(),
            new object());
    }

    private static async Task<(bool NextCalled, IActionResult? Result)> RunAsync(
        FakeTerms terms,
        ActionExecutingContext context,
        bool bootstrapped = true,
        bool enforce = true,
        TermsAcceptanceCache? cache = null)
    {
        var nextCalled = false;
        var options = new TermsOptions { EnforceAcceptance = enforce };
        await new RequireTermsAcceptanceFilter(new Identity(), new Users(bootstrapped), terms, options, cache ?? new TermsAcceptanceCache()).OnActionExecutionAsync(
            context,
            () =>
            {
                nextCalled = true;
                return Task.FromResult(new ActionExecutedContext(context, context.Filters, context.Controller));
            });
        return (nextCalled, context.Result);
    }

    [Fact]
    public async Task NoAcceptance_IsA403_WithTheStableCode_AndTheActionNeverRuns_AlsoForARead()
    {
        var (nextCalled, result) = await RunAsync(new FakeTerms(accepted: false), Context());

        Assert.False(nextCalled);
        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, objectResult.StatusCode);
        Assert.Equal("termsAcceptanceRequired", Assert.IsType<ProblemDetails>(objectResult.Value).Extensions["code"]);
    }

    [Fact]
    public async Task AcceptedUser_PassesThrough_AndIsRememberedPerVersion()
    {
        var accepted = new FakeTerms(accepted: true);
        var cache = new TermsAcceptanceCache();
        Assert.True((await RunAsync(accepted, Context(), cache: cache)).NextCalled);
        Assert.True((await RunAsync(accepted, Context(), cache: cache)).NextCalled);
        Assert.Equal(1, accepted.Checks);

        // A newer current version is a different key: the person is asked again.
        Assert.True(cache.IsAccepted(7, TermsOptions.DefaultVersion));
        Assert.False(cache.IsAccepted(7, "2099-01-01"));
    }

    [Fact]
    public async Task AllowlistedAnonymousUnbootstrappedAndDisabledRequestsAreNeverBlocked()
    {
        var blocking = new FakeTerms(accepted: false);

        // The Agreement flow's own endpoints (and the sign-in lifecycle).
        Assert.True((await RunAsync(blocking, Context(true, new AllowWithoutTermsAcceptanceAttribute()))).NextCalled);

        // Anonymous callers and anonymous endpoints are never touched.
        Assert.True((await RunAsync(blocking, Context(authenticated: false))).NextCalled);
        Assert.True((await RunAsync(blocking, Context(true, new AllowAnonymousAttribute()))).NextCalled);

        // Not bootstrapped yet: the action's own 409 answers, exactly as before this gate existed.
        Assert.True((await RunAsync(blocking, Context(), bootstrapped: false)).NextCalled);

        // The rollout switch turns the whole gate off without reading anything.
        Assert.True((await RunAsync(blocking, Context(), enforce: false)).NextCalled);
        Assert.Equal(0, blocking.Checks);
    }

    /// <summary>
    /// The complete list of actions that work before the Terms are accepted. Everything else on an authenticated controller is gated by
    /// the global filter. Adding to this list is a product/legal decision - this test makes it a visible one.
    /// </summary>
    [Fact]
    public void TheEndpointsThatWorkBeforeAcceptance_AreExactlyTheAgreementAndSignInLifecycle()
    {
        var allowed = typeof(RequireTermsAcceptanceFilter).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(ControllerBase)) && !type.IsAbstract)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Where(method => method.GetCustomAttribute<AllowWithoutTermsAcceptanceAttribute>() is not null
                    || type.GetCustomAttribute<AllowWithoutTermsAcceptanceAttribute>() is not null)
                .Select(method => $"{type.Name}.{method.Name}"))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                "AccountController.DeleteAsync",
                "AuthSessionController.Get",
                "AuthSessionController.LogoutAsync",
                "AuthSessionController.ReauthenticationAsync",
                "CurrentUserBootstrapController.BootstrapAsync",
                // Taking your own data with you never depends on agreeing to new terms (RET-03; product/legal sign-off pending).
                "DataExportController.CreateLinksAsync",
                "DataExportController.GetSummaryAsync",
                "PushDevicesController.RegisterAsync",
                "PushDevicesController.UnregisterAsync",
                "SafetyController.AcceptTermsAsync",
                "SafetyController.GetTermsAsync",
                "SubscriptionManagementController.Get",
                "SubscriptionManagementController.Restore",
            ],
            allowed);
    }

    [Fact]
    public void ABlockIsNeverRevealedToTheBlockedPerson()
    {
        var byCaller = new ExceptionContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>()) { Exception = new UserBlockedException(true) };
        new UserBlockedExceptionFilter().OnException(byCaller);
        Assert.Equal("userBlocked", Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(byCaller.Result).Value).Extensions["code"]);
        Assert.True(byCaller.ExceptionHandled);

        var byOther = new ExceptionContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>()) { Exception = new UserBlockedException(false) };
        new UserBlockedExceptionFilter().OnException(byOther);
        var problem = Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(byOther.Result).Value);
        Assert.Equal("interactionNotAllowed", problem.Extensions["code"]);
        Assert.DoesNotContain("block", problem.Title!, StringComparison.OrdinalIgnoreCase);

        var unrelated = new ExceptionContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>()) { Exception = new InvalidOperationException() };
        new UserBlockedExceptionFilter().OnException(unrelated);
        Assert.Null(unrelated.Result);
    }
}
