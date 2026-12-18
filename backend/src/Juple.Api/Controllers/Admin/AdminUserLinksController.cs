using System.Globalization;
using Juple.Api.Authentication;
using Juple.Api.Billing;
using Juple.Api.Configuration;
using Juple.Application.Admin;
using Juple.Domain.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Juple.Api.Controllers.Admin;

/// <summary>
/// Owner only, read only: the links one member has saved (their title, masked address, domain, dates, Collections, own photo and, for one
/// link, the memo). No link is changed or deleted here, no address is fetched, and the Owner check runs on the server for every request.
/// Every look at a member's links is written to the admin audit log (ids and the NAMES of filters only, never a searched value).
/// </summary>
[ApiController]
[Route("api/v1/admin/users/{userId:long}/links")]
[Authorize(Policy = AuthorizationPolicies.JupleAdmin)]
[AllowWhenSubscriptionExpired]
[EnableRateLimiting(RateLimitPolicies.AdminMembership)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminUserLinksController(AdminUserLinkService links, IAdminAccessLog accessLog) : ControllerBase
{
    /// <summary>One page of the member's links with the total / active / trash counts. pageSize 20, 50 or 100.</summary>
    [HttpGet]
    public Task<IActionResult> ListAsync(
        long userId,
        [FromQuery] string? search,
        [FromQuery] string? searchField,
        [FromQuery] string? status,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken) =>
        OwnerAsync(async admin =>
        {
            var result = await links.ListAsync(userId, search, searchField, status, sort, page, pageSize, cancellationToken);
            await RecordAsync(admin, "pii.user.links_viewed", userId.ToString(CultureInfo.InvariantCulture), cancellationToken);
            return Ok(result);
        });

    /// <summary>One link with the member's memo. The address stays masked unless reveal=true (recorded separately).</summary>
    [HttpGet("{linkId:long}")]
    public Task<IActionResult> GetAsync(long userId, long linkId, [FromQuery] bool reveal, CancellationToken cancellationToken) =>
        OwnerAsync(async admin =>
        {
            var result = await links.GetAsync(userId, linkId, reveal, cancellationToken);
            await RecordAsync(
                admin, reveal ? "pii.user.link_address_revealed" : "pii.user.link_viewed",
                $"{userId.ToString(CultureInfo.InvariantCulture)}/{linkId.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
            return Ok(result);
        });

    private Task RecordAsync(AdminAccess admin, string action, string target, CancellationToken cancellationToken)
    {
        var filters = string.Join(',', Request.Query.Keys.Order(StringComparer.Ordinal));
        return accessLog.RecordAsync(
            admin.UserId, action, "UserLink", target, filters.Length == 0 ? null : filters[..Math.Min(filters.Length, 200)], cancellationToken);
    }

    private Task<IActionResult> OwnerAsync(Func<AdminAccess, Task<IActionResult>> action) =>
        AdminResults.RunAsync(this, async () =>
        {
            var admin = AdminRequestContext.GetRequired(HttpContext);
            return admin.Role != AdminRole.Owner
                ? StatusCode(StatusCodes.Status403Forbidden, new { code = "ownerRequired" })
                : await action(admin);
        });
}
