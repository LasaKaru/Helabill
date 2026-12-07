using Helabill.Core.Models;

namespace Helabill.Core.Data;

public sealed class ActivityRepository
{
    private readonly Database _db;
    public ActivityRepository(Database db) => _db = db;

    public void Add(long businessId, ActivityType type, string message, long? documentId = null, long? clientId = null)
    {
        using var c = _db.Open();
        Database.Execute(c,
            "INSERT INTO Activities (BusinessId, Timestamp, Type, Message, DocumentId, ClientId) VALUES ($b, $t, $ty, $m, $d, $c)", null,
            ("$b", businessId), ("$t", DateTime.UtcNow), ("$ty", type), ("$m", message), ("$d", documentId), ("$c", clientId));
    }

    public List<Activity> GetRecent(long businessId, int take = 20, long? clientId = null)
    {
        using var c = _db.Open();
        return Database.Query(c,
            "SELECT * FROM Activities WHERE BusinessId = $b" + (clientId is null ? "" : " AND ClientId = $c") +
            " ORDER BY Timestamp DESC, Id DESC LIMIT $take",
            r => new Activity
            {
                Id = r.Long("Id"),
                BusinessId = r.Long("BusinessId"),
                Timestamp = r.Time("Timestamp"),
                Type = r.Enum<ActivityType>("Type"),
                Message = r.Str("Message"),
                DocumentId = r.LongN("DocumentId"),
                ClientId = r.LongN("ClientId"),
            }, null, ("$b", businessId), ("$take", take), ("$c", clientId));
    }
}

/// <summary>Small key/value store for app-level preferences (theme, accent, last business, SMTP…).</summary>
public sealed class SettingsRepository
{
    private readonly Database _db;
    public SettingsRepository(Database db) => _db = db;

    public string? Get(string key)
    {
        using var c = _db.Open();
        return Database.Scalar(c, "SELECT Value FROM Settings WHERE Key = $k", null, ("$k", key)) as string;
    }

    public string Get(string key, string fallback) => Get(key) ?? fallback;

    public void Set(string key, string? value)
    {
        using var c = _db.Open();
        Database.Execute(c, "INSERT INTO Settings (Key, Value) VALUES ($k, $v) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value", null,
            ("$k", key), ("$v", value));
    }
}
