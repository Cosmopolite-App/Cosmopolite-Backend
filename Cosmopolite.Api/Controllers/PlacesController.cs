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
[Route("api/places")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class PlacesController : TravelControllerBase
{
    private readonly IPlaceService _placeService;

    public PlacesController(
        IPlaceService placeService,
        UserManager<ApplicationUser> userManager)
        : base(userManager)
    {
        _placeService = placeService;
    }

    [HttpGet]
    public Task<IActionResult> GetAll(
        [FromQuery] string? countryCode = null,
        [FromQuery, StringLength(120)] string? city = null,
        [FromQuery] bool visitedOnly = false,
        [FromQuery, Range(1, 100000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async userId =>
        {
            var places = await _placeService.GetAllAsync(
                userId,
                countryCode,
                city,
                visitedOnly,
                page,
                pageSize,
                cancellationToken);

            return Ok(places);
        });
    }

    [HttpGet("{id:guid}")]
    public Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async userId =>
        {
            var place = await _placeService.GetByIdAsync(
                userId,
                id,
                cancellationToken);

            if (place is null)
                return NotFound();

            return Ok(place);
        });
    }

    [HttpPost]
    public Task<IActionResult> Create(
        [FromBody] CreatePlaceRequest request,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async userId =>
        {
            var place = await _placeService.CreateAsync(
                userId,
                request,
                cancellationToken);

            return CreatedAtAction(
                nameof(GetById),
                new { id = place.Id },
                place);
        });
    }

    [HttpPut("{id:guid}")]
    public Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdatePlaceRequest request,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(async userId =>
        {
            var place = await _placeService.UpdateAsync(
                userId,
                id,
                request,
                cancellationToken);

            if (place is null)
                return NotFound();

            return Ok(place);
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
            var deleted = await _placeService.DeleteAsync(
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