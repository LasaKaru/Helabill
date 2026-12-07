using System.Globalization;
using System.Text;
using Helabill.Core.Data;
using Helabill.Core.Models;

namespace Helabill.Core.Services;

public enum ReportKind
{
    RevenueByMonth,
    Outstanding,
    ClientStatement,
    TaxSummary,
    RevenueByClient,
    RevenueByItem,
    Payments,
}

public sealed record ReportColumn(string Header, bool Numeric = false);

public sealed class ReportResult
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public IReadOnlyList<ReportColumn> Columns { get; init; } = Array.Empty<ReportColumn>();
    public List<string[]> Rows { get; } = new();
    public string[]? Totals { get; set; }
    /// <summary>Optional chart series: label → value.</summary>
    public List<(string Label, decimal Value)> Chart { get; } = new();

    public string ToCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", Columns.Select(c => Csv.Escape(c.Header))));
        foreach (var row in Rows) sb.AppendLine(string.Join(",", row.Select(Csv.Escape)));
        if (Totals is not null) sb.AppendLine(string.Join(",", Totals.Select(Csv.Escape)));
        return sb.ToString();
    }
}

public sealed class ReportService
{
    private readonly DocumentRepository _documents;
    private readonly ClientRepository _clients;

    public ReportService(DocumentRepository documents, ClientRepository clients)
    {
        _documents = documents;
        _clients = clients;
    }

    private static string D(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    private static bool Issued(Document d) => d.Status is not (DocumentStatus.Draft or DocumentStatus.Void);

    public ReportResult RevenueByMonth(BusinessProfile biz, DateOnly from, DateOnly to)
    {
        var cur = biz.DefaultCurrency;
        string M(decimal v) => Currencies.FormatMoney(v, cur);
        var invoices = _documents.GetList(biz.Id, DocumentKind.Invoice).Where(d => Issued(d) && d.Currency == cur).ToList();
        var payments = _documents.GetAllPayments(biz.Id).Where(p => p.Currency == cur).ToList();

        var result = new ReportResult
        {
            Title = "Revenue by month",
            Subtitle = $"{D(from)} – {D(to)} · {cur}",
            Columns = new[] { new ReportColumn("Month"), new ReportColumn("Invoices", true), new ReportColumn("Invoiced", true),
                new ReportColumn("Tax", true), new ReportColumn("Collected", true) },
        };

        decimal tInv = 0, tTax = 0, tCol = 0; int tCount = 0;
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
        {
            var end = m.AddMonths(1);
            var inMonth = invoices.Where(d => d.IssueDate >= m && d.IssueDate < end && d.IssueDate >= from && d.IssueDate <= to).ToList();
            var collected = payments.Where(p => p.Payment.Date >= m && p.Payment.Date < end && p.Payment.Date >= from && p.Payment.Date <= to)
                .Sum(p => p.Payment.Amount);
            var invoiced = inMonth.Sum(d => d.Total);
            var tax = inMonth.Sum(d => d.TaxTotal);
            result.Rows.Add(new[] { m.ToString("MMM yyyy", CultureInfo.InvariantCulture), inMonth.Count.ToString(CultureInfo.InvariantCulture), M(invoiced), M(tax), M(collected) });
            result.Chart.Add((m.ToString("MMM", CultureInfo.InvariantCulture), collected));
            tInv += invoiced; tTax += tax; tCol += collected; tCount += inMonth.Count;
        }
        result.Totals = new[] { "Total", tCount.ToString(CultureInfo.InvariantCulture), M(tInv), M(tTax), M(tCol) };
        return result;
    }

    public ReportResult Outstanding(BusinessProfile biz, DateOnly today)
    {
        var docs = _documents.GetList(biz.Id, DocumentKind.Invoice).Where(StatusRules.IsOpenInvoice).OrderBy(d => d.DueDate).ToList();
        var result = new ReportResult
        {
            Title = "Outstanding invoices",
            Subtitle = $"As of {D(today)}",
            Columns = new[] { new ReportColumn("Invoice"), new ReportColumn("Client"), new ReportColumn("Issued"), new ReportColumn("Due"),
                new ReportColumn("Days overdue", true), new ReportColumn("Status"), new ReportColumn("Total", true), new ReportColumn("Balance", true) },
        };
        foreach (var d in docs)
        {
            result.Rows.Add(new[]
            {
                d.Number, d.ClientName ?? "—", D(d.IssueDate), d.DueDate is { } due ? D(due) : "—",
                StatusRules.DaysOverdue(d, today).ToString(CultureInfo.InvariantCulture), d.Status.ToDisplay(),
                Currencies.FormatMoney(d.Total, d.Currency), Currencies.FormatMoney(d.BalanceDue, d.Currency),
            });
        }

        // Aging buckets in the default currency
        var cur = biz.DefaultCurrency;
        var same = docs.Where(d => d.Currency == cur).ToList();
        decimal Bucket(int min, int max) => same.Where(d => { var o = StatusRules.DaysOverdue(d, today); return o >= min && o <= max; }).Sum(d => d.BalanceDue);
        result.Chart.Add(("Current", Bucket(0, 0)));
        result.Chart.Add(("1–30", Bucket(1, 30)));
        result.Chart.Add(("31–60", Bucket(31, 60)));
        result.Chart.Add(("61–90", Bucket(61, 90)));
        result.Chart.Add(("90+", Bucket(91, int.MaxValue)));
        result.Totals = new[] { "Total", $"{docs.Count} invoices", "", "", "", "", "", Currencies.FormatMoney(same.Sum(d => d.BalanceDue), cur) };
        return result;
    }

    public ReportResult ClientStatement(BusinessProfile biz, long clientId, DateOnly from, DateOnly to)
    {
        var client = _clients.Get(clientId);
        var invoices = _documents.GetList(biz.Id, DocumentKind.Invoice, clientId).Where(Issued).ToList();
        var currency = client?.Currency ?? invoices.FirstOrDefault()?.Currency ?? biz.DefaultCurrency;
        invoices = invoices.Where(d => d.Currency == currency).ToList();
        var payments = _documents.GetAllPayments(biz.Id).Where(p => p.ClientId == clientId && p.Currency == currency).ToList();
        string M(decimal v) => Currencies.FormatMoney(v, currency);

        var opening = invoices.Where(d => d.IssueDate < from).Sum(d => d.Total) - payments.Where(p => p.Payment.Date < from).Sum(p => p.Payment.Amount);

        var entries = invoices.Where(d => d.IssueDate >= from && d.IssueDate <= to)
            .Select(d => (Date: d.IssueDate, Type: "Invoice", Ref: d.Number, Debit: d.Total, Credit: 0m))
            .Concat(payments.Where(p => p.Payment.Date >= from && p.Payment.Date <= to)
                .Select(p => (Date: p.Payment.Date, Type: "Payment", Ref: $"{p.Number} · {p.Payment.Method.ToDisplay()}", Debit: 0m, Credit: p.Payment.Amount)))
            .OrderBy(e => e.Date).ThenBy(e => e.Type == "Payment" ? 1 : 0)
            .ToList();

        var result = new ReportResult
        {
            Title = $"Statement — {client?.DisplayName ?? "Client"}",
            Subtitle = $"{D(from)} – {D(to)} · {currency}",
            Columns = new[] { new ReportColumn("Date"), new ReportColumn("Type"), new ReportColumn("Reference"),
                new ReportColumn("Charges", true), new ReportColumn("Payments", true), new ReportColumn("Balance", true) },
        };
        var balance = opening;
        result.Rows.Add(new[] { D(from), "Opening balance", "", "", "", M(balance) });
        foreach (var e in entries)
        {
            balance += e.Debit - e.Credit;
            result.Rows.Add(new[] { D(e.Date), e.Type, e.Ref, e.Debit == 0 ? "" : M(e.Debit), e.Credit == 0 ? "" : M(e.Credit), M(balance) });
        }
        result.Totals = new[] { D(to), "Closing balance", "", M(entries.Sum(e => e.Debit)), M(entries.Sum(e => e.Credit)), M(balance) };
        return result;
    }

    public ReportResult TaxSummary(BusinessProfile biz, DateOnly from, DateOnly to)
    {
        var cur = biz.DefaultCurrency;
        var invoices = _documents.GetList(biz.Id, DocumentKind.Invoice)
            .Where(d => Issued(d) && d.Currency == cur && d.IssueDate >= from && d.IssueDate <= to)
            .Select(d => _documents.Get(d.Id)!)
            .ToList();

        var rows = invoices.SelectMany(d => DocumentCalculator.Calculate(d).Taxes)
            .GroupBy(t => (t.Name, t.Rate))
            .Select(g => (g.Key.Name, g.Key.Rate, Taxable: g.Sum(x => x.TaxableAmount), Tax: g.Sum(x => x.TaxAmount)))
            .OrderBy(x => x.Name).ToList();

        var result = new ReportResult
        {
            Title = "Tax summary",
            Subtitle = $"Invoices issued {D(from)} – {D(to)} · {cur}",
            Columns = new[] { new ReportColumn("Tax"), new ReportColumn("Rate", true), new ReportColumn("Taxable amount", true), new ReportColumn("Tax collected", true) },
        };
        foreach (var r in rows)
        {
            result.Rows.Add(new[] { r.Name, $"{r.Rate:0.##}%", Currencies.FormatMoney(r.Taxable, cur), Currencies.FormatMoney(r.Tax, cur) });
            result.Chart.Add(($"{r.Name} {r.Rate:0.##}%", r.Tax));
        }
        result.Totals = new[] { "Total", "", Currencies.FormatMoney(rows.Sum(r => r.Taxable), cur), Currencies.FormatMoney(rows.Sum(r => r.Tax), cur) };
        return result;
    }

    public ReportResult RevenueByClient(BusinessProfile biz, DateOnly from, DateOnly to)
    {
        var cur = biz.DefaultCurrency;
        var invoices = _documents.GetList(biz.Id, DocumentKind.Invoice)
            .Where(d => Issued(d) && d.Currency == cur && d.IssueDate >= from && d.IssueDate <= to).ToList();
        var groups = invoices.GroupBy(d => d.ClientName ?? "No client")
            .Select(g => (Name: g.Key, Count: g.Count(), Invoiced: g.Sum(d => d.Total), Paid: g.Sum(d => d.AmountPaid), Due: g.Sum(d => d.BalanceDue)))
            .OrderByDescending(g => g.Invoiced).ToList();
        var total = groups.Sum(g => g.Invoiced);

        var result = new ReportResult
        {
            Title = "Revenue by client",
            Subtitle = $"{D(from)} – {D(to)} · {cur}",
            Columns = new[] { new ReportColumn("Client"), new ReportColumn("Invoices", true), new ReportColumn("Invoiced", true),
                new ReportColumn("Collected", true), new ReportColumn("Outstanding", true), new ReportColumn("Share", true) },
        };
        foreach (var g in groups)
        {
            result.Rows.Add(new[] { g.Name, g.Count.ToString(CultureInfo.InvariantCulture), Currencies.FormatMoney(g.Invoiced, cur),
                Currencies.FormatMoney(g.Paid, cur), Currencies.FormatMoney(g.Due, cur), total == 0 ? "0%" : $"{g.Invoiced / total * 100:0.#}%" });
            result.Chart.Add((g.Name, g.Invoiced));
        }
        result.Totals = new[] { "Total", groups.Sum(g => g.Count).ToString(CultureInfo.InvariantCulture), Currencies.FormatMoney(total, cur),
            Currencies.FormatMoney(groups.Sum(g => g.Paid), cur), Currencies.FormatMoney(groups.Sum(g => g.Due), cur), "100%" };
        return result;
    }

    public ReportResult RevenueByItem(BusinessProfile biz, DateOnly from, DateOnly to)
    {
        var cur = biz.DefaultCurrency;
        var invoices = _documents.GetList(biz.Id, DocumentKind.Invoice)
            .Where(d => Issued(d) && d.Currency == cur && d.IssueDate >= from && d.IssueDate <= to)
            .Select(d => _documents.Get(d.Id)!).ToList();
        var groups = invoices.SelectMany(d => d.Lines.Select(l => (Line: l, Doc: d)))
            .GroupBy(x => x.Line.Description.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key.Length == 0 ? "(no description)" : g.Key,
                Qty: g.Sum(x => x.Line.Quantity),
                Revenue: g.Sum(x => DocumentCalculator.CalculateLine(x.Line, x.Doc.TaxInclusive, cur).Net),
                Invoices: g.Select(x => x.Doc.Id).Distinct().Count()))
            .OrderByDescending(g => g.Revenue).ToList();

        var result = new ReportResult
        {
            Title = "Revenue by product / service",
            Subtitle = $"{D(from)} – {D(to)} · {cur} · before document discounts and tax",
            Columns = new[] { new ReportColumn("Item"), new ReportColumn("Quantity", true), new ReportColumn("Invoices", true), new ReportColumn("Revenue", true) },
        };
        foreach (var g in groups)
        {
            result.Rows.Add(new[] { g.Name, g.Qty.ToString("0.##", CultureInfo.InvariantCulture), g.Invoices.ToString(CultureInfo.InvariantCulture), Currencies.FormatMoney(g.Revenue, cur) });
            result.Chart.Add((g.Name, g.Revenue));
        }
        result.Totals = new[] { "Total", "", "", Currencies.FormatMoney(groups.Sum(g => g.Revenue), cur) };
        return result;
    }

    public ReportResult Payments(BusinessProfile biz, DateOnly from, DateOnly to)
    {
        var payments = _documents.GetAllPayments(biz.Id).Where(p => p.Payment.Date >= from && p.Payment.Date <= to).ToList();
        var result = new ReportResult
        {
            Title = "Payments received",
            Subtitle = $"{D(from)} – {D(to)}",
            Columns = new[] { new ReportColumn("Date"), new ReportColumn("Invoice"), new ReportColumn("Client"), new ReportColumn("Method"),
                new ReportColumn("Reference"), new ReportColumn("Amount", true) },
        };
        foreach (var p in payments)
            result.Rows.Add(new[] { D(p.Payment.Date), p.Number, p.ClientName ?? "—", p.Payment.Method.ToDisplay(), p.Payment.Reference ?? "",
                Currencies.FormatMoney(p.Payment.Amount, p.Currency) });
        var cur = biz.DefaultCurrency;
        result.Totals = new[] { "Total", $"{payments.Count} payments", "", "", "",
            Currencies.FormatMoney(payments.Where(p => p.Currency == cur).Sum(p => p.Payment.Amount), cur) };
        return result;
    }
}
