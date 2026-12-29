using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Localization;
using System.Globalization;

namespace Cosmopolite.Api.Services.Email;

public sealed class ResendConfirmationEmailSender : IConfirmationEmailSender
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly IStringLocalizer<EmailMessages> _texts;
    private readonly ILogger<ResendConfirmationEmailSender> _logger;

    public ResendConfirmationEmailSender(
        HttpClient httpClient,
        IConfiguration configuration,
        IStringLocalizer<EmailMessages> texts,
        ILogger<ResendConfirmationEmailSender> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _texts = texts;
        _logger = logger;
    }

    public async Task SendAsync(string email, Guid userId, string code, CancellationToken cancellationToken)
    {
        var subject = _texts["Verification.Subject"].Value;

        var displayCode = code.Length == 6
            ? $"{code[..3]} {code[3..]}"
            : code;

        var safeCode = System.Net.WebUtility.HtmlEncode(displayCode);
        
        var tagline = _texts["Brand.Tagline"].Value;
        var title = _texts["Verification.Title"].Value;
        var description = _texts["Verification.Description"].Value;
        var codeLabel = _texts["Verification.CodeLabel"].Value;
        var codeText = _texts["Verification.CodeText", code].Value;
        var ignoreMessage = _texts["Verification.Ignore"].Value;

        var htmlLanguage = CultureInfo.CurrentUICulture.Name;
        

        var htmlBody = $"""
                <!DOCTYPE html>
                <html lang="{htmlLanguage}">
                <head>
                    <meta charset="UTF-8">
                    <meta name="viewport"
                          content="width=device-width, initial-scale=1">
                </head>
                <body style="
                    margin:0;
                    padding:40px 16px;
                    background:#F6F3EB;
                    font-family:Arial,Helvetica,sans-serif;">

                    <table role="presentation"
                           cellpadding="0"
                           cellspacing="0"
                           style="
                               width:100%;
                               max-width:520px;
                               margin:0 auto;
                               background:#FFFFFF;
                               border-radius:18px;">

                        <tr>
                            <td style="
                                padding:48px 28px;
                                text-align:center;">

                                <h1 style="
                                    margin:0;
                                    color:#193D35;
                                    font-size:40px;
                                    letter-spacing:-2px;">
                                    cosmopolite.
                                </h1>

                                <p style="
                                    color:#567C68;
                                    font-size:15px;">
                                    {WebUtility.HtmlEncode(tagline)}
                                </p>

                                <div style="
                                    height:1px;
                                    background:#E8EAE5;
                                    margin:32px 0;">
                                </div>

                                <h2 style="
                                    color:#193D35;
                                    font-size:25px;">
                                    {WebUtility.HtmlEncode(title)}
                                </h2>

                                <p style="
                                    color:#567C68;
                                    font-size:15px;
                                    line-height:1.8;">
                                    {WebUtility.HtmlEncode(description)}
                                </p>

                                <div style="
                                    background:#F6F3EB;
                                    border-radius:14px;
                                    padding:28px 12px;
                                    margin:32px 0;">

                                    <p style="
                                        color:#567C68;
                                        font-size:11px;
                                        letter-spacing:2px;">
                                        {WebUtility.HtmlEncode(codeLabel)}
                                    </p>

                                    <p style="
                                        color:#193D35;
                                        font-size:34px;
                                        font-weight:bold;
                                        letter-spacing:4px;">
                                        {safeCode}
                                    </p>
                                </div>

                                <p style="
                                    color:#567C68;
                                    font-size:12px;
                                    line-height:1.7;">
                                    {WebUtility.HtmlEncode(ignoreMessage)}
                                </p>
                            </td>
                        </tr>
                    </table>

                    <p style="
                        text-align:center;
                        color:#567C68;
                        font-size:12px;
                        margin-top:28px;">
                        © 2026 cosmopolite.
                    </p>
                </body>
                </html>
                """;

        var textBody = $"""
                cosmopolite.
                {tagline}

                {codeText}

                {ignoreMessage}
                """;

        await SendMessageAsync(email, subject, htmlBody, textBody,
            "verification", userId, cancellationToken);
    }

    public async Task SendRegistrationRecoveryAsync(
        string email,
        string token,
        CancellationToken cancellationToken)
    {
        var recoveryUrl = _configuration[
            "RegistrationRecovery:Url"
        ] ?? throw new InvalidOperationException(
            "Registration recovery URL is not configured.");

        if (!Uri.TryCreate(
                recoveryUrl,
                UriKind.Absolute,
                out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException("Registration recovery URL must be an HTTPS URL without query or fragment.");
        }

        var link = $"{uri.AbsoluteUri}?token={Uri.EscapeDataString(token)}";
        var safeLink = WebUtility.HtmlEncode(link);
        
        
        var subject = _texts["Recovery.Subject"].Value;

        var heading = _texts["Recovery.Title"].Value;

        var description = _texts["Recovery.Description"].Value;

        var explanation = _texts["Recovery.Explanation"].Value;

        var linkText = _texts["Recovery.Button"].Value;

        var footer = _texts["Recovery.Footer"].Value;

        var textBody = $"""
                cosmopolite.

                {heading}

                {description}

                {explanation}

                {linkText}:
                {link}

                {footer}
                """;

        var htmlBody = $"""
                <!DOCTYPE html>
                <html lang="{CultureInfo.CurrentUICulture.Name}">
                <head>
                    <meta charset="UTF-8">
                </head>
                <body style="font-family:Arial,sans-serif;
                             background:#F6F3EB;
                             padding:32px 16px;">

                    <main style="max-width:520px;
                                 margin:auto;
                                 background:white;
                                 padding:36px;
                                 border-radius:18px;">

                        <h1 style="color:#193D35;">
                            cosmopolite.
                        </h1>

                        <h2 style="color:#193D35;">
                            {WebUtility.HtmlEncode(heading)}
                        </h2>

                        <p>{WebUtility.HtmlEncode(description)}</p>

                        <p>{WebUtility.HtmlEncode(explanation)}</p>

                        <p style="margin:32px 0;">
                            <a href="{safeLink}"
                               style="background:#193D35;
                                      color:white;
                                      padding:14px 24px;
                                      border-radius:8px;
                                      text-decoration:none;">
                                {WebUtility.HtmlEncode(linkText)}
                            </a>
                        </p>

                        <p style="font-size:12px;color:#567C68;">
                            {WebUtility.HtmlEncode(footer)}
                        </p>

                    </main>
                </body>
                </html>
                """;

        await SendMessageAsync(email, subject, htmlBody, textBody,
            "registration_recovery", null, cancellationToken);
    }

    private async Task SendMessageAsync(
        string email,
        string subject,
        string htmlBody,
        string textBody,
        string messageType,
        Guid? userId,
        CancellationToken cancellationToken)
    {
        var apiKey = _configuration["Resend:ApiKey"]?.Trim();
        var fromEmail = _configuration["Resend:FromEmail"]?.Trim();
        var fromName = _configuration["Resend:FromName"] ?? "Cosmopolite";

        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Resend:ApiKey is not configured.");

        if (string.IsNullOrWhiteSpace(fromEmail))
            throw new InvalidOperationException("Resend:FromEmail is not configured.");

        var payload = new
        {
            from = $"{fromName} <{fromEmail}>",
            to = new[] { email },
            subject,
            html = htmlBody,
            text = textBody,
            tags = new[] { new { name = "category", value = messageType } }
        };

        // A new key for each logical send; reuse it for transport retries only.
        var idempotencyKey = Guid.NewGuid().ToString("N");
        const int maxAttempts = 2;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Headers.Add("Idempotency-Key", idempotencyKey);
            request.Content = JsonContent.Create(payload);

            _logger.LogInformation(
                "Sending email via Resend. Type: {MessageType}, UserId: {UserId}, RequestId: {RequestId}, Attempt: {Attempt}",
                messageType, userId, idempotencyKey, attempt);

            TimeSpan retryDelay;
            try
            {
                using var response = await _httpClient.SendAsync(request, cancellationToken);
                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    using var document = JsonDocument.Parse(
                        await response.Content.ReadAsStringAsync(cancellationToken));
                    if (document.RootElement.ValueKind != JsonValueKind.Object ||
                        !document.RootElement.TryGetProperty("id", out var idElement) ||
                        idElement.ValueKind != JsonValueKind.String ||
                        !Guid.TryParse(idElement.GetString(), out var emailId))
                    {
                        throw new InvalidOperationException("Resend returned success without a valid email ID.");
                    }

                    _logger.LogInformation(
                        "Email accepted by Resend. Type: {MessageType}, UserId: {UserId}, RequestId: {RequestId}, EmailId: {EmailId}",
                        messageType, userId, idempotencyKey, emailId);
                    return;
                }

                // Log only a known error classification, never the raw provider body
                // (it can include email addresses or other sensitive values).
                var errorName = await ReadErrorNameAsync(response, cancellationToken);
                var transient = status == 408 || status >= 500 ||
                    (status == 429 && errorName == "rate_limit_exceeded") ||
                    (status == 409 && errorName == "concurrent_idempotent_requests");

                retryDelay = response.Headers.RetryAfter?.Delta ??
                    (response.Headers.RetryAfter?.Date is DateTimeOffset retryAt
                        ? retryAt - DateTimeOffset.UtcNow
                        : TimeSpan.FromSeconds(1));
                if (retryDelay < TimeSpan.FromSeconds(1))
                    retryDelay = TimeSpan.FromSeconds(1);

                _logger.LogWarning(
                    "Resend rejected email. Type: {MessageType}, UserId: {UserId}, RequestId: {RequestId}, HTTP: {StatusCode}, Error: {ErrorName}",
                    messageType, userId, idempotencyKey, status, errorName);

                if (!transient || attempt == maxAttempts || retryDelay > TimeSpan.FromSeconds(3))
                {
                    throw new InvalidOperationException($"Resend rejected email (HTTP {status}, {errorName}).");
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Resend request timed out. Type: {MessageType}, RequestId: {RequestId}, Attempt: {Attempt}",
                    messageType, idempotencyKey, attempt);
                if (attempt == maxAttempts)
                    throw new TimeoutException("Resend request timed out; delivery status is unknown.");
                retryDelay = TimeSpan.FromSeconds(1);
            }
            catch (HttpRequestException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _logger.LogWarning("Resend transport error. Type: {MessageType}, RequestId: {RequestId}, Attempt: {Attempt}",
                    messageType, idempotencyKey, attempt);
                if (attempt == maxAttempts)
                    throw new InvalidOperationException("Resend transport error; delivery status is unknown.");
                retryDelay = TimeSpan.FromSeconds(1);
            }

            await Task.Delay(retryDelay, cancellationToken);
        }
    }

    private static async Task<string> ReadErrorNameAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("name", out var name) &&
                name.ValueKind == JsonValueKind.String)
            {
                return name.GetString() switch
                {
                    "validation_error" => "validation_error",
                    "missing_api_key" => "missing_api_key",
                    "invalid_api_key" => "invalid_api_key",
                    "restricted_api_key" => "restricted_api_key",
                    "suspended_api_key" => "suspended_api_key",
                    "invalid_permission" => "invalid_permission",
                    "rate_limit_exceeded" => "rate_limit_exceeded",
                    "daily_quota_exceeded" => "daily_quota_exceeded",
                    "monthly_quota_exceeded" => "monthly_quota_exceeded",
                    "invalid_idempotency_key" => "invalid_idempotency_key",
                    "invalid_idempotent_request" => "invalid_idempotent_request",
                    "concurrent_idempotent_requests" => "concurrent_idempotent_requests",
                    "internal_server_error" => "internal_server_error",
                    "application_error" => "application_error",
                    "not_found" => "not_found",
                    _ => "unknown_error"
                };
            }
        }
        catch (JsonException)
        {
            // Some upstream failures return non-JSON responses.
        }

        return "unknown_error";
    }
}
