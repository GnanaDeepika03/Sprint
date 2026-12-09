using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;

namespace UCEMS.Core.Entities;

public class StudentCompletedCourse
{
    [Key]
    public int CompletionId { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    public string StudentId { get; set; } = string.Empty;
    public ApplicationUser Student { get; set; } = null!;

    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError), MaxLength(5)]
    [RegularExpression(ValidationPatterns.GradePattern, ErrorMessage = ValidationPatterns.GradeError)]
    public string Grade { get; set; } = string.Empty;

    public DateOnly CompletedDate { get; set; }
}