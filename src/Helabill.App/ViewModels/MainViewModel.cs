using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.Services;
using Helabill.App.ViewModels.Dialogs;
using Helabill.Core.Data;
using Helabill.Core.Models;

namespace Helabill.App.ViewModels;

public sealed record NavItem(NavSection Section, string Title, string Glyph, Type PageType);

public sealed record SearchResult(string Title, string Subtitle, string Glyph, string Kind, Func<Task> Open);

/// <summary>Shell: sidebar navigation, business switcher, global search, quick-create and overlays.</summary>
public sealed partial class MainViewModel : ViewModelBase
{
    private readonly PageContext _ctx;
    private readonly ClientRepository _clients;
    private readonly DocumentRepository _documents;
    private readonly DocumentActions _actions;
    private bool _syncingSelection;

    public MainViewModel(PageContext ctx, ClientRepository clients, DocumentRepository documents, DocumentActions actions)
    {
        _ctx = ctx;
        _actions = actions;
        _actions.BusyChanged += (busy, message) =>
        {
            BusyMessage = message;
            IsBusy = busy;
        };
        _clients = clients;
        _documents = documents;

        NavItems = new[]
        {
            new NavItem(NavSection.Dashboard, "Dashboard", Icons.Dashboard, typeof(DashboardViewModel)),
            new NavItem(NavSection.Invoices, "Invoices", Icons.Invoice, typeof(InvoiceListViewModel)),
            new NavItem(NavSection.Estimates, "Estimates", Icons.Estimate, typeof(EstimateListViewModel)),
            new NavItem(NavSection.Clients, "Clients", Icons.Clients, typeof(ClientListViewModel)),
            new NavItem(NavSection.Products, "Products", Icons.Products, typeof(ProductListViewModel)),
            new NavItem(NavSection.Reports, "Reports", Icons.Reports, typeof(ReportsViewModel)),
        };
        SettingsItem = new NavItem(NavSection.Settings, "Settings", Icons.Settings, typeof(SettingsViewModel));

        Navigation.Navigated += (_, _) => SyncSelection();
        State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.Business)) OnPropertyChanged(nameof(BusinessInitial));
        };
    }

    public AppState State => _ctx.State;
    public NavigationService Navigation => _ctx.Navigation;
    public DialogService Dialogs => _ctx.Dialogs;
    public ToastService Toasts => _ctx.Toasts;

    public IReadOnlyList<NavItem> NavItems { get; }
    public NavItem SettingsItem { get; }

    public string BusinessInitial => string.IsNullOrWhiteSpace(State.Business.Name) ? "H" : State.Business.Name.Trim()[..1].ToUpperInvariant();

    [ObservableProperty]
    private NavItem? _selectedNav;

    [ObservableProperty]
    private bool _isSettingsSelected;

    [ObservableProperty]
    private bool _isSidebarCompact;

    /// <summary>Global busy overlay (PDF generation, sending email).</summary>
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyMessage = "";

    partial void OnSelectedNavChanged(NavItem? value)
    {
        if (_syncingSelection || value is null) return;
        _ = NavigateToSection(value);
    }

    private async Task NavigateToSection(NavItem item)
    {
        if (!await Navigation.NavigateAsync(item.PageType, clearHistory: true))
            SyncSelection(); // navigation cancelled: restore highlight
    }

    [RelayCommand]
    private Task OpenSettings() => NavigateToSection(SettingsItem);

    private void SyncSelection()
    {
        _syncingSelection = true;
        var section = Navigation.Current?.Section;
        SelectedNav = NavItems.FirstOrDefault(n => n.Section == section);
        IsSettingsSelected = section == NavSection.Settings;
        _syncingSelection = false;
    }

    public async Task StartAsync() => await Navigation.NavigateAsync<DashboardViewModel>(clearHistory: true);

    [RelayCommand]
    private Task GoBack() => Navigation.GoBackAsync();

    // ---- business switcher ---------------------------------------------------------------------------------

    [RelayCommand]
    private async Task SwitchBusiness(BusinessProfile? profile)
    {
        if (profile is null || profile.Id == State.Business.Id) return;
        if (Navigation.Current is not null && !await Navigation.Current.CanNavigateAwayAsync()) return;
        State.SwitchTo(profile);
        _ctx.Documents.RefreshStatuses(profile.Id);
        await Navigation.NavigateAsync<DashboardViewModel>(clearHistory: true);
        Toasts.Info($"Switched to {profile.Name}");
    }

    [RelayCommand]
    private async Task ManageBusinesses() => await Navigation.NavigateAsync<SettingsViewModel>(SettingsSection.Businesses, clearHistory: true);

    // ---- quick create --------------------------------------------------------------------------------------

    [RelayCommand]
    private Task NewInvoice() => Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Invoice));

    [RelayCommand]
    private Task NewEstimate() => Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Estimate));

    [RelayCommand]
    private async Task NewClient()
    {
        var dialog = new ClientEditorDialogViewModel(new Client { BusinessId = State.BusinessId, Currency = State.Business.DefaultCurrency });
        if (!await Dialogs.ShowAsync(dialog)) return;
        _ctx.Try(() =>
        {
            _clients.Save(dialog.Result);
            Toasts.Success($"{dialog.Result.Name} added");
            State.NotifyDataChanged();
        });
        await Navigation.NavigateAsync<ClientDetailViewModel>(dialog.Result.Id);
    }

    [RelayCommand]
    private async Task RecordPayment()
    {
        var open = _documents.GetList(State.BusinessId, DocumentKind.Invoice)
            .Where(d => Core.Services.StatusRules.CanRecordPayment(d) && d.Status != DocumentStatus.Draft).ToList();
        if (open.Count == 0)
        {
            Toasts.Info("There are no unpaid invoices right now.");
            return;
        }
        var pick = new PickDocumentDialogViewModel("Record a payment", "Choose the invoice this payment is for.", open);
        if (!await Dialogs.ShowAsync(pick) || pick.Selected is null) return;
        await _actions.RecordPaymentAsync(pick.Selected.Id);
    }

    // ---- global search -------------------------------------------------------------------------------------

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private bool _isSearchOpen;

    public ObservableCollection<SearchResult> SearchResults { get; } = new();

    partial void OnSearchTextChanged(string value) => RunSearch(value);

    private void RunSearch(string text)
    {
        SearchResults.Clear();
        text = text.Trim();
        if (text.Length < 1)
        {
            IsSearchOpen = false;
            return;
        }

        bool Match(string? s) => s?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

        foreach (var c in _clients.GetAll(State.BusinessId).Where(c => Match(c.Name) || Match(c.Company) || Match(c.Email) || Match(c.Phone)).Take(5))
        {
            var id = c.Id;
            SearchResults.Add(new SearchResult(c.Name, c.Company ?? c.Email ?? "Client", Icons.Client, "Client",
                () => Navigation.NavigateAsync<ClientDetailViewModel>(id)));
        }

        foreach (var d in _documents.GetList(State.BusinessId)
                     .Where(d => Match(d.Number) || Match(d.ClientName) || Match(d.Reference) || Match(d.Title)).Take(8))
        {
            var req = new EditorRequest(d.Kind, d.Id);
            SearchResults.Add(new SearchResult($"{d.Number}", $"{d.ClientName ?? "No client"} · {Core.Models.Currencies.FormatMoney(d.Total, d.Currency)} · {d.Status.ToDisplay()}",
                d.IsInvoice ? Icons.Invoice : Icons.Estimate, d.Kind.ToDisplay(),
                () => Navigation.NavigateAsync<DocumentEditorViewModel>(req)));
        }
        IsSearchOpen = true;
    }

    [RelayCommand]
    private async Task OpenSearchResult(SearchResult? result)
    {
        if (result is null) return;
        IsSearchOpen = false;
        SearchText = "";
        await result.Open();
    }
}
