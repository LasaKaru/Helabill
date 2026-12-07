namespace Helabill.Core.Models;

/// <summary>Invoices and estimates share one editor, one table and one pipeline.</summary>
public enum DocumentKind
{
    Invoice = 0,
    Estimate = 1,
}

/// <summary>
/// Lifecycle status. Invoices use Draft → Sent → Viewed → Partial → Paid (+ Overdue, Void).
/// Estimates use Draft → Sent → Viewed → Accepted / Declined → Converted (+ Expired).
/// </summary>
public enum DocumentStatus
{
    Draft = 0,
    Sent = 1,
    Viewed = 2,
    Partial = 3,
    Paid = 4,
    Overdue = 5,
    Void = 6,
    Accepted = 10,
    Declined = 11,
    Converted = 12,
    Expired = 13,
}

public enum DiscountType
{
    Percent = 0,
    Fixed = 1,
}

public enum PaymentMethod
{
    BankTransfer = 0,
    Cash = 1,
    Card = 2,
    Cheque = 3,
    OnlinePayment = 4,
    Other = 9,
}

public enum ActivityType
{
    Created = 0,
    Updated = 1,
    Sent = 2,
    Viewed = 3,
    PaymentRecorded = 4,
    StatusChanged = 5,
    Converted = 6,
    Deleted = 7,
    Restored = 8,
    ClientAdded = 9,
    Backup = 10,
}

public enum DocumentTemplate
{
    Modern = 0,
    Classic = 1,
    Minimal = 2,
    Bold = 3,
}

public static class EnumText
{
    public static string ToDisplay(this DocumentStatus status) => status switch
    {
        DocumentStatus.Draft => "Draft",
        DocumentStatus.Sent => "Sent",
        DocumentStatus.Viewed => "Viewed",
        DocumentStatus.Partial => "Partial",
        DocumentStatus.Paid => "Paid",
        DocumentStatus.Overdue => "Overdue",
        DocumentStatus.Void => "Void",
        DocumentStatus.Accepted => "Accepted",
        DocumentStatus.Declined => "Declined",
        DocumentStatus.Converted => "Converted",
        DocumentStatus.Expired => "Expired",
        _ => status.ToString(),
    };

    public static string ToDisplay(this PaymentMethod method) => method switch
    {
        PaymentMethod.BankTransfer => "Bank transfer",
        PaymentMethod.Cash => "Cash",
        PaymentMethod.Card => "Card",
        PaymentMethod.Cheque => "Cheque",
        PaymentMethod.OnlinePayment => "Online payment",
        _ => "Other",
    };

    public static string ToDisplay(this DocumentKind kind) => kind == DocumentKind.Invoice ? "Invoice" : "Estimate";
}
