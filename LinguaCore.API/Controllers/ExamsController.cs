using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace LinguaCore.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ExamsController : ControllerBase
{
    private readonly IExamService _service;
    public ExamsController(IExamService service) => _service = service;

    /// <summary>
    /// The branch on the caller's token. Every exam write is checked against the branch
    /// of the group it lands on, so a user of one branch cannot record a result on
    /// another branch's exam by sending its id.
    /// </summary>
    private Guid? CurrentBranchId =>
        Guid.TryParse(User.FindFirst("branchId")?.Value, out var id) ? id : null;

    private bool TryGetUserId(out Guid userId)
        => Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out userId);

    [HttpPut]
    [Authorize(Policy = PermissionPolicies.ExamsWrite)]
    public async Task<IActionResult> Update([FromBody] UpdateExamRequest req)
    {
        var result = await _service.UpdateAsync(req, CurrentBranchId);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("{examId}/ranking")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetRankingByExam(Guid examId)
    => Ok(await _service.GetRankingByExamAsync(examId));

    [HttpGet("group/{groupId}")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetByGroup(Guid groupId)
        => Ok(await _service.GetByGroupAsync(groupId));

    [HttpGet("{examId}/results")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetResults(Guid examId)
        => Ok(await _service.GetResultsByExamAsync(examId));

    [HttpGet("student/{studentId}/results")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetResultsByStudent(Guid studentId)
        => Ok(await _service.GetResultsByStudentAsync(studentId));

    [HttpGet("group/{groupId}/ranking")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetRanking(Guid groupId)
        => Ok(await _service.GetRankingByGroupAsync(groupId));

    [HttpPost]
    [Authorize(Policy = PermissionPolicies.ExamsWrite)]
    public async Task<IActionResult> Create([FromBody] CreateExamRequest req)
    {
        if (!TryGetUserId(out var currentUserId))
            return Unauthorized("Invalid user identity.");
        var result = await _service.CreateAsync(req, currentUserId, CurrentBranchId);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost("result")]
    [Authorize(Policy = PermissionPolicies.ExamsWrite)]
    public async Task<IActionResult> AddResult([FromBody] AddExamResultRequest req)
    {
        if (!TryGetUserId(out var currentUserId))
            return Unauthorized("Invalid user identity.");
        var result = await _service.AddResultAsync(req, currentUserId, CurrentBranchId);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Correct a mark that was entered wrong.</summary>
    [HttpPut("result")]
    [Authorize(Policy = PermissionPolicies.ExamsWrite)]
    public async Task<IActionResult> CorrectResult([FromBody] CorrectExamResultRequest req)
    {
        if (!TryGetUserId(out var currentUserId))
            return Unauthorized("Invalid user identity.");
        var result = await _service.CorrectResultAsync(req, currentUserId, CurrentBranchId);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Delete a mark. The row is kept and hidden; the reason is stored on it.</summary>
    [HttpDelete("result/{examResultId}")]
    [Authorize(Policy = PermissionPolicies.ExamsWrite)]
    public async Task<IActionResult> DeleteResult(Guid examResultId, [FromQuery] string? reason)
    {
        if (!TryGetUserId(out var currentUserId))
            return Unauthorized("Invalid user identity.");
        var result = await _service.VoidResultAsync(examResultId, reason, currentUserId, CurrentBranchId);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost("{examResultId}/certificate")]
    [Authorize(Policy = PermissionPolicies.ExamsWrite)]
    public async Task<IActionResult> IssueCertificate(Guid examResultId)
    {
        var result = await _service.IssueCertificateAsync(examResultId, CurrentBranchId);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // ?? NEW: branch-wide paginated + filtered exam list, newest-created-first ??
    [HttpGet("branch/{branchId}")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetByBranch(Guid branchId, [FromQuery] ExamFilterRequest filter)
    {
        var result = await _service.GetByBranchAsync(branchId, filter);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // ?? NEW: lightweight dropdown-source list for the ranking filter UI ????????
    [HttpGet("branch/{branchId}/options")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetExamOptions(
        Guid branchId, [FromQuery] Guid? groupId, [FromQuery] Guid? languageId, [FromQuery] Guid? levelId)
        => Ok(await _service.GetExamOptionsAsync(branchId, groupId, languageId, levelId));

    // ?? NEW: branch-wide aggregated + paginated ranking ?????????????????????????
    [HttpGet("branch/{branchId}/ranking")]
    [Authorize(Policy = PermissionPolicies.ExamsRead)]
    public async Task<IActionResult> GetRankingByBranch(Guid branchId, [FromQuery] RankingFilterRequest filter)
    {
        var result = await _service.GetRankingByBranchAsync(branchId, filter);
        return result.Success ? Ok(result) : BadRequest(result);
    }
}
