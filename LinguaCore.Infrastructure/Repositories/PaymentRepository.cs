using Microsoft.EntityFrameworkCore;
using LinguaCore.Domain.Common;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces.Repositories;
using LinguaCore.Infrastructure.Data;
using LinguaCore.Application.DTOs.Response;

namespace LinguaCore.Infrastructure.Repositories;

public class PaymentRepository : GenericRepository<Payment>, IPaymentRepository
{
    public PaymentRepository(AppDbContext context) : base(context) { }

    // ?? Existing methods (unchanged) ????????????????????????????????????????

    public async Task<IEnumerable<Payment>> GetByEnrollmentAsync(Guid enrollmentId)
        => await _dbSet
            .AsNoTracking()
            .Include(p => p.PaymentMethod)
            .Include(p => p.RecordedByUser).ThenInclude(u => u.Person)
            .Where(p => p.EnrollmentId == enrollmentId)
            .OrderBy(p => p.PaymentDate)
            .ToListAsync();

    public async Task<IEnumerable<Payment>> GetByGroupAsync(Guid groupId)
        => await _dbSet
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.Enrollment).ThenInclude(e => e.Student).ThenInclude(s => s.Person)
            .Include(p => p.PaymentMethod)
            .Where(p => p.Enrollment.GroupId == groupId)
            .OrderByDescending(p => p.PaymentDate)
            .ToListAsync();

    public async Task<IEnumerable<Payment>> GetByPeriodAsync(DateTime from, DateTime to)
        => await _dbSet
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.Enrollment).ThenInclude(e => e.Student).ThenInclude(s => s.Person)
            .Include(p => p.Enrollment).ThenInclude(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Language)
            .Include(p => p.Enrollment).ThenInclude(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Level)
            .Include(p => p.PaymentMethod)
            .Include(p => p.PeriodLabel)
            .Where(p => p.PaymentDate >= from.ToUniversalTime() && p.PaymentDate <= to.ToUniversalTime())
            .ToListAsync();

    public async Task<decimal> GetTotalCollectedAsync(Guid branchId, DateTime from, DateTime to)
        => await _dbSet
            .Where(p => p.Enrollment.Group.BranchId == branchId
                     && p.PaymentDate >= from.ToUniversalTime() && p.PaymentDate <= to.ToUniversalTime())
            .SumAsync(p => p.AmountPaid);

    // ?? New: offset-paginated, fully server-side filtered query ????????????
    //
    // Every filter is a native predicate translated straight into SQL —
    // nothing is pulled into memory before filtering. TotalCount is computed
    // via CountAsync() on the filtered (but unpaged) query, same as the
    // standard Page/PageSize/TotalCount convention.
    public async Task<PagedResults<Payment>> GetByPeriodPagedAsync(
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
        string? status)
    {
        var query = _dbSet.AsNoTracking().Where(p =>
            p.Enrollment.Group.BranchId == branchId &&
            p.PaymentDate >= from.ToUniversalTime() &&
            p.PaymentDate <= to.ToUniversalTime());

        query = ApplyFilters(query, search, languageId, levelId, paymentMethodId, groupId, periodLabelId, status);

        var totalCount = await query.CountAsync();

        var items = await query
            .AsSplitQuery()
            .Include(p => p.Enrollment).ThenInclude(e => e.Student).ThenInclude(s => s.Person)
            .Include(p => p.Enrollment).ThenInclude(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Language)
            .Include(p => p.Enrollment).ThenInclude(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Level)
            .Include(p => p.PaymentMethod)
            .Include(p => p.PeriodLabel)
            .OrderByDescending(p => p.PaymentDate)
            .ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResults<Payment>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
        };
    }

    // Aggregates only - nothing is materialised. Same branch + date predicate as the
    // paged query, so the numbers always agree with the list.
    public async Task<(int TotalCount, int CollectedCount, decimal CollectedTotal)> GetPeriodTotalsAsync(
        Guid branchId, DateTime from, DateTime to,
        Guid? languageId = null, Guid? levelId = null,
        Guid? groupId = null, Guid? periodLabelId = null)
    {
        var fromUtc = from.ToUniversalTime();
        var toUtc = to.ToUniversalTime();

        var all = _dbSet.AsNoTracking().Where(p =>
            p.Enrollment.Group.BranchId == branchId &&
            p.PaymentDate >= fromUtc &&
            p.PaymentDate <= toUtc);

        // Same filters the paged list applies, so the stat cards and tab counts
        // shrink together with the list instead of staying month-wide.
        all = ApplyFilters(all, null, languageId, levelId, null, groupId, periodLabelId, null);

        // Collected means money actually received, not billed: a payment of 400 against
        // a 1000 invoice adds 400. It used to sum only rows that were fully paid, so a
        // partial payment added nothing and this card read 0 while the debt list on the
        // same screen read 600 for the same student.
        var fullyPaid = all.Where(p => p.AmountPaid >= p.AmountDue);

        var totalCount = await all.CountAsync();
        // The count keeps its old meaning — rows that are fully paid — because it labels
        // the "Fully Collected" tab, which is a filter over the list, not a total.
        var collectedCount = await fullyPaid.CountAsync();
        var collectedTotal = await all.SumAsync(p => p.AmountPaid);

        return (totalCount, collectedCount, collectedTotal);
    }

        // ?? PERFORMANCE OPTIMIZATION: Batch query for dashboard ??????????????????
        // Fetches payments for multiple date ranges in a single query instead of
        // separate queries. This prevents the N+1 query problem in loops.
        public async Task<Dictionary<string, List<Payment>>> GetPaymentsByMultipleRangeAsync(
            List<(DateTime from, DateTime to, string key)> ranges,
            Guid? branchId = null,
            Guid? instructorId = null)
        {
            // Build a query that returns all matching payments from all date ranges
            // using proper EF Core OR logic instead of Func predicates
            var query = _dbSet.AsNoTracking();

            // Start with first range, then OR with remaining ranges
            if (ranges.Count > 0)
            {
                var firstRange = ranges[0];
                var dateMin = ranges.Select(r => r.from.ToUniversalTime()).Min();
                var dateMax = ranges.Select(r => r.to.ToUniversalTime()).Max();

                // Simple optimization: get all payments in the outer date range, then filter in memory
                query = query.Where(p => p.PaymentDate >= dateMin && p.PaymentDate <= dateMax);
            }

            var allPayments = await query
                .Include(p => p.Enrollment).ThenInclude(e => e.Student).ThenInclude(s => s.Person)
                .Include(p => p.Enrollment).ThenInclude(e => e.Group)
                .Include(p => p.PaymentMethod)
                .ToListAsync();

            // Apply scope (branch/instructor) filtering in memory and group by range
            var result = new Dictionary<string, List<Payment>>();
            foreach (var (from, to, key) in ranges)
            {
                var rangePayments = allPayments
                    .Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
                    .ToList();

                if (branchId.HasValue)
                    rangePayments = rangePayments
                        .Where(p => p.Enrollment.Group.BranchId == branchId.Value)
                        .ToList();

                if (instructorId.HasValue)
                    rangePayments = rangePayments
                        .Where(p => p.Enrollment.Group.InstructorId == instructorId.Value)
                        .ToList();

                result[key] = rangePayments;
            }

            return result;
        }

        private static IQueryable<Payment> ApplyFilters(
            IQueryable<Payment> query,
            string? search,
            Guid? languageId,
            Guid? levelId,
            Guid? paymentMethodId,
            Guid? groupId,
            Guid? periodLabelId,
            string? status)
        {
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(p =>
                    EF.Functions.ILike(p.Enrollment.Student.Person.FirstName, $"%{term}%") ||
                    EF.Functions.ILike(p.Enrollment.Student.Person.LastName, $"%{term}%") ||
                    EF.Functions.ILike(p.Enrollment.Group.Name, $"%{term}%"));
            }
            if (languageId.HasValue)
                query = query.Where(p => p.Enrollment.Group.LanguageLevel.LanguageId == languageId.Value);
            if (levelId.HasValue)
                query = query.Where(p => p.Enrollment.Group.LanguageLevel.LevelId == levelId.Value);
            if (paymentMethodId.HasValue)
                query = query.Where(p => p.PaymentMethodId == paymentMethodId.Value);
            if (groupId.HasValue)
                query = query.Where(p => p.Enrollment.GroupId == groupId.Value);
            if (periodLabelId.HasValue)
                query = query.Where(p => p.PeriodLabelId == periodLabelId.Value);
            if (string.Equals(status, "paid", StringComparison.OrdinalIgnoreCase))
                query = query.Where(p => p.AmountPaid >= p.AmountDue);
            else if (string.Equals(status, "unpaid", StringComparison.OrdinalIgnoreCase))
                query = query.Where(p => p.AmountPaid < p.AmountDue);

            return query;
    }
}