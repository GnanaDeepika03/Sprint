using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;

namespace UCEMS.Core.Entities;

public class Course
{
    [Key]
    public int CourseId { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError), MaxLength(20)]
    [RegularExpression(ValidationPatterns.CourseIdPattern, ErrorMessage = ValidationPatterns.CourseIdError)]
    public string CourseCode { get; set; } = string.Empty; // e.g., CS-210

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError), MaxLength(200)]
    public string CourseTitle { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? Description { get; set; }

    [Range(1, 10, ErrorMessage = "Credits must be between 1 and 10.")]
    public int Credits { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<CoursePrerequisite> Prerequisites { get; set; } = new List<CoursePrerequisite>();
    public ICollection<CoursePrerequisite> RequiredForCourses { get; set; } = new List<CoursePrerequisite>();
    public ICollection<CourseBatch> CourseBatches { get; set; } = new List<CourseBatch>();
}