namespace LinguaCore.Application.DTOs.Response;

public record SessionResponse(
    Guid Id, Guid GroupId, string GroupName,
    Guid InstructorId, string InstructorName,
    Guid? HallId, string? HallName, Guid? ZoomAccountId, string? ZoomAccountName,
    int SessionNumber,
    Guid PeriodLabelId,      // ? ADD
    string PeriodLabel,
    DateTime ScheduledDate, DateTime? ActualDate,
    string? Topic, string Status, string? CancelledReason,
    DateTime CreatedAt, DateTime ModifiedAt);

public record AttendanceResponse(
    Guid Id, Guid SessionId, Guid StudentId,
    string StudentName, string Status, string Method,
    DateTime RecordedAt, bool Reverted, string? RevertReason,
    // What this student was billed for the session's period and what was actually
    // received. A student owes when PeriodDue > PeriodPaid. Both are 0 when the
    // session has no period, so the screen shows nothing rather than everyone.
    decimal PeriodDue = 0m, decimal PeriodPaid = 0m,
    // When the period's money is due, before any grace: the invoice's own due date when
    // one exists, otherwise the later of the period's first session and the enrolment.
    DateTime? PeriodDueDate = null,
    // That date plus payment.overdue_days: the moment the debts list calls it overdue.
    DateTime? PeriodLateAfter = null);
