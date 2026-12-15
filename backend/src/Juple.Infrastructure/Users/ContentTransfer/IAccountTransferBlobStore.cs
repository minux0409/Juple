namespace Juple.Infrastructure.Users.ContentTransfer;

public sealed record BlobCopyOutcome(long Length, string Sha256, bool CreatedNew);

/// <summary>
/// The only Blob operations the account content transfer needs. Blobs are always COPIED (never moved): the earlier account's originals stay
/// exactly where they are until that account is deleted by the normal deletion flow.
/// </summary>
public interface IAccountTransferBlobStore
{
    /// <summary>The blob's length, or null when it does not exist.</summary>
    Task<long?> GetLengthAsync(string blobName, CancellationToken cancellationToken);

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/> and verifies the result (length and SHA-256 read back from the destination).
    /// A destination that already exists with identical content is reused (<c>CreatedNew</c> false); one with different content throws. The source is never modified.
    /// </summary>
    Task<BlobCopyOutcome> CopyVerifiedAsync(string source, string destination, CancellationToken cancellationToken);

    Task<bool> DeleteIfExistsAsync(string blobName, CancellationToken cancellationToken);
}
