using System.Text.Json;
using Helabill.Core.Data;
using Helabill.Core.Models;

namespace Helabill.Core.Services;

/// <summary>
/// Document workflow: numbering, saving with totals, status transitions, payments, conversion and revisions.
/// Every multi-step change runs in a single SQLite transaction.
/// </summary>
public sealed class DocumentService
{
    private readonly Database _db;
    private readonly DocumentRepository _documents;
    private readonly BusinessRepository _businesses;
    private readonly ActivityRepository _activity;
    private readonly Func<DateOnly> _today;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public DocumentService(Database db, DocumentRepository documents, BusinessRepository businesses, ActivityRepository activity,
        Func<DateOnly>? today = null)
    {
        _db = db;
        _documents = documents;
        _businesses = businesses;
        _activity = activity;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Today));
    }

    public DateOnly Today => _today();

    /// <summary>The number the next document would get (display only; reserved on first save).</summary>
    public string PeekNumber(BusinessProfile business, DocumentKind kind) => kind == DocumentKind.Invoice
        ? BusinessRepository.Format(business.InvoicePrefix, business.NextInvoiceNumber, business.NumberPadding)
        : BusinessRepository.Format(business.EstimatePrefix, business.NextEstimateNumber, business.NumberPadding);

    public Document CreateNew(BusinessProfile business, DocumentKind kind, Client? client = null)
    {
        var today = Today;
        return new Document
        {
            BusinessId = business.Id,
            Kind = kind,
            Number = PeekNumber(business, kind),
            ClientId = client?.Id,
            ClientName = client?.DisplayName,
            Status = DocumentStatus.Draft,
            IssueDate = today,
            DueDate = today.AddDays(kind == DocumentKind.Invoice ? business.DefaultPaymentTermsDays : business.DefaultEstimateValidityDays),
            Currency = client?.Currency ?? business.DefaultCurrency,
            Notes = business.DefaultNotes,
            Terms = business.DefaultTerms,
            LateFeeNote = kind == DocumentKind.Invoice ? business.DefaultLateFeeNote : null,
            TaxInclusive = business.PricesIncludeTax,
            Template = business.DefaultTemplate,
            AccentColor = business.BrandColor,
        };
    }

    /// <summary>
    /// Saves the document. When <paramref name="autoNumber"/> is true and the document is new, the number is reserved
    /// from the business counter (skipping numbers already in use).
    /// </summary>
    public Document Save(Document doc, bool autoNumber = true)
    {
        if (doc.BusinessId == 0) throw new InvalidOperationException("Document has no business.");
        Validate(doc);

        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        var isNew = doc.Id == 0;

        if (isNew && (autoNumber || string.IsNullOrWhiteSpace(doc.Number)))
            doc.Number = _businesses.ReserveNumber(doc.BusinessId, doc.Kind, c, tx);
        else
            EnsureUniqueNumber(doc, c, tx);

        if (!isNew)
        {
            // Payments are owned by the payment workflow; never trust the editor's copy.
            doc.Payments = Data.Database.Query(c, "SELECT Amount FROM Payments WHERE DocumentId = $id",
                r => new Payment { Amount = r.Dec("Amount") }, tx, ("$id", doc.Id));
        }

        DocumentCalculator.ApplyTotals(doc);
        doc.Status = StatusRules.Derive(doc, Today);
        if (doc.Status == DocumentStatus.Paid) doc.PaidAt ??= DateTime.UtcNow;

        string? previousSnapshot = null;
        if (!isNew && doc.Kind == DocumentKind.Estimate)
        {
            previousSnapshot = Data.Database.Scalar(c,
                "SELECT SnapshotJson FROM DocumentRevisions WHERE DocumentId = $d ORDER BY Version DESC LIMIT 1", tx, ("$d", doc.Id)) as string;
        }

        var snapshot = doc.Kind == DocumentKind.Estimate ? Snapshot(doc) : null;
        if (snapshot is not null && previousSnapshot is not null && !SameContent(previousSnapshot, snapshot))
        {
            doc.Version++;
            snapshot = Snapshot(doc);
        }

        _documents.Save(doc, c, tx);

        if (snapshot is not null && (previousSnapshot is null || !SameContent(previousSnapshot, snapshot)))
        {
            _documents.AddRevision(new DocumentRevision
            {
                DocumentId = doc.Id, Version = doc.Version, CreatedAt = DateTime.UtcNow, Total = doc.Total, SnapshotJson = Snapshot(doc),
            }, c, tx);
        }

        tx.Commit();

        _activity.Add(doc.BusinessId, isNew ? ActivityType.Created : ActivityType.Updated,
            $"{doc.Kind.ToDisplay()} {doc.Number} {(isNew ? "created" : "updated")}", doc.Id, doc.ClientId);
        return doc;
    }

    private static void Validate(Document doc)
    {
        if (doc.Lines.Any(l => l.Quantity < 0))
            throw new ValidationException("Quantities cannot be negative.");
        if (doc.DueDate is { } due && due < doc.IssueDate)
            throw new ValidationException(doc.IsInvoice ? "The due date is before the issue date." : "The validity date is before the issue date.");
        if (string.IsNullOrWhiteSpace(doc.Currency))
            throw new ValidationException("Choose a currency.");
    }

    private static void EnsureUniqueNumber(Document doc, Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        if (string.IsNullOrWhiteSpace(doc.Number))
            throw new ValidationException("The document number cannot be empty.");
        var clash = Convert.ToInt64(Data.Database.Scalar(c,
            "SELECT COUNT(*) FROM Documents WHERE BusinessId = $b AND Kind = $k AND Number = $n AND Id <> $id", tx,
            ("$b", doc.BusinessId), ("$k", doc.Kind), ("$n", doc.Number.Trim()), ("$id", doc.Id)));
        if (clash > 0)
            throw new ValidationException($"Another {doc.Kind.ToDisplay().ToLowerInvariant()} already uses number {doc.Number}.");
        doc.Number = doc.Number.Trim();
    }

    // ---- status transitions --------------------------------------------------------------------------------

    public Document MarkSent(long id) => Transition(id, d =>
    {
        if (d.Status is DocumentStatus.Draft or DocumentStatus.Expired) d.Status = DocumentStatus.Sent;
        d.SentAt ??= DateTime.UtcNow;
    }, ActivityType.Sent, "sent");

    public Document MarkViewed(long id) => Transition(id, d =>
    {
        if (d.Status is DocumentStatus.Draft or DocumentStatus.Sent) d.Status = DocumentStatus.Viewed;
        d.SentAt ??= DateTime.UtcNow;
    }, ActivityType.Viewed, "marked as viewed");

    public Document MarkAccepted(long id) => Transition(id, d => RequireEstimate(d, DocumentStatus.Accepted), ActivityType.StatusChanged, "accepted");

    public Document MarkDeclined(long id) => Transition(id, d => RequireEstimate(d, DocumentStatus.Declined), ActivityType.StatusChanged, "declined");

    public Document MarkVoid(long id) => Transition(id, d =>
    {
        if (!d.IsInvoice) throw new ValidationException("Only invoices can be voided.");
        d.Status = DocumentStatus.Void;
    }, ActivityType.StatusChanged, "voided");

    public Document RevertToDraft(long id) => Transition(id, d =>
    {
        if (d.AmountPaid > 0) throw new ValidationException("Remove the recorded payments before reverting to draft.");
        d.Status = DocumentStatus.Draft;
        d.SentAt = null;
    }, ActivityType.StatusChanged, "reverted to draft");

    /// <summary>Marks an invoice fully paid by recording a payment for the remaining balance.</summary>
    public Document MarkPaid(long id, PaymentMethod method = PaymentMethod.BankTransfer)
    {
        var doc = _documents.Get(id) ?? throw new ValidationException("Document not found.");
        if (doc.BalanceDue <= 0) return doc;
        return RecordPayment(new Payment { DocumentId = id, Amount = doc.BalanceDue, Method = method, Date = Today });
    }

    private static void RequireEstimate(Document d, DocumentStatus status)
    {
        if (d.IsInvoice) throw new ValidationException("Only estimates can be accepted or declined.");
        if (d.Status == DocumentStatus.Converted) throw new ValidationException("This estimate was already converted to an invoice.");
        d.Status = status;
    }

    private Document Transition(long id, Action<Document> change, ActivityType type, string verb)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        var doc = LoadForUpdate(id, c, tx);
        var before = doc.Status;
        change(doc);
        doc.Status = StatusRules.Derive(doc, Today);
        _documents.UpdateStatus(doc, c, tx);
        tx.Commit();
        if (before != doc.Status || type == ActivityType.Sent)
            _activity.Add(doc.BusinessId, type, $"{doc.Kind.ToDisplay()} {doc.Number} {verb}", doc.Id, doc.ClientId);
        return _documents.Get(id)!;
    }

    private static Document LoadForUpdate(long id, Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx) =>
        Data.Database.Query(c, "SELECT * FROM Documents WHERE Id = $id", DocumentRepository.MapHeader, tx, ("$id", id)).FirstOrDefault()
        ?? throw new ValidationException("Document not found.");

    // ---- payments ------------------------------------------------------------------------------------------

    public Document RecordPayment(Payment payment)
    {
        if (payment.Amount <= 0) throw new ValidationException("The payment amount must be greater than zero.");

        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        var doc = LoadForUpdate(payment.DocumentId, c, tx);
        if (!doc.IsInvoice) throw new ValidationException("Payments can only be recorded against invoices.");
        if (doc.Status == DocumentStatus.Void) throw new ValidationException("This invoice is void.");

        payment.Amount = Currencies.Round(payment.Amount, doc.Currency);
        _documents.InsertPayment(payment, c, tx);
        RecalculatePaid(doc, c, tx);
        if (doc.Status == DocumentStatus.Draft) doc.Status = DocumentStatus.Sent; // a paid draft has clearly been issued
        doc.Status = StatusRules.Derive(doc, Today);
        doc.PaidAt = doc.Status == DocumentStatus.Paid ? LastPaymentAt(doc.Id, c, tx) : null;
        doc.SentAt ??= DateTime.UtcNow;
        _documents.UpdateStatus(doc, c, tx);
        tx.Commit();

        _activity.Add(doc.BusinessId, ActivityType.PaymentRecorded,
            $"Payment of {Currencies.FormatMoney(payment.Amount, doc.Currency)} recorded for {doc.Number}", doc.Id, doc.ClientId);
        return _documents.Get(doc.Id)!;
    }

    public Document DeletePayment(long documentId, long paymentId)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        var doc = LoadForUpdate(documentId, c, tx);
        _documents.DeletePayment(paymentId, c, tx);
        RecalculatePaid(doc, c, tx);
        doc.Status = StatusRules.Derive(doc, Today);
        doc.PaidAt = doc.Status == DocumentStatus.Paid ? LastPaymentAt(doc.Id, c, tx) : null;
        _documents.UpdateStatus(doc, c, tx);
        tx.Commit();
        return _documents.Get(documentId)!;
    }

    /// <summary>When an invoice became fully paid: the date of its latest payment (midday local time, so the date never shifts).</summary>
    private static DateTime LastPaymentAt(long documentId, Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        var latest = Data.Database.Scalar(c, "SELECT MAX(Date) FROM Payments WHERE DocumentId = $id", tx, ("$id", documentId)) as string;
        return DateOnly.TryParseExact(latest, "yyyy-MM-dd", out var d)
            ? DateTime.SpecifyKind(d.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Local).ToUniversalTime()
            : DateTime.UtcNow;
    }

    private static void RecalculatePaid(Document doc, Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        doc.AmountPaid = Data.Database.Query(c, "SELECT Amount FROM Payments WHERE DocumentId = $id", r => r.Dec("Amount"), tx, ("$id", doc.Id)).Sum();
    }

    // ---- conversion / duplication --------------------------------------------------------------------------

    public Document ConvertToInvoice(long estimateId, BusinessProfile business)
    {
        var estimate = _documents.Get(estimateId) ?? throw new ValidationException("Estimate not found.");
        if (!StatusRules.CanConvert(estimate))
            throw new ValidationException(estimate.Status == DocumentStatus.Converted
                ? "This estimate was already converted."
                : "Declined estimates cannot be converted.");

        var invoice = CopyAsNew(estimate, business, DocumentKind.Invoice);
        invoice.ConvertedFromId = estimate.Id;
        invoice.Title = estimate.Title;
        invoice.Reference = string.IsNullOrWhiteSpace(estimate.Reference) ? estimate.Number : estimate.Reference;
        Save(invoice);

        using (var c = _db.Open())
        using (var tx = c.BeginTransaction())
        {
            var est = LoadForUpdate(estimateId, c, tx);
            est.Status = DocumentStatus.Converted;
            est.ConvertedToId = invoice.Id;
            _documents.UpdateStatus(est, c, tx);
            tx.Commit();
        }

        _activity.Add(business.Id, ActivityType.Converted, $"Estimate {estimate.Number} converted to invoice {invoice.Number}", invoice.Id, invoice.ClientId);
        return _documents.Get(invoice.Id)!;
    }

    public Document Duplicate(long id, BusinessProfile business)
    {
        var source = _documents.Get(id) ?? throw new ValidationException("Document not found.");
        var copy = CopyAsNew(source, business, source.Kind);
        copy.Title = source.Title;
        copy.Reference = source.Reference;
        return Save(copy);
    }

    private Document CopyAsNew(Document source, BusinessProfile business, DocumentKind kind)
    {
        var today = Today;
        var span = source.DueDate is { } due ? due.DayNumber - source.IssueDate.DayNumber : (kind == DocumentKind.Invoice ? business.DefaultPaymentTermsDays : business.DefaultEstimateValidityDays);
        if (source.Kind != kind)
            span = kind == DocumentKind.Invoice ? business.DefaultPaymentTermsDays : business.DefaultEstimateValidityDays;

        return new Document
        {
            BusinessId = business.Id,
            Kind = kind,
            ClientId = source.ClientId,
            ClientName = source.ClientName,
            Status = DocumentStatus.Draft,
            IssueDate = today,
            DueDate = today.AddDays(Math.Max(0, span)),
            Currency = source.Currency,
            Notes = source.Notes,
            Terms = source.Terms,
            LateFeeNote = kind == DocumentKind.Invoice ? (source.LateFeeNote ?? business.DefaultLateFeeNote) : null,
            DiscountType = source.DiscountType,
            DiscountValue = source.DiscountValue,
            TaxInclusive = source.TaxInclusive,
            Template = source.Template,
            AccentColor = source.AccentColor,
            Lines = source.Lines.Select(l => { var n = l.Clone(); n.Id = 0; n.DocumentId = 0; return n; }).ToList(),
        };
    }

    // ---- soft delete ---------------------------------------------------------------------------------------

    public void Delete(Document doc)
    {
        _documents.SetDeleted(doc.Id, true);
        _activity.Add(doc.BusinessId, ActivityType.Deleted, $"{doc.Kind.ToDisplay()} {doc.Number} deleted", doc.Id, doc.ClientId);
    }

    public void Restore(Document doc)
    {
        _documents.SetDeleted(doc.Id, false);
        _activity.Add(doc.BusinessId, ActivityType.Restored, $"{doc.Kind.ToDisplay()} {doc.Number} restored", doc.Id, doc.ClientId);
    }

    // ---- overdue detection ---------------------------------------------------------------------------------

    /// <summary>Re-derives statuses (overdue invoices, expired estimates). Returns the number of documents that changed.</summary>
    public int RefreshStatuses(long businessId)
    {
        var today = Today;
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        var docs = Data.Database.Query(c,
            "SELECT * FROM Documents WHERE BusinessId = $b AND IsDeleted = 0 AND Status IN (1, 2, 3, 5, 13)",
            DocumentRepository.MapHeader, tx, ("$b", businessId));
        var changed = 0;
        foreach (var d in docs)
        {
            var status = StatusRules.Derive(d, today);
            if (status == d.Status) continue;
            d.Status = status;
            _documents.UpdateStatus(d, c, tx);
            changed++;
        }
        tx.Commit();
        return changed;
    }

    // ---- revisions -----------------------------------------------------------------------------------------

    public static string Snapshot(Document doc)
    {
        var copy = doc.Clone();
        copy.Payments = new();
        copy.Attachments = new();
        copy.AmountPaid = 0;
        copy.Status = DocumentStatus.Draft;
        copy.UpdatedAt = default;
        copy.SentAt = null;
        copy.ConvertedToId = null;
        copy.ClientName = null;
        copy.PaidAt = null;
        foreach (var l in copy.Lines) { l.Id = 0; l.DocumentId = 0; }
        return JsonSerializer.Serialize(copy, JsonOptions);
    }

    public static Document? FromSnapshot(string json) => JsonSerializer.Deserialize<Document>(json, JsonOptions);

    private static bool SameContent(string a, string b)
    {
        // Version differs between snapshots by design; compare everything else.
        var da = FromSnapshot(a);
        var db = FromSnapshot(b);
        if (da is null || db is null) return false;
        da.Version = db.Version = 0;
        return JsonSerializer.Serialize(da, JsonOptions) == JsonSerializer.Serialize(db, JsonOptions);
    }
}

public sealed class ValidationException : Exception
{
    public ValidationException(string message) : base(message) { }
}
