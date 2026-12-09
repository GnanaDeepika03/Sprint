using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;
using UCEMS.Core.DTOs;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Core.Services;

/// <summary>
/// Azure Blob Storage implementation, used when <c>Blob:ServiceUri</c> is configured.
/// Writes to private containers; returns container-relative paths, never SAS URLs.
/// Uploading a <c>.json</c> request blob is what triggers Event Grid and the Logic App.
/// </summary>
public class AzureBlobStorageService : IBlobStorageService
{
    private readonly BlobContainerClient _requests;
    private readonly BlobContainerClient _evidence;

    /// <summary>
    /// Creates the service for the request and evidence containers.
    /// </summary>
    /// <param name="client">Storage account client, authenticated with Managed Identity in Azure.</param>
    /// <param name="config">Optional <c>Blob:RequestContainerName</c> and <c>Blob:EvidenceContainerName</c>; defaults are <c>enrollment-requests</c> and <c>enrollment-evidence</c>.</param>
    public AzureBlobStorageService(BlobServiceClient client, IConfiguration config)
    {
        _requests = client.GetBlobContainerClient(config["Blob:RequestContainerName"] ?? "enrollment-requests");
        _evidence = client.GetBlobContainerClient(config["Blob:EvidenceContainerName"] ?? "enrollment-evidence");
    }

    /// <inheritdoc/>
    public async Task<string> UploadEvidenceAsync(Guid submissionId, string fileName, Stream content, CancellationToken ct = default)
    {
        var blobName = $"{submissionId}/{Path.GetFileName(fileName)}";
        await _evidence.GetBlobClient(blobName).UploadAsync(content, overwrite: true, ct);
        return $"{_evidence.Name}/{blobName}";
    }

    /// <inheritdoc/>
    public async Task<string> UploadSubmissionJsonAsync(EnrollmentSubmissionBlobDto payload, CancellationToken ct = default)
    {
        var blobName = $"{payload.SubmissionIdentifier}.json";
        await _requests.GetBlobClient(blobName).UploadAsync(
            BinaryData.FromObjectAsJson(payload),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" } },
            ct);
        return $"{_requests.Name}/{blobName}";
    }

    /// <inheritdoc/>
    public async Task<EvidenceFile?> OpenEvidenceAsync(string evidencePath, CancellationToken ct = default)
    {
        var prefix = $"{_evidence.Name}/";
        if (!evidencePath.StartsWith(prefix, StringComparison.Ordinal)) return null;

        var blobName = evidencePath[prefix.Length..];
        try
        {
            var download = await _evidence.GetBlobClient(blobName).DownloadStreamingAsync(new BlobDownloadOptions(), ct);
            return new EvidenceFile(download.Value.Content, Path.GetFileName(blobName));
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }
}
