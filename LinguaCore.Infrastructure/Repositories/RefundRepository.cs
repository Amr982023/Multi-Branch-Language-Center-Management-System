using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LinguaCore.Domain.Common;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces.Repositories;
using LinguaCore.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Infrastructure.Repositories
{
    // LinguaCore.Infrastructure.Repositories/RefundRepository.cs
    public class RefundRepository : GenericRepository<RefundRecord>, IRefundRepository
    {
        public RefundRepository(AppDbContext context) : base(context) { }

        public async Task<IEnumerable<RefundRecord>> GetByBranchAsync(Guid branchId)
            => await _dbSet
                .AsNoTracking()
                .AsSplitQuery()
                .Include(r => r.Student).ThenInclude(s => s.Person)
                .Include(r => r.Payment)
                    .ThenInclude(p => p.Enrollment)
                        .ThenInclude(e => e.Group)
                            .ThenInclude(g => g.LanguageLevel)
                                .ThenInclude(ll => ll.Language)
                .Include(r => r.Payment)
                    .ThenInclude(p => p.Enrollment)
                        .ThenInclude(e => e.Group)
                            .ThenInclude(g => g.LanguageLevel)
                                .ThenInclude(ll => ll.Level)
                .Include(r => r.PaymentMethod)
                .Where(r => r.Payment.Enrollment.Group.BranchId == branchId)
                .OrderByDescending(r => r.RefundDate)
                .ToListAsync();

        // Branch + date window, shared by the list query and the totals query.
        private IQueryable<RefundRecord> BranchWindow(Guid branchId, DateTime? from, DateTime? to)
        {
            var query = _dbSet.AsNoTracking()
                .Where(r => r.Payment.Enrollment.Group.BranchId == branchId);

            if (from.HasValue)
            {
                var f = from.Value;
                query = query.Where(r => r.RefundDate >= f);
            }
            if (to.HasValue)
            {
                var t = to.Value;
                query = query.Where(r => r.RefundDate <= t);
            }
            return query;
        }

        public async Task<PagedResults<RefundRecord>> GetByBranchPagedAsync(
            Guid branchId,
            DateTime? from,
            DateTime? to,
            int page,
            int pageSize,
            string? search,
            Guid? languageId,
            Guid? levelId,
            Guid? groupId,
            Guid? periodLabelId)
        {
            var query = ApplyFilters(BranchWindow(branchId, from, to),
                search, languageId, levelId, groupId, periodLabelId);

            var totalCount = await query.CountAsync();

            var items = await query
                .AsSplitQuery()
                .Include(r => r.Student).ThenInclude(s => s.Person)
                .Include(r => r.Payment)
                    .ThenInclude(p => p.Enrollment)
                        .ThenInclude(e => e.Group)
                            .ThenInclude(g => g.LanguageLevel)
                                .ThenInclude(ll => ll.Language)
                .Include(r => r.Payment)
                    .ThenInclude(p => p.Enrollment)
                        .ThenInclude(e => e.Group)
                            .ThenInclude(g => g.LanguageLevel)
                                .ThenInclude(ll => ll.Level)
                .Include(r => r.PaymentMethod)
                .OrderByDescending(r => r.RefundDate)
                .ThenByDescending(r => r.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return new PagedResults<RefundRecord>
            {
                Items = items,
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
            };
        }

        // Every filter the paged list supports, in one place, so the list and the
        // totals can never drift apart.
        private static IQueryable<RefundRecord> ApplyFilters(
            IQueryable<RefundRecord> query,
            string? search,
            Guid? languageId,
            Guid? levelId,
            Guid? groupId,
            Guid? periodLabelId)
        {
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = $"%{search.Trim()}%";
                query = query.Where(r =>
                    EF.Functions.ILike(r.Student.Person.FirstName, term) ||
                    EF.Functions.ILike(r.Student.Person.LastName, term) ||
                    EF.Functions.ILike(r.Payment.Enrollment.Group.Name, term));
            }
            if (languageId.HasValue)
                query = query.Where(r => r.Payment.Enrollment.Group.LanguageLevel.LanguageId == languageId.Value);
            if (levelId.HasValue)
                query = query.Where(r => r.Payment.Enrollment.Group.LanguageLevel.LevelId == levelId.Value);
            if (groupId.HasValue)
                query = query.Where(r => r.Payment.Enrollment.GroupId == groupId.Value);
            if (periodLabelId.HasValue)
                query = query.Where(r => r.Payment.PeriodLabelId == periodLabelId.Value);

            return query;
        }

        public async Task<(int Count, decimal TotalRefunded)> GetPeriodTotalsAsync(
            Guid branchId, DateTime? from, DateTime? to,
            Guid? languageId = null, Guid? levelId = null,
            Guid? groupId = null, Guid? periodLabelId = null)
        {
            var query = ApplyFilters(BranchWindow(branchId, from, to),
                null, languageId, levelId, groupId, periodLabelId);
            var count = await query.CountAsync();
            var total = await query.SumAsync(r => r.ActualRefundAmount);
            return (count, total);
        }
    }
}
