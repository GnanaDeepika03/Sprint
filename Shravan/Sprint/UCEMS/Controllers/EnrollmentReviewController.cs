using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UCEMS.Core.Constants;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Academic Admin review of enrollment requests across all academic terms (current and previous).
/// </summary>
[Authorize(Roles = AppRoles.AcademicAdmin)]
public class EnrollmentReviewController : Controller
{
    private readonly IEnrollmentReviewService _reviewService;
    private readonly IEnrollmentService _enrollmentService;
    private readonly IAcademicTermService _termService;

    public EnrollmentReviewController(
        IEnrollmentReviewService reviewService,
        IEnrollmentService enrollmentService,
        IAcademicTermService termService)
    {
        _reviewService = reviewService;
        _enrollmentService = enrollmentService;
        _termService = termService;
    }

    private string CurrentAdminId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    /// <summary>
    /// Lists enrollment requests across all academic terms, optionally filtered by term and status.
    /// Defaults to PendingReview across ALL academic terms (both current and previous).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(int? termId = null, string? status = null, CancellationToken ct = default)
    {
        var effectiveStatus = string.IsNullOrWhiteSpace(status) ? EnrollmentStatus.PendingReview : status;
        var terms = await _termService.GetAllAsync(ct);
        var requests = await _reviewService.GetReviewsAsync(termId, effectiveStatus, ct);
        var allPending = await _reviewService.GetPendingReviewsAsync(ct);

        var vm = new EnrollmentReviewPageViewModel
        {
            Requests = requests,
            Terms = terms,
            SelectedTermId = termId,
            SelectedStatus = effectiveStatus,
            TotalPendingAcrossAllTerms = allPending.Count,
            PendingCountByTerm = allPending
                .GroupBy(r => r.Batch.Term.TermName)
                .ToDictionary(g => g.Key, g => g.Count())
        };

        return View(vm);
    }

    /// <summary>
    /// Confirms a pending request after rechecking eligibility and seats.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(EnrollmentDecisionViewModel model, int? termId = null, string? status = null, CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Invalid enrollment review request.";
            return RedirectToAction(nameof(Index), new { termId, status });
        }

        var res = await _reviewService.AdminDecideAsync(
            model.EnrollmentId, CurrentAdminId, approve: true, model.Reason, ct);

        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index), new { termId, status });
    }

    /// <summary>
    /// Rejects a pending request. A reason is required.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(EnrollmentDecisionViewModel model, int? termId = null, string? status = null, CancellationToken ct = default)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model.Reason))
        {
            TempData["Error"] = "A rejection reason is required.";
            return RedirectToAction(nameof(Index), new { termId, status });
        }

        var res = await _reviewService.AdminDecideAsync(
            model.EnrollmentId, CurrentAdminId, approve: false, model.Reason, ct);

        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index), new { termId, status });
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