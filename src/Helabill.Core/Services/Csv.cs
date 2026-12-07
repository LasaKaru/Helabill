using System.Text;
using Helabill.Core.Models;

namespace Helabill.Core.Services;

/// <summary>RFC 4180 CSV helpers plus client import/export.</summary>
public static class Csv
{
    public static string Escape(string? value)
    {
        value ??= "";
        // Neutralise spreadsheet formula injection.
        if (value.Length > 0 && "=+-@".Contains(value[0]) && !decimal.TryParse(value, out _))
            value = "'" + value;
        return value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;

        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(ch);
                continue;
            }

            switch (ch)
            {
                case '"' when field.Length == 0:
                    quoted = true;
                    break;
                case ',' or ';' when IsSeparator(ch, text):
                    row.Add(field.ToString()); field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(field.ToString()); field.Clear();
                    if (row.Any(f => f.Length > 0)) rows.Add(row.ToArray());
                    row.Clear();
                    break;
                default:
                    field.Append(ch);
                    break;
            }
        }
        row.Add(field.ToString());
        if (row.Any(f => f.Length > 0)) rows.Add(row.ToArray());
        return rows;
    }

    // Excel in many locales writes ';' separated files; detect from the header line.
    private static bool IsSeparator(char ch, string text)
    {
        var firstLineEnd = text.IndexOf('\n');
        var header = firstLineEnd < 0 ? text : text[..firstLineEnd];
        var sep = header.Count(c => c == ';') > header.Count(c => c == ',') ? ';' : ',';
        return ch == sep;
    }

    private static readonly string[] ClientHeaders = { "Name", "Company", "Email", "Phone", "Address", "Tax ID", "Tags", "Currency", "Notes" };

    public static string ExportClients(IEnumerable<Client> clients)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", ClientHeaders));
        foreach (var c in clients)
            sb.AppendLine(string.Join(",", new[] { c.Name, c.Company, c.Email, c.Phone, c.Address, c.TaxId, c.Tags, c.Currency, c.Notes }.Select(Escape)));
        return sb.ToString();
    }

    /// <summary>Imports clients using header names (case-insensitive, common aliases accepted).</summary>
    public static List<Client> ImportClients(string text, long businessId)
    {
        var rows = Parse(text.TrimStart('﻿'));
        if (rows.Count == 0) return new();
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();

        int Col(params string[] names) => Array.FindIndex(header, h => names.Contains(h));
        var name = Col("name", "client", "client name", "contact", "contact name", "full name");
        var company = Col("company", "company name", "organization", "organisation", "business");
        var email = Col("email", "e-mail", "email address");
        var phone = Col("phone", "telephone", "mobile", "phone number");
        var address = Col("address", "billing address");
        var tax = Col("tax id", "taxid", "vat", "vat number", "tax number", "tin");
        var tags = Col("tags", "tag", "labels");
        var currency = Col("currency");
        var notes = Col("notes", "note", "comments");

        if (name < 0 && company < 0)
            throw new ValidationException("The CSV needs a 'Name' or 'Company' column.");

        string? Get(string[] row, int i) => i >= 0 && i < row.Length && !string.IsNullOrWhiteSpace(row[i]) ? row[i].Trim() : null;

        var result = new List<Client>();
        foreach (var row in rows.Skip(1))
        {
            var n = Get(row, name) ?? Get(row, company);
            if (n is null) continue;
            result.Add(new Client
            {
                BusinessId = businessId,
                Name = n,
                Company = Get(row, company) is { } co && co != n ? co : null,
                Email = Get(row, email),
                Phone = Get(row, phone),
                Address = Get(row, address)?.Replace("\\n", "\n"),
                TaxId = Get(row, tax),
                Tags = Get(row, tags),
                Currency = Get(row, currency)?.ToUpperInvariant(),
                Notes = Get(row, notes),
            });
        }
        return result;
    }
}
