using LinguaCore.Application.DTOs.Response;

namespace LinguaCore.Application.Interfaces.Services;

public interface IDashboardService
{
    Task<ApiResponse<GroupSummaryRichResponse>> GetGroupSummaryRichAsync(Guid? branchId);

    Task<ApiResponse<PaymentSummaryRichResponse>> GetPaymentSummaryRichAsync(
        Guid? branchId, DateTime? fromDate, DateTime? toDate, Guid? instructorId, int page, int pageSize);

    Task<ApiResponse<InstructorSummaryRichResponse>> GetInstructorSummaryRichAsync(
        Guid? branchId, DateTime? fromDate, DateTime? toDate, Guid? instructorId, int page, int pageSize);

    Task<ApiResponse<ExamSummaryRichResponse>> GetExamSummaryRichAsync(
        Guid? branchId, DateTime? fromDate, DateTime? toDate, Guid? instructorId, int page, int pageSize);

    Task<ApiResponse<WaitingSummaryRichResponse>> GetWaitingSummaryRichAsync(Guid? branchId);
    Task<ApiResponse<FinancialSummaryResponse>> GetFinancialSummaryAsync(Guid? branchId, DateTime from, DateTime to);
    Task<ApiResponse<StudentSummaryResponse>> GetStudentSummaryAsync(Guid? branchId, DateTime? fromDate, DateTime? toDate);

    Task<ApiResponse<GroupSummaryResponse>> GetGroupSummaryAsync(Guid? branchId);
    Task<ApiResponse<CashDrawerResponse>> GetCashDrawerAsync(
        Guid? branchId, DateTime? from = null, DateTime? to = null, decimal? countedCash = null);
}
