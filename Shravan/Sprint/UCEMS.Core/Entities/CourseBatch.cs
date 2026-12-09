using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;

namespace UCEMS.Core.Entities;

public class CourseBatch
{
    [Key]
    public int BatchId { get; set; }

    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;

    public int TermId { get; set; }
    public AcademicTerm Term { get; set; } = null!;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError), MaxLength(50)]
    [RegularExpression(ValidationPatterns.BatchIdPattern, ErrorMessage = ValidationPatterns.BatchIdError)]
    public string BatchCode { get; set; } = string.Empty; // e.g., B-01

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError), MaxLength(150)]
    public string InstructorName { get; set; } = string.Empty;

    [Range(1, 500, ErrorMessage = "Max capacity must be between 1 and 500.")]
    public int MaxCapacity { get; set; }
    public int EnrolledCount { get; set; } = 0;
    public bool RequiresManualApproval { get; set; } = false;

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<BatchSchedule> Schedules { get; set; } = new List<BatchSchedule>();
    public ICollection<EnrollmentRequest> EnrollmentRequests { get; set; } = new List<EnrollmentRequest>();
}