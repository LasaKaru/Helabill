using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Helabill.Core.Data;
using Helabill.Core.Services;
using Microsoft.Win32;

namespace Helabill.App.Services;

public static class AppPaths
{
    public static string DataFolder { get; } =
        Environment.GetEnvironmentVariable("HELABILL_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Helabill");

    public static string DatabasePath => Path.Combine(DataFolder, "helabill.db");
    public static string BackupFolder => Path.Combine(DataFolder, "Backups");
    public static string TempFolder => Path.Combine(Path.GetTempPath(), "Helabill");
    public static string LogPath => Path.Combine(DataFolder, "error.log");
}

public sealed class FileDialogService
{
    public string? SaveFile(string title, string fileName, string filter, string? defaultExt = null)
    {
        var dlg = new SaveFileDialog { Title = title, FileName = fileName, Filter = filter, DefaultExt = defaultExt ?? "", AddExtension = true };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }

    public string? OpenFile(string title, string filter)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }

    public string[] OpenFiles(string title, string filter)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = true };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileNames : Array.Empty<string>();
    }

    public string? PickFolder(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FolderName : null;
    }
}

public sealed class ShellService
{
    public void Open(string pathOrUrl)
    {
        Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true });
    }

    public void RevealInExplorer(string path)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    /// <summary>Writes bytes to a temp file with a friendly name and returns the path.</summary>
    public string WriteTemp(string fileName, byte[] data)
    {
        Directory.CreateDirectory(AppPaths.TempFolder);
        var path = Path.Combine(AppPaths.TempFolder, fileName);
        File.WriteAllBytes(path, data);
        return path;
    }
}

/// <summary>Stores SMTP settings with the password encrypted for the current Windows user (DPAPI).</summary>
public sealed class SmtpSettingsStore
{
    private const string Key = "Smtp";
    private readonly SettingsRepository _settings;

    public SmtpSettingsStore(SettingsRepository settings) => _settings = settings;

    public SmtpSettings Load()
    {
        var json = _settings.Get(Key);
        if (string.IsNullOrWhiteSpace(json)) return new SmtpSettings();
        try
        {
            var s = JsonSerializer.Deserialize<SmtpSettings>(json) ?? new SmtpSettings();
            s.Password = Unprotect(s.Password);
            return s;
        }
        catch (Exception)
        {
            return new SmtpSettings();
        }
    }

    public void Save(SmtpSettings settings)
    {
        var copy = new SmtpSettings
        {
            Host = settings.Host.Trim(), Port = settings.Port, UseSsl = settings.UseSsl, UserName = settings.UserName.Trim(),
            FromAddress = settings.FromAddress.Trim(), FromName = settings.FromName.Trim(), Password = Protect(settings.Password),
        };
        _settings.Set(Key, JsonSerializer.Serialize(copy));
    }

    private static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    private static string Unprotect(string cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return "";
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(cipher), null, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            return ""; // different user/machine: user must re-enter the password
        }
    }
}

/// <summary>Prints rendered pages (PNG) through the standard Windows print dialog.</summary>
public sealed class PrintService
{
    public bool Print(IReadOnlyList<byte[]> pages, string description)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return false;

        var doc = new FixedDocument();
        var size = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        doc.DocumentPaginator.PageSize = size;

        foreach (var png in pages)
        {
            var image = LoadImage(png);
            var page = new FixedPage { Width = size.Width, Height = size.Height, Background = Brushes.White };
            var img = new System.Windows.Controls.Image { Source = image, Width = size.Width, Height = size.Height, Stretch = Stretch.Uniform };
            page.Children.Add(img);
            var content = new PageContent();
            ((System.Windows.Markup.IAddChild)content).AddChild(page);
            doc.Pages.Add(content);
        }

        dialog.PrintDocument(doc.DocumentPaginator, description);
        return true;
    }

    public static BitmapImage LoadImage(byte[] data)
    {
        var bmp = new BitmapImage();
        using var ms = new MemoryStream(data);
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
}
