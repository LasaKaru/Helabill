using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Helabill.Core.Data;

/// <summary>
/// Owns the SQLite file: connection creation, schema migrations and small ADO.NET helpers.
/// Money is stored as invariant TEXT (never REAL) so amounts round-trip exactly.
/// </summary>
public sealed class Database
{
    public string FilePath { get; }
    private readonly string _connectionString;

    public Database(string filePath)
    {
        FilePath = filePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    /// <summary>Releases pooled handles so the file can be replaced (restore) or copied.</summary>
    public void ReleaseConnections() => SqliteConnection.ClearAllPools();

    public void Migrate()
    {
        using var c = Open();
        Execute(c, "CREATE TABLE IF NOT EXISTS SchemaVersion (Version INTEGER NOT NULL);");
        var current = Convert.ToInt32(Scalar(c, "SELECT COALESCE(MAX(Version), 0) FROM SchemaVersion;") ?? 0);
        foreach (var (version, sql) in Migrations.All.Where(m => m.Version > current).OrderBy(m => m.Version))
        {
            using var tx = c.BeginTransaction();
            Execute(c, sql, tx: tx);
            Execute(c, "INSERT INTO SchemaVersion (Version) VALUES ($v);", tx, ("$v", version));
            tx.Commit();
        }
    }

    // ---- helpers -------------------------------------------------------------------------------------------

    public static int Execute(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string name, object? value)[] args)
    {
        using var cmd = Command(c, sql, tx, args);
        return cmd.ExecuteNonQuery();
    }

    public static object? Scalar(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string name, object? value)[] args)
    {
        using var cmd = Command(c, sql, tx, args);
        var result = cmd.ExecuteScalar();
        return result is DBNull ? null : result;
    }

    public static long Insert(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string name, object? value)[] args)
    {
        using var cmd = Command(c, sql + "; SELECT last_insert_rowid();", tx, args);
        return (long)cmd.ExecuteScalar()!;
    }

    public static List<T> Query<T>(SqliteConnection c, string sql, Func<SqliteDataReader, T> map,
        SqliteTransaction? tx = null, params (string name, object? value)[] args)
    {
        using var cmd = Command(c, sql, tx, args);
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read()) list.Add(map(reader));
        return list;
    }

    public static SqliteCommand Command(SqliteConnection c, string sql, SqliteTransaction? tx, (string name, object? value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, ToDb(value));
        return cmd;
    }

    public static object ToDb(object? value) => value switch
    {
        null => DBNull.Value,
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        bool b => b ? 1 : 0,
        Enum e => Convert.ToInt32(e, CultureInfo.InvariantCulture),
        _ => value,
    };
}

public static class ReaderExtensions
{
    public static string Str(this SqliteDataReader r, string col) =>
        r[col] is string s ? s : r[col] is DBNull ? "" : Convert.ToString(r[col], CultureInfo.InvariantCulture) ?? "";

    public static string? StrN(this SqliteDataReader r, string col) => r[col] is DBNull ? null : r.Str(col);

    public static long Long(this SqliteDataReader r, string col) => r[col] is DBNull ? 0 : Convert.ToInt64(r[col], CultureInfo.InvariantCulture);

    public static long? LongN(this SqliteDataReader r, string col) => r[col] is DBNull ? null : Convert.ToInt64(r[col], CultureInfo.InvariantCulture);

    public static int Int(this SqliteDataReader r, string col) => (int)r.Long(col);

    public static bool Bool(this SqliteDataReader r, string col) => r.Long(col) != 0;

    public static decimal Dec(this SqliteDataReader r, string col) => r[col] switch
    {
        DBNull => 0m,
        string s => decimal.Parse(s, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture),
        double d => (decimal)d,
        long l => l,
        var o => Convert.ToDecimal(o, CultureInfo.InvariantCulture),
    };

    public static DateOnly Date(this SqliteDataReader r, string col) =>
        DateOnly.ParseExact(r.Str(col), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly? DateN(this SqliteDataReader r, string col) => r[col] is DBNull ? null : r.Date(col);

    public static DateTime Time(this SqliteDataReader r, string col) =>
        DateTime.Parse(r.Str(col), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    public static DateTime? TimeN(this SqliteDataReader r, string col) => r[col] is DBNull ? null : r.Time(col);

    public static byte[]? Bytes(this SqliteDataReader r, string col) => r[col] is DBNull ? null : (byte[])r[col];

    public static T Enum<T>(this SqliteDataReader r, string col) where T : struct, System.Enum =>
        (T)System.Enum.ToObject(typeof(T), r.Int(col));

    public static bool Has(this SqliteDataReader r, string col)
    {
        for (int i = 0; i < r.FieldCount; i++)
            if (string.Equals(r.GetName(i), col, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
