using System.Data;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.DTOs;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Core.Services;

/// <inheritdoc cref="IEnrollmentReviewService"/>
public class EnrollmentReviewService : IEnrollmentReviewService
{
    private readonly ApplicationDbContext _db;
    private readonly IEnrollmentEligibilityService _eligibility;

    public EnrollmentReviewService(ApplicationDbContext db, IEnrollmentEligibilityService eligibility)
    {
        _db = db;
        _eligibility = eligibility;
    }

    /// <inheritdoc/>
    public async Task<List<EnrollmentRequest>> GetPendingReviewsAsync(CancellationToken ct = default) =>
        await GetReviewsAsync(termId: null, status: EnrollmentStatus.PendingReview, ct);

    /// <inheritdoc/>
    public async Task<List<EnrollmentRequest>> GetReviewsAsync(int? termId = null, string? status = null, CancellationToken ct = default)
    {
        var query = _db.EnrollmentRequests
            .AsNoTracking()
            .Include(r => r.Student)
            .Include(r => r.Batch).ThenInclude(b => b.Course)
            .Include(r => r.Batch).ThenInclude(b => b.Term)
            .Include(r => r.ReviewedByAdmin)
            .Where(r => r.Status != EnrollmentStatus.Draft);

        if (termId.HasValue)
            query = query.Where(r => r.Batch.TermId == termId.Value);

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
            query = query.Where(r => r.Status == status);

        return await query
            .OrderByDescending(r => r.Batch.Term.RegistrationStartDate)
            .ThenBy(r => r.SubmittedAt)
            .ToListAsync(ct);
    }

    /// <inheritdoc/>
    public async Task<ServiceResult<string>> ProcessSubmissionAsync(Guid submissionIdentifier, CancellationToken ct = default)
    {
        const int maxRetries = 3;
        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            try
            {
                var request = await _db.EnrollmentRequests
                    .Include(r => r.Batch)
                    .FirstOrDefaultAsync(r => r.SubmissionIdentifier == submissionIdentifier, ct);

                if (request is null)
                    return ServiceResult<string>.Fail("Submission identifier not found.");

                // Idempotency guard: skip if already processed (PendingReview, Confirmed, Rejected, Withdrawn)
                if (request.Status != EnrollmentStatus.Submitted || request.ProcessedAt.HasValue)
                    return ServiceResult<string>.Ok(request.Status, "Already processed (idempotent skip).");

                var prevStatus = request.Status;
                var check = await _eligibility.ValidateEligibilityAsync(request.StudentId, request.BatchId, request.EnrollmentId, ct);

                if (!check.Succeeded)
                {
                    request.Status = EnrollmentStatus.Rejected;
                    request.DecisionReason = check.Message;
                }
                else if (request.Batch.RequiresManualApproval)
                {
                    // Eligible, waiting for Admin review (do NOT consume seat yet)
                    request.Status = EnrollmentStatus.PendingReview;
                    request.DecisionReason = "Eligible. Awaiting Academic Admin review.";
                }
                else
                {
                    // Auto-confirm and allocate seat atomically
                    request.Batch.EnrolledCount += 1;
                    request.Status = EnrollmentStatus.Confirmed;
                    request.DecisionReason = "Confirmed automatically.";
                }

                request.ProcessedAt = DateTime.UtcNow;
                _db.EnrollmentHistoryLogs.Add(new EnrollmentHistoryLog
                {
                    EnrollmentId = request.EnrollmentId,
                    PreviousStatus = prevStatus,
                    NewStatus = request.Status,
                    Remarks = request.DecisionReason,
                    ChangedAt = DateTime.UtcNow
                });

                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return ServiceResult<string>.Ok(request.Status, request.DecisionReason ?? "Processed.");
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync(ct);
                _db.ChangeTracker.Clear();
                if (attempt == maxRetries)
                    return ServiceResult<string>.Fail("High concurrency conflict. Please retry.");
            }
        }
        return ServiceResult<string>.Fail("Unable to process submission.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> AdminDecideAsync(
        int enrollmentId, string adminUserId, bool approve, string? reason, CancellationToken ct = default)
    {
        if (!approve && string.IsNullOrWhiteSpace(reason))
            return ServiceResult.Fail("A rejection reason is required.");

        const int maxRetries = 3;
        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            try
            {
                var request = await _db.EnrollmentRequests
                    .Include(r => r.Batch)
                    .FirstOrDefaultAsync(r => r.EnrollmentId == enrollmentId, ct);

                if (request is null) return ServiceResult.Fail("Enrollment request not found.");
                if (request.Status != EnrollmentStatus.PendingReview)
                    return ServiceResult.Fail($"Only PendingReview requests can be decided (current: {request.Status}).");

                var prevStatus = request.Status;

                if (approve)
                {
                    var check = await _eligibility.ValidateEligibilityForAdminReviewAsync(
                        request.StudentId, request.BatchId, request.EnrollmentId, ct);
                    if (!check.Succeeded)
                        return ServiceResult.Fail(check.Message);

                    request.Batch.EnrolledCount += 1;
                    request.Status = EnrollmentStatus.Confirmed;
                    request.DecisionReason = string.IsNullOrWhiteSpace(reason) ? "Confirmed by Academic Admin." : reason.Trim();
                }
                else
                {
                    request.Status = EnrollmentStatus.Rejected;
                    request.DecisionReason = reason!.Trim();
                }

                request.ReviewedByAdminId = adminUserId;
                request.ProcessedAt = DateTime.UtcNow;

                _db.EnrollmentHistoryLogs.Add(new EnrollmentHistoryLog
                {
                    EnrollmentId = request.EnrollmentId,
                    PreviousStatus = prevStatus,
                    NewStatus = request.Status,
                    ChangedByUserId = adminUserId,
                    Remarks = request.DecisionReason,
                    ChangedAt = DateTime.UtcNow
                });

                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return ServiceResult.Ok($"Request {request.Status}.");
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync(ct);
                _db.ChangeTracker.Clear();
                if (attempt == maxRetries)
                    return ServiceResult.Fail("Seat count changed concurrently. Please try again.");
            }
        }
        return ServiceResult.Fail("Decision could not be saved.");
    }
}