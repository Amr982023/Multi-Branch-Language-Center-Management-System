namespace LinguaCore.Application.DTOs.Response;

/// <summary>One attendance record as the student profile shows it.</summary>
public record StudentAttendanceRow(
    Guid AttendanceId,
    Guid SessionId,
    DateTime SessionDate,
    int SessionNumber,
    string PeriodLabel,
    Guid GroupId,
    string GroupName,
    string LanguageName,
    string LevelCode,
    string Status,      // PRESENT | ABSENT
    string Method,      // MANUAL | QR_SCAN
    DateTime RecordedAt);

/// <summary>
/// Counts over the same records, two states only: present, and everything else.
/// A row stored as EXCUSED before the app went two-state counts as absent here; the
/// stored value is left untouched.
/// </summary>
public record StudentAttendanceSummary(
    int Present,
    int Absent,
    int Total);

/// <summary>
/// A student's attendance history. Reverted records are left out: a reverted mark
/// says the student was not counted, so it must not appear as attended or absent.
/// A session nobody marked has no record at all, so it is not counted here either.
/// </summary>
public record StudentAttendanceResponse(
    StudentAttendanceSummary Summary,
    IEnumerable<StudentAttendanceRow> Rows);
