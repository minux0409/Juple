using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Juple.Infrastructure.Users.ContentTransfer;

/// <summary>Copies in memory (item images and thumbnails are small, bounded WebP files): download, hash, upload with the same headers, read back, hash again.</summary>
public sealed class AzureAccountTransferBlobStore(BlobContainerClient container) : IAccountTransferBlobStore
{
    /// <summary>Blob metadata key holding the marker of the transfer run that created a copy.</summary>
    public const string MarkerKey = "juplexfer";

    public async Task<long?> GetLengthAsync(string blobName, CancellationToken cancellationToken)
    {
        try
        {
            var properties = await container.GetBlobClient(blobName).GetPropertiesAsync(cancellationToken: cancellationToken);
            return properties.Value.ContentLength;
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    public async Task<BlobCopyOutcome> CopyVerifiedAsync(string source, string destination, string ownerMarker, CancellationToken cancellationToken)
    {
        var sourceClient = container.GetBlobClient(source);
        var destinationClient = container.GetBlobClient(destination);

        BlobDownloadResult sourceContent = (await sourceClient.DownloadContentAsync(cancellationToken)).Value;
        var sourceBytes = sourceContent.Content.ToArray();
        var sourceHash = Convert.ToHexString(SHA256.HashData(sourceBytes));

        try
        {
            await destinationClient.UploadAsync(
                new BinaryData(sourceBytes),
                new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders
                    {
                        ContentType = sourceContent.Details.ContentType,
                        CacheControl = sourceContent.Details.CacheControl,
                    },
                    Metadata = new Dictionary<string, string> { [MarkerKey] = ownerMarker },
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                },
                cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            // exists: accepted only when its content is identical (checked below)
        }

        BlobDownloadResult destinationContent = (await destinationClient.DownloadContentAsync(cancellationToken)).Value;
        var readBack = destinationContent.Content.ToArray();
        // Read back rather than inferred from the upload call: a retried upload that had already succeeded answers "exists" for our own blob.
        var createdNew = HasMarker(destinationContent.Details.Metadata, ownerMarker);
        var destinationHash = Convert.ToHexString(SHA256.HashData(readBack));
        if (readBack.LongLength != sourceBytes.LongLength || !string.Equals(sourceHash, destinationHash, StringComparison.Ordinal))
        {
            if (createdNew)
            {
                await DeleteIfCreatedByAsync(destination, ownerMarker, CancellationToken.None);
            }

            throw new InvalidOperationException("blobVerificationFailed");
        }

        return new BlobCopyOutcome(sourceBytes.LongLength, sourceHash, createdNew);
    }

    public async Task<bool> DeleteIfCreatedByAsync(string blobName, string ownerMarker, CancellationToken cancellationToken)
    {
        var client = container.GetBlobClient(blobName);
        try
        {
            var properties = (await client.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
            if (!HasMarker(properties.Metadata, ownerMarker))
            {
                return false;
            }

            return (await client.DeleteIfExistsAsync(
                conditions: new BlobRequestConditions { IfMatch = properties.ETag }, cancellationToken: cancellationToken)).Value;
        }
        catch (RequestFailedException exception) when (exception.Status is 404 or 412)
        {
            return false;
        }
    }

    private static bool HasMarker(IDictionary<string, string> metadata, string ownerMarker) =>
        metadata.TryGetValue(MarkerKey, out var marker) && string.Equals(marker, ownerMarker, StringComparison.Ordinal);
}
