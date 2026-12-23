using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Tapori.Domain;

namespace Tapori.Services;

public sealed class ClinicMail(IConfiguration configuration, ILogger<ClinicMail> logger)
{
    private readonly IConfigurationSection email = configuration.GetSection("Email");

    private string Required(string name) =>
        !string.IsNullOrWhiteSpace(email[name]) ? email[name]! : throw new RuleViolation("emailFailed");

    private async Task Send(string recipient, string subject, string body)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(Required("From")));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var smtp = new SmtpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            await smtp.ConnectAsync(Required("Host"), email.GetValue<int>("Port"), SecureSocketOptions.StartTls, timeout.Token);
            string? username = email["Username"];
            if (!string.IsNullOrWhiteSpace(username))
                await smtp.AuthenticateAsync(username, Required("Password"), timeout.Token);
            await smtp.SendAsync(message, timeout.Token);
            await smtp.DisconnectAsync(true, timeout.Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning("SMTP delivery failed ({FailureType}).", ex.GetType().Name);
            throw new RuleViolation("emailFailed");
        }
    }

    public async Task AccountLink(Account user, bool verify, string path, string token)
    {
        var root = new Uri(Required("BaseUrl").TrimEnd('/') + "/");
        string link = new Uri(root, path.TrimStart('/') + "?token=" + Uri.EscapeDataString(token)).AbsoluteUri;
        bool spanish = user.Language == "es";
        string subject = verify
            ? (spanish ? "Verifica tu correo" : "Verify your email")
            : (spanish ? "Restablece tu contraseña" : "Reset your password");
        string instruction = spanish
            ? "Elige una contraseña con este enlace. Caduca en una hora."
            : "Use this link to choose a password. It expires in one hour.";
        await Send(user.Email, $"Tapori · {subject}", $"{subject}\n\n{instruction}\n\n{link}");
    }

    public async Task SecurityAlert(string address)
    {
        string recipients = email["AlertRecipients"] ?? email["To"] ?? "";
        foreach (var recipient in recipients.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                await Send(recipient, "Tapori · Login alert",
                    $"There have been 20 failed sign-in attempts for {address} in the last 24 hours.");
            }
            catch (RuleViolation)
            {
                // A failed notification must not undo the committed lockout.
            }
        }
    }

    public async Task RequestCancellation(Account sender, Appointment visit, IEnumerable<Account> managers)
    {
        bool deliveryFailed = false;
        foreach (var manager in managers.Where(u => u.Active && u.Roles.Contains(Roles.Manager)))
        {
            bool spanish = manager.Language == "es";
            string subject = spanish ? "Solicitud de cancelación" : "Cancellation request";
            string note = spanish ? "solicita cancelar la cita del" : "requests cancellation of the appointment on";
            try
            {
                await Send(manager.Email, $"Tapori · {subject}",
                    $"{sender.Email} {note} {visit.Start():yyyy-MM-dd HH:mm}.\n\nTapori · {visit.Uid:N}");
            }
            catch (RuleViolation)
            {
                deliveryFailed = true;
            }
        }
        if (deliveryFailed)
            throw new RuleViolation("emailFailed");
    }
}
