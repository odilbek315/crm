using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Crm.Modules.Identity;

public interface IEmailSender
{
    Task Send(string to, string subject, string textBody, CancellationToken ct = default);
}

public sealed class SmtpOptions
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 1025;
    public bool UseTls { get; set; }
    public string? User { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "CRM <no-reply@localhost>";
}

public sealed class SmtpEmailSender(SmtpOptions o) : IEmailSender
{
    public async Task Send(string to, string subject, string textBody, CancellationToken ct = default)
    {
        var m = new MimeMessage();
        m.From.Add(MailboxAddress.Parse(o.From));
        m.To.Add(MailboxAddress.Parse(to));
        m.Subject = subject;
        m.Body = new TextPart("plain") { Text = textBody };
        using var c = new SmtpClient();
        await c.ConnectAsync(o.Host, o.Port, o.UseTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
        if (!string.IsNullOrEmpty(o.User)) await c.AuthenticateAsync(o.User, o.Password ?? "", ct);
        await c.SendAsync(new SendRequest(m), ct);
        await c.DisconnectAsync(true, ct);
    }
}
