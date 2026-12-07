using System.Globalization;
using System.Net;
using System.Net.Mail;
using Helabill.Core.Models;

namespace Helabill.Core.Services;

public sealed class SmtpSettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(FromAddress);
}

public sealed record EmailAttachment(string FileName, byte[] Data);

public sealed record EmailMessage(string To, string? Cc, string Subject, string Body, IReadOnlyList<EmailAttachment> Attachments);

public sealed class EmailService
{
    /// <summary>Fills {Placeholders} in subject/body templates.</summary>
    public static string ApplyTemplate(string template, Document doc, BusinessProfile business, Client? client)
    {
        var totals = DocumentCalculator.Calculate(doc);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Number"] = doc.Number,
            ["ClientName"] = client?.Name ?? doc.ClientName ?? "there",
            ["ClientCompany"] = client?.Company ?? "",
            ["BusinessName"] = business.Name,
            ["Total"] = Currencies.FormatMoney(totals.Total, doc.Currency),
            ["BalanceDue"] = Currencies.FormatMoney(totals.BalanceDue, doc.Currency),
            ["IssueDate"] = doc.IssueDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            ["DueDate"] = doc.DueDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "",
            ["DocumentType"] = doc.Kind.ToDisplay().ToLowerInvariant(),
        };
        foreach (var (key, value) in values)
            template = template.Replace("{" + key + "}", value, StringComparison.OrdinalIgnoreCase);
        return template;
    }

    public async Task SendAsync(SmtpSettings settings, EmailMessage message, CancellationToken ct = default)
    {
        if (!settings.IsConfigured)
            throw new ValidationException("Email sending is not set up. Add your SMTP details in Settings → Email.");

        using var mail = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, string.IsNullOrWhiteSpace(settings.FromName) ? null : settings.FromName),
            Subject = message.Subject,
            Body = message.Body,
            IsBodyHtml = false,
        };
        foreach (var to in SplitAddresses(message.To)) mail.To.Add(to);
        foreach (var cc in SplitAddresses(message.Cc)) mail.CC.Add(cc);
        if (mail.To.Count == 0) throw new ValidationException("Add at least one recipient.");

        var streams = new List<MemoryStream>();
        try
        {
            foreach (var a in message.Attachments)
            {
                var ms = new MemoryStream(a.Data);
                streams.Add(ms);
                mail.Attachments.Add(new System.Net.Mail.Attachment(ms, a.FileName));
            }

            using var client = new SmtpClient(settings.Host, settings.Port)
            {
                EnableSsl = settings.UseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Credentials = string.IsNullOrWhiteSpace(settings.UserName) ? null : new NetworkCredential(settings.UserName, settings.Password),
                Timeout = 30_000,
            };
            await client.SendMailAsync(mail, ct).ConfigureAwait(false);
        }
        finally
        {
            foreach (var s in streams) s.Dispose();
        }
    }

    public static IEnumerable<string> SplitAddresses(string? list) =>
        string.IsNullOrWhiteSpace(list)
            ? Enumerable.Empty<string>()
            : list.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Builds a mailto: URI for the default mail client (attachments must be added by the user).</summary>
    public static string BuildMailto(string to, string subject, string body) =>
        $"mailto:{Uri.EscapeDataString(to)}?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}";
}
