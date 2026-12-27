
using System.Globalization;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Account;
using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/account")]
public sealed class AccountController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;

    public AccountController(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager)
    {
        _dbContext = dbContext;
        _userManager = userManager;
    }

    [HttpPut("onboarding")]
    public async Task<IActionResult> CompleteOnboarding(
        [FromBody] CompleteOnboardingRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        var user = await _userManager.GetUserAsync(User);

        if (user is null ||
            user.DeletedAtUtc is not null ||
            !user.EmailConfirmed)
        {
            return Unauthorized();
        }

        var displayName = request.DisplayName.Trim();

        if (displayName.Length is < 3 or > 80)
        {
            return BadRequest(new
            {
                code = "invalid_display_name"
            });
        }

        var countryCode = request.CountryOfOriginCode
            .Trim()
            .ToUpperInvariant();

        if (!IsSupportedCountryCode(countryCode))
        {
            return BadRequest(new
            {
                code = "invalid_country_code"
            });
        }

        var now = DateTime.UtcNow;

        var updatedRows = await _dbContext.UserProfiles
            .Where(profile =>
                profile.UserId == user.Id &&
                profile.OnboardingCompletedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    profile => profile.DisplayName,
                    displayName)
                .SetProperty(
                    profile => profile.CountryOfOriginCode,
                    countryCode)
                .SetProperty(
                    profile => profile.OnboardingCompletedAtUtc,
                    now)
                .SetProperty(
                    profile => profile.UpdatedAtUtc,
                    now),
                cancellationToken);

        var profile = await _dbContext.UserProfiles
            .AsNoTracking()
            .Where(profile => profile.UserId == user.Id)
            .Select(profile => new
            {
                profile.DisplayName,
                profile.CountryOfOriginCode,
                profile.OnboardingCompletedAtUtc
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (profile is null)
        {
            return Problem(
                title: "User profile unavailable.",
                statusCode: 500);
        }

        if (updatedRows == 0)
        {
            if (profile.OnboardingCompletedAtUtc is null ||
                profile.DisplayName != displayName ||
                profile.CountryOfOriginCode != countryCode)
            {
                return Conflict(new
                {
                    code = "onboarding_already_completed"
                });
            }
        }

        return Ok(new
        {
            displayName = profile.DisplayName,
            countryOfOriginCode = profile.CountryOfOriginCode,
            onboardingCompleted = true,
            onboardingCompletedAtUtc =
                profile.OnboardingCompletedAtUtc
        });
    }

    private static bool IsSupportedCountryCode(string code)
    {
        if (code.Length != 2 ||
            code.Any(character =>
                character < 'A' || character > 'Z'))
        {
            return false;
        }

        try
        {
            var region = new RegionInfo(code);

            return string.Equals(
                region.TwoLetterISORegionName,
                code,
                StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
