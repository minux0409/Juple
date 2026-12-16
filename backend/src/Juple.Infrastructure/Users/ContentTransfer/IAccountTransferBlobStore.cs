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
    /// A destination that already exists with identical content is reused (<c>CreatedNew</c> false); one with different content throws and is
    /// left exactly as it was. The source is never modified. A blob this call creates carries <paramref name="ownerMarker"/> from the moment it
    /// exists, so who made it stays provable even if the process dies right after; <c>CreatedNew</c> means "carries this marker".
    /// </summary>
    Task<BlobCopyOutcome> CopyVerifiedAsync(string source, string destination, string ownerMarker, CancellationToken cancellationToken);

    /// <summary>
    /// The only delete: removes the blob only if it carries exactly this marker and is unchanged since that was read (ETag). Anything whose
    /// creator cannot be proven - no marker, another marker, changed meanwhile, already gone - is left alone and false is returned.
    /// </summary>
    Task<bool> DeleteIfCreatedByAsync(string blobName, string ownerMarker, CancellationToken cancellationToken);
}
