using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UCEMS.Core.Constants;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Tests.Infrastructure;

namespace UCEMS.Tests;

/// <summary>
/// End-to-end tests covering all UCEMS enhancement requirements (ID generation & regex validation,
/// per-course Batch ID uniqueness, multi-term enrollment reviews, open/closed enrollment status,
/// dedicated Admin Login, immediate deactivation logout, course eligibility enforcement,
/// admin course selection dropdown, and consistent form validation).
/// </summary>
public class EnhancementRequirementsTests(UcemsAppFactory app) : IClassFixture<UcemsAppFactory>
{
    // ---------- 1. Auto Student ID Generation & Regex Validation ----------

    [Fact(DisplayName = "R1a Student registration form omits Student ID input and backend auto-generates STU-YYYY-NNNN")]
    public async Task R1a_StudentRegistrationAutoGeneratesStudentIdAndIgnoresForgedValue()
    {
        var session = BrowserSession.Start(app);
        var registerHtml = await session.Client.GetStringAsync("/Account/Register");

        // Student ID input field must NOT exist on the registration form
        Assert.DoesNotContain("name=\"StudentRollNumber\"", registerHtml);

        var email = $"{TestData.Unique("reg").ToLowerInvariant()}@university.edu";
        var response = await session.PostFormAsync("/Account/Register", new Dictionary<string, string>
        {
            ["FullName"] = "Ananya Sharma",
            ["Email"] = email,
            ["Password"] = "Student@1234",
            ["ConfirmPassword"] = "Student@1234",
            // Attempt to manipulate Student ID via POST payload
            ["StudentRollNumber"] = "HACKED-999"
        }, tokenPageUrl: "/Account/Register");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/Home/StudentDashboard", response.Headers.Location!.OriginalString);

        await using var db = app.CreateDbContext();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.NotNull(user.StudentRollNumber);
        Assert.NotEqual("HACKED-999", user.StudentRollNumber);
        Assert.True(ValidationPatterns.IsValidStudentId(user.StudentRollNumber),
            $"Generated Student ID '{user.StudentRollNumber}' did not match regex.");
    }

    [Theory(DisplayName = "R1b Regex validation accepts valid IDs and rejects invalid formats")]
    [InlineData("STU-2026-0001", true)]
    [InlineData("STU-2026-9999", true)]
    [InlineData("STU-001", false)]
    [InlineData("12345", false)]
    [InlineData("stu-2026-0001", false)]
    public void R1b_StudentIdRegexValidation(string value, bool expected)
    {
        Assert.Equal(expected, ValidationPatterns.IsValidStudentId(value));
    }

    [Theory(DisplayName = "R1c Course ID and Batch ID regex validation enforce consistent formats")]
    [InlineData("CS-101", true, "B-01", true)]
    [InlineData("MECH-201", true, "B-100", true)]
    [InlineData("cs-101", false, "1", false)]
    [InlineData("C-1", false, "BATCH-1", false)]
    public void R1c_CourseAndBatchIdRegexValidation(string courseCode, bool courseValid, string batchCode, bool batchValid)
    {
        Assert.Equal(courseValid, ValidationPatterns.IsValidCourseId(courseCode));
        Assert.Equal(batchValid, ValidationPatterns.IsValidBatchId(batchCode));
    }

    [Fact(DisplayName = "R1d Database layer rejects invalid identifier formats on direct DbContext insert")]
    public async Task R1d_DbContextRejectsInvalidIdentifierFormats()
    {
        await using var db = app.CreateDbContext();
        db.Courses.Add(new Course { CourseCode = "bad code!", CourseTitle = "Invalid", Credits = 3 });
        await Assert.ThrowsAsync<ValidationException>(() => db.SaveChangesAsync());
    }

    // ---------- 2. Per-Course Batch ID Uniqueness ----------

    [Fact(DisplayName = "R2 Same Batch ID (e.g., B-01) is allowed across different courses but blocked within the same course")]
    public async Task R2_BatchIdUniquePerCourseNotGlobally()
    {
        var term = await TestData.CreateTermAsync(app);
        int csId, mechId;
        await using (var db = app.CreateDbContext())
        {
            csId = await db.Courses.Where(c => c.CourseCode == "CS-101").Select(c => c.CourseId).SingleAsync();
            mechId = await db.Courses.Where(c => c.CourseCode == "MECH-101").Select(c => c.CourseId).SingleAsync();
        }

        using var scope = app.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<ICourseCatalogService>();

        var csBatch1 = await catalog.CreateBatchAsync(
            new CourseBatch { CourseId = csId, TermId = term.TermId, BatchCode = "B-01", InstructorName = "Dr. A. Rao", MaxCapacity = 30 },
            new List<BatchSchedule> { new() { DayOfWeek = 1, StartTime = new(9, 0, 0), EndTime = new(10, 0, 0) } });
        Assert.True(csBatch1.Succeeded, csBatch1.Message);

        // Same BatchCode "B-01" in the SAME term for a DIFFERENT course (Mechanical) MUST succeed!
        var mechBatch1 = await catalog.CreateBatchAsync(
            new CourseBatch { CourseId = mechId, TermId = term.TermId, BatchCode = "B-01", InstructorName = "Dr. S. Kumar", MaxCapacity = 30 },
            new List<BatchSchedule> { new() { DayOfWeek = 2, StartTime = new(9, 0, 0), EndTime = new(10, 0, 0) } });
        Assert.True(mechBatch1.Succeeded, mechBatch1.Message);

        // Duplicate BatchCode "B-01" in the SAME course & term MUST fail with exact clear message!
        var csDuplicate = await catalog.CreateBatchAsync(
            new CourseBatch { CourseId = csId, TermId = term.TermId, BatchCode = "B-01", InstructorName = "Dr. R. Iyer", MaxCapacity = 25 },
            new List<BatchSchedule> { new() { DayOfWeek = 3, StartTime = new(9, 0, 0), EndTime = new(10, 0, 0) } });
        Assert.False(csDuplicate.Succeeded);
        Assert.Equal("This Batch ID already exists for the selected course.", csDuplicate.Message);
    }

    // ---------- 3. Enrollment Reviews Across Academic Terms ----------

    [Fact(DisplayName = "R3 Admin sees and filters enrollment reviews across both previous and newly created academic terms")]
    public async Task R3_EnrollmentReviewsAccessibleAcrossAllAcademicTerms()
    {
        var previousTerm = await TestData.CreateTermAsync(app, registrationStartDays: -20, registrationEndDays: -5, withdrawalDeadlineDays: 10);
        var currentTerm = await TestData.CreateTermAsync(app, registrationStartDays: -1, registrationEndDays: 20, withdrawalDeadlineDays: 30);

        var prevBatch = await TestData.CreateBatchAsync(app, previousTerm.TermId, capacity: 5, requiresManualApproval: true);
        var currBatch = await TestData.CreateBatchAsync(app, currentTerm.TermId, capacity: 5, requiresManualApproval: true);

        var studentPrev = await TestData.CreateStudentAsync(app);
        var studentCurr = await TestData.CreateStudentAsync(app);

        int prevEnrollmentId;
        await using (var db = app.CreateDbContext())
        {
            var prevReq = new EnrollmentRequest
            {
                StudentId = studentPrev.Id,
                BatchId = prevBatch.BatchId,
                Status = EnrollmentStatus.PendingReview,
                SubmittedAt = DateTime.UtcNow.AddDays(-10)
            };
            db.EnrollmentRequests.Add(prevReq);
            await db.SaveChangesAsync();
            prevEnrollmentId = prevReq.EnrollmentId;
        }

        // Submit through normal flow for the newly created term
        var (currEnrollmentId, submitted, msg) = await TestData.ApplyAsync(app, studentCurr.Id, currBatch.BatchId);
        Assert.True(submitted, msg);
        Assert.Equal(EnrollmentStatus.PendingReview, (await TestData.GetEnrollmentAsync(app, currEnrollmentId)).Status);

        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);

        // Default view shows PendingReview from BOTH terms and distinguishes them by term name
        var allReviewsHtml = await admin.Client.GetStringAsync("/EnrollmentReview/Index");
        Assert.Contains(previousTerm.TermName, allReviewsHtml);
        Assert.Contains(currentTerm.TermName, allReviewsHtml);
        Assert.Contains(studentPrev.Email!, allReviewsHtml);
        Assert.Contains(studentCurr.Email!, allReviewsHtml);

        // Filtering by newly created term shows its review and excludes the other term's request
        var filteredHtml = await admin.Client.GetStringAsync($"/EnrollmentReview/Index?termId={currentTerm.TermId}");
        Assert.Contains(studentCurr.Email!, filteredHtml);
        Assert.DoesNotContain(studentPrev.Email!, filteredHtml);

        // Admin can also approve the pending request from the previous/closed term
        var approvePrev = await admin.PostFormAsync("/EnrollmentReview/Confirm", new Dictionary<string, string>
        {
            ["EnrollmentId"] = prevEnrollmentId.ToString(),
            ["Reason"] = "Approved from previous term backlog."
        }, tokenPageUrl: "/EnrollmentReview/Index");
        Assert.Equal(HttpStatusCode.Redirect, approvePrev.StatusCode);
        Assert.Equal(EnrollmentStatus.Confirmed, (await TestData.GetEnrollmentAsync(app, prevEnrollmentId)).Status);
    }

    // ---------- 4. Student Enrollment Status Issue (New Term Open vs Closed) ----------

    [Fact(DisplayName = "R4 Newly created academic term with local timezone offset (e.g., IST -330) opens immediately for students")]
    public async Task R4_NewlyCreatedTermWithLocalTimezoneDisplaysAsOpenNotClosed()
    {
        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);

        // Simulate an admin in IST (UTC+05:30 => JS getTimezoneOffset() = -330) entering current local time
        var istNow = DateTime.UtcNow.AddMinutes(330);
        var termName = $"Autumn {Random.Shared.Next(2030, 2099)}";

        var createTermResp = await admin.PostFormAsync("/Terms/Create", new Dictionary<string, string>
        {
            ["NewTerm.TermName"] = termName,
            ["NewTerm.RegistrationStartDate"] = istNow.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm"),
            ["NewTerm.RegistrationEndDate"] = istNow.AddDays(15).ToString("yyyy-MM-ddTHH:mm"),
            ["NewTerm.WithdrawalDeadline"] = istNow.AddDays(30).ToString("yyyy-MM-ddTHH:mm"),
            ["NewTerm.TimezoneOffsetMinutes"] = "-330"
        }, tokenPageUrl: "/Terms/Index");

        Assert.Equal(HttpStatusCode.Redirect, createTermResp.StatusCode);

        AcademicTerm createdTerm;
        int mechId;
        await using (var db = app.CreateDbContext())
        {
            createdTerm = await db.AcademicTerms.AsNoTracking().SingleAsync(t => t.TermName == termName);
            mechId = await db.Courses.Where(c => c.CourseCode == "MECH-101").Select(c => c.CourseId).SingleAsync();
        }

        // Must be Open right now!
        Assert.Equal(RegistrationWindowState.Open, EnrollmentWindowHelper.GetTermState(createdTerm));

        // Create a batch for this new term
        var createBatchResp = await admin.PostFormAsync("/CoursesAndBatches/Upsert", new Dictionary<string, string>
        {
            ["CourseId"] = mechId.ToString(),
            ["TermId"] = createdTerm.TermId.ToString(),
            ["BatchCode"] = "B-02",
            ["InstructorName"] = "Prof. Meera Nair",
            ["MaxCapacity"] = "25",
            ["DayOfWeek"] = "3",
            ["StartTime"] = "14:00",
            ["EndTime"] = "15:30",
            ["RoomNumber"] = "ME-105"
        }, tokenPageUrl: "/CoursesAndBatches/Upsert");
        Assert.Equal(HttpStatusCode.Redirect, createBatchResp.StatusCode);

        // Student views catalog and sees the batch as Open with an active Apply / Enroll link
        var student = await TestData.CreateStudentAsync(app);
        var studentSession = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);
        var catalogHtml = await studentSession.Client.GetStringAsync($"/CoursesAndBatches/Index?search={Uri.EscapeDataString(termName)}");

        Assert.Contains(termName, catalogHtml);
        Assert.Contains("Open", catalogHtml);
        Assert.Contains("Apply / Enroll", catalogHtml);
        Assert.DoesNotContain(">Closed</button>", catalogHtml);
    }

    // ---------- 5. Dedicated Admin Login Page ----------

    [Fact(DisplayName = "R5a Dedicated Admin Login authenticates admins and blocks students with no session cookie")]
    public async Task R5a_AdminLoginEnforcesAdminRole()
    {
        // Admin signs in via /Account/AdminLogin
        var adminSession = BrowserSession.Start(app);
        var adminResp = await adminSession.AdminLoginAsync(UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);
        Assert.Equal(HttpStatusCode.Redirect, adminResp.StatusCode);
        Assert.EndsWith("/Home/AdminDashboard", adminResp.Headers.Location!.OriginalString);

        // /Admin/Login route alias also renders the Admin Login page
        var aliasResp = await BrowserSession.Start(app).Client.GetAsync("/Admin/Login");
        Assert.Equal(HttpStatusCode.OK, aliasResp.StatusCode);
        Assert.Contains("Academic Admin Portal", await aliasResp.Content.ReadAsStringAsync());

        // Student credentials are refused on /Account/AdminLogin and NO session is issued
        var student = await TestData.CreateStudentAsync(app);
        var studentAttempt = BrowserSession.Start(app);
        var deniedResp = await studentAttempt.AdminLoginAsync(student.Email!, UcemsAppFactory.StudentPassword);
        Assert.Equal(HttpStatusCode.OK, deniedResp.StatusCode);
        var deniedBody = await deniedResp.Content.ReadAsStringAsync();
        Assert.Contains("restricted to Academic Administrators", deniedBody);

        // Verify the student was NOT signed in
        var dashCheck = await studentAttempt.Client.GetAsync("/Home/AdminDashboard");
        Assert.Equal(HttpStatusCode.Redirect, dashCheck.StatusCode);
        Assert.Contains("/Account/Login", dashCheck.Headers.Location!.OriginalString);
    }

    [Fact(DisplayName = "R5b Authenticated student visiting /Account/AdminLogin is denied access")]
    public async Task R5b_AuthenticatedStudentDeniedAdminLoginPage()
    {
        var student = await TestData.CreateStudentAsync(app);
        var session = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);

        var resp = await session.Client.GetAsync("/Account/AdminLogin");
        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        Assert.Contains("/Account/AccessDenied", resp.Headers.Location!.OriginalString);
    }

    // ---------- 6. Immediate Logout When Admin Deactivates a Student ----------

    [Fact(DisplayName = "R6 Deactivating a logged-in student immediately invalidates session, redirects with message, and blocks re-login")]
    public async Task R6_AdminDeactivationImmediatelyLogsOutActiveStudent()
    {
        var student = await TestData.CreateStudentAsync(app);
        var studentSession = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);

        // Confirm student currently has access
        var beforeResp = await studentSession.Client.GetAsync("/Home/StudentDashboard");
        Assert.Equal(HttpStatusCode.OK, beforeResp.StatusCode);

        // Admin deactivates the student account
        var adminSession = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);
        var toggleResp = await adminSession.PostFormAsync($"/Students/ToggleActive/{student.Id}", new Dictionary<string, string>(), "/Students/Index");
        Assert.Equal(HttpStatusCode.Redirect, toggleResp.StatusCode);

        // On the VERY NEXT request, student is immediately logged out and redirected with deactivated=true
        var afterDashboard = await studentSession.Client.GetAsync("/Home/StudentDashboard");
        Assert.Equal(HttpStatusCode.Redirect, afterDashboard.StatusCode);
        Assert.Contains("/Account/Login?deactivated=true", afterDashboard.Headers.Location!.OriginalString);

        // Login page shows clear deactivation message
        var loginHtml = await studentSession.Client.GetStringAsync(afterDashboard.Headers.Location);
        Assert.Contains("deactivated by an administrator", loginHtml);

        // API/AJAX session status check also returns 401
        var statusReq = new HttpRequestMessage(HttpMethod.Get, "/Account/SessionStatus");
        statusReq.Headers.Add("Accept", "application/json");
        var statusResp = await studentSession.Client.SendAsync(statusReq);
        Assert.Equal(HttpStatusCode.Unauthorized, statusResp.StatusCode);

        // Student cannot sign in again while inactive
        var reloginResp = await BrowserSession.Start(app).LoginAsync(student.Email!, UcemsAppFactory.StudentPassword);
        Assert.Equal(HttpStatusCode.OK, reloginResp.StatusCode);
        Assert.Contains("Invalid email or password.", await reloginResp.Content.ReadAsStringAsync());
    }

    // ---------- 7. Course Eligibility Validation (Frontend & Backend) ----------

    [Fact(DisplayName = "R7 Ineligible course is visible with disabled button & reason, and direct POST bypass is blocked server-side")]
    public async Task R7_CourseEligibilityEnforcedOnUiAndBackend()
    {
        var cs210Batch = await TestData.GetCs210BatchAsync(app);
        var student = await TestData.CreateStudentAsync(app); // Has NOT completed CS-101
        var session = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);

        // 1. Catalog displays CS-210 normally, disables enrollment button, and explains missing prerequisite
        var catalogHtml = await session.Client.GetStringAsync("/CoursesAndBatches/Index?search=CS-210");
        Assert.Contains("CS-210", catalogHtml);
        Assert.Contains("You are not eligible for this course.", catalogHtml);
        Assert.Contains("Missing prerequisite(s): CS-101", catalogHtml);
        Assert.Contains("disabled", catalogHtml);

        // 2. Apply page also disables submit/draft buttons
        var applyHtml = await session.Client.GetStringAsync($"/Enrollments/Apply?batchId={cs210Batch.BatchId}");
        Assert.Contains("You are not eligible for this course.", applyHtml);
        Assert.Contains("Not Eligible to Enroll", applyHtml);

        // 3. Attempting to bypass frontend via direct POST to /Enrollments/Apply is blocked server-side!
        var bypassResp = await session.PostFormAsync("/Enrollments/Apply", new Dictionary<string, string>
        {
            ["BatchId"] = cs210Batch.BatchId.ToString(),
            ["submitAction"] = "submit"
        }, tokenPageUrl: "/Home/StudentDashboard");

        Assert.Equal(HttpStatusCode.Redirect, bypassResp.StatusCode);
        Assert.Contains("/Enrollments/Apply", bypassResp.Headers.Location!.OriginalString);

        // Confirm ZERO enrollment records were created for this student
        await using var db = app.CreateDbContext();
        Assert.False(await db.EnrollmentRequests.AnyAsync(r => r.StudentId == student.Id && r.BatchId == cs210Batch.BatchId));
    }

    // ---------- 8. Admin Course Selection Dropdown ----------

    [Fact(DisplayName = "R8 Admin batch form uses Course Selection Dropdown with fixed Course IDs and rejects invalid CourseId")]
    public async Task R8_AdminBatchCreationUsesPredefinedCourseDropdown()
    {
        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);
        var upsertHtml = await admin.Client.GetStringAsync("/CoursesAndBatches/Upsert");

        // Must render dropdown populated with predefined courses and fixed Course IDs (no manual CourseCode input!)
        Assert.Contains("id=\"courseSelect\"", upsertHtml);
        Assert.Contains("data-code=\"CS-101\"", upsertHtml);
        Assert.Contains("data-code=\"MECH-101\"", upsertHtml);
        Assert.DoesNotContain("name=\"CourseCode\"", upsertHtml);

        // Submitting a non-existent CourseId is rejected cleanly
        var term = await TestData.GetSeededTermAsync(app);
        var badCourseResp = await admin.PostFormAsync("/CoursesAndBatches/Upsert", new Dictionary<string, string>
        {
            ["CourseId"] = "999999",
            ["TermId"] = term.TermId.ToString(),
            ["BatchCode"] = "B-99",
            ["InstructorName"] = "Dr. A. Rao",
            ["MaxCapacity"] = "20",
            ["DayOfWeek"] = "2",
            ["StartTime"] = "10:00",
            ["EndTime"] = "11:00"
        }, tokenPageUrl: "/CoursesAndBatches/Upsert");

        Assert.Equal(HttpStatusCode.OK, badCourseResp.StatusCode);
        Assert.Contains("Selected course does not exist", await badCourseResp.Content.ReadAsStringAsync());
    }

    // ---------- 9. Consistent Form Validation & Field-Specific Error Messages ----------

    [Fact(DisplayName = "R9 Missing required fields and invalid Batch ID format return field-specific errors without saving")]
    public async Task R9_FormValidationBlocksMissingFieldsAndInvalidFormats()
    {
        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);

        // 1. Batch Upsert with missing required fields & invalid BatchCode
        var invalidBatchResp = await admin.PostFormAsync("/CoursesAndBatches/Upsert", new Dictionary<string, string>
        {
            ["CourseId"] = "",
            ["TermId"] = "",
            ["BatchCode"] = "INVALID",
            ["InstructorName"] = "",
            ["MaxCapacity"] = "40",
            ["DayOfWeek"] = "1",
            ["StartTime"] = "11:00",
            ["EndTime"] = "10:00"
        }, tokenPageUrl: "/CoursesAndBatches/Upsert");

        Assert.Equal(HttpStatusCode.OK, invalidBatchResp.StatusCode);
        var batchBody = await invalidBatchResp.Content.ReadAsStringAsync();
        Assert.Contains("This field is required.", batchBody);
        Assert.Contains("Invalid Batch ID format.", batchBody);
        Assert.Contains("End time must be later than start time.", batchBody);

        // 2. Term Creation with missing required fields
        var invalidTermResp = await admin.PostFormAsync("/Terms/Create", new Dictionary<string, string>
        {
            ["NewTerm.TermName"] = "",
            ["NewTerm.RegistrationStartDate"] = "",
            ["NewTerm.RegistrationEndDate"] = "",
            ["NewTerm.WithdrawalDeadline"] = ""
        }, tokenPageUrl: "/Terms/Index");

        Assert.Equal(HttpStatusCode.OK, invalidTermResp.StatusCode);
        Assert.Contains("This field is required.", await invalidTermResp.Content.ReadAsStringAsync());

        // 3. Registration with missing required fields
        var anon = BrowserSession.Start(app);
        var invalidRegResp = await anon.PostFormAsync("/Account/Register", new Dictionary<string, string>
        {
            ["FullName"] = "",
            ["Email"] = "",
            ["Password"] = "",
            ["ConfirmPassword"] = ""
        }, tokenPageUrl: "/Account/Register");

        Assert.Equal(HttpStatusCode.OK, invalidRegResp.StatusCode);
        Assert.Contains("This field is required.", await invalidRegResp.Content.ReadAsStringAsync());
    }

    // ---------- 10. Academic Term Enrollment Status (Upcoming / Open / Closed) ----------

    [Fact(DisplayName = "R10a Admin can create and update term enrollment status (Upcoming -> Open -> Closed) reflected for students")]
    public async Task R10a_AcademicTermEnrollmentStatusCreateAndUpdate()
    {
        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);
        var termName = $"Winter {Random.Shared.Next(2030, 2099)}";
        var startUtc = DateTime.UtcNow.AddDays(5);

        // 1. Create as Upcoming
        var createResp = await admin.PostFormAsync("/Terms/Create", new Dictionary<string, string>
        {
            ["NewTerm.TermName"] = termName,
            ["NewTerm.RegistrationStartDate"] = startUtc.ToString("yyyy-MM-ddTHH:mm"),
            ["NewTerm.RegistrationEndDate"] = startUtc.AddDays(25).ToString("yyyy-MM-ddTHH:mm"),
            ["NewTerm.WithdrawalDeadline"] = startUtc.AddDays(40).ToString("yyyy-MM-ddTHH:mm"),
            ["NewTerm.EnrollmentStatus"] = TermEnrollmentStatus.Upcoming,
            ["NewTerm.TimezoneOffsetMinutes"] = "0"
        }, tokenPageUrl: "/Terms/Index");
        Assert.Equal(HttpStatusCode.Redirect, createResp.StatusCode);

        AcademicTerm term;
        int cs101Id;
        await using (var db = app.CreateDbContext())
        {
            term = await db.AcademicTerms.AsNoTracking().SingleAsync(t => t.TermName == termName);
            cs101Id = await db.Courses.Where(c => c.CourseCode == "CS-101").Select(c => c.CourseId).SingleAsync();
        }
        Assert.Equal(RegistrationWindowState.Upcoming, EnrollmentWindowHelper.GetTermState(term));

        // Attach a batch to this term
        var batchResp = await admin.PostFormAsync("/CoursesAndBatches/Upsert", new Dictionary<string, string>
        {
            ["CourseId"] = cs101Id.ToString(),
            ["TermId"] = term.TermId.ToString(),
            ["BatchCode"] = "B-03",
            ["InstructorName"] = "Dr. A. Rao",
            ["MaxCapacity"] = "20",
            ["DayOfWeek"] = "4",
            ["StartTime"] = "09:00",
            ["EndTime"] = "10:00"
        }, tokenPageUrl: "/CoursesAndBatches/Upsert");
        Assert.Equal(HttpStatusCode.Redirect, batchResp.StatusCode);

        var student = await TestData.CreateStudentAsync(app);
        var studentSession = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);

        // Student sees it as Upcoming (not open yet)
        var upcomingHtml = await studentSession.Client.GetStringAsync($"/CoursesAndBatches/Index?search={Uri.EscapeDataString(termName)}");
        Assert.Contains("Upcoming", upcomingHtml);

        // 2. Admin updates status to Open -> immediately reflected as Open for students
        var openResp = await admin.PostFormAsync($"/Terms/UpdateStatus/{term.TermId}", new Dictionary<string, string>
        {
            ["enrollmentStatus"] = TermEnrollmentStatus.Open
        }, tokenPageUrl: "/Terms/Index");
        Assert.Equal(HttpStatusCode.Redirect, openResp.StatusCode);

        var openHtml = await studentSession.Client.GetStringAsync($"/CoursesAndBatches/Index?search={Uri.EscapeDataString(termName)}");
        Assert.Contains("Open", openHtml);
        Assert.Contains("Apply / Enroll", openHtml);

        // 3. Admin updates status to Closed -> immediately reflected as Closed for students
        var closeResp = await admin.PostFormAsync($"/Terms/UpdateStatus/{term.TermId}", new Dictionary<string, string>
        {
            ["enrollmentStatus"] = TermEnrollmentStatus.Closed
        }, tokenPageUrl: "/Terms/Index");
        Assert.Equal(HttpStatusCode.Redirect, closeResp.StatusCode);

        var closedHtml = await studentSession.Client.GetStringAsync($"/CoursesAndBatches/Index?search={Uri.EscapeDataString(termName)}");
        Assert.Contains("Closed", closedHtml);
        Assert.DoesNotContain("Apply / Enroll", closedHtml);
    }

    [Fact(DisplayName = "R10b An Upcoming term automatically advances to Open once its start time arrives")]
    public void R10b_UpcomingTermAutomaticallyTransitionsWhenStartDateArrives()
    {
        var now = DateTime.UtcNow;
        var term = new AcademicTerm
        {
            TermName = "Auto Advance 2026",
            IsActive = true,
            EnrollmentStatus = TermEnrollmentStatus.Upcoming,
            RegistrationStartDate = now.AddMinutes(-5),
            RegistrationEndDate = now.AddDays(10),
            WithdrawalDeadline = now.AddDays(20)
        };

        Assert.Equal(RegistrationWindowState.Open, EnrollmentWindowHelper.GetTermState(term, now));
        Assert.Equal(RegistrationWindowState.Closed, EnrollmentWindowHelper.GetTermState(term, now.AddDays(11)));
    }

    // ---------- 11. Completed Courses Dropdown ----------

    [Fact(DisplayName = "R11 Completed Courses dropdown includes all created courses in the system including newly added and deactivated courses")]
    public async Task R11_CompletedCoursesDropdownListsAllSystemCourses()
    {
        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);
        var newCode = $"BIO-{Random.Shared.Next(100, 999)}";
        var inactiveCode = $"HIS-{Random.Shared.Next(100, 999)}";

        int inactiveCourseId;
        await using (var db = app.CreateDbContext())
        {
            var c1 = new Course { CourseCode = newCode, CourseTitle = "Molecular Biology", Credits = 3, IsActive = true };
            var c2 = new Course { CourseCode = inactiveCode, CourseTitle = "Ancient History", Credits = 3, IsActive = false };
            db.Courses.AddRange(c1, c2);
            await db.SaveChangesAsync();
            inactiveCourseId = c2.CourseId;
        }

        var student = await TestData.CreateStudentAsync(app);
        var studentsHtml = await admin.Client.GetStringAsync("/Students/Index");

        Assert.Contains("CS-101", studentsHtml);
        Assert.Contains("MECH-101", studentsHtml);
        Assert.Contains(newCode, studentsHtml);
        Assert.Contains(inactiveCode, studentsHtml);

        // Admin can assign the inactive historical course as completed for the student
        var assignResp = await admin.PostFormAsync("/Students/AddCompletedCourse", new Dictionary<string, string>
        {
            ["studentId"] = student.Id,
            ["courseId"] = inactiveCourseId.ToString(),
            ["grade"] = "A"
        }, tokenPageUrl: "/Students/Index");
        Assert.Equal(HttpStatusCode.Redirect, assignResp.StatusCode);

        await using var checkDb = app.CreateDbContext();
        Assert.True(await checkDb.StudentCompletedCourses.AnyAsync(sc => sc.StudentId == student.Id && sc.CourseId == inactiveCourseId));
    }

    // ---------- 12. Predefined Instructor Dropdown (Create & Edit Batch) ----------

    [Fact(DisplayName = "R12 Batch creation and editing use predefined instructor dropdown and reject unknown instructors")]
    public async Task R12_PredefinedInstructorDropdownAcrossCreateAndEdit()
    {
        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);
        var upsertHtml = await admin.Client.GetStringAsync("/CoursesAndBatches/Upsert");

        Assert.Contains("id=\"instructorSelect\"", upsertHtml);
        Assert.Contains("Dr. A. Rao", upsertHtml);
        Assert.Contains("Prof. Meera Nair", upsertHtml);

        var term = await TestData.CreateTermAsync(app);
        int eeId;
        await using (var db = app.CreateDbContext())
            eeId = await db.Courses.Where(c => c.CourseCode == "EE-101").Select(c => c.CourseId).SingleAsync();

        // Reject arbitrary non-predefined instructor
        var badInstResp = await admin.PostFormAsync("/CoursesAndBatches/Upsert", new Dictionary<string, string>
        {
            ["CourseId"] = eeId.ToString(),
            ["TermId"] = term.TermId.ToString(),
            ["BatchCode"] = "B-05",
            ["InstructorName"] = "Random Unknown Person",
            ["MaxCapacity"] = "30",
            ["DayOfWeek"] = "2",
            ["StartTime"] = "10:00",
            ["EndTime"] = "11:00"
        }, tokenPageUrl: "/CoursesAndBatches/Upsert");
        Assert.Equal(HttpStatusCode.OK, badInstResp.StatusCode);
        Assert.Contains("Please select an instructor from the list.", await badInstResp.Content.ReadAsStringAsync());

        // Create with valid predefined instructor
        var createResp = await admin.PostFormAsync("/CoursesAndBatches/Upsert", new Dictionary<string, string>
        {
            ["CourseId"] = eeId.ToString(),
            ["TermId"] = term.TermId.ToString(),
            ["BatchCode"] = "B-05",
            ["InstructorName"] = "Dr. S. Kumar",
            ["MaxCapacity"] = "30",
            ["DayOfWeek"] = "2",
            ["StartTime"] = "10:00",
            ["EndTime"] = "11:00"
        }, tokenPageUrl: "/CoursesAndBatches/Upsert");
        Assert.Equal(HttpStatusCode.Redirect, createResp.StatusCode);

        int batchId;
        await using (var db = app.CreateDbContext())
            batchId = await db.CourseBatches.Where(b => b.CourseId == eeId && b.TermId == term.TermId && b.BatchCode == "B-05").Select(b => b.BatchId).SingleAsync();

        // Edit the batch and change instructor to another predefined instructor
        var editPageHtml = await admin.Client.GetStringAsync($"/CoursesAndBatches/Upsert/{batchId}");
        Assert.Contains("Edit Course Batch", editPageHtml);
        Assert.Contains("Dr. S. Kumar", editPageHtml);

        var editResp = await admin.PostFormAsync("/CoursesAndBatches/Upsert", new Dictionary<string, string>
        {
            ["BatchId"] = batchId.ToString(),
            ["CourseId"] = eeId.ToString(),
            ["TermId"] = term.TermId.ToString(),
            ["BatchCode"] = "B-05",
            ["InstructorName"] = "Dr. Priya Menon",
            ["MaxCapacity"] = "35",
            ["DayOfWeek"] = "2",
            ["StartTime"] = "10:00",
            ["EndTime"] = "11:30"
        }, tokenPageUrl: $"/CoursesAndBatches/Upsert/{batchId}");
        Assert.Equal(HttpStatusCode.Redirect, editResp.StatusCode);

        await using var verifyDb = app.CreateDbContext();
        var updated = await verifyDb.CourseBatches.AsNoTracking().SingleAsync(b => b.BatchId == batchId);
        Assert.Equal("Dr. Priya Menon", updated.InstructorName);
        Assert.Equal(35, updated.MaxCapacity);
    }
}
