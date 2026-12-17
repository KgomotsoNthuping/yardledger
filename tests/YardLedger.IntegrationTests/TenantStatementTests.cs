using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;
using PdfSharp.Pdf.IO;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class TenantStatementTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Statement_opens_before_range_and_tracks_rent_adjustments_reversal_payment_and_future_activity()
    {
        var owner = Guid.NewGuid(); var tenant = new Tenant(owner, "Synthetic", "Tenant", "ST-001");
        var property = new RentalProperty(owner, "Synthetic yard", "Synthetic address");
        var lease = property.AddUnit("Room 1").AddLease(tenant, new(2026, 7, 1), new(2026, 7, 31), 300000, 0);
        var opening = Journal.CreateManual(owner, tenant.Id, Guid.NewGuid(), new(2026, 6, 30),
            [new(LedgerAccount.TenantReceivable, 50000, 0), new(LedgerAccount.OpeningBalanceEquity, 0, 50000)]);
        var rentId = Guid.NewGuid(); var rent = Journal.CreateRent(owner, tenant.Id, rentId, new(2026, 7, 1), 300000);
        var future = Journal.CreateManual(owner, tenant.Id, Guid.NewGuid(), new(2026, 8, 1),
            [new(LedgerAccount.TenantReceivable, 100, 0), new(LedgerAccount.OpeningBalanceEquity, 0, 100)]);
        await using (var db = postgres.CreateDatabase(owner))
        {
            db.Add(property); db.Add(tenant); db.Journals.AddRange(opening, rent, future);
            db.RentCharges.Add(new RentCharge(rentId, lease, new(2026, 7, 1), rent.Id));
            await db.SaveChangesAsync();
        }
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        using var adjustment = await client.PostAsJsonAsync("/api/v1/journals", new
        {
            tenantId = tenant.Id, sourceId = Guid.NewGuid(), postingDate = "2026-07-02",
            lines = new[] { new { account = 1100, debitCents = 1000, creditCents = 0 },
                new { account = 4000, debitCents = 0, creditCents = 1000 } }
        });
        Assert.Equal(HttpStatusCode.Created, adjustment.StatusCode);
        var adjusted = (await adjustment.Content.ReadFromJsonAsync<JournalResponse>())!;
        using var reversal = await client.PostAsJsonAsync($"/api/v1/journals/{adjusted.Id}/reversal",
            new { postingDate = "2026-07-04" });
        Assert.Equal(HttpStatusCode.Created, reversal.StatusCode);
        using var payment = await client.PostAsJsonAsync($"/api/v1/tenants/{tenant.Id}/payments", new
        {
            sourceId = Guid.NewGuid(), date = "2026-07-05", amountCents = 350000, method = 1
        });
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);

        var route = $"/api/v1/tenants/{tenant.Id}/statements";
        var july = (await client.GetFromJsonAsync<TenantStatementResponse>(route + "?from=2026-07-01&to=2026-07-31"))!;
        Assert.Equal(tenant.Id, july.TenantId);
        Assert.Equal(50000, july.OpeningBalanceCents);
        Assert.Equal(0, july.ClosingBalanceCents);
        Assert.Equal(new[] { Journal.RentSource, Journal.ManualSource, Journal.ReversalSource, Journal.PaymentSource },
            july.Lines.Select(x => x.SourceType));
        Assert.Equal(new long[] { 350000, 351000, 350000, 0 }, july.Lines.Select(x => x.BalanceCents));
        Assert.Equal(new long[] { 300000, 1000, 0, 0 }, july.Lines.Select(x => x.DebitCents));
        Assert.Equal(new long[] { 0, 0, 1000, 350000 }, july.Lines.Select(x => x.CreditCents));
        Assert.Equal(new[] { rent.Id, adjusted.Id }, july.Lines.Take(2).Select(x => x.JournalId));
        await using (var db = postgres.CreateDatabase(owner))
        {
            var independent = await (from e in db.JournalEntries join j in db.Journals on e.JournalId equals j.Id
                where j.TenantId == tenant.Id && j.PostingDate <= new DateOnly(2026, 7, 31) &&
                    e.Account == LedgerAccount.TenantReceivable
                select (decimal)e.DebitCents - e.CreditCents).SumAsync();
            Assert.Equal(independent, july.ClosingBalanceCents);
        }
        var empty = (await client.GetFromJsonAsync<TenantStatementResponse>(route + "?from=2026-05-01&to=2026-05-31"))!;
        Assert.Empty(empty.Lines);
        Assert.Equal(0, empty.OpeningBalanceCents);
        Assert.Equal(0, empty.ClosingBalanceCents);
        var august = (await client.GetFromJsonAsync<TenantStatementResponse>(route + "?from=2026-08-01&to=2026-08-01"))!;
        Assert.Equal(0, august.OpeningBalanceCents);
        Assert.Equal(100, august.ClosingBalanceCents);
        Assert.Single(august.Lines);

        foreach (var query in new[] { "?from=2026-07-31&to=2026-07-01", "?from=2026-07-01", "?from=oops&to=2026-07-31" })
        {
            using var invalid = await client.GetAsync(route + query);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType!.MediaType);
            var body = await invalid.Content.ReadAsStringAsync();
            Assert.Contains("correlationId", body);
            Assert.DoesNotContain("oops", body);
        }
        using var foreign = Client(app, Guid.NewGuid());
        using var hidden = await foreign.GetAsync(route + "?from=2026-07-01&to=2026-07-31");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var anonymous = app.CreateClient();
        using var unauthorized = await anonymous.GetAsync(route + "?from=2026-07-01&to=2026-07-31");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        var pdfRoute = route + "/pdf";
        const string julyQuery = "?from=2026-07-01&to=2026-07-31";
        using var pdf = await client.GetAsync(pdfRoute + julyQuery);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", pdf.Content.Headers.ContentDisposition!.DispositionType);
        Assert.True(pdf.Headers.CacheControl?.NoStore == true);
        using var pdfStream = new MemoryStream(await pdf.Content.ReadAsByteArrayAsync());
        using var pdfDocument = PdfReader.Open(pdfStream, PdfDocumentOpenMode.Import);
        Assert.Equal(1, pdfDocument.PageCount);
        using var hiddenPdf = await foreign.GetAsync(pdfRoute + julyQuery);
        Assert.Equal(HttpStatusCode.NotFound, hiddenPdf.StatusCode);
        Assert.Equal("application/problem+json", hiddenPdf.Content.Headers.ContentType!.MediaType);
        using var unauthorizedPdf = await anonymous.GetAsync(pdfRoute + julyQuery);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedPdf.StatusCode);
        using var invalidPdf = await client.GetAsync(pdfRoute + "?from=oops&to=2026-07-31");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPdf.StatusCode);
        Assert.Equal("application/problem+json", invalidPdf.Content.Headers.ContentType!.MediaType);
        Assert.DoesNotContain("oops", await invalidPdf.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Synthetic Tenant", string.Join('\n', app.Logs.Entries));
    }

    private static HttpClient Client(ErrorApplication app, Guid owner)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner));
        return client;
    }
}
