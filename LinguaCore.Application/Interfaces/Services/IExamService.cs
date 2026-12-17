using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Response;

namespace LinguaCore.Application.Interfaces.Services;

public interface IExamService
{
    Task<ApiResponse<ExamResponse>> CreateAsync(CreateExamRequest req, Guid userId, Guid? branchId = null);
    Task<ApiResponse<ExamResponse>> UpdateAsync(UpdateExamRequest req, Guid? branchId = null);
    Task<ApiResponse<IEnumerable<ExamResponse>>> GetByGroupAsync(Guid groupId);
    Task<ApiResponse<IEnumerable<RankingResponse>>> GetRankingByExamAsync(Guid examId);
    Task<ApiResponse<ExamResultResponse>> AddResultAsync(AddExamResultRequest req, Guid userId, Guid? branchId = null);

    /// <summary>Fix a mark that was entered wrong. Recomputes the result and keeps the reason.</summary>
    Task<ApiResponse<ExamResultResponse>> CorrectResultAsync(CorrectExamResultRequest req, Guid userId, Guid? branchId = null);

    /// <summary>Remove a mark. The row is kept and hidden, so the history stays readable.</summary>
    Task<ApiResponse<bool>> VoidResultAsync(Guid examResultId, string? reason, Guid userId, Guid? branchId = null);

    Task<ApiResponse<IEnumerable<ExamResultResponse>>> GetResultsByExamAsync(Guid examId);
    Task<ApiResponse<IEnumerable<ExamResultResponse>>> GetResultsByStudentAsync(Guid studentId);
    Task<ApiResponse<IEnumerable<RankingResponse>>> GetRankingByGroupAsync(Guid groupId);
    Task<ApiResponse<CertificateResponse>> IssueCertificateAsync(Guid examResultId, Guid? branchId = null);

    // ?? NEW: branch-wide paginated exam list (service layer owns the FilterRequest DTO) ??
    Task<ApiResponse<PagedResponse<ExamResponse>>> GetByBranchAsync(Guid branchId, ExamFilterRequest filter);

    // ?? NEW: lightweight dropdown-source list for the ranking filter UI ??
    Task<ApiResponse<IEnumerable<ExamOptionResponse>>> GetExamOptionsAsync(
        Guid branchId, Guid? groupId, Guid? languageId, Guid? levelId);

    // ?? NEW: branch-wide aggregated + paginated ranking ??
    Task<ApiResponse<PagedResponse<RankingAggregateResponse>>> GetRankingByBranchAsync(
        Guid branchId, RankingFilterRequest filter);
}
