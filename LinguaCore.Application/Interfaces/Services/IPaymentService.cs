using LinguaCore.Application.DTOs.Request.Filters;
using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Response;
using LinguaCore.Domain.Common;

public interface IPaymentService
{
    Task<ApiResponse<IEnumerable<PaymentDebtResponse>>> GetDebtsByBranchAsync(
        Guid branchId, DateTime? from = null, DateTime? to = null);
    Task<ApiResponse<PaymentResponse>> SettleBalanceAsync(SettleOutstandingBalanceRequest req);
    Task<ApiResponse<PaymentResponse>> CreateAsync(CreatePaymentRequest req, Guid recordedBy);
    Task<ApiResponse<IEnumerable<PaymentResponse>>> GetByEnrollmentAsync(Guid enrollmentId);
    Task<ApiResponse<IEnumerable<PaymentResponse>>> GetByGroupAsync(Guid groupId);
    Task<ApiResponse<IEnumerable<PaymentResponse>>> GetByPeriodAsync(Guid branchId, DateTime from, DateTime to);
    Task<ApiResponse<IEnumerable<CommissionLedgerResponse>>> GetCommissionByInstructorAsync(Guid instructorId, DateTime? from, DateTime? to);
    Task<ApiResponse<PagedResults<PaymentResponse>>> GetByPeriodPagedAsync(PaymentFilterRequest req);

    // New: Payments page - month totals, paged debts, paged refunds
    Task<ApiResponse<PaymentPeriodSummaryResponse>> GetPeriodSummaryAsync(
        Guid branchId, DateTime from, DateTime to,
        Guid? languageId = null, Guid? levelId = null,
        Guid? groupId = null, Guid? periodLabelId = null);
    Task<ApiResponse<PagedDebtResults>> GetDebtsPagedAsync(PaymentDebtFilterRequest req);
    Task<ApiResponse<PagedResults<RefundListResponse>>> GetRefundsPagedAsync(RefundFilterRequest req);

    // New: offset-paginated instructor commission history
    Task<ApiResponse<PagedResults<CommissionLedgerResponse>>> GetCommissionByInstructorPagedAsync(
        CommissionLedgerFilterRequest req);
}