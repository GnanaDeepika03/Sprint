using UCEMS.Core.DTOs;
using UCEMS.Core.Entities;

namespace UCEMS.Core.Services.Interfaces;

/// <summary>
/// Manages academic terms and their registration and withdrawal dates.
/// </summary>
public interface IAcademicTermService
{
    Task<List<AcademicTerm>> GetAllAsync(CancellationToken ct = default);

    Task<AcademicTerm?> GetByIdAsync(int termId, CancellationToken ct = default);

    /// <summary>
    /// Gets the active term, preferring one whose registration window is currently open.
    /// </summary>
    Task<AcademicTerm?> GetActiveTermAsync(CancellationToken ct = default);

    /// <summary>
    /// Creates a term after validating dates, enrollment status, and unique name.
    /// </summary>
    Task<ServiceResult<int>> CreateTermAsync(AcademicTerm term, CancellationToken ct = default);

    /// <summary>
    /// Updates an existing academic term's name, dates, and enrollment status.
    /// </summary>
    Task<ServiceResult> UpdateTermAsync(AcademicTerm term, CancellationToken ct = default);

    /// <summary>
    /// Updates only the enrollment status (<c>Upcoming</c>, <c>Open</c>, or <c>Closed</c>) of an academic term.
    /// </summary>
    Task<ServiceResult> UpdateEnrollmentStatusAsync(int termId, string enrollmentStatus, CancellationToken ct = default);

    /// <summary>
    /// Switches a term between active and inactive.
    /// </summary>
    Task<ServiceResult> ToggleActiveAsync(int termId, CancellationToken ct = default);
}
