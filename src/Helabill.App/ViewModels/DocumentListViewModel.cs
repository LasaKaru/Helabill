using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.Services;
using Helabill.Core.Data;
using Helabill.Core.Models;
using Helabill.Core.Pdf;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

/// <summary>A list row: the document plus UI-only state (bulk selection, due text).</summary>
public sealed partial class DocumentRow : ObservableObject
{
    public DocumentRow(Document doc, DateOnly today)
    {
        Doc = doc;
        if (doc.IsInvoice)
        {
            DueText = doc.Status switch
            {
                DocumentStatus.Paid => doc.PaidAt is { } p ? $"Paid {p.ToLocalTime():dd MMM}" : "Paid",
                DocumentStatus.Draft => "Not sent yet",
                DocumentStatus.Void => "Void",
                DocumentStatus.Overdue => $"{StatusRules.DaysOverdue(doc, today)} days overdue",
                _ when doc.DueDate is { } due => due == today ? "Due today" : due > today ? $"Due in {due.DayNumber - today.DayNumber} days" : "Past due",
                _ => "",
            };
            IsUrgent = doc.Status == DocumentStatus.Overdue;
        }
        else
        {
            DueText = doc.Status switch
            {
                DocumentStatus.Converted => "Converted to invoice",
                DocumentStatus.Accepted => "Accepted",
                DocumentStatus.Declined => "Declined",
                DocumentStatus.Expired => "Expired",
                _ when doc.DueDate is { } until => until >= today ? $"Valid for {until.DayNumber - today.DayNumber} days" : "Expired",
                _ => "",
            };
        }
    }

    public Document Doc { get; }
    public string DueText { get; }
    public bool IsUrgent { get; }

    [ObservableProperty]
    private bool _isChecked;
}

public sealed partial class StatusFilter : ObservableObject
{
    public StatusFilter(string label, Func<Document, bool> predicate, string key)
    {
        Label = label;
        Predicate = predicate;
        Key = key;
    }

    public string Label { get; }
    public string Key { get; }
    public Func<Document, bool> Predicate { get; }

    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _isSelected;
}

public sealed class InvoiceListViewModel : DocumentListViewModel
{
    public InvoiceListViewModel(PageContext ctx, DocumentRepository documents, DocumentActions actions)
        : base(ctx, documents, actions, DocumentKind.Invoice) { }

    public override string Title => "Invoices";
    public override NavSection Section => NavSection.Invoices;
}

public sealed class EstimateListViewModel : DocumentListViewModel
{
    public EstimateListViewModel(PageContext ctx, DocumentRepository documents, DocumentActions actions)
        : base(ctx, documents, actions, DocumentKind.Estimate) { }

    public override string Title => "Estimates";
    public override NavSection Section => NavSection.Estimates;
}

public abstract partial class DocumentListViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly DocumentRepository _documents;
    private readonly DocumentActions _actions;
    private readonly ObservableCollection<DocumentRow> _rows = new();

    protected DocumentListViewModel(PageContext ctx, DocumentRepository documents, DocumentActions actions, DocumentKind kind)
    {
        _ctx = ctx;
        _documents = documents;
        _actions = actions;
        Kind = kind;
        RowsView = CollectionViewSource.GetDefaultView(_rows);
        RowsView.Filter = o => o is DocumentRow r && Matches(r);

        Filters = kind == DocumentKind.Invoice
            ? new[]
            {
                new StatusFilter("All", _ => true, "all"),
                new StatusFilter("Draft", d => d.Status == DocumentStatus.Draft, nameof(DocumentStatus.Draft)),
                new StatusFilter("Unpaid", StatusRules.IsOpenInvoice, "open"),
                new StatusFilter("Overdue", d => d.Status == DocumentStatus.Overdue, nameof(DocumentStatus.Overdue)),
                new StatusFilter("Partial", d => d.Status == DocumentStatus.Partial, nameof(DocumentStatus.Partial)),
                new StatusFilter("Paid", d => d.Status == DocumentStatus.Paid, nameof(DocumentStatus.Paid)),
            }
            : new[]
            {
                new StatusFilter("All", _ => true, "all"),
                new StatusFilter("Draft", d => d.Status == DocumentStatus.Draft, nameof(DocumentStatus.Draft)),
                new StatusFilter("Open", d => d.Status is DocumentStatus.Sent or DocumentStatus.Viewed, "open"),
                new StatusFilter("Accepted", d => d.Status == DocumentStatus.Accepted, nameof(DocumentStatus.Accepted)),
                new StatusFilter("Converted", d => d.Status == DocumentStatus.Converted, nameof(DocumentStatus.Converted)),
                new StatusFilter("Declined / expired", d => d.Status is DocumentStatus.Declined or DocumentStatus.Expired, "closed"),
            };
        _selectedFilter = Filters[0];
        _selectedFilter.IsSelected = true;
    }

    public DocumentKind Kind { get; }
    public bool IsInvoices => Kind == DocumentKind.Invoice;
    public override PageTransition Transition => PageTransition.FadeSlide;
    public string KindName => Kind.ToDisplay();
    public string KindNamePlural => Kind == DocumentKind.Invoice ? "invoices" : "estimates";
    public string NewText => Kind == DocumentKind.Invoice ? "New invoice" : "New estimate";
    public string EmptyGlyph => Kind == DocumentKind.Invoice ? Icons.Invoice : Icons.Estimate;
    public string EmptyTitle => Kind == DocumentKind.Invoice ? "No invoices yet" : "No estimates yet";
    public string EmptyMessage => Kind == DocumentKind.Invoice
        ? "Create your first invoice in under a minute. Add a client, a few items, and send a beautiful PDF."
        : "Send a professional quote, get it accepted, and convert it to an invoice with one click.";

    public ICollectionView RowsView { get; }
    public IReadOnlyList<StatusFilter> Filters { get; }

    [ObservableProperty] private StatusFilter _selectedFilter;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _isCardView;
    [ObservableProperty] private bool _hasAny;
    [ObservableProperty] private bool _hasVisible = true;
    [ObservableProperty] private int _checkedCount;
    [ObservableProperty] private string _currency = "LKR";

    // Summary strip
    [ObservableProperty] private decimal _summary1;
    [ObservableProperty] private decimal _summary2;
    [ObservableProperty] private decimal _summary3;
    [ObservableProperty] private string _summary1Label = "";
    [ObservableProperty] private string _summary2Label = "";
    [ObservableProperty] private string _summary3Label = "";
    [ObservableProperty] private string _summary1Detail = "";
    [ObservableProperty] private string _summary2Detail = "";
    [ObservableProperty] private string _summary3Detail = "";

    [ObservableProperty] private bool _summary2IsAlert;

    public string DueHeader => IsInvoices ? "DUE" : "VALID UNTIL";
    public bool HasChecked => CheckedCount > 0;

    partial void OnCheckedCountChanged(int value) => OnPropertyChanged(nameof(HasChecked));

    partial void OnSearchTextChanged(string value) => Refresh();

    partial void OnSelectedFilterChanged(StatusFilter? oldValue, StatusFilter newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        newValue.IsSelected = true;
        Refresh();
    }

    [RelayCommand]
    private void SelectFilter(StatusFilter filter) => SelectedFilter = filter;

    private bool Matches(DocumentRow row)
    {
        if (!SelectedFilter.Predicate(row.Doc)) return false;
        var q = SearchText.Trim();
        if (q.Length == 0) return true;
        return row.Doc.Number.Contains(q, StringComparison.OrdinalIgnoreCase)
               || (row.Doc.ClientName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || (row.Doc.Reference?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || (row.Doc.Title?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || Currencies.FormatMoney(row.Doc.Total, row.Doc.Currency).Contains(q, StringComparison.OrdinalIgnoreCase);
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

        var key = parameter switch
        {
            DocumentStatus s => s.ToString(),
            string s => s,
            _ => null,
        };
        if (key is not null && Filters.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) is { } filter)
            SelectedFilter = filter;
    }

    public override void OnNavigatedFrom() => _ctx.State.DataChanged -= OnDataChanged;

    private async void OnDataChanged(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        var businessId = _ctx.State.BusinessId;
        var today = _ctx.Documents.Today;
        var docs = await Task.Run(() => _documents.GetList(businessId, Kind));

        foreach (var r in _rows) r.PropertyChanged -= OnRowChanged;
        _rows.Clear();
        foreach (var d in docs)
        {
            var row = new DocumentRow(d, today);
            row.PropertyChanged += OnRowChanged;
            _rows.Add(row);
        }
        CheckedCount = 0;
        HasAny = _rows.Count > 0;
        foreach (var f in Filters) f.Count = docs.Count(f.Predicate);
        Refresh();
        ComputeSummary(docs);
    }

    private void ComputeSummary(IReadOnlyList<Document> docs)
    {
        var cur = _ctx.State.Business.DefaultCurrency;
        Currency = cur;
        var same = docs.Where(d => d.Currency == cur).ToList();
        var today = _ctx.Documents.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        if (IsInvoices)
        {
            var open = same.Where(StatusRules.IsOpenInvoice).ToList();
            var overdue = open.Where(d => d.Status == DocumentStatus.Overdue).ToList();
            var paidMonth = same.Where(d => d.Status == DocumentStatus.Paid && d.PaidAt is { } p && DateOnly.FromDateTime(p.ToLocalTime()) >= monthStart).ToList();
            (Summary1Label, Summary1, Summary1Detail) = ("Outstanding", open.Sum(d => d.BalanceDue), $"{open.Count} unpaid");
            (Summary2Label, Summary2, Summary2Detail) = ("Overdue", overdue.Sum(d => d.BalanceDue), $"{overdue.Count} invoice{(overdue.Count == 1 ? "" : "s")}");
            Summary2IsAlert = overdue.Count > 0;
            (Summary3Label, Summary3, Summary3Detail) = ("Paid this month", paidMonth.Sum(d => d.Total), $"{paidMonth.Count} paid");
        }
        else
        {
            var open = same.Where(d => d.Status is DocumentStatus.Sent or DocumentStatus.Viewed).ToList();
            var accepted = same.Where(d => d.Status is DocumentStatus.Accepted).ToList();
            var decided = same.Count(d => d.Status is DocumentStatus.Accepted or DocumentStatus.Converted or DocumentStatus.Declined);
            var won = same.Count(d => d.Status is DocumentStatus.Accepted or DocumentStatus.Converted);
            (Summary1Label, Summary1, Summary1Detail) = ("Awaiting response", open.Sum(d => d.Total), $"{open.Count} open");
            (Summary2Label, Summary2, Summary2Detail) = ("Accepted, not invoiced", accepted.Sum(d => d.Total), $"{accepted.Count} ready to convert");
            (Summary3Label, Summary3, Summary3Detail) = ("Won", same.Where(d => d.Status is DocumentStatus.Accepted or DocumentStatus.Converted).Sum(d => d.Total),
                decided == 0 ? "No decisions yet" : $"{Math.Round(100.0 * won / decided)}% acceptance rate");
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentRow.IsChecked))
            CheckedCount = _rows.Count(r => r.IsChecked);
    }

    // ---- commands ------------------------------------------------------------------------------------------

    [RelayCommand]
    private Task New() => _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(Kind));

    [RelayCommand]
    private Task Open(DocumentRow? row) =>
        row is null ? Task.CompletedTask : _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(Kind, row.Doc.Id));

    [RelayCommand]
    private void Duplicate(DocumentRow? row)
    {
        if (row is null) return;
        _ctx.Try(() =>
        {
            var copy = _ctx.Documents.Duplicate(row.Doc.Id, _ctx.State.Business);
            _ctx.State.RefreshBusiness();
            _ctx.Toasts.Show($"Created {copy.Number} as a copy", ToastKind.Success, "Open",
                () => _ = _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(copy.Kind, copy.Id)));
            _ctx.State.NotifyDataChanged();
        });
    }

    [RelayCommand]
    private async Task Delete(DocumentRow? row)
    {
        if (row is not null) await _actions.DeleteAsync(row.Doc);
    }

    [RelayCommand]
    private async Task RecordPayment(DocumentRow? row)
    {
        if (row is not null) await _actions.RecordPaymentAsync(row.Doc.Id);
    }

    [RelayCommand]
    private async Task DownloadPdf(DocumentRow? row)
    {
        if (row is null) return;
        var doc = _documents.Get(row.Doc.Id);
        if (doc is not null) await _actions.DownloadPdfAsync(doc);
    }

    [RelayCommand]
    private async Task Send(DocumentRow? row)
    {
        if (row is not null) await _actions.SendAsync(row.Doc);
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var r in _rows) r.IsChecked = false;
    }

    [RelayCommand]
    private void SelectAllVisible()
    {
        var all = RowsView.Cast<DocumentRow>().ToList();
        var target = !all.All(r => r.IsChecked);
        foreach (var r in all) r.IsChecked = target;
    }

    private List<DocumentRow> Checked => _rows.Where(r => r.IsChecked).ToList();

    [RelayCommand]
    private void BulkMarkSent()
    {
        var targets = Checked.Where(r => r.Doc.Status == DocumentStatus.Draft).ToList();
        if (targets.Count == 0)
        {
            _ctx.Toasts.Info("Only drafts can be marked as sent.");
            return;
        }
        _ctx.Try(() =>
        {
            foreach (var r in targets) _ctx.Documents.MarkSent(r.Doc.Id);
            _ctx.Toasts.Success($"Marked {targets.Count} as sent");
            _ctx.State.NotifyDataChanged();
        });
    }

    [RelayCommand]
    private async Task BulkExportPdf()
    {
        var targets = Checked;
        if (targets.Count == 0) return;
        var folder = _ctx.Files.PickFolder("Choose a folder for the PDFs");
        if (folder is null) return;

        await _ctx.TryAsync(async () =>
        {
            var inputs = targets.Select(r => _documents.Get(r.Doc.Id)).Where(d => d is not null).Select(d => _actions.BuildInput(d!)).ToList();
            await Task.Run(() =>
            {
                foreach (var input in inputs)
                    DocumentPdfRenderer.SavePdf(input, Path.Combine(folder, DocumentPdfRenderer.SuggestedFileName(input.Document, input.Client)));
            });
            _ctx.Toasts.Show($"Exported {inputs.Count} PDF{(inputs.Count == 1 ? "" : "s")}", ToastKind.Success, "Open folder", () => _ctx.Shell.Open(folder));
        });
    }

    [RelayCommand]
    private async Task BulkDelete()
    {
        var targets = Checked;
        if (targets.Count == 0) return;
        if (!await _ctx.Dialogs.ConfirmAsync($"Delete {targets.Count} {KindNamePlural}?", "You can undo this right after.", "Delete", destructive: true))
            return;
        _ctx.Try(() =>
        {
            foreach (var r in targets) _ctx.Documents.Delete(r.Doc);
            _ctx.State.NotifyDataChanged();
            _ctx.Toasts.WithUndo($"Deleted {targets.Count} {KindNamePlural}", () =>
            {
                foreach (var r in targets) _ctx.Documents.Restore(r.Doc);
                _ctx.State.NotifyDataChanged();
            });
        });
    }
}
