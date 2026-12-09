using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UCEMS.Core.Constants;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Academic Admin review of enrollment requests that need manual approval.
/// </summary>
[Authorize(Roles = AppRoles.AcademicAdmin)]
public class EnrollmentReviewController : Controller
{
    private readonly IEnrollmentReviewService _reviewService;
    private readonly IEnrollmentService _enrollmentService;

    public EnrollmentReviewController(IEnrollmentReviewService reviewService, IEnrollmentService enrollmentService)
    {
        _reviewService = reviewService;
        _enrollmentService = enrollmentService;
    }

    private string CurrentAdminId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    /// <summary>
    /// Lists requests waiting for review, oldest first.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var pending = await _reviewService.GetPendingReviewsAsync(ct);
        return View(pending);
    }

    /// <summary>
    /// Confirms a pending request after rechecking eligibility and seats.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(EnrollmentDecisionViewModel model, CancellationToken ct)
    {
        var res = await _reviewService.AdminDecideAsync(
            model.EnrollmentId, CurrentAdminId, approve: true, model.Reason, ct);

        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Rejects a pending request. A reason is required.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(EnrollmentDecisionViewModel model, CancellationToken ct)
    {
        var res = await _reviewService.AdminDecideAsync(
            model.EnrollmentId, CurrentAdminId, approve: false, model.Reason, ct);

        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Downloads the evidence file of any request. The file is streamed through the app, so storage stays private.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Evidence(int id, CancellationToken ct)
    {
        var file = await _enrollmentService.OpenEvidenceForAdminAsync(id, ct);
        return file is null ? NotFound() : File(file.Content, "application/octet-stream", file.FileName);
    }
}