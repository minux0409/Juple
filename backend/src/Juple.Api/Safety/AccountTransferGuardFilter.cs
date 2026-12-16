using Juple.Application.Identity;
using Juple.Application.Users;
using Juple.Application.Users.CurrentUser;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Juple.Api.Safety;

/// <summary>
/// While an operator-run content transfer (or its rollback) is at work on an account (either side), every authenticated CHANGE by that account is
/// refused with 423 <c>accountTransferInProgress</c> - including the paths the general account restriction deliberately allows
/// (collection lock password, profile, push devices, support, billing, account deletion). Reads, sign-in/out and the session
/// bootstrap stay available; anonymous requests (store notifications), background jobs and other members are never touched. Not the
/// general restriction: it exists only while the transfer works (the Running record, ended by recovery after a crash, and the account
/// write lock, ended by the database when the operator's session ends).
/// </summary>
public sealed class AccountTransferGuardFilter(
    IExternalIdentityAccessor externalIdentityAccessor,
    ICurrentJupleUserAccessor currentUserAccessor,
    IAccountTransferGuard guard) : IAsyncActionFilter
{
    public const string Code = "accountTransferInProgress";

    public static bool IsExempt(string method, string path)
    {
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        {
            return true;
        }

        return path.StartsWith("/api/v1/auth/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/admin", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/v1/users/me/bootstrap", StringComparison.OrdinalIgnoreCase);
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (context.HttpContext.User.Identity?.IsAuthenticated != true || IsExempt(request.Method, request.Path.Value ?? string.Empty))
        {
            await next();
            return;
        }

        long userId;
        try
        {
            userId = (await currentUserAccessor.GetRequiredAsync(externalIdentityAccessor.GetRequired(), context.HttpContext.RequestAborted)).UserId;
        }
        catch (CurrentJupleUserNotFoundException)
        {
            await next();
            return;
        }

        // Held until the action has finished, so a transfer cannot move data while this request is still changing it.
        await using var write = await guard.TryBeginWriteAsync(userId, context.HttpContext.RequestAborted);
        if (write is null)
        {
            context.Result = SafetyProblems.Create(
                StatusCodes.Status423Locked, "This account's data is being moved. Changes are paused for a moment; you can still read your data.", Code);
            return;
        }

        await next();
    }
}
