using Cosmopolite.Api.Models.Accounts;
using Cosmopolite.Api.Services.Travel;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Controllers;

public abstract class TravelControllerBase : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;

    protected TravelControllerBase(
        UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
    }

    protected async Task<IActionResult> ExecuteAsync(
        Func<Guid, Task<IActionResult>> action)
    {
        if (!Guid.TryParse(
                _userManager.GetUserId(User),
                out var userId) ||
            userId == Guid.Empty)
        {
            return Unauthorized();
        }

        try
        {
            return await action(userId);
        }
        catch (TravelValidationException exception)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid travel data",
                detail: exception.Message);
        }
        catch (TravelConflictException exception)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Travel data conflict",
                detail: exception.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Version conflict",
                detail:
                "The resource has been modified. " +
                "Fetch the latest version and try again.");
        }
    }
}