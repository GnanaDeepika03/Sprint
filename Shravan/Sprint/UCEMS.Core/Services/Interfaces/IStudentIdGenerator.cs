namespace UCEMS.Core.Services.Interfaces;

/// <summary>
/// Generates unique, regex-compliant Student IDs on the backend (format: <c>STU-YYYY-NNNN</c>).
/// </summary>
public interface IStudentIdGenerator
{
    /// <summary>
    /// Generates the next unique Student ID for the current UTC year.
    /// </summary>
    Task<string> GenerateNextStudentIdAsync(CancellationToken ct = default);
}
