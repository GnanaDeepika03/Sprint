using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.Entities;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Academic Admin management of student accounts and completed courses.
/// </summary>
[Authorize(Roles = AppRoles.AcademicAdmin)]
public class StudentsController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _db;

    public StudentsController(UserManager<ApplicationUser> userManager, ApplicationDbContext db)
    {
        _userManager = userManager;
        _db = db;
    }

    /// <summary>
    /// Lists student accounts, their completed courses, and all courses created in the system.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var students = await _userManager.GetUsersInRoleAsync(AppRoles.Student);
        ViewBag.AllCourses = await _db.Courses.AsNoTracking().OrderBy(c => c.CourseCode).ToListAsync(ct);

        var studentIds = students.Select(s => s.Id).ToList();
        var completed = await _db.StudentCompletedCourses
            .AsNoTracking()
            .Include(sc => sc.Course)
            .Where(sc => studentIds.Contains(sc.StudentId))
            .ToListAsync(ct);

        ViewBag.CompletedByStudent = completed
            .GroupBy(sc => sc.StudentId)
            .ToDictionary(g => g.Key, g => g.Select(x => $"{x.Course.CourseCode} ({x.Grade})").OrderBy(x => x).ToList());

        return View(students);
    }

    /// <summary>
    /// Activates or deactivates a student account and updates the security stamp so active sessions
    /// are immediately invalidated on the backend.
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return BadRequest();

        var user = await _userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        if (!await _userManager.IsInRoleAsync(user, AppRoles.Student))
        {
            TempData["Error"] = "Only student accounts can be modified from this page.";
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = !user.IsActive;
        await _userManager.UpdateAsync(user);
        await _userManager.UpdateSecurityStampAsync(user);
        TempData["Success"] = user.IsActive
            ? $"{user.FullName} has been reactivated."
            : $"{user.FullName} has been deactivated and signed out immediately.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Records a passed course for prerequisite checks after validating student, course, and grade.
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddCompletedCourse(string studentId, int courseId, string grade, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(studentId) || courseId <= 0 || string.IsNullOrWhiteSpace(grade))
        {
            TempData["Error"] = "Student, Course, and Grade are required.";
            return RedirectToAction(nameof(Index));
        }

        var normalizedGrade = grade.Trim().ToUpperInvariant();
        if (!ValidationPatterns.IsValidGrade(normalizedGrade))
        {
            TempData["Error"] = ValidationPatterns.GradeError;
            return RedirectToAction(nameof(Index));
        }

        var student = await _userManager.FindByIdAsync(studentId);
        if (student is null || !await _userManager.IsInRoleAsync(student, AppRoles.Student))
        {
            TempData["Error"] = "Selected student account was not found.";
            return RedirectToAction(nameof(Index));
        }

        var course = await _db.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.CourseId == courseId, ct);
        if (course is null)
        {
            TempData["Error"] = "Selected course does not exist.";
            return RedirectToAction(nameof(Index));
        }

        var exists = await _db.StudentCompletedCourses.AnyAsync(sc => sc.StudentId == studentId && sc.CourseId == courseId, ct);
        if (exists)
        {
            TempData["Error"] = $"{course.CourseCode} is already recorded as completed for {student.FullName}.";
            return RedirectToAction(nameof(Index));
        }

        _db.StudentCompletedCourses.Add(new StudentCompletedCourse
        {
            StudentId = studentId,
            CourseId = courseId,
            Grade = normalizedGrade,
            CompletedDate = DateOnly.FromDateTime(DateTime.UtcNow)
        });
        await _db.SaveChangesAsync(ct);
        TempData["Success"] = $"Recorded {course.CourseCode} (Grade {normalizedGrade}) for {student.FullName}.";
        return RedirectToAction(nameof(Index));
    }
}