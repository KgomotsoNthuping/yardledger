using System.Globalization;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using YardLedger.Domain.Ledger;

namespace YardLedger.Api.Statements;

public static class TenantStatementPdf
{
    private const int RowsPerPage = 32;
    private const double Left = 34;
    private const double Right = 561;
    private static readonly XBrush Ink = XBrushes.Black;
    private static readonly XBrush Muted = XBrushes.DarkSlateGray;

    static TenantStatementPdf() => GlobalFontSettings.FontResolver = new StatementFontResolver();

    public static byte[] Render(TenantStatement statement, CancellationToken cancellationToken = default)
    {
        using var document = new PdfDocument();
        document.Info.Title = "YardLedger tenant statement";
        var regular = new XFont(StatementFontResolver.Family, 9, XFontStyleEx.Regular);
        var bold = new XFont(StatementFontResolver.Family, 9, XFontStyleEx.Bold);
        var heading = new XFont(StatementFontResolver.Family, 17, XFontStyleEx.Bold);
        var pages = Math.Max(1, (statement.Lines.Count + RowsPerPage - 1) / RowsPerPage);
        for (var index = 0; index < pages; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = document.AddPage();
            page.Size = PageSize.A4;
            using var graphics = XGraphics.FromPdfPage(page);
            Text(graphics, "YardLedger | Tenant statement", heading, Ink, Left, 38, Right - Left);
            Text(graphics, $"Tenant: {statement.TenantId:D}", regular, Muted, Left, 66, Right - Left);
            Text(graphics, $"Period: {Date(statement.From)} to {Date(statement.To)} (inclusive)", regular, Muted, Left, 82, Right - Left);
            Text(graphics, "Opening balance", bold, Ink, Left, 108, 200);
            Amount(graphics, statement.OpeningBalanceCents, bold, 430, 108, Right - 430);
            Text(graphics, "Closing balance", bold, Ink, Left, 125, 200);
            Amount(graphics, statement.ClosingBalanceCents, bold, 430, 125, Right - 430);
            Text(graphics, "All amounts in ZAR. A negative balance represents credit.", regular, Muted, Left, 145, Right - Left);
            graphics.DrawRectangle(XBrushes.LightGray, Left, 169, Right - Left, 20);
            Text(graphics, "Date", bold, Ink, Left + 3, 171, 65);
            Text(graphics, "Source", bold, Ink, 104, 171, 66);
            Text(graphics, "Debit", bold, Ink, 170, 171, 130, true);
            Text(graphics, "Credit", bold, Ink, 300, 171, 130, true);
            Text(graphics, "Balance", bold, Ink, 430, 171, 128, true);
            var start = index * RowsPerPage;
            var end = Math.Min(start + RowsPerPage, statement.Lines.Count);
            if (start == end)
                Text(graphics, "No movements in this period.", regular, Muted, Left + 3, 194, Right - Left - 6);
            for (var i = start; i < end; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var line = statement.Lines[i];
                var y = 192 + (i - start) * 18;
                Text(graphics, Date(line.Date), regular, Ink, Left + 3, y, 65);
                Text(graphics, line.SourceType, regular, Ink, 104, y, 66);
                Amount(graphics, line.DebitCents, regular, 170, y, 130);
                Amount(graphics, line.CreditCents, regular, 300, y, 130);
                Amount(graphics, line.BalanceCents, regular, 430, y, 128);
                graphics.DrawLine(XPens.LightGray, Left, y + 17, Right, y + 17);
            }
            Text(graphics, $"Page {index + 1} of {pages}", regular, Muted, Left, 790, Right - Left, true);
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Amount(XGraphics graphics, long cents, XFont font, double x, double y, double width) =>
        Text(graphics, ((decimal)cents / 100m).ToString("F2", CultureInfo.InvariantCulture), font, Ink, x, y, width, true);

    private static void Text(XGraphics graphics, string value, XFont font, XBrush brush,
        double x, double y, double width, bool right = false) =>
        graphics.DrawString(value, font, brush, new XRect(x, y, width, 16),
            right ? XStringFormats.CenterRight : XStringFormats.CenterLeft);
}
