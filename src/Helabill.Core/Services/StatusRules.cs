using Helabill.Core.Models;

namespace Helabill.Core.Services;

/// <summary>Derives the status a document should show from its payments and dates.</summary>
public static class StatusRules
{
    public static IReadOnlyList<DocumentStatus> InvoiceStatuses { get; } = new[]
    {
        DocumentStatus.Draft, DocumentStatus.Sent, DocumentStatus.Viewed, DocumentStatus.Partial,
        DocumentStatus.Paid, DocumentStatus.Overdue, DocumentStatus.Void,
    };

    public static IReadOnlyList<DocumentStatus> EstimateStatuses { get; } = new[]
    {
        DocumentStatus.Draft, DocumentStatus.Sent, DocumentStatus.Viewed, DocumentStatus.Accepted,
        DocumentStatus.Declined, DocumentStatus.Converted, DocumentStatus.Expired,
    };

    /// <summary>
    /// Returns the status implied by money and dates. Manual states (Draft, Void, Accepted, Declined, Converted)
    /// are respected; Sent/Viewed/Partial/Paid/Overdue/Expired are recomputed.
    /// </summary>
    public static DocumentStatus Derive(Document doc, DateOnly today)
    {
        if (doc.Kind == DocumentKind.Invoice)
        {
            if (doc.Status is DocumentStatus.Draft or DocumentStatus.Void)
                return doc.Status;

            if (doc.Total > 0 && doc.AmountPaid >= doc.Total)
                return DocumentStatus.Paid;
            if (doc.Total <= 0 && doc.Status == DocumentStatus.Paid)
                return DocumentStatus.Paid;

            if (doc.DueDate is { } due && due < today)
                return DocumentStatus.Overdue;

            if (doc.AmountPaid > 0)
                return DocumentStatus.Partial;

            // Returning from Paid/Partial/Overdue (e.g. a payment was deleted or due date moved): fall back to Sent.
            return doc.Status is DocumentStatus.Viewed ? DocumentStatus.Viewed : DocumentStatus.Sent;
        }

        // Estimates
        if (doc.Status is DocumentStatus.Sent or DocumentStatus.Viewed or DocumentStatus.Expired)
        {
            if (doc.DueDate is { } validUntil && validUntil < today)
                return DocumentStatus.Expired;
            return doc.Status == DocumentStatus.Expired ? DocumentStatus.Sent : doc.Status;
        }
        return doc.Status;
    }

    public static bool IsOpenInvoice(Document doc) =>
        doc.Kind == DocumentKind.Invoice &&
        doc.Status is DocumentStatus.Sent or DocumentStatus.Viewed or DocumentStatus.Partial or DocumentStatus.Overdue;

    public static bool CanRecordPayment(Document doc) =>
        doc.Kind == DocumentKind.Invoice && doc.Status is not (DocumentStatus.Void) && doc.BalanceDue > 0;

    public static bool CanConvert(Document doc) =>
        doc.Kind == DocumentKind.Estimate && doc.Status is not (DocumentStatus.Converted or DocumentStatus.Declined);

    public static int DaysOverdue(Document doc, DateOnly today) =>
        doc.DueDate is { } due && due < today ? today.DayNumber - due.DayNumber : 0;
}
