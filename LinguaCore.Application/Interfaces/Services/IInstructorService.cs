using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Response;

namespace LinguaCore.Application.Interfaces.Services;

public interface IInstructorService
{
    Task<ApiResponse<InstructorResponse>> ToggleActiveAsync(Guid id);
    Task<ApiResponse<InstructorResponse>> CreateAsync(CreateInstructorRequest request);
    Task<ApiResponse<InstructorResponse>> UpdateAsync(UpdateInstructorRequest request);
    Task<ApiResponse<InstructorResponse>> GetByIdAsync(Guid id);

    // ?? CHANGED: now takes a filter/pagination request and returns a PagedResponse ??
    Task<ApiResponse<PagedResponse<InstructorResponse>>> GetByBranchAsync(Guid branchId, InstructorFilterRequest filter);

    Task<ApiResponse<IEnumerable<InstructorResponse>>> GetByLanguageAsync(Guid languageId);

    /// <summary>
    /// The instructor id behind a user account, or null when the account is not
    /// linked to an instructor. Lets an instructor read their own profile without
    /// the InstructorsRead permission, and without seeing anyone else's.
    /// </summary>
    Task<Guid?> GetOwnInstructorIdAsync(Guid userId);
}