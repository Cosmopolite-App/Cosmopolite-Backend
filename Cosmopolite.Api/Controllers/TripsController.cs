using System.ComponentModel.DataAnnotations;
using Cosmopolite.Api.DTOs.Travel;
using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Travel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class TripsController : ControllerBase
{
    private readonly ITripService _tripService;

    private readonly UserManager<ApplicationUser> _userManager;

    public TripsController(
        ITripService tripService,
        UserManager<ApplicationUser> userManager)
    {
        _tripService = tripService;
        _userManager = userManager;
    }

    // GET /api/trips

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TripResponse>>>
        GetAll(
            [FromQuery, Range(1, 100000)] int page = 1,
            [FromQuery, Range(1, 100)] int pageSize = 50,
            CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var trips = await _tripService.GetAllAsync(
            userId,
            page,
            pageSize,
            cancellationToken);

        return Ok(trips);
    }

    // GET /api/trips/{id}

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TripResponse>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var trip = await _tripService.GetByIdAsync(
            userId,
            id,
            cancellationToken);

        if (trip is null)
            return NotFound();

        return Ok(trip);
    }

    // POST /api/trips

    [HttpPost]
    public async Task<ActionResult<TripResponse>> Create(
        [FromBody] CreateTripRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        try
        {
            var trip = await _tripService.CreateAsync(
                userId,
                request,
                cancellationToken);

            return CreatedAtAction(
                nameof(GetById),
                new { id = trip.Id },
                trip);
        }
        catch (TravelValidationException exception)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid trip data",
                detail: exception.Message);
        }
    }

    // PUT /api/trips/{id}

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TripResponse>> Update(
        Guid id,
        [FromBody] UpdateTripRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        try
        {
            var trip = await _tripService.UpdateAsync(
                userId,
                id,
                request,
                cancellationToken);

            if (trip is null)
                return NotFound();

            return Ok(trip);
        }
        catch (TravelValidationException exception)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid trip data",
                detail: exception.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return VersionConflict();
        }
    }

    // DELETE /api/trips/{id}?version=1

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(
        Guid id,
        [FromQuery]
        [Range(typeof(long), "1", "9223372036854775807")]
        long version,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        try
        {
            var deleted = await _tripService.DeleteAsync(
                userId,
                id,
                version,
                cancellationToken);

            if (!deleted)
                return NotFound();

            return NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            return VersionConflict();
        }
    }

    // HELPERS

    private bool TryGetUserId(out Guid userId)
    {
        return Guid.TryParse(
            _userManager.GetUserId(User),
            out userId);
    }

    private ObjectResult VersionConflict()
    {
        return Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Trip version conflict",
            detail:
                "The trip has been modified. " +
                "Fetch the latest version and try again.");
    }
}