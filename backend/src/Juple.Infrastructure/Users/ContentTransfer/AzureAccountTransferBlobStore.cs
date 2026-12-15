using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Juple.Infrastructure.Users.ContentTransfer;

/// <summary>Copies in memory (item images and thumbnails are small, bounded WebP files): download, hash, upload with the same headers, read back, hash again.</summary>
public sealed class AzureAccountTransferBlobStore(BlobContainerClient container) : IAccountTransferBlobStore
{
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

    public async Task<BlobCopyOutcome> CopyVerifiedAsync(string source, string destination, CancellationToken cancellationToken)
    {
        var sourceClient = container.GetBlobClient(source);
        var destinationClient = container.GetBlobClient(destination);

        BlobDownloadResult sourceContent = (await sourceClient.DownloadContentAsync(cancellationToken)).Value;
        var sourceBytes = sourceContent.Content.ToArray();
        var sourceHash = Convert.ToHexString(SHA256.HashData(sourceBytes));

        var createdNew = true;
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
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                },
                cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            createdNew = false; // exists: accepted only when its content is identical (checked below)
        }

        var readBack = (await destinationClient.DownloadContentAsync(cancellationToken)).Value.Content.ToArray();
        var destinationHash = Convert.ToHexString(SHA256.HashData(readBack));
        if (readBack.LongLength != sourceBytes.LongLength || !string.Equals(sourceHash, destinationHash, StringComparison.Ordinal))
        {
            if (createdNew)
            {
                await destinationClient.DeleteIfExistsAsync(cancellationToken: CancellationToken.None);
            }

            throw new InvalidOperationException("blobVerificationFailed");
        }

        return new BlobCopyOutcome(sourceBytes.LongLength, sourceHash, createdNew);
    }

    public async Task<bool> DeleteIfExistsAsync(string blobName, CancellationToken cancellationToken) =>
        (await container.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken)).Value;
}
