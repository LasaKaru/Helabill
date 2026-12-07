using Helabill.Core.Models;
using Microsoft.Data.Sqlite;

namespace Helabill.Core.Data;

public sealed class ProductRepository
{
    private readonly Database _db;
    public ProductRepository(Database db) => _db = db;

    public List<Product> GetAll(long businessId, bool includeArchived = true)
    {
        using var c = _db.Open();
        return Database.Query(c,
            "SELECT * FROM Products WHERE BusinessId = $b AND IsDeleted = 0" + (includeArchived ? "" : " AND IsArchived = 0") +
            " ORDER BY Name COLLATE NOCASE", Map, null, ("$b", businessId));
    }

    public long Save(Product p)
    {
        using var c = _db.Open();
        var args = new (string, object?)[]
        {
            ("$BusinessId", p.BusinessId), ("$Name", p.Name.Trim()), ("$Description", p.Description),
            ("$UnitPrice", p.UnitPrice), ("$Unit", p.Unit), ("$Category", p.Category), ("$TaxRateId", p.TaxRateId),
            ("$IsArchived", p.IsArchived), ("$CreatedAt", p.CreatedAt), ("$Id", p.Id),
        };
        if (p.Id == 0)
        {
            p.Id = Database.Insert(c,
                "INSERT INTO Products (BusinessId, Name, Description, UnitPrice, Unit, Category, TaxRateId, IsArchived, CreatedAt) " +
                "VALUES ($BusinessId, $Name, $Description, $UnitPrice, $Unit, $Category, $TaxRateId, $IsArchived, $CreatedAt)", null, args);
        }
        else
        {
            Database.Execute(c,
                "UPDATE Products SET Name=$Name, Description=$Description, UnitPrice=$UnitPrice, Unit=$Unit, Category=$Category, " +
                "TaxRateId=$TaxRateId, IsArchived=$IsArchived WHERE Id=$Id", null, args);
        }
        return p.Id;
    }

    public void SetArchived(long id, bool archived)
    {
        using var c = _db.Open();
        Database.Execute(c, "UPDATE Products SET IsArchived = $a WHERE Id = $id", null, ("$a", archived), ("$id", id));
    }

    public void SetDeleted(long id, bool deleted)
    {
        using var c = _db.Open();
        Database.Execute(c, "UPDATE Products SET IsDeleted = $d WHERE Id = $id", null, ("$d", deleted), ("$id", id));
    }

    private static Product Map(SqliteDataReader r) => new()
    {
        Id = r.Long("Id"),
        BusinessId = r.Long("BusinessId"),
        Name = r.Str("Name"),
        Description = r.StrN("Description"),
        UnitPrice = r.Dec("UnitPrice"),
        Unit = r.StrN("Unit"),
        Category = r.StrN("Category"),
        TaxRateId = r.LongN("TaxRateId"),
        IsArchived = r.Bool("IsArchived"),
        IsDeleted = r.Bool("IsDeleted"),
        CreatedAt = r.Time("CreatedAt"),
    };
}

public sealed class TaxRateRepository
{
    private readonly Database _db;
    public TaxRateRepository(Database db) => _db = db;

    public List<TaxRate> GetAll(long businessId)
    {
        using var c = _db.Open();
        return Database.Query(c, "SELECT * FROM TaxRates WHERE BusinessId = $b ORDER BY Name COLLATE NOCASE", r => new TaxRate
        {
            Id = r.Long("Id"),
            BusinessId = r.Long("BusinessId"),
            Name = r.Str("Name"),
            Rate = r.Dec("Rate"),
            IsDefault = r.Bool("IsDefault"),
        }, null, ("$b", businessId));
    }

    public long Save(TaxRate t)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        if (t.IsDefault)
            Database.Execute(c, "UPDATE TaxRates SET IsDefault = 0 WHERE BusinessId = $b", tx, ("$b", t.BusinessId));
        var args = new (string, object?)[] { ("$b", t.BusinessId), ("$n", t.Name.Trim()), ("$r", t.Rate), ("$d", t.IsDefault), ("$id", t.Id) };
        if (t.Id == 0)
            t.Id = Database.Insert(c, "INSERT INTO TaxRates (BusinessId, Name, Rate, IsDefault) VALUES ($b, $n, $r, $d)", tx, args);
        else
            Database.Execute(c, "UPDATE TaxRates SET Name=$n, Rate=$r, IsDefault=$d WHERE Id=$id", tx, args);
        tx.Commit();
        return t.Id;
    }

    public void Delete(long id)
    {
        using var c = _db.Open();
        Database.Execute(c, "DELETE FROM TaxRates WHERE Id = $id", null, ("$id", id));
    }
}
