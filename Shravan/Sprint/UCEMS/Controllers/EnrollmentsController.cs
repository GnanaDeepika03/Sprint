using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UCEMS.Core.Constants;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Student enrollment requests. The student id always comes from the signed-in user, never from form input.
/// Course eligibility is enforced server-side on every draft creation and submission endpoint to prevent API-level bypasses.
/// </summary>
[Authorize(Roles = AppRoles.Student)]
public class EnrollmentsController : Controller
{
    private static readonly string[] AllowedEvidenceExtensions = [".pdf", ".jpg", ".jpeg", ".png"];
    private const long MaxEvidenceBytes = 5 * 1024 * 1024;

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

    // ALWAYS read StudentId from logged-in cookie - NEVER from form input!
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
    /// Shows the apply form for a batch with an eligibility check. Redirects to the catalog if the batch is missing.
    /// </summary>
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
    /// Validates eligibility server-side, then creates a draft and optionally submits it.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(EnrollmentDraftViewModel model, string? submitAction = "submit", CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Invalid enrollment request.";
            return RedirectToAction(nameof(Apply), new { batchId = model.BatchId });
        }

        var fileError = ValidateEvidenceFile(model.EvidenceFile);
        if (fileError is not null)
        {
            TempData["Error"] = fileError;
            return RedirectToAction(nameof(Apply), new { batchId = model.BatchId });
        }

        var eligibility = await _eligibilityService.ValidateEligibilityAsync(CurrentUserId, model.BatchId, null, ct);
        if (eligibility is { Succeeded: false })
        {
            TempData["Error"] = $"You are not eligible for this course. {eligibility.Message}";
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
    /// Creates a draft request without submitting it, enforcing eligibility server-side.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(EnrollmentDraftViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return RedirectToAction(nameof(Apply), new { batchId = model.BatchId });

        var eligibility = await _eligibilityService.ValidateEligibilityAsync(CurrentUserId, model.BatchId, null, ct);
        if (eligibility is { Succeeded: false })
        {
            TempData["Error"] = $"You are not eligible for this course. {eligibility.Message}";
            return RedirectToAction(nameof(Apply), new { batchId = model.BatchId });
        }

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
    /// Submits a draft with an optional evidence file after enforcing eligibility and file rules server-side.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int id, IFormFile? evidenceFile, CancellationToken ct)
    {
        var fileError = ValidateEvidenceFile(evidenceFile);
        if (fileError is not null)
        {
            TempData["Error"] = fileError;
            return RedirectToAction(nameof(Index));
        }

        var draft = await _enrollmentService.GetStudentEnrollmentByIdAsync(CurrentUserId, id, ct);
        if (draft is not null)
        {
            var eligibility = await _eligibilityService.ValidateEligibilityAsync(CurrentUserId, draft.BatchId, draft.EnrollmentId, ct);
            if (eligibility is { Succeeded: false })
            {
                TempData["Error"] = $"You are not eligible for this course. {eligibility.Message}";
                return RedirectToAction(nameof(Index));
            }
        }

        Stream? stream = null;
        string? fileName = null;
        if (evidenceFile is { Length: > 0 })
        {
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

    private static string? ValidateEvidenceFile(IFormFile? evidenceFile)
    {
        if (evidenceFile is not { Length: > 0 })
            return null;

        if (evidenceFile.Length > MaxEvidenceBytes)
            return "Evidence file must be 5 MB or smaller.";

        if (!string.IsNullOrWhiteSpace(evidenceFile.FileName))
        {
            var ext = Path.GetExtension(evidenceFile.FileName);
            if (!AllowedEvidenceExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                return "Invalid evidence file type. Allowed formats: PDF, JPG, PNG.";
        }

        return null;
    }
}
