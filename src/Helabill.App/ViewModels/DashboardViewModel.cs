using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.Services;
using Helabill.Core.Models;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

public sealed record ChartBar(string Label, double Ratio, double SecondaryRatio, string Tooltip, bool IsCurrent);

public sealed record TopClientItem(long ClientId, string Name, string Amount, double Ratio, string Detail);

public sealed record ActivityItem(Activity Activity, string Glyph)
{
    public string Message => Activity.Message;
    public DateTime Timestamp => Activity.Timestamp;
}

public sealed partial class DashboardViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly DashboardService _dashboard;
    private readonly DocumentActions _actions;
    private readonly MainViewModel _shell;
    private readonly Core.Data.DocumentRepository _documents;
    private readonly SampleDataSeeder _seeder;

    public DashboardViewModel(PageContext ctx, DashboardService dashboard, DocumentActions actions, MainViewModel shell,
        Core.Data.DocumentRepository documents, SampleDataSeeder seeder)
    {
        _ctx = ctx;
        _dashboard = dashboard;
        _actions = actions;
        _shell = shell;
        _documents = documents;
        _seeder = seeder;
    }

    public override string Title => "Dashboard";
    public override NavSection Section => NavSection.Dashboard;

    public string Greeting
    {
        get
        {
            var hour = DateTime.Now.Hour;
            var part = hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
            return part;
        }
    }

    public string TodayText => DateTime.Now.ToString("dddd, d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    public string BusinessName => _ctx.State.Business.Name;

    [ObservableProperty] private string _currency = "LKR";
    [ObservableProperty] private decimal _revenueThisMonth;
    [ObservableProperty] private decimal _revenueLastMonth;
    [ObservableProperty] private decimal _revenueThisYear;
    [ObservableProperty] private decimal _outstanding;
    [ObservableProperty] private int _outstandingCount;
    [ObservableProperty] private decimal _overdue;
    [ObservableProperty] private int _overdueCount;
    [ObservableProperty] private decimal _openEstimates;
    [ObservableProperty] private int _openEstimateCount;
    [ObservableProperty] private string _trendText = "";
    [ObservableProperty] private bool _trendUp = true;
    [ObservableProperty] private bool _hasTrend;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _chartMaxLabel = "";

    public ObservableCollection<ChartBar> CashFlow { get; } = new();
    public ObservableCollection<TopClientItem> TopClients { get; } = new();
    public ObservableCollection<Document> OverdueInvoices { get; } = new();
    public ObservableCollection<ActivityItem> Activity { get; } = new();

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        _ctx.State.DataChanged += OnDataChanged;
        await LoadAsync();
    }

    public override void OnNavigatedFrom() => _ctx.State.DataChanged -= OnDataChanged;

    private async void OnDataChanged(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        var business = _ctx.State.Business;
        var today = _ctx.Documents.Today;
        DashboardData data;
        try
        {
            data = await Task.Run(() => _dashboard.Load(business, today));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _ctx.Toasts.Error("Could not load the dashboard: " + ex.Message);
            return;
        }

        Currency = data.Currency;
        RevenueThisMonth = data.RevenueThisMonth;
        RevenueLastMonth = data.RevenueLastMonth;
        RevenueThisYear = data.RevenueThisYear;
        Outstanding = data.Outstanding;
        OutstandingCount = data.OutstandingCount;
        Overdue = data.Overdue;
        OverdueCount = data.OverdueCount;
        OpenEstimates = data.OpenEstimates;
        OpenEstimateCount = data.OpenEstimateCount;

        HasTrend = data.MonthOverMonth is not null;
        TrendUp = (data.MonthOverMonth ?? 0) >= 0;
        TrendText = data.MonthOverMonth is { } m ? $"{(m >= 0 ? "+" : "")}{m:0.#}% vs last month" : "";

        CashFlow.Clear();
        var max = data.CashFlow.Select(c => Math.Max(c.Invoiced, c.Collected)).DefaultIfEmpty(0).Max();
        ChartMaxLabel = max > 0 ? Currencies.FormatCompact(max, data.Currency) : "";
        foreach (var month in data.CashFlow)
        {
            CashFlow.Add(new ChartBar(month.Label,
                max == 0 ? 0 : (double)(month.Collected / max),
                max == 0 ? 0 : (double)(month.Invoiced / max),
                $"{month.Month:MMMM yyyy}\nCollected: {Currencies.FormatMoney(month.Collected, data.Currency)}\nInvoiced: {Currencies.FormatMoney(month.Invoiced, data.Currency)}",
                month == data.CashFlow[^1]));
        }

        TopClients.Clear();
        var top = data.TopClients.Select(t => t.Revenue).DefaultIfEmpty(0).Max();
        foreach (var t in data.TopClients)
            TopClients.Add(new TopClientItem(t.ClientId, t.Name, Currencies.FormatMoney(t.Revenue, data.Currency),
                top == 0 ? 0 : (double)(t.Revenue / top), $"{t.InvoiceCount} invoice{(t.InvoiceCount == 1 ? "" : "s")}"));

        OverdueInvoices.Clear();
        foreach (var d in data.OverdueInvoices) OverdueInvoices.Add(d);

        Activity.Clear();
        foreach (var a in data.RecentActivity)
        {
            var glyph = a.Type switch
            {
                ActivityType.PaymentRecorded => Icons.Payment,
                ActivityType.Sent => Icons.Send,
                ActivityType.Converted => Icons.Convert,
                ActivityType.Deleted => Icons.Delete,
                ActivityType.Restored => Icons.Undo,
                ActivityType.Created => Icons.Add,
                ActivityType.StatusChanged => Icons.Check,
                _ => Icons.Edit,
            };
            Activity.Add(new ActivityItem(a, glyph));
        }

        IsEmpty = data.CashFlow.All(c => c.Invoiced == 0 && c.Collected == 0) && data.OutstandingCount == 0 && data.RecentActivity.Count == 0;
    }

    public string DaysOverdueText(Document d) => $"{StatusRules.DaysOverdue(d, _ctx.Documents.Today)} days overdue";

    [RelayCommand]
    private Task NewInvoice() => _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Invoice));

    [RelayCommand]
    private Task NewEstimate() => _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Estimate));

    [RelayCommand]
    private Task AddClient() => _shell.NewClientCommand.ExecuteAsync(null);

    [RelayCommand]
    private Task RecordPayment() => _shell.RecordPaymentCommand.ExecuteAsync(null);

    [RelayCommand]
    private Task OpenDocument(Document? doc) =>
        doc is null ? Task.CompletedTask : _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(doc.Kind, doc.Id));

    [RelayCommand]
    private async Task OpenActivity(ActivityItem? item)
    {
        if (item?.Activity.DocumentId is long id)
        {
            var doc = _documents.Get(id);
            if (doc is { IsDeleted: false })
                await _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(doc.Kind, doc.Id));
        }
        else if (item?.Activity.ClientId is long clientId)
        {
            await _ctx.Navigation.NavigateAsync<ClientDetailViewModel>(clientId);
        }
    }

    [RelayCommand]
    private Task OpenClient(TopClientItem? item) =>
        item is null ? Task.CompletedTask : _ctx.Navigation.NavigateAsync<ClientDetailViewModel>(item.ClientId);

    [RelayCommand]
    private async Task SendReminder(Document? doc)
    {
        if (doc is null) return;
        await _actions.SendAsync(doc, reminder: true);
    }

    [RelayCommand]
    private Task ViewOverdue() => _ctx.Navigation.NavigateAsync<InvoiceListViewModel>(DocumentStatus.Overdue, clearHistory: true);

    [RelayCommand]
    private Task ViewOutstanding() => _ctx.Navigation.NavigateAsync<InvoiceListViewModel>("open", clearHistory: true);

    [RelayCommand]
    private Task ViewEstimates() => _ctx.Navigation.NavigateAsync<EstimateListViewModel>(clearHistory: true);

    [RelayCommand]
    private Task ViewReports() => _ctx.Navigation.NavigateAsync<ReportsViewModel>(clearHistory: true);

    [RelayCommand]
    private async Task LoadSampleData()
    {
        if (!await _ctx.Dialogs.ConfirmAsync("Load sample data?",
                "This adds a few demo clients, products, invoices and estimates to the current business so you can explore Helabill. You can delete them any time.",
                "Load sample data")) return;
        if (_ctx.Try(() => _seeder.Seed(_ctx.State.Business)))
        {
            _ctx.State.RefreshBusiness();
            _ctx.Toasts.Success("Sample data loaded");
            _ctx.State.NotifyDataChanged();
        }
    }
}
