using System.Globalization;
using Helabill.Core.Data;
using Microsoft.Data.Sqlite;

namespace Helabill.Core.Services;

public sealed record BackupInfo(string Path, DateTime CreatedAt, long Size, bool IsAutomatic)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Consistent online backups via SQLite's backup API (safe while the app is running, WAL included),
/// daily automatic backups with retention, and restore with a safety copy of the current data.
/// </summary>
public sealed class BackupService
{
    private const string AutoPrefix = "auto-";
    private const string ManualPrefix = "manual-";
    private readonly Database _db;

    public BackupService(Database db, string backupFolder)
    {
        _db = db;
        BackupFolder = backupFolder;
        Directory.CreateDirectory(backupFolder);
    }

    public string BackupFolder { get; }
    public int KeepAutomaticBackups { get; set; } = 14;

    public BackupInfo CreateBackup(string? destinationPath = null, bool automatic = false)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = destinationPath ?? Path.Combine(BackupFolder, $"{(automatic ? AutoPrefix : ManualPrefix)}helabill-{stamp}.hbk");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path)) File.Delete(path);

        using (var source = _db.Open())
        using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            target.Open();
            source.BackupDatabase(target);
        }
        var info = new FileInfo(path);
        return new BackupInfo(path, info.LastWriteTime, info.Length, automatic);
    }

    /// <summary>Creates at most one automatic backup per day and prunes old ones.</summary>
    public BackupInfo? RunAutomaticBackupIfDue()
    {
        var today = DateTime.Now.Date;
        var latest = List().Where(b => b.IsAutomatic).OrderByDescending(b => b.CreatedAt).FirstOrDefault();
        BackupInfo? created = null;
        if (latest is null || latest.CreatedAt.Date < today)
            created = CreateBackup(automatic: true);

        foreach (var old in List().Where(b => b.IsAutomatic).OrderByDescending(b => b.CreatedAt).Skip(KeepAutomaticBackups))
        {
            try { File.Delete(old.Path); } catch (IOException) { /* in use; try next time */ }
        }
        return created;
    }

    public IReadOnlyList<BackupInfo> List()
    {
        if (!Directory.Exists(BackupFolder)) return Array.Empty<BackupInfo>();
        return Directory.GetFiles(BackupFolder, "*.hbk")
            .Select(p => new FileInfo(p))
            .Select(f => new BackupInfo(f.FullName, f.LastWriteTime, f.Length, f.Name.StartsWith(AutoPrefix, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(b => b.CreatedAt)
            .ToList();
    }

    /// <summary>Checks that a file is a readable Helabill database before restoring it.</summary>
    public static bool IsValidBackup(string path, out string? error)
    {
        error = null;
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            var integrity = cmd.ExecuteScalar() as string;
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            {
                error = "The backup file is damaged.";
                return false;
            }
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Businesses', 'Documents', 'SchemaVersion');";
            if (Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) < 3)
            {
                error = "This file is not a Helabill backup.";
                return false;
            }
            return true;
        }
        catch (SqliteException ex)
        {
            error = "The file could not be opened: " + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Replaces the live database with the backup. A safety backup of the current data is taken first and returned.
    /// The caller should reload all state afterwards.
    /// </summary>
    public BackupInfo Restore(string backupPath)
    {
        if (!IsValidBackup(backupPath, out var error))
            throw new ValidationException(error ?? "Invalid backup.");

        var safety = CreateBackup(Path.Combine(BackupFolder,
            $"{ManualPrefix}before-restore-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.hbk"));

        // Copy the backup into the live database through the backup API, so WAL/SHM files stay consistent.
        using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var target = _db.Open())
        {
            source.Open();
            source.BackupDatabase(target);
        }
        _db.ReleaseConnections();
        _db.Migrate(); // an older backup may need newer schema
        return safety;
    }
}
