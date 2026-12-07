using System.IO;
using Helabill.App.ViewModels;
using Helabill.App.ViewModels.Dialogs;
using Helabill.Core.Data;
using Helabill.Core.Models;
using Helabill.Core.Pdf;
using Helabill.Core.Services;

namespace Helabill.App.Services;

/// <summary>
/// Document actions shared by the editor, lists, client page and dashboard: payments, PDF, print and email.
/// </summary>
public sealed class DocumentActions
{
    private readonly PageContext _ctx;
    private readonly DocumentRepository _documents;
    private readonly ClientRepository _clients;
    private readonly EmailService _email;
    private readonly SmtpSettingsStore _smtp;
    private readonly PrintService _print;

    public DocumentActions(PageContext ctx, DocumentRepository documents, ClientRepository clients, EmailService email,
        SmtpSettingsStore smtp, PrintService print)
    {
        _ctx = ctx;
        _documents = documents;
        _clients = clients;
        _email = email;
        _smtp = smtp;
        _print = print;
    }

    /// <summary>Raised while a long-running document task (PDF, email) runs: (isBusy, message).</summary>
    public event Action<bool, string>? BusyChanged;

    public PdfInput BuildInput(Document doc)
    {
        var client = doc.ClientId is long id ? _clients.Get(id) : null;
        return new PdfInput(doc, _ctx.State.Business, client);
    }

    private async Task<T> Busy<T>(string message, Func<T> work)
    {
        BusyChanged?.Invoke(true, message);
        try
        {
            // Keep the overlay visible long enough to read; never feels like a flash.
            var task = Task.Run(work);
            await Task.WhenAll(task, Task.Delay(450));
            return task.Result;
        }
        finally
        {
            BusyChanged?.Invoke(false, "");
        }
    }

    public async Task<Document?> RecordPaymentAsync(long documentId)
    {
        var doc = _documents.Get(documentId);
        if (doc is null) return null;
        if (!StatusRules.CanRecordPayment(doc))
        {
            _ctx.Toasts.Info(doc.BalanceDue <= 0 ? "This invoice is already fully paid." : "Payments can't be recorded for this document.");
            return null;
        }

        var dialog = new RecordPaymentDialogViewModel(doc);
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return null;

        Document? updated = null;
        _ctx.Try(() => updated = _ctx.Documents.RecordPayment(dialog.ToPayment()));
        if (updated is null) return null;

        _ctx.Toasts.Success(updated.Status == DocumentStatus.Paid
            ? $"{updated.Number} is paid in full"
            : $"Payment of {Currencies.FormatMoney(dialog.Amount, doc.Currency)} recorded");
        _ctx.State.NotifyDataChanged();
        return updated;
    }

    public async Task DownloadPdfAsync(Document doc)
    {
        var input = BuildInput(doc);
        var fileName = DocumentPdfRenderer.SuggestedFileName(doc, input.Client);
        var path = _ctx.Files.SaveFile("Save PDF", fileName, "PDF document (*.pdf)|*.pdf", ".pdf");
        if (path is null) return;

        await _ctx.TryAsync(async () =>
        {
            var bytes = await Busy("Generating PDF…", () => DocumentPdfRenderer.GeneratePdf(input));
            await File.WriteAllBytesAsync(path, bytes);
            _ctx.Toasts.Show($"Saved {Path.GetFileName(path)}", ToastKind.Success, "Open", () => _ctx.Shell.Open(path));
        });
    }

    public async Task OpenPdfAsync(Document doc)
    {
        await _ctx.TryAsync(async () =>
        {
            var input = BuildInput(doc);
            var bytes = await Busy("Generating PDF…", () => DocumentPdfRenderer.GeneratePdf(input));
            _ctx.Shell.Open(_ctx.Shell.WriteTemp(DocumentPdfRenderer.SuggestedFileName(doc, input.Client), bytes));
        });
    }

    public async Task PrintAsync(Document doc)
    {
        await _ctx.TryAsync(async () =>
        {
            var input = BuildInput(doc);
            var pages = await Busy("Preparing to print…", () => DocumentPdfRenderer.RenderImages(input, 200));
            if (_print.Print(pages, $"{doc.Kind.ToDisplay()} {doc.Number}"))
                _ctx.Toasts.Success("Sent to printer");
        });
    }

    /// <summary>Opens the send dialog. Returns true when the document was sent (or handed to the mail app).</summary>
    public async Task<bool> SendAsync(Document doc, bool reminder = false)
    {
        doc = _documents.Get(doc.Id) ?? doc;
        var business = _ctx.State.Business;
        var client = doc.ClientId is long id ? _clients.Get(id) : null;
        var smtp = _smtp.Load();

        var subjectTemplate = doc.IsInvoice ? business.EmailInvoiceSubject : business.EmailEstimateSubject;
        var bodyTemplate = doc.IsInvoice ? business.EmailInvoiceBody : business.EmailEstimateBody;
        if (reminder)
        {
            subjectTemplate = "Reminder: invoice {Number} is overdue";
            bodyTemplate = "Hi {ClientName},\n\nThis is a friendly reminder that invoice {Number} for {BalanceDue} was due on {DueDate}. " +
                           "If you've already paid, thank you and please ignore this message.\n\nKind regards,\n{BusinessName}";
        }

        var pdfName = DocumentPdfRenderer.SuggestedFileName(doc, client);
        var dialog = new SendDocumentDialogViewModel(doc, client?.Email ?? "",
            EmailService.ApplyTemplate(subjectTemplate, doc, business, client),
            EmailService.ApplyTemplate(bodyTemplate, doc, business, client),
            smtp.IsConfigured, pdfName)
        {
            MarkAsSent = !reminder && doc.Status is DocumentStatus.Draft,
        };
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return false;

        var ok = await _ctx.TryAsync(async () =>
        {
            var input = BuildInput(doc);
            var pdf = await Busy("Generating PDF…", () => DocumentPdfRenderer.GeneratePdf(input));

            if (dialog.UseSmtp)
            {
                var attachments = new List<EmailAttachment> { new(pdfName, pdf) };
                if (dialog.AttachExtras)
                {
                    foreach (var a in doc.Attachments)
                        if (_documents.GetAttachmentData(a.Id) is { } data) attachments.Add(new EmailAttachment(a.FileName, data));
                }
                await BusyAsync("Sending email…", () => _email.SendAsync(smtp,
                    new EmailMessage(dialog.To, dialog.Cc, dialog.Subject, dialog.Body, attachments)));
                _ctx.Toasts.Success($"Email sent to {dialog.To}");
            }
            else
            {
                var path = _ctx.Shell.WriteTemp(pdfName, pdf);
                _ctx.Shell.Open(EmailService.BuildMailto(dialog.To, dialog.Subject, dialog.Body));
                _ctx.Shell.RevealInExplorer(path);
                _ctx.Toasts.Info("Your mail app is open — drag the highlighted PDF into the message to attach it.");
            }
        });
        if (!ok) return false;

        if (dialog.MarkAsSent || doc.Status == DocumentStatus.Draft)
            _ctx.Try(() => _ctx.Documents.MarkSent(doc.Id));
        _ctx.State.NotifyDataChanged();
        return true;
    }

    private async Task BusyAsync(string message, Func<Task> work)
    {
        BusyChanged?.Invoke(true, message);
        try { await work(); }
        finally { BusyChanged?.Invoke(false, ""); }
    }

    /// <summary>Deletes with an Undo toast.</summary>
    public async Task<bool> DeleteAsync(Document doc)
    {
        var what = $"{doc.Kind.ToDisplay().ToLowerInvariant()} {doc.Number}";
        var warning = doc.AmountPaid > 0 ? " It has recorded payments, which will be hidden from reports too." : "";
        if (!await _ctx.Dialogs.ConfirmAsync($"Delete {what}?", $"You can undo this right after.{warning}", "Delete", destructive: true))
            return false;
        if (!_ctx.Try(() => _ctx.Documents.Delete(doc))) return false;
        _ctx.State.NotifyDataChanged();
        _ctx.Toasts.WithUndo($"Deleted {what}", () =>
        {
            _ctx.Documents.Restore(doc);
            _ctx.State.NotifyDataChanged();
            _ctx.Toasts.Success($"Restored {what}");
        });
        return true;
    }
}
