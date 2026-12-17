namespace LinguaCore.Application.DTOs.Response;

// ── Step 4: Updated to use PeriodLabel entity ─────────────────────────────────

public record PaymentResponse(
    Guid Id,
    Guid EnrollmentId,
    Guid StudentId,
    string StudentName,
    string GroupName,
    string PaymentStrategy,
    string PaymentMethod,
    decimal AmountDue,
    decimal AmountPaid,
    DateTime PaymentDate,
    DateTime DueDate,
    Guid? PeriodLabelId,
    string PeriodLabelName,
    string? Notes,
    DateTime CreatedAt,
    DateTime ModifiedAt,
    string LanguageName,   // ← ADD
    string LevelCode);     // ← ADD

public record RefundPreviewResponse(
    Guid EnrollmentId,
    Guid PaymentId,
    string PeriodLabel,
    decimal AmountPaid,
    int SessionsInPeriod,
    int AttendedSessions,
    int RemainingSessions,
    decimal CalculatedRefundAmount,
    bool CanRefund);

public record RefundResponse(
    Guid Id,
    Guid StudentId,
    string StudentName,
    int SessionsAttended,
    int SessionsTotal,
    decimal AmountPaid,
    decimal CalculatedRefundAmount,
    decimal ActualRefundAmount,
    string? AdjustmentReason,
    DateTime RefundDate,
    string PaymentMethod);

public record PaymentDebtResponse(
    Guid EnrollmentId,
    Guid StudentId,
    string StudentName,
    Guid GroupId,
    string GroupName,
    string PaymentStrategy,
    string LanguageName,
    string LevelCode,
    Guid PeriodLabelId,
    string PeriodLabelName,
    decimal EffectiveFee,
    decimal AmountPaid,
    decimal Balance,
    DateTime? FirstSessionDate,
    int DaysSinceFirstSession,
    bool IsOverdue,
    DateTime? DueDate);

/// <summary>Result of a manual commission correction.</summary>
public record CommissionAdjustmentResponse(
    Guid PaymentId,
    Guid AdjustmentId,
    decimal GrossAmount,
    decimal CommissionAmount,
    string Reason,
    DateTime RecognizedAt);
// Month-level totals that drive the Payments page stat cards and tab counts.
// Computed server-side so the page never needs the full unpaginated lists.
public record PaymentPeriodSummaryResponse(
    int AllCount,
    int CollectedCount,
    decimal CollectedTotal,
    int RefundCount,
    decimal RefundTotal);

// Totals over the FULL (unfiltered) debt set for the requested window.
public record DebtSummaryResponse(
    int OutstandingCount,
    decimal OutstandingTotal,
    int OverdueCount,
    decimal OverdueTotal);

// Paged debts + the unfiltered summary, so stat cards stay correct on every page.
public class PagedDebtResults : LinguaCore.Domain.Common.PagedResults<PaymentDebtResponse>
{
    public DebtSummaryResponse Summary { get; set; } = new(0, 0m, 0, 0m);
}

public record CommissionLedgerResponse(
    Guid Id,
    string InstructorName,
    string GroupName,
    string PaymentStrategy,
    decimal CommissionPct,
    decimal GrossPayment,
    decimal CommissionAmount,
    decimal CentreAmount,
    string PeriodLabelName,
    bool IsAdjustment,
    string PeriodLabel,
    DateTime CreatedAt);

// MonthlyClosingResponse REMOVED (Step 4) — replaced by GenericClosingResponse in ClosingResponses.cs
