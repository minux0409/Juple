using System.Security.Cryptography;
using System.Text;
using Juple.Application.Identity;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Admin;

namespace Juple.Application.Admin;

/// <summary>The account a deletion request is about, as the store knows it. No content, only counts.</summary>
public sealed record MemberDeletionTarget(
    long UserId,
    ExternalIdentityPrincipal Identity,
    bool IsOperator,
    bool IsSocialAccount,
    DateTimeOffset CreatedAtUtc,
    int LinkCount,
    int OwnedCollectionCount,
    bool HasStoreSubscription);

public interface IMemberDeletionStore
{
    Task<MemberDeletionTarget?> FindTargetByJupleIdAsync(string jupleId, CancellationToken cancellationToken = default);

    Task<MemberDeletionTarget?> FindTargetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Saves the request and its audit record together, and closes every earlier open request for the same account.</summary>
    Task<long> CreateAsync(MemberDeletionRequest request, long adminUserId, CancellationToken cancellationToken = default);

    Task<MemberDeletionRequest?> FindAsync(long requestId, CancellationToken cancellationToken = default);

    /// <summary>Counts one attempt, atomically, on an open request; false when it is closed or out of attempts.</summary>
    Task<bool> TryReserveAttemptAsync(long requestId, DateTimeOffset nowUtc, int maxAttempts, CancellationToken cancellationToken = default);

    /// <summary>Gives the counted attempt back: the code was right.</summary>
    Task RefundAttemptAsync(long requestId, CancellationToken cancellationToken = default);

    Task RecordWrongCodeAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Closes an open request for this caller alone, so one code can never start two deletions.</summary>
    Task<bool> TryClaimAsync(long requestId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Reopens a claimed request whose deletion failed.</summary>
    Task ReleaseClaimAsync(long requestId, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default);

    Task RecordConfirmedAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task CompleteAsync(long requestId, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
}

/// <param name="SignInEmail">Read from the sign-in directory, not from the requester: the code must be sent THERE.</param>
public sealed record MemberDeletionStarted(
    long RequestId,
    string SignInEmail,
    string VerificationCode,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset AccountCreatedAtUtc,
    int LinkCount,
    int OwnedCollectionCount,
    bool HasStoreSubscription);

public sealed class MemberDeletionException(string code) : Exception("The member deletion was refused: " + code)
{
    public string Code { get; } = code;

    public const string OwnerRequired = "ownerRoleRequired";
    public const string NotFound = "memberNotFound";
    public const string OperatorAccount = "operatorAccount";
    public const string SelfServiceAccount = "selfServiceAccount";
    public const string DirectoryDeletionDisabled = "directoryDeletionDisabled";
    public const string NoSignInEmail = "signInEmailUnavailable";
    public const string RequestClosed = "requestClosed";
    public const string WrongCode = "wrongVerificationCode";
    public const string ConfirmationMismatch = "confirmationMismatch";
    public const string TransferInProgress = "accountTransferInProgress";
}

/// <summary>
/// Deletion for a member of the earlier email sign-in who can no longer sign in to do it themselves. Owner role only, two steps:
/// (1) the server reads the account's sign-in address from the directory and issues a one-time code, which the operator mails to
/// THAT address; (2) the requester answers with the code from it, and the operator enters it. Knowing an email address or a Juple ID
/// is therefore not enough. The server cannot see the mail: that the code came back from that address is the operator's check.
/// Operator accounts are never deleted here, and Google / Apple accounts delete themselves in the app.
/// </summary>
public sealed class AdminMemberDeletionService(
    IMemberDeletionStore store,
    IEntraIdentityDirectory directory,
    IDeleteAccountService deleteAccountService,
    EntraAccountDeletionOptions entraOptions,
    TimeProvider timeProvider,
    Juple.Application.Users.IAccountTransferGuard? transferGuard = null)
{
    private const int MaxFailedAttempts = 5;
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    public async Task<MemberDeletionStarted> StartAsync(
        long adminUserId, bool isOwner, string? jupleId, string? reference, CancellationToken cancellationToken = default)
    {
        RequireOwner(isOwner);
        var code = (jupleId ?? string.Empty).Replace("-", string.Empty).Trim().ToUpperInvariant();
        var trimmed = reference?.Trim();
        if (code.Length == 0)
        {
            throw new InvalidAdminRequestException("jupleId", "A Juple ID is required.");
        }

        if (trimmed is not { Length: > 0 and <= MemberDeletionRequest.ReferenceMaxLength })
        {
            throw new InvalidAdminRequestException("reference", $"A support reference of 1..{MemberDeletionRequest.ReferenceMaxLength} characters is required.");
        }

        var target = Eligible(await store.FindTargetByJupleIdAsync(code, cancellationToken));
        var email = await directory.GetSignInEmailAsync(target.Identity, cancellationToken)
            ?? throw new MemberDeletionException(MemberDeletionException.NoSignInEmail);
        var verificationCode = RandomNumberGenerator.GetString(CodeAlphabet, 10);
        var now = timeProvider.GetUtcNow();
        var expiresAtUtc = now + Lifetime;
        var requestId = await store.CreateAsync(
            new MemberDeletionRequest(target.UserId, adminUserId, trimmed, Hash(verificationCode), now, expiresAtUtc), adminUserId, cancellationToken);
        return new MemberDeletionStarted(
            requestId, email, verificationCode, expiresAtUtc, target.CreatedAtUtc, target.LinkCount, target.OwnedCollectionCount,
            target.HasStoreSubscription);
    }

    public async Task CompleteAsync(
        long adminUserId, bool isOwner, long requestId, string? verificationCode, string? confirmJupleId, bool confirm,
        CancellationToken cancellationToken = default)
    {
        RequireOwner(isOwner);
        var now = timeProvider.GetUtcNow();
        var request = await store.FindAsync(requestId, cancellationToken);
        // The attempt is counted before the code is looked at: parallel guesses cannot pass the limit together.
        if (request is null || !await store.TryReserveAttemptAsync(requestId, now, MaxFailedAttempts, cancellationToken))
        {
            throw new MemberDeletionException(MemberDeletionException.RequestClosed);
        }

        if (!CryptographicOperations.FixedTimeEquals(request.CodeHash, Hash((verificationCode ?? string.Empty).Trim().ToUpperInvariant())))
        {
            await store.RecordWrongCodeAsync(requestId, adminUserId, now, cancellationToken);
            throw new MemberDeletionException(MemberDeletionException.WrongCode);
        }

        await store.RefundAttemptAsync(requestId, cancellationToken);

        // Everything is checked again now: the account may have changed since the code was sent.
        var target = Eligible(await store.FindTargetByUserIdAsync(request.TargetUserId, cancellationToken));
        var confirmed = (confirmJupleId ?? string.Empty).Replace("-", string.Empty).Trim().ToUpperInvariant();
        if (!confirm || (await store.FindTargetByJupleIdAsync(confirmed, cancellationToken))?.UserId != target.UserId)
        {
            throw new MemberDeletionException(MemberDeletionException.ConfirmationMismatch);
        }

        // An operator-run content transfer needs both accounts for its whole run; deleting one would strand it.
        // Held for the whole deletion, so a transfer cannot start on an account that is being deleted either.
        await using var targetWrite = transferGuard is null
            ? null
            : await transferGuard.TryBeginWriteAsync(target.UserId, cancellationToken)
                ?? throw new MemberDeletionException(MemberDeletionException.TransferInProgress);

        if (!await store.TryClaimAsync(requestId, now, cancellationToken))
        {
            throw new MemberDeletionException(MemberDeletionException.RequestClosed);
        }

        try
        {
            await store.RecordConfirmedAsync(requestId, adminUserId, now, cancellationToken);
            // The same deletion the person would have run: all data, and the directory account through its durable task.
            await deleteAccountService.DeleteAsync(target.UserId, cancellationToken);
        }
        catch
        {
            await store.ReleaseClaimAsync(requestId, request.ExpiresAtUtc, CancellationToken.None);
            throw;
        }

        await store.CompleteAsync(requestId, adminUserId, timeProvider.GetUtcNow(), cancellationToken);
    }

    private MemberDeletionTarget Eligible(MemberDeletionTarget? target)
    {
        if (target is null)
        {
            throw new MemberDeletionException(MemberDeletionException.NotFound);
        }

        if (target.IsOperator)
        {
            throw new MemberDeletionException(MemberDeletionException.OperatorAccount);
        }

        if (target.IsSocialAccount)
        {
            throw new MemberDeletionException(MemberDeletionException.SelfServiceAccount);
        }

        // Without the directory deletion the sign-in account would silently survive the data.
        if (!entraOptions.Enabled || target.Identity.TenantId != entraOptions.TenantId)
        {
            throw new MemberDeletionException(MemberDeletionException.DirectoryDeletionDisabled);
        }

        return target;
    }

    private static void RequireOwner(bool isOwner)
    {
        if (!isOwner)
        {
            throw new MemberDeletionException(MemberDeletionException.OwnerRequired);
        }
    }

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
