using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Banking;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class TenantStatementReconciliationTests(PostgresFixture postgres)
{
    private static readonly DateOnly JulyFirst = new(2026, 7, 1);
    private static readonly DateOnly JulyLast = new(2026, 7, 31);

    [Fact]
    public async Task Every_seeded_tenant_reconciles_to_SQL_and_the_downloaded_PDF_for_each_range()
    {
        var owner = Guid.NewGuid();
        var tenants = await SeedAsync(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner));

        using var accountResponse = await client.PostAsJsonAsync("/api/v1/bank-accounts", new { label = "Synthetic reconciliation feed" });
        Assert.Equal(HttpStatusCode.Created, accountResponse.StatusCode);
        var account = Assert.IsType<BankAccountResponse>(await accountResponse.Content.ReadFromJsonAsync<BankAccountResponse>());
        var importRoute = $"/api/v1/bank-accounts/{account.Id}/imports";
        await ImportAsync(client, importRoute, "bank-a.csv", new(4, 0, 1));
        await ImportAsync(client, importRoute, "bank-a.csv", new(0, 5, 0));
        await ImportAsync(client, importRoute, "bank-overlap-only.csv", new(0, 4, 0));
        await ImportAsync(client, importRoute, "bank-b.csv", new(1, 4, 0));
        await ImportAsync(client, importRoute, "bank-b.csv", new(0, 5, 0));

        using var cash = await client.PostAsJsonAsync($"/api/v1/tenants/{tenants[2]}/payments", new
        {
            sourceId = Guid.NewGuid(), date = "2026-07-31", amountCents = 123L, method = 1
        });
        Assert.Equal(HttpStatusCode.Created, cash.StatusCode);

        await using var db = postgres.CreateDatabase(owner);
        var seededIds = await db.Tenants.AsNoTracking().Select(x => x.Id).ToArrayAsync();
        Assert.Equal(tenants.OrderBy(x => x), seededIds.OrderBy(x => x));
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        var ranges = new (DateOnly From, DateOnly To)[]
        {
            (new(2026, 5, 1), new(2026, 5, 31)),
            (new(2026, 6, 30), new(2026, 6, 30)),
            (JulyFirst, JulyLast),
            (new(2026, 7, 22), new(2026, 7, 23)),
            (new(2026, 8, 1), new(2026, 8, 1))
        };
        var julyExpected = new (long Opening, long Closing, int Lines)[]
        {
            (50000, 0, 3), (0, 100000, 3), (0, -123, 3), (-123, 3738, 33), (0, 0, 0)
        };
        foreach (var tenant in seededIds)
        {
            foreach (var (from, to) in ranges)
            {
                var route = $"/api/v1/tenants/{tenant}/statements";
                var query = $"?from={Date(from)}&to={Date(to)}";
                var json = Assert.IsType<TenantStatementResponse>(await client.GetFromJsonAsync<TenantStatementResponse>(route + query));
                Assert.Equal((tenant, from, to), (json.TenantId, json.From, json.To));
                await AssertLedgerAsync(connection, owner, json);
                if (from == JulyFirst && to == JulyLast)
                    Assert.Equal(julyExpected[Array.IndexOf(tenants, tenant)],
                        (json.OpeningBalanceCents, json.ClosingBalanceCents, json.Lines.Length));

                using var pdf = await client.GetAsync(route + "/pdf" + query);
                Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
                Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
                AssertPdfMatches(json, await ExtractPdfAsync(await pdf.Content.ReadAsByteArrayAsync()));
            }
        }
    }

    private async Task<Guid[]> SeedAsync(Guid owner)
    {
        var tenants = Enumerable.Range(1, 5).Select(i => new Tenant(owner, "Synthetic", "Tenant", $"YL-{i:D3}")).ToArray();
        var property = new RentalProperty(owner, "Synthetic reconciliation yard", "Synthetic address");
        await using var db = postgres.CreateDatabase(owner);
        db.AddRange(tenants);
        var rents = new long[] { 300000, 200000, 180000 };
        for (var i = 0; i < rents.Length; i++)
        {
            var lease = property.AddUnit($"Room {i + 1}").AddLease(tenants[i], JulyFirst, JulyLast, rents[i], 0);
            var charge = Guid.NewGuid();
            var journal = Journal.CreateRent(owner, tenants[i].Id, charge, JulyFirst, rents[i]);
            db.Journals.Add(journal);
            db.RentCharges.Add(new RentCharge(charge, lease, JulyFirst, journal.Id));
        }
        db.Add(property);
        db.Journals.Add(Adjustment(owner, tenants[0].Id, new(2026, 6, 30), 50000));
        db.Journals.Add(Adjustment(owner, tenants[3].Id, new(2026, 6, 30), -123));
        for (var i = 0; i < 33; i++)
            db.Journals.Add(Adjustment(owner, tenants[3].Id, JulyFirst.AddDays(i % 30), 101 + i));
        db.Journals.Add(Adjustment(owner, tenants[3].Id, new(2026, 8, 1), 99));
        db.Journals.Add(Journal.CreateManual(owner, tenants[4].Id, Guid.NewGuid(), JulyFirst,
            [new(LedgerAccount.Cash, 500, 0), new(LedgerAccount.DepositLiability, 0, 500)]));
        await db.SaveChangesAsync();
        return tenants.Select(x => x.Id).ToArray();
    }

    private static Journal Adjustment(Guid owner, Guid tenant, DateOnly date, long cents) =>
        Journal.CreateManual(owner, tenant, Guid.NewGuid(), date,
            [new(LedgerAccount.TenantReceivable, Math.Max(cents, 0), Math.Max(-cents, 0)),
             new(LedgerAccount.OpeningBalanceEquity, Math.Max(-cents, 0), Math.Max(cents, 0))]);

    private static async Task ImportAsync(HttpClient client, string route, string fixture, BankImportResponse expected)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture))), "file", "synthetic.csv");
        using var response = await client.PostAsync(route, content);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, await response.Content.ReadFromJsonAsync<BankImportResponse>());
    }

    private static async Task AssertLedgerAsync(NpgsqlConnection connection, Guid owner, TenantStatementResponse statement)
    {
        await using (var totals = new NpgsqlCommand("""
            SELECT COALESCE(SUM(e.debit_cents::numeric - e.credit_cents::numeric)
                       FILTER (WHERE j.posting_date < @from), 0),
                   COALESCE(SUM(e.debit_cents::numeric - e.credit_cents::numeric), 0)
            FROM journals j JOIN journal_entries e ON e.journal_id = j.id AND e.landlord_id = j.landlord_id
            WHERE j.landlord_id = @owner AND j.tenant_id = @tenant AND e.account = 1100 AND j.posting_date <= @to
            """, connection))
        {
            AddParameters(totals, owner, statement);
            await using var reader = await totals.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(reader.GetDecimal(0), (decimal)statement.OpeningBalanceCents);
            Assert.Equal(reader.GetDecimal(1), (decimal)statement.ClosingBalanceCents);
        }
        await using var movements = new NpgsqlCommand("""
            SELECT j.id, j.posting_date, j.source_type, SUM(e.debit_cents::numeric), SUM(e.credit_cents::numeric)
            FROM journals j JOIN journal_entries e ON e.journal_id = j.id AND e.landlord_id = j.landlord_id
            WHERE j.landlord_id = @owner AND j.tenant_id = @tenant AND e.account = 1100
                AND j.posting_date BETWEEN @from AND @to
            GROUP BY j.id, j.posting_date, j.source_type ORDER BY j.posting_date, j.id
            """, connection);
        AddParameters(movements, owner, statement);
        await using var rows = await movements.ExecuteReaderAsync();
        var index = 0;
        decimal running = statement.OpeningBalanceCents;
        while (await rows.ReadAsync())
        {
            Assert.True(index < statement.Lines.Length, "JSON omitted a ledger movement.");
            var line = statement.Lines[index++];
            var debit = rows.GetDecimal(3);
            var credit = rows.GetDecimal(4);
            running += debit - credit;
            Assert.Equal(rows.GetGuid(0), line.JournalId);
            Assert.Equal(rows.GetFieldValue<DateOnly>(1), line.Date);
            Assert.Equal(rows.GetString(2), line.SourceType);
            Assert.Equal(debit, (decimal)line.DebitCents);
            Assert.Equal(credit, (decimal)line.CreditCents);
            Assert.Equal(running, (decimal)line.BalanceCents);
        }
        Assert.Equal(index, statement.Lines.Length);
        Assert.Equal(running, (decimal)statement.ClosingBalanceCents);
    }

    private static void AddParameters(NpgsqlCommand command, Guid owner, TenantStatementResponse statement)
    {
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("tenant", statement.TenantId);
        command.Parameters.AddWithValue("from", statement.From);
        command.Parameters.AddWithValue("to", statement.To);
    }

    private static void AssertPdfMatches(TenantStatementResponse statement, string extracted)
    {
        var pages = extracted.Split('\f', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(Math.Max(1, (statement.Lines.Length + 31) / 32), pages.Length);
        var observed = new List<string>();
        for (var i = 0; i < pages.Length; i++)
        {
            var lines = pages[i].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Regex.Replace(line, @"\s+", " ")).ToArray();
            Assert.Contains($"Tenant: {statement.TenantId:D}", lines);
            Assert.Contains($"Period: {Date(statement.From)} to {Date(statement.To)} (inclusive)", lines);
            Assert.Single(lines, line => line == $"Opening balance {Money(statement.OpeningBalanceCents)}");
            Assert.Single(lines, line => line == $"Closing balance {Money(statement.ClosingBalanceCents)}");
            Assert.Contains("Date Source Debit Credit Balance", lines);
            Assert.Contains($"Page {i + 1} of {pages.Length}", lines);
            var pageRows = lines.Where(line => Regex.IsMatch(line, @"^\d{4}-\d{2}-\d{2}\b")).ToArray();
            Assert.Equal(Math.Min(32, statement.Lines.Length - i * 32), pageRows.Length);
            if (statement.Lines.Length == 0)
                Assert.Contains("No movements in this period.", lines);
            else
                Assert.DoesNotContain("No movements in this period.", lines);
            observed.AddRange(pageRows);
        }
        Assert.Equal(statement.Lines.Select(line =>
            $"{Date(line.Date)} {line.SourceType} {Money(line.DebitCents)} {Money(line.CreditCents)} {Money(line.BalanceCents)}"), observed);
    }

    private static async Task<string> ExtractPdfAsync(byte[] pdf)
    {
        var start = new ProcessStartInfo("pdftotext")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        foreach (var argument in new[] { "-layout", "-enc", "UTF-8", "-", "-" })
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new InvalidOperationException("Install Poppler pdftotext and make it available on PATH before running statement reconciliation tests.", exception);
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var text = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.BaseStream.WriteAsync(pdf, timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            await errors;
            Assert.Equal(0, process.ExitCode);
            return await text;
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Money(long cents) => (cents / 100m).ToString("F2", CultureInfo.InvariantCulture);
}
