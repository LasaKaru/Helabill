namespace Helabill.Core.Models;

public sealed class BusinessProfile
{
    public long Id { get; set; }
    public string Name { get; set; } = "My Business";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Website { get; set; }
    public string? Address { get; set; }
    public string? TaxId { get; set; }
    public byte[]? Logo { get; set; }
    public string? BankDetails { get; set; }
    public string? PaymentInstructions { get; set; }
    public string DefaultCurrency { get; set; } = "LKR";
    public int DefaultPaymentTermsDays { get; set; } = 14;
    public int DefaultEstimateValidityDays { get; set; } = 30;
    public string InvoicePrefix { get; set; } = "INV-";
    public int NextInvoiceNumber { get; set; } = 1;
    public string EstimatePrefix { get; set; } = "EST-";
    public int NextEstimateNumber { get; set; } = 1;
    public int NumberPadding { get; set; } = 4;
    public DocumentTemplate DefaultTemplate { get; set; } = DocumentTemplate.Modern;
    public string BrandColor { get; set; } = "#4F46E5";
    public string? DefaultNotes { get; set; } = "Thank you for your business!";
    public string? DefaultTerms { get; set; }
    public string? DefaultLateFeeNote { get; set; }
    public bool PricesIncludeTax { get; set; }
    public string EmailInvoiceSubject { get; set; } = "Invoice {Number} from {BusinessName}";
    public string EmailInvoiceBody { get; set; } =
        "Hi {ClientName},\n\nPlease find attached invoice {Number} for {Total}, due on {DueDate}.\n\nThank you,\n{BusinessName}";
    public string EmailEstimateSubject { get; set; } = "Estimate {Number} from {BusinessName}";
    public string EmailEstimateBody { get; set; } =
        "Hi {ClientName},\n\nPlease find attached estimate {Number} for {Total}, valid until {DueDate}.\n\nKind regards,\n{BusinessName}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public override string ToString() => Name;
}

public sealed class Client
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public string Name { get; set; } = "";
    public string? Company { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? TaxId { get; set; }
    public string? Notes { get; set; }
    /// <summary>Comma separated tags.</summary>
    public string? Tags { get; set; }
    public string? Currency { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public string DisplayName => string.IsNullOrWhiteSpace(Company) ? Name : $"{Name} · {Company}";

    public IReadOnlyList<string> TagList =>
        string.IsNullOrWhiteSpace(Tags)
            ? Array.Empty<string>()
            : Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public override string ToString() => DisplayName;

    public Client Clone() => (Client)MemberwiseClone();
}

public sealed class TaxRate
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Percentage, e.g. 18 for 18%.</summary>
    public decimal Rate { get; set; }
    public bool IsDefault { get; set; }

    public string Display => $"{Name} ({Rate:0.##}%)";
    public override string ToString() => Display;
}

public sealed class Product
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public decimal UnitPrice { get; set; }
    public string? Unit { get; set; }
    public string? Category { get; set; }
    public long? TaxRateId { get; set; }
    public bool IsArchived { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Product Clone() => (Product)MemberwiseClone();
    public override string ToString() => Name;
}

public sealed class LineItem
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public int SortOrder { get; set; }
    public long? ProductId { get; set; }
    public string Description { get; set; } = "";
    public string? Details { get; set; }
    public decimal Quantity { get; set; } = 1;
    public string? Unit { get; set; }
    public decimal UnitPrice { get; set; }
    /// <summary>Line discount in percent (0–100).</summary>
    public decimal DiscountPercent { get; set; }
    /// <summary>Tax snapshot: name and percentage are copied so later rate edits never change old invoices.</summary>
    public string? TaxName { get; set; }
    public decimal TaxRate { get; set; }

    public LineItem Clone() => (LineItem)MemberwiseClone();
}

public sealed class Payment
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; } = PaymentMethod.BankTransfer;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Attachment
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public string FileName { get; set; } = "";
    public long Size { get; set; }
    public byte[]? Data { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>An invoice or an estimate.</summary>
public sealed class Document
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public DocumentKind Kind { get; set; }
    public string Number { get; set; } = "";
    public long? ClientId { get; set; }
    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public DateOnly IssueDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    /// <summary>Due date for invoices; "valid until" for estimates.</summary>
    public DateOnly? DueDate { get; set; }
    public string Currency { get; set; } = "LKR";
    public string? Reference { get; set; }
    public string? Title { get; set; }
    public string? Notes { get; set; }
    public string? Terms { get; set; }
    public string? LateFeeNote { get; set; }
    public DiscountType DiscountType { get; set; } = DiscountType.Percent;
    public decimal DiscountValue { get; set; }
    public bool TaxInclusive { get; set; }
    public DocumentTemplate Template { get; set; } = DocumentTemplate.Modern;
    public string? AccentColor { get; set; }
    public long? ConvertedFromId { get; set; }
    public long? ConvertedToId { get; set; }
    public int Version { get; set; } = 1;
    public DateTime? SentAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Cached totals (recomputed on every save) so lists and dashboards never load line items.
    public decimal Subtotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal BalanceDue => Math.Max(0, Total - AmountPaid);

    // Joined / loaded data
    public string? ClientName { get; set; }
    public List<LineItem> Lines { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
    public List<Attachment> Attachments { get; set; } = new();

    public bool IsInvoice => Kind == DocumentKind.Invoice;

    public Document Clone()
    {
        var copy = (Document)MemberwiseClone();
        copy.Lines = Lines.Select(l => l.Clone()).ToList();
        copy.Payments = Payments.ToList();
        copy.Attachments = Attachments.ToList();
        return copy;
    }
}

public sealed class DocumentRevision
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public int Version { get; set; }
    public DateTime CreatedAt { get; set; }
    public string SnapshotJson { get; set; } = "";
    public decimal Total { get; set; }
}

public sealed class Activity
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public ActivityType Type { get; set; }
    public string Message { get; set; } = "";
    public long? DocumentId { get; set; }
    public long? ClientId { get; set; }
}
