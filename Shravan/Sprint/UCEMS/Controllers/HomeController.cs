using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Role-based dashboards and the common error pages.
/// </summary>
[Authorize]
public class HomeController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IEnrollmentService _enrollments;
    private readonly IAcademicTermService _terms;

    public HomeController(ApplicationDbContext db, IEnrollmentService enrollments, IAcademicTermService terms)
    {
        _db = db;
        _enrollments = enrollments;
        _terms = terms;
    }

    /// <summary>
    /// Redirects to the dashboard for the user's role.
    /// </summary>
    public IActionResult Index() =>
        User.IsInRole(AppRoles.AcademicAdmin)
            ? RedirectToAction(nameof(AdminDashboard))
            : RedirectToAction(nameof(StudentDashboard));

    /// <summary>
    /// Shows the student's active term, request counts by status and the 6 latest requests.
    /// </summary>
    [Authorize(Roles = AppRoles.Student)]
    public async Task<IActionResult> StudentDashboard(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var user = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        var activeTerm = await _terms.GetActiveTermAsync(ct);
        var list = await _enrollments.GetStudentEnrollmentsAsync(userId, ct);

        var vm = new StudentDashboardViewModel
        {
            FullName = user.FullName,
            RollNumber = user.StudentRollNumber,
            ActiveTerm = activeTerm,
            ConfirmedCount = list.Count(r => r.Status == EnrollmentStatus.Confirmed),
            ProcessingOrPendingCount = list.Count(r => r.Status == EnrollmentStatus.Submitted || r.Status == EnrollmentStatus.PendingReview),
            DraftCount = list.Count(r => r.Status == EnrollmentStatus.Draft),
            RecentRequests = list.Take(6).ToList()
        };
        return View(vm);
    }

    /// <summary>
    /// Shows the active term, active batches, pending reviews and seat usage.
    /// </summary>
    [Authorize(Roles = AppRoles.AcademicAdmin)]
    public async Task<IActionResult> AdminDashboard(CancellationToken ct)
    {
        var activeTerm = await _terms.GetActiveTermAsync(ct);
        var batches = await _db.CourseBatches.AsNoTracking().Where(b => b.Course.IsActive && b.Term.IsActive).ToListAsync(ct);
        var pending = await _db.EnrollmentRequests.AsNoTracking().CountAsync(r => r.Status == EnrollmentStatus.PendingReview, ct);

        var vm = new AdminDashboardViewModel
        {
            ActiveTerm = activeTerm,
            ActiveBatchesCount = batches.Count,
            PendingReviewsCount = pending,
            ConfirmedSeatsCount = batches.Sum(b => b.EnrolledCount),
            TotalCapacity = batches.Sum(b => b.MaxCapacity)
        };
        return View(vm);
    }

    /// <summary>
    /// Common error page used by the global exception handler; never shows stack traces.
    /// </summary>
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View();

    /// <summary>
    /// Shows a friendly page for an HTTP error status code.
    /// </summary>
    /// <param name="code">Status code passed by the status code pages middleware, e.g. 400, 403 or 404.</param>
    [AllowAnonymous]
    public new IActionResult StatusCode(int code)
    {
        ViewBag.StatusCode = code;
        ViewBag.Title = code switch
        {
            400 => "Invalid Request (400)",
            403 => "Access Denied (403)",
            404 => "Page Not Found (404)",
            _ => $"Request Error ({code})"
        };
        ViewBag.Message = code switch
        {
            400 => "The form session expired or the request was invalid. Please go back and try again.",
            403 => "You do not have permission to access this resource.",
            404 => "The page or record you requested could not be found.",
            _ => "We could not complete your request right now."
        };
        return View();
    }
}