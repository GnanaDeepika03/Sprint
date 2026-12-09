using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using UCEMS.Core.Constants;

namespace UCEMS.Core.Entities;

public class ApplicationUser : IdentityUser
{
    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError), MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    // Nullable because AcademicAdmin accounts do not have a roll number.
    // Auto-generated on the backend for students in format STU-YYYY-NNNN.
    [MaxLength(50)]
    [RegularExpression(ValidationPatterns.StudentIdPattern, ErrorMessage = ValidationPatterns.StudentIdError)]
    public string? StudentRollNumber { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<StudentCompletedCourse> CompletedCourses { get; set; } = new List<StudentCompletedCourse>();
    public ICollection<EnrollmentRequest> EnrollmentRequests { get; set; } = new List<EnrollmentRequest>();
}