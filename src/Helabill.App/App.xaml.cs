using System.IO;
using System.Windows;
using System.Windows.Threading;
using Helabill.App.Services;
using Helabill.App.ViewModels;
using Helabill.Core.Data;
using Helabill.Core.Pdf;
using Helabill.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Helabill.App;

public partial class App : Application
{
    public static IServiceProvider? Services { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log(args.Exception);
            args.SetObserved();
        };

        Directory.CreateDirectory(AppPaths.DataFolder);
        var database = new Database(AppPaths.DatabasePath);
        try
        {
            database.Migrate();
        }
        catch (Exception ex)
        {
            Log(ex);
            MessageBox.Show($"Helabill could not open its database:\n\n{ex.Message}\n\nLocation: {AppPaths.DatabasePath}",
                "Helabill", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        Services = ConfigureServices(database);

        Services.GetRequiredService<ThemeService>().Initialize();
        var state = Services.GetRequiredService<AppState>();
        state.Load();
        Services.GetRequiredService<DocumentService>().RefreshStatuses(state.BusinessId);
        DocumentPdfRenderer.EnsureInitialized();

        var window = new MainWindow { DataContext = Services.GetRequiredService<MainViewModel>() };
        MainWindow = window;
        window.Show();

        // Daily automatic backup off the UI thread.
        var backups = Services.GetRequiredService<BackupService>();
        _ = Task.Run(() =>
        {
            try { backups.RunAutomaticBackupIfDue(); }
            catch (Exception ex) { Log(ex); }
        });
    }

    private static IServiceProvider ConfigureServices(Database database)
    {
        var s = new ServiceCollection();

        // Core
        s.AddSingleton(database);
        s.AddSingleton<BusinessRepository>();
        s.AddSingleton<ClientRepository>();
        s.AddSingleton<ProductRepository>();
        s.AddSingleton<TaxRateRepository>();
        s.AddSingleton<DocumentRepository>();
        s.AddSingleton<ActivityRepository>();
        s.AddSingleton<SettingsRepository>();
        s.AddSingleton(sp => new DocumentService(sp.GetRequiredService<Database>(), sp.GetRequiredService<DocumentRepository>(),
            sp.GetRequiredService<BusinessRepository>(), sp.GetRequiredService<ActivityRepository>()));
        s.AddSingleton<BusinessService>();
        s.AddSingleton<DashboardService>();
        s.AddSingleton<ReportService>();
        s.AddSingleton<EmailService>();
        s.AddSingleton<SampleDataSeeder>();
        s.AddSingleton(sp => new BackupService(sp.GetRequiredService<Database>(), AppPaths.BackupFolder));

        // App services
        s.AddSingleton<AppState>();
        s.AddSingleton<ThemeService>();
        s.AddSingleton<NavigationService>();
        s.AddSingleton<DialogService>();
        s.AddSingleton<ToastService>();
        s.AddSingleton<FileDialogService>();
        s.AddSingleton<ShellService>();
        s.AddSingleton<PrintService>();
        s.AddSingleton<SmtpSettingsStore>();
        s.AddSingleton<PageContext>();
        s.AddSingleton<DocumentActions>();

        // View models
        s.AddSingleton<MainViewModel>();
        s.AddTransient<DashboardViewModel>();
        s.AddTransient<InvoiceListViewModel>();
        s.AddTransient<EstimateListViewModel>();
        s.AddTransient<DocumentEditorViewModel>();
        s.AddTransient<ClientListViewModel>();
        s.AddTransient<ClientDetailViewModel>();
        s.AddTransient<ProductListViewModel>();
        s.AddTransient<ReportsViewModel>();
        s.AddTransient<SettingsViewModel>();

        return s.BuildServiceProvider();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        var message = e.Exception is ValidationException ? e.Exception.Message : "Something went wrong: " + e.Exception.Message;
        if (Services?.GetService<ToastService>() is { } toasts && MainWindow?.IsLoaded == true)
            toasts.Error(message);
        else
            MessageBox.Show(message, "Helabill", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            File.AppendAllText(AppPaths.LogPath, $"[{DateTime.Now:O}] {ex}\n\n");
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}
