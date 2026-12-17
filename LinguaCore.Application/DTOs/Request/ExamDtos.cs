namespace LinguaCore.Application.DTOs.Request;

public record CreateExamRequest(
    Guid GroupId, bool IsFinalExam, string Title,
    decimal TotalMarks, decimal? PassPercentage,
    DateTime ExamDate, int DurationMins, bool IsCustom);

public record AddExamResultRequest(
    Guid ExamId, Guid StudentId,
    decimal MarksObtained, bool IsRetake, string? RetakeReason);

/// <summary>Correct a mark that was typed wrong. The reason is kept on the result.</summary>
public record CorrectExamResultRequest(Guid Id, decimal MarksObtained, string Reason);

public record UpdateExamRequest(
    Guid Id, Guid GroupId, bool IsFinalExam, string Title,
    decimal TotalMarks, decimal PassPercentage,
    DateTime ExamDate, int DurationMins);
