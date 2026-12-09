using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Moq;
using UCEMS.Core.DTOs;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.Controllers;
using UCEMS.Web.ViewModels;

namespace UCEMS.Tests.UnitTests;

/// <summary>
/// <see cref="EnrollmentsController"/> with all services mocked and a fake signed-in student.
/// </summary>
public class EnrollmentsControllerMoqTests
{
    private const string SignedInStudentId = "student-A";

    private readonly Mock<IEnrollmentService> _enrollments = new();
    private readonly Mock<IEnrollmentEligibilityService> _eligibility = new();
    private readonly EnrollmentsController _controller;

    public EnrollmentsControllerMoqTests()
    {
        _eligibility
            .Setup(e => e.ValidateEligibilityAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult.Ok("Eligible"));

        _controller = new EnrollmentsController(_enrollments.Object, Mock.Of<ICourseCatalogService>(), _eligibility.Object);
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, SignedInStudentId)], "Test"))
        };
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        _controller.TempData = new TempDataDictionary(httpContext, Mock.Of<ITempDataProvider>());
    }

    [Fact(DisplayName = "Moq T03: withdraw always acts as the signed-in student")]
    public async Task Withdraw_UsesSignedInStudentId()
    {
        _enrollments.Setup(s => s.WithdrawAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult.Ok("Enrollment withdrawn."));

        var result = await _controller.Withdraw(42, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        _enrollments.Verify(s => s.WithdrawAsync(SignedInStudentId, 42, It.IsAny<CancellationToken>()), Times.Once);
        _enrollments.VerifyNoOtherCalls();
    }

    [Fact(DisplayName = "Moq: evidence over 5 MB is rejected before the service is called")]
    public async Task Submit_OversizedEvidence_NotSubmitted()
    {
        var file = new Mock<IFormFile>();
        file.Setup(f => f.Length).Returns(6 * 1024 * 1024);

        await _controller.Submit(42, file.Object, CancellationToken.None);

        Assert.Equal("Evidence file must be 5 MB or smaller.", _controller.TempData["Error"]);
        _enrollments.VerifyNoOtherCalls();
    }

    [Fact(DisplayName = "Moq: evidence download asks for the signed-in student's file and returns it as an attachment")]
    public async Task Evidence_ReturnsSignedInStudentsFile()
    {
        var content = new MemoryStream([1, 2, 3]);
        _enrollments.Setup(s => s.OpenOwnEvidenceAsync(SignedInStudentId, 42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EvidenceFile(content, "proof.pdf"));

        var result = Assert.IsType<FileStreamResult>(await _controller.Evidence(42, CancellationToken.None));

        Assert.Same(content, result.FileStream);
        Assert.Equal("proof.pdf", result.FileDownloadName);
        Assert.Equal("application/octet-stream", result.ContentType);
    }

    [Fact(DisplayName = "Moq T03: evidence download returns 404 when the request is not the student's")]
    public async Task Evidence_NotOwned_NotFound()
    {
        _enrollments.Setup(s => s.OpenOwnEvidenceAsync(SignedInStudentId, 42, It.IsAny<CancellationToken>()))
            .ReturnsAsync((EvidenceFile?)null);

        Assert.IsType<NotFoundResult>(await _controller.Evidence(42, CancellationToken.None));
        _enrollments.Verify(s => s.OpenEvidenceForAdminAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact(DisplayName = "Moq: 'Save draft' creates a draft and does not submit it")]
    public async Task Apply_SaveDraft_DoesNotSubmit()
    {
        _enrollments.Setup(s => s.CreateDraftAsync(SignedInStudentId, 5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<int>.Ok(99, "Draft saved."));

        await _controller.Apply(new EnrollmentDraftViewModel { BatchId = 5 }, "draft", CancellationToken.None);

        _enrollments.Verify(s => s.CreateDraftAsync(SignedInStudentId, 5, It.IsAny<CancellationToken>()), Times.Once);
        _enrollments.Verify(s => s.SubmitDraftAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<Stream?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact(DisplayName = "Moq: 'Submit' creates a draft and submits that same draft")]
    public async Task Apply_Submit_SubmitsNewDraft()
    {
        _enrollments.Setup(s => s.CreateDraftAsync(SignedInStudentId, 5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<int>.Ok(99, "Draft saved."));
        _enrollments.Setup(s => s.SubmitDraftAsync(SignedInStudentId, 99, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Guid>.Ok(Guid.NewGuid(), "Submitted."));

        await _controller.Apply(new EnrollmentDraftViewModel { BatchId = 5 }, "submit", CancellationToken.None);

        _enrollments.Verify(s => s.SubmitDraftAsync(SignedInStudentId, 99, null, null, It.IsAny<CancellationToken>()), Times.Once);
        Assert.StartsWith("Request submitted", (string)_controller.TempData["Success"]!);
    }

    [Fact(DisplayName = "Moq: ineligible student is blocked from applying before any draft is created")]
    public async Task Apply_Ineligible_BlockedServerSide()
    {
        _eligibility
            .Setup(e => e.ValidateEligibilityAsync(SignedInStudentId, 5, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult.Fail("Eligibility check failed: Missing prerequisite(s): CS-101."));

        var result = await _controller.Apply(new EnrollmentDraftViewModel { BatchId = 5 }, "submit", CancellationToken.None);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Apply", redirect.ActionName);
        Assert.Contains("You are not eligible for this course.", (string)_controller.TempData["Error"]!);
        _enrollments.VerifyNoOtherCalls();
    }
}
