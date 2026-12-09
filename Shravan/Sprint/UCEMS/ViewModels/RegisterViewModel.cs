using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;

namespace UCEMS.Web.ViewModels;

public class RegisterViewModel
{
    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Full name must be between 2 and 150 characters.")]
    [Display(Name = "Full Name")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [Display(Name = "Institutional Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [RegularExpression(ValidationPatterns.PasswordPattern, ErrorMessage = ValidationPatterns.PasswordError)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm Password")]
    public string ConfirmPassword { get; set; } = string.Empty;
}