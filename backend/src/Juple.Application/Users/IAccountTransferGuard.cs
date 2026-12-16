namespace Juple.Application.Users;

/// <summary>
/// True while an operator-run content transfer (earlier sign-in account -> new social account) is IN PROGRESS for the account, as
/// either side. While it is, the account must not change (the transfer plan was fixed for exactly this data) and must not be deleted
/// (the transfer needs both rows). Reading, signing in and out, and provider/store/system notifications are never blocked by this.
/// </summary>
public interface IAccountTransferGuard
{
    Task<bool> IsTransferInProgressAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts one change by (or to) the account: null when a transfer is at work on it. Dispose when the change is finished - a transfer
    /// that starts meanwhile waits until then.
    /// </summary>
    Task<IAsyncDisposable?> TryBeginWriteAsync(long userId, CancellationToken cancellationToken = default);
}
