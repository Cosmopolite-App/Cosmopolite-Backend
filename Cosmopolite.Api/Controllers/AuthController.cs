using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Auth;
using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Cosmopolite.Api.Services.Email;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Data;
using Cosmopolite.Api.Services.Auth;
using MySqlConnector;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authorization;

namespace Cosmopolite.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _dbContext;
    private readonly SmtpConfirmationEmailSender _emailSender;
    private readonly ILogger<AuthController> _logger;
    private readonly EmailVerificationTokenService _verificationTokenService;
    private readonly RegistrationRecoveryService _registrationRecoveryService;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly SessionTokenService _sessionTokens;

    public AuthController(
        UserManager<ApplicationUser> userManager,
        AppDbContext dbContext,
        SmtpConfirmationEmailSender emailSender,
        ILogger<AuthController> logger,
        EmailVerificationTokenService verificationTokenService,
        RegistrationRecoveryService registrationRecoveryService,
        SignInManager<ApplicationUser> signInManager,
        SessionTokenService sessionTokens)
    {
        _userManager = userManager;
        _dbContext = dbContext;
        _emailSender = emailSender;
        _logger = logger;
        _verificationTokenService = verificationTokenService;
        _registrationRecoveryService = registrationRecoveryService;
        _signInManager = signInManager;
        _sessionTokens = sessionTokens;
    }

    [EnableRateLimiting("auth-login")]
    [HttpPost("login")]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        const string genericError = "Invalid credentials or login unavailable.";

        Response.Headers.CacheControl = "no-store";
        
        var email = request.Email.Trim();
        
        var user = await _userManager.FindByEmailAsync(email);

        if (user is null || user.DeletedAtUtc is not null)
        {
            return Unauthorized(new
            {
                message = genericError
            });
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);

        if (!result.Succeeded)
        {
            return Unauthorized(new
            {
                message = genericError
            });
        }

        var device = new SessionDeviceInfo(
            request.DeviceName,
            request.Platform,
            request.OperatingSystem,
            request.AppVersion);
        
        var tokens = await _sessionTokens.CreateAsync(
            user,
            device,
            cancellationToken);

        return Ok(tokens);
    }

    [EnableRateLimiting("auth-refresh")]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(
        [FromBody] RefreshSessionRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        
        var tokens = await _sessionTokens.RotateAsync(request.RefreshToken, cancellationToken);

        if (tokens is null)
        {
            return Unauthorized(new
            {
                message = "Invalid or expired refresh token."
            });
        }

        return Ok(tokens);
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(
        [FromBody] RefreshSessionRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        
        await _sessionTokens.RevokeSessionAsync(request.RefreshToken, cancellationToken);

        return NoContent();
    }
    
    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me(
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
                statusCode: 500
            );
        }

        return Ok(new
        {
            userId = user.Id,
            email = user.Email,
            emailConfirmed = user.EmailConfirmed,

            displayName = profile.DisplayName,
            countryOfOriginCode = profile.CountryOfOriginCode,

            onboardingCompleted =
                profile.OnboardingCompletedAtUtc.HasValue,

            onboardingCompletedAtUtc =
                profile.OnboardingCompletedAtUtc
        });
    }
    
    [Authorize]
    [HttpGet("sessions")]
    public async Task<IActionResult> GetSessions(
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

        var sessionIdValue = User.FindFirst(
            "cosmopolite:session_id")?.Value;

        if (!Guid.TryParse(
                sessionIdValue, out var currentSessionId))
        {
            return Unauthorized();
        }

        var sessions = await _sessionTokens
            .ListActiveSessionsAsync(
                user.Id,
                currentSessionId,
                cancellationToken);

        return Ok(sessions);
    }

    [Authorize]
    [HttpDelete("sessions/{sessionId:guid}")]
    public async Task<IActionResult> RevokeSession(
        Guid sessionId,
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

        await _sessionTokens.RevokeBySessionIdAsync(
            user.Id,
            sessionId,
            cancellationToken);

        return NoContent();
    }
    
    [EnableRateLimiting("auth-register")]
    [HttpPost("register")]
    public async Task<IActionResult> Register(
        [FromBody] RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        var displayName = request.DisplayName.Trim();

        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(displayName))
        {
            return BadRequest(new
            {
                message = "Email and display name cannot be empty."
            });
        }

        // pass check before
        var candidateUser = new ApplicationUser
        {
            UserName = email,
            Email = email
        };

        foreach (var validator in _userManager.PasswordValidators)
        {
            var validation = await validator.ValidateAsync(
                _userManager,
                candidateUser,
                request.Password);

            if (!validation.Succeeded)
            {
                return BadRequest(new
                {
                    message = "Password does not meet requirements."
                });
            }
        }

        // address exists -> check if the acc is not verified
        var existingUser = await _userManager.FindByEmailAsync(email);

        if (existingUser is not null)
        {
            await SendRecoveryIfAllowedAsync(
                email,
                cancellationToken);

            return RegistrationAccepted();
        }

        // new address -> create acc
        var now = DateTime.UtcNow;

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            CreatedAtUtc = now
        };

        bool duplicateRegistration = false;
        
        await using (var transaction =
            await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken))
        {
            IdentityResult? result = null;

            try
            {
                result = await _userManager.CreateAsync(
                    user,
                    request.Password);
            }
            catch (DbUpdateException ex) when (
                ex.InnerException is MySqlException
                {
                    Number: 1062
                } mysqlEx &&
                mysqlEx.Message.Contains(
                    "UserNameIndex",
                    StringComparison.OrdinalIgnoreCase))
            {
                duplicateRegistration = true;
            }

            if (!duplicateRegistration && result is not null)
            {
                if (!result.Succeeded)
                {
                    duplicateRegistration = result.Errors.Any(error =>
                        error.Code is "DuplicateEmail" or "DuplicateUserName");

                    if (!duplicateRegistration)
                    {
                        await transaction.RollbackAsync(
                            cancellationToken);

                        return BadRequest(new
                        {
                            message = "Registration details are invalid."
                        });
                    }
                }
                else
                {
                    var profile = new UserProfile
                    {
                        UserId = user.Id,
                        DisplayName = displayName,
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now
                    };

                    _dbContext.UserProfiles.Add(profile);

                    var session =
                        _verificationTokenService.CreateSession(
                            user.Id,
                            now);

                    _dbContext.EmailVerificationSessions.Add(
                        session.Session);

                    await _dbContext.SaveChangesAsync(
                        cancellationToken);

                    await transaction.CommitAsync(
                        cancellationToken);
                }
            }

            if (duplicateRegistration)
            {
                await transaction.RollbackAsync(
                    cancellationToken);
            }
        }

        // acc created mid-time
        if (duplicateRegistration)
        {
            _dbContext.ChangeTracker.Clear();

            await SendRecoveryIfAllowedAsync(
                email,
                cancellationToken);

            return RegistrationAccepted();
        }

        // pin to new acc
        try
        {
            var code =
                await _userManager.GenerateEmailConfirmationTokenAsync(user);

            await _emailSender.SendAsync(
                user.Email!,
                user.Id,
                code,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(
                ex,
                "Failed to send confirmation email to {UserId}",
                user.Id);
        }
        
        return RegistrationAccepted();
    }
    
    [EnableRateLimiting("auth-recovery")]
    [HttpPost("request-registration-recovery")]
    public async Task<IActionResult> RequestRegistrationRecovery(
        [FromBody] RequestRegistrationRecoveryRequest request,
        CancellationToken cancellationToken)
    {
        const string genericMessage =
            "If this email address is eligible, " +
            "you'll receive instructions to continue.";

        var recovery = await _registrationRecoveryService.PrepareAsync(
            request.Email,
            cancellationToken);

        if (recovery is not null)
        {
            try
            {
                await _emailSender.SendRegistrationRecoveryAsync(
                    recovery.Email,
                    recovery.Token,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(
                    ex,
                    "Failed to send registration recovery email.");
            }
        }
        
        Response.Headers.CacheControl = "no-store";
        
        return Accepted(new
        {
            message = genericMessage
        });
    }
    
    [EnableRateLimiting("auth-recovery")]
    [HttpPost("complete-registration-recovery")]
    public async Task<IActionResult> CompleteRegistrationRecovery(
        [FromBody] CompleteRegistrationRecoveryRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        var result = await _registrationRecoveryService.CompleteAsync(
            request.Token,
            request.DisplayName,
            request.NewPassword,
            cancellationToken);

        if (result is null)
        {
            return BadRequest(new
            {
                message = "Invalid or expired recovery link."
            });
        }

        if (!result.Succeeded)
        {
            return BadRequest(new
            {
                errors = result.Errors.Select(error => new
                {
                    error.Code,
                    error.Description
                })
            });
        }

        return Ok(new
        {
            message = "Your account has been created and verified."
        });
    }
    
    [EnableRateLimiting("auth-resend")]
    [HttpPost("resend-confirmation")]
    public async Task<IActionResult> ResendConfirmation([FromBody] ResendConfirmationRequest request, CancellationToken cancellationToken)
    {
        const string genericMessage =
            "If your account requires confirmation, check your mailbox.";
        
        var tokenHash = _verificationTokenService.ComputeHash(request.VerificationToken);
        
        var candidate = await _dbContext.EmailVerificationSessions
            .AsNoTracking()
            .Where(s => s.TokenHash == tokenHash)
            .Select(s => new { s.Id, s.UserId })
            .SingleOrDefaultAsync(cancellationToken);

        if (candidate is null)
        {
            return Ok(new { message = genericMessage });
        }

        ApplicationUser? userToSend = null;
        
        await using (var transaction =
            await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken))
        {
            var users = await _dbContext.Users
                .FromSqlInterpolated($"SELECT * FROM `AspNetUsers` WHERE `Id` = {candidate.UserId} FOR UPDATE")
                .ToListAsync(cancellationToken);

            var user = users.SingleOrDefault();

            if (user is not null &&
                user.DeletedAtUtc is null &&
                !user.EmailConfirmed &&
                !string.IsNullOrWhiteSpace(user.Email))
            {
                var session = await _dbContext.EmailVerificationSessions
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        s => s.Id == candidate.Id,
                        cancellationToken);

                var now = DateTime.UtcNow;

                if (session is not null &&
                    session.UserId == user.Id &&
                    session.TokenHash == tokenHash &&
                    session.RevokedAtUtc is null &&
                    session.ExpiresAtUtc > now)
                {
                    var windowStart = user.EmailConfirmationResendWindowStartUtc;

                    if (windowStart is null || now - windowStart.Value >= TimeSpan.FromMinutes(15))
                    {
                        user.EmailConfirmationResendCount = 0;
                        user.EmailConfirmationResendWindowStartUtc = now;
                    }
                    
                    if (user.EmailConfirmationResendCount < 3)
                    {
                        user.EmailConfirmationResendCount++;

                        await _dbContext.SaveChangesAsync(cancellationToken);

                        userToSend = user;
                    }
                }
            }

            await transaction.CommitAsync(cancellationToken);
        }
        
        if (userToSend is not null)
        {
            try
            {
                var code = await _userManager.GenerateEmailConfirmationTokenAsync(userToSend);

                await _emailSender.SendAsync(
                    userToSend.Email!,
                    userToSend.Id,
                    code,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Couldn't send confirmation email to {UserId}", userToSend.Id);
            }
        }

        return Ok(new
        {
            message = genericMessage
        });
    }


    
    [EnableRateLimiting("email-confirm")]
    [HttpPost("confirm-email")]
    public async Task<IActionResult> ConfirmEmail([FromBody] ConfirmEmailRequest request, CancellationToken cancellationToken)
    {
        const string invalidSessionMessage = "Invalid or expired verification session.";

        // find session
        var tokenHash = _verificationTokenService.ComputeHash(request.VerificationToken);

        var candidate = await _dbContext.EmailVerificationSessions
            .AsNoTracking()
            .Where(s => s.TokenHash == tokenHash)
            .Select(s => new { s.Id, s.UserId })
            .SingleOrDefaultAsync(cancellationToken);

        if (candidate is null)
        {
            return BadRequest(new
            {
                message = invalidSessionMessage
            });
        }
        
        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        
        var users = await _dbContext.Users
            .FromSqlInterpolated($"SELECT * FROM `AspNetUsers` WHERE `Id` = {candidate.UserId} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var user = users.SingleOrDefault();

        if (user is null || user.DeletedAtUtc is not null || user.EmailConfirmed)
        {
            return BadRequest(new
            {
                message = invalidSessionMessage
            });
        }
        
        var session = await _dbContext.EmailVerificationSessions
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == candidate.Id, cancellationToken);

        var now = DateTime.UtcNow;

        if (session is null ||
            session.UserId != user.Id ||
            session.TokenHash != tokenHash ||
            session.RevokedAtUtc is not null ||
            session.ExpiresAtUtc <= now)
        {
            return BadRequest(new
            {
                message = invalidSessionMessage
            });
        }

        // blocked?
        if (user.EmailConfirmationLockedUntilUtc is DateTime lockedUntilUtc)
        {
            if (lockedUntilUtc > now)
            {
                var remainingSeconds = Math.Max(1, (int)Math.Ceiling((lockedUntilUtc - now).TotalSeconds));

                Response.Headers.RetryAfter = remainingSeconds.ToString();

                return StatusCode(StatusCodes.Status429TooManyRequests, new
                    {
                        message = "Too many invalid attempts. Try again later.",
                        retryAfterSeconds = remainingSeconds
                    });
            }
            
            user.EmailConfirmationLockedUntilUtc = null;
            user.EmailConfirmationFailedAttempts = 0;
        }
        
        var result = await _userManager.ConfirmEmailAsync(user, request.Code);

        if (result.Succeeded)
        {
            user.EmailConfirmationFailedAttempts = 0;
            user.EmailConfirmationLockedUntilUtc = null;

            await _dbContext.SaveChangesAsync(cancellationToken);
            
            await _dbContext.EmailVerificationSessions
                .Where(s =>
                    s.UserId == user.Id &&
                    s.RevokedAtUtc == null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        s => s.RevokedAtUtc,
                        (DateTime?)now),
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return Ok(new
            {
                message = "Email has been confirmed."
            });
        }

        var errors = result.Errors.ToArray();

        var isInvalidCode = errors.Length > 0 && errors.All(error => error.Code == "InvalidToken");

        if (!isInvalidCode)
        {
            _logger.LogError("Email confirmation failed for user {UserId}. Error codes: {Codes}", user.Id,
                string.Join(", ", errors.Select(error => error.Code)));

            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                message = "Email confirmation failed. Please try again later."
            });
        }
        
        user.EmailConfirmationFailedAttempts++;

        if (user.EmailConfirmationFailedAttempts >= 5)
        {
            user.EmailConfirmationLockedUntilUtc = now.AddMinutes(15);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            Response.Headers.RetryAfter = "900";

            return StatusCode(StatusCodes.Status429TooManyRequests, new
                {
                    message = "Too many invalid attempts. Try again in 15 minutes.",
                    retryAfterSeconds = 900
                });
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return BadRequest(new
        {
            message = "Invalid or expired code."
        });
    }
    
    
    [EnableRateLimiting("auth-resume")]
    [HttpPost("resume-verification")]
    public async Task<IActionResult> ResumeVerification([FromBody] ResumeVerificationRequest request, CancellationToken cancellationToken)
    {
        const string genericError = "Invalid credentials or verification unavailable.";

        var normalizedEmail = _userManager.NormalizeEmail(request.Email.Trim());

        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return Unauthorized(new { message = genericError });
        }
        
        var userId = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.NormalizedEmail == normalizedEmail)
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (userId is null)
        {
            return Unauthorized(new { message = genericError });
        }
        
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        
        var users = await _dbContext.Users
            .FromSqlInterpolated($"SELECT * FROM `AspNetUsers` WHERE `Id` = {userId.Value} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var user = users.SingleOrDefault();
        
        if (user is null ||
            user.DeletedAtUtc is not null ||
            user.EmailConfirmed ||
            user.NormalizedEmail != normalizedEmail ||
            !user.LockoutEnabled)
        {
            return Unauthorized(new { message = genericError });
        }
        
        if (await _userManager.IsLockedOutAsync(user))
        {
            return Unauthorized(new { message = genericError });
        }
        
        var passwordCorrect = await _userManager.CheckPasswordAsync(user, request.Password);

        if (!passwordCorrect)
        {
            var failureResult = await _userManager.AccessFailedAsync(user);

            if (!failureResult.Succeeded)
            {
                throw new InvalidOperationException("Could not update failed access count.");
            }

            await transaction.CommitAsync(cancellationToken);

            return Unauthorized(new { message = genericError });
        }
        
        if (user.AccessFailedCount > 0)
        {
            var resetResult = await _userManager.ResetAccessFailedCountAsync(user);

            if (!resetResult.Succeeded)
            {
                throw new InvalidOperationException("Could not reset failed access count.");
            }
        }

        var now = DateTime.UtcNow;
        
        await _dbContext.EmailVerificationSessions
            .Where(s =>
                s.UserId == user.Id &&
                s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    s => s.RevokedAtUtc,
                    (DateTime?)now),
                cancellationToken);
        
        var createdSession = _verificationTokenService.CreateSession(user.Id, now);

        _dbContext.EmailVerificationSessions.Add(createdSession.Session);

        await _dbContext.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        
        Response.Headers.CacheControl = "no-store";

        return Ok(new ResumeVerificationResponse(
            VerificationToken: createdSession.Token,
            ExpiresAtUtc: createdSession.Session.ExpiresAtUtc,
            EmailConfirmationRequired: true
        ));
    }
    
    private async Task SendRecoveryIfAllowedAsync(string email, CancellationToken cancellationToken)
    {
        var recovery = await _registrationRecoveryService.PrepareAsync(email, cancellationToken);

        if (recovery is null)
        {
            return;
        }

        try
        {
            await _emailSender.SendRegistrationRecoveryAsync(
                recovery.Email,
                recovery.Token,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to send registration recovery email.");
        }
    }

    private IActionResult RegistrationAccepted()
    {
        Response.Headers.CacheControl = "no-store";

        return Accepted(new
        {
            message = "Check your inbox for instructions to continue."
        });
    }
}