using Helabill.Core.Models;
using Helabill.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Helabill.Core.Pdf;

/// <summary>Renders any <see cref="ReportResult"/> as a clean, paginated PDF table.</summary>
public static class ReportPdfRenderer
{
    public static byte[] Generate(ReportResult report, BusinessProfile business)
    {
        DocumentPdfRenderer.EnsureInitialized();
        var accent = DocumentPdfRenderer.NormalizeHex(business.BrandColor, "#4F46E5");
        const string muted = "#6B7280";
        const string line = "#E5E7EB";
        var wide = report.Columns.Count > 5;

        return QuestPDF.Fluent.Document.Create(container => container.Page(page =>
        {
            page.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor("#111827"));

            page.Header().PaddingBottom(14).Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(report.Title).FontSize(18).Bold();
                    c.Item().Text(report.Subtitle).FontColor(muted);
                });
                row.AutoItem().AlignRight().Column(c =>
                {
                    c.Item().AlignRight().Text(business.Name).SemiBold().FontColor(accent);
                    c.Item().AlignRight().Text($"Generated {DateTime.Now:dd MMM yyyy HH:mm}").FontSize(8).FontColor(muted);
                });
            });

            page.Content().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    for (int i = 0; i < report.Columns.Count; i++)
                    {
                        if (i == 0 || !report.Columns[i].Numeric) cols.RelativeColumn(i == 0 ? 2.2f : 1.6f);
                        else cols.RelativeColumn(1.3f);
                    }
                });

                table.Header(h =>
                {
                    foreach (var col in report.Columns)
                    {
                        var cell = h.Cell().BorderBottom(1).BorderColor("#111827").PaddingVertical(6).PaddingHorizontal(4);
                        (col.Numeric ? cell.AlignRight() : cell).Text(col.Header.ToUpperInvariant()).FontSize(7.5f).SemiBold().FontColor(muted);
                    }
                });

                foreach (var row in report.Rows)
                {
                    for (int i = 0; i < report.Columns.Count; i++)
                    {
                        var cell = table.Cell().BorderBottom(0.5f).BorderColor(line).PaddingVertical(5).PaddingHorizontal(4);
                        var text = i < row.Length ? row[i] : "";
                        (report.Columns[i].Numeric ? cell.AlignRight() : cell).Text(text);
                    }
                }

                if (report.Totals is { } totals)
                {
                    for (int i = 0; i < report.Columns.Count; i++)
                    {
                        var cell = table.Cell().BorderTop(1).BorderColor("#111827").PaddingVertical(6).PaddingHorizontal(4);
                        var text = i < totals.Length ? totals[i] : "";
                        (report.Columns[i].Numeric ? cell.AlignRight() : cell).Text(text).Bold();
                    }
                }
            });

            page.Footer().AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(muted));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        })).GeneratePdf();
    }
}
