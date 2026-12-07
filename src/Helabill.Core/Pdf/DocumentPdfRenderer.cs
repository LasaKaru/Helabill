using System.Globalization;
using Helabill.Core.Models;
using Helabill.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using HbDocument = Helabill.Core.Models.Document;

namespace Helabill.Core.Pdf;

/// <summary>Everything the renderer needs; detached from the database so the live preview can render unsaved edits.</summary>
public sealed record PdfInput(HbDocument Document, BusinessProfile Business, Client? Client);

/// <summary>
/// Renders invoices and estimates with QuestPDF. Four templates share one layout pipeline and differ in
/// header treatment, table styling and use of the brand color.
/// </summary>
public static class DocumentPdfRenderer
{
    private static readonly object InitLock = new();
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        lock (InitLock)
        {
            if (_initialized) return;
            // Community license: free for individuals and businesses under the QuestPDF revenue threshold.
            QuestPDF.Settings.License = LicenseType.Community;
            QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
            QuestPDF.Settings.EnableDebugging = false;
            _initialized = true;
        }
    }

    public static byte[] GeneratePdf(PdfInput input)
    {
        EnsureInitialized();
        return Build(input).GeneratePdf();
    }

    public static void SavePdf(PdfInput input, string path)
    {
        EnsureInitialized();
        File.WriteAllBytes(path, Build(input).GeneratePdf());
    }

    /// <summary>Renders each page to PNG (used for the live preview and for printing).</summary>
    public static IReadOnlyList<byte[]> RenderImages(PdfInput input, int dpi = 110)
    {
        EnsureInitialized();
        return Build(input).GenerateImages(new ImageGenerationSettings
        {
            ImageFormat = ImageFormat.Png,
            RasterDpi = dpi,
        }).ToList();
    }

    public static string SuggestedFileName(HbDocument doc, Client? client)
    {
        var who = client?.Company ?? client?.Name ?? doc.ClientName ?? "";
        var raw = $"{doc.Kind.ToDisplay()} {doc.Number}{(who.Length > 0 ? " - " + who : "")}.pdf";
        foreach (var ch in Path.GetInvalidFileNameChars()) raw = raw.Replace(ch, '_');
        return raw;
    }

    private static QuestPDF.Fluent.Document Build(PdfInput input) =>
        QuestPDF.Fluent.Document.Create(container => new Composer(input).Compose(container))
            .WithMetadata(new DocumentMetadata
            {
                Title = $"{input.Document.Kind.ToDisplay()} {input.Document.Number}",
                Author = input.Business.Name,
                Creator = "Helabill",
                Producer = "Helabill",
            });

    private sealed class Composer
    {
        private readonly HbDocument _doc;
        private readonly BusinessProfile _biz;
        private readonly Client? _client;
        private readonly DocumentTotals _totals;
        private readonly DocumentTemplate _template;
        private readonly string _accent;
        private readonly string _accentSoft;
        private const string White = "#FFFFFF";
        private readonly string _ink = "#111827";
        private readonly string _muted = "#6B7280";
        private readonly string _line = "#E5E7EB";
        private readonly bool _showDiscountColumn;
        private readonly bool _showTaxColumn;

        public Composer(PdfInput input)
        {
            _doc = input.Document;
            _biz = input.Business;
            _client = input.Client;
            _totals = DocumentCalculator.Calculate(_doc);
            _template = _doc.Template;
            _accent = NormalizeHex(_doc.AccentColor ?? _biz.BrandColor, "#4F46E5");
            _accentSoft = Blend(_accent, "#FFFFFF", 0.90);
            _showDiscountColumn = _doc.Lines.Any(l => l.DiscountPercent != 0);
            _showTaxColumn = _doc.Lines.Any(l => l.TaxRate != 0);
        }

        private string Money(decimal amount) => Currencies.FormatMoney(amount, _doc.Currency);
        private static string Date(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        private static string Qty(decimal q) => q.ToString("0.##", CultureInfo.InvariantCulture);

        private string Title => _doc.IsInvoice ? "INVOICE" : "ESTIMATE";

        public void Compose(IDocumentContainer container)
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(_template == DocumentTemplate.Bold ? 0 : 42);
                page.MarginVertical(_template == DocumentTemplate.Bold ? 0 : 40);
                page.PageColor(White);
                page.DefaultTextStyle(t => t.FontSize(9.5f).FontColor(_ink).LineHeight(1.35f));

                if (_template == DocumentTemplate.Bold)
                {
                    page.Header().Element(BoldHeader);
                    page.Content().PaddingHorizontal(42).PaddingTop(24).Element(Content);
                    page.Footer().PaddingHorizontal(42).PaddingBottom(28).Element(Footer);
                }
                else
                {
                    page.Header().Element(StandardHeader);
                    page.Content().PaddingTop(22).Element(Content);
                    page.Footer().Element(Footer);
                }
            });
        }

        // ---- headers -------------------------------------------------------------------------------------

        private void StandardHeader(IContainer container)
        {
            container.Column(col =>
            {
                if (_template == DocumentTemplate.Modern)
                    col.Item().Height(5).Background(_accent);

                col.Item().PaddingTop(_template == DocumentTemplate.Modern ? 18 : 0).Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        if (_biz.Logo is { Length: > 0 } logo)
                            left.Item().PaddingBottom(8).Height(48).AlignLeft().Image(logo).FitHeight();
                        BusinessBlock(left, _template == DocumentTemplate.Minimal ? _ink : _ink);
                    });

                    row.ConstantItem(200).AlignRight().Column(right =>
                    {
                        var titleColor = _template switch
                        {
                            DocumentTemplate.Classic => _ink,
                            DocumentTemplate.Minimal => _ink,
                            _ => _accent,
                        };
                        right.Item().AlignRight().Text(Title)
                            .FontSize(_template == DocumentTemplate.Minimal ? 20 : 26)
                            .Bold().FontColor(titleColor).LetterSpacing(_template == DocumentTemplate.Minimal ? 0.15f : 0.04f);
                        right.Item().AlignRight().Text($"# {_doc.Number}").FontSize(11).FontColor(_muted);
                        StatusBadge(right);
                    });
                });

                if (_template == DocumentTemplate.Classic)
                    col.Item().PaddingTop(14).LineHorizontal(1.5f).LineColor(_ink);
                else if (_template == DocumentTemplate.Minimal)
                    col.Item().PaddingTop(14).LineHorizontal(0.5f).LineColor(_line);
            });
        }

        private void BoldHeader(IContainer container)
        {
            container.Background(_accent).PaddingHorizontal(42).PaddingVertical(30).Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    if (_biz.Logo is { Length: > 0 } logo)
                        left.Item().PaddingBottom(8).Height(44).AlignLeft().Image(logo).FitHeight();
                    left.Item().Text(_biz.Name).FontSize(15).Bold().FontColor(White);
                    foreach (var line in BusinessLines())
                        left.Item().Text(line).FontSize(9).FontColor("#E0E7FF");
                });
                row.ConstantItem(210).AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text(Title).FontSize(30).ExtraBold().FontColor(White).LetterSpacing(0.05f);
                    right.Item().AlignRight().Text($"# {_doc.Number}").FontSize(11).FontColor("#E0E7FF");
                    right.Item().AlignRight().PaddingTop(10).Text(_doc.IsInvoice ? "AMOUNT DUE" : "ESTIMATE TOTAL").FontSize(8).FontColor("#E0E7FF").LetterSpacing(0.1f);
                    right.Item().AlignRight().Text(Money(_doc.IsInvoice ? _totals.BalanceDue : _totals.Total))
                        .FontSize(18).Bold().FontColor(White);
                });
            });
        }

        private IEnumerable<string> BusinessLines()
        {
            if (!string.IsNullOrWhiteSpace(_biz.Address))
                foreach (var l in _biz.Address.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    yield return l;
            var contact = string.Join("  ·  ", new[] { _biz.Phone, _biz.Email }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (contact.Length > 0) yield return contact;
            if (!string.IsNullOrWhiteSpace(_biz.Website)) yield return _biz.Website!;
            if (!string.IsNullOrWhiteSpace(_biz.TaxId)) yield return $"Tax ID: {_biz.TaxId}";
        }

        private void BusinessBlock(ColumnDescriptor col, string color)
        {
            col.Item().Text(_biz.Name).FontSize(14).Bold().FontColor(color);
            foreach (var line in BusinessLines())
                col.Item().Text(line).FontSize(9).FontColor(_muted);
        }

        private void StatusBadge(ColumnDescriptor col)
        {
            var (label, color) = _doc.Status switch
            {
                DocumentStatus.Paid => ("PAID", "#16A34A"),
                DocumentStatus.Overdue => ("OVERDUE", "#DC2626"),
                DocumentStatus.Partial => ("PARTIALLY PAID", "#EA580C"),
                DocumentStatus.Void => ("VOID", "#6B7280"),
                DocumentStatus.Accepted => ("ACCEPTED", "#16A34A"),
                DocumentStatus.Declined => ("DECLINED", "#DC2626"),
                _ => (null, null),
            };
            if (label is null) return;
            col.Item().AlignRight().PaddingTop(8)
                .Border(1.2f).BorderColor(color!).PaddingHorizontal(8).PaddingVertical(3)
                .Text(label).FontSize(9).Bold().FontColor(color!).LetterSpacing(0.1f);
        }

        // ---- content -------------------------------------------------------------------------------------

        private void Content(IContainer container)
        {
            container.Column(col =>
            {
                col.Spacing(18);
                col.Item().Element(PartiesAndDates);
                if (!string.IsNullOrWhiteSpace(_doc.Title))
                    col.Item().Text(_doc.Title!).FontSize(12).SemiBold();
                col.Item().Element(LineItemsTable);
                col.Item().Element(TotalsBlock);
                col.Item().Element(NotesBlock);
            });
        }

        private void PartiesAndDates(IContainer container)
        {
            container.Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    Label(c, _doc.IsInvoice ? "BILL TO" : "PREPARED FOR");
                    if (_client is null && string.IsNullOrWhiteSpace(_doc.ClientName))
                    {
                        c.Item().Text("—").FontColor(_muted);
                        return;
                    }
                    var name = _client?.Name ?? _doc.ClientName ?? "";
                    c.Item().Text(name).FontSize(11).SemiBold();
                    if (!string.IsNullOrWhiteSpace(_client?.Company) && _client!.Company != name)
                        c.Item().Text(_client.Company!);
                    if (!string.IsNullOrWhiteSpace(_client?.Address))
                        foreach (var l in _client!.Address!.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                            c.Item().Text(l).FontColor(_muted);
                    if (!string.IsNullOrWhiteSpace(_client?.Email)) c.Item().Text(_client!.Email!).FontColor(_muted);
                    if (!string.IsNullOrWhiteSpace(_client?.Phone)) c.Item().Text(_client!.Phone!).FontColor(_muted);
                    if (!string.IsNullOrWhiteSpace(_client?.TaxId)) c.Item().Text($"Tax ID: {_client!.TaxId}").FontColor(_muted);
                });

                row.ConstantItem(210).Column(c =>
                {
                    DetailRow(c, "Issue date", Date(_doc.IssueDate));
                    if (_doc.DueDate is { } due)
                        DetailRow(c, _doc.IsInvoice ? "Due date" : "Valid until", Date(due));
                    if (!string.IsNullOrWhiteSpace(_doc.Reference))
                        DetailRow(c, "Reference", _doc.Reference!);
                    DetailRow(c, "Currency", _doc.Currency);
                    if (_template != DocumentTemplate.Bold)
                    {
                        c.Item().PaddingTop(6).Background(_template == DocumentTemplate.Minimal ? "#F9FAFB" : _accentSoft)
                            .Padding(8).Row(r =>
                            {
                                r.RelativeItem().AlignMiddle().Text(_doc.IsInvoice ? "Amount due" : "Estimate total")
                                    .FontSize(9).FontColor(_muted);
                                r.AutoItem().AlignMiddle().Text(Money(_doc.IsInvoice ? _totals.BalanceDue : _totals.Total))
                                    .FontSize(13).Bold().FontColor(_template == DocumentTemplate.Minimal ? _ink : _accent);
                            });
                    }
                });
            });
        }

        private void Label(ColumnDescriptor c, string text) =>
            c.Item().PaddingBottom(4).Text(text).FontSize(8).SemiBold().FontColor(_muted).LetterSpacing(0.1f);

        private void DetailRow(ColumnDescriptor c, string label, string value) =>
            c.Item().PaddingVertical(1).Row(r =>
            {
                r.RelativeItem().Text(label).FontColor(_muted);
                r.AutoItem().Text(value).SemiBold();
            });

        private void LineItemsTable(IContainer container)
        {
            var headerBg = _template switch
            {
                DocumentTemplate.Modern => _accent,
                DocumentTemplate.Bold => _ink,
                DocumentTemplate.Classic => "#F3F4F6",
                _ => White,
            };
            var headerFg = _template is DocumentTemplate.Modern or DocumentTemplate.Bold ? White : _muted;

            container.Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(24);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(1.2f);
                    cols.RelativeColumn(2);
                    if (_showDiscountColumn) cols.RelativeColumn(1.2f);
                    if (_showTaxColumn) cols.RelativeColumn(1.4f);
                    cols.RelativeColumn(2.2f);
                });

                table.Header(h =>
                {
                    IContainer Head(IContainer c) =>
                        c.Background(headerBg).PaddingVertical(7).PaddingHorizontal(6)
                         .BorderBottom(_template == DocumentTemplate.Minimal ? 1 : 0).BorderColor(_ink);

                    h.Cell().Element(Head).Text("#").FontSize(8.5f).SemiBold().FontColor(headerFg);
                    h.Cell().Element(Head).Text("DESCRIPTION").FontSize(8.5f).SemiBold().FontColor(headerFg);
                    h.Cell().Element(Head).AlignRight().Text("QTY").FontSize(8.5f).SemiBold().FontColor(headerFg);
                    h.Cell().Element(Head).AlignRight().Text("RATE").FontSize(8.5f).SemiBold().FontColor(headerFg);
                    if (_showDiscountColumn) h.Cell().Element(Head).AlignRight().Text("DISC.").FontSize(8.5f).SemiBold().FontColor(headerFg);
                    if (_showTaxColumn) h.Cell().Element(Head).AlignRight().Text("TAX").FontSize(8.5f).SemiBold().FontColor(headerFg);
                    h.Cell().Element(Head).AlignRight().Text("AMOUNT").FontSize(8.5f).SemiBold().FontColor(headerFg);
                });

                var index = 0;
                foreach (var line in _doc.Lines)
                {
                    index++;
                    var zebra = _template == DocumentTemplate.Classic && index % 2 == 0 ? "#FAFAFA" : White;
                    IContainer Cell(IContainer c) =>
                        c.Background(zebra).BorderBottom(0.6f).BorderColor(_line).PaddingVertical(7).PaddingHorizontal(6);

                    var lt = DocumentCalculator.CalculateLine(line, _doc.TaxInclusive, _doc.Currency);

                    table.Cell().Element(Cell).Text(index.ToString(CultureInfo.InvariantCulture)).FontColor(_muted);
                    table.Cell().Element(Cell).Column(c =>
                    {
                        c.Item().Text(string.IsNullOrWhiteSpace(line.Description) ? "Item" : line.Description).SemiBold();
                        if (!string.IsNullOrWhiteSpace(line.Details))
                            c.Item().Text(line.Details!).FontSize(8.5f).FontColor(_muted);
                    });
                    table.Cell().Element(Cell).AlignRight().Text(Qty(line.Quantity) + (string.IsNullOrWhiteSpace(line.Unit) ? "" : " " + line.Unit));
                    table.Cell().Element(Cell).AlignRight().Text(Money(line.UnitPrice));
                    if (_showDiscountColumn)
                        table.Cell().Element(Cell).AlignRight().Text(line.DiscountPercent == 0 ? "—" : $"{line.DiscountPercent:0.##}%");
                    if (_showTaxColumn)
                        table.Cell().Element(Cell).AlignRight().Text(line.TaxRate == 0 ? "—" : $"{line.TaxRate:0.##}%");
                    table.Cell().Element(Cell).AlignRight().Text(Money(lt.Net)).SemiBold();
                }

                if (_doc.Lines.Count == 0)
                {
                    table.Cell().ColumnSpan((uint)(5 + (_showDiscountColumn ? 1 : 0) + (_showTaxColumn ? 1 : 0)))
                        .PaddingVertical(18).AlignCenter().Text("No line items yet").FontColor(_muted).Italic();
                }
            });
        }

        private void TotalsBlock(IContainer container)
        {
            container.Row(row =>
            {
                row.RelativeItem().PaddingRight(24).Column(c =>
                {
                    if (_doc.IsInvoice && _doc.Payments.Count > 0)
                    {
                        Label(c, "PAYMENTS RECEIVED");
                        foreach (var p in _doc.Payments.OrderBy(p => p.Date))
                            c.Item().Text($"{Date(p.Date)} · {p.Method.ToDisplay()} · {Money(p.Amount)}").FontSize(8.5f).FontColor(_muted);
                    }
                });

                row.ConstantItem(230).Column(c =>
                {
                    TotalRow(c, "Subtotal", Money(_totals.Subtotal));
                    if (_totals.Discount != 0)
                    {
                        var label = _doc.DiscountType == DiscountType.Percent ? $"Discount ({_doc.DiscountValue:0.##}%)" : "Discount";
                        TotalRow(c, label, "-" + Money(_totals.Discount));
                    }
                    foreach (var tax in _totals.Taxes)
                        TotalRow(c, (_doc.TaxInclusive ? "Incl. " : "") + tax.Label, Money(tax.TaxAmount));

                    c.Item().PaddingTop(4).LineHorizontal(1).LineColor(_template == DocumentTemplate.Minimal ? _ink : _line);
                    c.Item().PaddingVertical(6).Row(r =>
                    {
                        r.RelativeItem().Text("Total").FontSize(12).Bold();
                        r.AutoItem().Text(Money(_totals.Total)).FontSize(12).Bold()
                            .FontColor(_template is DocumentTemplate.Minimal or DocumentTemplate.Classic ? _ink : _accent);
                    });

                    if (_doc.IsInvoice && _totals.Paid > 0)
                    {
                        TotalRow(c, "Paid", "-" + Money(_totals.Paid));
                        c.Item().PaddingTop(4).Background(_accentSoft).Padding(8).Row(r =>
                        {
                            r.RelativeItem().Text("Balance due").Bold();
                            r.AutoItem().Text(Money(_totals.BalanceDue)).Bold().FontColor(_accent);
                        });
                    }
                });
            });
        }

        private void TotalRow(ColumnDescriptor c, string label, string value) =>
            c.Item().PaddingVertical(2).Row(r =>
            {
                r.RelativeItem().Text(label).FontColor(_muted);
                r.AutoItem().Text(value);
            });

        private void NotesBlock(IContainer container)
        {
            container.Column(col =>
            {
                col.Spacing(12);
                if (_doc.IsInvoice && (!string.IsNullOrWhiteSpace(_biz.PaymentInstructions) || !string.IsNullOrWhiteSpace(_biz.BankDetails)))
                {
                    col.Item().Background("#F9FAFB").Border(0.6f).BorderColor(_line).Padding(10).Column(c =>
                    {
                        Label(c, "PAYMENT DETAILS");
                        if (!string.IsNullOrWhiteSpace(_biz.PaymentInstructions)) c.Item().Text(_biz.PaymentInstructions!);
                        if (!string.IsNullOrWhiteSpace(_biz.BankDetails)) c.Item().PaddingTop(2).Text(_biz.BankDetails!).FontColor(_muted);
                    });
                }
                if (!string.IsNullOrWhiteSpace(_doc.Notes))
                    col.Item().Column(c => { Label(c, "NOTES"); c.Item().Text(_doc.Notes!); });
                if (!string.IsNullOrWhiteSpace(_doc.Terms))
                    col.Item().Column(c => { Label(c, "TERMS & CONDITIONS"); c.Item().Text(_doc.Terms!).FontColor(_muted); });
                if (_doc.IsInvoice && !string.IsNullOrWhiteSpace(_doc.LateFeeNote))
                    col.Item().Text(_doc.LateFeeNote!).FontSize(8.5f).Italic().FontColor(_muted);
            });
        }

        private void Footer(IContainer container)
        {
            container.PaddingTop(10).BorderTop(0.6f).BorderColor(_line).PaddingTop(6).Row(row =>
            {
                row.RelativeItem().Text(t =>
                {
                    t.Span(_biz.Name).FontSize(8).FontColor(_muted);
                    if (!string.IsNullOrWhiteSpace(_biz.Email)) t.Span("  ·  " + _biz.Email).FontSize(8).FontColor(_muted);
                });
                row.AutoItem().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor(_muted));
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        }
    }

    // ---- color helpers ---------------------------------------------------------------------------------------

    internal static string NormalizeHex(string? hex, string fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 8) h = h[2..]; // drop alpha from #AARRGGBB
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)) return fallback;
        return "#" + h.ToUpperInvariant();
    }

    internal static string Blend(string hex, string with, double amount)
    {
        static (int r, int g, int b) Parse(string h)
        {
            h = h.TrimStart('#');
            return (Convert.ToInt32(h[..2], 16), Convert.ToInt32(h[2..4], 16), Convert.ToInt32(h[4..6], 16));
        }
        var a = Parse(hex);
        var b = Parse(with);
        int Mix(int x, int y) => (int)Math.Round(x + (y - x) * amount);
        return $"#{Mix(a.r, b.r):X2}{Mix(a.g, b.g):X2}{Mix(a.b, b.b):X2}";
    }
}
