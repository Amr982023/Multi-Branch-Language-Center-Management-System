using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LinguaCore.Domain.Common;
using LinguaCore.Domain.Entities;

namespace LinguaCore.Domain.Interfaces.Repositories
{
    public interface IRefundRepository : IGenericRepository<RefundRecord>
    {
        Task<IEnumerable<RefundRecord>> GetByBranchAsync(Guid branchId);

        // Offset-paginated, fully server-side filtered refunds for a branch.
        Task<PagedResults<RefundRecord>> GetByBranchPagedAsync(
            Guid branchId,
            DateTime? from,
            DateTime? to,
            int page,
            int pageSize,
            string? search,
            Guid? languageId,
            Guid? levelId,
            Guid? groupId,
            Guid? periodLabelId);

        // (refund count, sum of ActualRefundAmount) for the branch + window.
        // Takes the same optional filters as the paged list so the Payments page
        // stat cards describe exactly the rows the list is showing.
        Task<(int Count, decimal TotalRefunded)> GetPeriodTotalsAsync(
            Guid branchId, DateTime? from, DateTime? to,
            Guid? languageId = null, Guid? levelId = null,
            Guid? groupId = null, Guid? periodLabelId = null);
    }
}
