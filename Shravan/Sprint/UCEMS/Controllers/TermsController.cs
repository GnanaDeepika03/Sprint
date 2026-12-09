using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UCEMS.Core.Constants;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Academic Admin management of academic terms.
/// </summary>
[Authorize(Roles = AppRoles.AcademicAdmin)]
public class TermsController : Controller
{
    private readonly IAcademicTermService _terms;
    public TermsController(IAcademicTermService terms) => _terms = terms;

    /// <summary>
    /// Lists all terms, newest first, along with the validated create-term form.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(new TermsIndexViewModel
        {
            Terms = await _terms.GetAllAsync(ct),
            NewTerm = new CreateTermViewModel()
        });

    /// <summary>
    /// Creates an active term. Browser-local datetime-local values are converted accurately to UTC using
    /// <see cref="CreateTermViewModel.TimezoneOffsetMinutes"/> so newly created terms open immediately as expected.
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "NewTerm")] CreateTermViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(nameof(Index), new TermsIndexViewModel
            {
                Terms = await _terms.GetAllAsync(ct),
                NewTerm = model
            });
        }

        var term = new AcademicTerm
        {
            TermName = model.TermName.Trim(),
            RegistrationStartDate = EnrollmentWindowHelper.NormalizeToUtc(model.RegistrationStartDate!.Value, model.TimezoneOffsetMinutes),
            RegistrationEndDate = EnrollmentWindowHelper.NormalizeToUtc(model.RegistrationEndDate!.Value, model.TimezoneOffsetMinutes),
            WithdrawalDeadline = EnrollmentWindowHelper.NormalizeToUtc(model.WithdrawalDeadline!.Value, model.TimezoneOffsetMinutes),
            EnrollmentStatus = TermEnrollmentStatus.Normalize(model.EnrollmentStatus) ?? TermEnrollmentStatus.Open,
            IsActive = true
        };

        var res = await _terms.CreateTermAsync(term, ct);
        if (!res.Succeeded)
        {
            if (res.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                || res.Message.Contains("Term Name", StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError("NewTerm.TermName", res.Message);
            }
            else if (res.Message.Contains("End Date", StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError("NewTerm.RegistrationEndDate", res.Message);
            }
            else if (res.Message.Contains("Withdrawal", StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError("NewTerm.WithdrawalDeadline", res.Message);
            }
            else if (res.Message.Contains("Upcoming", StringComparison.OrdinalIgnoreCase)
                || res.Message.Contains("Enrollment Status", StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError("NewTerm.EnrollmentStatus", res.Message);
            }
            else
            {
                ModelState.AddModelError(string.Empty, res.Message);
            }

            return View(nameof(Index), new TermsIndexViewModel
            {
                Terms = await _terms.GetAllAsync(ct),
                NewTerm = model
            });
        }

        TempData["Success"] = res.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Updates an existing academic term's name, dates, and enrollment status.
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditTermViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            var firstError = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage
                ?? "Please fill in all required term fields.";
            TempData["Error"] = firstError;
            return RedirectToAction(nameof(Index));
        }

        var term = new AcademicTerm
        {
            TermId = model.TermId,
            TermName = model.TermName.Trim(),
            RegistrationStartDate = EnrollmentWindowHelper.NormalizeToUtc(model.RegistrationStartDate!.Value, model.TimezoneOffsetMinutes),
            RegistrationEndDate = EnrollmentWindowHelper.NormalizeToUtc(model.RegistrationEndDate!.Value, model.TimezoneOffsetMinutes),
            WithdrawalDeadline = EnrollmentWindowHelper.NormalizeToUtc(model.WithdrawalDeadline!.Value, model.TimezoneOffsetMinutes),
            EnrollmentStatus = TermEnrollmentStatus.Normalize(model.EnrollmentStatus) ?? TermEnrollmentStatus.Open
        };

        var res = await _terms.UpdateTermAsync(term, ct);
        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Updates an academic term's enrollment status (Upcoming, Open, or Closed).
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(int id, string enrollmentStatus, CancellationToken ct)
    {
        var res = await _terms.UpdateEnrollmentStatusAsync(id, enrollmentStatus, ct);
        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Activates or deactivates a term.
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id, CancellationToken ct)
    {
        var res = await _terms.ToggleActiveAsync(id, ct);
        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index));
    }
}