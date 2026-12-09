using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UCEMS.Core.Constants;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Tests.Infrastructure;

/// <summary>
/// Arrange/act helpers shared by the scenario tests. Every helper uses unique names, so tests in one class do not collide.
/// </summary>
public static class TestData
{
    private static int _studentSeq = 5000;
    private static int _courseSeq = 1000;
    private static int _termSeq = 100;

    public static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

    public static string NextStudentId() => $"STU-{DateTime.UtcNow.Year}-{Interlocked.Increment(ref _studentSeq):D4}";
    public static string NextCourseCode() => $"TC-{Interlocked.Increment(ref _courseSeq):D4}";
    public static string NextTermName() => $"Term {Interlocked.Increment(ref _termSeq)}";

    /// <summary>
    /// Creates a student account through Identity, optionally with completed courses.
    /// </summary>
    /// <param name="app">The test application.</param>
    /// <param name="isActive"><c>false</c> to create a deactivated account.</param>
    /// <param name="completedCourseCodes">Course codes to record as completed with grade A.</param>
    public static async Task<ApplicationUser> CreateStudentAsync(
        UcemsAppFactory app, bool isActive = true, params string[] completedCourseCodes)
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var email = $"{Unique("stu").ToLowerInvariant()}@test.edu";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = "Test Student",
            StudentRollNumber = NextStudentId(),
            IsActive = isActive
        };
        var created = await users.CreateAsync(user, UcemsAppFactory.StudentPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(user, AppRoles.Student);

        if (completedCourseCodes.Length > 0)
        {
            await using var db = app.CreateDbContext();
            foreach (var code in completedCourseCodes)
            {
                var course = await db.Courses.SingleAsync(c => c.CourseCode == code);
                db.StudentCompletedCourses.Add(new StudentCompletedCourse
                {
                    StudentId = user.Id,
                    CourseId = course.CourseId,
                    Grade = "A",
                    CompletedDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-6))
                });
            }
            await db.SaveChangesAsync();
        }
        return user;
    }

    /// <summary>
    /// Creates an active term. Offsets are in days from now (UTC).
    /// </summary>
    public static async Task<AcademicTerm> CreateTermAsync(
        UcemsAppFactory app, int registrationStartDays = -5, int registrationEndDays = 30, int withdrawalDeadlineDays = 45)
    {
        await using var db = app.CreateDbContext();
        var now = DateTime.UtcNow;
        var term = new AcademicTerm
        {
            TermName = NextTermName(),
            RegistrationStartDate = now.AddDays(registrationStartDays),
            RegistrationEndDate = now.AddDays(registrationEndDays),
            WithdrawalDeadline = now.AddDays(withdrawalDeadlineDays),
            IsActive = true
        };
        db.AcademicTerms.Add(term);
        await db.SaveChangesAsync();
        return term;
    }

    /// <summary>
    /// Returns the term seeded on startup (registration open, withdrawal deadline in the future).
    /// </summary>
    public static async Task<AcademicTerm> GetSeededTermAsync(UcemsAppFactory app)
    {
        await using var db = app.CreateDbContext();
        return await db.AcademicTerms.AsNoTracking().SingleAsync(t => t.TermName == "Spring 2026");
    }

    /// <summary>
    /// Creates a course with one batch and one weekly class slot.
    /// </summary>
    /// <param name="app">The test application.</param>
    /// <param name="termId">Term the batch belongs to.</param>
    /// <param name="capacity">Batch <see cref="CourseBatch.MaxCapacity"/>.</param>
    /// <param name="day">Class day, 0 = Sunday.</param>
    /// <param name="start">Class start time.</param>
    /// <param name="end">Class end time.</param>
    /// <param name="requiresManualApproval"><c>true</c> to route eligible requests to Academic Admin review.</param>
    public static async Task<CourseBatch> CreateBatchAsync(
        UcemsAppFactory app, int termId, int capacity = 5, int day = 1,
        TimeSpan? start = null, TimeSpan? end = null, bool requiresManualApproval = false)
    {
        await using var db = app.CreateDbContext();
        var course = new Course { CourseCode = NextCourseCode(), CourseTitle = "Test Course", Credits = 3, IsActive = true };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var batch = new CourseBatch
        {
            CourseId = course.CourseId,
            TermId = termId,
            BatchCode = "B-01",
            InstructorName = "Dr. Test",
            MaxCapacity = capacity,
            RequiresManualApproval = requiresManualApproval
        };
        db.CourseBatches.Add(batch);
        await db.SaveChangesAsync();

        db.BatchSchedules.Add(new BatchSchedule
        {
            BatchId = batch.BatchId,
            DayOfWeek = day,
            StartTime = start ?? new TimeSpan(9, 0, 0),
            EndTime = end ?? new TimeSpan(10, 0, 0)
        });
        await db.SaveChangesAsync();
        return batch;
    }

    /// <summary>
    /// Returns the seeded CS-210 batch (1 seat, requires CS-101).
    /// </summary>
    public static async Task<CourseBatch> GetCs210BatchAsync(UcemsAppFactory app)
    {
        await using var db = app.CreateDbContext();
        return await db.CourseBatches.AsNoTracking().SingleAsync(b => b.Course.CourseCode == "CS-210");
    }

    /// <summary>
    /// Creates a draft and submits it the way the student UI does. Locally the request is processed immediately.
    /// </summary>
    /// <param name="app">The test application.</param>
    /// <param name="studentId">Student submitting the request.</param>
    /// <param name="batchId">Batch applied for.</param>
    /// <param name="evidence">Optional evidence file content.</param>
    /// <param name="evidenceFileName">Evidence file name; required when <paramref name="evidence"/> is set.</param>
    /// <returns>The enrollment id and the submit result.</returns>
    public static async Task<(int EnrollmentId, bool Submitted, string Message)> ApplyAsync(
        UcemsAppFactory app, string studentId, int batchId, byte[]? evidence = null, string? evidenceFileName = null)
    {
        using var scope = app.Services.CreateScope();
        var enrollments = scope.ServiceProvider.GetRequiredService<IEnrollmentService>();

        var draft = await enrollments.CreateDraftAsync(studentId, batchId);
        Assert.True(draft.Succeeded, draft.Message);

        await using var stream = evidence is null ? null : new MemoryStream(evidence);
        var submit = await enrollments.SubmitDraftAsync(studentId, draft.Data, stream, evidenceFileName);
        return (draft.Data, submit.Succeeded, submit.Message);
    }

    /// <summary>
    /// Inserts a request already in <see cref="EnrollmentStatus.Submitted"/>, as if its JSON had just been uploaded to Blob Storage.
    /// </summary>
    /// <returns>The submission identifier used by Event Grid / the Function.</returns>
    public static async Task<Guid> InsertSubmittedRequestAsync(UcemsAppFactory app, string studentId, int batchId)
    {
        await using var db = app.CreateDbContext();
        var request = new EnrollmentRequest
        {
            StudentId = studentId,
            BatchId = batchId,
            Status = EnrollmentStatus.Submitted,
            SubmissionIdentifier = Guid.NewGuid(),
            SubmittedAt = DateTime.UtcNow
        };
        db.EnrollmentRequests.Add(request);
        await db.SaveChangesAsync();
        return request.SubmissionIdentifier;
    }

    public static async Task<EnrollmentRequest> GetEnrollmentAsync(UcemsAppFactory app, int enrollmentId)
    {
        await using var db = app.CreateDbContext();
        return await db.EnrollmentRequests.AsNoTracking().SingleAsync(r => r.EnrollmentId == enrollmentId);
    }

    public static async Task<EnrollmentRequest> GetEnrollmentAsync(UcemsAppFactory app, Guid submissionIdentifier)
    {
        await using var db = app.CreateDbContext();
        return await db.EnrollmentRequests.AsNoTracking().SingleAsync(r => r.SubmissionIdentifier == submissionIdentifier);
    }

    public static async Task<int> GetEnrolledCountAsync(UcemsAppFactory app, int batchId)
    {
        await using var db = app.CreateDbContext();
        return await db.CourseBatches.AsNoTracking().Where(b => b.BatchId == batchId).Select(b => b.EnrolledCount).SingleAsync();
    }
}
