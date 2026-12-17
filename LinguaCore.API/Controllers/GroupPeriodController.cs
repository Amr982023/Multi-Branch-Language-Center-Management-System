// LinguaCore.API.Controllers/GroupPeriodController.cs
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Enums;
using LinguaCore.Domain.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/group-periods")]
[Authorize]
public class GroupPeriodController : ControllerBase
{
    private readonly IUnitOfWork _uow;
    public GroupPeriodController(IUnitOfWork uow) => _uow = uow;

    /// <summary>
    /// Override expected session count for a specific group+period.
    /// Use this for the final short period of a level-based group.
    /// </summary>
    [HttpPut]
    [Authorize(Policy = PermissionPolicies.GroupsWrite)]
    public async Task<IActionResult> Upsert([FromBody] UpsertGroupPeriodRequest req)
    {
        if (req.ExpectedSessionsCount <= 0)
            return BadRequest(new { message = "Expected session count must be at least 1." });

        var gp = await _uow.GroupPeriods.GetAsync(req.GroupId, req.PeriodLabelId);
        if (gp is null)
        {
            gp = new GroupPeriod
            {
                GroupId = req.GroupId,
                PeriodLabelId = req.PeriodLabelId,
                ExpectedSessionsCount = req.ExpectedSessionsCount,
            };
            await _uow.GroupPeriods.AddAsync(gp);
        }
        else
        {
            // Once money has been taken for this group+period, the session count it was
            // split over is frozen on the payment rows. Changing it here afterwards used
            // to re-split money that had already been collected (and could push the
            // processed count above the expected count, silently closing the period).
            var paymentsTaken = await _uow.Payments.AnyAsync(p =>
                p.Enrollment.GroupId == req.GroupId &&
                p.PeriodLabelId == req.PeriodLabelId);

            if (paymentsTaken && gp.ExpectedSessionsCount != req.ExpectedSessionsCount)
                return BadRequest(new
                {
                    message = "This period already has payments recorded, so its expected session " +
                              "count is locked. Correct the sessions individually instead."
                });

            gp.ExpectedSessionsCount = req.ExpectedSessionsCount;
            _uow.GroupPeriods.Update(gp);
        }
        await _uow.SaveChangesAsync();
        return Ok(new { gp.GroupId, gp.PeriodLabelId, gp.ExpectedSessionsCount });
    }

    [HttpGet("{groupId:guid}")]
    [Authorize(Policy = PermissionPolicies.GroupsRead)]
    public async Task<IActionResult> GetByGroup(Guid groupId)
    {
        var periods = await _uow.GroupPeriods.GetByGroupAsync(groupId);
        return Ok(periods.Select(gp => new
        {
            gp.GroupId,
            gp.PeriodLabelId,
            PeriodLabelName = gp.PeriodLabel?.Name ?? "",
            gp.ExpectedSessionsCount,
        }));
    }
}

public record UpsertGroupPeriodRequest(
    Guid GroupId,
    Guid PeriodLabelId,
    int ExpectedSessionsCount);