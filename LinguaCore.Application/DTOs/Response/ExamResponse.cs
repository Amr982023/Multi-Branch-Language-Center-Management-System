namespace LinguaCore.Application.DTOs.Response;

public record ExamResponse(
    Guid Id, Guid GroupId, string GroupName,
    string LanguageName, string LevelCode,
    bool IsFinalExam, string Title,
    decimal TotalMarks, decimal PassPercentage,
    DateTime ExamDate, int DurationMins, bool IsCustom,
    DateTime CreatedAt, DateTime ModifiedAt,
    int PassedCount, int FailedCount); // ? NEW, appended at the end

public record ExamResultResponse(
    Guid Id, Guid ExamId, string ExamTitle,
    Guid StudentId, string StudentName,
    decimal MarksObtained, decimal Percentage, bool Passed,
    int AttemptNumber, bool IsRetake,
    string? RetakeReason, DateTime RecordedAt,
    Guid? CertificateId = null, string? CertificateSerialNumber = null,
    DateTime? CorrectedAt = null, string? CorrectionReason = null);

/// <summary>
/// One row per student on a single exam. <see cref="BestPercent"/> is the best attempt
/// as a percentage of the paper, <see cref="Attempts"/> counts the rows behind it.
/// </summary>
public record RankingResponse(
    int Rank, Guid StudentId, string StudentName,
    decimal BestPercent, decimal AveragePercent, int Attempts, bool Passed);

/// <summary>
/// One row per student across the exams in scope: the average of that student's best
/// percentage on each exam, so a retake never counts as a second exam.
/// </summary>
public record RankingAggregateResponse(
    int Rank, Guid StudentId, string StudentName,
    decimal AveragePercent, decimal BestPercent, int ExamsCount, int Attempts, bool Passed
);

public record ExamOptionResponse(Guid Id, string Title, Guid GroupId, string GroupName);
