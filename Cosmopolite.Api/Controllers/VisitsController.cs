using System.ComponentModel.DataAnnotations;
using Cosmopolite.Api.DTOs.Travel;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Travel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Cosmopolite.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/visits")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class VisitsController : TravelControllerBase
{
    private readonly IVisitService _visitService;

    public VisitsController(
        IVisitService visitService,
        UserManager<ApplicationUser> userManager)
        : base(userManager)
    {
        _visitService = visitService;
    }

    [HttpGet]
    public Task<IActionResult> GetAll(
        [FromQuery] Guid? placeId = null,
        [FromQuery] Guid? tripId = null,
        [FromQuery, Range(1, 100000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async userId =>
        {
            var visits = await _visitService.GetAllAsync(
                userId,
                placeId,
                tripId,
                page,
                pageSize,
                cancellationToken);

            return Ok(visits);
        });
    }

    [HttpGet("{id:guid}")]
    public Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async userId =>
        {
            var visit = await _visitService.GetByIdAsync(
                userId,
                id,
                cancellationToken);

            if (visit is null)
                return NotFound();

            return Ok(visit);
        });
    }

    [HttpPost]
    public Task<IActionResult> Create(
        [FromBody] CreateVisitRequest request,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async userId =>
        {
            var visit = await _visitService.CreateAsync(
                userId,
                request,
                cancellationToken);

            return CreatedAtAction(
                nameof(GetById),
                new { id = visit.Id },
                visit);
        });
    }

    [HttpPut("{id:guid}")]
    public Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateVisitRequest request,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async userId =>
        {
            var visit = await _visitService.UpdateAsync(
                userId,
                id,
                request,
                cancellationToken);

            if (visit is null)
                return NotFound();

            return Ok(visit);
        });
    }

    [HttpDelete("{id:guid}")]
    public Task<IActionResult> Delete(
        Guid id,
        [FromQuery]
        [Range(typeof(long), "1", "9223372036854775807")]
        long version,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async userId =>
        {
            var deleted = await _visitService.DeleteAsync(
                userId,
                id,
                version,
                cancellationToken);

            if (!deleted)
                return NotFound();

            return NoContent();
        });
    }
}