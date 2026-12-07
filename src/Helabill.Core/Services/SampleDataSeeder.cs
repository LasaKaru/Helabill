using Helabill.Core.Data;
using Helabill.Core.Models;

namespace Helabill.Core.Services;

/// <summary>Creates realistic demo data so a new user can explore every screen.</summary>
public sealed class SampleDataSeeder
{
    private readonly ClientRepository _clients;
    private readonly ProductRepository _products;
    private readonly TaxRateRepository _taxRates;
    private readonly DocumentService _documents;

    public SampleDataSeeder(ClientRepository clients, ProductRepository products, TaxRateRepository taxRates, DocumentService documents)
    {
        _clients = clients;
        _products = products;
        _taxRates = taxRates;
        _documents = documents;
    }

    public void Seed(BusinessProfile biz)
    {
        var today = _documents.Today;
        var vat = _taxRates.GetAll(biz.Id).FirstOrDefault(t => t.Name == "VAT");

        var clients = new[]
        {
            new Client { Name = "Nimal Perera", Company = "Lanka Spice Exports", Email = "nimal@lankaspice.example", Phone = "+94 77 123 4567", Address = "45 Galle Road\nColombo 03", Tags = "Export, Priority" },
            new Client { Name = "Sarah Mitchell", Company = "Brightline Studio", Email = "sarah@brightline.example", Phone = "+44 20 7946 0958", Address = "12 Shoreditch High St\nLondon E1 6JE", Tags = "Design", Currency = "GBP" },
            new Client { Name = "Kasun Fernando", Company = "Ceylon Tea Co.", Email = "kasun@ceylontea.example", Phone = "+94 71 555 0101", Address = "8 Temple Road\nKandy", Tags = "Retail" },
            new Client { Name = "Dilini Jayasuriya", Email = "dilini.j@example.com", Phone = "+94 76 222 3344", Address = "22 Lake Drive\nNegombo", Tags = "Freelance" },
        };
        foreach (var c in clients) { c.BusinessId = biz.Id; _clients.Save(c); }

        var products = new[]
        {
            new Product { Name = "Website design", Description = "Responsive multi-page website design", UnitPrice = 185000, Unit = "project", Category = "Design" },
            new Product { Name = "Logo & brand kit", Description = "Logo, colour palette and typography guide", UnitPrice = 65000, Unit = "project", Category = "Design" },
            new Product { Name = "Consulting", Description = "Strategy and technical consulting", UnitPrice = 9500, Unit = "hour", Category = "Services" },
            new Product { Name = "Hosting (annual)", Description = "Managed hosting with SSL and backups", UnitPrice = 36000, Unit = "year", Category = "Hosting" },
            new Product { Name = "Content writing", Description = "SEO friendly copy per page", UnitPrice = 7500, Unit = "page", Category = "Content" },
        };
        foreach (var p in products) { p.BusinessId = biz.Id; p.TaxRateId = vat?.Id; _products.Save(p); }

        LineItem L(Product p, decimal qty, decimal discount = 0) => new()
        {
            ProductId = p.Id, Description = p.Name, Details = p.Description, Quantity = qty, Unit = p.Unit, UnitPrice = p.UnitPrice,
            DiscountPercent = discount, TaxName = vat?.Name, TaxRate = vat?.Rate ?? 0,
        };

        Document Make(DocumentKind kind, Client c, int daysAgo, params LineItem[] lines)
        {
            var d = _documents.CreateNew(biz, kind, c);
            d.IssueDate = today.AddDays(-daysAgo);
            d.DueDate = d.IssueDate.AddDays(kind == DocumentKind.Invoice ? biz.DefaultPaymentTermsDays : biz.DefaultEstimateValidityDays);
            d.Currency = biz.DefaultCurrency;
            d.Lines = lines.ToList();
            return _documents.Save(d);
        }

        // Paid invoices spread over the last months for the charts
        var history = new (Client c, int days, Product p, decimal q)[]
        {
            (clients[0], 160, products[0], 1), (clients[2], 130, products[1], 1), (clients[0], 100, products[2], 12),
            (clients[3], 75, products[4], 6), (clients[2], 50, products[3], 1), (clients[0], 20, products[2], 8),
        };
        foreach (var (c, days, p, q) in history)
        {
            var inv = Make(DocumentKind.Invoice, c, days, L(p, q));
            _documents.MarkSent(inv.Id);
            _documents.RecordPayment(new Payment { DocumentId = inv.Id, Amount = inv.Total, Date = inv.IssueDate.AddDays(9), Method = PaymentMethod.BankTransfer });
        }

        // Overdue
        var overdue = Make(DocumentKind.Invoice, clients[2], 40, L(products[0], 1, 10), L(products[4], 4));
        _documents.MarkSent(overdue.Id);

        // Partially paid
        var partial = Make(DocumentKind.Invoice, clients[0], 8, L(products[2], 20), L(products[3], 1));
        _documents.MarkSent(partial.Id);
        _documents.RecordPayment(new Payment { DocumentId = partial.Id, Amount = Math.Round(partial.Total / 2, 0), Date = today.AddDays(-2), Method = PaymentMethod.Cheque, Reference = "CHQ 004512" });

        // Sent, not due yet
        var sent = Make(DocumentKind.Invoice, clients[3], 3, L(products[4], 5), L(products[2], 3));
        _documents.MarkSent(sent.Id);

        // Draft
        Make(DocumentKind.Invoice, clients[0], 0, L(products[1], 1));

        // Estimates
        var est1 = Make(DocumentKind.Estimate, clients[0], 5, L(products[0], 1), L(products[3], 1), L(products[4], 8));
        _documents.MarkSent(est1.Id);
        var est2 = Make(DocumentKind.Estimate, clients[3], 12, L(products[1], 1));
        _documents.MarkAccepted(est2.Id);
        Make(DocumentKind.Estimate, clients[2], 1, L(products[2], 15));

        _documents.RefreshStatuses(biz.Id);
    }
}
