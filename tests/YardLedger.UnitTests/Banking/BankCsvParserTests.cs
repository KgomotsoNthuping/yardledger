using Xunit;
using YardLedger.Application.Banking;
using YardLedger.Domain.Exceptions;

namespace YardLedger.UnitTests.Banking;

public sealed class BankCsvParserTests
{
    [Fact]
    public void Quoted_comma_escaped_quotes_and_crlf_preserve_row_boundaries()
    {
        var rows = BankCsvParser.Parse("\uFEFFtransactionId,postedDate,amountCents,reference\r\n" +
            "TX-101,2026-07-22,270000,  eft  yl-001  \r\n" +
            "TX-104,2026-07-24,30000,\"EFT, \"\"JULY\"\"\"\r\n" +
            ",2026-07-25,500,YL-002\r\n");

        Assert.Equal(3, rows.Count);
        Assert.Equal("YL-001", rows[0].Reference);
        Assert.Equal("EFT, \"JULY\"", rows[1].Reference);
        Assert.Null(rows[2].TransactionId);
        Assert.Equal(500, rows[2].AmountCents);
    }

    [Theory]
    [InlineData("transactionId,postedDate,amountCents,reference\nTX-1,2026-07-01,-1,YL-001")]
    [InlineData("transactionId,postedDate,amountCents,reference\nTX-1,2026/07/01,1,YL-001")]
    [InlineData("transactionId,postedDate,amountCents,reference\nTX-1,2026-07-01,1,\"unclosed")]
    [InlineData("transactionId,postedDate,amountCents,reference\nMISSING:abc,2026-07-01,1,YL-001")]
    [InlineData("transactionId,postedDate,amountCents,reference\nTX-1,2026-07-01,1,YL-001,extra")]
    [InlineData("transactionId,postedDate,amountCents,reference\nTX-1,2026-07-01,1,YL-001\rbroken")]
    public void Invalid_csv_is_rejected_before_any_financial_posting(string csv) =>
        Assert.Throws<DomainValidationException>(() => BankCsvParser.Parse(csv));
}
