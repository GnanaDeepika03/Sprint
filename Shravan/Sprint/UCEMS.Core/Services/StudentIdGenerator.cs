using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Data;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Core.Services;

/// <inheritdoc cref="IStudentIdGenerator"/>
public class StudentIdGenerator : IStudentIdGenerator
{
    private readonly ApplicationDbContext _db;

    public StudentIdGenerator(ApplicationDbContext db) => _db = db;

    /// <inheritdoc/>
    public async Task<string> GenerateNextStudentIdAsync(CancellationToken ct = default)
    {
        var year = DateTime.UtcNow.Year;
        var prefix = $"STU-{year}-";

        var existingIds = await _db.Users
            .AsNoTracking()
            .Where(u => u.StudentRollNumber != null && u.StudentRollNumber.StartsWith(prefix))
            .Select(u => u.StudentRollNumber!)
            .ToListAsync(ct);

        var maxSeq = 0;
        foreach (var id in existingIds)
        {
            if (id.Length == prefix.Length + 4
                && int.TryParse(id.AsSpan(prefix.Length), out var seq)
                && seq > maxSeq)
            {
                maxSeq = seq;
            }
        }

        var candidate = $"{prefix}{(maxSeq + 1):D4}";
        if (!ValidationPatterns.IsValidStudentId(candidate))
            throw new InvalidOperationException($"Generated Student ID '{candidate}' failed format validation.");

        return candidate;
    }
}
