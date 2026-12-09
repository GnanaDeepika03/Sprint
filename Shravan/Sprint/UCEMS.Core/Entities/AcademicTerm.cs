using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;

namespace UCEMS.Core.Entities;

public class AcademicTerm
{
    [Key]
    public int TermId { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError), MaxLength(100)]
    [RegularExpression(ValidationPatterns.TermNamePattern, ErrorMessage = ValidationPatterns.TermNameError)]
    public string TermName { get; set; } = string.Empty;

    public DateTime RegistrationStartDate { get; set; }
    public DateTime RegistrationEndDate { get; set; }
    public DateTime WithdrawalDeadline { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Admin-managed enrollment status (<c>Upcoming</c>, <c>Open</c>, or <c>Closed</c>).
    /// Null falls back to date-based status for backward compatibility with legacy records.
    /// </summary>
    [MaxLength(20)]
    public string? EnrollmentStatus { get; set; }

    public ICollection<CourseBatch> CourseBatches { get; set; } = new List<CourseBatch>();
}