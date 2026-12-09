using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.DTOs;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Core.Services;

/// <inheritdoc cref="ICourseCatalogService"/>
public class CourseCatalogService : ICourseCatalogService
{
    private readonly ApplicationDbContext _db;
    public CourseCatalogService(ApplicationDbContext db) => _db = db;

    /// <inheritdoc/>
    public async Task<List<CourseBatch>> GetActiveCatalogAsync(string? search, bool onlyAvailable, CancellationToken ct = default)
    {
        var query = _db.CourseBatches
            .AsNoTracking()
            .Include(b => b.Course).ThenInclude(c => c.Prerequisites).ThenInclude(p => p.RequiredCourse)
            .Include(b => b.Term)
            .Include(b => b.Schedules)
            .Where(b => b.Course.IsActive && b.Term.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(b =>
                b.Course.CourseCode.Contains(term)
                || b.Course.CourseTitle.Contains(term)
                || b.Term.TermName.Contains(term)
                || b.BatchCode.Contains(term));
        }

        if (onlyAvailable)
            query = query.Where(b => b.EnrolledCount < b.MaxCapacity);

        return await query
            .OrderByDescending(b => b.Term.RegistrationStartDate)
            .ThenBy(b => b.Course.CourseCode)
            .ThenBy(b => b.BatchCode)
            .ToListAsync(ct);
    }

    /// <inheritdoc/>
    public async Task<List<Course>> GetAllCoursesAsync(CancellationToken ct = default) =>
        await _db.Courses.AsNoTracking().Include(c => c.Prerequisites).OrderBy(c => c.CourseCode).ToListAsync(ct);

    /// <inheritdoc/>
    public async Task<List<Course>> GetActiveCoursesAsync(CancellationToken ct = default) =>
        await _db.Courses.AsNoTracking().Include(c => c.Prerequisites).Where(c => c.IsActive).OrderBy(c => c.CourseCode).ToListAsync(ct);

    /// <inheritdoc/>
    public async Task<List<AcademicTerm>> GetAllTermsAsync(CancellationToken ct = default) =>
        await _db.AcademicTerms.AsNoTracking().OrderByDescending(t => t.RegistrationStartDate).ToListAsync(ct);

    /// <inheritdoc/>
    public async Task<CourseBatch?> GetBatchWithDetailsAsync(int batchId, CancellationToken ct = default) =>
        await _db.CourseBatches
            .AsNoTracking()
            .Include(b => b.Course).ThenInclude(c => c.Prerequisites).ThenInclude(p => p.RequiredCourse)
            .Include(b => b.Term)
            .Include(b => b.Schedules)
            .FirstOrDefaultAsync(b => b.BatchId == batchId, ct);

    /// <inheritdoc/>
    public async Task<ServiceResult> UpdateCourseAsync(Course course, List<int>? prerequisiteIds, CancellationToken ct = default)
    {
        var existing = await _db.Courses.Include(c => c.Prerequisites).FirstOrDefaultAsync(c => c.CourseId == course.CourseId, ct);
        if (existing is null) return ServiceResult.Fail("Course not found.");

        var normalizedCode = (course.CourseCode ?? string.Empty).Trim().ToUpperInvariant();
        if (!ValidationPatterns.IsValidCourseId(normalizedCode))
            return ServiceResult.Fail(ValidationPatterns.CourseIdError);

        if (string.IsNullOrWhiteSpace(course.CourseTitle))
            return ServiceResult.Fail("Course Title is required.");

        if (course.Credits < 1 || course.Credits > 10)
            return ServiceResult.Fail("Credits must be between 1 and 10.");

        if (await _db.Courses.AnyAsync(c => c.CourseCode == normalizedCode && c.CourseId != course.CourseId, ct))
            return ServiceResult.Fail($"Course ID '{normalizedCode}' already exists.");

        existing.CourseCode = normalizedCode;
        existing.CourseTitle = course.CourseTitle.Trim();
        existing.Description = course.Description?.Trim();
        existing.Credits = course.Credits;
        existing.IsActive = course.IsActive;

        _db.CoursePrerequisites.RemoveRange(existing.Prerequisites);
        if (prerequisiteIds is { Count: > 0 })
        {
            foreach (var reqId in prerequisiteIds.Distinct().Where(id => id != existing.CourseId))
                _db.CoursePrerequisites.Add(new CoursePrerequisite { CourseId = existing.CourseId, RequiredCourseId = reqId });
        }

        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Course updated.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> DeactivateCourseAsync(int courseId, CancellationToken ct = default)
    {
        var existing = await _db.Courses.FindAsync(new object[] { courseId }, ct);
        if (existing is null) return ServiceResult.Fail("Course not found.");
        existing.IsActive = false;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Course deactivated.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult<int>> CreateCourseAsync(Course course, List<int>? prerequisiteIds, CancellationToken ct = default)
    {
        course.CourseCode = (course.CourseCode ?? string.Empty).Trim().ToUpperInvariant();
        course.CourseTitle = (course.CourseTitle ?? string.Empty).Trim();
        course.Description = course.Description?.Trim();

        if (!ValidationPatterns.IsValidCourseId(course.CourseCode))
            return ServiceResult<int>.Fail(ValidationPatterns.CourseIdError);

        if (string.IsNullOrWhiteSpace(course.CourseTitle))
            return ServiceResult<int>.Fail("Course Title is required.");

        if (course.Credits < 1 || course.Credits > 10)
            return ServiceResult<int>.Fail("Credits must be between 1 and 10.");

        if (await _db.Courses.AnyAsync(c => c.CourseCode == course.CourseCode, ct))
            return ServiceResult<int>.Fail($"Course ID '{course.CourseCode}' already exists.");

        try
        {
            _db.Courses.Add(course);
            await _db.SaveChangesAsync(ct);

            if (prerequisiteIds is { Count: > 0 })
            {
                foreach (var reqId in prerequisiteIds.Distinct().Where(id => id != course.CourseId))
                    _db.CoursePrerequisites.Add(new CoursePrerequisite { CourseId = course.CourseId, RequiredCourseId = reqId });
                await _db.SaveChangesAsync(ct);
            }
            return ServiceResult<int>.Ok(course.CourseId, $"Course {course.CourseCode} created.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult<int>.Fail("Could not save course due to a database constraint.");
        }
    }

    /// <inheritdoc/>
    public async Task<ServiceResult<int>> CreateBatchAsync(CourseBatch batch, List<BatchSchedule> schedules, CancellationToken ct = default)
    {
        batch.BatchCode = (batch.BatchCode ?? string.Empty).Trim().ToUpperInvariant();
        batch.InstructorName = (batch.InstructorName ?? string.Empty).Trim();

        if (batch.CourseId <= 0 || !await _db.Courses.AnyAsync(c => c.CourseId == batch.CourseId && c.IsActive, ct))
            return ServiceResult<int>.Fail("Please select a valid active course.");

        if (batch.TermId <= 0 || !await _db.AcademicTerms.AnyAsync(t => t.TermId == batch.TermId, ct))
            return ServiceResult<int>.Fail("Please select a valid academic term.");

        if (!ValidationPatterns.IsValidBatchId(batch.BatchCode))
            return ServiceResult<int>.Fail(ValidationPatterns.BatchIdError);

        if (string.IsNullOrWhiteSpace(batch.InstructorName))
            return ServiceResult<int>.Fail("Instructor Name is required.");

        if (batch.MaxCapacity < 1 || batch.MaxCapacity > 500)
            return ServiceResult<int>.Fail("Max capacity must be between 1 and 500.");

        if (schedules is null || schedules.Count == 0)
            return ServiceResult<int>.Fail("At least one schedule slot is required.");

        if (schedules.Any(s => s.DayOfWeek < 0 || s.DayOfWeek > 6))
            return ServiceResult<int>.Fail("Schedule day of week must be between 0 (Sun) and 6 (Sat).");

        if (schedules.Any(s => s.EndTime <= s.StartTime))
            return ServiceResult<int>.Fail("Schedule End Time must be later than Start Time.");

        if (schedules.Any(s => !ValidationPatterns.IsValidRoomNumber(s.RoomNumber)))
            return ServiceResult<int>.Fail(ValidationPatterns.RoomNumberError);

        // Batch IDs are unique within their respective course (and academic term), NOT globally across all courses.
        if (await _db.CourseBatches.AnyAsync(
            b => b.CourseId == batch.CourseId && b.TermId == batch.TermId && b.BatchCode == batch.BatchCode, ct))
        {
            return ServiceResult<int>.Fail("This Batch ID already exists for the selected course.");
        }

        try
        {
            _db.CourseBatches.Add(batch);
            await _db.SaveChangesAsync(ct);

            foreach (var s in schedules)
            {
                s.BatchId = batch.BatchId;
                s.RoomNumber = string.IsNullOrWhiteSpace(s.RoomNumber) ? null : s.RoomNumber.Trim();
                _db.BatchSchedules.Add(s);
            }
            await _db.SaveChangesAsync(ct);
            return ServiceResult<int>.Ok(batch.BatchId, $"Batch {batch.BatchCode} saved.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult<int>.Fail("Could not save batch. Check Course, Term, Capacity, and Schedule values.");
        }
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> UpdateBatchAsync(CourseBatch batch, List<BatchSchedule> schedules, CancellationToken ct = default)
    {
        var existing = await _db.CourseBatches
            .Include(b => b.Schedules)
            .FirstOrDefaultAsync(b => b.BatchId == batch.BatchId, ct);
        if (existing is null)
            return ServiceResult.Fail("Batch not found.");

        var normalizedCode = (batch.BatchCode ?? string.Empty).Trim().ToUpperInvariant();
        var instructorName = (batch.InstructorName ?? string.Empty).Trim();

        if (batch.CourseId <= 0 || !await _db.Courses.AnyAsync(c => c.CourseId == batch.CourseId && c.IsActive, ct))
            return ServiceResult.Fail("Please select a valid active course.");

        if (batch.TermId <= 0 || !await _db.AcademicTerms.AnyAsync(t => t.TermId == batch.TermId, ct))
            return ServiceResult.Fail("Please select a valid academic term.");

        if (!ValidationPatterns.IsValidBatchId(normalizedCode))
            return ServiceResult.Fail(ValidationPatterns.BatchIdError);

        if (string.IsNullOrWhiteSpace(instructorName))
            return ServiceResult.Fail("Instructor Name is required.");

        if (batch.MaxCapacity < 1 || batch.MaxCapacity > 500)
            return ServiceResult.Fail("Max capacity must be between 1 and 500.");

        if (batch.MaxCapacity < existing.EnrolledCount)
            return ServiceResult.Fail($"Max capacity cannot be lower than currently enrolled students ({existing.EnrolledCount}).");

        if (schedules is null || schedules.Count == 0)
            return ServiceResult.Fail("At least one schedule slot is required.");

        if (schedules.Any(s => s.DayOfWeek < 0 || s.DayOfWeek > 6))
            return ServiceResult.Fail("Schedule day of week must be between 0 (Sun) and 6 (Sat).");

        if (schedules.Any(s => s.EndTime <= s.StartTime))
            return ServiceResult.Fail("Schedule End Time must be later than Start Time.");

        if (schedules.Any(s => !ValidationPatterns.IsValidRoomNumber(s.RoomNumber)))
            return ServiceResult.Fail(ValidationPatterns.RoomNumberError);

        if (await _db.CourseBatches.AnyAsync(
            b => b.BatchId != batch.BatchId && b.CourseId == batch.CourseId && b.TermId == batch.TermId && b.BatchCode == normalizedCode, ct))
        {
            return ServiceResult.Fail("This Batch ID already exists for the selected course.");
        }

        existing.CourseId = batch.CourseId;
        existing.TermId = batch.TermId;
        existing.BatchCode = normalizedCode;
        existing.InstructorName = instructorName;
        existing.MaxCapacity = batch.MaxCapacity;
        existing.RequiresManualApproval = batch.RequiresManualApproval;

        _db.BatchSchedules.RemoveRange(existing.Schedules);
        foreach (var s in schedules)
        {
            _db.BatchSchedules.Add(new BatchSchedule
            {
                BatchId = existing.BatchId,
                DayOfWeek = s.DayOfWeek,
                StartTime = s.StartTime,
                EndTime = s.EndTime,
                RoomNumber = string.IsNullOrWhiteSpace(s.RoomNumber) ? null : s.RoomNumber.Trim()
            });
        }

        try
        {
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok($"Batch {existing.BatchCode} updated.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Could not update batch. Check Course, Term, Capacity, and Schedule values.");
        }
    }
}