namespace LinguaCore.Domain.Entities;

public class ExamResult : BaseEntity
{
    public Guid ExamId { get; set; }
    public Guid StudentId { get; set; }
    public Guid RecordedBy { get; set; }
    public decimal MarksObtained { get; set; }
    public bool Passed { get; set; }
    public int AttemptNumber { get; set; } = 1;
    public bool IsRetake { get; set; } = false;
    public string? RetakeReason { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;

    // Correction trail. A mark can be fixed in place, and the fix stays on the row
    // so the mark that was sent to a parent can always be traced back.
    public DateTime? CorrectedAt { get; set; }
    public Guid? CorrectedBy { get; set; }
    public string? CorrectionReason { get; set; }

    // Deleting a mark keeps the row and hides it. The attempt history stays
    // auditable, and a certificate that points at the row keeps its referent.
    public bool IsVoided { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }

    /// <summary>Score as a percentage of the exam total, rounded to two decimals.</summary>
    public static decimal PercentageOf(decimal marksObtained, decimal totalMarks)
        => totalMarks > 0
            ? decimal.Round(marksObtained / totalMarks * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

    public decimal Percentage(decimal totalMarks) => PercentageOf(MarksObtained, totalMarks);

    /// <summary>
    /// Pass is decided from the percentage, the same number the screen shows and the
    /// ranking uses, so a mark cannot look passed in one place and failed in another.
    /// </summary>
    public void ComputePassed(decimal totalMarks, decimal passPercentage)
        => Passed = totalMarks > 0 && Percentage(totalMarks) >= passPercentage;

    // Navigation
    public Exam Exam { get; set; } = null!;
    public Student Student { get; set; } = null!;
    public User RecordedByUser { get; set; } = null!;
    public Certificate? Certificate { get; set; }
}
