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
    // The invoice's own due date, when a payment row exists for the period. Null means
    // nothing has been billed yet, so there is no date to be late against.
    DateTime? PeriodDueDate = null);
