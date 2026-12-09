using UCEMS.Core.DTOs;
using UCEMS.Core.Entities;

namespace UCEMS.Core.Services.Interfaces;

/// <summary>
/// Reads and maintains the course catalog: courses, prerequisites, terms, batches and schedules.
/// </summary>
public interface ICourseCatalogService
{
    /// <summary>
    /// Gets batches whose course and term are both active, ordered by course code and batch code.
    /// </summary>
    /// <param name="search">Optional text matched against course code or title.</param>
    /// <param name="onlyAvailable">When <c>true</c>, returns only batches with seats left.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<List<CourseBatch>> GetActiveCatalogAsync(string? search, bool onlyAvailable, CancellationToken ct = default);
    Task<List<Course>> GetAllCoursesAsync(CancellationToken ct = default);
    Task<List<Course>> GetActiveCoursesAsync(CancellationToken ct = default);
    Task<List<AcademicTerm>> GetAllTermsAsync(CancellationToken ct = default);

    /// <summary>
    /// Gets a batch with its course, prerequisites, term and schedules.
    /// </summary>
    /// <returns>The batch, or <c>null</c> if it does not exist.</returns>
    Task<CourseBatch?> GetBatchWithDetailsAsync(int batchId, CancellationToken ct = default);

    /// <summary>
    /// Creates a course with a normalized (trimmed, upper-case) code and links its prerequisites.
    /// </summary>
    /// <param name="course">The course to create.</param>
    /// <param name="prerequisiteIds">Ids of required courses; the course itself is ignored if listed.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The new course id, or a failure if the code already exists or a constraint is violated.</returns>
    Task<ServiceResult<int>> CreateCourseAsync(Course course, List<int>? prerequisiteIds, CancellationToken ct = default);

    /// <summary>
    /// Updates course details and replaces its prerequisite list.
    /// </summary>
    Task<ServiceResult> UpdateCourseAsync(Course course, List<int>? prerequisiteIds, CancellationToken ct = default);

    /// <summary>
    /// Soft-deletes a course by setting <see cref="Course.IsActive"/> to <c>false</c>; history is kept.
    /// </summary>
    Task<ServiceResult> DeactivateCourseAsync(int courseId, CancellationToken ct = default);

    /// <summary>
    /// Creates a batch and its schedule slots.
    /// </summary>
    /// <param name="batch">The batch to create.</param>
    /// <param name="schedules">Time slots; each must end after it starts.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The new batch id, or a failure if the batch code already exists in the course/term or a slot is invalid.</returns>
    Task<ServiceResult<int>> CreateBatchAsync(CourseBatch batch, List<BatchSchedule> schedules, CancellationToken ct = default);

    /// <summary>
    /// Updates an existing batch and replaces its schedule slots.
    /// </summary>
    Task<ServiceResult> UpdateBatchAsync(CourseBatch batch, List<BatchSchedule> schedules, CancellationToken ct = default);
}

/// <summary>
/// Applies the enrollment business rules for a student and a batch.
/// </summary>
public interface IEnrollmentEligibilityService
{
    /// <summary>
    /// Checks, in order: active student, active course and term, open registration window,
    /// completed prerequisites, no duplicate active request, no schedule clash with confirmed classes
    /// in the same term, and seats remaining. Stops at the first failed rule.
    /// </summary>
    /// <param name="studentId">Id of the student (from the login, never from form input).</param>
    /// <param name="batchId">Id of the batch being requested.</param>
    /// <param name="ignoreEnrollmentId">Request to exclude from duplicate and clash checks, so a request is not compared with itself.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Success with "Eligible", or a failure whose message explains the broken rule.</returns>
    Task<ServiceResult> ValidateEligibilityAsync(string studentId, int batchId, int? ignoreEnrollmentId = null, CancellationToken ct = default);

    /// <summary>
    /// Validates eligibility for an already-submitted request during admin approval across current or previous academic terms
    /// (checks active student, active course, prerequisites, duplicates, schedule overlap, and remaining capacity).
    /// </summary>
    Task<ServiceResult> ValidateEligibilityForAdminReviewAsync(string studentId, int batchId, int? ignoreEnrollmentId = null, CancellationToken ct = default);
}

/// <summary>
/// Stores enrollment evidence files and request JSON in private storage.
/// </summary>
public interface IBlobStorageService
{
    /// <summary>
    /// Uploads a supporting evidence file for a submission.
    /// </summary>
    /// <param name="submissionId">Submission identifier used to keep file names unique.</param>
    /// <param name="fileName">Original file name; only the file name part is kept.</param>
    /// <param name="content">File content stream.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The private storage path of the file (not a SAS URL).</returns>
    Task<string> UploadEvidenceAsync(Guid submissionId, string fileName, Stream content, CancellationToken ct = default);

    /// <summary>
    /// Uploads the request JSON as <c>{SubmissionIdentifier}.json</c>. In Azure, this upload triggers Event Grid.
    /// </summary>
    /// <returns>The private storage path of the JSON file.</returns>
    Task<string> UploadSubmissionJsonAsync(EnrollmentSubmissionBlobDto payload, CancellationToken ct = default);

    /// <summary>
    /// Opens an evidence file for streaming through the app. Only paths inside the evidence container are accepted.
    /// </summary>
    /// <param name="evidencePath">Path returned by <see cref="UploadEvidenceAsync"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The file, or <c>null</c> if the path is not an evidence path or the file does not exist.</returns>
    Task<EvidenceFile?> OpenEvidenceAsync(string evidencePath, CancellationToken ct = default);
}

/// <summary>
/// Manages a student's own enrollment requests. Every method checks that the request belongs to <c>studentId</c>.
/// </summary>
public interface IEnrollmentService
{
    /// <summary>
    /// Gets all requests of the student with course and term details, newest first.
    /// </summary>
    Task<List<EnrollmentRequest>> GetStudentEnrollmentsAsync(string studentId, CancellationToken ct = default);

    /// <summary>
    /// Gets a single enrollment request belonging to the student, or <c>null</c> if not found or owned by another student.
    /// </summary>
    Task<EnrollmentRequest?> GetStudentEnrollmentByIdAsync(string studentId, int enrollmentId, CancellationToken ct = default);

    /// <summary>
    /// Creates a <c>Draft</c> request with a new submission identifier and records it in history.
    /// </summary>
    /// <returns>The new enrollment id.</returns>
    Task<ServiceResult<int>> CreateDraftAsync(string studentId, int batchId, CancellationToken ct = default);

    /// <summary>
    /// Moves a draft to another batch. Only <c>Draft</c> requests can be changed.
    /// </summary>
    Task<ServiceResult> UpdateDraftAsync(string studentId, int enrollmentId, int newBatchId, CancellationToken ct = default);

    /// <summary>
    /// Deletes a request. Only <c>Draft</c> requests can be deleted.
    /// </summary>
    Task<ServiceResult> DeleteDraftAsync(string studentId, int enrollmentId, CancellationToken ct = default);

    /// <summary>
    /// Submits a draft: uploads optional evidence, saves the <c>Submitted</c> status, then dispatches the request JSON.
    /// The status is saved before the JSON is published, so processing always finds the request as <c>Submitted</c>.
    /// </summary>
    /// <param name="studentId">Owner of the draft.</param>
    /// <param name="enrollmentId">Draft to submit.</param>
    /// <param name="evidenceStream">Optional evidence file content.</param>
    /// <param name="evidenceFileName">Optional evidence file name; required when <paramref name="evidenceStream"/> is set.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The submission identifier (tracking id), or a failure if the draft is missing or registration is closed.</returns>
    Task<ServiceResult<Guid>> SubmitDraftAsync(string studentId, int enrollmentId, Stream? evidenceStream, string? evidenceFileName, CancellationToken ct = default);

    /// <summary>
    /// Withdraws a request before the term's withdrawal deadline, inside a serializable transaction.
    /// A seat is released only if the request was <c>Confirmed</c>.
    /// </summary>
    Task<ServiceResult> WithdrawAsync(string studentId, int enrollmentId, CancellationToken ct = default);

    /// <summary>
    /// Opens the evidence file of one of the student's own requests.
    /// </summary>
    /// <returns>The file, or <c>null</c> if the request is not the student's, has no evidence, or the file is missing.</returns>
    Task<EvidenceFile?> OpenOwnEvidenceAsync(string studentId, int enrollmentId, CancellationToken ct = default);

    /// <summary>
    /// Opens the evidence file of any request. For Academic Admins only; the caller must enforce the role.
    /// </summary>
    /// <returns>The file, or <c>null</c> if the request has no evidence or the file is missing.</returns>
    Task<EvidenceFile?> OpenEvidenceForAdminAsync(int enrollmentId, CancellationToken ct = default);
}

/// <summary>
/// Decides enrollment requests and allocates seats atomically.
/// </summary>
public interface IEnrollmentReviewService
{
    /// <summary>
    /// Gets requests waiting for admin review across all academic terms, oldest first.
    /// </summary>
    Task<List<EnrollmentRequest>> GetPendingReviewsAsync(CancellationToken ct = default);

    /// <summary>
    /// Gets enrollment requests for admin review across all academic terms, optionally filtered by term and status.
    /// </summary>
    Task<List<EnrollmentRequest>> GetReviewsAsync(int? termId = null, string? status = null, CancellationToken ct = default);

    /// <summary>
    /// Processes a submitted request: rejects it, moves it to <c>PendingReview</c> (manual-approval batches),
    /// or confirms it and takes a seat. Runs in a serializable transaction and retries up to 3 times on
    /// concurrency conflicts. Already-processed submissions are skipped, so repeated events never take two seats.
    /// Called by the local dispatcher and the Azure Function.
    /// </summary>
    /// <param name="submissionIdentifier">Tracking id from the request JSON.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The resulting status in <see cref="ServiceResult{T}.Data"/> and the reason in <see cref="ServiceResult.Message"/>.</returns>
    Task<ServiceResult<string>> ProcessSubmissionAsync(Guid submissionIdentifier, CancellationToken ct = default);

    /// <summary>
    /// Confirms or rejects a <c>PendingReview</c> request. Approval rechecks eligibility before taking a seat.
    /// </summary>
    /// <param name="enrollmentId">Request to decide.</param>
    /// <param name="adminUserId">Admin making the decision; saved as the reviewer.</param>
    /// <param name="approve"><c>true</c> to confirm, <c>false</c> to reject.</param>
    /// <param name="reason">Decision reason; required when rejecting.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ServiceResult> AdminDecideAsync(int enrollmentId, string adminUserId, bool approve, string? reason, CancellationToken ct = default);
}

/// <summary>
/// Builds admin reports.
/// </summary>
public interface IReportingService
{
    /// <summary>
    /// Gets seat usage for every batch, ordered by term, course and batch.
    /// </summary>
    /// <param name="termId">Optional term filter; <c>null</c> returns all terms.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<List<BatchCapacityReportItem>> GetCapacityReportAsync(int? termId = null, CancellationToken ct = default);
}

/// <summary>
/// One row of the batch capacity report.
/// </summary>
public class BatchCapacityReportItem
{
    public string TermName { get; set; } = string.Empty;
    public string CourseCode { get; set; } = string.Empty;
    public string CourseTitle { get; set; } = string.Empty;
    public string BatchCode { get; set; } = string.Empty;
    public int MaxCapacity { get; set; }
    public int ConfirmedCount { get; set; }

    /// <summary>
    /// Requests that are <c>Submitted</c> or <c>PendingReview</c>; they do not use a seat yet.
    /// </summary>
    public int PendingCount { get; set; }
    public int AvailableSeats => Math.Max(0, MaxCapacity - ConfirmedCount);
    public double UtilizationPercent => MaxCapacity == 0 ? 0 : Math.Round((double)ConfirmedCount / MaxCapacity * 100, 1);
}
