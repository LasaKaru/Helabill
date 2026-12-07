using Helabill.Core.Data;
using Helabill.Core.Models;

namespace Helabill.Core.Services;

public sealed record MonthValue(DateOnly Month, decimal Invoiced, decimal Collected)
{
    public string Label => Month.ToString("MMM", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record TopClient(long ClientId, string Name, decimal Revenue, int InvoiceCount);

public sealed record DashboardData(
    string Currency,
    decimal RevenueThisMonth,
    decimal RevenueLastMonth,
    decimal RevenueThisYear,
    decimal Outstanding,
    int OutstandingCount,
    decimal Overdue,
    int OverdueCount,
    decimal OpenEstimates,
    int OpenEstimateCount,
    IReadOnlyList<MonthValue> CashFlow,
    IReadOnlyList<TopClient> TopClients,
    IReadOnlyList<Document> OverdueInvoices,
    IReadOnlyList<Activity> RecentActivity)
{
    /// <summary>Change of this month versus last month, in percent (null when last month was zero).</summary>
    public decimal? MonthOverMonth => RevenueLastMonth == 0 ? null : Math.Round((RevenueThisMonth - RevenueLastMonth) / RevenueLastMonth * 100, 1);
}

/// <summary>
/// Computes dashboard figures. "Revenue" is cash collected (payments received) in the period, which is what
/// a freelancer cares about; "invoiced" is used for the cash-flow comparison bars.
/// Amounts in currencies other than the business default are excluded from headline totals (no FX conversion offline).
/// </summary>
public sealed class DashboardService
{
    private readonly DocumentRepository _documents;
    private readonly ActivityRepository _activity;

    public DashboardService(DocumentRepository documents, ActivityRepository activity)
    {
        _documents = documents;
        _activity = activity;
    }

    public DashboardData Load(BusinessProfile business, DateOnly today)
    {
        var currency = business.DefaultCurrency;
        var docs = _documents.GetList(business.Id);
        var invoices = docs.Where(d => d.IsInvoice && d.Currency == currency && d.Status is not (DocumentStatus.Draft or DocumentStatus.Void)).ToList();
        var payments = _documents.GetAllPayments(business.Id).Where(p => p.Currency == currency).ToList();

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var lastMonthStart = monthStart.AddMonths(-1);
        var yearStart = new DateOnly(today.Year, 1, 1);

        decimal Collected(DateOnly from, DateOnly toExclusive) =>
            payments.Where(p => p.Payment.Date >= from && p.Payment.Date < toExclusive).Sum(p => p.Payment.Amount);

        var open = invoices.Where(StatusRules.IsOpenInvoice).ToList();
        var overdue = open.Where(d => d.Status == DocumentStatus.Overdue).OrderBy(d => d.DueDate).ToList();

        var estimates = docs.Where(d => !d.IsInvoice && d.Currency == currency &&
                                        d.Status is DocumentStatus.Sent or DocumentStatus.Viewed or DocumentStatus.Accepted).ToList();

        var cashFlow = new List<MonthValue>();
        for (int i = 5; i >= 0; i--)
        {
            var start = monthStart.AddMonths(-i);
            var end = start.AddMonths(1);
            cashFlow.Add(new MonthValue(start,
                invoices.Where(d => d.IssueDate >= start && d.IssueDate < end).Sum(d => d.Total),
                Collected(start, end)));
        }

        var topClients = payments
            .Where(p => p.ClientId is not null && p.Payment.Date >= today.AddMonths(-12))
            .GroupBy(p => p.ClientId!.Value)
            .Select(g => new TopClient(g.Key, g.First().ClientName ?? "Unknown", g.Sum(x => x.Payment.Amount),
                g.Select(x => x.Number).Distinct().Count()))
            .OrderByDescending(t => t.Revenue)
            .Take(5)
            .ToList();

        return new DashboardData(
            currency,
            Collected(monthStart, monthStart.AddMonths(1)),
            Collected(lastMonthStart, monthStart),
            Collected(yearStart, yearStart.AddYears(1)),
            open.Sum(d => d.BalanceDue), open.Count,
            overdue.Sum(d => d.BalanceDue), overdue.Count,
            estimates.Sum(d => d.Total), estimates.Count,
            cashFlow,
            topClients,
            overdue.Take(6).ToList(),
            _activity.GetRecent(business.Id, 12));
    }
}
