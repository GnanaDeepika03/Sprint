namespace UCEMS.Core.Constants;

/// <summary>
/// Predefined list of instructors available when creating or editing course batches.
/// </summary>
public static class PredefinedInstructors
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "Dr. A. Rao",
        "Dr. S. Kumar",
        "Prof. Meera Nair",
        "Dr. R. Iyer",
        "Prof. Vikram Deshmukh",
        "Dr. Priya Menon",
        "Prof. Anil Kapoor",
        "Dr. Kavita Sharma",
        "Prof. Rajesh Verma",
        "Dr. Neha Kulkarni"
    };

    public static bool IsValid(string? instructorName) =>
        !string.IsNullOrWhiteSpace(instructorName)
        && All.Contains(instructorName.Trim(), StringComparer.OrdinalIgnoreCase);

    public static string? Normalize(string? instructorName) =>
        string.IsNullOrWhiteSpace(instructorName)
            ? null
            : All.FirstOrDefault(i => i.Equals(instructorName.Trim(), StringComparison.OrdinalIgnoreCase));
}
