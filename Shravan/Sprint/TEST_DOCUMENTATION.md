# UCEMS – Test Documentation

University Course Enrollment Management System (ASP.NET Core 9 MVC, EF Core 9, Identity, Azure).

| | |
|---|---|
| Test project | `UCEMS.Tests` |
| Frameworks | xUnit 2.9.2, Moq 4.20.72, Microsoft.AspNetCore.Mvc.Testing 9.0.0, EF Core SQLite 9.0.0 |
| Last run | 8 Dec 2026, .NET SDK 9.0.321 |
| Result | **84 tests: 82 passed, 0 failed, 2 skipped** (skipped = Azure checks, need deployed URLs) |

---

## 1. How to run

**Visual Studio:** open `UCEMS/UCEMS.sln` → **Test → Run All Tests** (Test Explorer).

**Command line** (from the folder containing `UCEMS` and `UCEMS.Tests`):

```powershell
dotnet test UCEMS\UCEMS.sln
```

Run one scenario only, e.g. T09:

```powershell
dotnet test UCEMS\UCEMS.sln --filter "DisplayName~T09"
```

Run only the Moq unit tests:

```powershell
dotnet test UCEMS\UCEMS.sln --filter "FullyQualifiedName~UnitTests"
```

No SQL Server, Azure account or seed password is needed. Each test class creates its own temporary database and deletes it afterwards.

---

## 2. Test approach

The suite has two layers.

| Layer | Folder / files | What is real | What is replaced |
|---|---|---|---|
| **End-to-end (E2E)** | `SecurityTests.cs`, `BusinessRuleTests.cs`, `ConcurrencyTests.cs` | The whole app: middleware, routing, Identity cookie auth, anti-forgery, controllers, Razor views, services, startup seeding | SQL Server → temporary SQLite file |
| **Unit (Moq)** | `UnitTests/*` | One class under test | Its collaborators, mocked with **Moq** |
| **Azure smoke** | `AzureSmokeTests.cs` | Deployed Azure Blob / Function | Nothing; calls the real cloud URLs |

### How the E2E tests work

- `UcemsAppFactory` starts the real app in memory with `WebApplicationFactory<Program>`, swaps the database for a SQLite file, and seeds the same data as production: roles, the Academic Admin, term **Spring 2026**, **CS-101**, and **CS-210 batch B-01 with 1 seat**.
- `BrowserSession` behaves like a browser: it keeps cookies, reads the `__RequestVerificationToken` from the page and posts forms with it.
- Without `Blob:ServiceUri` the app uses the local dispatcher, so a submitted request is processed immediately (same rules as the Azure Function).

### How the Moq tests work

- Collaborators (`IBlobStorageService`, `IEnrollmentDispatcher`, `IEnrollmentReviewService`, `IEnrollmentEligibilityService`, `IEnrollmentService`, `IFormFile`) are mocked.
- Azure SDK clients (`BlobServiceClient`, `BlobContainerClient`, `BlobClient`) are mocked too, so the Azure storage code is tested without a storage account.
- Moq features used: `Setup` / `ReturnsAsync`, `It.Is<T>` / `It.IsAny<T>`, `MockBehavior.Strict`, `MockSequence` (call order), `Verify` with `Times.Once` / `Times.Never`, `VerifyNoOtherCalls`.
- Services that need `ApplicationDbContext` get a private in-memory SQLite database per test (`UnitTestDb`).

---

## 3. Test project structure

```
UCEMS.Tests/
├── Infrastructure/
│   ├── UcemsAppFactory.cs        Starts the app on a temporary SQLite DB
│   ├── SqliteTestDbContext.cs    Production model + SQLite-compatible RowVersion
│   ├── BrowserSession.cs         Cookie client: login, anti-forgery token, form posts
│   └── TestData.cs               Helpers: students, terms, batches, apply/submit
├── UnitTests/
│   ├── UnitTestDb.cs             In-memory DB per unit test
│   ├── EnrollmentServiceMoqTests.cs
│   ├── EnrollmentReviewServiceMoqTests.cs
│   ├── DispatcherMoqTests.cs
│   ├── EnrollmentsControllerMoqTests.cs
│   ├── EnrollmentFunctionsMoqTests.cs   Azure Function endpoints (UCEMS.Functions)
│   └── AzureBlobStorageMoqTests.cs      Azure Blob Storage service + local/Azure DI switch
├── SecurityTests.cs              T01–T04, T12 (in-app)
├── BusinessRuleTests.cs          T05–T08, T10, T11
├── ConcurrencyTests.cs           T09
└── AzureSmokeTests.cs            T12 (Azure)
```

---

## 4. End-to-End Verification & Demo Checklist (12 scenarios)

### 4.1 Security & RBAC

| ID | Scenario | Test(s) | Steps | Expected result | Status |
|---|---|---|---|---|---|
| T01a | Valid student login | `T01a_ValidStudentLogin` | Post login form with correct student credentials | 302 → `/Home/StudentDashboard` | ✅ Pass |
| T01b | Valid admin login | `T01b_ValidAdminLogin` | Post login form with seeded admin credentials | 302 → `/Home/AdminDashboard` | ✅ Pass |
| T01c | Invalid password | `T01c_InvalidPassword` | Post login with wrong password | 200, "Invalid email or password.", not signed in | ✅ Pass |
| T01d | Inactive account | `T01d_InactiveAccount` | Post login for a deactivated student | Same generic error as wrong password, not signed in | ✅ Pass |
| T02 | Student blocked from Admin routes | `T02_StudentBlockedFromAdminRoutes` (8 routes) | Signed-in student opens `/Home/AdminDashboard`, `/EnrollmentReview/Index`, `/Reports/Capacity`, `/Reports/ExportCsv`, `/Terms/Index`, `/Students/Index`, `/CoursesAndBatches/Upsert`, `/EnrollmentReview/Evidence/1` | 302 → `/Account/AccessDenied`, which returns **403** | ✅ Pass (8/8) |
| T03a | IDOR: withdraw | `T03a_CannotWithdrawAnotherStudentsEnrollment` | Student B posts `/Enrollments/Withdraw/{A's id}` | A's request stays Confirmed, seat count unchanged | ✅ Pass |
| T03b | IDOR: delete draft | `T03b_CannotDeleteAnotherStudentsDraft` | Student B posts `/Enrollments/Delete/{A's draft}` | A's draft still exists | ✅ Pass |
| T03c | IDOR: forged StudentId | `T03c_ForgedStudentIdIgnored` | Student B posts Apply with `StudentId = A's id` | Draft is owned by B (id comes from the cookie only) | ✅ Pass |
| T03d | IDOR: evidence download | `T03d_EvidenceDownloadOwnerAndAdminOnly` | A submits with `transcript.pdf`; A, B and admin download it | A: 200, same bytes, `attachment; filename=transcript.pdf`. B: **404**. Admin via `/EnrollmentReview/Evidence/{id}`: 200 | ✅ Pass |
| T03e | Evidence download, no file | `T03e_EvidenceDownloadWithoutEvidence` | Student downloads evidence of a request submitted without a file | 404 | ✅ Pass |
| T04a | Missing CSRF token (anonymous) | `T04a_LoginWithoutCsrfToken` | Post login form without `__RequestVerificationToken` | **HTTP 400** | ✅ Pass |
| T04b | Missing CSRF token (signed in) | `T04b_WithdrawWithoutCsrfToken` | Signed-in student posts Withdraw without token | **HTTP 400**, request still Confirmed | ✅ Pass |
| T12a | Anonymous access to app pages | `T12a_AnonymousRedirectedToLogin` (6 routes) | Anonymous GET `/Enrollments/Index`, `/Home/StudentDashboard`, `/EnrollmentReview/Index`, `/Reports/ExportCsv`, `/Enrollments/Evidence/1`, `/EnrollmentReview/Evidence/1` | 302 → `/Account/Login` | ✅ Pass (6/6) |
| T12b | Dev tools hidden | `T12b_DevTestHiddenOutsideDevelopment` | Anonymous GET `/DevTest` outside Development | 404 | ✅ Pass |
| T12c | Anonymous Blob access | `T12c_AnonymousBlobReadDenied` | Anonymous GET of a JSON blob in the private container | 404 / 409 / 403 / 401 | ⏭ Skipped (needs Azure URL) |
| T12d | Function without key | `T12d_FunctionWithoutKeyDenied` | POST to the Function URL without `x-functions-key` | **401** | ⏭ Skipped (needs Azure URL) |

### 4.2 Business & Concurrency Rules

| ID | Scenario | Test(s) | Steps | Expected result | Status |
|---|---|---|---|---|---|
| T05 | Unmet prerequisite | `T05_UnmetPrerequisiteRejected` | Student without CS-101 applies to CS-210 | Rejected: "Missing prerequisite(s): CS-101", no seat used | ✅ Pass |
| T06 | Closed registration | `T06_ClosedRegistrationBlocked` | Submit a draft in a term whose window ended | "Registration window is closed.", request stays Draft | ✅ Pass |
| T07 | Duplicate active request | `T07_DuplicateActiveRequestBlocked` | Confirmed student applies again to the same batch | Eligibility says "already have an active or confirmed enrollment"; only 1 active request; 1 seat used | ✅ Pass (see finding F1) |
| T08 | Schedule overlap | `T08_ScheduleOverlapRejected` | Confirmed Mon 10:00–11:30, then apply Mon 11:00–12:00 and Mon 11:30–12:30 | 11:00 slot Rejected ("Schedule conflict"); back-to-back 11:30 slot Confirmed | ✅ Pass |
| T09 | CS-210 1-seat race | `T09_LastSeatRace` | Two eligible students' submissions processed **in parallel** for the last seat | Exactly 1 Confirmed + 1 Rejected ("capacity full"); `EnrolledCount = 1` | ✅ Pass |
| T10a | Malformed JSON | `T10a_MalformedJsonHasNoSubmissionId` (4 payloads) | Parse `{ not json`, invalid GUID, `{}`, `null` | No usable submission id (treated as rejected) | ✅ Pass (4/4) |
| T10b | Unknown submission id | `T10b_UnknownSubmissionIdFailsSafely` | Process `Guid.Empty` and a random id | "Submission identifier not found.", no data changed | ✅ Pass |
| T10c | Duplicate Event Grid delivery | `T10c_DuplicateDeliveryIsIdempotent` | Process the same submission twice | 2nd call = "idempotent skip"; 1 seat used; 1 history entry | ✅ Pass |
| T11a | Withdraw before deadline | `T11a_WithdrawBeforeDeadline` | Confirmed student withdraws before deadline | Withdrawn; seat released (`EnrolledCount` 1 → 0) | ✅ Pass |
| T11b | Withdraw after deadline | `T11b_WithdrawAfterDeadline` | Confirmed student withdraws after deadline | "Withdrawal deadline has passed."; stays Confirmed; seat kept | ✅ Pass |

---

## 5. Unit tests with Moq

| Class under test | Test | Mocks | What it proves | Status |
|---|---|---|---|---|
| `EnrollmentService` | Submit uploads evidence first, then dispatches the JSON once | `IBlobStorageService`, `IEnrollmentDispatcher` (Strict + `MockSequence`) | Evidence is uploaded before Event Grid can fire; JSON sent exactly once with the right `SubmissionIdentifier` and evidence path | ✅ Pass |
| `EnrollmentService` | Submit without evidence dispatches only the JSON | same | `UploadEvidenceAsync` never called | ✅ Pass |
| `EnrollmentService` | **T06** Closed registration uploads and dispatches nothing | same | `VerifyNoOtherCalls` on both mocks | ✅ Pass |
| `EnrollmentService` | **T03** Another student's draft uploads and dispatches nothing | same | Ownership check runs before any storage call | ✅ Pass |
| `EnrollmentService` | Student opens own evidence | `IBlobStorageService` | Opens the path stored in `EvidenceBlobUrl` | ✅ Pass |
| `EnrollmentService` | **T03** Another student's evidence | same | Returns null; storage never called | ✅ Pass |
| `EnrollmentService` | Admin opens any evidence; no evidence → null | same (Strict) | Admin is not limited by owner; empty path never reaches storage | ✅ Pass |
| `EnrollmentReviewService` | **T05** Failed eligibility → Rejected with that reason | `IEnrollmentEligibilityService` | Reason stored, seat not used | ✅ Pass |
| `EnrollmentReviewService` | Eligible → Confirmed, takes one seat | same | Eligibility called once with student, batch and enrollment id | ✅ Pass |
| `EnrollmentReviewService` | Manual-approval batch → PendingReview | same | No seat used until admin approves | ✅ Pass |
| `EnrollmentReviewService` | **T10** Duplicate delivery checked only once | same | `Times.Once` across two deliveries; 1 seat used | ✅ Pass |
| `EnrollmentReviewService` | Admin rejection without reason refused | same | Eligibility never called, status unchanged | ✅ Pass |
| `LocalImmediateEnrollmentDispatcher` | Saves JSON, then processes immediately | `IBlobStorageService`, `IEnrollmentReviewService` (Strict + `MockSequence`) | Correct order; processed once | ✅ Pass |
| `AzureBlobEnrollmentDispatcher` | Only uploads the JSON | `IBlobStorageService` | No processing in the web app; Event Grid takes over | ✅ Pass |
| `EnrollmentsController` | **T03** Withdraw acts as the signed-in student | `IEnrollmentService` | Service called with the cookie's user id only | ✅ Pass |
| `EnrollmentsController` | Evidence over 5 MB rejected | `IEnrollmentService`, `IFormFile` | Service never called; error message shown | ✅ Pass |
| `EnrollmentsController` | Evidence download returns the signed-in student's file | `IEnrollmentService` | `FileStreamResult`, original file name, `application/octet-stream` (always downloaded, never rendered) | ✅ Pass |
| `EnrollmentsController` | **T03** Evidence not owned → 404 | `IEnrollmentService` | `NotFoundResult`; admin lookup never used | ✅ Pass |
| `EnrollmentsController` | "Save draft" does not submit | `IEnrollmentService` | `SubmitDraftAsync` `Times.Never` | ✅ Pass |
| `EnrollmentsController` | "Submit" submits the new draft | `IEnrollmentService` | Submits the id returned by `CreateDraftAsync` | ✅ Pass |
| `EnrollmentFunctions.ProcessEnrollment` | **T10** Malformed JSON → 400 (3 cases: bad JSON, bad GUID, non-JSON content type) | `IEnrollmentReviewService` | "Malformed request JSON."; processing never called | ✅ Pass (3/3) |
| `EnrollmentFunctions.ProcessEnrollment` | **T10** Missing `SubmissionIdentifier` → 400 (3 cases: `{}`, `null`, empty GUID) | same | "SubmissionIdentifier is missing."; processing never called | ✅ Pass (3/3) |
| `EnrollmentFunctions.ProcessEnrollment` | Unknown submission → 404 | same | Not-found is not retried | ✅ Pass |
| `EnrollmentFunctions.ProcessEnrollment` | First delivery → 200, `shouldNotify = true` | same | Returns status, student email, course; processed once | ✅ Pass |
| `EnrollmentFunctions.ProcessEnrollment` | **T10** Duplicate delivery → 200, `shouldNotify = false` | same | Logic App sends no second email | ✅ Pass |
| `EnrollmentFunctions.ProcessEnrollment` | Processing failure → 503 | same | Logic App retries | ✅ Pass |
| `EnrollmentFunctions.LogNotification` | Valid body → 200 + row saved | `IEnrollmentReviewService` (unused) | `NotificationLogs` row created | ✅ Pass |
| `EnrollmentFunctions.LogNotification` | Malformed JSON / missing fields → 400 (3 cases) | same | Nothing saved | ✅ Pass (3/3) |
| `EnrollmentFunctions.LogNotification` | Unknown enrollment → 404 | same | No foreign-key error | ✅ Pass |
| `AzureBlobStorageService` | Submission JSON → `enrollment-requests/<id>.json` | `BlobServiceClient`, `BlobContainerClient`, `BlobClient` | `.json` name (matches Event Grid filter), `application/json` content type, payload round-trips, uploaded once | ✅ Pass |
| `AzureBlobStorageService` | Evidence → `enrollment-evidence/<id>/<file>` | same | Client folder names stripped; overwrite on; request container untouched | ✅ Pass |
| `AzureBlobStorageService` | Evidence download streams the blob | same | Reads `enrollment-evidence/<id>/<file>`; returns the original file name | ✅ Pass |
| `AzureBlobStorageService` | Path outside the evidence container refused | same | Request JSON cannot be read through the evidence download; storage never called | ✅ Pass |
| `AzureBlobStorageService` | Missing evidence blob | same | Storage 404 becomes null (page shows 404, not an error) | ✅ Pass |
| `AzureBlobStorageService` | Container names from configuration | `BlobServiceClient` | `Blob:RequestContainerName` / `Blob:EvidenceContainerName` honoured | ✅ Pass |
| `AddUcemsCore` (DI) | `Blob:ServiceUri` set | none (real container) | Resolves `AzureBlobStorageService` + `AzureBlobEnrollmentDispatcher` | ✅ Pass |
| `AddUcemsCore` (DI) | `Blob:ServiceUri` empty | none | Uses `LocalStubBlobStorageService` + `LocalImmediateEnrollmentDispatcher`; no Azure client registered | ✅ Pass |

---

## 6. Running the Azure checks (T12c, T12d)

After the Azure deployment, set the URLs and run the suite again:

```powershell
$env:UCEMS_TEST_BLOB_URL     = "https://<storage-account>.blob.core.windows.net/enrollment-requests/<submission-id>.json"
$env:UCEMS_TEST_FUNCTION_URL = "https://<function-app>.azurewebsites.net/api/enrollments/process"   # no ?code=
dotnet test UCEMS\UCEMS.sln --filter "DisplayName~T12"
```

| Check | Pass condition |
|---|---|
| Private blob, anonymous GET | 404 (ResourceNotFound) or 409 (PublicAccessNotPermitted) |
| Function without key | 401 Unauthorized |

---

## 7. Findings

| # | Finding | Impact | Suggested fix |
|---|---|---|---|
| F1 | A second submit for the same batch is blocked only by the `UX_ActiveStudentBatchEnrollment` unique index, which throws a `DbUpdateException`. | Data stays correct, but the student sees the generic error page instead of a clear message. | In `SubmitDraftAsync`, call the eligibility duplicate check (or catch `DbUpdateException`) and return `ServiceResult.Fail(...)`. |
| F2 | `/Terms`, `/Students`, `/EnrollmentReview`, `/Enrollments` (without `/Index`) return 404 for everyone. | Typed or bookmarked short URLs fail; in-app links work. | Change the default route action from `Login` to `Index`, or keep using `/…/Index` links. |
| F3 | The schedule-overlap query used SQL `APPLY`, which SQLite cannot run. | Blocked testing without SQL Server. | **Fixed:** rewritten as a plain join in `EnrollmentEligibilityService` (same result on SQL Server). |

---

## 8. Limitations

- **SQLite instead of SQL Server.** Rules, indexes, CHECK constraints and transactions all run, but SQLite settles the T09 race with database locking. The `RowVersion` retry path only runs on SQL Server, so run T09 once against SQL Server (LocalDB or Azure SQL) before the final demo.
- **Azure Functions are unit-tested, not run in the Functions host.** `EnrollmentFunctionsMoqTests` calls the function methods directly; the function-key check (401) is verified by T12d after deployment.
- **Logic App email** is not tested automatically; verify it manually in the Logic App run history.

---

## 9. Code changes made for testing

| File | Change |
|---|---|
| `UCEMS/Program.cs` | Added `public partial class Program;` so the test host can start the app |
| `UCEMS.Core/Services/EnrollmentEligibilityService.cs` | Schedule-overlap query rewritten as a join (finding F3) |
| `UCEMS/UCEMS.sln` | Added the `UCEMS.Tests` and `UCEMS.Functions` projects |
| `UCEMS.Functions/*` | New Azure Functions project: `ProcessEnrollment`, `LogNotification` |
| `UCEMS.Core/Services/AzureBlobStorageService.cs` | Implemented (was commented out) |
| `UCEMS.Core/Extensions/CoreServiceCollectionExtensions.cs` | Registers `BlobServiceClient` (Managed Identity) + `AzureBlobStorageService` when `Blob:ServiceUri` is set |
| `UCEMS.Core/UCEMS.Core.csproj` | Added `Azure.Storage.Blobs` 12.30.2 and `Azure.Identity` 1.21.0 |
| `UCEMS.Core/Services/*BlobStorageService.cs`, `EnrollmentService.cs` | Evidence download: `OpenEvidenceAsync`, `OpenOwnEvidenceAsync`, `OpenEvidenceForAdminAsync` |
| `UCEMS/Controllers/EnrollmentsController.cs`, `EnrollmentReviewController.cs` | `GET Evidence/{id}` for students (own only) and admins; links in both list views |
