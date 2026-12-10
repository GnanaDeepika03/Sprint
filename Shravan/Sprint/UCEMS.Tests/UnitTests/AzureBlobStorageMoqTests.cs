using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using UCEMS.Core.DTOs;
using UCEMS.Core.Extensions;
using UCEMS.Core.Services;
using UCEMS.Core.Services.Dispatchers;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Tests.UnitTests;

/// <summary>
/// <see cref="AzureBlobStorageService"/> with the Azure SDK clients mocked (no storage account needed),
/// and the local/Azure switch in <see cref="CoreServiceCollectionExtensions.AddUcemsCore"/>.
/// </summary>
public class AzureBlobStorageMoqTests
{
    private readonly Mock<BlobServiceClient> _account = new();
    private readonly Mock<BlobContainerClient> _requests = new();
    private readonly Mock<BlobContainerClient> _evidence = new();
    private readonly Mock<BlobClient> _blob = new();

    public AzureBlobStorageMoqTests()
    {
        _requests.SetupGet(c => c.Name).Returns("enrollment-requests");
        _evidence.SetupGet(c => c.Name).Returns("enrollment-evidence");
        _account.Setup(a => a.GetBlobContainerClient("enrollment-requests")).Returns(_requests.Object);
        _account.Setup(a => a.GetBlobContainerClient("enrollment-evidence")).Returns(_evidence.Object);
    }

    private static IConfiguration Config(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(values ?? new()).Build();

    [Fact(DisplayName = "Moq Azure: submission JSON is uploaded as <id>.json to enrollment-requests with a JSON content type")]
    public async Task UploadSubmissionJson_WritesJsonBlob()
    {
        var payload = new EnrollmentSubmissionBlobDto { SubmissionIdentifier = Guid.NewGuid(), EnrollmentId = 7, StudentId = "s1", BatchId = 3 };
        BinaryData? uploaded = null;
        BlobUploadOptions? options = null;
        _requests.Setup(c => c.GetBlobClient($"{payload.SubmissionIdentifier}.json")).Returns(_blob.Object);
        _blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((data, opts, _) => { uploaded = data; options = opts; })
            .ReturnsAsync(Mock.Of<Response<BlobContentInfo>>());

        var path = await new AzureBlobStorageService(_account.Object, Config()).UploadSubmissionJsonAsync(payload);

        Assert.Equal($"enrollment-requests/{payload.SubmissionIdentifier}.json", path);
        Assert.Equal("application/json", options!.HttpHeaders.ContentType);
        Assert.Equal(payload.SubmissionIdentifier, uploaded!.ToObjectFromJson<EnrollmentSubmissionBlobDto>()!.SubmissionIdentifier);
        _blob.Verify(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "Moq Azure: evidence is uploaded to enrollment-evidence/<id>/<file name> without client folders")]
    public async Task UploadEvidence_WritesUnderSubmissionFolder()
    {
        var submissionId = Guid.NewGuid();
        _evidence.Setup(c => c.GetBlobClient($"{submissionId}/proof.pdf")).Returns(_blob.Object);
        _blob.Setup(b => b.UploadAsync(It.IsAny<Stream>(), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<Response<BlobContentInfo>>());

        var path = await new AzureBlobStorageService(_account.Object, Config())
            .UploadEvidenceAsync(submissionId, "some/folder/proof.pdf", new MemoryStream([1, 2, 3]));

        Assert.Equal($"enrollment-evidence/{submissionId}/proof.pdf", path);
        _blob.Verify(b => b.UploadAsync(It.IsAny<Stream>(), true, It.IsAny<CancellationToken>()), Times.Once);
        _requests.Verify(c => c.GetBlobClient(It.IsAny<string>()), Times.Never);
    }

    [Fact(DisplayName = "Moq Azure: evidence is streamed from enrollment-evidence with its original file name")]
    public async Task OpenEvidence_StreamsBlob()
    {
        var submissionId = Guid.NewGuid();
        var content = new MemoryStream([1, 2, 3]);
        _evidence.Setup(c => c.GetBlobClient($"{submissionId}/proof.pdf")).Returns(_blob.Object);
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobDownloadStreamingResult(content: content), Mock.Of<Response>()));

        var file = await new AzureBlobStorageService(_account.Object, Config())
            .OpenEvidenceAsync($"enrollment-evidence/{submissionId}/proof.pdf");

        Assert.NotNull(file);
        Assert.Equal("proof.pdf", file.FileName);
        Assert.Same(content, file.Content);
    }

    [Fact(DisplayName = "Moq Azure: a path outside the evidence container is refused without calling storage")]
    public async Task OpenEvidence_RequestContainerPath_ReturnsNull()
    {
        var file = await new AzureBlobStorageService(_account.Object, Config())
            .OpenEvidenceAsync($"enrollment-requests/{Guid.NewGuid()}.json");

        Assert.Null(file);
        _evidence.Verify(c => c.GetBlobClient(It.IsAny<string>()), Times.Never);
        _requests.Verify(c => c.GetBlobClient(It.IsAny<string>()), Times.Never);
    }

    [Fact(DisplayName = "Moq Azure: a missing evidence blob returns null instead of throwing")]
    public async Task OpenEvidence_MissingBlob_ReturnsNull()
    {
        _evidence.Setup(c => c.GetBlobClient(It.IsAny<string>())).Returns(_blob.Object);
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(404, "BlobNotFound"));

        var file = await new AzureBlobStorageService(_account.Object, Config())
            .OpenEvidenceAsync($"enrollment-evidence/{Guid.NewGuid()}/gone.pdf");

        Assert.Null(file);
    }

    [Fact(DisplayName = "Moq Azure: container names can be overridden from configuration")]
    public void Constructor_UsesConfiguredContainerNames()
    {
        var account = new Mock<BlobServiceClient>();
        account.Setup(a => a.GetBlobContainerClient(It.IsAny<string>())).Returns(Mock.Of<BlobContainerClient>());

        _ = new AzureBlobStorageService(account.Object, Config(new()
        {
            ["Blob:RequestContainerName"] = "req-test",
            ["Blob:EvidenceContainerName"] = "ev-test"
        }));

        account.Verify(a => a.GetBlobContainerClient("req-test"), Times.Once);
        account.Verify(a => a.GetBlobContainerClient("ev-test"), Times.Once);
    }

    [Fact(DisplayName = "DI: with Blob:ServiceUri set, the app uses Azure Blob Storage and the Azure dispatcher")]
    public void AddUcemsCore_WithServiceUri_UsesAzure()
    {
        var config = Config(new() { ["Blob:ServiceUri"] = "https://stucemstest.blob.core.windows.net" });
        var services = new ServiceCollection().AddSingleton(config);

        services.AddUcemsCore(config);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.IsType<AzureBlobStorageService>(scope.ServiceProvider.GetRequiredService<IBlobStorageService>());
        Assert.IsType<AzureBlobEnrollmentDispatcher>(scope.ServiceProvider.GetRequiredService<IEnrollmentDispatcher>());
    }

    [Fact(DisplayName = "DI: with Blob:ConnectionString set, the app uses Azure Blob Storage without IAM RBAC")]
    public void AddUcemsCore_WithConnectionString_UsesAzure()
    {
        var config = Config(new()
        {
            ["Blob:ConnectionString"] = "DefaultEndpointsProtocol=https;AccountName=stucemscontrib;AccountKey=dGVzdGtleQ==;EndpointSuffix=core.windows.net"
        });
        var services = new ServiceCollection().AddSingleton(config);

        services.AddUcemsCore(config);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var client = scope.ServiceProvider.GetRequiredService<BlobServiceClient>();
        Assert.Equal("stucemscontrib", client.AccountName);
        Assert.IsType<AzureBlobStorageService>(scope.ServiceProvider.GetRequiredService<IBlobStorageService>());
        Assert.IsType<AzureBlobEnrollmentDispatcher>(scope.ServiceProvider.GetRequiredService<IEnrollmentDispatcher>());
    }

    [Fact(DisplayName = "DI: when both Blob:ConnectionString and Blob:ServiceUri are set, ConnectionString takes precedence")]
    public void AddUcemsCore_WithBothConnectionStringAndServiceUri_PrefersConnectionString()
    {
        var config = Config(new()
        {
            ["Blob:ServiceUri"] = "https://stucemsrbac.blob.core.windows.net",
            ["Blob:ConnectionString"] = "DefaultEndpointsProtocol=https;AccountName=stucemscontrib;AccountKey=dGVzdGtleQ==;EndpointSuffix=core.windows.net"
        });
        var services = new ServiceCollection().AddSingleton(config);

        services.AddUcemsCore(config);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var client = scope.ServiceProvider.GetRequiredService<BlobServiceClient>();
        Assert.Equal("stucemscontrib", client.AccountName);
        Assert.IsType<AzureBlobStorageService>(scope.ServiceProvider.GetRequiredService<IBlobStorageService>());
        Assert.IsType<AzureBlobEnrollmentDispatcher>(scope.ServiceProvider.GetRequiredService<IEnrollmentDispatcher>());
    }

    [Fact(DisplayName = "DI: without Blob:ConnectionString or Blob:ServiceUri, the app uses local storage and immediate processing")]
    public void AddUcemsCore_WithoutServiceUri_UsesLocal()
    {
        var services = new ServiceCollection();

        services.AddUcemsCore(Config());

        Assert.Equal(typeof(LocalStubBlobStorageService), services.Single(d => d.ServiceType == typeof(IBlobStorageService)).ImplementationType);
        Assert.Equal(typeof(LocalImmediateEnrollmentDispatcher), services.Single(d => d.ServiceType == typeof(IEnrollmentDispatcher)).ImplementationType);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(BlobServiceClient));
    }
}
