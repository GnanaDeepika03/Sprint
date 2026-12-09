using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;

namespace UCEMS.Web.ViewModels;

public class LoginViewModel
{
    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
}

public class EnrollmentDraftViewModel
{
    public int? EnrollmentId { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Range(1, int.MaxValue, ErrorMessage = "Please select a valid course batch.")]
    public int BatchId { get; set; }

    public IFormFile? EvidenceFile { get; set; }
}

public class EnrollmentDecisionViewModel
{
    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Range(1, int.MaxValue, ErrorMessage = "Invalid enrollment request.")]
    public int EnrollmentId { get; set; }

    [MaxLength(500, ErrorMessage = "Reason cannot exceed 500 characters.")]
    public string? Reason { get; set; }
}