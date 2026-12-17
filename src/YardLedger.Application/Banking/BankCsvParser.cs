using System.Globalization;
using System.Text;
using YardLedger.Domain.Exceptions;

namespace YardLedger.Application.Banking;

public sealed record BankCsvRow(string? TransactionId, DateOnly PostedDate, long AmountCents,
    string Reference, int RowNumber);

public static class BankCsvParser
{
    public const int MaximumRows = 1000;
    public static IReadOnlyList<BankCsvRow> Parse(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) throw Invalid();
        var fields = ReadFields(csv.TrimStart('\uFEFF'));
        if (fields.Count is < 2 or > MaximumRows + 1 ||
            !fields[0].SequenceEqual(["transactionId", "postedDate", "amountCents", "reference"]))
            throw Invalid();
        var rows = new List<BankCsvRow>(fields.Count - 1);
        for (var index = 1; index < fields.Count; index++)
        {
            var values = fields[index];
            if (values.Length != 4 || !DateOnly.TryParseExact(values[1].Trim(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                date == default || !long.TryParse(values[2].Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var cents) || cents <= 0)
                throw Invalid();
            var id = values[0].Trim();
            if (id.Length > 100 || id.StartsWith("MISSING:", StringComparison.OrdinalIgnoreCase) || (id.Length > 0 &&
                (!char.IsAsciiLetterOrDigit(id[0]) || id.Any(x =>
                    !char.IsAsciiLetterOrDigit(x) && x is not ('-' or '_' or '.' or ':')))))
                throw Invalid();
            var reference = CanonicalReference(values[3]);
            if (reference.Length > 256) throw Invalid();
            rows.Add(new(id.Length == 0 ? null : id, date, cents, reference, index));
        }
        return rows;
    }

    public static string CanonicalReference(string reference)
    {
        var value = string.Join(' ', reference.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        return value.StartsWith("EFT ", StringComparison.Ordinal) ? value[4..] : value;
    }

    private static List<string[]> ReadFields(string csv)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var field = new StringBuilder();
        var quoted = false; var closed = false;
        for (var index = 0; index < csv.Length; index++)
        {
            var current = csv[index];
            if (quoted)
            {
                if (current == '"')
                {
                    if (index + 1 < csv.Length && csv[index + 1] == '"') { field.Append('"'); index++; }
                    else { quoted = false; closed = true; }
                }
                else if (current == '\r' && index + 1 < csv.Length && csv[index + 1] == '\n')
                { field.Append('\n'); index++; }
                else if (char.IsControl(current) && current is not ('\n' or '\t')) throw Invalid();
                else field.Append(current);
            }
            else if (current == '"' && field.Length == 0 && !closed) quoted = true;
            else if (current == '"' || (closed && current is not (',' or '\r' or '\n'))) throw Invalid();
            else if (current == ',') { row.Add(field.ToString()); field.Clear(); closed = false; }
            else if (current is '\r' or '\n')
            {
                if (current == '\r' && (index + 1 >= csv.Length || csv[index + 1] != '\n')) throw Invalid();
                if (current == '\r') index++;
                row.Add(field.ToString()); rows.Add(row.ToArray());
                if (rows.Count > MaximumRows + 1) throw Invalid();
                row = []; field.Clear(); closed = false;
            }
            else if (char.IsControl(current)) throw Invalid();
            else field.Append(current);
            if (field.Length > 256 || row.Count > 4) throw Invalid();
        }
        if (quoted) throw Invalid();
        if (row.Count > 0 || field.Length > 0 || closed)
        {
            row.Add(field.ToString()); rows.Add(row.ToArray());
        }
        return rows;
    }

    private static DomainValidationException Invalid() => new("The bank CSV format or values are invalid.");
}
