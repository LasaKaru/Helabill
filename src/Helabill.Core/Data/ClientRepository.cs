using Helabill.Core.Models;
using Microsoft.Data.Sqlite;

namespace Helabill.Core.Data;

public sealed class ClientRepository
{
    private readonly Database _db;
    public ClientRepository(Database db) => _db = db;

    public List<Client> GetAll(long businessId, bool includeDeleted = false)
    {
        using var c = _db.Open();
        return Database.Query(c,
            "SELECT * FROM Clients WHERE BusinessId = $b" + (includeDeleted ? "" : " AND IsDeleted = 0") +
            " ORDER BY Name COLLATE NOCASE", Map, null, ("$b", businessId));
    }

    public Client? Get(long id)
    {
        using var c = _db.Open();
        return Database.Query(c, "SELECT * FROM Clients WHERE Id = $id", Map, null, ("$id", id)).FirstOrDefault();
    }

    public long Save(Client client)
    {
        using var c = _db.Open();
        client.UpdatedAt = DateTime.UtcNow;
        var args = new (string, object?)[]
        {
            ("$BusinessId", client.BusinessId), ("$Name", client.Name.Trim()), ("$Company", client.Company),
            ("$Email", client.Email), ("$Phone", client.Phone), ("$Address", client.Address), ("$TaxId", client.TaxId),
            ("$Notes", client.Notes), ("$Tags", NormalizeTags(client.Tags)), ("$Currency", client.Currency),
            ("$UpdatedAt", client.UpdatedAt), ("$Id", client.Id), ("$CreatedAt", client.CreatedAt),
        };
        if (client.Id == 0)
        {
            client.Id = Database.Insert(c,
                "INSERT INTO Clients (BusinessId, Name, Company, Email, Phone, Address, TaxId, Notes, Tags, Currency, CreatedAt, UpdatedAt) " +
                "VALUES ($BusinessId, $Name, $Company, $Email, $Phone, $Address, $TaxId, $Notes, $Tags, $Currency, $CreatedAt, $UpdatedAt)",
                null, args);
        }
        else
        {
            Database.Execute(c,
                "UPDATE Clients SET Name=$Name, Company=$Company, Email=$Email, Phone=$Phone, Address=$Address, TaxId=$TaxId, " +
                "Notes=$Notes, Tags=$Tags, Currency=$Currency, UpdatedAt=$UpdatedAt WHERE Id=$Id", null, args);
        }
        return client.Id;
    }

    /// <summary>Soft delete so the action can be undone; documents keep their client name.</summary>
    public void SetDeleted(long id, bool deleted)
    {
        using var c = _db.Open();
        Database.Execute(c, "UPDATE Clients SET IsDeleted = $d WHERE Id = $id", null, ("$d", deleted), ("$id", id));
    }

    public Dictionary<long, (decimal Outstanding, decimal Billed, int DocumentCount)> GetBalances(long businessId)
    {
        using var c = _db.Open();
        // Aggregated in C# to keep decimal precision (amounts are stored as TEXT).
        var rows = Database.Query(c,
            "SELECT ClientId, Kind, Status, Total, AmountPaid FROM Documents WHERE BusinessId = $b AND IsDeleted = 0 AND ClientId IS NOT NULL",
            r => (ClientId: r.Long("ClientId"), Kind: r.Enum<DocumentKind>("Kind"), Status: r.Enum<DocumentStatus>("Status"),
                Total: r.Dec("Total"), Paid: r.Dec("AmountPaid")), null, ("$b", businessId));

        var result = new Dictionary<long, (decimal, decimal, int)>();
        foreach (var g in rows.GroupBy(r => r.ClientId))
        {
            var invoices = g.Where(x => x.Kind == DocumentKind.Invoice && x.Status is not (DocumentStatus.Draft or DocumentStatus.Void)).ToList();
            result[g.Key] = (
                invoices.Sum(x => Math.Max(0, x.Total - x.Paid)),
                invoices.Sum(x => x.Total),
                g.Count());
        }
        return result;
    }

    public static string? NormalizeTags(string? tags)
    {
        if (string.IsNullOrWhiteSpace(tags)) return null;
        var parts = tags.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var joined = string.Join(", ", parts);
        return joined.Length == 0 ? null : joined;
    }

    internal static Client Map(SqliteDataReader r) => new()
    {
        Id = r.Long("Id"),
        BusinessId = r.Long("BusinessId"),
        Name = r.Str("Name"),
        Company = r.StrN("Company"),
        Email = r.StrN("Email"),
        Phone = r.StrN("Phone"),
        Address = r.StrN("Address"),
        TaxId = r.StrN("TaxId"),
        Notes = r.StrN("Notes"),
        Tags = r.StrN("Tags"),
        Currency = r.StrN("Currency"),
        IsDeleted = r.Bool("IsDeleted"),
        CreatedAt = r.Time("CreatedAt"),
        UpdatedAt = r.Time("UpdatedAt"),
    };
}
