using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces.Repositories;
using LinguaCore.Infrastructure.Data;

namespace LinguaCore.Infrastructure.Repositories;

/// <summary>
/// Base generic repository for all entities.
/// 
/// PERFORMANCE OPTIMIZATION BEST PRACTICES:
/// 1. All repository subclasses should OVERRIDE GetByIdAsync() with explicit .Include() chains
///    to avoid N+1 queries when accessing navigation properties.
/// 2. Use AsNoTracking() for read-only queries to reduce memory and ChangeTracker overhead.
/// 3. Use AsSplitQuery() for queries with collection navigation properties to avoid cartesian explosions.
/// 4. Apply all .Include() BEFORE .Skip()/.Take() to paginate correctly.
/// 5. Use .Select() (projections) instead of entity materialization when possible to reduce network transfer.
/// 6. Apply WHERE filters early, BEFORE .Include() chains, then count before pagination.
/// 7. Add tiebreaker (Id) in .OrderBy() for deterministic pagination.
/// </summary>
public class GenericRepository<T> : IGenericRepository<T> where T : BaseEntity
{
    protected readonly AppDbContext _context;
    protected readonly DbSet<T> _dbSet;

    public GenericRepository(AppDbContext context)
    {
        _context = context;
        _dbSet   = context.Set<T>();
    }

    /// <summary>
    /// Gets entity by ID. NOTE: Subclasses should override this method with explicit
    /// .Include() chains to prevent N+1 queries when accessing navigation properties.
    /// </summary>
    public async Task<T?> GetByIdAsync(Guid id)
        => await _dbSet.FindAsync(id);

    // Read-only listing (every caller only maps / counts the result): safe to keep untracked.
    public async Task<IEnumerable<T>> GetAllAsync()
        => await _dbSet.AsNoTracking().ToListAsync();

    // FindAsync / FirstOrDefaultAsync are TRACKED on purpose: services load an entity with
    // them, change its properties and call SaveChangesAsync (often without Update()).
    // Making these untracked silently stops those edits from being saved.
    public async Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate)
        => await _dbSet.Where(predicate).ToListAsync();

    public async Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate)
        => await _dbSet.FirstOrDefaultAsync(predicate);

    public async Task AddAsync(T entity)
        => await _dbSet.AddAsync(entity);

    public async Task AddRangeAsync(IEnumerable<T> entities)
        => await _dbSet.AddRangeAsync(entities);

    public void Update(T entity)
    {
        entity.ModifiedAt = DateTime.UtcNow;
        _dbSet.Update(entity);
    }

    public void Remove(T entity)
        => _dbSet.Remove(entity);

    public void RemoveRange(IEnumerable<T> entities)
        => _dbSet.RemoveRange(entities);

    public async Task<int> CountAsync(Expression<Func<T, bool>>? predicate = null)
        => predicate is null
            ? await _dbSet.CountAsync()
            : await _dbSet.CountAsync(predicate);

    public async Task<bool> AnyAsync(Expression<Func<T, bool>> predicate)
        => await _dbSet.AnyAsync(predicate);

    public IQueryable<T> Query()
        => _dbSet.AsQueryable();

    public Task DeleteAsync(T entity)
    {
        _context.Set<T>().Remove(entity);
        // SaveChanges is called by UnitOfWork, not here
        return Task.CompletedTask;
    }
}
