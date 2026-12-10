using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;
using UCEMS.Core.Entities;

namespace UCEMS.Web.ViewModels;

public class StudentDashboardViewModel
{
    public string FullName { get; set; } = string.Empty;
    public string? RollNumber { get; set; }
    public AcademicTerm? ActiveTerm { get; set; }
    public int ConfirmedCount { get; set; }
    public int ProcessingOrPendingCount { get; set; }
    public int DraftCount { get; set; }
    public List<EnrollmentRequest> RecentRequests { get; set; } = new();
}

public class AdminDashboardViewModel
{
    public AcademicTerm? ActiveTerm { get; set; }
    public int ActiveBatchesCount { get; set; }
    public int PendingReviewsCount { get; set; }
    public int ConfirmedSeatsCount { get; set; }
    public int TotalCapacity { get; set; }
    public double OverallFillPercent => TotalCapacity == 0 ? 0 : Math.Round((double)ConfirmedSeatsCount / TotalCapacity * 100, 1);
}

public class CourseBatchUpsertViewModel : IValidatableObject
{
    public int? BatchId { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Range(1, int.MaxValue, ErrorMessage = "Please select a valid course.")]
    [Display(Name = "Course")]
    public int? CourseId { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Range(1, int.MaxValue, ErrorMessage = "Please select a valid academic term.")]
    [Display(Name = "Academic Term")]
    public int? TermId { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [MaxLength(50)]
    [RegularExpression(ValidationPatterns.BatchIdPattern, ErrorMessage = ValidationPatterns.BatchIdError)]
    [Display(Name = "Batch ID")]
    public string BatchCode { get; set; } = "B-01";

    //[Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    //[StringLength(150, MinimumLength = 2, ErrorMessage = "Instructor name must be between 2 and 150 characters.")]
    //[Display(Name = "Instructor Name")]
    //public string InstructorName { get; set; } = string.Empty;
    [Display(Name = "Instructor Name")]
    public string? InstructorName { get; set; }


    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Range(1, 500, ErrorMessage = "Max capacity must be between 1 and 500.")]
    [Display(Name = "Max Capacity")]
    public int? MaxCapacity { get; set; } = 40;

    [Display(Name = "Requires Manual Admin Review")]
    public bool RequiresManualApproval { get; set; } = false;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Range(0, 6, ErrorMessage = "Please select a valid day of the week.")]
    [Display(Name = "Day of Week")]
    public int? DayOfWeek { get; set; } = 1;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Display(Name = "Start Time")]
    public TimeSpan? StartTime { get; set; } = new TimeSpan(10, 0, 0);

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Display(Name = "End Time")]
    public TimeSpan? EndTime { get; set; } = new TimeSpan(11, 30, 0);

    [MaxLength(50)]
    [RegularExpression(ValidationPatterns.RoomNumberPattern, ErrorMessage = ValidationPatterns.RoomNumberError)]
    [Display(Name = "Room Number")]
    public string? RoomNumber { get; set; } = "Room 101";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartTime.HasValue && EndTime.HasValue && EndTime.Value <= StartTime.Value)
        {
            yield return new ValidationResult(
                "End time must be later than start time.",
                new[] { nameof(EndTime) });
        }
    }
}

public class CreateCourseViewModel
{
    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [MaxLength(20)]
    [RegularExpression(ValidationPatterns.CourseIdPattern, ErrorMessage = ValidationPatterns.CourseIdError)]
    [Display(Name = "Course ID")]
    public string CourseCode { get; set; } = string.Empty;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [StringLength(200, MinimumLength = 2, ErrorMessage = "Course title must be between 2 and 200 characters.")]
    [Display(Name = "Course Title")]
    public string CourseTitle { get; set; } = string.Empty;

    [MaxLength(1000, ErrorMessage = "Description cannot exceed 1000 characters.")]
    public string? Description { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Range(1, 10, ErrorMessage = "Credits must be between 1 and 10.")]
    public int? Credits { get; set; } = 3;

    [Display(Name = "Prerequisite Course (Optional)")]
    public int? PrerequisiteCourseId { get; set; }
}

public class CreateTermViewModel : IValidatableObject
{
    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [MaxLength(100)]
    [RegularExpression(ValidationPatterns.TermNamePattern, ErrorMessage = ValidationPatterns.TermNameError)]
    [Display(Name = "Term Name")]
    public string TermName { get; set; } = string.Empty;

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Display(Name = "Registration Start")]
    public DateTime? RegistrationStartDate { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Display(Name = "Registration End")]
    public DateTime? RegistrationEndDate { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Display(Name = "Withdrawal Deadline")]
    public DateTime? WithdrawalDeadline { get; set; }

    [Required(ErrorMessage = ValidationPatterns.RequiredFieldError)]
    [Display(Name = "Enrollment Status")]
    public string EnrollmentStatus { get; set; } = TermEnrollmentStatus.Open;

    /// <summary>
    /// Browser <c>Date.prototype.getTimezoneOffset()</c> in minutes (0 = UTC, -330 = IST).
    /// </summary>
    public int TimezoneOffsetMinutes { get; set; } = 0;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!TermEnrollmentStatus.IsValid(EnrollmentStatus))
        {
            yield return new ValidationResult(
                "Please select Upcoming, Open, or Closed.",
                new[] { nameof(EnrollmentStatus) });
        }

        if (RegistrationStartDate.HasValue && RegistrationEndDate.HasValue
            && RegistrationEndDate.Value <= RegistrationStartDate.Value)
        {
            yield return new ValidationResult(
                "Registration End Date must be after Start Date.",
                new[] { nameof(RegistrationEndDate) });
        }

        if (RegistrationStartDate.HasValue && WithdrawalDeadline.HasValue
            && WithdrawalDeadline.Value < RegistrationStartDate.Value)
        {
            yield return new ValidationResult(
                "Withdrawal Deadline cannot be before Registration Start Date.",
                new[] { nameof(WithdrawalDeadline) });
        }
    }
}

public class EditTermViewModel : CreateTermViewModel
{
    [Required]
    [Range(1, int.MaxValue)]
    public int TermId { get; set; }
}

public class TermsIndexViewModel
{
    public List<AcademicTerm> Terms { get; set; } = new();
    public CreateTermViewModel NewTerm { get; set; } = new();
}

public class CatalogBatchItemViewModel
{
    public CourseBatch Batch { get; set; } = null!;
    public RegistrationWindowState WindowState { get; set; }
    public int SeatsLeft { get; set; }
    public int FillPercent { get; set; }
    public bool IsEligible { get; set; } = true;
    public string? EligibilityReason { get; set; }
}

public class EnrollmentReviewPageViewModel
{
    public List<EnrollmentRequest> Requests { get; set; } = new();
    public List<AcademicTerm> Terms { get; set; } = new();
    public int? SelectedTermId { get; set; }
    public string SelectedStatus { get; set; } = EnrollmentStatus.PendingReview;
    public int TotalPendingAcrossAllTerms { get; set; }
    public Dictionary<string, int> PendingCountByTerm { get; set; } = new();
}