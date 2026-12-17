using System.Globalization;
using Juple.Application.Admin;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Juple.Api.Authentication;

/// <summary>
/// Records that an operator read, or processed, members' personal data, after the action succeeded and before the answer leaves.
/// If the record cannot be written the request fails: access to personal data is never unrecorded. Only the action, the target id
/// from the route and the NAMES of the query filters are kept - never a searched value, a body, a token or any member data.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AdminDataAccessAuditAttribute(string action, string targetType) : Attribute, IAsyncActionFilter
{
    public string Action { get; } = action;

    public string TargetType { get; } = targetType;

    /// <summary>The route value that names the one member record; without it the access was to a list.</summary>
    public string? TargetRouteKey { get; init; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Exception is not null
            || (executed.Result as IStatusCodeActionResult)?.StatusCode is >= 300)
        {
            return;
        }

        var target = TargetRouteKey is not null && context.RouteData.Values.TryGetValue(TargetRouteKey, out var value)
            ? Convert.ToString(value, CultureInfo.InvariantCulture)!
            : "list";
        var filters = string.Join(',', context.HttpContext.Request.Query.Keys.Order(StringComparer.Ordinal));
        await context.HttpContext.RequestServices.GetRequiredService<IAdminAccessLog>().RecordAsync(
            AdminRequestContext.GetRequired(context.HttpContext).UserId, Action, TargetType, target,
            filters.Length == 0 ? null : filters[..Math.Min(filters.Length, 200)], context.HttpContext.RequestAborted);
    }
}
