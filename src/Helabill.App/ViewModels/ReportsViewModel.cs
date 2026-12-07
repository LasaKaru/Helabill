using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.Services;
using Helabill.Core.Data;
using Helabill.Core.Models;
using Helabill.Core.Pdf;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

public sealed record ReportRequest(ReportKind Kind, long? ClientId = null);

public sealed record ReportOption(ReportKind Kind, string Title, string Description, string Glyph, bool UsesPeriod = true, bool UsesClient = false);

public sealed record ChartItem(string Label, string Value, double Ratio);

public enum PeriodPreset
{
    ThisMonth,
    LastMonth,
    ThisQuarter,
    ThisYear,
    LastYear,
    Last12Months,
    Custom,
}

public sealed record PeriodOption(PeriodPreset Preset, string Label);

public sealed partial class ReportsViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly ReportService _reports;
    private readonly ClientRepository _clients;
    private bool _suppress;

    public ReportsViewModel(PageContext ctx, ReportService reports, ClientRepository clients)
    {
        _ctx = ctx;
        _reports = reports;
        _clients = clients;
        _selectedReport = Reports[0];
        _selectedPeriod = Periods.First(p => p.Preset == PeriodPreset.Last12Months);
        ApplyPreset(_selectedPeriod.Preset);
    }

    public override string Title => "Reports";
    public override NavSection Section => NavSection.Reports;

    public IReadOnlyList<ReportOption> Reports { get; } = new[]
    {
        new ReportOption(ReportKind.RevenueByMonth, "Revenue", "Invoiced vs collected, month by month", Icons.Reports),
        new ReportOption(ReportKind.Outstanding, "Outstanding", "Unpaid invoices and aging", Icons.Clock, UsesPeriod: false),
        new ReportOption(ReportKind.ClientStatement, "Client statement", "Charges, payments and running balance", Icons.Client, UsesClient: true),
        new ReportOption(ReportKind.TaxSummary, "Tax summary", "Tax collected by rate", Icons.Tag),
        new ReportOption(ReportKind.RevenueByClient, "By client", "Who your revenue comes from", Icons.Clients),
        new ReportOption(ReportKind.RevenueByItem, "By product / service", "What earns the most", Icons.Products),
        new ReportOption(ReportKind.Payments, "Payments", "Every payment received", Icons.Payment),
    };

    public IReadOnlyList<PeriodOption> Periods { get; } = new[]
    {
        new PeriodOption(PeriodPreset.ThisMonth, "This month"),
        new PeriodOption(PeriodPreset.LastMonth, "Last month"),
        new PeriodOption(PeriodPreset.ThisQuarter, "This quarter"),
        new PeriodOption(PeriodPreset.ThisYear, "This year"),
        new PeriodOption(PeriodPreset.LastYear, "Last year"),
        new PeriodOption(PeriodPreset.Last12Months, "Last 12 months"),
        new PeriodOption(PeriodPreset.Custom, "Custom range"),
    };

    public ObservableCollection<Client> Clients { get; } = new();
    public ObservableCollection<ChartItem> Chart { get; } = new();

    [ObservableProperty] private ReportOption _selectedReport;
    [ObservableProperty] private PeriodOption _selectedPeriod;
    [ObservableProperty] private DateOnly _from;
    [ObservableProperty] private DateOnly _to;
    [ObservableProperty] private Client? _selectedClient;
    [ObservableProperty] private ReportResult? _result;
    [ObservableProperty] private bool _hasRows;
    [ObservableProperty] private bool _hasChart;

    /// <summary>Raised so the view can rebuild its DataGrid columns.</summary>
    public event EventHandler? ResultChanged;

    partial void OnSelectedReportChanged(ReportOption value) => Run();
    partial void OnSelectedClientChanged(Client? value) => Run();

    partial void OnSelectedPeriodChanged(PeriodOption value)
    {
        if (value.Preset != PeriodPreset.Custom) ApplyPreset(value.Preset);
        Run();
    }

    partial void OnFromChanged(DateOnly value)
    {
        if (!_suppress) MarkCustom();
    }

    partial void OnToChanged(DateOnly value)
    {
        if (!_suppress) MarkCustom();
    }

    private void MarkCustom()
    {
        _suppress = true;
        SelectedPeriod = Periods.First(p => p.Preset == PeriodPreset.Custom);
        _suppress = false;
        Run();
    }

    private void ApplyPreset(PeriodPreset preset)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var quarterStart = new DateOnly(today.Year, ((today.Month - 1) / 3) * 3 + 1, 1);
        var (from, to) = preset switch
        {
            PeriodPreset.ThisMonth => (monthStart, monthStart.AddMonths(1).AddDays(-1)),
            PeriodPreset.LastMonth => (monthStart.AddMonths(-1), monthStart.AddDays(-1)),
            PeriodPreset.ThisQuarter => (quarterStart, quarterStart.AddMonths(3).AddDays(-1)),
            PeriodPreset.ThisYear => (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
            PeriodPreset.LastYear => (new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31)),
            _ => (monthStart.AddMonths(-11), monthStart.AddMonths(1).AddDays(-1)),
        };
        _suppress = true;
        From = from;
        To = to;
        _suppress = false;
    }

    public override Task OnNavigatedToAsync(object? parameter)
    {
        foreach (var c in _clients.GetAll(_ctx.State.BusinessId)) Clients.Add(c);
        _suppress = true;
        if (parameter is ReportRequest request)
        {
            SelectedReport = Reports.First(r => r.Kind == request.Kind);
            if (request.ClientId is long id) SelectedClient = Clients.FirstOrDefault(c => c.Id == id);
        }
        SelectedClient ??= Clients.FirstOrDefault();
        _suppress = false;
        Run();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void SelectReport(ReportOption option) => SelectedReport = option;

    private void Run()
    {
        if (_suppress) return;
        var biz = _ctx.State.Business;
        var from = From <= To ? From : To;
        var to = From <= To ? To : From;
        ReportResult? result = null;
        _ctx.Try(() =>
        {
            result = SelectedReport.Kind switch
            {
                ReportKind.RevenueByMonth => _reports.RevenueByMonth(biz, from, to),
                ReportKind.Outstanding => _reports.Outstanding(biz, _ctx.Documents.Today),
                ReportKind.ClientStatement => SelectedClient is null ? null : _reports.ClientStatement(biz, SelectedClient.Id, from, to),
                ReportKind.TaxSummary => _reports.TaxSummary(biz, from, to),
                ReportKind.RevenueByClient => _reports.RevenueByClient(biz, from, to),
                ReportKind.RevenueByItem => _reports.RevenueByItem(biz, from, to),
                ReportKind.Payments => _reports.Payments(biz, from, to),
                _ => null,
            };
        });

        Result = result;
        HasRows = result is { Rows.Count: > 0 };
        Chart.Clear();
        if (result is not null)
        {
            var max = result.Chart.Select(c => Math.Abs(c.Value)).DefaultIfEmpty(0).Max();
            foreach (var (label, value) in result.Chart.Take(12))
                Chart.Add(new ChartItem(label, Currencies.FormatCompact(value, biz.DefaultCurrency), max == 0 ? 0 : (double)(Math.Abs(value) / max)));
        }
        HasChart = Chart.Count > 0 && Chart.Any(c => c.Ratio > 0);
        ResultChanged?.Invoke(this, EventArgs.Empty);
    }

    private string FileStem => $"{Result?.Title ?? "Report"} {From:yyyy-MM-dd} to {To:yyyy-MM-dd}"
        .Replace('—', '-').Replace('/', '-').Replace('\\', '-').Replace(':', '-');

    [RelayCommand]
    private async Task ExportCsv()
    {
        if (Result is null) return;
        var path = _ctx.Files.SaveFile("Export report", FileStem + ".csv", "CSV (opens in Excel) (*.csv)|*.csv", ".csv");
        if (path is null) return;
        await _ctx.TryAsync(async () =>
        {
            await File.WriteAllTextAsync(path, Result.ToCsv(), new UTF8Encoding(true));
            _ctx.Toasts.Show("Report exported", ToastKind.Success, "Open", () => _ctx.Shell.Open(path));
        });
    }

    [RelayCommand]
    private async Task ExportPdf()
    {
        if (Result is null) return;
        var path = _ctx.Files.SaveFile("Export report", FileStem + ".pdf", "PDF document (*.pdf)|*.pdf", ".pdf");
        if (path is null) return;
        var report = Result;
        var biz = _ctx.State.Business;
        await _ctx.TryAsync(async () =>
        {
            var bytes = await Task.Run(() => ReportPdfRenderer.Generate(report, biz));
            await File.WriteAllBytesAsync(path, bytes);
            _ctx.Toasts.Show("Report exported", ToastKind.Success, "Open", () => _ctx.Shell.Open(path));
        });
    }
}
