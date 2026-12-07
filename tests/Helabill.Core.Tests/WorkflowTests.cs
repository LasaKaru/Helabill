using Helabill.Core.Data;
using Helabill.Core.Models;
using Helabill.Core.Pdf;
using Helabill.Core.Services;

namespace Helabill.Core.Tests;

public sealed class TestContext : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "helabill-tests-" + Guid.NewGuid().ToString("N"));
    public Database Db { get; }
    public BusinessRepository Businesses { get; }
    public ClientRepository Clients { get; }
    public ProductRepository Products { get; }
    public TaxRateRepository TaxRates { get; }
    public DocumentRepository Documents { get; }
    public ActivityRepository Activity { get; }
    public SettingsRepository Settings { get; }
    public DocumentService Service { get; }
    public BusinessService BusinessService { get; }
    public BusinessProfile Business { get; }
    public DateOnly Today { get; set; } = new(2026, 6, 15);

    public TestContext()
    {
        Directory.CreateDirectory(Folder);
        Db = new Database(Path.Combine(Folder, "test.db"));
        Db.Migrate();
        Businesses = new BusinessRepository(Db);
        Clients = new ClientRepository(Db);
        Products = new ProductRepository(Db);
        TaxRates = new TaxRateRepository(Db);
        Documents = new DocumentRepository(Db);
        Activity = new ActivityRepository(Db);
        Settings = new SettingsRepository(Db);
        Service = new DocumentService(Db, Documents, Businesses, Activity, () => Today);
        BusinessService = new BusinessService(Businesses, TaxRates, Settings);
        Business = BusinessService.GetOrCreateCurrent();
    }

    public Client AddClient(string name = "Acme")
    {
        var c = new Client { BusinessId = Business.Id, Name = name, Email = "a@example.com" };
        Clients.Save(c);
        return c;
    }

    public Document NewInvoice(Client? client = null, decimal price = 1000, decimal tax = 0)
    {
        var biz = Businesses.Get(Business.Id)!;
        var d = Service.CreateNew(biz, DocumentKind.Invoice, client);
        d.Lines.Add(new LineItem { Description = "Work", Quantity = 1, UnitPrice = price, TaxRate = tax, TaxName = tax == 0 ? null : "VAT" });
        return Service.Save(d);
    }

    public void Dispose()
    {
        Db.ReleaseConnections();
        try { Directory.Delete(Folder, true); } catch { /* best effort */ }
    }
}

public class WorkflowTests
{
    [Fact]
    public void First_run_creates_business_with_tax_rates()
    {
        using var ctx = new TestContext();
        Assert.Equal("My Business", ctx.Business.Name);
        Assert.Equal(2, ctx.TaxRates.GetAll(ctx.Business.Id).Count);
    }

    [Fact]
    public void Numbers_are_sequential_and_skip_taken_numbers()
    {
        using var ctx = new TestContext();
        var a = ctx.NewInvoice();
        var b = ctx.NewInvoice();
        Assert.Equal("INV-0001", a.Number);
        Assert.Equal("INV-0002", b.Number);

        // A manually numbered invoice takes INV-0003, so the next automatic one must skip it.
        var biz = ctx.Businesses.Get(ctx.Business.Id)!;
        var manual = ctx.Service.CreateNew(biz, DocumentKind.Invoice);
        manual.Number = "INV-0003";
        ctx.Service.Save(manual, autoNumber: false);
        Assert.Equal("INV-0004", ctx.NewInvoice().Number);
    }

    [Fact]
    public void Duplicate_manual_number_is_rejected()
    {
        using var ctx = new TestContext();
        var a = ctx.NewInvoice();
        var biz = ctx.Businesses.Get(ctx.Business.Id)!;
        var other = ctx.Service.CreateNew(biz, DocumentKind.Invoice);
        other.Number = a.Number;
        Assert.Throws<ValidationException>(() => ctx.Service.Save(other, autoNumber: false));
    }

    [Fact]
    public void Save_round_trips_lines_and_totals_exactly()
    {
        using var ctx = new TestContext();
        var biz = ctx.Businesses.Get(ctx.Business.Id)!;
        var d = ctx.Service.CreateNew(biz, DocumentKind.Invoice, ctx.AddClient());
        d.Lines.Add(new LineItem { Description = "A", Quantity = 1.5m, UnitPrice = 1234.56m, TaxRate = 18, TaxName = "VAT" });
        d.Lines.Add(new LineItem { Description = "B", Quantity = 3, UnitPrice = 0.1m });
        d.DiscountType = DiscountType.Fixed;
        d.DiscountValue = 50;
        ctx.Service.Save(d);

        var loaded = ctx.Documents.Get(d.Id)!;
        Assert.Equal(2, loaded.Lines.Count);
        Assert.Equal(1.5m, loaded.Lines[0].Quantity);
        Assert.Equal(1234.56m, loaded.Lines[0].UnitPrice);
        Assert.Equal(DocumentCalculator.Calculate(loaded).Total, loaded.Total);
        Assert.Equal("Acme", loaded.ClientName);
    }

    [Fact]
    public void Payments_move_invoice_through_partial_to_paid()
    {
        using var ctx = new TestContext();
        var inv = ctx.NewInvoice(ctx.AddClient(), 1000);
        ctx.Service.MarkSent(inv.Id);

        var afterFirst = ctx.Service.RecordPayment(new Payment { DocumentId = inv.Id, Amount = 400, Date = ctx.Today });
        Assert.Equal(DocumentStatus.Partial, afterFirst.Status);
        Assert.Equal(600m, afterFirst.BalanceDue);

        var paid = ctx.Service.RecordPayment(new Payment { DocumentId = inv.Id, Amount = 600, Date = ctx.Today });
        Assert.Equal(DocumentStatus.Paid, paid.Status);
        Assert.NotNull(paid.PaidAt);

        var reopened = ctx.Service.DeletePayment(inv.Id, paid.Payments[^1].Id);
        Assert.Equal(DocumentStatus.Partial, reopened.Status);
        Assert.Null(reopened.PaidAt);
    }

    [Fact]
    public void PaidAt_is_the_date_of_the_settling_payment_not_the_moment_it_was_entered()
    {
        using var ctx = new TestContext();
        var inv = ctx.NewInvoice(ctx.AddClient(), 1000);
        ctx.Service.MarkSent(inv.Id);

        var receivedOn = ctx.Today.AddDays(-20);
        ctx.Service.RecordPayment(new Payment { DocumentId = inv.Id, Amount = 300, Date = receivedOn.AddDays(-5) });
        var paid = ctx.Service.RecordPayment(new Payment { DocumentId = inv.Id, Amount = 700, Date = receivedOn });

        Assert.Equal(DocumentStatus.Paid, paid.Status);
        Assert.Equal(receivedOn, DateOnly.FromDateTime(paid.PaidAt!.Value.ToLocalTime()));
    }

    [Fact]
    public void Overdue_detection_and_recovery()
    {
        using var ctx = new TestContext();
        var inv = ctx.NewInvoice(ctx.AddClient());
        ctx.Service.MarkSent(inv.Id);
        ctx.Today = inv.DueDate!.Value.AddDays(3);

        Assert.Equal(1, ctx.Service.RefreshStatuses(ctx.Business.Id));
        Assert.Equal(DocumentStatus.Overdue, ctx.Documents.Get(inv.Id)!.Status);

        ctx.Service.MarkPaid(inv.Id);
        Assert.Equal(DocumentStatus.Paid, ctx.Documents.Get(inv.Id)!.Status);
        Assert.Equal(0, ctx.Service.RefreshStatuses(ctx.Business.Id));
    }

    [Fact]
    public void Draft_invoices_are_never_overdue()
    {
        using var ctx = new TestContext();
        var inv = ctx.NewInvoice();
        ctx.Today = ctx.Today.AddDays(100);
        ctx.Service.RefreshStatuses(ctx.Business.Id);
        Assert.Equal(DocumentStatus.Draft, ctx.Documents.Get(inv.Id)!.Status);
    }

    [Fact]
    public void Estimate_converts_to_invoice_once()
    {
        using var ctx = new TestContext();
        var biz = ctx.Businesses.Get(ctx.Business.Id)!;
        var est = ctx.Service.CreateNew(biz, DocumentKind.Estimate, ctx.AddClient());
        est.Lines.Add(new LineItem { Description = "Site", Quantity = 1, UnitPrice = 5000, TaxRate = 18, TaxName = "VAT" });
        ctx.Service.Save(est);
        ctx.Service.MarkAccepted(est.Id);

        var invoice = ctx.Service.ConvertToInvoice(est.Id, ctx.Businesses.Get(ctx.Business.Id)!);
        Assert.Equal(DocumentKind.Invoice, invoice.Kind);
        Assert.Equal(est.Total, invoice.Total);
        Assert.Equal(est.Id, invoice.ConvertedFromId);
        Assert.Equal(DocumentStatus.Draft, invoice.Status);
        Assert.Equal(est.Number, invoice.Reference);

        var convertedEstimate = ctx.Documents.Get(est.Id)!;
        Assert.Equal(DocumentStatus.Converted, convertedEstimate.Status);
        Assert.Equal(invoice.Id, convertedEstimate.ConvertedToId);
        Assert.Throws<ValidationException>(() => ctx.Service.ConvertToInvoice(est.Id, biz));
    }

    [Fact]
    public void Estimate_revisions_increment_only_on_content_change()
    {
        using var ctx = new TestContext();
        var biz = ctx.Businesses.Get(ctx.Business.Id)!;
        var est = ctx.Service.CreateNew(biz, DocumentKind.Estimate, ctx.AddClient());
        est.Lines.Add(new LineItem { Description = "Site", Quantity = 1, UnitPrice = 5000 });
        ctx.Service.Save(est);
        Assert.Single(ctx.Documents.GetRevisions(est.Id));

        var again = ctx.Documents.Get(est.Id)!;
        ctx.Service.Save(again); // no changes
        Assert.Single(ctx.Documents.GetRevisions(est.Id));
        Assert.Equal(1, ctx.Documents.Get(est.Id)!.Version);

        again = ctx.Documents.Get(est.Id)!;
        again.Lines[0].UnitPrice = 6000;
        ctx.Service.Save(again);
        var revisions = ctx.Documents.GetRevisions(est.Id);
        Assert.Equal(2, revisions.Count);
        Assert.Equal(2, ctx.Documents.Get(est.Id)!.Version);
        Assert.Equal(5000m, DocumentService.FromSnapshot(revisions[^1].SnapshotJson)!.Lines[0].UnitPrice);
    }

    [Fact]
    public void Duplicate_creates_new_draft_with_new_number()
    {
        using var ctx = new TestContext();
        var inv = ctx.NewInvoice(ctx.AddClient(), 750);
        ctx.Service.MarkSent(inv.Id);
        var copy = ctx.Service.Duplicate(inv.Id, ctx.Businesses.Get(ctx.Business.Id)!);
        Assert.NotEqual(inv.Id, copy.Id);
        Assert.NotEqual(inv.Number, copy.Number);
        Assert.Equal(DocumentStatus.Draft, copy.Status);
        Assert.Equal(inv.Total, copy.Total);
    }

    [Fact]
    public void Soft_delete_and_restore()
    {
        using var ctx = new TestContext();
        var inv = ctx.NewInvoice();
        ctx.Service.Delete(inv);
        Assert.Empty(ctx.Documents.GetList(ctx.Business.Id));
        ctx.Service.Restore(inv);
        Assert.Single(ctx.Documents.GetList(ctx.Business.Id));
    }

    [Fact]
    public void Client_balances_and_dashboard()
    {
        using var ctx = new TestContext();
        var client = ctx.AddClient();
        var a = ctx.NewInvoice(client, 1000);
        var b = ctx.NewInvoice(client, 500);
        ctx.Service.MarkSent(a.Id);
        ctx.Service.MarkSent(b.Id);
        ctx.Service.RecordPayment(new Payment { DocumentId = a.Id, Amount = 1000, Date = ctx.Today });

        var balances = ctx.Clients.GetBalances(ctx.Business.Id);
        Assert.Equal(500m, balances[client.Id].Outstanding);
        Assert.Equal(1500m, balances[client.Id].Billed);

        var dash = new DashboardService(ctx.Documents, ctx.Activity).Load(ctx.Businesses.Get(ctx.Business.Id)!, ctx.Today);
        Assert.Equal(1000m, dash.RevenueThisMonth);
        Assert.Equal(500m, dash.Outstanding);
        Assert.Equal(6, dash.CashFlow.Count);
        Assert.Single(dash.TopClients);
        Assert.NotEmpty(dash.RecentActivity);
    }

    [Fact]
    public void Sample_data_and_reports()
    {
        using var ctx = new TestContext();
        new SampleDataSeeder(ctx.Clients, ctx.Products, ctx.TaxRates, ctx.Service).Seed(ctx.Businesses.Get(ctx.Business.Id)!);
        var biz = ctx.Businesses.Get(ctx.Business.Id)!;
        var reports = new ReportService(ctx.Documents, ctx.Clients);
        var from = ctx.Today.AddMonths(-12);

        Assert.NotEmpty(reports.RevenueByMonth(biz, from, ctx.Today).Rows);
        Assert.NotEmpty(reports.Outstanding(biz, ctx.Today).Rows);
        Assert.NotEmpty(reports.TaxSummary(biz, from, ctx.Today).Rows);
        Assert.NotEmpty(reports.RevenueByClient(biz, from, ctx.Today).Rows);
        Assert.NotEmpty(reports.RevenueByItem(biz, from, ctx.Today).Rows);
        Assert.NotEmpty(reports.Payments(biz, from, ctx.Today).Rows);
        var client = ctx.Clients.GetAll(biz.Id).First();
        var statement = reports.ClientStatement(biz, client.Id, from, ctx.Today);
        Assert.True(statement.Rows.Count > 1);
        Assert.Contains("Opening balance", statement.ToCsv());
    }

    [Fact]
    public void Backup_and_restore_round_trip()
    {
        using var ctx = new TestContext();
        ctx.NewInvoice(ctx.AddClient());
        var backups = new BackupService(ctx.Db, Path.Combine(ctx.Folder, "backups"));
        var backup = backups.CreateBackup();
        Assert.True(BackupService.IsValidBackup(backup.Path, out _));

        ctx.NewInvoice();
        Assert.Equal(2, ctx.Documents.GetList(ctx.Business.Id).Count);

        backups.Restore(backup.Path);
        Assert.Single(ctx.Documents.GetList(ctx.Business.Id));
        Assert.Contains(backups.List(), b => b.FileName.Contains("before-restore"));

        Assert.NotNull(backups.RunAutomaticBackupIfDue());
        Assert.Null(backups.RunAutomaticBackupIfDue()); // once per day
    }

    [Fact]
    public void Invalid_backup_is_rejected()
    {
        using var ctx = new TestContext();
        var junk = Path.Combine(ctx.Folder, "junk.hbk");
        File.WriteAllText(junk, "not a database");
        Assert.False(BackupService.IsValidBackup(junk, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Csv_client_round_trip()
    {
        var clients = new[]
        {
            new Client { Name = "Nimal, Jr.", Company = "Spice \"Co\"", Email = "n@x.com", Address = "Line 1\nLine 2", Tags = "A, B" },
            new Client { Name = "=cmd", Email = "e@x.com" },
        };
        var csv = Csv.ExportClients(clients);
        var imported = Csv.ImportClients(csv, 1);
        Assert.Equal(2, imported.Count);
        Assert.Equal("Nimal, Jr.", imported[0].Name);
        Assert.Equal("Spice \"Co\"", imported[0].Company);
        Assert.Equal("Line 1\nLine 2", imported[0].Address);
        Assert.Equal("'=cmd", imported[1].Name); // formula neutralised on export
    }

    [Fact]
    public void Csv_import_accepts_semicolons_and_aliases()
    {
        var imported = Csv.ImportClients("Client Name;E-mail;Mobile\nKasun;k@x.com;0771234567\n", 1);
        Assert.Single(imported);
        Assert.Equal("Kasun", imported[0].Name);
        Assert.Equal("k@x.com", imported[0].Email);
        Assert.Equal("0771234567", imported[0].Phone);
    }

    [Fact]
    public void Email_template_placeholders()
    {
        var doc = new Document { Number = "INV-0042", Currency = "USD", DueDate = new DateOnly(2026, 7, 1) };
        doc.Lines.Add(new LineItem { Quantity = 2, UnitPrice = 50 });
        var text = EmailService.ApplyTemplate("{Number} for {ClientName}: {Total} due {DueDate} — {BusinessName}", doc,
            new BusinessProfile { Name = "Hela Studio" }, new Client { Name = "Sam" });
        Assert.Equal("INV-0042 for Sam: $100.00 due 01 Jul 2026 — Hela Studio", text);
    }

    [Theory]
    [InlineData(DocumentTemplate.Modern)]
    [InlineData(DocumentTemplate.Classic)]
    [InlineData(DocumentTemplate.Minimal)]
    [InlineData(DocumentTemplate.Bold)]
    public void Pdf_renders_for_every_template(DocumentTemplate template)
    {
        using var ctx = new TestContext();
        var inv = ctx.NewInvoice(ctx.AddClient(), 1234.5m, 18);
        ctx.Service.MarkSent(inv.Id);
        ctx.Service.RecordPayment(new Payment { DocumentId = inv.Id, Amount = 100, Date = ctx.Today });
        var doc = ctx.Documents.Get(inv.Id)!;
        doc.Template = template;
        for (int i = 0; i < 40; i++)
            doc.Lines.Add(new LineItem { Description = $"Line {i}", Details = "Details", Quantity = i + 1, UnitPrice = 10, DiscountPercent = i % 3 });

        var input = new PdfInput(doc, ctx.Businesses.Get(ctx.Business.Id)!, ctx.Clients.Get(doc.ClientId!.Value));
        var pdf = DocumentPdfRenderer.GeneratePdf(input);
        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));

        var pages = DocumentPdfRenderer.RenderImages(input, 40);
        Assert.True(pages.Count >= 2); // 41 lines spill onto a second page
    }
}
