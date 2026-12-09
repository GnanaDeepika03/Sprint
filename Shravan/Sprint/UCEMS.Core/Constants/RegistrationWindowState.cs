using UCEMS.Core.Entities;

namespace UCEMS.Core.Constants;

/// <summary>
/// Allowed admin-managed enrollment status values for an academic term.
/// </summary>
public static class TermEnrollmentStatus
{
    public const string Upcoming = "Upcoming";
    public const string Open = "Open";
    public const string Closed = "Closed";

    public static readonly IReadOnlyList<string> All = new[] { Upcoming, Open, Closed };

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status)
        && All.Contains(status.Trim(), StringComparer.OrdinalIgnoreCase);

    public static string? Normalize(string? status) =>
        string.IsNullOrWhiteSpace(status)
            ? null
            : All.FirstOrDefault(s => s.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Registration status of an academic term relative to its configured enrollment status and UTC clock.
/// </summary>
public enum RegistrationWindowState
{
    Inactive,
    Upcoming,
    Open,
    Closed
}

/// <summary>
/// Single source of truth for calculating academic term and course batch enrollment status
/// consistently across admin and student interfaces as well as backend eligibility checks.
/// </summary>
public static class EnrollmentWindowHelper
{
    public static RegistrationWindowState GetTermState(AcademicTerm? term, DateTime? utcNow = null)
    {
        if (term is null || !term.IsActive)
            return RegistrationWindowState.Inactive;

        var now = utcNow ?? DateTime.UtcNow;
        var startUtc = EnsureUtc(term.RegistrationStartDate);
        var endUtc = EnsureUtc(term.RegistrationEndDate);

        if (!string.IsNullOrWhiteSpace(term.EnrollmentStatus))
        {
            if (term.EnrollmentStatus.Equals(TermEnrollmentStatus.Closed, StringComparison.OrdinalIgnoreCase))
                return RegistrationWindowState.Closed;

            if (term.EnrollmentStatus.Equals(TermEnrollmentStatus.Open, StringComparison.OrdinalIgnoreCase))
                return RegistrationWindowState.Open;

            if (term.EnrollmentStatus.Equals(TermEnrollmentStatus.Upcoming, StringComparison.OrdinalIgnoreCase))
            {
                // Automatically advance an Upcoming term once its registration start date arrives.
                if (now >= startUtc && now <= endUtc)
                    return RegistrationWindowState.Open;

                if (now > endUtc)
                    return RegistrationWindowState.Closed;

                return RegistrationWindowState.Upcoming;
            }
        }

        if (now < startUtc)
            return RegistrationWindowState.Upcoming;

        if (now > endUtc)
            return RegistrationWindowState.Closed;

        return RegistrationWindowState.Open;
    }

    public static bool IsTermRegistrationOpen(AcademicTerm? term, DateTime? utcNow = null) =>
        GetTermState(term, utcNow) == RegistrationWindowState.Open;

    public static bool IsBatchRegistrationOpen(CourseBatch? batch, DateTime? utcNow = null) =>
        batch is not null
        && batch.Course is { IsActive: true }
        && IsTermRegistrationOpen(batch.Term, utcNow);

    public static string GetStatusLabel(RegistrationWindowState state) => state switch
    {
        RegistrationWindowState.Open => "Open",
        RegistrationWindowState.Upcoming => "Upcoming",
        RegistrationWindowState.Closed => "Closed",
        _ => "Inactive"
    };

    /// <summary>
    /// Converts a form date/time value to UTC using the browser's <c>Date.prototype.getTimezoneOffset()</c>
    /// (minutes to add to local time to obtain UTC; e.g., -330 for IST UTC+05:30, 0 for UTC).
    /// Values already marked as UTC or Local are respected without double conversion.
    /// </summary>
    public static DateTime NormalizeToUtc(DateTime value, int timezoneOffsetMinutes = 0)
    {
        if (value.Kind == DateTimeKind.Utc)
            return value;

        if (value.Kind == DateTimeKind.Local)
            return value.ToUniversalTime();

        var safeOffset = Math.Clamp(timezoneOffsetMinutes, -840, 840);
        return DateTime.SpecifyKind(value.AddMinutes(safeOffset), DateTimeKind.Utc);
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
}
