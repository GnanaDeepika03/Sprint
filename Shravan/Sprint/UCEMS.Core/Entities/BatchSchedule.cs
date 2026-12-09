using System.ComponentModel.DataAnnotations;
using UCEMS.Core.Constants;

namespace UCEMS.Core.Entities;

public class BatchSchedule
{
    [Key]
    public int ScheduleId { get; set; }

    public int BatchId { get; set; }
    public CourseBatch Batch { get; set; } = null!;

    [Range(0, 6)]
    public int DayOfWeek { get; set; } // 0 = Sunday ... 6 = Saturday
    public TimeSpan StartTime { get; set; }
    public TimeSpan EndTime { get; set; }

    [MaxLength(50)]
    [RegularExpression(ValidationPatterns.RoomNumberPattern, ErrorMessage = ValidationPatterns.RoomNumberError)]
    public string? RoomNumber { get; set; }
}