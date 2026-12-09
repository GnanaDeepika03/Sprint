using System.Text.RegularExpressions;

namespace UCEMS.Core.Constants;

/// <summary>
/// Centralized regex patterns and consistent error messages for all identifiers and validated inputs across UCEMS.
/// Shared by database entities, domain services, MVC view models, and client-side unobtrusive validation.
/// </summary>
public static partial class ValidationPatterns
{
    public const string RequiredFieldError = "This field is required.";

    // Student ID: STU-YYYY-NNNN (e.g., STU-2026-0001) — auto-generated on the backend.
    public const string StudentIdPattern = @"^STU-\d{4}-\d{4}$";
    public const string StudentIdError = "Invalid Student ID format. Expected format: STU-YYYY-NNNN (e.g., STU-2026-0001).";

    // Course ID / Code: DEPT-NNN or DEPT-NNNN (e.g., CS-101, MECH-201).
    public const string CourseIdPattern = @"^[A-Z]{2,6}-\d{3,4}$";
    public const string CourseIdError = "Invalid Course ID format. Expected format: DEPT-NNN (e.g., CS-101, MECH-201).";

    // Batch ID / Code: B-NN or B-NNN (e.g., B-01, B-02, B-100).
    public const string BatchIdPattern = @"^B-\d{2,3}$";
    public const string BatchIdError = "Invalid Batch ID format. Expected format: B-NN (e.g., B-01).";

    // Academic Term Name: starts with a letter, 3-100 chars (e.g., Spring 2026, Fall 2026).
    public const string TermNamePattern = @"^[A-Za-z][A-Za-z0-9\s\-]{2,99}$";
    public const string TermNameError = "Invalid Academic Term name format. Start with a letter (e.g., Fall 2026).";

    // Optional Room Number (e.g., CS-204, Room 101).
    public const string RoomNumberPattern = @"^[A-Za-z0-9][A-Za-z0-9\s\-]{1,49}$";
    public const string RoomNumberError = "Invalid Room Number format (e.g., CS-204 or Room 101).";

    // Completed course letter grade.
    public const string GradePattern = @"^(A\+|A|A-|B\+|B|B-|C\+|C|C-|D\+|D|F|P)$";
    public const string GradeError = "Invalid grade format. Allowed grades: A+, A, A-, B+, B, B-, C+, C, C-, D+, D, F, P.";

    // Strong password matching ASP.NET Core Identity rules.
    public const string PasswordPattern = @"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^a-zA-Z0-9]).{8,}$";
    public const string PasswordError = "Password must be at least 8 characters and include uppercase, lowercase, a digit, and a special character.";

    [GeneratedRegex(StudentIdPattern, RegexOptions.CultureInvariant)]
    private static partial Regex StudentIdRegex();

    [GeneratedRegex(CourseIdPattern, RegexOptions.CultureInvariant)]
    private static partial Regex CourseIdRegex();

    [GeneratedRegex(BatchIdPattern, RegexOptions.CultureInvariant)]
    private static partial Regex BatchIdRegex();

    [GeneratedRegex(TermNamePattern, RegexOptions.CultureInvariant)]
    private static partial Regex TermNameRegex();

    [GeneratedRegex(RoomNumberPattern, RegexOptions.CultureInvariant)]
    private static partial Regex RoomNumberRegex();

    [GeneratedRegex(GradePattern, RegexOptions.CultureInvariant)]
    private static partial Regex GradeRegex();

    public static bool IsValidStudentId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && StudentIdRegex().IsMatch(value.Trim());

    public static bool IsValidCourseId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && CourseIdRegex().IsMatch(value.Trim());

    public static bool IsValidBatchId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && BatchIdRegex().IsMatch(value.Trim());

    public static bool IsValidTermName(string? value) =>
        !string.IsNullOrWhiteSpace(value) && TermNameRegex().IsMatch(value.Trim());

    public static bool IsValidRoomNumber(string? value) =>
        string.IsNullOrWhiteSpace(value) || RoomNumberRegex().IsMatch(value.Trim());

    public static bool IsValidGrade(string? value) =>
        !string.IsNullOrWhiteSpace(value) && GradeRegex().IsMatch(value.Trim());
}
