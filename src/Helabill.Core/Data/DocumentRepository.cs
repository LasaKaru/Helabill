using Helabill.Core.Models;
using Microsoft.Data.Sqlite;

namespace Helabill.Core.Data;

public sealed class DocumentRepository
{
    private readonly Database _db;
    public DocumentRepository(Database db) => _db = db;

    public Database Database => _db;

    private const string ListSelect =
        "SELECT d.*, COALESCE(c.Company, c.Name) AS JoinedClientName, c.Name AS JoinedContactName " +
        "FROM Documents d LEFT JOIN Clients c ON c.Id = d.ClientId ";

    /// <summary>Header rows only (no lines); totals come from the cached columns.</summary>
    public List<Document> GetList(long businessId, DocumentKind? kind = null, long? clientId = null, bool includeDeleted = false)
    {
        using var c = _db.Open();
        var sql = ListSelect + "WHERE d.BusinessId = $b";
        if (kind is not null) sql += " AND d.Kind = $k";
        if (clientId is not null) sql += " AND d.ClientId = $c";
        if (!includeDeleted) sql += " AND d.IsDeleted = 0";
        sql += " ORDER BY d.IssueDate DESC, d.Id DESC";
        return Database.Query(c, sql, MapHeader, null, ("$b", businessId), ("$k", kind), ("$c", clientId));
    }

    public Document? Get(long id)
    {
        using var c = _db.Open();
        var doc = Database.Query(c, ListSelect + "WHERE d.Id = $id", MapHeader, null, ("$id", id)).FirstOrDefault();
        if (doc is null) return null;
        doc.Lines = Database.Query(c, "SELECT * FROM LineItems WHERE DocumentId = $id ORDER BY SortOrder, Id", MapLine, null, ("$id", id));
        doc.Payments = GetPayments(c, id);
        doc.Attachments = Database.Query(c, "SELECT Id, DocumentId, FileName, Size, CreatedAt FROM Attachments WHERE DocumentId = $id ORDER BY Id",
            r => new Attachment
            {
                Id = r.Long("Id"), DocumentId = r.Long("DocumentId"), FileName = r.Str("FileName"),
                Size = r.Long("Size"), CreatedAt = r.Time("CreatedAt"),
            }, null, ("$id", id));
        return doc;
    }

    public List<Payment> GetPayments(long documentId)
    {
        using var c = _db.Open();
        return GetPayments(c, documentId);
    }

    /// <summary>All payments for a business with their invoice number and client (for reports and dashboards).</summary>
    public List<(Payment Payment, string Number, string? ClientName, string Currency, long? ClientId)> GetAllPayments(long businessId)
    {
        using var c = _db.Open();
        return Database.Query(c,
            "SELECT p.*, d.Number, d.Currency, d.ClientId, COALESCE(c.Company, c.Name) AS ClientName FROM Payments p " +
            "JOIN Documents d ON d.Id = p.DocumentId LEFT JOIN Clients c ON c.Id = d.ClientId " +
            "WHERE d.BusinessId = $b AND d.IsDeleted = 0 ORDER BY p.Date DESC, p.Id DESC",
            r => (MapPayment(r), r.Str("Number"), r.StrN("ClientName"), r.Str("Currency"), r.LongN("ClientId")), null, ("$b", businessId));
    }

    private static List<Payment> GetPayments(SqliteConnection c, long id) =>
        Database.Query(c, "SELECT * FROM Payments WHERE DocumentId = $id ORDER BY Date, Id", MapPayment, null, ("$id", id));

    /// <summary>Inserts or updates the header and replaces all lines, inside the caller's transaction.</summary>
    public void Save(Document d, SqliteConnection c, SqliteTransaction tx)
    {
        d.UpdatedAt = DateTime.UtcNow;
        var args = new (string, object?)[]
        {
            ("$Id", d.Id), ("$BusinessId", d.BusinessId), ("$Kind", d.Kind), ("$Number", d.Number), ("$ClientId", d.ClientId),
            ("$Status", d.Status), ("$IssueDate", d.IssueDate), ("$DueDate", d.DueDate), ("$Currency", d.Currency),
            ("$Reference", d.Reference), ("$Title", d.Title), ("$Notes", d.Notes), ("$Terms", d.Terms),
            ("$LateFeeNote", d.LateFeeNote), ("$DiscountType", d.DiscountType), ("$DiscountValue", d.DiscountValue),
            ("$TaxInclusive", d.TaxInclusive), ("$Template", d.Template), ("$AccentColor", d.AccentColor),
            ("$ConvertedFromId", d.ConvertedFromId), ("$ConvertedToId", d.ConvertedToId), ("$Version", d.Version),
            ("$SentAt", d.SentAt), ("$PaidAt", d.PaidAt), ("$Subtotal", d.Subtotal), ("$TaxTotal", d.TaxTotal),
            ("$Total", d.Total), ("$AmountPaid", d.AmountPaid), ("$IsDeleted", d.IsDeleted),
            ("$CreatedAt", d.CreatedAt), ("$UpdatedAt", d.UpdatedAt),
        };

        if (d.Id == 0)
        {
            d.Id = Database.Insert(c,
                "INSERT INTO Documents (BusinessId, Kind, Number, ClientId, Status, IssueDate, DueDate, Currency, Reference, Title, Notes, " +
                "Terms, LateFeeNote, DiscountType, DiscountValue, TaxInclusive, Template, AccentColor, ConvertedFromId, ConvertedToId, " +
                "Version, SentAt, PaidAt, Subtotal, TaxTotal, Total, AmountPaid, IsDeleted, CreatedAt, UpdatedAt) VALUES (" +
                "$BusinessId, $Kind, $Number, $ClientId, $Status, $IssueDate, $DueDate, $Currency, $Reference, $Title, $Notes, " +
                "$Terms, $LateFeeNote, $DiscountType, $DiscountValue, $TaxInclusive, $Template, $AccentColor, $ConvertedFromId, $ConvertedToId, " +
                "$Version, $SentAt, $PaidAt, $Subtotal, $TaxTotal, $Total, $AmountPaid, $IsDeleted, $CreatedAt, $UpdatedAt)", tx, args);
        }
        else
        {
            Database.Execute(c,
                "UPDATE Documents SET Number=$Number, ClientId=$ClientId, Status=$Status, IssueDate=$IssueDate, DueDate=$DueDate, " +
                "Currency=$Currency, Reference=$Reference, Title=$Title, Notes=$Notes, Terms=$Terms, LateFeeNote=$LateFeeNote, " +
                "DiscountType=$DiscountType, DiscountValue=$DiscountValue, TaxInclusive=$TaxInclusive, Template=$Template, " +
                "AccentColor=$AccentColor, ConvertedFromId=$ConvertedFromId, ConvertedToId=$ConvertedToId, Version=$Version, " +
                "SentAt=$SentAt, PaidAt=$PaidAt, Subtotal=$Subtotal, TaxTotal=$TaxTotal, Total=$Total, AmountPaid=$AmountPaid, " +
                "IsDeleted=$IsDeleted, UpdatedAt=$UpdatedAt WHERE Id=$Id", tx, args);
        }

        Database.Execute(c, "DELETE FROM LineItems WHERE DocumentId = $id", tx, ("$id", d.Id));
        var order = 0;
        foreach (var l in d.Lines)
        {
            l.DocumentId = d.Id;
            l.SortOrder = order++;
            l.Id = Database.Insert(c,
                "INSERT INTO LineItems (DocumentId, SortOrder, ProductId, Description, Details, Quantity, Unit, UnitPrice, DiscountPercent, TaxName, TaxRate) " +
                "VALUES ($d, $o, $p, $desc, $det, $q, $u, $price, $disc, $tn, $tr)", tx,
                ("$d", d.Id), ("$o", l.SortOrder), ("$p", l.ProductId), ("$desc", l.Description), ("$det", l.Details),
                ("$q", l.Quantity), ("$u", l.Unit), ("$price", l.UnitPrice), ("$disc", l.DiscountPercent),
                ("$tn", l.TaxName), ("$tr", l.TaxRate));
        }
    }

    /// <summary>Updates only status-related columns (used by payment recording and overdue detection).</summary>
    public void UpdateStatus(Document d, SqliteConnection c, SqliteTransaction? tx = null)
    {
        Database.Execute(c,
            "UPDATE Documents SET Status=$s, AmountPaid=$p, PaidAt=$pa, SentAt=$sa, ConvertedToId=$ct, UpdatedAt=$u WHERE Id=$id", tx,
            ("$s", d.Status), ("$p", d.AmountPaid), ("$pa", d.PaidAt), ("$sa", d.SentAt), ("$ct", d.ConvertedToId),
            ("$u", DateTime.UtcNow), ("$id", d.Id));
    }

    public long InsertPayment(Payment p, SqliteConnection c, SqliteTransaction tx)
    {
        p.Id = Database.Insert(c,
            "INSERT INTO Payments (DocumentId, Date, Amount, Method, Reference, Notes, CreatedAt) VALUES ($d, $date, $a, $m, $r, $n, $c)", tx,
            ("$d", p.DocumentId), ("$date", p.Date), ("$a", p.Amount), ("$m", p.Method), ("$r", p.Reference), ("$n", p.Notes), ("$c", p.CreatedAt));
        return p.Id;
    }

    public void DeletePayment(long paymentId, SqliteConnection c, SqliteTransaction tx) =>
        Database.Execute(c, "DELETE FROM Payments WHERE Id = $id", tx, ("$id", paymentId));

    public void SetDeleted(long id, bool deleted)
    {
        using var c = _db.Open();
        Database.Execute(c, "UPDATE Documents SET IsDeleted = $d, UpdatedAt = $u WHERE Id = $id", null,
            ("$d", deleted), ("$u", DateTime.UtcNow), ("$id", id));
    }

    // ---- attachments ---------------------------------------------------------------------------------------

    public Attachment AddAttachment(long documentId, string fileName, byte[] data)
    {
        using var c = _db.Open();
        var a = new Attachment { DocumentId = documentId, FileName = fileName, Size = data.LongLength, Data = data };
        a.Id = Database.Insert(c, "INSERT INTO Attachments (DocumentId, FileName, Size, Data, CreatedAt) VALUES ($d, $f, $s, $data, $c)", null,
            ("$d", documentId), ("$f", fileName), ("$s", a.Size), ("$data", data), ("$c", a.CreatedAt));
        return a;
    }

    public byte[]? GetAttachmentData(long attachmentId)
    {
        using var c = _db.Open();
        return Database.Scalar(c, "SELECT Data FROM Attachments WHERE Id = $id", null, ("$id", attachmentId)) as byte[];
    }

    public void DeleteAttachment(long attachmentId)
    {
        using var c = _db.Open();
        Database.Execute(c, "DELETE FROM Attachments WHERE Id = $id", null, ("$id", attachmentId));
    }

    // ---- revisions -----------------------------------------------------------------------------------------

    public void AddRevision(DocumentRevision rev, SqliteConnection c, SqliteTransaction tx)
    {
        rev.Id = Database.Insert(c,
            "INSERT INTO DocumentRevisions (DocumentId, Version, CreatedAt, Total, SnapshotJson) VALUES ($d, $v, $c, $t, $j)", tx,
            ("$d", rev.DocumentId), ("$v", rev.Version), ("$c", rev.CreatedAt), ("$t", rev.Total), ("$j", rev.SnapshotJson));
    }

    public List<DocumentRevision> GetRevisions(long documentId)
    {
        using var c = _db.Open();
        return Database.Query(c, "SELECT * FROM DocumentRevisions WHERE DocumentId = $d ORDER BY Version DESC", r => new DocumentRevision
        {
            Id = r.Long("Id"), DocumentId = r.Long("DocumentId"), Version = r.Int("Version"),
            CreatedAt = r.Time("CreatedAt"), Total = r.Dec("Total"), SnapshotJson = r.Str("SnapshotJson"),
        }, null, ("$d", documentId));
    }

    // ---- mapping -------------------------------------------------------------------------------------------

    internal static Document MapHeader(SqliteDataReader r) => new()
    {
        Id = r.Long("Id"),
        BusinessId = r.Long("BusinessId"),
        Kind = r.Enum<DocumentKind>("Kind"),
        Number = r.Str("Number"),
        ClientId = r.LongN("ClientId"),
        ClientName = r.Has("JoinedClientName") ? r.StrN("JoinedClientName") : null,
        Status = r.Enum<DocumentStatus>("Status"),
        IssueDate = r.Date("IssueDate"),
        DueDate = r.DateN("DueDate"),
        Currency = r.Str("Currency"),
        Reference = r.StrN("Reference"),
        Title = r.StrN("Title"),
        Notes = r.StrN("Notes"),
        Terms = r.StrN("Terms"),
        LateFeeNote = r.StrN("LateFeeNote"),
        DiscountType = r.Enum<DiscountType>("DiscountType"),
        DiscountValue = r.Dec("DiscountValue"),
        TaxInclusive = r.Bool("TaxInclusive"),
        Template = r.Enum<DocumentTemplate>("Template"),
        AccentColor = r.StrN("AccentColor"),
        ConvertedFromId = r.LongN("ConvertedFromId"),
        ConvertedToId = r.LongN("ConvertedToId"),
        Version = r.Int("Version"),
        SentAt = r.TimeN("SentAt"),
        PaidAt = r.TimeN("PaidAt"),
        Subtotal = r.Dec("Subtotal"),
        TaxTotal = r.Dec("TaxTotal"),
        Total = r.Dec("Total"),
        AmountPaid = r.Dec("AmountPaid"),
        IsDeleted = r.Bool("IsDeleted"),
        CreatedAt = r.Time("CreatedAt"),
        UpdatedAt = r.Time("UpdatedAt"),
    };

    private static LineItem MapLine(SqliteDataReader r) => new()
    {
        Id = r.Long("Id"),
        DocumentId = r.Long("DocumentId"),
        SortOrder = r.Int("SortOrder"),
        ProductId = r.LongN("ProductId"),
        Description = r.Str("Description"),
        Details = r.StrN("Details"),
        Quantity = r.Dec("Quantity"),
        Unit = r.StrN("Unit"),
        UnitPrice = r.Dec("UnitPrice"),
        DiscountPercent = r.Dec("DiscountPercent"),
        TaxName = r.StrN("TaxName"),
        TaxRate = r.Dec("TaxRate"),
    };

    private static Payment MapPayment(SqliteDataReader r) => new()
    {
        Id = r.Long("Id"),
        DocumentId = r.Long("DocumentId"),
        Date = r.Date("Date"),
        Amount = r.Dec("Amount"),
        Method = r.Enum<PaymentMethod>("Method"),
        Reference = r.StrN("Reference"),
        Notes = r.StrN("Notes"),
        CreatedAt = r.Time("CreatedAt"),
    };
}
