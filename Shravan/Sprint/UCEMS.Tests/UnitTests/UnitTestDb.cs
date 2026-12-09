using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.Entities;
using UCEMS.Tests.Infrastructure;

namespace UCEMS.Tests.UnitTests;

/// <summary>
/// Private in-memory SQLite database for one unit test. Disposing it deletes all data.
/// </summary>
public sealed class UnitTestDb : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public UnitTestDb()
    {
        _connection.Open();
        Context = new SqliteTestDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);
        Context.Database.EnsureCreated();
    }

    public ApplicationDbContext Context { get; }

    /// <summary>
    /// Adds a student, a term, a course with one batch and an enrollment request for that batch.
    /// </summary>
    /// <param name="status">Status of the created request.</param>
    /// <param name="registrationOpen"><c>false</c> to put the term's registration window in the past.</param>
    /// <param name="requiresManualApproval">Whether the batch needs Academic Admin review.</param>
    public async Task<EnrollmentRequest> SeedRequestAsync(
        string status = EnrollmentStatus.Draft, bool registrationOpen = true, bool requiresManualApproval = false)
    {
        var now = DateTime.UtcNow;
        var student = new ApplicationUser { UserName = "student@test.edu", Email = "student@test.edu", FullName = "Unit Student", StudentRollNumber = "STU-2026-0001" };
        var term = new AcademicTerm
        {
            TermName = "Unit Term",
            RegistrationStartDate = registrationOpen ? now.AddDays(-5) : now.AddDays(-20),
            RegistrationEndDate = registrationOpen ? now.AddDays(30) : now.AddDays(-10),
            WithdrawalDeadline = now.AddDays(45)
        };
        var course = new Course { CourseCode = "UT-100", CourseTitle = "Unit Testing", Credits = 3 };
        var batch = new CourseBatch
        {
            Course = course,
            Term = term,
            BatchCode = "B-01",
            InstructorName = "Dr. Unit",
            MaxCapacity = 2,
            RequiresManualApproval = requiresManualApproval
        };
        var request = new EnrollmentRequest
        {
            Student = student,
            Batch = batch,
            Status = status,
            SubmittedAt = status == EnrollmentStatus.Draft ? null : now
        };

        Context.EnrollmentRequests.Add(request);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return request;
    }

    public Task<EnrollmentRequest> ReloadAsync(int enrollmentId) =>
        Context.EnrollmentRequests.AsNoTracking().Include(r => r.Batch).SingleAsync(r => r.EnrollmentId == enrollmentId);

    public void Dispose()
    {
        Context.Dispose();
        _connection.Dispose();
    }
}
