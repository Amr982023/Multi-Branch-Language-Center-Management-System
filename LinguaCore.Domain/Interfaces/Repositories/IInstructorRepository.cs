using LinguaCore.Domain.Entities;

namespace LinguaCore.Domain.Interfaces.Repositories;

public interface IInstructorRepository : IGenericRepository<Instructor>
{
    Task<(IEnumerable<Instructor> Items, int TotalCount)> GetByBranchAsync(
    Guid branchId, int page, int pageSize,
    string? search = null, Guid? languageId = null, bool? isActive = null);


    Task<Instructor?> GetWithDetailsAsync(Guid id);
    Task<IEnumerable<Instructor>> GetByLanguageAsync(Guid languageId);

    /// <summary>
    /// The instructor row that belongs to a person. Used to answer "which
    /// instructor is this logged-in account?" without loading the branch list.
    /// Lightweight on purpose: no Includes.
    /// </summary>
    Task<Instructor?> GetByPersonIdAsync(Guid personId);
}
