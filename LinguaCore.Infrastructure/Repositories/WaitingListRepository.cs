using Microsoft.EntityFrameworkCore;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces.Repositories;
using LinguaCore.Infrastructure.Data;

namespace LinguaCore.Infrastructure.Repositories;

public class WaitingListRepository : GenericRepository<WaitingList>, IWaitingListRepository
{
    public WaitingListRepository(AppDbContext context) : base(context) { }

    public async Task<IEnumerable<WaitingList>> GetByBranchAsync(Guid branchId)
    => await _dbSet
        .Include(w => w.Language)
        .Include(w => w.Level)
        .Include(w => w.AssignedToUser).ThenInclude(u => u!.Person)
        .Where(w => w.BranchId == branchId)
        .OrderBy(w => w.RegisteredAt)
        .ToListAsync();

    public async Task<(IEnumerable<WaitingList> Items, int TotalCount)> GetByBranchAsync(
        Guid branchId,
        int page,
        int pageSize,
        string? status = null,
        Guid? languageId = null,
        bool? hasReservationFee = null)
    {
        // Filter first (no Includes) so COUNT(*) runs against the bare filtered set.
        var query = ApplyFilters(
            _dbSet.Where(w => w.BranchId == branchId),
            status, languageId, hasReservationFee);

        var total = await query.CountAsync();
        var items = await query
            .Include(w => w.Language)
            .Include(w => w.Level)
            .Include(w => w.AssignedToUser).ThenInclude(u => u!.Person)
            .OrderBy(w => w.RegisteredAt)
            .ThenBy(w => w.Id)   // tiebreaker: stable paging for equal RegisteredAt
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, total);
    }

    public async Task<IEnumerable<WaitingList>> GetByLanguageAndLevelAsync(Guid languageId, Guid levelId)
        => await _dbSet
            .Include(w => w.Language)
            .Include(w => w.Level)
            .Where(w => w.LanguageId == languageId && w.LevelId == levelId && w.Status == "WAITING")
            .ToListAsync();

    public async Task<(IEnumerable<WaitingList> Items, int TotalCount)> GetExceedingWaitDaysAsync(
     int thresholdDays,
     int page,
     int pageSize,
     string? status = null,
     Guid? languageId = null,
     bool? hasReservationFee = null)
    {
        var thresholdDate = DateTime.UtcNow.AddDays(-thresholdDays);

        // Filter first (no Includes) so COUNT(*) runs against the bare filtered set.
        var query = ApplyFilters(
            _dbSet.Where(w => w.RegisteredAt <= thresholdDate),
            status, languageId, hasReservationFee);

        var total = await query.CountAsync();

        var items = await query
            .Include(w => w.Language)
            .Include(w => w.Level)
            .Include(w => w.AssignedToUser).ThenInclude(u => u!.Person)
            .OrderBy(w => w.RegisteredAt)
            .ThenBy(w => w.Id)   // tiebreaker: stable paging for equal RegisteredAt
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, total);
    }

    private static IQueryable<WaitingList> ApplyFilters(
        IQueryable<WaitingList> query,
        string? status,
        Guid? languageId,
        bool? hasReservationFee)
    {
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(w => w.Status == status.ToUpper());

        if (languageId.HasValue)
            query = query.Where(w => w.LanguageId == languageId.Value);

        if (hasReservationFee.HasValue)
            query = hasReservationFee.Value
                ? query.Where(w => w.ReservationFee != null && w.ReservationFee > 0)
                : query.Where(w => w.ReservationFee == null || w.ReservationFee == 0);

        return query;
    }
}
