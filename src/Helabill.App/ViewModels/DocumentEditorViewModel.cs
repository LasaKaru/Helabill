using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.Services;
using Helabill.App.ViewModels.Dialogs;
using Helabill.Core.Data;
using Helabill.Core.Models;
using Helabill.Core.Pdf;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

public sealed record TotalLine(string Label, string Amount);

public sealed record TemplateOption(DocumentTemplate Value, string Name, string Description);

/// <summary>
/// Invoice / estimate editor: form on the left, live PDF preview on the right. Handles the full lifecycle:
/// save, send, payments, conversion, duplication, attachments and estimate version history.
/// </summary>
public sealed partial class DocumentEditorViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly DocumentRepository _documents;
    private readonly ClientRepository _clients;
    private readonly ProductRepository _products;
    private readonly TaxRateRepository _taxRates;
    private readonly DocumentActions _actions;
    private readonly DispatcherTimer _previewTimer;
    private Document _doc = new();
    private string _suggestedNumber = "";
    private bool _loading;
    private int _previewVersion;

    public DocumentEditorViewModel(PageContext ctx, DocumentRepository documents, ClientRepository clients, ProductRepository products,
        TaxRateRepository taxRates, DocumentActions actions)
    {
        _ctx = ctx;
        _documents = documents;
        _clients = clients;
        _products = products;
        _taxRates = taxRates;
        _actions = actions;
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _previewTimer.Tick += async (_, _) =>
        {
            _previewTimer.Stop();
            await RenderPreviewAsync();
        };
        Lines.CollectionChanged += (_, _) =>
        {
            Reindex();
            OnPropertyChanged(nameof(HasLines));
        };
    }

    public override string Title => IsNew ? $"New {KindName.ToLowerInvariant()}" : $"{KindName} {Number}";
    public override NavSection Section => Kind == DocumentKind.Invoice ? NavSection.Invoices : NavSection.Estimates;
    public override PageTransition Transition => PageTransition.Expand;

    // ---- lookup data ---------------------------------------------------------------------------------------

    public ObservableCollection<Client> Clients { get; } = new();
    public ObservableCollection<Product> FilteredProducts { get; } = new();
    private List<Product> _allProducts = new();
    public IReadOnlyList<TaxOption> TaxOptions { get; private set; } = new[] { TaxOption.None };
    public IReadOnlyList<CurrencyInfo> CurrencyOptions => Currencies.All;
    public IReadOnlyList<string> AccentSwatches => ThemeService.AccentPresets;

    public IReadOnlyList<TemplateOption> Templates { get; } = new[]
    {
        new TemplateOption(DocumentTemplate.Modern, "Modern", "Brand-colored header band and table"),
        new TemplateOption(DocumentTemplate.Classic, "Classic", "Timeless, ruled and understated"),
        new TemplateOption(DocumentTemplate.Minimal, "Minimal", "Lots of white space, monochrome"),
        new TemplateOption(DocumentTemplate.Bold, "Bold", "Full-bleed color header with amount due"),
    };

    public IReadOnlyList<DiscountType> DiscountTypes { get; } = Enum.GetValues<DiscountType>();

    // ---- document fields -----------------------------------------------------------------------------------

    [ObservableProperty] private DocumentKind _kind;
    [ObservableProperty] private bool _isNew = true;
    [ObservableProperty] private string _number = "";
    [ObservableProperty] private Client? _selectedClient;
    [ObservableProperty] private DateOnly _issueDate;
    [ObservableProperty] private DateOnly? _dueDate;
    [ObservableProperty] private CurrencyInfo _currency = Currencies.Get("LKR");
    [ObservableProperty] private string _reference = "";
    [ObservableProperty] private string _docTitle = "";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _terms = "";
    [ObservableProperty] private string _lateFeeNote = "";
    [ObservableProperty] private DiscountType _discountType;
    [ObservableProperty] private decimal _discountValue;
    [ObservableProperty] private bool _taxInclusive;
    [ObservableProperty] private DocumentTemplate _template;
    [ObservableProperty] private string _accentColor = "#4F46E5";
    [ObservableProperty] private DocumentStatus _status;
    [ObservableProperty] private int _version = 1;

    // ---- UI state ------------------------------------------------------------------------------------------

    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private bool _isLocked;
    [ObservableProperty] private bool _showPreview = true;
    [ObservableProperty] private bool _isRenderingPreview;
    [ObservableProperty] private bool _showMoreOptions;
    [ObservableProperty] private string _productQuery = "";
    [ObservableProperty] private bool _isProductPickerOpen;
    [ObservableProperty] private string? _convertedLinkText;

    public ObservableCollection<LineItemViewModel> Lines { get; } = new();
    public ObservableCollection<Payment> Payments { get; } = new();
    public ObservableCollection<Attachment> Attachments { get; } = new();
    public ObservableCollection<ImageSource> PreviewPages { get; } = new();
    public ObservableCollection<TotalLine> TaxLines { get; } = new();

    [ObservableProperty] private string _subtotalText = "";
    [ObservableProperty] private string _discountText = "";
    [ObservableProperty] private bool _hasDiscount;
    [ObservableProperty] private string _totalText = "";
    [ObservableProperty] private string _paidText = "";
    [ObservableProperty] private string _balanceText = "";
    [ObservableProperty] private bool _hasPayments;

    public bool IsInvoice => Kind == DocumentKind.Invoice;
    public bool IsEstimate => Kind == DocumentKind.Estimate;
    public string KindName => Kind.ToDisplay();
    public string DueLabel => IsInvoice ? "Due date" : "Valid until";
    public bool HasLines => Lines.Count > 0;
    public bool HasAttachments => Attachments.Count > 0;
    public string VersionText => IsEstimate && !IsNew ? $"Version {Version}" : "";
    public bool IsEditable => !IsLocked;

    public bool CanMarkSent => !IsNew && Status == DocumentStatus.Draft;
    public bool CanRecordPayment => IsInvoice && !IsNew && Status != DocumentStatus.Void && _doc.BalanceDue > 0;
    public bool CanAcceptDecline => IsEstimate && !IsNew && Status is DocumentStatus.Draft or DocumentStatus.Sent or DocumentStatus.Viewed or DocumentStatus.Expired;
    public bool CanConvert => IsEstimate && !IsNew && Status is not (DocumentStatus.Converted or DocumentStatus.Declined);
    public bool CanVoid => IsInvoice && !IsNew && Status != DocumentStatus.Void && _doc.AmountPaid == 0 && Status != DocumentStatus.Draft;
    public bool CanRevertToDraft => !IsNew && Status is DocumentStatus.Sent or DocumentStatus.Viewed or DocumentStatus.Void or DocumentStatus.Declined or DocumentStatus.Accepted or DocumentStatus.Overdue or DocumentStatus.Expired && _doc.AmountPaid == 0;
    public bool CanMarkViewed => !IsNew && Status is DocumentStatus.Sent;
    public bool HasConvertedLink => ConvertedLinkText is not null;

    public string LockMessage => Status switch
    {
        DocumentStatus.Paid => "This invoice is paid. Editing it changes a settled record.",
        DocumentStatus.Void => "This invoice is void.",
        DocumentStatus.Converted => "This estimate has been converted to an invoice.",
        _ => "This document is locked.",
    };

    private void RaiseStateProperties()
    {
        foreach (var name in new[]
                 {
                     nameof(Title), nameof(IsInvoice), nameof(IsEstimate), nameof(KindName), nameof(DueLabel), nameof(CanMarkSent),
                     nameof(CanRecordPayment), nameof(CanAcceptDecline), nameof(CanConvert), nameof(CanVoid), nameof(CanRevertToDraft),
                     nameof(CanMarkViewed), nameof(VersionText), nameof(LockMessage), nameof(HasAttachments), nameof(HasConvertedLink),
                     nameof(Section),
                 })
            OnPropertyChanged(name);
    }

    partial void OnIsLockedChanged(bool value) => OnPropertyChanged(nameof(IsEditable));

    // Any field change marks the document dirty and refreshes totals + preview.
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading) return;
        switch (e.PropertyName)
        {
            case nameof(Number):
            case nameof(SelectedClient):
            case nameof(IssueDate):
            case nameof(DueDate):
            case nameof(Currency):
            case nameof(Reference):
            case nameof(DocTitle):
            case nameof(Notes):
            case nameof(Terms):
            case nameof(LateFeeNote):
            case nameof(DiscountType):
            case nameof(DiscountValue):
            case nameof(TaxInclusive):
            case nameof(Template):
            case nameof(AccentColor):
                MarkChanged();
                break;
        }
    }

    partial void OnSelectedClientChanged(Client? value)
    {
        if (_loading || value is null || !IsNew) return;
        if (!string.IsNullOrWhiteSpace(value.Currency) && value.Currency != Currency.Code)
            Currency = Currencies.Get(value.Currency);
    }

    partial void OnCurrencyChanged(CurrencyInfo value)
    {
        foreach (var l in Lines) l.RefreshAmount();
    }

    partial void OnTaxInclusiveChanged(bool value)
    {
        foreach (var l in Lines) l.RefreshAmount();
    }

    partial void OnProductQueryChanged(string value) => FilterProducts();

    partial void OnShowPreviewChanged(bool value)
    {
        if (value) SchedulePreview();
    }

    private void MarkChanged()
    {
        if (_loading) return;
        IsDirty = true;
        RecalculateTotals();
        SchedulePreview();
    }

    // ---- loading -------------------------------------------------------------------------------------------

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        var request = parameter as EditorRequest ?? new EditorRequest(DocumentKind.Invoice);
        var business = _ctx.State.Business;

        var (clients, products, taxRates, doc) = await Task.Run(() =>
        {
            var c = _clients.GetAll(business.Id);
            var p = _products.GetAll(business.Id, includeArchived: false);
            var t = _taxRates.GetAll(business.Id);
            var d = request.DocumentId is long id ? _documents.Get(id) : null;
            return (c, p, t, d);
        });

        Clients.Clear();
        foreach (var c in clients) Clients.Add(c);
        _allProducts = products;
        FilterProducts();
        TaxOptions = new[] { TaxOption.None }.Concat(taxRates.Select(TaxOption.From)).ToList();
        OnPropertyChanged(nameof(TaxOptions));

        if (doc is null)
        {
            if (request.DocumentId is not null)
            {
                _ctx.Toasts.Warning("That document no longer exists.");
                await _ctx.Navigation.GoBackAsync();
                return;
            }
            var client = request.ClientId is long cid ? clients.FirstOrDefault(c => c.Id == cid) : null;
            doc = _ctx.Documents.CreateNew(business, request.Kind, client);
            var defaultTax = taxRates.FirstOrDefault(t => t.IsDefault);
            doc.Lines.Add(new LineItem { Quantity = 1, TaxName = defaultTax?.Name, TaxRate = defaultTax?.Rate ?? 0 });
        }

        Load(doc);
    }

    private void Load(Document doc)
    {
        _loading = true;
        try
        {
            _doc = doc;
            Kind = doc.Kind;
            IsNew = doc.Id == 0;
            _suggestedNumber = IsNew ? doc.Number : "";
            Number = doc.Number;
            SelectedClient = doc.ClientId is long cid ? Clients.FirstOrDefault(c => c.Id == cid) ?? MissingClient(cid) : null;
            IssueDate = doc.IssueDate;
            DueDate = doc.DueDate;
            Currency = Currencies.Get(doc.Currency);
            Reference = doc.Reference ?? "";
            DocTitle = doc.Title ?? "";
            Notes = doc.Notes ?? "";
            Terms = doc.Terms ?? "";
            LateFeeNote = doc.LateFeeNote ?? "";
            DiscountType = doc.DiscountType;
            DiscountValue = doc.DiscountValue;
            TaxInclusive = doc.TaxInclusive;
            Template = doc.Template;
            AccentColor = doc.AccentColor ?? _ctx.State.Business.BrandColor;
            Status = doc.Status;
            Version = doc.Version;
            IsLocked = doc.Status is DocumentStatus.Paid or DocumentStatus.Void or DocumentStatus.Converted;

            Lines.Clear();
            foreach (var l in doc.Lines) Lines.Add(CreateLine(l));

            Payments.Clear();
            foreach (var p in doc.Payments.OrderByDescending(p => p.Date)) Payments.Add(p);
            HasPayments = Payments.Count > 0;

            Attachments.Clear();
            foreach (var a in doc.Attachments) Attachments.Add(a);

            ConvertedLinkText = doc.ConvertedToId is not null ? "View the invoice created from this estimate"
                : doc.ConvertedFromId is not null ? "Created from an estimate — view it" : null;

            IsDirty = false;
            ShowMoreOptions = !string.IsNullOrWhiteSpace(doc.Reference) || !string.IsNullOrWhiteSpace(doc.Title);
        }
        finally
        {
            _loading = false;
        }

        RecalculateTotals();
        RaiseStateProperties();
        SchedulePreview(immediate: true);
    }

    private Client MissingClient(long id)
    {
        // The client was deleted (soft) after this document was created: keep showing it.
        var c = _clients.Get(id) ?? new Client { Id = id, Name = _doc.ClientName ?? "Deleted client" };
        Clients.Add(c);
        return c;
    }

    private LineItemViewModel CreateLine(LineItem line) =>
        new(line, TaxOptions, MarkChanged, () => (TaxInclusive, Currency.Code));

    private void Reindex()
    {
        for (int i = 0; i < Lines.Count; i++) Lines[i].Index = i + 1;
    }

    private void FilterProducts()
    {
        FilteredProducts.Clear();
        var q = ProductQuery.Trim();
        foreach (var p in _allProducts.Where(p => q.Length == 0
                     || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (p.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                     || (p.Category?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)).Take(30))
            FilteredProducts.Add(p);
    }

    /// <summary>Builds a document from the current form state (what would be saved / previewed).</summary>
    private Document ToDocument()
    {
        var d = _doc.Clone();
        d.Number = Number.Trim();
        d.ClientId = SelectedClient?.Id;
        d.ClientName = SelectedClient?.DisplayName;
        d.IssueDate = IssueDate;
        d.DueDate = DueDate;
        d.Currency = Currency.Code;
        d.Reference = ClientEditorDialogViewModel.Nullify(Reference);
        d.Title = ClientEditorDialogViewModel.Nullify(DocTitle);
        d.Notes = ClientEditorDialogViewModel.Nullify(Notes);
        d.Terms = ClientEditorDialogViewModel.Nullify(Terms);
        d.LateFeeNote = ClientEditorDialogViewModel.Nullify(LateFeeNote);
        d.DiscountType = DiscountType;
        d.DiscountValue = DiscountValue;
        d.TaxInclusive = TaxInclusive;
        d.Template = Template;
        d.AccentColor = AccentColor;
        d.Lines = Lines.Select(l => l.ToModel()).Where(l => l.Description.Length > 0 || l.UnitPrice != 0).ToList();
        return d;
    }

    private void RecalculateTotals()
    {
        var doc = ToDocument();
        doc.Payments = _doc.Payments;
        var t = DocumentCalculator.Calculate(doc);
        string M(decimal v) => Currencies.FormatMoney(v, doc.Currency);
        SubtotalText = M(t.Subtotal);
        HasDiscount = t.Discount != 0;
        DiscountText = "-" + M(t.Discount);
        TaxLines.Clear();
        foreach (var tax in t.Taxes) TaxLines.Add(new TotalLine((TaxInclusive ? "Incl. " : "") + tax.Label, M(tax.TaxAmount)));
        TotalText = M(t.Total);
        PaidText = "-" + M(t.Paid);
        BalanceText = M(t.BalanceDue);
    }

    // ---- preview -------------------------------------------------------------------------------------------

    private void SchedulePreview(bool immediate = false)
    {
        if (!ShowPreview) return;
        _previewTimer.Stop();
        if (immediate) _ = RenderPreviewAsync();
        else _previewTimer.Start();
    }

    private async Task RenderPreviewAsync()
    {
        var version = ++_previewVersion;
        var doc = ToDocument();
        doc.Status = Status;
        doc.Payments = _doc.Payments;
        var input = _actions.BuildInput(doc);
        IsRenderingPreview = true;
        try
        {
            var images = await Task.Run(() => DocumentPdfRenderer.RenderImages(input, 144)
                .Select(bytes => (ImageSource)PrintService.LoadImage(bytes)).ToList());
            if (version != _previewVersion) return; // a newer render superseded this one
            PreviewPages.Clear();
            foreach (var img in images) PreviewPages.Add(img);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            if (version == _previewVersion) IsRenderingPreview = false;
        }
    }

    [RelayCommand]
    private void TogglePreview() => ShowPreview = !ShowPreview;

    // ---- line items ----------------------------------------------------------------------------------------

    [RelayCommand]
    private void AddLine()
    {
        var defaultTax = TaxOptions.Skip(1).FirstOrDefault(t => _taxRatesDefaultId == t.Id);
        Lines.Add(CreateLine(new LineItem { Quantity = 1, TaxName = defaultTax?.Name, TaxRate = defaultTax?.Rate ?? 0 }));
        MarkChanged();
    }

    private long? _taxRatesDefaultId => _taxRates.GetAll(_ctx.State.BusinessId).FirstOrDefault(t => t.IsDefault)?.Id;

    [RelayCommand]
    private void AddProduct(Product? product)
    {
        if (product is null) return;
        var tax = product.TaxRateId is long id ? TaxOptions.FirstOrDefault(t => t.Id == id) : null;
        var line = new LineItem
        {
            ProductId = product.Id, Description = product.Name, Details = product.Description, Quantity = 1,
            Unit = product.Unit, UnitPrice = product.UnitPrice, TaxName = tax?.Name, TaxRate = tax?.Rate ?? 0,
        };

        // Replace a blank first line instead of leaving it dangling.
        var blank = Lines.FirstOrDefault(l => string.IsNullOrWhiteSpace(l.Description) && l.UnitPrice == 0);
        var vm = CreateLine(line);
        if (blank is not null)
        {
            var index = Lines.IndexOf(blank);
            Lines[index] = vm;
        }
        else
        {
            Lines.Add(vm);
        }
        IsProductPickerOpen = false;
        ProductQuery = "";
        MarkChanged();
    }

    [RelayCommand]
    private void RemoveLine(LineItemViewModel? line)
    {
        if (line is null) return;
        var index = Lines.IndexOf(line);
        Lines.Remove(line);
        MarkChanged();
        if (!string.IsNullOrWhiteSpace(line.Description) || line.UnitPrice != 0)
        {
            _ctx.Toasts.WithUndo("Line removed", () =>
            {
                Lines.Insert(Math.Min(index, Lines.Count), line);
                MarkChanged();
            });
        }
    }

    [RelayCommand]
    private void DuplicateLine(LineItemViewModel? line)
    {
        if (line is null) return;
        Lines.Insert(Lines.IndexOf(line) + 1, CreateLine(line.ToModel()));
        MarkChanged();
    }

    [RelayCommand]
    private void MoveLineUp(LineItemViewModel? line)
    {
        if (line is null) return;
        var i = Lines.IndexOf(line);
        if (i <= 0) return;
        Lines.Move(i, i - 1);
        MarkChanged();
    }

    [RelayCommand]
    private void MoveLineDown(LineItemViewModel? line)
    {
        if (line is null) return;
        var i = Lines.IndexOf(line);
        if (i < 0 || i >= Lines.Count - 1) return;
        Lines.Move(i, i + 1);
        MarkChanged();
    }

    [RelayCommand]
    private void ToggleLineDetails(LineItemViewModel? line)
    {
        if (line is not null) line.ShowDetails = !line.ShowDetails;
    }

    [RelayCommand]
    private void SetTerms(string days)
    {
        if (int.TryParse(days, out var d)) DueDate = IssueDate.AddDays(d);
    }

    [RelayCommand]
    private void SetAccent(string hex) => AccentColor = hex;

    [RelayCommand]
    private void SetTemplate(TemplateOption option) => Template = option.Value;

    [RelayCommand]
    private void Unlock() => IsLocked = false;

    [RelayCommand]
    private async Task NewClient()
    {
        var dialog = new ClientEditorDialogViewModel(new Client { BusinessId = _ctx.State.BusinessId, Currency = Currency.Code });
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return;
        if (!_ctx.Try(() => _clients.Save(dialog.Result))) return;
        Clients.Add(dialog.Result);
        SelectedClient = dialog.Result;
        _ctx.Toasts.Success($"{dialog.Result.Name} added");
    }

    // ---- save ----------------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task Save() => await SaveCoreAsync(showToast: true);

    private Task<bool> SaveCoreAsync(bool showToast)
    {
        var doc = ToDocument();
        if (doc.Lines.Count == 0)
        {
            _ctx.Toasts.Warning("Add at least one line item before saving.");
            return Task.FromResult(false);
        }
        if (SelectedClient is null && IsInvoice)
        {
            _ctx.Toasts.Warning("Choose a client for this invoice.");
            return Task.FromResult(false);
        }

        var wasNew = IsNew;
        Document? saved = null;
        var autoNumber = wasNew && Number.Trim() == _suggestedNumber;
        if (!_ctx.Try(() => saved = _ctx.Documents.Save(doc, autoNumber))) return Task.FromResult(false);

        Load(_documents.Get(saved!.Id)!);
        _ctx.State.RefreshBusiness();
        _ctx.State.NotifyDataChanged();
        if (showToast)
            _ctx.Toasts.Success(wasNew ? $"{KindName} {Number} created" : "Changes saved");
        return Task.FromResult(true);
    }

    /// <summary>Saves first when needed: actions like send/payment always work on the stored document.</summary>
    private async Task<bool> EnsureSavedAsync()
    {
        if (!IsNew && !IsDirty) return true;
        return await SaveCoreAsync(showToast: IsNew);
    }

    public override async Task<bool> CanNavigateAwayAsync()
    {
        if (!IsDirty) return true;
        var answer = await _ctx.Dialogs.AskSaveChangesAsync(IsNew ? $"this new {KindName.ToLowerInvariant()}" : $"{KindName.ToLowerInvariant()} {Number}");
        if (answer is null) return false;
        if (answer == true) return await SaveCoreAsync(showToast: true);
        IsDirty = false;
        return true;
    }

    public override void OnNavigatedFrom() => _previewTimer.Stop();

    [RelayCommand]
    private Task Back() => _ctx.Navigation.GoBackAsync();

    private void Reload()
    {
        if (_documents.Get(_doc.Id) is { } fresh) Load(fresh);
        _ctx.State.NotifyDataChanged();
    }

    // ---- lifecycle actions ---------------------------------------------------------------------------------

    [RelayCommand]
    private async Task Send()
    {
        if (!await EnsureSavedAsync()) return;
        if (await _actions.SendAsync(_doc)) Reload();
    }

    [RelayCommand]
    private async Task MarkSent()
    {
        if (!await EnsureSavedAsync()) return;
        if (_ctx.Try(() => _ctx.Documents.MarkSent(_doc.Id)))
        {
            Reload();
            _ctx.Toasts.Success($"{Number} marked as sent");
        }
    }

    [RelayCommand]
    private void MarkViewed()
    {
        if (_ctx.Try(() => _ctx.Documents.MarkViewed(_doc.Id))) Reload();
    }

    [RelayCommand]
    private async Task RecordPayment()
    {
        if (!await EnsureSavedAsync()) return;
        if (await _actions.RecordPaymentAsync(_doc.Id) is not null) Reload();
    }

    [RelayCommand]
    private async Task MarkPaid()
    {
        if (!await EnsureSavedAsync()) return;
        if (_ctx.Try(() => _ctx.Documents.MarkPaid(_doc.Id)))
        {
            Reload();
            _ctx.Toasts.Success($"{Number} is paid in full");
        }
    }

    [RelayCommand]
    private async Task DeletePayment(Payment? payment)
    {
        if (payment is null) return;
        if (!await _ctx.Dialogs.ConfirmAsync("Remove this payment?",
                $"{Currencies.FormatMoney(payment.Amount, _doc.Currency)} on {payment.Date:dd MMM yyyy} will be removed and the balance updated.",
                "Remove payment", destructive: true)) return;
        if (_ctx.Try(() => _ctx.Documents.DeletePayment(_doc.Id, payment.Id)))
        {
            Reload();
            _ctx.Toasts.Info("Payment removed");
        }
    }

    [RelayCommand]
    private async Task Accept()
    {
        if (!await EnsureSavedAsync()) return;
        if (_ctx.Try(() => _ctx.Documents.MarkAccepted(_doc.Id)))
        {
            Reload();
            _ctx.Toasts.Show("Estimate accepted", ToastKind.Success, "Convert to invoice", () => ConvertCommand.Execute(null));
        }
    }

    [RelayCommand]
    private async Task Decline()
    {
        if (!await EnsureSavedAsync()) return;
        if (_ctx.Try(() => _ctx.Documents.MarkDeclined(_doc.Id))) Reload();
    }

    [RelayCommand]
    private async Task Convert()
    {
        if (!await EnsureSavedAsync()) return;
        Document? invoice = null;
        if (!_ctx.Try(() => invoice = _ctx.Documents.ConvertToInvoice(_doc.Id, _ctx.State.Business))) return;
        _ctx.State.RefreshBusiness();
        _ctx.State.NotifyDataChanged();
        _ctx.Toasts.Success($"Invoice {invoice!.Number} created from {Number}");
        IsDirty = false;
        await _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(DocumentKind.Invoice, invoice.Id));
    }

    [RelayCommand]
    private async Task OpenLinked()
    {
        var id = _doc.ConvertedToId ?? _doc.ConvertedFromId;
        if (id is null) return;
        var linked = _documents.Get(id.Value);
        if (linked is null || linked.IsDeleted)
        {
            _ctx.Toasts.Info("The linked document was deleted.");
            return;
        }
        await _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(linked.Kind, linked.Id));
    }

    [RelayCommand]
    private async Task Duplicate()
    {
        if (!await EnsureSavedAsync()) return;
        Document? copy = null;
        if (!_ctx.Try(() => copy = _ctx.Documents.Duplicate(_doc.Id, _ctx.State.Business))) return;
        _ctx.State.RefreshBusiness();
        _ctx.State.NotifyDataChanged();
        _ctx.Toasts.Success($"Created {copy!.Number}");
        await _ctx.Navigation.NavigateAsync<DocumentEditorViewModel>(new EditorRequest(copy.Kind, copy.Id));
    }

    [RelayCommand]
    private async Task Void()
    {
        if (!await _ctx.Dialogs.ConfirmAsync($"Void {Number}?", "A void invoice stays in your records but no longer counts as money owed.", "Void invoice", destructive: true))
            return;
        if (_ctx.Try(() => _ctx.Documents.MarkVoid(_doc.Id))) Reload();
    }

    [RelayCommand]
    private void RevertToDraft()
    {
        if (_ctx.Try(() => _ctx.Documents.RevertToDraft(_doc.Id))) Reload();
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (IsNew)
        {
            IsDirty = false;
            await _ctx.Navigation.GoBackAsync();
            return;
        }
        if (await _actions.DeleteAsync(_doc))
        {
            IsDirty = false;
            await _ctx.Navigation.GoBackAsync();
        }
    }

    [RelayCommand]
    private async Task DownloadPdf()
    {
        if (!await EnsureSavedAsync()) return;
        await _actions.DownloadPdfAsync(_documents.Get(_doc.Id)!);
    }

    [RelayCommand]
    private async Task OpenPdf()
    {
        if (!await EnsureSavedAsync()) return;
        await _actions.OpenPdfAsync(_documents.Get(_doc.Id)!);
    }

    [RelayCommand]
    private async Task Print()
    {
        if (!await EnsureSavedAsync()) return;
        await _actions.PrintAsync(_documents.Get(_doc.Id)!);
    }

    // ---- attachments ---------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task AddAttachment()
    {
        var files = _ctx.Files.OpenFiles("Attach files", "Documents and images|*.pdf;*.png;*.jpg;*.jpeg;*.gif;*.docx;*.xlsx;*.txt;*.csv|All files|*.*");
        if (files.Length == 0) return;
        if (!await EnsureSavedAsync()) return;
        _ctx.Try(() =>
        {
            foreach (var path in files)
            {
                var info = new FileInfo(path);
                if (info.Length > 20 * 1024 * 1024)
                    throw new ValidationException($"{info.Name} is larger than 20 MB.");
                Attachments.Add(_documents.AddAttachment(_doc.Id, info.Name, File.ReadAllBytes(path)));
            }
            OnPropertyChanged(nameof(HasAttachments));
            _ctx.Toasts.Success(files.Length == 1 ? "File attached" : $"{files.Length} files attached");
        });
    }

    [RelayCommand]
    private void OpenAttachment(Attachment? attachment)
    {
        if (attachment is null) return;
        _ctx.Try(() =>
        {
            var data = _documents.GetAttachmentData(attachment.Id) ?? throw new ValidationException("The file could not be read.");
            _ctx.Shell.Open(_ctx.Shell.WriteTemp(attachment.FileName, data));
        });
    }

    [RelayCommand]
    private async Task RemoveAttachment(Attachment? attachment)
    {
        if (attachment is null) return;
        if (!await _ctx.Dialogs.ConfirmAsync("Remove attachment?", attachment.FileName, "Remove", destructive: true)) return;
        _ctx.Try(() =>
        {
            _documents.DeleteAttachment(attachment.Id);
            Attachments.Remove(attachment);
            OnPropertyChanged(nameof(HasAttachments));
        });
    }

    // ---- version history -----------------------------------------------------------------------------------

    [RelayCommand]
    private async Task ShowHistory()
    {
        if (IsNew) return;
        var revisions = _documents.GetRevisions(_doc.Id);
        if (revisions.Count == 0)
        {
            _ctx.Toasts.Info("No earlier versions yet.");
            return;
        }
        var dialog = new RevisionHistoryDialogViewModel(revisions, Currency.Code, Version);
        if (!await _ctx.Dialogs.ShowAsync(dialog) || dialog.Chosen is null) return;

        var snapshot = DocumentService.FromSnapshot(dialog.Chosen.SnapshotJson);
        if (snapshot is null) return;

        // Restore content into the editor; identity, status and number stay as they are.
        snapshot.Id = _doc.Id;
        snapshot.Number = _doc.Number;
        snapshot.Status = _doc.Status;
        snapshot.Version = _doc.Version;
        snapshot.Payments = _doc.Payments;
        snapshot.Attachments = _doc.Attachments;
        snapshot.ConvertedToId = _doc.ConvertedToId;
        snapshot.SentAt = _doc.SentAt;
        Load(snapshot);
        IsDirty = true;
        _ctx.Toasts.Info($"Restored version {dialog.Chosen.Version}. Save to keep it as a new version.");
    }
}
