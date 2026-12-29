using MailKit.Security;
using MimeKit;
using SmtpClient = MailKit.Net.Smtp.SmtpClient;
using System.Net;
using Cosmopolite.Api;
using Microsoft.Extensions.Localization;
using System.Globalization;

namespace Cosmopolite.Api.Services.Email;

public sealed class SmtpConfirmationEmailSender
{
    private readonly IConfiguration _configuration;
    private readonly IStringLocalizer<EmailMessages> _texts;

    public SmtpConfirmationEmailSender(IConfiguration configuration, IStringLocalizer<EmailMessages> texts)
    {
        _configuration = configuration;
        _texts = texts;
    }

    public async Task SendAsync(string email, Guid userId, string code, CancellationToken cancellationToken)
    {
        var smtp = _configuration.GetSection("Smtp");
        
        var fromEmail = smtp["FromEmail"] ?? throw new InvalidOperationException("No SMTP FromEmail configured.");
        
        var message = new MimeMessage();
        
        message.From.Add(new MailboxAddress(smtp["FromName"] ?? "Cosmopolite", fromEmail));
        
        message.To.Add(MailboxAddress.Parse(email));
        
        message.Subject = _texts["Verification.Subject"].Value;
        
        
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
        

        var body = new BodyBuilder
        {
            HtmlBody = $"""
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
                """,

            TextBody = $"""
                cosmopolite.
                {tagline}

                {codeText}

                {ignoreMessage}
                """
        };

        message.Body = body.ToMessageBody();

        await SendMessageAsync(message, cancellationToken);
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

        var smtp = _configuration.GetSection("Smtp");

        var fromEmail = smtp["FromEmail"]
            ?? throw new InvalidOperationException(
                "No SMTP FromEmail configured.");

        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(
            smtp["FromName"] ?? "Cosmopolite",
            fromEmail));

        message.To.Add(MailboxAddress.Parse(email));
        message.Subject = subject;

        var body = new BodyBuilder
        {
            TextBody = $"""
                cosmopolite.

                {heading}

                {description}

                {explanation}

                {linkText}:
                {link}

                {footer}
                """,

            HtmlBody = $"""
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
                """
        };

        message.Body = body.ToMessageBody();

        await SendMessageAsync(message, cancellationToken);
    }
    
    private async Task SendMessageAsync(
        MimeMessage message,
        CancellationToken cancellationToken)
    {
        var smtp = _configuration.GetSection("Smtp");

        var host = smtp["Host"]
                   ?? throw new InvalidOperationException(
                       "No SMTP host configured.");

        var port = smtp.GetValue<int>("Port", 587);

        var username = smtp["Username"];
        var password = smtp["Password"];

        var security = smtp.GetValue(
            "Security",
            SecureSocketOptions.StartTls);

        if (security != SecureSocketOptions.StartTls &&
            security != SecureSocketOptions.SslOnConnect &&
            security != SecureSocketOptions.None)
        {
            throw new InvalidOperationException(
                "Unsupported SMTP security mode.");
        }

        if (string.IsNullOrWhiteSpace(username) !=
            string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Incomplete SMTP credentials.");
        }

        if (security == SecureSocketOptions.None &&
            !string.IsNullOrWhiteSpace(username))
        {
            throw new InvalidOperationException(
                "SMTP authentication requires encryption.");
        }

        using var client = new SmtpClient
        {
            Timeout = 15000
        };

        await client.ConnectAsync(
            host,
            port,
            security,
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(username))
        {
            await client.AuthenticateAsync(
                username,
                password!,
                cancellationToken);
        }

        await client.SendAsync(
            message,
            cancellationToken);

        await client.DisconnectAsync(
            true,
            cancellationToken);
    }
}