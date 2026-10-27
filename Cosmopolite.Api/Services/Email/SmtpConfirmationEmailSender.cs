using MailKit.Security;
using MimeKit;
using Microsoft.Extensions.Configuration;
using SmtpClient = MailKit.Net.Smtp.SmtpClient;

namespace Cosmopolite.Api.Services.Email;

public sealed class SmtpConfirmationEmailSender
{
    private readonly IConfiguration _configuration;

    public SmtpConfirmationEmailSender(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public async Task SendAsync(string email, Guid userId, string code, CancellationToken cancellationToken)
    {
        var smtp = _configuration.GetSection("Smtp");
        
        var host = smtp["Host"] ?? throw new InvalidOperationException("No SMTP host configured.");
        
        var port = smtp.GetValue<int>("Port");
        
        var fromEmail = smtp["FromEmail"] ?? throw new InvalidOperationException("No SMTP FromEmail configured.");
        
        var message = new MimeMessage();
        
        message.From.Add(new MailboxAddress(smtp["FromName"] ?? "Cosmopolite", fromEmail));
        
        message.To.Add(MailboxAddress.Parse(email));
        
        message.Subject = "Cosmopolite - e-mail address confirmation";
        
        
        var displayCode = code.Length == 6
            ? $"{code[..3]} {code[3..]}"
            : code;

        var safeCode = System.Net.WebUtility.HtmlEncode(displayCode);

        var body = new BodyBuilder
        {
            HtmlBody = $"""
                <!DOCTYPE html>
                <html lang="en">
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
                                    Make the world your story.
                                </p>

                                <div style="
                                    height:1px;
                                    background:#E8EAE5;
                                    margin:32px 0;">
                                </div>

                                <h2 style="
                                    color:#193D35;
                                    font-size:25px;">
                                    Your journey starts here.
                                </h2>

                                <p style="
                                    color:#567C68;
                                    font-size:15px;
                                    line-height:1.8;">
                                    Verify your email address
                                    to begin your journey.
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
                                        YOUR VERIFICATION CODE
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
                                    If you didn't create an account,
                                    you can safely ignore this email.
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
                Make the world your story.

                Your verification code: {code}

                If you didn't create an account,
                you can safely ignore this email.
                """
        };

        message.Body = body.ToMessageBody();

        
        using var client = new SmtpClient();
        
        await client.ConnectAsync(host, port, SecureSocketOptions.None, cancellationToken);
        
        await client.SendAsync(message, cancellationToken);
        
        await client.DisconnectAsync(true, cancellationToken);
    }
}