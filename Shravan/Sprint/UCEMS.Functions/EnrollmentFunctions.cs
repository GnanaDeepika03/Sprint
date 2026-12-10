using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using UCEMS.Core.Data;
using UCEMS.Core.DTOs;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Functions;

/// <summary>
/// HTTP endpoints called by the Logic App. Both require the function key (<c>x-functions-key</c> header);
/// anonymous calls get 401.
/// </summary>
public class EnrollmentFunctions
{
    // Prefix of the message ProcessSubmissionAsync returns when a submission was already processed.
    private const string AlreadyProcessedPrefix = "Already processed";

    private readonly IEnrollmentReviewService _review;
    private readonly ApplicationDbContext _db;
    private readonly ILogger<EnrollmentFunctions> _logger;

    public EnrollmentFunctions(IEnrollmentReviewService review, ApplicationDbContext db, ILogger<EnrollmentFunctions> logger)
    {
        _review = review;
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Runs the enrollment rules for one submitted request and returns the outcome for the Logic App's email step.
    /// Safe to call more than once for the same submission (Event Grid may deliver twice): only the first call
    /// changes data and returns <c>shouldNotify = true</c>.
    /// </summary>
    /// <param name="req">POST with the submission JSON from Blob Storage; only <c>SubmissionIdentifier</c> is used.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// 200 with status, reason, student contact details and <c>shouldNotify</c>;
    /// 400 for malformed JSON or a missing <c>SubmissionIdentifier</c>;
    /// 404 if the submission does not exist;
    /// 503 if processing failed (e.g. repeated seat conflicts) and the Logic App should retry.
    /// </returns>
    [Function("ProcessEnrollment")]
    public async Task<IActionResult> ProcessEnrollment(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "enrollments/process")] HttpRequest req,
        CancellationToken ct)
    {
        var (isJson, payload) = await TryReadJsonAsync<EnrollmentSubmissionBlobDto>(req, ct);
        if (!isJson)
            return new BadRequestObjectResult(new { status = "Rejected", reason = "Malformed request JSON." });
        if (payload is null || payload.SubmissionIdentifier == Guid.Empty)
            return new BadRequestObjectResult(new { status = "Rejected", reason = "SubmissionIdentifier is missing." });

        var id = payload.SubmissionIdentifier;
        ServiceResult<string> result;
        try
        {
            result = await _review.ProcessSubmissionAsync(id, ct);
        }
        catch (SqlException ex)
        {
            _logger.LogWarning(ex, "Transient SQL error while processing submission {SubmissionId} (SQL error {ErrorNumber}).", id, ex.Number);
            return new ObjectResult(new { status = "Failed", reason = "Database temporarily unavailable. Please retry." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (!result.Succeeded)
        {
            if (!await _db.EnrollmentRequests.AnyAsync(r => r.SubmissionIdentifier == id, ct))
                return new NotFoundObjectResult(new { status = "Rejected", reason = result.Message });

            _logger.LogWarning("Submission {SubmissionId} not processed: {Reason}", id, result.Message);
            return new ObjectResult(new { status = "Failed", reason = result.Message }) { StatusCode = StatusCodes.Status503ServiceUnavailable };
        }

        var processedNow = !result.Message.StartsWith(AlreadyProcessedPrefix, StringComparison.Ordinal);

        var outcome = await _db.EnrollmentRequests.AsNoTracking()
            .Where(r => r.SubmissionIdentifier == id)
            .Select(r => new
            {
                r.EnrollmentId,
                r.DecisionReason,
                r.Student.Email,
                r.Student.FullName,
                r.Batch.Course.CourseCode,
                r.Batch.BatchCode
            })
            .FirstAsync(ct);

        _logger.LogInformation("Submission {SubmissionId} -> {Status} (notify: {ShouldNotify})", id, result.Data, processedNow);

        return new OkObjectResult(new
        {
            submissionIdentifier = id,
            enrollmentId = outcome.EnrollmentId,
            status = result.Data,
            reason = outcome.DecisionReason,
            studentEmail = outcome.Email,
            studentName = outcome.FullName,
            course = outcome.CourseCode,
            batch = outcome.BatchCode,
            shouldNotify = processedNow
        });
    }

    /// <summary>
    /// Records that the Logic App tried to email a student, so admins can audit notifications.
    /// Values longer than the database columns are cut to fit.
    /// </summary>
    /// <param name="req">POST with a <see cref="NotificationLogRequest"/> JSON body.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// 200 with the new <c>notificationId</c>;
    /// 400 for malformed JSON or missing fields;
    /// 404 if the enrollment does not exist.
    /// </returns>
    [Function("LogNotification")]
    public async Task<IActionResult> LogNotification(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "notifications/log")] HttpRequest req,
        CancellationToken ct)
    {
        var (isJson, body) = await TryReadJsonAsync<NotificationLogRequest>(req, ct);
        if (!isJson || body is null || body.EnrollmentId <= 0
            || string.IsNullOrWhiteSpace(body.RecipientEmail)
            || string.IsNullOrWhiteSpace(body.Subject)
            || string.IsNullOrWhiteSpace(body.DeliveryStatus))
        {
            return new BadRequestObjectResult(new { reason = "EnrollmentId, RecipientEmail, Subject and DeliveryStatus are required." });
        }

        try
        {
            if (!await _db.EnrollmentRequests.AnyAsync(r => r.EnrollmentId == body.EnrollmentId, ct))
                return new NotFoundObjectResult(new { reason = $"Enrollment {body.EnrollmentId} not found." });

            var log = new NotificationLog
            {
                EnrollmentId = body.EnrollmentId,
                RecipientEmail = Clip(body.RecipientEmail, 256),
                Subject = Clip(body.Subject, 250),
                DeliveryStatus = Clip(body.DeliveryStatus, 50),
                SentAt = DateTime.UtcNow
            };
            _db.NotificationLogs.Add(log);
            await _db.SaveChangesAsync(ct);

            return new OkObjectResult(new { notificationId = log.NotificationId });
        }
        catch (SqlException ex)
        {
            _logger.LogWarning(ex, "Transient SQL error while logging notification for enrollment {EnrollmentId} (SQL error {ErrorNumber}).", body.EnrollmentId, ex.Number);
            return new ObjectResult(new { reason = "Database temporarily unavailable. Please retry." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }
    }

    /// <summary>
    /// Reads the request body as JSON without throwing.
    /// </summary>
    /// <returns><c>IsJson = false</c> if the body is not valid JSON for <typeparamref name="T"/> or is not sent as JSON.</returns>
    private static async Task<(bool IsJson, T? Value)> TryReadJsonAsync<T>(HttpRequest req, CancellationToken ct)
    {
        try
        {
            return (true, await req.ReadFromJsonAsync<T>(ct));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return (false, default);
        }
    }

    private static string Clip(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
