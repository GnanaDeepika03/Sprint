using Microsoft.EntityFrameworkCore;
using Moq;
using UCEMS.Core.Constants;
using UCEMS.Core.DTOs;
using UCEMS.Core.Services;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Tests.UnitTests;

/// <summary>
/// <see cref="EnrollmentService.SubmitDraftAsync"/> with Blob Storage and the dispatcher mocked.
/// </summary>
public sealed class EnrollmentServiceMoqTests : IDisposable
{
    private readonly UnitTestDb _db = new();
    private readonly Mock<IBlobStorageService> _blob = new();
    private readonly Mock<IEnrollmentDispatcher> _dispatcher = new();

    private EnrollmentService CreateService() => new(_db.Context, _blob.Object, _dispatcher.Object);

    [Fact(DisplayName = "Moq: submit uploads the evidence first, then dispatches the JSON once")]
    public async Task Submit_UploadsEvidenceBeforeDispatching()
    {
        var draft = await _db.SeedRequestAsync();
        const string evidencePath = "enrollment-evidence/proof.pdf";
        const string jsonPath = "enrollment-requests/request.json";

        var blob = new Mock<IBlobStorageService>(MockBehavior.Strict);
        var dispatcher = new Mock<IEnrollmentDispatcher>(MockBehavior.Strict);
        var sequence = new MockSequence();
        blob.InSequence(sequence)
            .Setup(b => b.UploadEvidenceAsync(draft.SubmissionIdentifier, "proof.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(evidencePath);
        dispatcher.InSequence(sequence)
            .Setup(d => d.DispatchAsync(
                It.Is<EnrollmentSubmissionBlobDto>(p => p.SubmissionIdentifier == draft.SubmissionIdentifier && p.EvidenceBlobPath == evidencePath),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<string>.Ok(jsonPath));

        var service = new EnrollmentService(_db.Context, blob.Object, dispatcher.Object);
        var result = await service.SubmitDraftAsync(draft.StudentId, draft.EnrollmentId, new MemoryStream([1, 2, 3]), "proof.pdf");

        Assert.True(result.Succeeded, result.Message);
        dispatcher.Verify(d => d.DispatchAsync(It.IsAny<EnrollmentSubmissionBlobDto>(), It.IsAny<CancellationToken>()), Times.Once);
        var saved = await _db.ReloadAsync(draft.EnrollmentId);
        Assert.Equal(EnrollmentStatus.Submitted, saved.Status);
        Assert.Equal(jsonPath, saved.JsonBlobUrl);
    }

    [Fact(DisplayName = "Moq: submit without evidence dispatches only the JSON")]
    public async Task Submit_WithoutEvidence_SkipsEvidenceUpload()
    {
        var draft = await _db.SeedRequestAsync();
        _dispatcher.Setup(d => d.DispatchAsync(It.IsAny<EnrollmentSubmissionBlobDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<string>.Ok("enrollment-requests/request.json"));

        var result = await CreateService().SubmitDraftAsync(draft.StudentId, draft.EnrollmentId, null, null);

        Assert.True(result.Succeeded, result.Message);
        _blob.Verify(b => b.UploadEvidenceAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        _dispatcher.Verify(d => d.DispatchAsync(It.Is<EnrollmentSubmissionBlobDto>(p => p.EvidenceBlobPath == null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "Moq T06: closed registration uploads and dispatches nothing")]
    public async Task Submit_ClosedRegistration_TouchesNoStorage()
    {
        var draft = await _db.SeedRequestAsync(registrationOpen: false);

        var result = await CreateService().SubmitDraftAsync(draft.StudentId, draft.EnrollmentId, new MemoryStream([1]), "proof.pdf");

        Assert.False(result.Succeeded);
        Assert.Equal("Registration window is closed.", result.Message);
        _blob.VerifyNoOtherCalls();
        _dispatcher.VerifyNoOtherCalls();
    }

    [Fact(DisplayName = "Moq T03: submitting another student's draft uploads and dispatches nothing")]
    public async Task Submit_OtherStudentsDraft_TouchesNoStorage()
    {
        var draft = await _db.SeedRequestAsync();

        var result = await CreateService().SubmitDraftAsync("someone-else", draft.EnrollmentId, null, null);

        Assert.False(result.Succeeded);
        Assert.Equal(EnrollmentStatus.Draft, (await _db.ReloadAsync(draft.EnrollmentId)).Status);
        _blob.VerifyNoOtherCalls();
        _dispatcher.VerifyNoOtherCalls();
    }

    [Fact(DisplayName = "Moq: a student opens own evidence from the stored path")]
    public async Task OpenOwnEvidence_ReadsStoredPath()
    {
        var request = await SeedRequestWithEvidenceAsync("enrollment-evidence/abc/proof.pdf");
        var file = new EvidenceFile(new MemoryStream([1]), "proof.pdf");
        _blob.Setup(b => b.OpenEvidenceAsync("enrollment-evidence/abc/proof.pdf", It.IsAny<CancellationToken>())).ReturnsAsync(file);

        var result = await CreateService().OpenOwnEvidenceAsync(request.StudentId, request.EnrollmentId);

        Assert.Same(file, result);
    }

    [Fact(DisplayName = "Moq T03: another student's evidence is never read from storage")]
    public async Task OpenOwnEvidence_OtherStudent_TouchesNoStorage()
    {
        var request = await SeedRequestWithEvidenceAsync("enrollment-evidence/abc/proof.pdf");

        var result = await CreateService().OpenOwnEvidenceAsync("someone-else", request.EnrollmentId);

        Assert.Null(result);
        _blob.VerifyNoOtherCalls();
    }

    [Fact(DisplayName = "Moq: admin opens any request's evidence; a request without evidence touches no storage")]
    public async Task OpenEvidenceForAdmin()
    {
        var withEvidence = await SeedRequestWithEvidenceAsync("enrollment-evidence/abc/proof.pdf");
        _blob.Setup(b => b.OpenEvidenceAsync("enrollment-evidence/abc/proof.pdf", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EvidenceFile(new MemoryStream([1]), "proof.pdf"));

        Assert.NotNull(await CreateService().OpenEvidenceForAdminAsync(withEvidence.EnrollmentId));

        using var otherDb = new UnitTestDb();
        var noEvidence = await otherDb.SeedRequestAsync(EnrollmentStatus.Submitted);
        var strictBlob = new Mock<IBlobStorageService>(MockBehavior.Strict);
        var service = new EnrollmentService(otherDb.Context, strictBlob.Object, _dispatcher.Object);
        Assert.Null(await service.OpenEvidenceForAdminAsync(noEvidence.EnrollmentId));
    }

    private async Task<Core.Entities.EnrollmentRequest> SeedRequestWithEvidenceAsync(string evidencePath)
    {
        var request = await _db.SeedRequestAsync(EnrollmentStatus.Submitted);
        var tracked = await _db.Context.EnrollmentRequests.SingleAsync(r => r.EnrollmentId == request.EnrollmentId);
        tracked.EvidenceBlobUrl = evidencePath;
        await _db.Context.SaveChangesAsync();
        _db.Context.ChangeTracker.Clear();
        return request;
    }

    public void Dispose() => _db.Dispose();
}
