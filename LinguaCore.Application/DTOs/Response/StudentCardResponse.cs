namespace LinguaCore.Application.DTOs.Response;

/// <summary>
/// Everything a printed student card carries. One row per student in the group:
/// the QR payload is Student.QrCode, the same value the scanner reads.
/// </summary>
public record StudentCardResponse(
    Guid StudentId,
    string StudentName,
    string GroupName,
    string LanguageName,
    string LevelCode,
    string? Phone,
    string QrCode,
    string BranchName,
    string? BranchAddress);
