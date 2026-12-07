using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.Services;
using Helabill.App.ViewModels.Dialogs;
using Helabill.Core.Data;
using Helabill.Core.Models;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

public sealed record ClientRow(Client Client, decimal Outstanding, decimal Billed, int DocumentCount, string Currency)
{
    public string OutstandingText => Outstanding == 0 ? "—" : Currencies.FormatMoney(Outstanding, Currency);
    public string BilledText => Currencies.FormatMoney(Billed, Currency);
    public bool HasOutstanding => Outstanding > 0;
}

public sealed partial class ClientListViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly ClientRepository _clients;
    private readonly ObservableCollection<ClientRow> _rows = new();

    public ClientListViewModel(PageContext ctx, ClientRepository clients)
    {
        _ctx = ctx;
        _clients = clients;
        RowsView = CollectionViewSource.GetDefaultView(_rows);
        RowsView.Filter = o => o is ClientRow r && Matches(r);
    }

    public override string Title => "Clients";
    public override NavSection Section => NavSection.Clients;

    public ICollectionView RowsView { get; }
    public ObservableCollection<string> Tags { get; } = new();

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string? _selectedTag;
    [ObservableProperty] private bool _hasAny;
    [ObservableProperty] private bool _hasVisible = true;
    [ObservableProperty] private bool _onlyWithBalance;
    [ObservableProperty] private int _clientCount;
    [ObservableProperty] private decimal _totalOutstanding;
    [ObservableProperty] private string _currency = "LKR";

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnSelectedTagChanged(string? value) => Refresh();
    partial void OnOnlyWithBalanceChanged(bool value) => Refresh();

    private bool Matches(ClientRow r)
    {
        if (OnlyWithBalance && r.Outstanding <= 0) return false;
        if (!string.IsNullOrEmpty(SelectedTag) && !r.Client.TagList.Contains(SelectedTag, StringComparer.OrdinalIgnoreCase)) return false;
        var q = SearchText.Trim();
        if (q.Length == 0) return true;
        var c = r.Client;
        return c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
               || (c.Company?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || (c.Email?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || (c.Phone?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || (c.Tags?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void Refresh()
    {
        RowsView.Refresh();
        HasVisible = !RowsView.IsEmpty;
    }

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        _ctx.State.DataChanged += OnDataChanged;
        await LoadAsync();
    }

    public override void OnNavigatedFrom() => _ctx.State.DataChanged -= OnDataChanged;

    private async void OnDataChanged(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        var businessId = _ctx.State.BusinessId;
        var cur = _ctx.State.Business.DefaultCurrency;
        var (clients, balances) = await Task.Run(() => (_clients.GetAll(businessId), _clients.GetBalances(businessId)));

        _rows.Clear();
        foreach (var c in clients)
        {
            balances.TryGetValue(c.Id, out var b);
            _rows.Add(new ClientRow(c, b.Outstanding, b.Billed, b.DocumentCount, c.Currency ?? cur));
        }

        var selected = SelectedTag;
        Tags.Clear();
        Tags.Add("");
        foreach (var t in clients.SelectMany(c => c.TagList).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t)) Tags.Add(t);
        SelectedTag = selected is not null && Tags.Contains(selected) ? selected : "";

        HasAny = _rows.Count > 0;
        ClientCount = _rows.Count;
        Currency = cur;
        TotalOutstanding = _rows.Where(r => r.Currency == cur).Sum(r => r.Outstanding);
        Refresh();
    }

    [RelayCommand]
    private async Task Add()
    {
        var dialog = new ClientEditorDialogViewModel(new Client { BusinessId = _ctx.State.BusinessId, Currency = _ctx.State.Business.DefaultCurrency });
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return;
        if (_ctx.Try(() => _clients.Save(dialog.Result)))
        {
            _ctx.Toasts.Success($"{dialog.Result.Name} added");
            _ctx.State.NotifyDataChanged();
        }
    }

    [RelayCommand]
    private Task Open(ClientRow? row) =>
        row is null ? Task.CompletedTask : _ctx.Navigation.NavigateAsync<ClientDetailViewModel>(row.Client.Id);

    [RelayCommand]
    private async Task Edit(ClientRow? row)
    {
        if (row is null) return;
        var dialog = new ClientEditorDialogViewModel(row.Client);
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return;
        if (_ctx.Try(() => _clients.Save(dialog.Result)))
        {
            _ctx.Toasts.Success("Client updated");
            _ctx.State.NotifyDataChanged();
        }
    }

    [RelayCommand]
    private Task NewInvoice(ClientRow? row) =>
        row is null ? Task.CompletedTask : _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Invoice, null, row.Client.Id));

    [RelayCommand]
    private async Task Delete(ClientRow? row)
    {
        if (row is null) return;
        await ClientActions.DeleteAsync(_ctx, _clients, row.Client, row.DocumentCount);
    }

    [RelayCommand]
    private async Task Import()
    {
        var path = _ctx.Files.OpenFile("Import clients from CSV", "CSV files (*.csv)|*.csv|All files|*.*");
        if (path is null) return;
        await _ctx.TryAsync(async () =>
        {
            var text = await File.ReadAllTextAsync(path);
            var imported = Csv.ImportClients(text, _ctx.State.BusinessId);
            if (imported.Count == 0)
            {
                _ctx.Toasts.Warning("No clients were found in that file.");
                return;
            }

            var existing = _clients.GetAll(_ctx.State.BusinessId);
            bool IsDuplicate(Client c) => existing.Any(e =>
                string.Equals(e.Name, c.Name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Email ?? "", c.Email ?? "", StringComparison.OrdinalIgnoreCase));
            var fresh = imported.Where(c => !IsDuplicate(c)).ToList();

            if (!await _ctx.Dialogs.ConfirmAsync("Import clients?",
                    $"{fresh.Count} new client{(fresh.Count == 1 ? "" : "s")} will be added." +
                    (imported.Count > fresh.Count ? $" {imported.Count - fresh.Count} duplicate{(imported.Count - fresh.Count == 1 ? " was" : "s were")} skipped." : ""),
                    "Import")) return;

            foreach (var c in fresh) _clients.Save(c);
            _ctx.Toasts.Success($"Imported {fresh.Count} client{(fresh.Count == 1 ? "" : "s")}");
            _ctx.State.NotifyDataChanged();
        });
    }

    [RelayCommand]
    private async Task Export()
    {
        var path = _ctx.Files.SaveFile("Export clients", "clients.csv", "CSV files (*.csv)|*.csv", ".csv");
        if (path is null) return;
        await _ctx.TryAsync(async () =>
        {
            await File.WriteAllTextAsync(path, Csv.ExportClients(_rows.Select(r => r.Client)), new UTF8Encoding(true));
            _ctx.Toasts.Show($"Exported {_rows.Count} clients", ToastKind.Success, "Open", () => _ctx.Shell.Open(path));
        });
    }
}

internal static class ClientActions
{
    public static async Task<bool> DeleteAsync(PageContext ctx, ClientRepository clients, Client client, int documentCount)
    {
        var detail = documentCount > 0
            ? $"Their {documentCount} invoice{(documentCount == 1 ? "" : "s")}/estimate{(documentCount == 1 ? "" : "s")} are kept. You can undo this right after."
            : "You can undo this right after.";
        if (!await ctx.Dialogs.ConfirmAsync($"Delete {client.Name}?", detail, "Delete client", destructive: true)) return false;
        if (!ctx.Try(() => clients.SetDeleted(client.Id, true))) return false;
        ctx.State.NotifyDataChanged();
        ctx.Toasts.WithUndo($"Deleted {client.Name}", () =>
        {
            clients.SetDeleted(client.Id, false);
            ctx.State.NotifyDataChanged();
        });
        return true;
    }
}

public enum ClientTab
{
    Overview,
    Invoices,
    Estimates,
    Payments,
    Notes,
}

public sealed record PaymentRow(Payment Payment, string Number, string AmountText);

public sealed partial class ClientDetailViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly ClientRepository _clients;
    private readonly DocumentRepository _documents;
    private readonly ActivityRepository _activity;
    private readonly DocumentActions _actions;
    private long _clientId;

    public ClientDetailViewModel(PageContext ctx, ClientRepository clients, DocumentRepository documents, ActivityRepository activity, DocumentActions actions)
    {
        _ctx = ctx;
        _clients = clients;
        _documents = documents;
        _activity = activity;
        _actions = actions;
    }

    public override string Title => Client?.Name ?? "Client";
    public override NavSection Section => NavSection.Clients;

    [ObservableProperty] private Client? _client;
    [ObservableProperty] private ClientTab _tab = ClientTab.Overview;
    [ObservableProperty] private string _currency = "LKR";
    [ObservableProperty] private decimal _outstanding;
    [ObservableProperty] private decimal _billed;
    [ObservableProperty] private decimal _paid;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOverdue))] private decimal _overdue;
    public bool HasOverdue => Overdue > 0;
    [ObservableProperty] private int _invoiceCount;
    [ObservableProperty] private string _notesText = "";
    [ObservableProperty] private bool _notesDirty;
    [ObservableProperty] private string _clientSince = "";

    public ObservableCollection<DocumentRow> Invoices { get; } = new();
    public ObservableCollection<DocumentRow> Estimates { get; } = new();
    public ObservableCollection<PaymentRow> Payments { get; } = new();
    public ObservableCollection<ActivityItem> Activity { get; } = new();

    partial void OnNotesTextChanged(string value) => NotesDirty = value != (Client?.Notes ?? "");

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        _clientId = parameter is long id ? id : 0;
        _ctx.State.DataChanged += OnDataChanged;
        await LoadAsync();
    }

    public override void OnNavigatedFrom() => _ctx.State.DataChanged -= OnDataChanged;

    private async void OnDataChanged(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        var businessId = _ctx.State.BusinessId;
        var today = _ctx.Documents.Today;
        var (client, docs, payments, activity) = await Task.Run(() => (
            _clients.Get(_clientId),
            _documents.GetList(businessId, clientId: _clientId),
            _documents.GetAllPayments(businessId).Where(p => p.ClientId == _clientId).ToList(),
            _activity.GetRecent(businessId, 15, _clientId)));

        if (client is null || client.IsDeleted)
        {
            _ctx.Toasts.Info("This client was deleted.");
            await _ctx.Navigation.NavigateAsync<ClientListViewModel>(clearHistory: true);
            return;
        }

        Client = client;
        OnPropertyChanged(nameof(Title));
        NotesText = client.Notes ?? "";
        NotesDirty = false;
        ClientSince = $"Client since {client.CreatedAt.ToLocalTime():MMMM yyyy}";
        Currency = client.Currency ?? _ctx.State.Business.DefaultCurrency;

        var invoices = docs.Where(d => d.IsInvoice).ToList();
        var issued = invoices.Where(d => d.Status is not (DocumentStatus.Draft or DocumentStatus.Void) && d.Currency == Currency).ToList();
        Outstanding = issued.Sum(d => d.BalanceDue);
        Billed = issued.Sum(d => d.Total);
        Paid = issued.Sum(d => d.AmountPaid);
        Overdue = issued.Where(d => d.Status == DocumentStatus.Overdue).Sum(d => d.BalanceDue);
        InvoiceCount = invoices.Count;

        Invoices.Clear();
        foreach (var d in invoices) Invoices.Add(new DocumentRow(d, today));
        Estimates.Clear();
        foreach (var d in docs.Where(d => !d.IsInvoice)) Estimates.Add(new DocumentRow(d, today));
        Payments.Clear();
        foreach (var p in payments) Payments.Add(new PaymentRow(p.Payment, p.Number, Currencies.FormatMoney(p.Payment.Amount, p.Currency)));
        Activity.Clear();
        foreach (var a in activity) Activity.Add(new ActivityItem(a, a.Type == ActivityType.PaymentRecorded ? Icons.Payment : Icons.Edit));
    }

    [RelayCommand]
    private void SelectTab(ClientTab tab) => Tab = tab;

    [RelayCommand]
    private async Task Edit()
    {
        if (Client is null) return;
        var dialog = new ClientEditorDialogViewModel(Client);
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return;
        if (_ctx.Try(() => _clients.Save(dialog.Result)))
        {
            _ctx.Toasts.Success("Client updated");
            _ctx.State.NotifyDataChanged();
        }
    }

    [RelayCommand]
    private void SaveNotes()
    {
        if (Client is null) return;
        var updated = Client.Clone();
        updated.Notes = string.IsNullOrWhiteSpace(NotesText) ? null : NotesText.Trim();
        if (_ctx.Try(() => _clients.Save(updated)))
        {
            Client = updated;
            NotesDirty = false;
            _ctx.Toasts.Success("Notes saved");
        }
    }

    [RelayCommand]
    private Task NewInvoice() => _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Invoice, null, _clientId));

    [RelayCommand]
    private Task NewEstimate() => _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Estimate, null, _clientId));

    [RelayCommand]
    private Task OpenDocument(DocumentRow? row) =>
        row is null ? Task.CompletedTask : _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(row.Doc.Kind, row.Doc.Id));

    [RelayCommand]
    private async Task RecordPayment()
    {
        var open = Invoices.Select(r => r.Doc).Where(d => StatusRules.CanRecordPayment(d) && d.Status != DocumentStatus.Draft).ToList();
        if (open.Count == 0)
        {
            _ctx.Toasts.Info($"{Client?.Name} has no unpaid invoices.");
            return;
        }
        var id = open.Count == 1 ? open[0].Id : 0;
        if (open.Count > 1)
        {
            var pick = new PickDocumentDialogViewModel("Record a payment", "Choose the invoice this payment is for.", open);
            if (!await _ctx.Dialogs.ShowAsync(pick) || pick.Selected is null) return;
            id = pick.Selected.Id;
        }
        await _actions.RecordPaymentAsync(id);
    }

    [RelayCommand]
    private Task Statement() => _ctx.Navigation.NavigateAsync<ReportsViewModel>(new ReportRequest(ReportKind.ClientStatement, _clientId));

    [RelayCommand]
    private void Email()
    {
        if (string.IsNullOrWhiteSpace(Client?.Email)) return;
        _ctx.Try(() => _ctx.Shell.Open("mailto:" + Client.Email));
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (Client is null) return;
        _ctx.State.DataChanged -= OnDataChanged; // avoid reloading a client we are deleting
        if (await ClientActions.DeleteAsync(_ctx, _clients, Client, Invoices.Count + Estimates.Count))
            await _ctx.Navigation.NavigateAsync<ClientListViewModel>(clearHistory: true);
        else
            _ctx.State.DataChanged += OnDataChanged;
    }

    [RelayCommand]
    private Task Back() => _ctx.Navigation.GoBackAsync();
}
