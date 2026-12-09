using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UCEMS.Core.Constants;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Student enrollment requests. The student id always comes from the signed-in user, never from form input.
/// </summary>
[Authorize(Roles = AppRoles.Student)]
public class EnrollmentsController : Controller
{
    private readonly IEnrollmentService _enrollmentService;
    private readonly ICourseCatalogService _catalogService;
    private readonly IEnrollmentEligibilityService _eligibilityService;

    public EnrollmentsController(
        IEnrollmentService enrollmentService,
        ICourseCatalogService catalogService,
        IEnrollmentEligibilityService eligibilityService)
    {
        _enrollmentService = enrollmentService;
        _catalogService = catalogService;
        _eligibilityService = eligibilityService;
    }

    // ALWAYS read StudentId from logged-in cookie — NEVER from form input!
    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    /// <summary>
    /// Lists the signed-in student's requests, newest first.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var list = await _enrollmentService.GetStudentEnrollmentsAsync(CurrentUserId, ct);
        return View(list);
    }

    /// <summary>
    /// Shows the apply form for a batch with an eligibility preview. Redirects to the catalog if the batch is missing.
    /// </summary>
    /// <param name="batchId">Batch selected in the catalog.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet]
    public async Task<IActionResult> Apply(int? batchId, CancellationToken ct)
    {
        if (!batchId.HasValue || batchId.Value <= 0)
        {
            TempData["Error"] = "Please select a valid course batch from the catalog.";
            return RedirectToAction("Index", "CoursesAndBatches");
        }

        var batch = await _catalogService.GetBatchWithDetailsAsync(batchId.Value, ct);
        if (batch is null)
        {
            TempData["Error"] = $"Course batch #{batchId.Value} was not found.";
            return RedirectToAction("Index", "CoursesAndBatches");
        }

        var eligibility = await _eligibilityService.ValidateEligibilityAsync(CurrentUserId, batch.BatchId, null, ct);
        ViewBag.Batch = batch;
        ViewBag.EligibilityMessage = eligibility.Message;
        ViewBag.IsEligible = eligibility.Succeeded;

        return View(new EnrollmentDraftViewModel { BatchId = batch.BatchId });
    }

    /// <summary>
    /// Creates a draft, then either stops there or submits it.
    /// </summary>
    /// <param name="model">Selected batch and optional evidence file.</param>
    /// <param name="submitAction"><c>"draft"</c> to only save the draft; any other value submits it.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(EnrollmentDraftViewModel model, string? submitAction = "submit", CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Invalid enrollment request.";
            return RedirectToAction(nameof(Apply), new { batchId = model.BatchId });
        }

        var draftRes = await _enrollmentService.CreateDraftAsync(CurrentUserId, model.BatchId, ct);
        if (!draftRes.Succeeded)
        {
            TempData["Error"] = draftRes.Message;
            return RedirectToAction(nameof(Index));
        }

        if (string.Equals(submitAction, "draft", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Success"] = "Draft saved. You can submit it anytime before registration closes.";
            return RedirectToAction(nameof(Index));
        }

        return await Submit(draftRes.Data, model.EvidenceFile, ct);
    }

    /// <summary>
    /// Creates a draft request without submitting it.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(EnrollmentDraftViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return RedirectToAction(nameof(Apply), new { batchId = model.BatchId });
        var result = await _enrollmentService.CreateDraftAsync(CurrentUserId, model.BatchId, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Deletes one of the student's drafts.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var result = await _enrollmentService.DeleteDraftAsync(CurrentUserId, id, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Submits a draft with an optional evidence file and shows the tracking id.
    /// </summary>
    /// <param name="id">Draft enrollment id.</param>
    /// <param name="evidenceFile">Optional evidence file; files over 5 MB are rejected.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int id, IFormFile? evidenceFile, CancellationToken ct)
    {
        Stream? stream = null;
        string? fileName = null;
        if (evidenceFile is { Length: > 0 })
        {
            if (evidenceFile.Length > 5 * 1024 * 1024)
            {
                TempData["Error"] = "Evidence file must be 5 MB or smaller.";
                return RedirectToAction(nameof(Index));
            }
            stream = evidenceFile.OpenReadStream();
            fileName = evidenceFile.FileName;
        }

        await using (stream)
        {
            var result = await _enrollmentService.SubmitDraftAsync(CurrentUserId, id, stream, fileName, ct);
            TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded
                ? $"Request submitted (Tracking ID: {result.Data}). Checks are in progress."
                : result.Message;
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Withdraws a request before the term's withdrawal deadline.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Withdraw(int id, CancellationToken ct)
    {
        var result = await _enrollmentService.WithdrawAsync(CurrentUserId, id, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Downloads the evidence file of one of the student's own requests. The file is streamed through the app,
    /// so storage stays private. Returns 404 for other students' requests, so their ids are not revealed.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Evidence(int id, CancellationToken ct)
    {
        var file = await _enrollmentService.OpenOwnEvidenceAsync(CurrentUserId, id, ct);
        return file is null ? NotFound() : File(file.Content, "application/octet-stream", file.FileName);
    }
}