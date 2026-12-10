using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Course catalog for all signed-in users, and course and batch setup for Academic Admins.
/// </summary>
[Authorize]
public class CoursesAndBatchesController : Controller
{
    private readonly ICourseCatalogService _catalog;
    private readonly IEnrollmentEligibilityService _eligibility;
    private readonly ApplicationDbContext _db;

    public CoursesAndBatchesController(
        ICourseCatalogService catalog,
        IEnrollmentEligibilityService eligibility,
        ApplicationDbContext db)
    {
        _db = db;
        _catalog = catalog;
        _eligibility = eligibility;
    }

    /// <summary>
    /// Shows active course batches. For students, evaluates eligibility per batch so ineligible courses
    /// remain visible with clear reasons and disabled enrollment controls.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(string? search, bool onlyAvailable = false, CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.OnlyAvailable = onlyAvailable;

        var batches = await _catalog.GetActiveCatalogAsync(search, onlyAvailable, ct);
        var isStudent = User.IsInRole(AppRoles.Student);
        string? studentId = null;

        if (isStudent)
        {
            studentId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            ViewBag.CompletedCourseIds = await _db.StudentCompletedCourses
                .AsNoTracking()
                .Where(sc => sc.StudentId == studentId)
                .Select(sc => sc.CourseId)
                .ToListAsync(ct);
        }
        else if (User.IsInRole(AppRoles.AcademicAdmin))
        {
            ViewBag.AllCourses = await _catalog.GetActiveCoursesAsync(ct);
        }

        var nowUtc = DateTime.UtcNow;
        var items = new List<CatalogBatchItemViewModel>(batches.Count);
        foreach (var b in batches)
        {
            var seatsLeft = Math.Max(0, b.MaxCapacity - b.EnrolledCount);
            var fillPct = b.MaxCapacity == 0 ? 100 : (int)Math.Round((double)b.EnrolledCount / b.MaxCapacity * 100);
            var windowState = EnrollmentWindowHelper.GetTermState(b.Term, nowUtc);

            var item = new CatalogBatchItemViewModel
            {
                Batch = b,
                WindowState = windowState,
                SeatsLeft = seatsLeft,
                FillPercent = fillPct,
                IsEligible = true
            };

            if (isStudent && studentId is not null)
            {
                var check = await _eligibility.ValidateEligibilityAsync(studentId, b.BatchId, null, ct);
                item.IsEligible = check.Succeeded;
                if (!check.Succeeded)
                    item.EligibilityReason = check.Message;
            }

            items.Add(item);
        }

        return View(items);
    }

    /// <summary>
    /// Shows the batch create or edit form where administrators select from predefined courses and instructors.
    /// </summary>
    [HttpGet, Authorize(Roles = AppRoles.AcademicAdmin)]
    public async Task<IActionResult> Upsert(int? id, CancellationToken ct)
    {
        await PopulateBatchFormDropdownsAsync(ct);

        if (id.HasValue && id.Value > 0)
        {
            var existing = await _catalog.GetBatchWithDetailsAsync(id.Value, ct);
            if (existing is null)
            {
                TempData["Error"] = "Batch not found.";
                return RedirectToAction(nameof(Index));
            }

            var firstSlot = existing.Schedules.FirstOrDefault();
            return View(new CourseBatchUpsertViewModel
            {
                BatchId = existing.BatchId,
                CourseId = existing.CourseId,
                TermId = existing.TermId,
                BatchCode = existing.BatchCode,
                InstructorName = existing.InstructorName,
                MaxCapacity = existing.MaxCapacity,
                RequiresManualApproval = existing.RequiresManualApproval,
                DayOfWeek = firstSlot?.DayOfWeek ?? 1,
                StartTime = firstSlot?.StartTime ?? new TimeSpan(10, 0, 0),
                EndTime = firstSlot?.EndTime ?? new TimeSpan(11, 30, 0),
                RoomNumber = firstSlot?.RoomNumber
            });
        }

        var terms = (List<AcademicTerm>)ViewBag.Terms;
        var defaultTerm = terms.FirstOrDefault(t => EnrollmentWindowHelper.IsTermRegistrationOpen(t))
            ?? terms.FirstOrDefault(t => t.IsActive)
            ?? terms.FirstOrDefault();

        return View(new CourseBatchUpsertViewModel
        {
            TermId = defaultTerm?.TermId
        });
    }

    /// <summary>
    /// Creates or updates a batch using a predefined Course and predefined Instructor selected from dropdowns.
    /// </summary>
    [HttpPost, Authorize(Roles = AppRoles.AcademicAdmin), ValidateAntiForgeryToken]
    public async Task<IActionResult> Upsert(CourseBatchUpsertViewModel vm, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(vm.BatchCode))
            vm.BatchCode = vm.BatchCode.Trim().ToUpperInvariant();

        if (!ModelState.IsValid)
        {
            await PopulateBatchFormDropdownsAsync(ct);
            return View(vm);
        }

        var selectedCourse = await _db.Courses
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.CourseId == vm.CourseId!.Value && c.IsActive, ct);

        if (selectedCourse is null)
        {
            ModelState.AddModelError(nameof(vm.CourseId), "Selected course does not exist or is inactive.");
            await PopulateBatchFormDropdownsAsync(ct);
            return View(vm);
        }

        var selectedTerm = await _db.AcademicTerms
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TermId == vm.TermId!.Value, ct);

        if (selectedTerm is null)
        {
            ModelState.AddModelError(nameof(vm.TermId), "Selected academic term does not exist.");
            await PopulateBatchFormDropdownsAsync(ct);
            return View(vm);
        }

        var batch = new CourseBatch
        {
            BatchId = vm.BatchId ?? 0,
            CourseId = selectedCourse.CourseId,
            TermId = selectedTerm.TermId,
            BatchCode = vm.BatchCode,
            //InstructorName = vm.InstructorName.Trim(),
            InstructorName = vm.InstructorName?.Trim() ?? string.Empty,

            MaxCapacity = vm.MaxCapacity!.Value,
            RequiresManualApproval = vm.RequiresManualApproval
        };
        var schedules = new List<BatchSchedule>
        {
            new()
            {
                DayOfWeek = vm.DayOfWeek!.Value,
                StartTime = vm.StartTime!.Value,
                EndTime = vm.EndTime!.Value,
                RoomNumber = string.IsNullOrWhiteSpace(vm.RoomNumber) ? null : vm.RoomNumber.Trim()
            }
        };

        bool succeeded;
        string message;
        if (vm.BatchId.HasValue && vm.BatchId.Value > 0)
        {
            var upd = await _catalog.UpdateBatchAsync(batch, schedules, ct);
            succeeded = upd.Succeeded;
            message = upd.Message;
        }
        else
        {
            var crt = await _catalog.CreateBatchAsync(batch, schedules, ct);
            succeeded = crt.Succeeded;
            message = crt.Message;
        }

        if (!succeeded)
        {
            if (message.Contains("Batch ID", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError(nameof(vm.BatchCode), message);
            else if (message.Contains("Instructor", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError(nameof(vm.InstructorName), message);
            else if (message.Contains("capacity", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError(nameof(vm.MaxCapacity), message);
            else if (message.Contains("End Time", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError(nameof(vm.EndTime), message);
            else if (message.Contains("Room", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError(nameof(vm.RoomNumber), message);
            else
                ModelState.AddModelError(string.Empty, message);

            await PopulateBatchFormDropdownsAsync(ct);
            return View(vm);
        }

        TempData["Success"] = vm.BatchId.HasValue
            ? $"Batch {batch.BatchCode} ({selectedCourse.CourseCode}) updated."
            : $"Batch {batch.BatchCode} ({selectedCourse.CourseCode}) saved.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Shows the dedicated master course creation page for Academic Admins.
    /// </summary>
    [HttpGet, Authorize(Roles = AppRoles.AcademicAdmin)]
    public async Task<IActionResult> CreateCourse(CancellationToken ct)
    {
        ViewBag.Courses = await _catalog.GetActiveCoursesAsync(ct);
        return View(new CreateCourseViewModel());
    }

    /// <summary>
    /// Creates a new master course with strict Course ID regex validation and uniqueness enforcement.
    /// </summary>
    [HttpPost, Authorize(Roles = AppRoles.AcademicAdmin), ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCourse(CreateCourseViewModel vm, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(vm.CourseCode))
            vm.CourseCode = vm.CourseCode.Trim().ToUpperInvariant();

        if (!ModelState.IsValid)
        {
            ViewBag.Courses = await _catalog.GetActiveCoursesAsync(ct);
            return View(vm);
        }

        var course = new Course
        {
            CourseCode = vm.CourseCode,
            CourseTitle = vm.CourseTitle.Trim(),
            Description = vm.Description?.Trim(),
            Credits = vm.Credits!.Value,
            IsActive = true
        };

        var prereqs = vm.PrerequisiteCourseId.HasValue ? new List<int> { vm.PrerequisiteCourseId.Value } : null;
        var res = await _catalog.CreateCourseAsync(course, prereqs, ct);
        if (!res.Succeeded)
        {
            if (res.Message.Contains("Course ID", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError(nameof(vm.CourseCode), res.Message);
            else
                ModelState.AddModelError(string.Empty, res.Message);

            ViewBag.Courses = await _catalog.GetActiveCoursesAsync(ct);
            return View(vm);
        }

        TempData["Success"] = res.Message;
        return RedirectToAction(nameof(Upsert));
    }

    /// <summary>
    /// Creates a course with optional prerequisites and returns to the catalog.
    /// </summary>
    [HttpPost, Authorize(Roles = AppRoles.AcademicAdmin), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Course course, List<int>? prerequisiteIds, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(course.CourseCode))
            course.CourseCode = course.CourseCode.Trim().ToUpperInvariant();

        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Please provide valid course details and a valid Course ID (e.g., CS-101).";
            return RedirectToAction(nameof(Index));
        }

        var res = await _catalog.CreateCourseAsync(course, prerequisiteIds, ct);
        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Deactivates a course (soft delete) and returns to the catalog.
    /// </summary>
    [HttpPost, Authorize(Roles = AppRoles.AcademicAdmin), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var res = await _catalog.DeactivateCourseAsync(id, ct);
        TempData[res.Succeeded ? "Success" : "Error"] = res.Message;
        return RedirectToAction(nameof(Index));
    }

    private async Task PopulateBatchFormDropdownsAsync(CancellationToken ct)
    {
        ViewBag.Terms = await _catalog.GetAllTermsAsync(ct);
        ViewBag.Courses = await _catalog.GetActiveCoursesAsync(ct);
        ViewBag.Instructors = PredefinedInstructors.All;
    }
}