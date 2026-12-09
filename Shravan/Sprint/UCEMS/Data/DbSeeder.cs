using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.Entities;

namespace UCEMS.Web.Data;

public static class DbSeeder
{
    /// <summary>
    /// Seeds roles, the first Academic Admin, predefined university courses with fixed Course IDs,
    /// and if no terms exist, the sample term with the CS-101 / CS-210 scenario.
    /// Safe to run on every startup; existing data is not duplicated.
    /// </summary>
    public static async Task SeedAsync(IServiceProvider services, IConfiguration config)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        // 1. Seed Roles
        foreach (var role in new[] { AppRoles.AcademicAdmin, AppRoles.Student })
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }

        // 2. Seed Initial Admin (read from User Secrets / Azure App Settings)
        var adminEmail = config["SeedAdmin:Email"] ?? "admin@university.edu";
        var adminPassword = config["SeedAdmin:Password"];
        if (!string.IsNullOrWhiteSpace(adminPassword) && await userManager.FindByEmailAsync(adminEmail) is null)
        {
            var admin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                FullName = "System Academic Admin",
                StudentRollNumber = null, // Filtered unique index allows multiple NULL admins
                IsActive = true
            };
            var res = await userManager.CreateAsync(admin, adminPassword);
            if (res.Succeeded) await userManager.AddToRoleAsync(admin, AppRoles.AcademicAdmin);
        }

        // 3. Seed Predefined Master Courses (fixed Course IDs for Admin dropdown selection)
        var predefinedCourses = new[]
        {
            new { Code = "CS-101", Title = "Intro to Computer Science", Credits = 3, Prereq = (string?)null },
            new { Code = "CS-210", Title = "Cloud Architecture", Credits = 4, Prereq = (string?)"CS-101" },
            new { Code = "CS-305", Title = "Distributed Systems", Credits = 4, Prereq = (string?)"CS-101" },
            new { Code = "MECH-101", Title = "Engineering Mechanics", Credits = 3, Prereq = (string?)null },
            new { Code = "MECH-201", Title = "Thermodynamics", Credits = 4, Prereq = (string?)"MECH-101" },
            new { Code = "EE-101", Title = "Fundamentals of Electrical Engineering", Credits = 3, Prereq = (string?)null },
            new { Code = "MATH-201", Title = "Linear Algebra & Probability", Credits = 3, Prereq = (string?)null }
        };

        var existingCodes = await db.Courses.AsNoTracking().Select(c => c.CourseCode).ToListAsync();
        var addedAnyCourse = false;
        foreach (var item in predefinedCourses)
        {
            if (!existingCodes.Contains(item.Code, StringComparer.OrdinalIgnoreCase))
            {
                db.Courses.Add(new Course
                {
                    CourseCode = item.Code,
                    CourseTitle = item.Title,
                    Credits = item.Credits,
                    IsActive = true
                });
                addedAnyCourse = true;
            }
        }
        if (addedAnyCourse)
            await db.SaveChangesAsync();

        // Ensure predefined prerequisites exist
        var courseMap = await db.Courses.AsNoTracking().ToDictionaryAsync(c => c.CourseCode, c => c.CourseId, StringComparer.OrdinalIgnoreCase);
        var addedAnyPrereq = false;
        foreach (var item in predefinedCourses.Where(p => p.Prereq is not null))
        {
            if (courseMap.TryGetValue(item.Code, out var cid) && courseMap.TryGetValue(item.Prereq!, out var reqId))
            {
                if (!await db.CoursePrerequisites.AnyAsync(p => p.CourseId == cid && p.RequiredCourseId == reqId))
                {
                    db.CoursePrerequisites.Add(new CoursePrerequisite { CourseId = cid, RequiredCourseId = reqId });
                    addedAnyPrereq = true;
                }
            }
        }
        if (addedAnyPrereq)
            await db.SaveChangesAsync();

        // 4. Seed Sample Term & CS-210 Scenario (only if no terms exist)
        if (!await db.AcademicTerms.AnyAsync())
        {
            var term = new AcademicTerm
            {
                TermName = "Spring 2026",
                RegistrationStartDate = DateTime.UtcNow.AddDays(-5),
                RegistrationEndDate = DateTime.UtcNow.AddDays(30),
                WithdrawalDeadline = DateTime.UtcNow.AddDays(45),
                IsActive = true,
                EnrollmentStatus = TermEnrollmentStatus.Open
            };
            db.AcademicTerms.Add(term);
            await db.SaveChangesAsync();

            var batch = new CourseBatch
            {
                CourseId = courseMap["CS-210"],
                TermId = term.TermId,
                BatchCode = "B-01",
                InstructorName = "Dr. A. Rao",
                MaxCapacity = 1, // 1 seat left - matches Case Study CS-210 test!
                EnrolledCount = 0,
                RequiresManualApproval = false
            };
            db.CourseBatches.Add(batch);
            await db.SaveChangesAsync();

            db.BatchSchedules.Add(new BatchSchedule
            {
                BatchId = batch.BatchId,
                DayOfWeek = 1, // Monday
                StartTime = new TimeSpan(10, 0, 0),
                EndTime = new TimeSpan(11, 30, 0),
                RoomNumber = "CS-204"
            });
            await db.SaveChangesAsync();
        }
    }
}
