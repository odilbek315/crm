namespace Crm.SharedKernel;

/// <summary>Xat yuborish. SMTP amalga oshirishi Identity modulida.</summary>
public interface IEmailSender
{
    Task Send(string to, string subject, string textBody, CancellationToken ct = default);
}
