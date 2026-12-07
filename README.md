# Helabill

**Professional offline-first invoicing, estimating and client management for Windows.**
*Create beautiful invoices. Get paid faster. Stay in control.*

Helabill is a native Windows desktop app for freelancers and small businesses. Your data lives in a
single SQLite file on your PC. There is no account, no subscription and no internet requirement
(email sending is optional and uses your own SMTP server).

---

## Features (v1.0 MVP)

| Area | What you get |
| --- | --- |
| **Dashboard** | Collected this month (with change vs last month), outstanding, overdue and year-to-date KPIs with count-up animation; 6-month invoiced vs collected cash-flow chart; top clients; overdue list with one-click reminders; recent activity; quick actions. |
| **Invoices** | Line items with quantity, unit, rate, per-line tax and descriptions; product picker; document discount (percent or fixed); multi-currency; payment terms and due-date presets; notes and terms; file attachments; four PDF templates (Modern, Classic, Minimal, Bold) with brand colour and logo; live preview; print, save as PDF, email; duplicate; statuses Draft → Sent → Viewed → Partial → Paid / Overdue / Void with automatic overdue detection; locked once paid. |
| **Payments** | Record full or partial payments (method, reference, date) from the dashboard, the list, the client or the invoice; delete a payment to reopen an invoice. |
| **Estimates** | Validity date ("valid for N days"), Accept / Decline, one-click conversion to invoice, revision history (a snapshot every time a sent estimate changes). |
| **Clients** | Contact details, billing address, tags, default currency, private notes; balance, billed and paid totals; activity, invoices, estimates and payments per client; client statement (export to PDF); CSV import and export. |
| **Products & services** | Reusable items with price, unit, category and default tax; active / archived. |
| **Reports** | Revenue by month, outstanding and aging, client statement, tax summary, revenue by client, by product, and payments, with period presets, a chart and an export to PDF or CSV (opens in Excel). |
| **Settings** | Several business profiles with a switcher in the sidebar; logo and brand colour; bank and payment details; default currency, terms, notes and template; tax rates; invoice and estimate numbering with live preview; email (SMTP) and message templates; Light / Dark / Match Windows theme with accent colour; backup and restore. |
| **Safety** | Data stored only on this PC; automatic daily backup (last 14 kept) plus manual backups; restore keeps a safety copy first; Undo on delete and archive; confirmation for destructive actions; unsaved-changes prompts. |

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+N` / `Ctrl+Shift+N` | New invoice / new estimate |
| `Ctrl+K` | Search clients, invoices and estimates |
| `Ctrl+S` | Save (editor, settings) |
| `Ctrl+P` | Print (editor) |
| `Ctrl+D` | Save as PDF (editor) |
| `Ctrl+Enter` | Add a line item (editor) |
| `Enter` / `Delete` | Open / delete the selected row in a list |
| `Esc` | Close a dialog or popup |

---

## Tech stack

- **.NET 8**, **WPF** (`net8.0-windows`, runs on Windows 10 and 11)
- **CommunityToolkit.Mvvm** for MVVM (observable properties, relay commands)
- **Microsoft.Data.Sqlite** with hand-written SQL and versioned migrations
- **QuestPDF** for invoice, estimate, statement and report PDFs
- **Microsoft.Extensions.DependencyInjection**

## Solution layout

```
Helabill.sln
├─ src/
│  ├─ Helabill.Core/          UI-free domain layer (net8.0)
│  │  ├─ Models/              Entities, enums, currencies
│  │  ├─ Data/                SQLite database, migrations, repositories
│  │  ├─ Services/            Document workflow, calculator, status rules, dashboard,
│  │  │                       reports, backups, CSV, email, sample data
│  │  └─ Pdf/                 QuestPDF document and report renderers
│  └─ Helabill.App/           WPF application (net8.0-windows)
│     ├─ Themes/              Light/dark design tokens and control styles (Fluent-inspired)
│     ├─ Controls/            Status pill, count-up number, empty state, motion helpers…
│     ├─ ViewModels/          One view model per page, plus dialogs
│     ├─ Views/               XAML pages and dialogs (bound through DataTemplates)
│     └─ Services/            Navigation, dialogs, toasts, theme, PDF/print/email actions
└─ tests/
   └─ Helabill.Core.Tests/    xUnit tests for calculations, workflow, numbering, reports, backups
```

The Core project has no WPF dependency, so the business rules (totals, tax, discounts, status
transitions, overdue detection, numbering, reports) are fully unit-tested on any OS.

## Build and run

Requirements: Windows 10/11 and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
dotnet run --project src/Helabill.App
```

Run the tests (this also works on Linux and macOS):

```bash
dotnet test tests/Helabill.Core.Tests
```

Publish a self-contained build that does not need .NET installed:

```bash
dotnet publish src/Helabill.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

On first launch the dashboard offers **Load sample data**, which adds demo clients, products, invoices
and estimates so you can explore every screen.

## Where your data lives

| What | Location |
| --- | --- |
| Database | `%LOCALAPPDATA%\Helabill\helabill.db` |
| Backups | `%LOCALAPPDATA%\Helabill\Backups\` |
| Error log | `%LOCALAPPDATA%\Helabill\error.log` |

Set the `HELABILL_DATA` environment variable to use a different folder (for example a synced drive).
The SMTP password is encrypted with Windows DPAPI for the current user.

## Roadmap

**v1.1**
- Recurring invoices (schedule, auto-create drafts or send)
- Time tracking with billable hours added to invoices
- Better reports (profitability, comparisons, true Excel `.xlsx` export)
- Advanced filtering and saved views
- More email templates and reminder schedules

**Later**
- Expenses and receipts
- Online payment links
- Client portal and cloud sync (optional, opt-in)
- Localisation and more invoice templates

## Licensing note

PDF generation uses [QuestPDF](https://www.questpdf.com/) under its **Community licence**, which is free
for individuals and for companies with annual gross revenue under USD 1M. Larger organisations that ship
Helabill commercially need a QuestPDF Professional or Enterprise licence.
