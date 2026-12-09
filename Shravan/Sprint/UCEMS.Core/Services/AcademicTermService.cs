using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.DTOs;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Core.Services;

/// <inheritdoc cref="IAcademicTermService"/>
public class AcademicTermService : IAcademicTermService
{
    private readonly ApplicationDbContext _db;
    public AcademicTermService(ApplicationDbContext db) => _db = db;

    /// <inheritdoc/>
    public async Task<List<AcademicTerm>> GetAllAsync(CancellationToken ct = default) =>
        await _db.AcademicTerms.AsNoTracking().OrderByDescending(t => t.RegistrationStartDate).ToListAsync(ct);

    /// <inheritdoc/>
    public async Task<AcademicTerm?> GetByIdAsync(int termId, CancellationToken ct = default) =>
        await _db.AcademicTerms.AsNoTracking().FirstOrDefaultAsync(t => t.TermId == termId, ct);

    /// <inheritdoc/>
    public async Task<AcademicTerm?> GetActiveTermAsync(CancellationToken ct = default)
    {
        var activeTerms = await _db.AcademicTerms
            .AsNoTracking()
            .Where(t => t.IsActive)
            .OrderByDescending(t => t.RegistrationStartDate)
            .ToListAsync(ct);

        if (activeTerms.Count == 0)
            return null;

        var nowUtc = DateTime.UtcNow;
        return activeTerms.FirstOrDefault(t => EnrollmentWindowHelper.IsTermRegistrationOpen(t, nowUtc))
            ?? activeTerms[0];
    }

    /// <inheritdoc/>
    public async Task<ServiceResult<int>> CreateTermAsync(AcademicTerm term, CancellationToken ct = default)
    {
        term.TermName = (term.TermName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(term.TermName))
            return ServiceResult<int>.Fail(ValidationPatterns.RequiredFieldError);

        if (!ValidationPatterns.IsValidTermName(term.TermName))
            return ServiceResult<int>.Fail(ValidationPatterns.TermNameError);

        if (term.RegistrationEndDate <= term.RegistrationStartDate)
            return ServiceResult<int>.Fail("Registration End Date must be after Start Date.");

        if (term.WithdrawalDeadline < term.RegistrationStartDate)
            return ServiceResult<int>.Fail("Withdrawal Deadline cannot be before Registration Start Date.");

        if (!string.IsNullOrWhiteSpace(term.EnrollmentStatus))
        {
            var normalizedStatus = TermEnrollmentStatus.Normalize(term.EnrollmentStatus);
            if (normalizedStatus is null)
                return ServiceResult<int>.Fail("Invalid Enrollment Status. Choose Upcoming, Open, or Closed.");
            if (normalizedStatus == TermEnrollmentStatus.Upcoming && term.RegistrationStartDate <= DateTime.UtcNow)
                return ServiceResult<int>.Fail("To set status to Upcoming, Registration Start Date must be in the future.");
            term.EnrollmentStatus = normalizedStatus;
        }
        else
        {
            term.EnrollmentStatus = EnrollmentWindowHelper.GetStatusLabel(EnrollmentWindowHelper.GetTermState(term));
            if (term.EnrollmentStatus == "Inactive")
                term.EnrollmentStatus = TermEnrollmentStatus.Closed;
        }

        if (await _db.AcademicTerms.AnyAsync(t => t.TermName.ToLower() == term.TermName.ToLower(), ct))
            return ServiceResult<int>.Fail($"Academic Term '{term.TermName}' already exists.");

        _db.AcademicTerms.Add(term);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<int>.Ok(term.TermId, $"Term '{term.TermName}' created.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> UpdateTermAsync(AcademicTerm term, CancellationToken ct = default)
    {
        var existing = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.TermId == term.TermId, ct);
        if (existing is null) return ServiceResult.Fail("Term not found.");

        var name = (term.TermName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return ServiceResult.Fail(ValidationPatterns.RequiredFieldError);

        if (!ValidationPatterns.IsValidTermName(name))
            return ServiceResult.Fail(ValidationPatterns.TermNameError);

        if (term.RegistrationEndDate <= term.RegistrationStartDate)
            return ServiceResult.Fail("Registration End Date must be after Start Date.");

        if (term.WithdrawalDeadline < term.RegistrationStartDate)
            return ServiceResult.Fail("Withdrawal Deadline cannot be before Registration Start Date.");

        var normalizedStatus = TermEnrollmentStatus.Normalize(term.EnrollmentStatus);
        if (normalizedStatus is null)
            return ServiceResult.Fail("Invalid Enrollment Status. Choose Upcoming, Open, or Closed.");

        if (normalizedStatus == TermEnrollmentStatus.Upcoming && term.RegistrationStartDate <= DateTime.UtcNow)
            return ServiceResult.Fail("To set status to Upcoming, Registration Start Date must be in the future.");

        if (await _db.AcademicTerms.AnyAsync(t => t.TermId != term.TermId && t.TermName.ToLower() == name.ToLower(), ct))
            return ServiceResult.Fail($"Academic Term '{name}' already exists.");

        existing.TermName = name;
        existing.RegistrationStartDate = term.RegistrationStartDate;
        existing.RegistrationEndDate = term.RegistrationEndDate;
        existing.WithdrawalDeadline = term.WithdrawalDeadline;
        existing.EnrollmentStatus = normalizedStatus;
        if (normalizedStatus == TermEnrollmentStatus.Open)
            existing.IsActive = true;

        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"Term '{existing.TermName}' updated.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> UpdateEnrollmentStatusAsync(int termId, string enrollmentStatus, CancellationToken ct = default)
    {
        var existing = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.TermId == termId, ct);
        if (existing is null) return ServiceResult.Fail("Term not found.");

        var normalized = TermEnrollmentStatus.Normalize(enrollmentStatus);
        if (normalized is null)
            return ServiceResult.Fail("Invalid Enrollment Status. Choose Upcoming, Open, or Closed.");

        var nowUtc = DateTime.UtcNow;
        if (normalized == TermEnrollmentStatus.Upcoming && existing.RegistrationStartDate <= nowUtc)
            return ServiceResult.Fail("To set status to Upcoming, edit the term and set Registration Start Date to a future date.");

        existing.EnrollmentStatus = normalized;
        if (normalized == TermEnrollmentStatus.Open || normalized == TermEnrollmentStatus.Upcoming)
            existing.IsActive = true;

        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"Term '{existing.TermName}' status updated to {normalized}.");
    }

    /// <inheritdoc/>
    public async Task<ServiceResult> ToggleActiveAsync(int termId, CancellationToken ct = default)
    {
        var term = await _db.AcademicTerms.FindAsync(new object[] { termId }, ct);
        if (term is null) return ServiceResult.Fail("Term not found.");
        term.IsActive = !term.IsActive;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"Term '{term.TermName}' is now {(term.IsActive ? "Active" : "Inactive")}.");
    }
}