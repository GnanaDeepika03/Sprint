using System.Net;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Tests.Infrastructure;

namespace UCEMS.Tests;

/// <summary>
/// Security and RBAC scenarios (T01–T04, T12 in-app part), driven over HTTP through the full middleware pipeline.
/// </summary>
public class SecurityTests(UcemsAppFactory app) : IClassFixture<UcemsAppFactory>
{
    private static readonly Dictionary<string, string> NoFields = new();

    // ---------- T01: valid / invalid / inactive login ----------

    [Fact(DisplayName = "T01a Valid student login redirects to the student dashboard")]
    public async Task T01a_ValidStudentLogin()
    {
        var student = await TestData.CreateStudentAsync(app);

        var response = await BrowserSession.Start(app).LoginAsync(student.Email!, UcemsAppFactory.StudentPassword);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/Home/StudentDashboard", response.Headers.Location!.OriginalString);
    }

    [Fact(DisplayName = "T01b Valid admin login redirects to the admin dashboard")]
    public async Task T01b_ValidAdminLogin()
    {
        var response = await BrowserSession.Start(app).LoginAsync(UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/Home/AdminDashboard", response.Headers.Location!.OriginalString);
    }

    [Fact(DisplayName = "T01c Wrong password shows a generic error and signs nobody in")]
    public async Task T01c_InvalidPassword()
    {
        var student = await TestData.CreateStudentAsync(app);
        var session = BrowserSession.Start(app);

        var response = await session.LoginAsync(student.Email!, "Wrong@Pass1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invalid email or password.", await response.Content.ReadAsStringAsync());
        await AssertNotSignedInAsync(session);
    }

    [Fact(DisplayName = "T01d Inactive account gets the same generic error as a wrong password")]
    public async Task T01d_InactiveAccount()
    {
        var inactive = await TestData.CreateStudentAsync(app, isActive: false);
        var session = BrowserSession.Start(app);

        var response = await session.LoginAsync(inactive.Email!, UcemsAppFactory.StudentPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invalid email or password.", await response.Content.ReadAsStringAsync());
        await AssertNotSignedInAsync(session);
    }

    // ---------- T02: student blocked from admin routes ----------

    [Theory(DisplayName = "T02 Student is denied Academic Admin routes with 403")]
    [InlineData("/Home/AdminDashboard")]
    [InlineData("/EnrollmentReview/Index")]
    [InlineData("/Reports/Capacity")]
    [InlineData("/Reports/ExportCsv")]
    [InlineData("/Terms/Index")]
    [InlineData("/Students/Index")]
    [InlineData("/CoursesAndBatches/Upsert")]
    [InlineData("/EnrollmentReview/Evidence/1")]
    public async Task T02_StudentBlockedFromAdminRoutes(string adminUrl)
    {
        var student = await TestData.CreateStudentAsync(app);
        var session = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);

        var response = await session.Client.GetAsync(adminUrl);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);

        var deniedPage = await session.Client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.Forbidden, deniedPage.StatusCode);
    }

    // ---------- T03: cross-student IDOR ----------

    [Fact(DisplayName = "T03a Student B cannot withdraw Student A's confirmed enrollment")]
    public async Task T03a_CannotWithdrawAnotherStudentsEnrollment()
    {
        var term = await TestData.GetSeededTermAsync(app);
        var batch = await TestData.CreateBatchAsync(app, term.TermId);
        var studentA = await TestData.CreateStudentAsync(app);
        var studentB = await TestData.CreateStudentAsync(app);
        var (enrollmentA, _, _) = await TestData.ApplyAsync(app, studentA.Id, batch.BatchId);
        Assert.Equal(EnrollmentStatus.Confirmed, (await TestData.GetEnrollmentAsync(app, enrollmentA)).Status);

        var sessionB = await BrowserSession.LoginAsAsync(app, studentB.Email!, UcemsAppFactory.StudentPassword);
        var response = await sessionB.PostFormAsync($"/Enrollments/Withdraw/{enrollmentA}", NoFields, "/Home/StudentDashboard");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(EnrollmentStatus.Confirmed, (await TestData.GetEnrollmentAsync(app, enrollmentA)).Status);
        Assert.Equal(1, await TestData.GetEnrolledCountAsync(app, batch.BatchId));
    }

    [Fact(DisplayName = "T03b Student B cannot delete Student A's draft")]
    public async Task T03b_CannotDeleteAnotherStudentsDraft()
    {
        var term = await TestData.GetSeededTermAsync(app);
        var batch = await TestData.CreateBatchAsync(app, term.TermId);
        var studentA = await TestData.CreateStudentAsync(app);
        var studentB = await TestData.CreateStudentAsync(app);
        int draftId;
        await using (var db = app.CreateDbContext())
        {
            var draft = new Core.Entities.EnrollmentRequest { StudentId = studentA.Id, BatchId = batch.BatchId };
            db.EnrollmentRequests.Add(draft);
            await db.SaveChangesAsync();
            draftId = draft.EnrollmentId;
        }

        var sessionB = await BrowserSession.LoginAsAsync(app, studentB.Email!, UcemsAppFactory.StudentPassword);
        await sessionB.PostFormAsync($"/Enrollments/Delete/{draftId}", NoFields, "/Home/StudentDashboard");

        await using var check = app.CreateDbContext();
        Assert.True(await check.EnrollmentRequests.AnyAsync(r => r.EnrollmentId == draftId));
    }

    [Fact(DisplayName = "T03c A forged StudentId form field is ignored; the draft belongs to the signed-in user")]
    public async Task T03c_ForgedStudentIdIgnored()
    {
        var term = await TestData.GetSeededTermAsync(app);
        var batch = await TestData.CreateBatchAsync(app, term.TermId);
        var victim = await TestData.CreateStudentAsync(app);
        var attacker = await TestData.CreateStudentAsync(app);

        var session = await BrowserSession.LoginAsAsync(app, attacker.Email!, UcemsAppFactory.StudentPassword);
        await session.PostFormAsync("/Enrollments/Apply", new Dictionary<string, string>
        {
            ["BatchId"] = batch.BatchId.ToString(),
            ["StudentId"] = victim.Id,
            ["submitAction"] = "draft"
        }, "/Home/StudentDashboard");

        await using var db = app.CreateDbContext();
        var owners = await db.EnrollmentRequests.Where(r => r.BatchId == batch.BatchId).Select(r => r.StudentId).ToListAsync();
        Assert.Equal([attacker.Id], owners);
    }

    // ---------- Evidence download (served only through the app) ----------

    [Fact(DisplayName = "T03d Student downloads own evidence; another student gets 404; admin can download it")]
    public async Task T03d_EvidenceDownloadOwnerAndAdminOnly()
    {
        var term = await TestData.GetSeededTermAsync(app);
        var batch = await TestData.CreateBatchAsync(app, term.TermId);
        var owner = await TestData.CreateStudentAsync(app);
        var other = await TestData.CreateStudentAsync(app);
        byte[] content = [0x25, 0x50, 0x44, 0x46, 1, 2, 3];
        var (enrollmentId, submitted, message) = await TestData.ApplyAsync(app, owner.Id, batch.BatchId, content, "transcript.pdf");
        Assert.True(submitted, message);

        var ownerSession = await BrowserSession.LoginAsAsync(app, owner.Email!, UcemsAppFactory.StudentPassword);
        var own = await ownerSession.Client.GetAsync($"/Enrollments/Evidence/{enrollmentId}");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("transcript.pdf", own.Content.Headers.ContentDisposition!.FileNameStar ?? own.Content.Headers.ContentDisposition.FileName);
        Assert.Equal("attachment", own.Content.Headers.ContentDisposition.DispositionType);
        Assert.Equal(content, await own.Content.ReadAsByteArrayAsync());

        var otherSession = await BrowserSession.LoginAsAsync(app, other.Email!, UcemsAppFactory.StudentPassword);
        var stolen = await otherSession.Client.GetAsync($"/Enrollments/Evidence/{enrollmentId}");
        Assert.Equal(HttpStatusCode.NotFound, stolen.StatusCode);

        var admin = await BrowserSession.LoginAsAsync(app, UcemsAppFactory.AdminEmail, UcemsAppFactory.AdminPassword);
        var adminDownload = await admin.Client.GetAsync($"/EnrollmentReview/Evidence/{enrollmentId}");
        Assert.Equal(HttpStatusCode.OK, adminDownload.StatusCode);
        Assert.Equal(content, await adminDownload.Content.ReadAsByteArrayAsync());
    }

    [Fact(DisplayName = "T03e Evidence download returns 404 when the request has no evidence")]
    public async Task T03e_EvidenceDownloadWithoutEvidence()
    {
        var term = await TestData.GetSeededTermAsync(app);
        var batch = await TestData.CreateBatchAsync(app, term.TermId);
        var student = await TestData.CreateStudentAsync(app);
        var (enrollmentId, _, _) = await TestData.ApplyAsync(app, student.Id, batch.BatchId);

        var session = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);
        var response = await session.Client.GetAsync($"/Enrollments/Evidence/{enrollmentId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- T04: missing CSRF token ----------

    [Fact(DisplayName = "T04a Login POST without an anti-forgery token returns 400")]
    public async Task T04a_LoginWithoutCsrfToken()
    {
        var response = await BrowserSession.Start(app).PostFormAsync("/Account/Login", new Dictionary<string, string>
        {
            ["Email"] = UcemsAppFactory.AdminEmail,
            ["Password"] = UcemsAppFactory.AdminPassword
        }, tokenPageUrl: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact(DisplayName = "T04b Signed-in withdraw POST without an anti-forgery token returns 400 and changes nothing")]
    public async Task T04b_WithdrawWithoutCsrfToken()
    {
        var term = await TestData.GetSeededTermAsync(app);
        var batch = await TestData.CreateBatchAsync(app, term.TermId);
        var student = await TestData.CreateStudentAsync(app);
        var (enrollmentId, _, _) = await TestData.ApplyAsync(app, student.Id, batch.BatchId);

        var session = await BrowserSession.LoginAsAsync(app, student.Email!, UcemsAppFactory.StudentPassword);
        var response = await session.PostFormAsync($"/Enrollments/Withdraw/{enrollmentId}", NoFields, tokenPageUrl: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(EnrollmentStatus.Confirmed, (await TestData.GetEnrollmentAsync(app, enrollmentId)).Status);
    }

    // ---------- T12 (in-app part): anonymous access denied ----------

    [Theory(DisplayName = "T12a Anonymous users are sent to the login page")]
    [InlineData("/Enrollments/Index")]
    [InlineData("/Home/StudentDashboard")]
    [InlineData("/EnrollmentReview/Index")]
    [InlineData("/Reports/ExportCsv")]
    [InlineData("/Enrollments/Evidence/1")]
    [InlineData("/EnrollmentReview/Evidence/1")]
    public async Task T12a_AnonymousRedirectedToLogin(string url)
    {
        var response = await BrowserSession.Start(app).Client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.OriginalString);
    }

    [Fact(DisplayName = "T12b Dev-only smoke test page returns 404 outside Development")]
    public async Task T12b_DevTestHiddenOutsideDevelopment()
    {
        var response = await BrowserSession.Start(app).Client.GetAsync("/DevTest");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task AssertNotSignedInAsync(BrowserSession session)
    {
        var dashboard = await session.Client.GetAsync("/Home/StudentDashboard");
        Assert.Equal(HttpStatusCode.Redirect, dashboard.StatusCode);
        Assert.Contains("/Account/Login", dashboard.Headers.Location!.OriginalString);
    }
}
