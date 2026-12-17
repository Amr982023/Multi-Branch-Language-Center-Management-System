using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Response;
using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Domain.Enums;
using System.Security.Claims;

namespace LinguaCore.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class InstructorsController : ControllerBase
{
    private readonly IInstructorService _service;
    private readonly IAuthorizationService _authorization;

    public InstructorsController(IInstructorService service, IAuthorizationService authorization)
    {
        _service = service;
        _authorization = authorization;
    }

    private Guid? CallerUserId =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    // ?? CHANGED: now accepts [FromQuery] InstructorFilterRequest (page, pageSize, search, languageId, isActive) ??
    [HttpGet("branch/{branchId}")]
    [Authorize(Policy = PermissionPolicies.InstructorsRead)]
    public async Task<IActionResult> GetByBranch(Guid branchId, [FromQuery] InstructorFilterRequest filter)
    {
        var result = await _service.GetByBranchAsync(branchId, filter);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // "me" is declared before "{id:guid}" and the id route is constrained to a GUID,
    // so the two can never shadow each other.
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> GetMine()
    {
        var ownId = CallerUserId is { } uid
            ? await _service.GetOwnInstructorIdAsync(uid)
            : null;

        if (ownId is null)
            return NotFound(ApiResponse<InstructorResponse>.Fail(
                "This account is not linked to an instructor record."));

        var result = await _service.GetByIdAsync(ownId.Value);
        return result.Success ? Ok(result) : NotFound(result);
    }

    /// <summary>
    /// One instructor's profile.
    ///
    /// Three ways to pass: the branch-wide InstructorsRead, the narrower
    /// InstructorProfileRead (profile pages without the full instructor list), or
    /// asking for your own record. Nothing else is widened: the list endpoints still
    /// require InstructorsRead, and the self route returns one row — the caller's.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize]
    public async Task<IActionResult> GetById(Guid id)
    {
        if (!await CanReadProfileAsync(id)) return Forbid();

        var result = await _service.GetByIdAsync(id);
        return result.Success ? Ok(result) : NotFound(result);
    }

    private async Task<bool> CanReadProfileAsync(Guid instructorId)
    {
        if ((await _authorization.AuthorizeAsync(User, PermissionPolicies.InstructorsRead)).Succeeded)
            return true;

        if ((await _authorization.AuthorizeAsync(User, PermissionPolicies.InstructorProfileRead)).Succeeded)
            return true;

        if (CallerUserId is not { } userId) return false;

        var ownId = await _service.GetOwnInstructorIdAsync(userId);
        return ownId.HasValue && ownId.Value == instructorId;
    }

    [HttpGet("language/{languageId}")]
    [Authorize(Policy = PermissionPolicies.InstructorsRead)]
    public async Task<IActionResult> GetByLanguage(Guid languageId)
        => Ok(await _service.GetByLanguageAsync(languageId));

    [HttpPost]
    [Authorize(Policy = PermissionPolicies.InstructorsWrite)]
    public async Task<IActionResult> Create([FromBody] CreateInstructorRequest req)
    {
        var result = await _service.CreateAsync(req);
        return result.Success
            ? CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result)
            : BadRequest(result);
    }

    [HttpPatch("{id}/toggle-active")]
    [Authorize(Policy = PermissionPolicies.InstructorsWrite)]
    public async Task<IActionResult> ToggleActive(Guid id)
    {
        var result = await _service.ToggleActiveAsync(id);
        return result.Success ? Ok(result) : NotFound(result);
    }

    [HttpPut]
    [Authorize(Policy = PermissionPolicies.InstructorsWrite)]
    public async Task<IActionResult> Update([FromBody] UpdateInstructorRequest req)
    {
        var result = await _service.UpdateAsync(req);
        return result.Success ? Ok(result) : BadRequest(result);
    }
}