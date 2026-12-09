using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Entities;

namespace UCEMS.Core.Data;

/// <summary>
/// EF Core context for Identity and all UCEMS tables. Shared by the MVC app and the Azure Function.
/// </summary>
public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options) { }

    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CoursePrerequisite> CoursePrerequisites => Set<CoursePrerequisite>();
    public DbSet<CourseBatch> CourseBatches => Set<CourseBatch>();
    public DbSet<BatchSchedule> BatchSchedules => Set<BatchSchedule>();
    public DbSet<StudentCompletedCourse> StudentCompletedCourses => Set<StudentCompletedCourse>();
    public DbSet<EnrollmentRequest> EnrollmentRequests => Set<EnrollmentRequest>();
    public DbSet<EnrollmentHistoryLog> EnrollmentHistoryLogs => Set<EnrollmentHistoryLog>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateEntityIdentifiers();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateEntityIdentifiers();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Enforces regex format validation at the persistence boundary for newly created or modified identifiers,
    /// while preserving backward compatibility when unrelated columns on legacy rows are updated.
    /// </summary>
    private void ValidateEntityIdentifiers()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
                continue;

            bool ShouldCheck(string propertyName) =>
                entry.State == EntityState.Added || entry.Property(propertyName).IsModified;

            switch (entry.Entity)
            {
                case ApplicationUser user when ShouldCheck(nameof(ApplicationUser.StudentRollNumber)):
                    if (user.StudentRollNumber is not null && !ValidationPatterns.IsValidStudentId(user.StudentRollNumber))
                        throw new ValidationException(ValidationPatterns.StudentIdError);
                    break;

                case Course course when ShouldCheck(nameof(Course.CourseCode)):
                    if (!ValidationPatterns.IsValidCourseId(course.CourseCode))
                        throw new ValidationException(ValidationPatterns.CourseIdError);
                    break;

                case CourseBatch batch when ShouldCheck(nameof(CourseBatch.BatchCode)):
                    if (!ValidationPatterns.IsValidBatchId(batch.BatchCode))
                        throw new ValidationException(ValidationPatterns.BatchIdError);
                    break;

                case AcademicTerm term when ShouldCheck(nameof(AcademicTerm.TermName)):
                    if (!ValidationPatterns.IsValidTermName(term.TermName))
                        throw new ValidationException(ValidationPatterns.TermNameError);
                    break;
            }
        }
    }

    /// <summary>
    /// Configures the Identity tables plus UCEMS keys, unique and filtered indexes, CHECK constraints and delete behaviour.
    /// </summary>
    /// <param name="builder">The model builder.</param>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // 1. ApplicationUser: Filtered unique index on nullable StudentRollNumber
        builder.Entity<ApplicationUser>(e =>
        {
            e.HasIndex(u => u.StudentRollNumber)
             .IsUnique()
             .HasFilter("[StudentRollNumber] IS NOT NULL");

            e.ToTable(t => t.HasCheckConstraint(
                "CK_AspNetUsers_StudentRollNumber_NotEmpty",
                "[StudentRollNumber] IS NULL OR [StudentRollNumber] <> ''"));
        });

        // 2. AcademicTerms
        builder.Entity<AcademicTerm>(e =>
        {
            e.HasIndex(t => t.TermName).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_TermDates", "[RegistrationEndDate] > [RegistrationStartDate]");
                t.HasCheckConstraint("CK_AcademicTerms_TermName_NotEmpty", "[TermName] <> ''");
                t.HasCheckConstraint("CK_AcademicTerms_EnrollmentStatus",
                    "[EnrollmentStatus] IS NULL OR [EnrollmentStatus] IN ('Upcoming', 'Open', 'Closed')");
            });
        });

        // 3. Courses
        builder.Entity<Course>(e =>
        {
            e.HasIndex(c => c.CourseCode).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Courses_Credits", "[Credits] > 0");
                t.HasCheckConstraint("CK_Courses_CourseCode_NotEmpty", "[CourseCode] <> ''");
            });
        });

        // 4. CoursePrerequisites (self-referencing M:N, NO ACTION on both FKs)
        builder.Entity<CoursePrerequisite>(e =>
        {
            e.HasKey(p => new { p.CourseId, p.RequiredCourseId });

            e.HasOne(p => p.Course)
             .WithMany(c => c.Prerequisites)
             .HasForeignKey(p => p.CourseId)
             .OnDelete(DeleteBehavior.NoAction);

            e.HasOne(p => p.RequiredCourse)
             .WithMany(c => c.RequiredForCourses)
             .HasForeignKey(p => p.RequiredCourseId)
             .OnDelete(DeleteBehavior.NoAction);

            e.ToTable(t => t.HasCheckConstraint("CK_NoSelfPrerequisite", "[CourseId] <> [RequiredCourseId]"));
        });

        // 5. CourseBatches (BatchCode is unique per Course and Term, NOT globally across all courses)
        builder.Entity<CourseBatch>(e =>
        {
            e.HasIndex(b => new { b.CourseId, b.TermId, b.BatchCode })
             .IsUnique()
             .HasDatabaseName("UQ_Course_Term_BatchCode");
            e.Property(b => b.RowVersion).IsRowVersion();

            e.HasOne(b => b.Course)
             .WithMany(c => c.CourseBatches)
             .HasForeignKey(b => b.CourseId)
             .OnDelete(DeleteBehavior.NoAction);

            e.HasOne(b => b.Term)
             .WithMany(t => t.CourseBatches)
             .HasForeignKey(b => b.TermId)
             .OnDelete(DeleteBehavior.NoAction);

            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_CourseBatches_BatchCode_NotEmpty", "[BatchCode] <> ''");
                t.HasCheckConstraint("CK_Batch_MaxCapacity", "[MaxCapacity] > 0");
                t.HasCheckConstraint("CK_Batch_EnrolledCount", "[EnrolledCount] >= 0");
                t.HasCheckConstraint("CK_CapacityLimit", "[EnrolledCount] <= [MaxCapacity]");
            });
        });

        // 6. BatchSchedules (CASCADE on Batch delete)
        builder.Entity<BatchSchedule>(e =>
        {
            e.HasOne(s => s.Batch)
             .WithMany(b => b.Schedules)
             .HasForeignKey(s => s.BatchId)
             .OnDelete(DeleteBehavior.Cascade);

            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Schedule_DayOfWeek", "[DayOfWeek] BETWEEN 0 AND 6");
                t.HasCheckConstraint("CK_ValidTimeSlot", "[EndTime] > [StartTime]");
            });
        });

        // 7. StudentCompletedCourses
        builder.Entity<StudentCompletedCourse>(e =>
        {
            e.HasIndex(sc => new { sc.StudentId, sc.CourseId })
             .IsUnique()
             .HasDatabaseName("UQ_Student_CompletedCourse");

            e.HasOne(sc => sc.Student)
             .WithMany(u => u.CompletedCourses)
             .HasForeignKey(sc => sc.StudentId)
             .OnDelete(DeleteBehavior.NoAction);

            e.HasOne(sc => sc.Course)
             .WithMany()
             .HasForeignKey(sc => sc.CourseId)
             .OnDelete(DeleteBehavior.NoAction);
        });

        // 8. EnrollmentRequests (Filtered unique index for active requests)
        builder.Entity<EnrollmentRequest>(e =>
        {
            e.HasIndex(r => r.SubmissionIdentifier).IsUnique();

            e.HasIndex(r => new { r.StudentId, r.BatchId })
             .IsUnique()
             .HasDatabaseName("UX_ActiveStudentBatchEnrollment")
             .HasFilter("[Status] IN ('Submitted', 'PendingReview', 'Confirmed')");

            e.HasOne(r => r.Student)
             .WithMany(u => u.EnrollmentRequests)
             .HasForeignKey(r => r.StudentId)
             .OnDelete(DeleteBehavior.NoAction);

            e.HasOne(r => r.Batch)
             .WithMany(b => b.EnrollmentRequests)
             .HasForeignKey(r => r.BatchId)
             .OnDelete(DeleteBehavior.NoAction);

            e.HasOne(r => r.ReviewedByAdmin)
             .WithMany()
             .HasForeignKey(r => r.ReviewedByAdminId)
             .OnDelete(DeleteBehavior.NoAction);
        });

        // 9. EnrollmentHistoryLogs (CASCADE on Enrollment delete)
        builder.Entity<EnrollmentHistoryLog>(e =>
        {
            e.HasOne(h => h.Enrollment)
             .WithMany(r => r.HistoryLogs)
             .HasForeignKey(h => h.EnrollmentId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(h => h.ChangedByUser)
             .WithMany()
             .HasForeignKey(h => h.ChangedByUserId)
             .OnDelete(DeleteBehavior.NoAction);
        });

        // 10. NotificationLogs (CASCADE on Enrollment delete)
        builder.Entity<NotificationLog>(e =>
        {
            e.HasOne(n => n.Enrollment)
             .WithMany(r => r.NotificationLogs)
             .HasForeignKey(n => n.EnrollmentId)
             .OnDelete(DeleteBehavior.Cascade);
        });
    }
}