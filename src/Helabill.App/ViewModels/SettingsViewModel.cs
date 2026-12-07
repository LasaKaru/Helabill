using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.Services;
using Helabill.App.ViewModels.Dialogs;
using Helabill.Core.Data;
using Helabill.Core.Models;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

public enum SettingsSection
{
    Business,
    Invoicing,
    Taxes,
    Email,
    Appearance,
    Backup,
    Businesses,
    About,
}

public sealed record SettingsNavItem(SettingsSection Section, string Title, string Glyph);

public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly BusinessService _businesses;
    private readonly TaxRateRepository _taxRates;
    private readonly ThemeService _theme;
    private readonly BackupService _backups;
    private readonly SmtpSettingsStore _smtpStore;
    private readonly EmailService _email;
    private readonly SampleDataSeeder _seeder;
    private string _savedSnapshot = "";

    public SettingsViewModel(PageContext ctx, BusinessService businesses, TaxRateRepository taxRates, ThemeService theme,
        BackupService backups, SmtpSettingsStore smtpStore, EmailService email, SampleDataSeeder seeder)
    {
        _ctx = ctx;
        _businesses = businesses;
        _taxRates = taxRates;
        _theme = theme;
        _backups = backups;
        _smtpStore = smtpStore;
        _email = email;
        _seeder = seeder;
        _selectedSection = Sections[0];
    }

    public override string Title => "Settings";
    public override NavSection Section => NavSection.Settings;

    public IReadOnlyList<SettingsNavItem> Sections { get; } = new[]
    {
        new SettingsNavItem(SettingsSection.Business, "Business profile", Icons.Business),
        new SettingsNavItem(SettingsSection.Invoicing, "Invoices & estimates", Icons.Invoice),
        new SettingsNavItem(SettingsSection.Taxes, "Tax rates", Icons.Tag),
        new SettingsNavItem(SettingsSection.Email, "Email", Icons.Mail),
        new SettingsNavItem(SettingsSection.Appearance, "Appearance", ""),
        new SettingsNavItem(SettingsSection.Backup, "Backup & data", Icons.Backup),
        new SettingsNavItem(SettingsSection.Businesses, "Business profiles", Icons.Clients),
        new SettingsNavItem(SettingsSection.About, "About", Icons.Info),
    };

    [ObservableProperty] private SettingsNavItem _selectedSection;
    [ObservableProperty] private BusinessProfile _profile = new();
    [ObservableProperty] private byte[]? _logo;
    [ObservableProperty] private CurrencyInfo _defaultCurrency = Currencies.Get("LKR");
    [ObservableProperty] private string _newTaxName = "";
    [ObservableProperty] private decimal _newTaxRate;
    [ObservableProperty] private SmtpSettings _smtp = new();
    [ObservableProperty] private string _smtpPassword = "";
    [ObservableProperty] private AppTheme _themeChoice;
    [ObservableProperty] private string _accentHex = "";
    [ObservableProperty] private string _invoiceNumberPreview = "";
    [ObservableProperty] private string _estimateNumberPreview = "";

    public ObservableCollection<TaxRate> TaxRates { get; } = new();
    public ObservableCollection<BackupInfo> Backups { get; } = new();
    public ObservableCollection<BusinessProfile> AllBusinesses { get; } = new();
    public IReadOnlyList<CurrencyInfo> CurrencyOptions => Currencies.All;
    public IReadOnlyList<string> AccentSwatches => ThemeService.AccentPresets;
    public IReadOnlyList<DocumentTemplate> TemplateOptions { get; } = Enum.GetValues<DocumentTemplate>();
    public IReadOnlyList<int> PaddingOptions { get; } = new[] { 1, 2, 3, 4, 5, 6 };

    public string DataFolder => AppPaths.DataFolder;
    public string BackupFolder => _backups.BackupFolder;
    public string AppVersion => "Version " + (typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
    public long CurrentBusinessId => _ctx.State.BusinessId;

    partial void OnThemeChoiceChanged(AppTheme value)
    {
        if (value != _theme.Theme) _theme.SetTheme(value);
    }

    partial void OnSelectedSectionChanged(SettingsNavItem value)
    {
        if (value.Section == SettingsSection.Backup) LoadBackups();
    }

    public override Task OnNavigatedToAsync(object? parameter)
    {
        LoadTaxes();   // before LoadProfile: its snapshot includes the tax rates
        LoadProfile();
        LoadBackups();
        LoadBusinesses();
        Smtp = _smtpStore.Load();
        SmtpPassword = Smtp.Password;
        ThemeChoice = _theme.Theme;
        AccentHex = $"#{_theme.Accent.R:X2}{_theme.Accent.G:X2}{_theme.Accent.B:X2}";
        if (parameter is SettingsSection section) SelectedSection = Sections.First(s => s.Section == section);
        return Task.CompletedTask;
    }

    private void LoadProfile()
    {
        var p = _businesses.Get(_ctx.State.BusinessId) ?? _ctx.State.Business;
        Profile = p;
        Logo = p.Logo;
        DefaultCurrency = Currencies.Get(p.DefaultCurrency);
        _savedSnapshot = Snapshot();
        UpdateNumberPreview();
    }

    private string Snapshot()
    {
        Profile.Logo = Logo;
        Profile.DefaultCurrency = DefaultCurrency.Code;
        return JsonSerializer.Serialize(Profile) + JsonSerializer.Serialize(TaxRates);
    }

    private void LoadTaxes()
    {
        TaxRates.Clear();
        foreach (var t in _taxRates.GetAll(_ctx.State.BusinessId)) TaxRates.Add(t);
    }

    private void LoadBackups()
    {
        Backups.Clear();
        foreach (var b in _backups.List()) Backups.Add(b);
    }

    private void LoadBusinesses()
    {
        AllBusinesses.Clear();
        foreach (var b in _businesses.GetAll()) AllBusinesses.Add(b);
        OnPropertyChanged(nameof(CurrentBusinessId));
    }

    [RelayCommand]
    private void UpdateNumberPreview()
    {
        InvoiceNumberPreview = BusinessRepository.Format(Profile.InvoicePrefix ?? "", Math.Max(1, Profile.NextInvoiceNumber), Profile.NumberPadding);
        EstimateNumberPreview = BusinessRepository.Format(Profile.EstimatePrefix ?? "", Math.Max(1, Profile.NextEstimateNumber), Profile.NumberPadding);
    }

    // ---- save ----------------------------------------------------------------------------------------------

    [RelayCommand]
    private void Save()
    {
        Profile.Logo = Logo;
        Profile.DefaultCurrency = DefaultCurrency.Code;
        Profile.BrandColor = DocumentPdfColor(Profile.BrandColor);
        var ok = _ctx.Try(() =>
        {
            foreach (var t in TaxRates)
            {
                if (string.IsNullOrWhiteSpace(t.Name)) throw new ValidationException("Tax rates need a name.");
                if (t.Rate < 0 || t.Rate > 100) throw new ValidationException($"{t.Name}: the rate must be between 0 and 100.");
            }
            _businesses.Save(Profile);
            foreach (var t in TaxRates) _taxRates.Save(t);
        });
        if (!ok) return;
        _ctx.State.RefreshBusiness();
        LoadTaxes();
        LoadBusinesses();
        _savedSnapshot = Snapshot();
        UpdateNumberPreview();
        _ctx.Toasts.Success("Settings saved");
    }

    private static string DocumentPdfColor(string? hex) =>
        ThemeService.TryParseColor(hex) is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "#4F46E5";

    public override async Task<bool> CanNavigateAwayAsync()
    {
        if (Snapshot() == _savedSnapshot) return true;
        var answer = await _ctx.Dialogs.AskSaveChangesAsync("your settings");
        if (answer is null) return false;
        if (answer == true) Save();
        return true;
    }

    // ---- logo ----------------------------------------------------------------------------------------------

    [RelayCommand]
    private void ChooseLogo()
    {
        var path = _ctx.Files.OpenFile("Choose your logo", "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg");
        if (path is null) return;
        _ctx.Try(() =>
        {
            var info = new FileInfo(path);
            if (info.Length > 2 * 1024 * 1024) throw new ValidationException("Please choose an image smaller than 2 MB.");
            Logo = File.ReadAllBytes(path);
        });
    }

    [RelayCommand]
    private void RemoveLogo() => Logo = null;

    [RelayCommand]
    private void SetBrandColor(string hex)
    {
        Profile.BrandColor = hex;
        OnPropertyChanged(nameof(Profile));
    }

    // ---- taxes ---------------------------------------------------------------------------------------------

    [RelayCommand]
    private void AddTax()
    {
        if (string.IsNullOrWhiteSpace(NewTaxName))
        {
            _ctx.Toasts.Warning("Give the tax a name, e.g. VAT.");
            return;
        }
        var t = new TaxRate { BusinessId = _ctx.State.BusinessId, Name = NewTaxName.Trim(), Rate = NewTaxRate };
        if (_ctx.Try(() => _taxRates.Save(t)))
        {
            TaxRates.Add(t);
            NewTaxName = "";
            NewTaxRate = 0;
            _savedSnapshot = Snapshot();
            _ctx.Toasts.Success($"{t.Display} added");
        }
    }

    [RelayCommand]
    private async Task DeleteTax(TaxRate? t)
    {
        if (t is null) return;
        if (!await _ctx.Dialogs.ConfirmAsync($"Delete {t.Display}?", "Existing invoices keep the tax they were created with.", "Delete", destructive: true))
            return;
        if (_ctx.Try(() => _taxRates.Delete(t.Id)))
        {
            TaxRates.Remove(t);
            _savedSnapshot = Snapshot();
        }
    }

    [RelayCommand]
    private void MakeDefaultTax(TaxRate? t)
    {
        if (t is null) return;
        var wasDefault = t.IsDefault;
        foreach (var x in TaxRates) x.IsDefault = false;
        t.IsDefault = !wasDefault;
        if (_ctx.Try(() => { foreach (var x in TaxRates) _taxRates.Save(x); }))
        {
            LoadTaxes();
            _savedSnapshot = Snapshot();
            _ctx.Toasts.Success(t.IsDefault ? $"{t.Name} is now applied to new line items" : "No default tax");
        }
    }

    // ---- email ---------------------------------------------------------------------------------------------

    [RelayCommand]
    private void SaveEmail()
    {
        Smtp.Password = SmtpPassword;
        if (_ctx.Try(() => _smtpStore.Save(Smtp)))
        {
            Save();
        }
    }

    [RelayCommand]
    private async Task SendTestEmail()
    {
        Smtp.Password = SmtpPassword;
        if (!Smtp.IsConfigured)
        {
            _ctx.Toasts.Warning("Enter the SMTP server and your from address first.");
            return;
        }
        await _ctx.TryAsync(async () =>
        {
            await _email.SendAsync(Smtp, new EmailMessage(Smtp.FromAddress, null, "Helabill test email",
                "Your email settings work. Invoices and estimates can now be sent straight from Helabill.", Array.Empty<EmailAttachment>()));
            _ctx.Toasts.Success($"Test email sent to {Smtp.FromAddress}");
        });
    }

    // ---- appearance ----------------------------------------------------------------------------------------

    [RelayCommand]
    private void SetAccent(string hex)
    {
        if (ThemeService.TryParseColor(hex) is not { } color) return;
        _theme.SetAccent(color);
        AccentHex = hex;
    }

    [RelayCommand]
    private void ApplyCustomAccent()
    {
        if (ThemeService.TryParseColor(AccentHex) is { } color) _theme.SetAccent(color);
        else _ctx.Toasts.Warning("Use a hex color such as #4F46E5.");
    }

    // ---- backup --------------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task BackupNow()
    {
        await _ctx.TryAsync(async () =>
        {
            var info = await Task.Run(() => _backups.CreateBackup());
            LoadBackups();
            _ctx.Toasts.Success($"Backup created ({info.FileName})");
        });
    }

    [RelayCommand]
    private async Task BackupTo()
    {
        var path = _ctx.Files.SaveFile("Save a backup", $"Helabill backup {DateTime.Now:yyyy-MM-dd}.hbk", "Helabill backup (*.hbk)|*.hbk", ".hbk");
        if (path is null) return;
        await _ctx.TryAsync(async () =>
        {
            await Task.Run(() => _backups.CreateBackup(path));
            _ctx.Toasts.Show("Backup saved", ToastKind.Success, "Show", () => _ctx.Shell.RevealInExplorer(path));
        });
    }

    [RelayCommand]
    private async Task RestoreFromFile()
    {
        var path = _ctx.Files.OpenFile("Restore from backup", "Helabill backup (*.hbk;*.db)|*.hbk;*.db|All files|*.*");
        if (path is not null) await RestoreAsync(path);
    }

    [RelayCommand]
    private async Task RestoreBackup(BackupInfo? backup)
    {
        if (backup is not null) await RestoreAsync(backup.Path);
    }

    private async Task RestoreAsync(string path)
    {
        if (!BackupService.IsValidBackup(path, out var error))
        {
            await _ctx.Dialogs.AlertAsync("Can't restore this file", error ?? "The file is not a valid Helabill backup.");
            return;
        }
        if (!await _ctx.Dialogs.ConfirmAsync("Restore this backup?",
                "All current data will be replaced with the backup. A safety copy of your current data is saved first, so you can go back.",
                "Restore", destructive: true)) return;

        await _ctx.TryAsync(async () =>
        {
            await Task.Run(() => _backups.Restore(path));
            _ctx.State.Load();
            _ctx.Documents.RefreshStatuses(_ctx.State.BusinessId);
            _savedSnapshot = "";
            _ctx.Toasts.Success("Backup restored");
            await _ctx.Navigation.NavigateAsync<DashboardViewModel>(clearHistory: true);
        });
    }

    [RelayCommand]
    private void OpenBackupFolder() => _ctx.Try(() => _ctx.Shell.Open(_backups.BackupFolder));

    [RelayCommand]
    private void OpenDataFolder() => _ctx.Try(() => _ctx.Shell.Open(AppPaths.DataFolder));

    [RelayCommand]
    private async Task LoadSampleData()
    {
        if (!await _ctx.Dialogs.ConfirmAsync("Load sample data?",
                "Adds demo clients, products, invoices and estimates to the current business profile.", "Load sample data")) return;
        if (_ctx.Try(() => _seeder.Seed(_businesses.Get(_ctx.State.BusinessId)!)))
        {
            _ctx.State.RefreshBusiness();
            LoadTaxes();
            LoadProfile();
            _ctx.State.NotifyDataChanged();
            _ctx.Toasts.Success("Sample data loaded");
        }
    }

    // ---- business profiles ---------------------------------------------------------------------------------

    [RelayCommand]
    private async Task AddBusiness()
    {
        var dialog = new InputDialogViewModel("New business profile", "Business name", "", "Create");
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return;
        var current = _ctx.State.Business;
        var profile = new BusinessProfile
        {
            Name = dialog.Value.Trim(),
            DefaultCurrency = current.DefaultCurrency,
            BrandColor = current.BrandColor,
        };
        if (!_ctx.Try(() => _businesses.Create(profile))) return;
        _ctx.State.ReloadBusinesses();
        _ctx.State.SwitchTo(profile);
        _ctx.Toasts.Success($"Created and switched to {profile.Name}");
        await _ctx.Navigation.NavigateAsync<SettingsViewModel>(SettingsSection.Business, clearHistory: true);
    }

    [RelayCommand]
    private async Task SwitchToBusiness(BusinessProfile? profile)
    {
        if (profile is null || profile.Id == _ctx.State.BusinessId) return;
        _savedSnapshot = Snapshot(); // switching discards nothing important here; avoid the save prompt loop
        _ctx.State.SwitchTo(profile);
        _ctx.Documents.RefreshStatuses(profile.Id);
        _ctx.Toasts.Info($"Switched to {profile.Name}");
        await _ctx.Navigation.NavigateAsync<SettingsViewModel>(SettingsSection.Businesses, clearHistory: true);
    }

    [RelayCommand]
    private async Task DeleteBusiness(BusinessProfile? profile)
    {
        if (profile is null) return;
        if (profile.Id == _ctx.State.BusinessId)
        {
            _ctx.Toasts.Info("Switch to another business before deleting this one.");
            return;
        }
        if (!await _ctx.Dialogs.ConfirmAsync($"Delete {profile.Name}?",
                "This permanently deletes the business profile with all its clients, products, invoices, estimates and payments. " +
                "A safety backup is created automatically first.", "Delete permanently", destructive: true)) return;
        if (_ctx.Try(() =>
            {
                _backups.CreateBackup(Path.Combine(_backups.BackupFolder, $"manual-before-delete-{DateTime.Now:yyyyMMdd-HHmmss}.hbk"));
                _businesses.Delete(profile.Id);
            }))
        {
            _ctx.State.ReloadBusinesses();
            LoadBusinesses();
            _ctx.Toasts.Success($"Deleted {profile.Name}");
        }
    }
}
