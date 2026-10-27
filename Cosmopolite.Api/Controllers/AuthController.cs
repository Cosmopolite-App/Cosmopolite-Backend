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

    public AuthController(
        UserManager<ApplicationUser> userManager,
        AppDbContext dbContext,
        SmtpConfirmationEmailSender emailSender,
        ILogger<AuthController> logger,
        EmailVerificationTokenService verificationTokenService)
    {
        _userManager = userManager;
        _dbContext = dbContext;
        _emailSender = emailSender;
        _logger = logger;
        _verificationTokenService = verificationTokenService;
    }

    [EnableRateLimiting("auth-register")]
    [HttpPost("register")]
    public async Task<IActionResult> Register(
        [FromBody] RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        var displayName = request.DisplayName.Trim();

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(displayName))
        {
            return BadRequest(new { message = "Email and username may not be empty."});
        }
        
        var now = DateTime.UtcNow;

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            CreatedAtUtc = now
        };
        
        
        IdentityResult result;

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
            // Wycofaj transakcję nieudanej rejestracji.
            await transaction.RollbackAsync(cancellationToken);

            _logger.LogInformation(
                "Concurrent registration rejected due to duplicate username.");

            // Kontrolowana odpowiedź zamiast wyjątku HTTP 500.
            return BadRequest(new
            {
                message = "Registration could not be completed with these details."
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

        var profile = new UserProfile
        {
            UserId = user.Id,
            DisplayName = displayName,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _dbContext.UserProfiles.Add(profile);

        var createdSession = _verificationTokenService.CreateSession(user.Id, now);
        
        _dbContext.EmailVerificationSessions.Add(createdSession.Session);

        await _dbContext.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        try
        {
            var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);

            await _emailSender.SendAsync(
                user.Email,
                user.Id,
                code,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to send confirmation email to {UserId}", user.Id);
        }

        Response.Headers.CacheControl = "no-store";

        return StatusCode(
            StatusCodes.Status201Created,
            new RegisterResponse(
                UserId: user.Id,
                DisplayName: profile.DisplayName,
                EmailConfirmationRequired: true,
                VerificationToken: createdSession.Token
            )
        );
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
}