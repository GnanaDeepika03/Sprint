using System.Data;
using Azure.Core;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.DTOs;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Core.Services;

/// <inheritdoc cref="IEnrollmentService"/>
public class EnrollmentService : IEnrollmentService
{
    private readonly ApplicationDbContext _db;
    private readonly IBlobStorageService _blob;
    private readonly IEnrollmentDispatcher _dispatcher;

    public EnrollmentService(ApplicationDbContext db, IBlobStorageService blob, IEnrollmentDispatcher dispatcher)
    {
        _db = db; _blob = blob; _dispatcher = dispatcher;
    }



    /// <inheritdoc/>
    public async Task<List<EnrollmentRequest>> GetStudentEnrollmentsAsync(string studentId, CancellationToken ct = default) =>
        await _db.EnrollmentRequests
            .AsNoTracking()
            .Include(r => r.Batch).ThenInclude(b => b.Course)
            .Include(r => r.Batch).ThenInclude(b => b.Term)
            .Where(r => r.StudentId == studentId)
            .OrderByDescending(r => r.EnrollmentId)
            .ToListAsync(ct);

    /// <inheritdoc/>
    public async Task<EnrollmentRequest?> GetStudentEnrollmentByIdAsync(string studentId, int enrollmentId, CancellationToken ct = default) =>
        await _db.EnrollmentRequests
            .AsNoTracking()
            .Include(r => r.Batch).ThenInclude(b => b.Course)
            .Include(r => r.Batch).ThenInclude(b => b.Term)
            .FirstOrDefaultAsync(r => r.EnrollmentId == enrollmentId && r.StudentId == studentId, ct);

    /// <inheritdoc/>
    public async Task<ServiceResult<int>> CreateDraftAsync(string studentId, int batchId, CancellationToken ct = default)
    {
        var batchExists = await _db.CourseBatches.AnyAsync(b => b.BatchId == batchId && b.Course.IsActive, ct);
        if (!batchExists) return ServiceResult<int>.Fail("Selected batch does not exist.");

        var draft = new EnrollmentRequest
        {
            StudentId = studentId,
            BatchId = batchId,
            Status = EnrollmentStatus.Draft,
            SubmissionIdentifier = Guid.NewGuid()
        };

        _db.EnrollmentRequests.Add(draft);
        await _db.SaveChangesAsync(ct);

        _db.EnrollmentHistoryLogs.Add(new EnrollmentHistoryLog
        {
            EnrollmentId = draft.EnrollmentId,
            PreviousStatus = null,
            NewStatus = EnrollmentStatus.Draft,
            ChangedByUserId = studentId,
            Remarks = "Draft created.",
            ChangedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync(ct);

        return ServiceResult<int>.Ok(draft.EnrollmentId, "Draft saved.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> UpdateDraftAsync(string studentId, int enrollmentId, int newBatchId, CancellationToken ct = default)
    {
        var draft = await _db.EnrollmentRequests
            .FirstOrDefaultAsync(r => r.EnrollmentId == enrollmentId && r.StudentId == studentId, ct);

        if (draft is null) return ServiceResult.Fail("Draft not found.");
        if (draft.Status != EnrollmentStatus.Draft) return ServiceResult.Fail("Only Draft requests can be edited.");

        draft.BatchId = newBatchId;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Draft updated.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> DeleteDraftAsync(string studentId, int enrollmentId, CancellationToken ct = default)
    {
        var draft = await _db.EnrollmentRequests
            .FirstOrDefaultAsync(r => r.EnrollmentId == enrollmentId && r.StudentId == studentId, ct);

        if (draft is null) return ServiceResult.Fail("Draft not found.");
        if (draft.Status != EnrollmentStatus.Draft) return ServiceResult.Fail("Only Draft requests can be deleted.");

        _db.EnrollmentRequests.Remove(draft);
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Draft deleted.");
    }


    /// <inheritdoc/>
    public async Task<ServiceResult<Guid>> SubmitDraftAsync(
        string studentId, int enrollmentId, Stream? evidenceStream, string? evidenceFileName, CancellationToken ct = default)
    {
        var request = await _db.EnrollmentRequests
            .Include(r => r.Batch).ThenInclude(b => b.Course)
            .Include(r => r.Batch).ThenInclude(b => b.Term)
            .FirstOrDefaultAsync(r => r.EnrollmentId == enrollmentId && r.StudentId == studentId, ct);

        if (request is null) return ServiceResult<Guid>.Fail("Enrollment draft not found.");
        if (request.Status != EnrollmentStatus.Draft) return ServiceResult<Guid>.Fail("Only Draft requests can be submitted.");

        var nowUtc = DateTime.UtcNow;
        if (!request.Batch.Course.IsActive || !request.Batch.Term.IsActive)
            return ServiceResult<Guid>.Fail("Selected course or term is not active.");

        if (!EnrollmentWindowHelper.IsTermRegistrationOpen(request.Batch.Term, nowUtc))
            return ServiceResult<Guid>.Fail("Registration window is closed.");

        // Step 1: Upload optional evidence FIRST (so Event Grid doesn't fire prematurely)
        if (evidenceStream is not null && !string.IsNullOrWhiteSpace(evidenceFileName))
        {
            request.EvidenceBlobUrl = await _blob.UploadEvidenceAsync(
                request.SubmissionIdentifier, evidenceFileName, evidenceStream, ct);
        }

        // Step 2: Persist Submitted status & UTC timestamp BEFORE publishing JSON
        request.Status = EnrollmentStatus.Submitted;
        request.SubmittedAt = nowUtc;

        _db.EnrollmentHistoryLogs.Add(new EnrollmentHistoryLog
        {
            EnrollmentId = request.EnrollmentId,
            PreviousStatus = EnrollmentStatus.Draft,
            NewStatus = EnrollmentStatus.Submitted,
            ChangedByUserId = studentId,
            Remarks = "Submitted for processing.",
            ChangedAt = nowUtc
        });
        await _db.SaveChangesAsync(ct);


        var dto = new EnrollmentSubmissionBlobDto
        {
            SubmissionIdentifier = request.SubmissionIdentifier,
            EnrollmentId = request.EnrollmentId,
            StudentId = request.StudentId,
            BatchId = request.BatchId,
            SubmittedAt = nowUtc,
            EvidenceBlobPath = request.EvidenceBlobUrl
        };

        var dispatch = await _dispatcher.DispatchAsync(dto, ct);
        request.JsonBlobUrl = dispatch.Data;
        await _db.SaveChangesAsync(ct);

        return ServiceResult<Guid>.Ok(request.SubmissionIdentifier, dispatch.Message);
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> WithdrawAsync(string studentId, int enrollmentId, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var request = await _db.EnrollmentRequests
            .Include(r => r.Batch).ThenInclude(b => b.Term)
            .FirstOrDefaultAsync(r => r.EnrollmentId == enrollmentId && r.StudentId == studentId, ct);

        if (request is null) return ServiceResult.Fail("Enrollment not found.");
        if (request.Status == EnrollmentStatus.Withdrawn || request.Status == EnrollmentStatus.Rejected)
            return ServiceResult.Fail("Request cannot be withdrawn.");

        if (DateTime.UtcNow > request.Batch.Term.WithdrawalDeadline)
            return ServiceResult.Fail("Withdrawal deadline has passed.");

        var prevStatus = request.Status;

        // Release seat ONLY if previously Confirmed
        if (prevStatus == EnrollmentStatus.Confirmed && request.Batch.EnrolledCount > 0)
            request.Batch.EnrolledCount -= 1;

        request.Status = EnrollmentStatus.Withdrawn;
        request.DecisionReason = "Withdrawn by student before deadline.";

        _db.EnrollmentHistoryLogs.Add(new EnrollmentHistoryLog
        {
            EnrollmentId = request.EnrollmentId,
            PreviousStatus = prevStatus,
            NewStatus = EnrollmentStatus.Withdrawn,
            ChangedByUserId = studentId,
            Remarks = request.DecisionReason,
            ChangedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Ok("Enrollment withdrawn.");
    }

    /// <inheritdoc/>
    public Task<EvidenceFile?> OpenOwnEvidenceAsync(string studentId, int enrollmentId, CancellationToken ct = default) =>
        OpenEvidenceAsync(_db.EnrollmentRequests.Where(r => r.EnrollmentId == enrollmentId && r.StudentId == studentId), ct);

    /// <inheritdoc/>
    public Task<EvidenceFile?> OpenEvidenceForAdminAsync(int enrollmentId, CancellationToken ct = default) =>
        OpenEvidenceAsync(_db.EnrollmentRequests.Where(r => r.EnrollmentId == enrollmentId), ct);

    private async Task<EvidenceFile?> OpenEvidenceAsync(IQueryable<EnrollmentRequest> request, CancellationToken ct)
    {
        var path = await request.AsNoTracking().Select(r => r.EvidenceBlobUrl).FirstOrDefaultAsync(ct);
        return string.IsNullOrEmpty(path) ? null : await _blob.OpenEvidenceAsync(path, ct);
    }
}