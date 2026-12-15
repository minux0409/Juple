namespace Juple.Application.Users;

/// <summary>
/// True while an operator-run content transfer (earlier sign-in account -> new social account) is IN PROGRESS for the account, as
/// either side. While it is, the account must not change (the transfer plan was fixed for exactly this data) and must not be deleted
/// (the transfer needs both rows). Reading, signing in and out, and provider/store/system notifications are never blocked by this.
/// </summary>
public interface IAccountTransferGuard
{
    Task<bool> IsTransferInProgressAsync(long userId, CancellationToken cancellationToken = default);
}
