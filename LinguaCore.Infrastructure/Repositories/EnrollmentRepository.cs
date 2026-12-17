using Microsoft.EntityFrameworkCore;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces.Repositories;
using LinguaCore.Infrastructure.Data;
using System.Linq.Expressions;

namespace LinguaCore.Infrastructure.Repositories;

public class EnrollmentRepository : GenericRepository<Enrollment>, IEnrollmentRepository
{
    public EnrollmentRepository(AppDbContext context) : base(context) { }


    public new async Task<IEnumerable<Enrollment>> FindAsync(Expression<Func<Enrollment, bool>> predicate)
        => await _dbSet.Where(predicate).Include(E => E.Student).ThenInclude(S => S.Person).Include(e => e.EnrollStatus).ToListAsync();

    public async Task<IEnumerable<Enrollment>> GetByGroupIdsAsync(IEnumerable<Guid> groupIds, IEnumerable<string> statuses)
    => await _dbSet
        .AsNoTracking()
        .Include(e => e.Student).ThenInclude(s => s.Person)
        .Include(e => e.EnrollStatus)
        .Where(e => groupIds.Contains(e.GroupId) && statuses.Contains(e.EnrollStatus.Name))
        .ToListAsync();

    public async Task<IEnumerable<Enrollment>> GetByStudentAsync(Guid studentId)
        => await _dbSet
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Language)
            .Include(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Level)
            .Include(e => e.EnrollStatus)
            .Where(e => e.StudentId == studentId)
            .ToListAsync();

    public async Task<IEnumerable<Enrollment>> GetByGroupAsync(Guid groupId)
        => await _dbSet
            .AsNoTracking()
            .Include(e => e.Student).ThenInclude(s => s.Person)
            .Include(e => e.EnrollStatus)
            .Where(e => e.GroupId == groupId)
            .ToListAsync();

    // Tracked on purpose: PaymentService / EnrollmentService / SettleBalance load an enrollment
    // (with its Payments, Group, Student...) here and then Update()/Remove() it. Untracked copies
    // collide with tracked instances of the same rows (Group, Payments...) and throw.
    public async Task<Enrollment?> GetWithDetailsAsync(Guid id)
        => await _dbSet
            .AsSplitQuery()
            .Include(e => e.Student).ThenInclude(s => s.Person)
            .Include(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Language)
            .Include(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Level)
            .Include(e => e.EnrollStatus)
            .Include(e => e.Payments)
            .FirstOrDefaultAsync(e => e.Id == id);

    // SUSPENDED is included on purpose: a paused student still owes the period they
    // were enrolled for, and leaving them out made the overdue count disagree with the
    // debt list (which counts every non-excluded payer, SUSPENDED included).
    public async Task<IEnumerable<Enrollment>> GetOverdueAsync()
        => await _dbSet
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.Student).ThenInclude(s => s.Person)
            .Include(e => e.Group)
            .Include(e => e.EnrollStatus)
            .Where(e => (e.EnrollStatus.Name == "ACTIVE"
                      || e.EnrollStatus.Name == "SUSPENDED"
                      || e.EnrollStatus.Name == "PARTIAL"
                      || e.EnrollStatus.Name == "OVERDUE")
                     && e.Payments.Any(p => p.DueDate < DateTime.UtcNow
                                         && p.AmountPaid < p.AmountDue))
            .ToListAsync();
}
