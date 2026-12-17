using System.Text;
using PdfSharp.Pdf.IO;
using Xunit;
using YardLedger.Api.Statements;
using YardLedger.Domain.Ledger;

namespace YardLedger.IntegrationTests;

public sealed class TenantStatementPdfTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(32, 1)]
    [InlineData(33, 2)]
    [InlineData(65, 3)]
    public void Renderer_creates_readable_pages_and_embeds_fonts(int movementCount, int expectedPages)
    {
        var date = new DateOnly(2026, 7, 1);
        var movements = Enumerable.Range(0, movementCount)
            .Select(_ => new StatementMovement(Guid.NewGuid(), date, Journal.ManualSource, 123, 0)).ToArray();
        var statement = TenantStatement.Build(Guid.NewGuid(), date, date, -5000, movements);
        var bytes = TenantStatementPdf.Render(statement);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        using var stream = new MemoryStream(bytes);
        using var document = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        Assert.Equal(expectedPages, document.PageCount);
        Assert.Contains("/FontFile2", Encoding.Latin1.GetString(bytes));
    }

    [Fact]
    public void Renderer_observes_cancellation()
    {
        var date = new DateOnly(2026, 7, 1);
        var statement = TenantStatement.Build(Guid.NewGuid(), date, date, 0, []);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => TenantStatementPdf.Render(statement, cancellation.Token));
    }
}
