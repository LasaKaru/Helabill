using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.Core.Models;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels.Dialogs;

public sealed partial class ConfirmDialogViewModel : DialogViewModel
{
    public ConfirmDialogViewModel(string title, string message, string confirmText, string? cancelText, bool destructive)
    {
        _title = title;
        Message = message;
        ConfirmText = confirmText;
        CancelText = cancelText;
        IsDestructive = destructive;
    }

    private readonly string _title;
    public override string Title => _title;
    public override double Width => 440;
    public string Message { get; }
    public string ConfirmText { get; }
    public string? CancelText { get; }
    public bool IsDestructive { get; }
    public bool ShowDismiss { get; init; }
    public bool Dismissed { get; private set; }

    [RelayCommand]
    private void Confirm() => Close(true);

    [RelayCommand]
    private void Cancel() => Close(false);

    [RelayCommand]
    private void Dismiss()
    {
        Dismissed = true;
        Close(false);
    }
}

/// <summary>Add / edit a client.</summary>
public sealed partial class ClientEditorDialogViewModel : DialogViewModel
{
    public ClientEditorDialogViewModel(Client client)
    {
        Result = client.Clone();
        _name = Result.Name;
        _company = Result.Company ?? "";
        _email = Result.Email ?? "";
        _phone = Result.Phone ?? "";
        _address = Result.Address ?? "";
        _taxId = Result.TaxId ?? "";
        _tags = Result.Tags ?? "";
        _notes = Result.Notes ?? "";
        _currency = Currencies.Get(Result.Currency);
    }

    public Client Result { get; }
    public override string Title => Result.Id == 0 ? "New client" : "Edit client";
    public override double Width => 560;
    public IReadOnlyList<CurrencyInfo> CurrencyOptions => Currencies.All;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _company;
    [ObservableProperty] private string _email;
    [ObservableProperty] private string _phone;
    [ObservableProperty] private string _address;
    [ObservableProperty] private string _taxId;
    [ObservableProperty] private string _tags;
    [ObservableProperty] private string _notes;
    [ObservableProperty] private CurrencyInfo _currency;
    [ObservableProperty] private string? _error;

    public override bool Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            Error = "Please enter the client's name.";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(Email) && EmailService.SplitAddresses(Email).Any(a => !a.Contains('@')))
        {
            Error = "That email address doesn't look right.";
            return false;
        }
        Result.Name = Name.Trim();
        Result.Company = Nullify(Company);
        Result.Email = Nullify(Email);
        Result.Phone = Nullify(Phone);
        Result.Address = Nullify(Address);
        Result.TaxId = Nullify(TaxId);
        Result.Tags = Nullify(Tags);
        Result.Notes = Nullify(Notes);
        Result.Currency = Currency.Code;
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (Validate()) Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);

    internal static string? Nullify(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed record TaxOption(string Label, string? Name, decimal Rate, long? Id)
{
    public static TaxOption None { get; } = new("No tax", null, 0, null);
    public static TaxOption From(TaxRate t) => new(t.Display, t.Name, t.Rate, t.Id);
    public override string ToString() => Label;
}

/// <summary>Add / edit a product or service.</summary>
public sealed partial class ProductEditorDialogViewModel : DialogViewModel
{
    public ProductEditorDialogViewModel(Product product, IReadOnlyList<TaxRate> taxRates, IEnumerable<string> categories, string currency)
    {
        Result = product.Clone();
        TaxOptions = new[] { TaxOption.None }.Concat(taxRates.Select(TaxOption.From)).ToList();
        Categories = categories.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c).ToList();
        CurrencyCode = currency;
        _name = Result.Name;
        _description = Result.Description ?? "";
        _unitPrice = Result.UnitPrice;
        _unit = Result.Unit ?? "";
        _category = Result.Category ?? "";
        _tax = TaxOptions.FirstOrDefault(t => t.Id == Result.TaxRateId) ?? TaxOption.None;
    }

    public Product Result { get; }
    public override string Title => Result.Id == 0 ? "New product or service" : "Edit item";
    public override double Width => 520;
    public IReadOnlyList<TaxOption> TaxOptions { get; }
    public IReadOnlyList<string> Categories { get; }
    public IReadOnlyList<string> UnitSuggestions { get; } = new[] { "hour", "day", "item", "project", "page", "month", "year", "kg", "unit" };
    public string CurrencyCode { get; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _description;
    [ObservableProperty] private decimal _unitPrice;
    [ObservableProperty] private string _unit;
    [ObservableProperty] private string _category;
    [ObservableProperty] private TaxOption _tax;
    [ObservableProperty] private string? _error;

    public override bool Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            Error = "Please enter a name.";
            return false;
        }
        if (UnitPrice < 0)
        {
            Error = "The price cannot be negative.";
            return false;
        }
        Result.Name = Name.Trim();
        Result.Description = ClientEditorDialogViewModel.Nullify(Description);
        Result.UnitPrice = UnitPrice;
        Result.Unit = ClientEditorDialogViewModel.Nullify(Unit);
        Result.Category = ClientEditorDialogViewModel.Nullify(Category);
        Result.TaxRateId = Tax.Id;
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (Validate()) Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>Record a full or partial payment.</summary>
public sealed partial class RecordPaymentDialogViewModel : DialogViewModel
{
    public RecordPaymentDialogViewModel(Document invoice)
    {
        Invoice = invoice;
        _amount = invoice.BalanceDue;
        _date = DateOnly.FromDateTime(DateTime.Today);
    }

    public Document Invoice { get; }
    public override string Title => "Record payment";
    public override double Width => 480;
    public string Summary => $"{Invoice.Number} · {Invoice.ClientName ?? "No client"}";
    public string BalanceText => Currencies.FormatMoney(Invoice.BalanceDue, Invoice.Currency);
    public string TotalText => Currencies.FormatMoney(Invoice.Total, Invoice.Currency);
    public IReadOnlyList<PaymentMethod> Methods { get; } = Enum.GetValues<PaymentMethod>();

    [ObservableProperty] private decimal _amount;
    [ObservableProperty] private DateOnly _date;
    [ObservableProperty] private PaymentMethod _method = PaymentMethod.BankTransfer;
    [ObservableProperty] private string _reference = "";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string? _error;

    public bool IsFullPayment => Amount >= Invoice.BalanceDue;
    public string RemainingText => Currencies.FormatMoney(Math.Max(0, Invoice.BalanceDue - Amount), Invoice.Currency);

    partial void OnAmountChanged(decimal value)
    {
        OnPropertyChanged(nameof(IsFullPayment));
        OnPropertyChanged(nameof(RemainingText));
    }

    [RelayCommand]
    private void PayInFull() => Amount = Invoice.BalanceDue;

    public Payment ToPayment() => new()
    {
        DocumentId = Invoice.Id,
        Amount = Amount,
        Date = Date,
        Method = Method,
        Reference = ClientEditorDialogViewModel.Nullify(Reference),
        Notes = ClientEditorDialogViewModel.Nullify(Notes),
    };

    public override bool Validate()
    {
        if (Amount <= 0)
        {
            Error = "Enter an amount greater than zero.";
            return false;
        }
        if (Amount > Invoice.BalanceDue)
        {
            Error = $"That's more than the balance due ({BalanceText}).";
            return false;
        }
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (Validate()) Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>Choose an invoice/estimate from a list.</summary>
public sealed partial class PickDocumentDialogViewModel : DialogViewModel
{
    private readonly IReadOnlyList<Document> _all;

    public PickDocumentDialogViewModel(string title, string message, IReadOnlyList<Document> documents)
    {
        _title = title;
        Message = message;
        _all = documents;
        foreach (var d in documents) Items.Add(d);
    }

    private readonly string _title;
    public override string Title => _title;
    public override double Width => 520;
    public string Message { get; }
    public ObservableCollection<Document> Items { get; } = new();

    [ObservableProperty] private Document? _selected;
    [ObservableProperty] private string _filter = "";

    partial void OnFilterChanged(string value)
    {
        Items.Clear();
        foreach (var d in _all.Where(d => string.IsNullOrWhiteSpace(value)
                     || d.Number.Contains(value, StringComparison.OrdinalIgnoreCase)
                     || (d.ClientName?.Contains(value, StringComparison.OrdinalIgnoreCase) ?? false)))
            Items.Add(d);
    }

    [RelayCommand]
    private void Choose(Document? doc)
    {
        Selected = doc ?? Selected;
        if (Selected is not null) Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>Simple text prompt (e.g. new business name).</summary>
public sealed partial class InputDialogViewModel : DialogViewModel
{
    public InputDialogViewModel(string title, string label, string value = "", string confirmText = "OK")
    {
        _title = title;
        Label = label;
        _value = value;
        ConfirmText = confirmText;
    }

    private readonly string _title;
    public override string Title => _title;
    public override double Width => 420;
    public string Label { get; }
    public string ConfirmText { get; }

    [ObservableProperty] private string _value;

    [RelayCommand]
    private void Confirm()
    {
        if (!string.IsNullOrWhiteSpace(Value)) Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>Send an invoice/estimate by email (SMTP) or via the default mail app.</summary>
public sealed partial class SendDocumentDialogViewModel : DialogViewModel
{
    public SendDocumentDialogViewModel(Document doc, string to, string subject, string body, bool smtpConfigured, string pdfFileName)
    {
        Document = doc;
        _to = to;
        _subject = subject;
        _body = body;
        SmtpConfigured = smtpConfigured;
        PdfFileName = pdfFileName;
        _attachExtras = doc.Attachments.Count > 0;
    }

    public Document Document { get; }
    public override string Title => $"Send {Document.Kind.ToDisplay().ToLowerInvariant()} {Document.Number}";
    public override double Width => 600;
    public bool SmtpConfigured { get; }
    public string PdfFileName { get; }
    public bool HasExtras => Document.Attachments.Count > 0;
    public string ExtrasText => $"Include {Document.Attachments.Count} attachment{(Document.Attachments.Count == 1 ? "" : "s")}";

    [ObservableProperty] private string _to;
    [ObservableProperty] private string _cc = "";
    [ObservableProperty] private string _subject;
    [ObservableProperty] private string _body;
    [ObservableProperty] private bool _attachExtras;
    [ObservableProperty] private bool _markAsSent = true;
    [ObservableProperty] private string? _error;

    /// <summary>True = send through SMTP; false = hand over to the default mail app.</summary>
    public bool UseSmtp { get; private set; }

    public override bool Validate()
    {
        if (string.IsNullOrWhiteSpace(To) || EmailService.SplitAddresses(To).Any(a => !a.Contains('@')))
        {
            Error = "Enter a valid recipient email address.";
            return false;
        }
        return true;
    }

    [RelayCommand]
    private void SendSmtp()
    {
        UseSmtp = true;
        if (Validate()) Close(true);
    }

    [RelayCommand]
    private void OpenMailApp()
    {
        UseSmtp = false;
        if (Validate()) Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

public sealed record RevisionItem(DocumentRevision Revision, string Label, string Detail);

/// <summary>Version history of an estimate.</summary>
public sealed partial class RevisionHistoryDialogViewModel : DialogViewModel
{
    public RevisionHistoryDialogViewModel(IReadOnlyList<DocumentRevision> revisions, string currency, int currentVersion)
    {
        Items = revisions.Select(r => new RevisionItem(r,
            $"Version {r.Version}" + (r.Version == currentVersion ? " (current)" : ""),
            $"{r.CreatedAt.ToLocalTime().ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture)} · {Currencies.FormatMoney(r.Total, currency)}")).ToList();
        CurrentVersion = currentVersion;
    }

    public override string Title => "Version history";
    public override double Width => 480;
    public IReadOnlyList<RevisionItem> Items { get; }
    public int CurrentVersion { get; }
    public DocumentRevision? Chosen { get; private set; }

    [RelayCommand]
    private void Restore(RevisionItem? item)
    {
        if (item is null || item.Revision.Version == CurrentVersion) return;
        Chosen = item.Revision;
        Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}
