using Microsoft.EntityFrameworkCore;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces.Repositories;
using LinguaCore.Infrastructure.Data;

namespace LinguaCore.Infrastructure.Repositories;

public class InstructorRepository : GenericRepository<Instructor>, IInstructorRepository
{
    public InstructorRepository(AppDbContext context) : base(context) { }

    public async Task<(IEnumerable<Instructor> Items, int TotalCount)> GetByBranchAsync(
        Guid branchId, int page, int pageSize,
        string? search = null, Guid? languageId = null, bool? isActive = null)
    {
        // Filter first (no Includes) so COUNT(*) runs against the bare filtered set.
        var query = _dbSet.AsNoTracking().Where(i => i.BranchId == branchId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(i =>
                EF.Functions.ILike(i.Person.FirstName, $"%{term}%") ||
                EF.Functions.ILike(i.Person.LastName, $"%{term}%"));
        }
        if (languageId.HasValue)
            query = query.Where(i => i.InstructorLanguages.Any(il => il.LanguageId == languageId.Value));
        if (isActive.HasValue)
            query = query.Where(i => i.IsActive == isActive.Value);

        var total = await query.CountAsync();

        // Already a split query. Ordering was (FirstName, LastName) only, which is not
        // unique: with Skip/Take each split query re-evaluates the page and ties could
        // land on different rows, mismatching instructors and their languages.
        // Id makes the order total.
        var items = await query
            .AsSplitQuery()
            .Include(i => i.Person)
            .Include(i => i.InstructorLanguages).ThenInclude(il => il.Language)
            .OrderBy(i => i.Person.FirstName).ThenBy(i => i.Person.LastName).ThenBy(i => i.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, total);
    }

    // Tracked on purpose: InstructorService.UpdateAsync / ToggleActiveAsync modify and Update() it.
    public async Task<Instructor?> GetWithDetailsAsync(Guid id)
        => await _dbSet
            .AsSplitQuery()
            .Include(i => i.Person)
            .Include(i => i.Branch)
            .Include(i => i.InstructorLanguages).ThenInclude(il => il.Language)
            .Include(i => i.Groups).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Language)
            .Include(i => i.Groups).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Level)
            .FirstOrDefaultAsync(i => i.Id == id);

    public async Task<IEnumerable<Instructor>> GetByLanguageAsync(Guid languageId)
        => await _dbSet
            .AsNoTracking()
            .Include(i => i.Person)
            .Include(i => i.InstructorLanguages)
            .Where(i => i.InstructorLanguages.Any(il => il.LanguageId == languageId))
            .ToListAsync();

    // Read-only lookup: the caller only needs the Id (and, for the self check, the
    // PersonId). AsNoTracking so it never interferes with a tracked edit later in
    // the same request.
    public async Task<Instructor?> GetByPersonIdAsync(Guid personId)
        => await _dbSet
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.PersonId == personId);
}
