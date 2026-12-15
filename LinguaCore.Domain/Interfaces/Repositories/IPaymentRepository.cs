using LinguaCore.Domain.Common;
using LinguaCore.Domain.Entities;

namespace LinguaCore.Domain.Interfaces.Repositories;

public interface IPaymentRepository : IGenericRepository<Payment>
{
    // ?? Existing (kept — still used by GetByEnrollment/GetByGroup endpoints,
    // commission distribution logic, etc.) ?????????????????????????????????
    Task<IEnumerable<Payment>> GetByEnrollmentAsync(Guid enrollmentId);
    Task<IEnumerable<Payment>> GetByGroupAsync(Guid groupId);
    Task<IEnumerable<Payment>> GetByPeriodAsync(DateTime from, DateTime to);
    Task<decimal> GetTotalCollectedAsync(Guid branchId, DateTime from, DateTime to);

    // ?? New: offset-paginated, fully server-side filtered query ????????????
    // Plain parameters (not the DTO) — DTO unpacking happens at the service
    // layer, per the established pattern.
    Task<PagedResults<Payment>> GetByPeriodPagedAsync(
        Guid branchId,
        DateTime from,
        DateTime to,
        int page,
        int pageSize,
        string? search,
        Guid? languageId,
        Guid? levelId,
        Guid? paymentMethodId,
        Guid? groupId,
        Guid? periodLabelId,
        string? status);

    // New: cheap aggregate totals for the Payments page stat cards / tab counts.
    // Returns (all payments in window, fully-collected count, fully-collected paid sum).
    Task<(int TotalCount, int CollectedCount, decimal CollectedTotal)> GetPeriodTotalsAsync(
        Guid branchId, DateTime from, DateTime to);

    // ?? New: batch query for multiple date ranges (dashboard optimization) ??
    Task<Dictionary<string, List<Payment>>> GetPaymentsByMultipleRangeAsync(
        List<(DateTime from, DateTime to, string key)> ranges,
        Guid? branchId = null,
        Guid? instructorId = null);
}