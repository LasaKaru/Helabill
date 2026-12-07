using Helabill.Core.Models;
using Microsoft.Data.Sqlite;

namespace Helabill.Core.Data;

public sealed class BusinessRepository
{
    private readonly Database _db;
    public BusinessRepository(Database db) => _db = db;

    private const string Columns =
        "Name, Email, Phone, Website, Address, TaxId, Logo, BankDetails, PaymentInstructions, DefaultCurrency, " +
        "DefaultPaymentTermsDays, DefaultEstimateValidityDays, InvoicePrefix, NextInvoiceNumber, EstimatePrefix, " +
        "NextEstimateNumber, NumberPadding, DefaultTemplate, BrandColor, DefaultNotes, DefaultTerms, DefaultLateFeeNote, " +
        "PricesIncludeTax, EmailInvoiceSubject, EmailInvoiceBody, EmailEstimateSubject, EmailEstimateBody";

    public List<BusinessProfile> GetAll()
    {
        using var c = _db.Open();
        return Database.Query(c, "SELECT * FROM Businesses ORDER BY Name COLLATE NOCASE", Map);
    }

    public BusinessProfile? Get(long id)
    {
        using var c = _db.Open();
        return Database.Query(c, "SELECT * FROM Businesses WHERE Id = $id", Map, null, ("$id", id)).FirstOrDefault();
    }

    public long Insert(BusinessProfile b)
    {
        using var c = _db.Open();
        b.CreatedAt = DateTime.UtcNow;
        b.Id = Database.Insert(c,
            $"INSERT INTO Businesses ({Columns}, CreatedAt) VALUES ({Params}, $CreatedAt)", null, Args(b).Append(("$CreatedAt", (object?)b.CreatedAt)).ToArray());
        return b.Id;
    }

    public void Update(BusinessProfile b)
    {
        using var c = _db.Open();
        var set = string.Join(", ", Columns.Split(", ").Select(col => $"{col} = ${col}"));
        Database.Execute(c, $"UPDATE Businesses SET {set} WHERE Id = $Id", null,
            Args(b).Append(("$Id", (object?)b.Id)).ToArray());
    }

    public void Delete(long id)
    {
        using var c = _db.Open();
        Database.Execute(c, "DELETE FROM Businesses WHERE Id = $id", null, ("$id", id));
    }

    /// <summary>Atomically reserves the next document number for the business.</summary>
    public string ReserveNumber(long businessId, DocumentKind kind, SqliteConnection c, SqliteTransaction tx)
    {
        var (prefixCol, nextCol) = kind == DocumentKind.Invoice
            ? ("InvoicePrefix", "NextInvoiceNumber")
            : ("EstimatePrefix", "NextEstimateNumber");

        var row = Database.Query(c, $"SELECT {prefixCol} AS P, {nextCol} AS N, NumberPadding AS Pad FROM Businesses WHERE Id = $id",
            r => (Prefix: r.Str("P"), Next: r.Int("N"), Pad: r.Int("Pad")), tx, ("$id", businessId)).Single();

        var next = row.Next;
        string number;
        // Skip numbers already taken (e.g. user typed a number manually or changed the counter).
        do
        {
            number = Format(row.Prefix, next, row.Pad);
            var exists = Convert.ToInt64(Database.Scalar(c,
                "SELECT COUNT(*) FROM Documents WHERE BusinessId = $b AND Kind = $k AND Number = $n", tx,
                ("$b", businessId), ("$k", kind), ("$n", number)));
            if (exists == 0) break;
            next++;
        } while (true);

        Database.Execute(c, $"UPDATE Businesses SET {nextCol} = $n WHERE Id = $id", tx, ("$n", next + 1), ("$id", businessId));
        return number;
    }

    public static string Format(string prefix, int number, int padding) =>
        prefix + number.ToString().PadLeft(Math.Clamp(padding, 1, 10), '0');

    private const string Params =
        "$Name, $Email, $Phone, $Website, $Address, $TaxId, $Logo, $BankDetails, $PaymentInstructions, $DefaultCurrency, " +
        "$DefaultPaymentTermsDays, $DefaultEstimateValidityDays, $InvoicePrefix, $NextInvoiceNumber, $EstimatePrefix, " +
        "$NextEstimateNumber, $NumberPadding, $DefaultTemplate, $BrandColor, $DefaultNotes, $DefaultTerms, $DefaultLateFeeNote, " +
        "$PricesIncludeTax, $EmailInvoiceSubject, $EmailInvoiceBody, $EmailEstimateSubject, $EmailEstimateBody";

    private static IEnumerable<(string, object?)> Args(BusinessProfile b) => new (string, object?)[]
    {
        ("$Name", b.Name), ("$Email", b.Email), ("$Phone", b.Phone), ("$Website", b.Website), ("$Address", b.Address),
        ("$TaxId", b.TaxId), ("$Logo", b.Logo), ("$BankDetails", b.BankDetails), ("$PaymentInstructions", b.PaymentInstructions),
        ("$DefaultCurrency", b.DefaultCurrency), ("$DefaultPaymentTermsDays", b.DefaultPaymentTermsDays),
        ("$DefaultEstimateValidityDays", b.DefaultEstimateValidityDays), ("$InvoicePrefix", b.InvoicePrefix),
        ("$NextInvoiceNumber", b.NextInvoiceNumber), ("$EstimatePrefix", b.EstimatePrefix),
        ("$NextEstimateNumber", b.NextEstimateNumber), ("$NumberPadding", b.NumberPadding),
        ("$DefaultTemplate", b.DefaultTemplate), ("$BrandColor", b.BrandColor), ("$DefaultNotes", b.DefaultNotes),
        ("$DefaultTerms", b.DefaultTerms), ("$DefaultLateFeeNote", b.DefaultLateFeeNote),
        ("$PricesIncludeTax", b.PricesIncludeTax), ("$EmailInvoiceSubject", b.EmailInvoiceSubject),
        ("$EmailInvoiceBody", b.EmailInvoiceBody), ("$EmailEstimateSubject", b.EmailEstimateSubject),
        ("$EmailEstimateBody", b.EmailEstimateBody),
    };

    private static BusinessProfile Map(SqliteDataReader r)
    {
        var defaults = new BusinessProfile();
        return new BusinessProfile
        {
            Id = r.Long("Id"),
            Name = r.Str("Name"),
            Email = r.StrN("Email"),
            Phone = r.StrN("Phone"),
            Website = r.StrN("Website"),
            Address = r.StrN("Address"),
            TaxId = r.StrN("TaxId"),
            Logo = r.Bytes("Logo"),
            BankDetails = r.StrN("BankDetails"),
            PaymentInstructions = r.StrN("PaymentInstructions"),
            DefaultCurrency = r.Str("DefaultCurrency"),
            DefaultPaymentTermsDays = r.Int("DefaultPaymentTermsDays"),
            DefaultEstimateValidityDays = r.Int("DefaultEstimateValidityDays"),
            InvoicePrefix = r.Str("InvoicePrefix"),
            NextInvoiceNumber = r.Int("NextInvoiceNumber"),
            EstimatePrefix = r.Str("EstimatePrefix"),
            NextEstimateNumber = r.Int("NextEstimateNumber"),
            NumberPadding = r.Int("NumberPadding"),
            DefaultTemplate = r.Enum<DocumentTemplate>("DefaultTemplate"),
            BrandColor = r.Str("BrandColor"),
            DefaultNotes = r.StrN("DefaultNotes"),
            DefaultTerms = r.StrN("DefaultTerms"),
            DefaultLateFeeNote = r.StrN("DefaultLateFeeNote"),
            PricesIncludeTax = r.Bool("PricesIncludeTax"),
            EmailInvoiceSubject = r.StrN("EmailInvoiceSubject") ?? defaults.EmailInvoiceSubject,
            EmailInvoiceBody = r.StrN("EmailInvoiceBody") ?? defaults.EmailInvoiceBody,
            EmailEstimateSubject = r.StrN("EmailEstimateSubject") ?? defaults.EmailEstimateSubject,
            EmailEstimateBody = r.StrN("EmailEstimateBody") ?? defaults.EmailEstimateBody,
            CreatedAt = r.Time("CreatedAt"),
        };
    }
}
