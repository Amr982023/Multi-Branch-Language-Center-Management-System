namespace LinguaCore.Application.DTOs.Response;

/// <summary>
/// The result of one card scan at a session.
///
/// A student who owes nothing is marked present on the spot (Marked = true).
/// A student who owes money is NOT marked: the scan reports what he owes and the
/// secretary registers him by hand if she decides to.
/// </summary>
public record QrAttendanceResponse(
    bool Marked,
    Guid StudentId,
    string StudentName,
    decimal Balance,          // total outstanding, 0 when he is clean
    decimal OverdueBalance,   // the part that is already late
    string? Message);
