using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Juple.Api.Authentication;
using Juple.Api.Configuration;
using Juple.Api.Controllers;
using Juple.Api.Controllers.Admin;
using Juple.Application.Admin;
using Juple.Application.Billing;
using Juple.Application.Identity;
using Juple.Application.Users.CurrentUser;
using Juple.Domain.Admin;
using Juple.Domain.Billing;
using Juple.Domain.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Juple.UnitTests.Admin;

/// <summary>
/// The Admin API through the REAL ASP.NET Core pipeline (Kestrel on 127.0.0.1, routing, MVC authorization filters, the real
/// JupleAdmin policy, ActiveAdminAuthorizationHandler and admin controllers). Only token validation is replaced: a test scheme turns
/// a header into the same claims Entra's token would carry (tid, oid, scp). The grant table is a fake store.
/// </summary>
public sealed class AdminAuthorizationPipelineTests : IAsyncLifetime
{
    private const string Scope = "access_as_user";
    private static readonly Guid Tenant = Guid.NewGuid();

    private static readonly Guid AdminOid = Guid.NewGuid();
    private static readonly Guid NonOwnerAdminOid = Guid.NewGuid();
    private static readonly Guid InactiveAdminOid = Guid.NewGuid();
    private static readonly Guid MemberOid = Guid.NewGuid();
    private static readonly Guid NoAccountOid = Guid.NewGuid();

    private readonly RecordingAdminService _service = new();
    private readonly MembershipDirectory _memberships = new();
    private readonly CannedAnalyticsStore _analyticsStore = new();
    private readonly Juple.UnitTests.Users.FakeMobileVersionPolicyStore _versionStore = new();
    private readonly RecordingAccessLog _accessLog = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(TestScheme.Name).AddScheme<AuthenticationSchemeOptions, TestScheme>(TestScheme.Name, _ => { });
        builder.Services.AddAuthorizationBuilder().AddJuplePolicies(Scope);
        builder.Services.AddRateLimiter(RateLimitPolicies.ConfigureEndpointPolicies);
        // The scope check's handler, which the real API gets from AddMicrosoftIdentityWebApi.
        Microsoft.Identity.Web.RequiredScopeExtensions.AddRequiredScopeAuthorization(builder.Services);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, ActiveAdminAuthorizationHandler>();
        // The operators' Entra sign-ins (admin.AdminIdentities): exact (tenant, object). MemberOid is a CUSTOMER sign-in - it is deliberately NOT
        // registered, although its user (3) holds an active grant below: the Admin API never decides through the customer identity.
        builder.Services.AddSingleton<IAdminIdentityStore>(new FakeAdminIdentities(new Dictionary<(Guid, Guid), long>
        {
            [(Tenant, AdminOid)] = 1,
            [(Tenant, InactiveAdminOid)] = 2,
            [(Tenant, NonOwnerAdminOid)] = 4,
        }));
        // The same rule as the real store: only ACTIVE grants authorize.
        builder.Services.AddSingleton<IAdminAccessStore>(new FakeGrants([new(1, AdminRole.Owner, Active: true), new(2, AdminRole.Admin, Active: false), new(3, AdminRole.Owner, Active: true), new(4, AdminRole.Admin, Active: true)]));
        builder.Services.AddSingleton<IMobileVersionPolicyStore>(_versionStore);
        builder.Services.AddScoped<MobileVersionPolicyAdminService>();
        builder.Services.AddScoped<MobileVersionPolicySource>();
        builder.Services.AddSingleton<IAdminInsightsStore>(new CannedInsightsStore());
        builder.Services.AddSingleton<IAdminUserLinkStore>(new CannedUserLinks());
        builder.Services.AddSingleton<Juple.Application.Images.IItemImageStorage>(new NoStorage());
        builder.Services.AddScoped<AdminUserLinkService>();
        builder.Services.AddScoped<AdminInsightsService>();
        builder.Services.AddSingleton(new Juple.Application.Translation.TranslationOptions());
        builder.Services.AddSingleton<Juple.Application.Translation.ITextTranslator, Juple.Application.Translation.DisabledTextTranslator>();
        builder.Services.AddSingleton<IAdminInquiryWorkflowStore>(new AcceptingWorkflowStore());
        builder.Services.AddScoped<AdminInquiryWorkflowService>();
        builder.Services.AddScoped<Juple.Application.Notices.NoticeTranslationService>();
        builder.Services.AddSingleton<IAdminService>(_service);
        builder.Services.AddSingleton<IAdminAccessLog>(_accessLog);
        builder.Services.AddSingleton<IAdminRecordRetentionStore>(new AcceptingRetentionStore());
        builder.Services.AddSingleton<IAdminRetentionReadStore>(new CannedRetentionReads());
        builder.Services.AddSingleton<IAdminMembershipStore>(_memberships);
        builder.Services.AddSingleton<IEntitlementStore>(_memberships);
        builder.Services.AddSingleton<IMembershipGrantReader>(_memberships);
        // The real range validation in front of a canned store (the SQL side is covered by AdminAnalyticsIntegrationTests).
        builder.Services.AddSingleton<IAdminAnalyticsStore>(_analyticsStore);
        builder.Services.AddSingleton<IAdminAnalyticsService, AdminAnalyticsService>();
        builder.Services.AddSingleton(new BillingOptions { PurchasePreviewUserIds = [38] }); // the program off, as in Production
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(new AdminWorkspaceOptions());
        builder.Services.AddSingleton<IAdminWorkspaceStore>(new DisabledWorkspaceStore());
        builder.Services.AddSingleton<IAdminTelemetrySource>(new DisabledTelemetry());
        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton<Juple.Application.Expenses.IAzureCostReportStore>(new Juple.Infrastructure.Expenses.AzureCostReportStore(null!));
        builder.Services.AddSingleton<Juple.Application.Expenses.IAzureCostDetailsSource>(new Juple.Infrastructure.Expenses.AzureExpenseSource(null!,null!));
        builder.Services.AddSingleton(new Juple.Application.Expenses.ExpenseOptions());
        builder.Services.AddSingleton(sp => new Juple.Application.Expenses.ExpenseService(null!, sp.GetRequiredService<IAdminAccessStore>(), sp.GetRequiredService<Juple.Application.Expenses.ExpenseOptions>(), TimeProvider.System));
        builder.Services.AddSingleton(sp => new Juple.Application.Expenses.ExpenseSyncService(null!, null!, sp.GetRequiredService<Juple.Application.Expenses.ExpenseService>(), sp.GetRequiredService<Juple.Application.Expenses.ExpenseOptions>(), TimeProvider.System));
        builder.Services.AddSingleton(sp => new Juple.Application.Expenses.ExpenseEvidenceService(sp.GetRequiredService<Juple.Application.Expenses.ExpenseService>(), null!, null!, null!, TimeProvider.System));
        // The Production shape: Android 31 / 24 with its Play URL, iOS without a policy.
        builder.Services.AddSingleton(Options.Create(new MobileVersionPolicyOptions
        {
            Android = new MobilePlatformVersionPolicy
            {
                LatestBuild = 31,
                MinimumSupportedBuild = 24,
                StoreUrl = "https://play.google.com/store/apps/details?id=com.juple.app",
            },
        }));
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminController).Assembly);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.UseRateLimiter();
        _app.MapControllers();
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    public static TheoryData<string, string> AdminRoutes => new()
    {
        { "GET", "/api/v1/admin/me" },
        { "GET", "/api/v1/admin/dashboard/summary" },
        { "GET", "/api/v1/admin/users" },
        { "GET", "/api/v1/admin/membership/user?jupleId=QZAMBQ8K" },
        { "PUT", "/api/v1/admin/membership/users/38/grants" },
        { "PUT", "/api/v1/admin/membership/users/38/grants/00000000-0000-0000-0000-000000000001/revocation" },
        { "GET", "/api/v1/admin/operations/app-version" },
        { "PUT", "/api/v1/admin/operations/app-version/android" },
        { "GET", "/api/v1/admin/analytics/overview?range=30d" },
        { "GET", "/api/v1/admin/workspace/configuration" },
        { "GET", "/api/v1/admin/workspace/overview" },
        { "GET", "/api/v1/admin/workspace/operations" },
        { "GET", "/api/v1/admin/workspace/revenue" },
        { "POST", "/api/v1/admin/expenses/azure-report" },
        { "GET", "/api/v1/admin/users/5/link-stats?range=30d" },
        { "GET", "/api/v1/admin/users/5/links" },
        { "GET", "/api/v1/admin/users/5/links/9" },
        { "GET", "/api/v1/admin/operations/system" },
        { "GET", "/api/v1/admin/support/inquiries" },
        { "GET", "/api/v1/admin/support/inquiries/7" },
        { "PUT", "/api/v1/admin/support/inquiries/7/status" },
        { "PUT", "/api/v1/admin/support/inquiries/7/answer" },
        { "PUT", "/api/v1/admin/support/inquiries/7/answer-draft" },
        { "POST", "/api/v1/admin/support/inquiries/7/content-translation" },
        { "POST", "/api/v1/admin/support/inquiries/7/answer-translation" },
        { "GET", "/api/v1/admin/dashboard/kpis" },
        { "GET", "/api/v1/admin/dashboard/series?metric=links&range=30d" },
        { "GET", "/api/v1/admin/users/directory?search=K7&sort=linksDesc" },
        { "GET", "/api/v1/admin/users/5/link-history" },
        { "GET", "/api/v1/admin/costs/history?months=12" },
    };

    private sealed class DisabledTelemetry : IAdminTelemetrySource
    { public Task<WorkspaceTelemetry> ReadAsync(AdminDateRange p,CancellationToken ct) => throw new InvalidOperationException("Disabled feature must not query telemetry"); }
    private sealed class DisabledWorkspaceStore : IAdminWorkspaceStore
    {
        public Task<WorkspaceOverview> OverviewAsync(AdminDateRange p,DateTimeOffset now,CancellationToken ct) => throw new InvalidOperationException("Disabled feature must not query new schema");
        public Task<WorkspaceOperations> OperationsAsync(AdminDateRange p,CancellationToken ct) => throw new InvalidOperationException("Disabled feature must not query new schema");
        public Task<WorkspaceRevenue> RevenueAsync(bool billing,CancellationToken ct) => throw new InvalidOperationException("Disabled feature must not query new schema");
    }

    [Theory]
    [InlineData("/grants")]
    [InlineData("/grants/00000000-0000-0000-0000-000000000001/revocation")]
    public async Task Membership_writes_require_an_owner(string suffix)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("PUT", "/api/v1/admin/membership/users/38" + suffix, NonOwnerAdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("PUT", "/api/v1/admin/membership/users/38" + suffix, MemberOid)).StatusCode);
    }

    [Fact]
    public async Task Membership_lookup_normalizes_the_Juple_ID_and_preserves_the_configured_preview()
    {
        var response = await SendAsync("GET", "/api/v1/admin/membership/user?jupleId=qzam-bq8k", AdminOid);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"configuredPreview\":true", json);
        Assert.Contains("\"managedPreview\":false", json);
        Assert.Contains("\"programEnabled\":false", json);
        Assert.Contains("\"userId\":38", json);
        // Program off and nothing granted: the effective line claims no status and names no right.
        Assert.Contains("\"effectiveAccess\":{\"status\":null,\"canWrite\":true,\"source\":null,\"accessEndsAtUtc\":null}", json);
        Assert.Equal("QZAMBQ8K", _memberships.LastJupleId);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SendAsync("GET", "/api/v1/admin/membership/user?userId=38&jupleId=QZAMBQ8K", AdminOid)).StatusCode);
    }

    [Fact]
    public async Task Owner_can_manage_own_preview_while_only_other_users_can_receive_complimentary_access()
    {
        const string grants = "/api/v1/admin/membership/users/1/grants";
        var preview = await SendAsync("PUT", grants, AdminOid);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("PUT", grants + "/00000000-0000-0000-0000-000000000002/revocation", AdminOid)).StatusCode);

        var body = new { requestId = Guid.NewGuid(), kind = "complimentary", startsAtUtc = DateTimeOffset.UtcNow, endsAtUtc = DateTimeOffset.UtcNow.AddDays(2), reason = "Support" };
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("PUT", grants, AdminOid, body: body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("PUT", grants + "/00000000-0000-0000-0000-000000000001/revocation", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("PUT", "/api/v1/admin/membership/users/38/grants", AdminOid, body: body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("PUT", "/api/v1/admin/membership/users/38/grants/00000000-0000-0000-0000-000000000001/revocation", AdminOid)).StatusCode);
    }

    [Fact]
    public async Task Membership_search_is_admin_only_and_caps_public_code_results()
    {
        const string search = "/api/v1/admin/membership/users?jupleId=";
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", search + "qzam", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", search + "qzam", MemberOid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", search + "qza", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", search + "qza%25", AdminOid)).StatusCode);
        var noMatches = await SendAsync("GET", search + "zxyz", AdminOid);
        Assert.Equal(HttpStatusCode.OK, noMatches.StatusCode);
        Assert.Contains("\"users\":[]", await noMatches.Content.ReadAsStringAsync());
        var response = await SendAsync("GET", search + "qz-am", NonOwnerAdminOid);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("QZAM", _memberships.LastJupleId);
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(20, json.RootElement.GetProperty("users").GetArrayLength());
        Assert.True(json.RootElement.GetProperty("hasMore").GetBoolean());
    }

    private sealed class MembershipDirectory : IAdminMembershipStore, IEntitlementStore, IMembershipGrantReader
    {
        public string? LastJupleId { get; private set; }

        public Task<MembershipUser?> FindUserAsync(long? userId, string? jupleId, CancellationToken cancellationToken)
        {
            LastJupleId = jupleId;
            return Task.FromResult<MembershipUser?>(jupleId == "QZAMBQ8K" || userId == 38 ? new(38, "QZAMBQ8K", null, null) : null);
        }

        public Task<IReadOnlyList<MembershipGrant>> HistoryAsync(long userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MembershipGrant>>([]);

        public Task<IReadOnlyList<MembershipSearchResult>> SearchUsersAsync(string jupleIdFragment, int limit, CancellationToken cancellationToken)
        {
            LastJupleId = jupleIdFragment;
            return Task.FromResult<IReadOnlyList<MembershipSearchResult>>(jupleIdFragment == "QZAM"
                ? UserPublicCode.Alphabet.Take(limit).Select(character => new MembershipSearchResult($"QZAM{character}B8K")).ToArray()
                : []);
        }

        public Task<IReadOnlyList<OwnedStorePurchase>> GetOwnedPurchasesAsync(long userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OwnedStorePurchase>>([]);

        public Task<MembershipWriteResult> GrantAsync(MembershipGrant grant, CancellationToken cancellationToken) =>
            Task.FromResult(MembershipWriteResult.Saved);
        public Task<MembershipWriteResult> RevokeAsync(long actorId, long userId, Guid grantId, DateTimeOffset now, string reason, CancellationToken cancellationToken) =>
            Task.FromResult(actorId == userId && grantId == Guid.Parse("00000000-0000-0000-0000-000000000001")
                ? MembershipWriteResult.Forbidden : MembershipWriteResult.Saved);
        // The Admin's read-only effective line: an account with no settled trial, no purchase and no grant.
        public Task<EntitlementUserState?> GetUserStateAsync(long userId, CancellationToken cancellationToken) => Task.FromResult<EntitlementUserState?>(null);
        public Task<EntitlementUserState?> GetUserStateAsync(ExternalIdentityPrincipal identity, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<PurchaseAccess>> GetPurchaseAccessAsync(long userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PurchaseAccess>>([]);
        public Task<bool> HasPreviewAsync(long userId, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<ComplimentaryAccess> GetComplimentaryAsync(long userId, DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult(default(ComplimentaryAccess));
        public Task<TrialWindow> EnsureTrialAsync(long userId, byte[] identityHash, TrialWindow window, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact] public async Task Workspace_feature_off_keeps_configuration_available_but_blocks_schema_queries()
    {
        Assert.Equal(HttpStatusCode.OK,(await SendAsync("GET","/api/v1/admin/workspace/configuration",AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await SendAsync("GET","/api/v1/admin/workspace/overview",AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await SendAsync("GET","/api/v1/admin/workspace/operations",AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await SendAsync("GET","/api/v1/admin/workspace/revenue",AdminOid)).StatusCode);
    }

    [Theory]
    [MemberData(nameof(AdminRoutes))]
    public async Task WithoutAToken_EveryAdminRouteIs401(string method, string path)
    {
        var response = await SendAsync(method, path, identity: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _service.Calls);
    }

    [Theory]
    [MemberData(nameof(AdminRoutes))]
    public async Task AnOrdinarySignedInUser_Is403_AndNoAdminCodeRuns(string method, string path)
    {
        var response = await SendAsync(method, path, MemberOid);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, _service.Calls);
    }

    [Theory]
    [MemberData(nameof(AdminRoutes))]
    public async Task AnInactiveAdmin_Is403(string method, string path)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(method, path, InactiveAdminOid)).StatusCode);
        Assert.Equal(0, _service.Calls);
    }

    [Fact]
    public async Task ACustomerSignInWhoseUserHoldsAGrant_IsStillRefused_ThereIsNoFallbackToTheCustomerIdentity()
    {
        // MemberOid maps to user 3, which has an ACTIVE grant row - but its Entra sign-in is not a registered operator identity.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/me", MemberOid)).StatusCode);
        Assert.Equal(0, _service.Calls);
    }

    [Fact]
    public async Task TheSameObjectIdInAnotherTenant_IsNotTheRegisteredOperator()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/me");
        request.Headers.Add(TestScheme.Header, $"{Guid.NewGuid()},{AdminOid},{Scope}");

        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task AnEntraIdentityWithoutAJupleAccount_Is403()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/me", NoAccountOid)).StatusCode);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/configuration")]
    [InlineData("GET", "/summary")]
    [InlineData("GET", "/due?asOf=2026-10-20")]
    [InlineData("GET", "/7")]
    [InlineData("GET", "/export?format=xlsx")]
    [InlineData("GET", "/7/attachments/1")]
    [InlineData("GET", "/7/audit")]
    [InlineData("POST", "")]
    [InlineData("PUT", "/7")]
    [InlineData("DELETE", "/7")]
    [InlineData("POST", "/sync")]
    [InlineData("POST", "/schedules/project")]
    [InlineData("POST", "/7/attachments")]
    [InlineData("DELETE", "/7/attachments/1")]
    public async Task Expenses_never_reach_a_store_without_an_active_admin(string method, string suffix)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(method, "/api/v1/admin/expenses" + suffix, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(method, "/api/v1/admin/expenses" + suffix, MemberOid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(method, "/api/v1/admin/expenses" + suffix, InactiveAdminOid)).StatusCode);
    }

    [Theory]
    [InlineData("GET", "")][InlineData("GET", "/1")][InlineData("POST", "")][InlineData("PUT", "/1")][InlineData("DELETE", "/1?version=test")][InlineData("GET", "/translation-status")][InlineData("POST", "/translations")]
    public async Task Notices_require_an_active_server_admin_grant(string method, string suffix)
    {
        Assert.Equal(HttpStatusCode.Unauthorized,(await SendAsync(method,"/api/v1/admin/notices"+suffix,null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await SendAsync(method,"/api/v1/admin/notices"+suffix,MemberOid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await SendAsync(method,"/api/v1/admin/notices"+suffix,InactiveAdminOid)).StatusCode);
    }

    [Fact]
    public async Task Expense_configuration_is_admin_only_and_does_not_enable_billing_or_the_ledger()
    {
        var response = await SendAsync("GET", "/api/v1/admin/expenses/configuration", AdminOid);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"enabled\":false", json); Assert.Contains("\"monthlyUsdReferencePrice\":1.99", json);
    }

    [Fact]
    public async Task ATokenWithoutTheApiScope_Is403_EvenForAnAdmin()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/me", AdminOid, scope: "openid")).StatusCode);
    }

    [Fact]
    public async Task ReadingMemberData_IsRecorded_WithoutSearchValues_AndARefusedRequestIsNot()
    {
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/admin/users/5/link-stats?range=30d", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/admin/users/directory?search=K7&sort=linksDesc", AdminOid)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/admin/users", identity: null)).StatusCode);

        Assert.Equal(
            [(1L, "pii.user.link_stats_viewed", "5", "range"), (1L, "pii.users.directory_viewed", "list", "search,sort")],
            _accessLog.Entries);
    }

    [Fact]
    public async Task SavedLinks_AreOwnerOnly_MaskedByDefault_AndEveryLookIsRecordedWithoutSearchValues()
    {
        // A signed-in member, an inactive operator, an operator who is not the Owner and an anonymous caller: nothing, and nothing recorded.
        foreach (var identity in new Guid?[] { MemberOid, InactiveAdminOid, NonOwnerAdminOid, null })
        {
            Assert.NotEqual(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/admin/users/5/links", identity)).StatusCode);
            Assert.NotEqual(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/admin/users/5/links/9", identity)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/users/5/links", NonOwnerAdminOid)).StatusCode);
        Assert.Empty(_accessLog.Entries);

        var list = await SendAsync("GET", "/api/v1/admin/users/5/links?search=secret-search&searchField=url&status=trash&pageSize=50", AdminOid);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("no-store", list.Headers.CacheControl!.ToString());
        var json = await list.Content.ReadAsStringAsync();
        Assert.DoesNotContain("hunter2", json);
        Assert.DoesNotContain("tok_live", json);
        Assert.Contains("\u2022\u2022\u2022", json.Replace("•", "\u2022"));

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("GET", "/api/v1/admin/users/404/links", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("GET", "/api/v1/admin/users/5/links/404", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", "/api/v1/admin/users/5/links?pageSize=1000", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", "/api/v1/admin/users/5/links?status=everything", AdminOid)).StatusCode);

        var masked = await (await SendAsync("GET", "/api/v1/admin/users/5/links/9", AdminOid)).Content.ReadAsStringAsync();
        Assert.DoesNotContain("tok_live", masked);
        var revealed = await (await SendAsync("GET", "/api/v1/admin/users/5/links/9?reveal=true", AdminOid)).Content.ReadAsStringAsync();
        Assert.Contains("tok_live", revealed);

        // The searched words never reach the record: only the names of the filters.
        Assert.Equal(
            [
                (1L, "pii.user.links_viewed", "5", "pageSize,search,searchField,status"),
                (1L, "pii.user.link_viewed", "5/9", null),
                (1L, "pii.user.link_address_revealed", "5/9", "reveal"),
            ],
            _accessLog.Entries);
    }

    private sealed class NoStorage : Juple.Application.Images.IItemImageStorage
    {
        public Task DeleteItemBlobsAsync(long userId, long itemId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public string GetUserBlobPrefix(long userId) => $"items/{userId}/";

        public Task<bool> DeleteBlobsByPrefixAsync(string prefix, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<Uri?> CreateReadUrlAsync(long userId, string blobName, CancellationToken cancellationToken = default) => Task.FromResult<Uri?>(null);
    }

    private sealed class CannedUserLinks : IAdminUserLinkStore
    {
        private static readonly AdminUserLinkRow Row = new(
            9, "A page", "https://user:hunter2@example.com/path?token=tok_live&page=2", DateTimeOffset.UnixEpoch, null,
            "see https://example.com/x?token=tok_live", false, null, []);

        public Task<AdminUserLinkRows?> ListAsync(AdminUserLinkQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<AdminUserLinkRows?>(query.UserId == 5 ? new AdminUserLinkRows(5, "ABCD1234", null, new(1, 1, 0), 1, [Row]) : null);

        public Task<AdminUserLinkRow?> GetAsync(long userId, long linkId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AdminUserLinkRow?>(userId == 5 && linkId == 9 ? Row : null);
    }

    [Fact]
    public async Task RetentionViews_AreOwnerOnly_AndKeptWordsNeedAStatedPurpose()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/retention/records", NonOwnerAdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/retention/audit-logs", NonOwnerAdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/retention/records/9?purpose=dispute", NonOwnerAdminOid)).StatusCode);
        Assert.Empty(_accessLog.Entries);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", "/api/v1/admin/retention/records/9", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", "/api/v1/admin/retention/records/9?purpose=curiosity", AdminOid)).StatusCode);
        Assert.Empty(_accessLog.Entries);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/admin/retention/records/9?purpose=dispute", AdminOid)).StatusCode);
        Assert.Equal([(1L, "pii.legal_record.viewed", "9", "purpose=dispute")], _accessLog.Entries);
    }

    private sealed class CannedRetentionReads : IAdminRetentionReadStore
    {
        private static readonly AdminLegalRecordItem Item = new(9, "complaint", "supportInquiry", "ABCD1234", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null);

        public Task<IReadOnlyList<AdminLegalRecordItem>> ListRecordsAsync(string? category, string? jupleId, long? beforeId, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AdminLegalRecordItem>>([Item]);

        public Task<IReadOnlyList<AdminLegalRecordItem>> ListPendingReviewsAsync(int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AdminLegalRecordItem>>([]);

        public Task<IReadOnlyList<AdminPurchaseLookupItem>> LookupPurchasesAsync(string orderNumber, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AdminPurchaseLookupItem>>([]);

        public Task<AdminLegalRecordDetail?> GetRecordAsync(long id, CancellationToken cancellationToken = default) =>
            Task.FromResult<AdminLegalRecordDetail?>(new(Item, "{}"));

        public Task<IReadOnlyList<AdminLegalHoldItem>> ListHoldsAsync(bool openOnly, string? recordType, long? recordId, long? beforeId, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AdminLegalHoldItem>>([]);

        public Task<IReadOnlyList<AdminAuditLogItem>> ListAuditLogsAsync(string? actionPrefix, string? targetType, long? beforeId, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AdminAuditLogItem>>([]);

        public Task<AdminInquiryRetention?> GetInquiryRetentionAsync(long inquiryId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AdminInquiryRetention?>(null);

        public Task<IReadOnlyList<AdminUnclassifiedInquiry>> ListUnclassifiedSubscriptionInquiriesAsync(int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AdminUnclassifiedInquiry>>([]);

        public Task<AdminRetentionRunRecord?> GetLastRunAsync(CancellationToken cancellationToken = default) => Task.FromResult<AdminRetentionRunRecord?>(null);
    }

    private sealed class RecordingAccessLog : IAdminAccessLog
    {
        public List<(long Admin, string Action, string Target, string? Detail)> Entries { get; } = [];

        public Task RecordAsync(long adminUserId, string action, string targetType, string targetId, string? detail, CancellationToken cancellationToken = default)
        {
            Entries.Add((adminUserId, action, targetId, detail));
            return Task.CompletedTask;
        }
    }

    private sealed class AcceptingRetentionStore : IAdminRecordRetentionStore
    {
        public Task<bool> ClassifyInquiryAsync(long adminUserId, long inquiryId, bool? isConsumerDispute, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<AdminRecordClassification> ClassifyRecordAsync(long adminUserId, long recordId, bool isConsumerDispute, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminRecordClassification.Done);

        public Task<long> PlaceHoldAsync(long adminUserId, string recordType, long recordId, string reason, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(1L);

        public Task<bool> ReleaseHoldAsync(long adminUserId, long holdId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    [Theory]
    [MemberData(nameof(AdminRoutes))]
    public async Task AnActiveAdmin_Is200(string method, string path)
    {
        var response = await SendAsync(method, path, AdminOid);
        var disabled = path.StartsWith("/api/v1/admin/workspace/",StringComparison.Ordinal) && !path.EndsWith("/configuration",StringComparison.Ordinal)
            || path == "/api/v1/admin/expenses/azure-report" || path.StartsWith("/api/v1/admin/costs/", StringComparison.Ordinal);
        // No translation provider in this host: translating is refused as not configured, never faked.
        var unconfigured = path.EndsWith("/content-translation", StringComparison.Ordinal) || path.EndsWith("/answer-translation", StringComparison.Ordinal);
        if (unconfigured)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("translationNotConfigured", await response.Content.ReadAsStringAsync());
            return;
        }

        Assert.Equal(disabled ? HttpStatusCode.NotFound : HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// The exact JSON the Admin Web reads: the first five fields per platform are what GET /api/v1/app-update/{platform} serves,
    /// followed by where they come from. Without a saved row that is the configured MobileVersionPolicy.
    /// </summary>
    [Fact]
    public async Task AppVersion_ServesTheConfiguredPolicy_InTheShapeTheAdminWebReads()
    {
        var json = await (await SendAsync("GET", "/api/v1/admin/operations/app-version", AdminOid)).Content.ReadAsStringAsync();

        Assert.Equal(
            """{"android":{"platform":"android","enabled":true,"latestBuild":31,"minimumSupportedBuild":24,"storeUrl":"https://play.google.com/store/apps/details?id=com.juple.app","source":"configuration","version":null,"updatedAtUtc":null,"updatedByAdminUserId":null,"configuredLatestBuild":31,"configuredMinimumSupportedBuild":24,"canEdit":true},"ios":{"platform":"ios","enabled":false,"latestBuild":0,"minimumSupportedBuild":0,"storeUrl":null,"source":"configuration","version":null,"updatedAtUtc":null,"updatedByAdminUserId":null,"configuredLatestBuild":0,"configuredMinimumSupportedBuild":0,"canEdit":true}}""",
            json);
    }

    private async Task<HttpResponseMessage> PutAppVersionAsync(string platform, object body, Guid identity)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/admin/operations/app-version/{platform}") { Content = JsonContent.Create(body) };
        request.Headers.Add(TestScheme.Header, $"{Tenant},{identity},{Scope}");
        return await _client.SendAsync(request);
    }

    private async Task<System.Text.Json.JsonElement> AppVersionAsync(Guid identity) =>
        await (await SendAsync("GET", "/api/v1/admin/operations/app-version", identity)).Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();

    [Fact]
    public async Task TheOwner_RaisesAndroidLatest_KeepsTheMinimum_AndLeavesIosAlone_AndTheChangeIsAuditedAndServed()
    {
        var response = await PutAppVersionAsync("android", new { latestBuild = 34, minimumSupportedBuild = 24, version = (string?)null, adminUserId = 999 }, AdminOid);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var android = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("android");
        Assert.Equal(34, android.GetProperty("latestBuild").GetInt32());
        Assert.Equal(24, android.GetProperty("minimumSupportedBuild").GetInt32());
        Assert.Equal("database", android.GetProperty("source").GetString());
        Assert.Equal(1, android.GetProperty("updatedByAdminUserId").GetInt64());
        Assert.Null(_versionStore.Row("ios"));
        Assert.Equal((1L, "android", "latest 31->34; minimum 24->24; from configuration"), Assert.Single(_versionStore.Audit));

        // After a reload the page reads the saved values; the apps' anonymous check serves them too (same replica, cache dropped).
        var ios = (await AppVersionAsync(AdminOid)).GetProperty("ios");
        Assert.Equal("configuration", ios.GetProperty("source").GetString());
        Assert.Equal(0, ios.GetProperty("latestBuild").GetInt32());
        var served = await (await _client.GetAsync("/api/v1/app-update/android")).Content.ReadFromJsonAsync<AppUpdateController.AppUpdatePolicyResponse>();
        Assert.Equal(new AppUpdateController.AppUpdatePolicyResponse("android", true, 34, 24, "https://play.google.com/store/apps/details?id=com.juple.app"), served);
    }

    [Fact]
    public async Task AnActiveAdminWhoIsNotTheOwner_CanRead_ButCannotChangeTheAppVersion()
    {
        Assert.False((await AppVersionAsync(NonOwnerAdminOid)).GetProperty("android").GetProperty("canEdit").GetBoolean());

        var response = await PutAppVersionAsync("android", new { latestBuild = 34, minimumSupportedBuild = 24, version = (string?)null }, NonOwnerAdminOid);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("ownerRequired", await response.Content.ReadAsStringAsync());
        Assert.Null(_versionStore.Row("android"));
        Assert.Empty(_versionStore.Audit);
    }

    [Theory]
    [InlineData(0, 0, "latestBuild")]
    [InlineData(-34, 24, "latestBuild")]
    [InlineData(2_100_000_001, 24, "latestBuild")]
    [InlineData(34, 0, "minimumSupportedBuild")]
    [InlineData(34, 35, "minimumSupportedBuild")]
    [InlineData(30, 24, "confirmLatestDecrease")]
    [InlineData(34, 25, "confirmMinimumIncrease")]
    public async Task AnInvalidOrUnconfirmedChange_Is400_AndWritesNothing(int latest, int minimum, string field)
    {
        var response = await PutAppVersionAsync("android", new { latestBuild = latest, minimumSupportedBuild = minimum, version = (string?)null }, AdminOid);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync());
        Assert.Null(_versionStore.Row("android"));
        Assert.Empty(_versionStore.Audit);
    }

    [Theory]
    [InlineData("""{"minimumSupportedBuild":24}""")]
    [InlineData("""{"latestBuild":34.5,"minimumSupportedBuild":24}""")]
    [InlineData("""{"latestBuild":"abc","minimumSupportedBuild":24}""")]
    public async Task ANonIntegerBuild_Is400(string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/admin/operations/app-version/android")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(TestScheme.Header, $"{Tenant},{AdminOid},{Scope}");

        Assert.Equal(HttpStatusCode.BadRequest, (await _client.SendAsync(request)).StatusCode);
        Assert.Null(_versionStore.Row("android"));
    }

    [Fact]
    public async Task ConfirmedChanges_RaiseTheMinimum_OrLowerTheLatest()
    {
        var raised = await PutAppVersionAsync("android", new { latestBuild = 34, minimumSupportedBuild = 30, version = (string?)null, confirmMinimumIncrease = true }, AdminOid);
        Assert.Equal(HttpStatusCode.OK, raised.StatusCode);
        var version = _versionStore.Row("android")!.Version;

        var lowered = await PutAppVersionAsync("android", new { latestBuild = 33, minimumSupportedBuild = 30, version, confirmLatestDecrease = true }, AdminOid);

        Assert.Equal(HttpStatusCode.OK, lowered.StatusCode);
        Assert.Equal((33, 30), (_versionStore.Row("android")!.LatestBuild, _versionStore.Row("android")!.MinimumSupportedBuild));
        Assert.Equal(2, _versionStore.Audit.Count);
    }

    [Fact]
    public async Task UnchangedValues_AreNotWrittenOrAudited()
    {
        var response = await PutAppVersionAsync("android", new { latestBuild = 31, minimumSupportedBuild = 24, version = (string?)null }, AdminOid);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(_versionStore.Row("android"));
        Assert.Empty(_versionStore.Audit);
    }

    [Fact]
    public async Task AStaleVersion_Is409_SoConcurrentEditsCannotOverwriteEachOther()
    {
        var first = await PutAppVersionAsync("android", new { latestBuild = 34, minimumSupportedBuild = 24, version = (string?)null }, AdminOid);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // A second operator still holds the page they loaded before the first save (no row, version null).
        var second = await PutAppVersionAsync("android", new { latestBuild = 35, minimumSupportedBuild = 24, version = (string?)null }, AdminOid);
        var forged = await PutAppVersionAsync("android", new { latestBuild = 35, minimumSupportedBuild = 24, version = "not-the-version" }, AdminOid);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("appVersionChanged", await second.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, forged.StatusCode);
        Assert.Equal(34, _versionStore.Row("android")!.LatestBuild);
    }

    [Fact]
    public async Task AnUnknownPlatform_Is400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAppVersionAsync("windows", new { latestBuild = 34, minimumSupportedBuild = 24 }, AdminOid)).StatusCode);
    }

    [Fact]
    public async Task Me_ReportsTheCallersOwnGrant_FromTheDatabaseNotTheRequest()
    {
        var me = await (await SendAsync("GET", "/api/v1/admin/me", AdminOid)).Content.ReadFromJsonAsync<AdminController.AdminMeResponse>();

        Assert.Equal(new AdminController.AdminMeResponse(1, "Owner"), me);
    }

    [Fact]
    public async Task ClientSentRoleHeadersClaimsAndBodyFields_GrantNothing()
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/admin/support/inquiries/7/answer")
        {
            Content = JsonContent.Create(new { answer = "hi", role = "Owner", isAdmin = true, adminUserId = 1 }),
        };
        request.Headers.Add(TestScheme.Header, $"{Tenant},{MemberOid},{Scope}");
        request.Headers.Add("X-Juple-Admin", "true");
        request.Headers.Add("X-Admin-Role", "Owner");
        request.Headers.Add(TestScheme.ExtraRoleHeader, "Admin"); // even an extra "roles" claim in the token is ignored

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, _service.Calls);
    }

    [Fact]
    public async Task TheActingAdmin_IsAlwaysTheAuthorizedCaller_NeverABodyValue()
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/admin/support/inquiries/7/status")
        {
            Content = JsonContent.Create(new { status = "InProgress", adminUserId = 999 }),
        };
        request.Headers.Add(TestScheme.Header, $"{Tenant},{AdminOid},{Scope}");

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(request)).StatusCode);
        Assert.Equal(1, _service.LastAdminUserId);
    }

    [Fact]
    public async Task AnotherPersonsTokenCannotBorrowTheAdminsGrant()
    {
        // Same tenant, different object id: the grant follows the internal user the token maps to, not the request.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/me", MemberOid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/admin/me", AdminOid)).StatusCode);
    }

    [Fact]
    public void EveryAdminRoute_IsBehindTheAdminPolicy_AndNoOtherControllerUsesIt()
    {
        var controllers = typeof(AdminController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .ToArray();
        foreach (var controller in controllers)
        {
            var route = controller.GetCustomAttributes(typeof(RouteAttribute), inherit: true).Cast<RouteAttribute>().SingleOrDefault()?.Template ?? string.Empty;
            var policy = controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true)
                .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
                .SingleOrDefault()?.Policy;
            if (route.StartsWith("api/v1/admin", StringComparison.Ordinal))
            {
                Assert.True(policy == AuthorizationPolicies.JupleAdmin, $"{controller.Name} must use the Admin policy");
                Assert.DoesNotContain(controller.GetMethods(), method => method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true).Length > 0);
            }
            else
            {
                Assert.NotEqual(AuthorizationPolicies.JupleAdmin, policy);
            }
        }

        Assert.Equal(["AdminAzureCostsController", "AdminController", "AdminCostsController", "AdminExpensesController", "AdminInsightsController", "AdminMembershipController", "AdminNoticesController", "AdminReportsController", "AdminRetentionController", "AdminSupportInquiriesController", "AdminUserLinksController", "AdminWorkspaceController"], controllers.Where(type => type.Namespace == typeof(AdminController).Namespace).Select(type => type.Name).Order().ToArray());
    }

    private Task<HttpResponseMessage> SendAsync(string method, string path, Guid? identity, string scope = Scope, object? body = null)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST" && path.EndsWith("/answer-translation", StringComparison.Ordinal))
            request.Content = JsonContent.Create(new { sourceKo = "확인했습니다", language = "en" });
        if (method == "POST" && path.EndsWith("/notices/translations", StringComparison.Ordinal))
            request.Content = JsonContent.Create(new { title = "제목", body = "본문" });
        if (method == "POST" && path.EndsWith("/azure-report",StringComparison.Ordinal))
            request.Content = JsonContent.Create(new { scope = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/test", month = "2026-10-01" });
        if (method == "PUT")
        {
            request.Content = JsonContent.Create(body ?? (
                path.Contains("/operations/app-version/", StringComparison.Ordinal) ? new { latestBuild = 31, minimumSupportedBuild = 24, version = (string?)null }
                : path.EndsWith("/answer-draft", StringComparison.Ordinal) ? new { sourceKo = "초안", translated = (string?)null, language = "ko" }
                : path.EndsWith("/status", StringComparison.Ordinal) ? new { status = "InProgress" }
                : path.StartsWith("/api/v1/admin/membership/", StringComparison.Ordinal) ? new { requestId = Guid.NewGuid(), kind = "preview", reason = "Admin test" }
                : (object)new { answer = "Thanks" }));
        }

        if (identity is { } oid)
        {
            request.Headers.Add(TestScheme.Header, $"{Tenant},{oid},{scope}");
        }

        return _client.SendAsync(request);
    }

    /// <summary>Stands in for JwtBearer: no header = no identity (401 challenge); otherwise the claims an Entra access token carries.</summary>
    private sealed class TestScheme(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Name = "Test";
        public const string Header = "X-Test-Identity";
        public const string ExtraRoleHeader = "X-Test-Extra-Role-Claim";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(Header, out var value))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var parts = value.ToString().Split(',');
            var claims = new List<Claim>
            {
                new("http://schemas.microsoft.com/identity/claims/tenantid", parts[0]),
                new("http://schemas.microsoft.com/identity/claims/objectidentifier", parts[1]),
                new("http://schemas.microsoft.com/identity/claims/scope", parts[2]),
            };
            if (Request.Headers.TryGetValue(ExtraRoleHeader, out var role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
                claims.Add(new Claim("roles", role.ToString()));
            }

            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Name)), Name)));
        }
    }

    private sealed class FakeAdminIdentities(IReadOnlyDictionary<(Guid Tenant, Guid Object), long> identities) : IAdminIdentityStore
    {
        public Task<long?> FindUserIdAsync(Guid tenantId, Guid objectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(identities.TryGetValue((tenantId, objectId), out var userId) ? (long?)userId : null);

        public Task<bool> ContainsAsync(Guid tenantId, Guid objectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(identities.ContainsKey((tenantId, objectId)));

        public Task<bool> IsOperatorAsync(long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(identities.Values.Contains(userId));
    }

    private sealed record Grant(long UserId, AdminRole Role, bool Active);

    private sealed class FakeGrants(IReadOnlyList<Grant> grants) : IAdminAccessStore
    {
        public Task<AdminAccess?> FindActiveAsync(long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(grants.Where(grant => grant.UserId == userId && grant.Active).Select(grant => new AdminAccess(grant.UserId, grant.Role)).SingleOrDefault());
    }

    [Fact]
    public async Task UserLinkStats_401_403_400_404_200_AndNoLinkContentInTheAnswer()
    {
        const string path = "/api/v1/admin/users/5/link-stats";
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", path, identity: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", path, MemberOid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", path, InactiveAdminOid)).StatusCode);
        Assert.Equal(0, _analyticsStore.UserStatsCalls);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", path + "?range=1y", AdminOid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("GET", "/api/v1/admin/users/404/link-stats", AdminOid)).StatusCode);
        Assert.Equal(1, _analyticsStore.UserStatsCalls);

        var response = await SendAsync("GET", path + "?range=7d", AdminOid);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"range\":\"7d\"", json, StringComparison.Ordinal);
        Assert.Contains("\"liveLinks\":7", json, StringComparison.Ordinal);
        Assert.Contains("\"saved90Days\":4", json, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "url", "title", "memo", "image", "preview" })
        {
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Analytics_RunsOnlyForAnAdmin_AndAnUnknownRangeIs400()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/admin/analytics/overview", identity: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/api/v1/admin/analytics/overview", MemberOid)).StatusCode);
        Assert.Equal(0, _analyticsStore.Calls);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("GET", "/api/v1/admin/analytics/overview?range=1y", AdminOid)).StatusCode);
        Assert.Equal(0, _analyticsStore.Calls);

        var json = await (await SendAsync("GET", "/api/v1/admin/analytics/overview?range=7d", AdminOid)).Content.ReadAsStringAsync();
        Assert.Equal(1, _analyticsStore.Calls);
        Assert.Contains("\"range\":\"7d\"", json, StringComparison.Ordinal);
        Assert.Contains("\"activityTrackingSince\":\"2026-10-19\"", json, StringComparison.Ordinal);
        Assert.Contains("\"countries\":{\"available\":false}", json, StringComparison.Ordinal);
        // Round 6 additions travel in the same answer; with the billing program off there are no trial / paid groups.
        Assert.Contains("\"membership\":{\"billingProgramEnabled\":false,\"programStartAtUtc\":null,\"totalUsers\":20,\"newToday\":0,\"signedUpWithin30Days\":3,\"signedUpOver30Days\":17,\"groups\":null}", json, StringComparison.Ordinal);
        Assert.Contains("\"topHolders\":[{\"jupleId\":\"QZAMQBQK\",\"liveLinks\":40}]", json, StringComparison.Ordinal);
    }

    private sealed class CannedAnalyticsStore : IAdminAnalyticsStore
    {
        public int Calls { get; private set; }

        public Task<AdminAnalyticsOverview> GetOverviewAsync(string range, int days, DateOnly todayUtc, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new AdminAnalyticsOverview(
                range,
                todayUtc.AddDays(-(days - 1)),
                todayUtc,
                nowUtc,
                new DateOnly(2026, 10, 19),
                new AdminAnalyticsUsers(20, 0, 1, 3, 1, 1, 1, 1),
                new AdminAnalyticsLinks(123, 0, 2, 9, 2, 1),
                new AdminAnalyticsCollections(83, 5, 1, 4, 1),
                new AdminAnalyticsPlatforms(1, [new AdminAnalyticsPlatform("Android", 1)]),
                new AdminAnalyticsCountries(false),
                []));
        }

        public Task<AdminMembership> GetMembershipAsync(DateTimeOffset nowUtc, DateOnly todayUtc, DateTimeOffset? programStartAtUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminMembership(programStartAtUtc is not null, programStartAtUtc, 20, 0, 3, 17, null));

        public Task<AdminLinkHoldings> GetLinkHoldingsAsync(int topHolders, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminLinkHoldings(123, 9, 20, 40, 1, [new AdminLinkBucket(0, 0, 11)], [new AdminLinkHolder("QZAMQBQK", 40)]));

        public int UserStatsCalls { get; private set; }

        public Task<AdminUserLinkStats?> GetUserLinkStatsAsync(long userId, string range, int days, DateOnly todayUtc, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            UserStatsCalls++;
            return Task.FromResult<AdminUserLinkStats?>(userId == 404
                ? null
                : new AdminUserLinkStats(userId, "QZAMQBQK", nowUtc, range, todayUtc.AddDays(-(days - 1)), todayUtc, nowUtc, 7, 1, 2, 3, 4, 2, [new AdminUserLinkDay(todayUtc, 2)]));
        }
    }

    private sealed class CannedInsightsStore : IAdminInsightsStore
    {
        public Task<AdminDashboardKpis> KpisAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminDashboardKpis(3, 12, 1, AdminDateRange.SeoulDate(nowUtc), "Asia/Seoul", nowUtc));

        public Task<AdminMetricSeries> SeriesAsync(string metric, AdminDateRange period, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminMetricSeries(metric, period.From, period.Through, "Asia/Seoul", nowUtc, [new AdminMetricPoint(period.Through, 12)], "definition"));

        public Task<AdminUserDirectoryPage> UsersAsync(AdminUserDirectoryQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AdminUserDirectoryPage([], query.Page, query.PageSize, 0, []));

        public Task<AdminUserLinkHistory?> UserLinkHistoryAsync(long userId, bool monthly, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult<AdminUserLinkHistory?>(new AdminUserLinkHistory(userId, "K7MP4Q8N", null, nowUtc, AdminDateRange.SeoulDate(nowUtc), AdminDateRange.SeoulDate(nowUtc), "day", 0, 0, [], "Asia/Seoul", nowUtc));
    }

    private sealed class AcceptingWorkflowStore : IAdminInquiryWorkflowStore
    {
        public Task<string?> GetContentAsync(long inquiryId, CancellationToken cancellationToken = default) => Task.FromResult<string?>("content");

        public Task<bool> RecordContentTranslationAsync(long inquiryId, string? detectedLanguage, string translationKo, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SaveDraftAsync(long inquiryId, string? sourceKo, string? translated, string? language, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<AdminInquiryAnswerOutcome> SendAnswerAsync(long inquiryId, string delivered, string sourceKo, string language, DateTimeOffset? expectedUpdatedAtUtc, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminInquiryAnswerOutcome.Answered);
    }

    private sealed class RecordingAdminService : IAdminService
    {
        private static readonly AdminInquiryDetail Detail = new(
            7, "InProgress", "Bug", null, "content", null, DateTimeOffset.UnixEpoch, null, null, new AdminInquiryDiagnostics(null, null, null, null, null, null), []);

        public int Calls { get; private set; }

        public long? LastAdminUserId { get; private set; }

        public Task<AdminDashboardSummary> GetDashboardSummaryAsync(DateTimeOffset? todayStartUtc, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new AdminDashboardSummary(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 0, 0, 0, 0, 0, 0, 0, 0));
        }

        public Task<AdminUserPage> ListUsersAsync(string? jupleId, long? cursor, int? limit, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new AdminUserPage([], null));
        }

        public Task<AdminInquiryPage> ListInquiriesAsync(string? status, long? cursor, int? limit, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new AdminInquiryPage([], null));
        }

        public Task<AdminInquiryDetail> GetInquiryAsync(long inquiryId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Detail);
        }

        public Task<AdminInquiryDetail> ChangeInquiryStatusAsync(long adminUserId, long inquiryId, string? status, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastAdminUserId = adminUserId;
            return Task.FromResult(Detail);
        }

        public Task<AdminInquiryDetail> AnswerInquiryAsync(long adminUserId, long inquiryId, string? answer, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastAdminUserId = adminUserId;
            return Task.FromResult(Detail);
        }
    }
}
