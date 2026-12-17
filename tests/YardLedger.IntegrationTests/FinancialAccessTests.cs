using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Banking;
using YardLedger.Api.Contracts.Electricity;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Api.Contracts.Payments;
using YardLedger.Api.Contracts.Rentals;
using YardLedger.Application.Banking;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

public sealed class PrivateRouteAuthenticationTests
{
    [Fact]
    public async Task Every_private_contract_operation_rejects_missing_and_invalid_bearer_tokens()
    {
        await using var app = new ErrorApplication(includeProbes: false);
        using var client = app.CreateClient();
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "openapi", "v1.json")));
        var owner = Guid.NewGuid();
        var scenarios = new (string? Token, HttpStatusCode Status)[]
        {
            (null, HttpStatusCode.Unauthorized),
            (TestTokens.Create(owner, expired: true), HttpStatusCode.Unauthorized),
            (TestTokens.Create(owner, key: Guid.NewGuid().ToString("N")), HttpStatusCode.Unauthorized),
            (TestTokens.Create(owner, issuer: "other-issuer"), HttpStatusCode.Unauthorized),
            (TestTokens.Create(owner, audience: "other-audience"), HttpStatusCode.Unauthorized),
            (TestTokens.Create(owner, subject: "not-a-guid"), HttpStatusCode.Forbidden),
            (TestTokens.Create(Guid.Empty), HttpStatusCode.Forbidden)
        };
        var count = 0;
        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            if (path.Name == "/api/v1/status") continue;
            foreach (var operation in path.Value.EnumerateObject().Where(x => x.Name is "get" or "post"))
            {
                Assert.True(operation.Value.GetProperty("security")[0].TryGetProperty("Bearer", out _));
                count++;
                var route = Regex.Replace(path.Name, @"\{[^}]+\}", Guid.NewGuid().ToString());
                if (route.Contains("/statements", StringComparison.Ordinal)) route += "?from=2026-07-01&to=2026-07-31";
                foreach (var (token, status) in scenarios)
                {
                    using var request = new HttpRequestMessage(new HttpMethod(operation.Name.ToUpperInvariant()), route);
                    if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    if (operation.Name == "post") request.Content = route.EndsWith("/imports", StringComparison.Ordinal)
                        ? FinancialAccessTests.Upload(Encoding.UTF8.GetBytes("invalid CSV")) : JsonContent.Create(new { });
                    using var response = await client.SendAsync(request);
                    Assert.Equal(status, response.StatusCode);
                    Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
                    Assert.True(response.Headers.CacheControl?.NoStore == true);
                    if (status == HttpStatusCode.Unauthorized)
                    {
                        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
                        Assert.Equal("Bearer", challenge.Scheme);
                        Assert.Null(challenge.Parameter);
                    }
                    if (token is not null) Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync());
                }
            }
        }
        Assert.True(count >= 33, "The private route matrix must cover all current operations.");
        var ambiguous = TestTokens.Create(owner, additionalSubject: Guid.NewGuid().ToString());
        using var ambiguousRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/bank-accounts");
        ambiguousRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ambiguous);
        using var rejected = await client.SendAsync(ambiguousRequest);
        Assert.Contains(rejected.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        Assert.DoesNotContain(ambiguous, await rejected.Content.ReadAsStringAsync());
        Assert.DoesNotContain(ambiguous, string.Join('\n', app.Logs.Entries));
        foreach (var (token, _) in scenarios)
            if (token is not null) Assert.DoesNotContain(token, string.Join('\n', app.Logs.Entries));
        using var publicStatus = await client.GetAsync("/api/v1/status");
        Assert.Equal(HttpStatusCode.OK, publicStatus.StatusCode);
    }
}

[Collection("PostgreSQL rentals")]
public sealed class FinancialAccessTests(PostgresFixture postgres)
{
    private const string Api = "/api/v1";
    private const string Date = "2026-07-03";
    private const string Range = "?from=2026-07-01&to=2026-07-31";
    private const string PrivateMarker = "PRIVATE-SYNTHETIC-ACCESS-21";
    private static readonly string[] Tables = ["properties", "units", "tenants", "leases", "journals",
        "journal_entries", "rent_charges", "tariffs", "meter_readings", "electricity_charges", "meter_usage_days",
        "payments", "payment_allocations", "bank_accounts", "bank_transactions", "bank_review_decisions"];

    [Fact]
    public async Task Two_populated_landlords_cannot_read_or_mutate_each_others_financial_resources()
    {
        var ownerA = Guid.NewGuid(); var ownerB = Guid.NewGuid();
        var manualSource = Guid.NewGuid(); var paymentSource = Guid.NewGuid();
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var first = Client(app, ownerA); using var second = Client(app, ownerB);
        var a = await SeedAsync(first, ownerA, manualSource, paymentSource, "A");
        var b = await SeedAsync(second, ownerB, manualSource, paymentSource, "B");
        await AssertOwnResources(first, a);
        await AssertOwnResources(second, b);
        var beforeA = await SnapshotAsync(ownerA); var beforeB = await SnapshotAsync(ownerB);

        await DenyForeignAsync(first, a, b, manualSource, paymentSource);
        await DenyForeignAsync(second, b, a, manualSource, paymentSource);
        Assert.Equal(beforeA, await SnapshotAsync(ownerA));
        Assert.Equal(beforeB, await SnapshotAsync(ownerB));
        await AssertOwnResources(first, a);
        await AssertOwnResources(second, b);
        Assert.DoesNotContain(PrivateMarker, string.Join('\n', app.Logs.Entries));
    }

    [Fact]
    public async Task Exact_file_limit_accepts_valid_csv_and_one_extra_byte_is_rejected_without_writes_or_leaks()
    {
        var owner = Guid.NewGuid();
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        var account = await Post<BankAccountResponse>(client, Api + "/bank-accounts", new { label = PrivateMarker });
        var route = $"{Api}/bank-accounts/{account.Id}/imports";
        var allowed = SizedCsv(524_288, "BOUNDARY-A");
        var oversized = SizedCsv(524_289, "BOUNDARY-B");
        Assert.Equal(800, BankCsvParser.Parse(Encoding.UTF8.GetString(allowed)).Count);
        Assert.Equal(800, BankCsvParser.Parse(Encoding.UTF8.GetString(oversized)).Count);
        using (var body = Upload(allowed))
        using (var response = await client.PostAsync(route, body))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new BankImportResponse(0, 799, 1), await response.Content.ReadFromJsonAsync<BankImportResponse>());
            Assert.True(response.Headers.CacheControl?.NoStore == true);
        }
        var before = await SnapshotAsync(owner);
        foreach (var bytes in new[] { oversized, new byte[] { 0xFF }, Encoding.UTF8.GetBytes(PrivateMarker) })
        {
            using var body = Upload(bytes);
            using var response = await client.PostAsync(route, body);
            await AssertProblem(response, HttpStatusCode.BadRequest);
        }
        using (var body = Upload(new byte[1_048_577]))
        using (var response = await client.PostAsync(route, body))
        {
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge });
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore == true);
            Assert.DoesNotContain(PrivateMarker, await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(before, await SnapshotAsync(owner));
        Assert.DoesNotContain(PrivateMarker, string.Join('\n', app.Logs.Entries));
    }

    private async Task<Owned> SeedAsync(HttpClient client, Guid owner, Guid manualSource, Guid paymentSource, string suffix)
    {
        var tenant = new Tenant(owner, PrivateMarker + suffix, "Tenant", "SHARED-21", "0700000021", $"{suffix}@example.invalid");
        var property = new RentalProperty(owner, PrivateMarker + suffix, "Synthetic address");
        var unit = property.AddUnit("Room 21");
        var lease = unit.AddLease(tenant, new(2026, 7, 1), new(2026, 7, 31), 100000, 0);
        var charge = Guid.NewGuid();
        var rentJournal = Journal.CreateRent(owner, tenant.Id, charge, new(2026, 7, 1), 100000);
        await using (var db = postgres.CreateDatabase(owner))
        {
            db.AddRange(tenant, property, rentJournal, new RentCharge(charge, lease, new(2026, 7, 1), rentJournal.Id));
            await db.SaveChangesAsync();
        }
        var tariff = await Post<TariffResponse>(client, Api + "/tariffs", new { effectiveFrom = "2026-07-01", blockThresholdWh = 50000, firstBlockCentsPerKwh = 200, secondBlockCentsPerKwh = 300 });
        var readings = $"{Api}/units/{unit.Id}/readings";
        await Post<ReadingResponse>(client, readings, new { date = "2026-07-01", cumulativeWh = 100000 });
        var reading = await Post<ReadingResponse>(client, readings, new { date = "2026-07-02", cumulativeWh = 101000 });
        Assert.Equal(200L, reading.AmountCents);
        var journal = await Post<JournalResponse>(client, Api + "/journals", Manual(tenant.Id, manualSource));
        var payment = await Post<PaymentResponse>(client, $"{Api}/tenants/{tenant.Id}/payments", Payment(paymentSource));
        Assert.Equal(1000L, Assert.Single(payment.Allocations).AmountCents);
        var account = await Post<BankAccountResponse>(client, Api + "/bank-accounts", new { label = "Shared feed" });
        using (var body = Upload(Encoding.UTF8.GetBytes("transactionId,postedDate,amountCents,reference\nSAME-ID,2026-07-03,2000,SHARED-21\nPENDING-ID,2026-07-03,321," + PrivateMarker + suffix + "\n")))
        using (var response = await client.PostAsync($"{Api}/bank-accounts/{account.Id}/imports", body))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new BankImportResponse(1, 0, 1), await response.Content.ReadFromJsonAsync<BankImportResponse>());
        }
        var queue = await Get<BankReviewQueueResponse>(client, $"{Api}/bank-accounts/{account.Id}/transactions/pending");
        var row = Assert.Single(queue.Items);
        return new(property.Id, unit.Id, tenant.Id, lease.Id, tariff.Id, reading.Id, journal.Id, payment.Id, account.Id, row.Id);
    }

    private static async Task AssertOwnResources(HttpClient client, Owned own)
    {
        Assert.Equal(own.Property, Assert.Single(await Get<PropertyResponse[]>(client, Api + "/properties")).Id);
        Assert.Equal(own.Tenant, Assert.Single(await Get<TenantResponse[]>(client, Api + "/tenants")).Id);
        Assert.Equal(own.Lease, Assert.Single(await Get<LeaseResponse[]>(client, Api + "/leases")).Id);
        Assert.Equal(own.Tariff, Assert.Single(await Get<TariffResponse[]>(client, Api + "/tariffs")).Id);
        Assert.Equal(own.Account, Assert.Single(await Get<BankAccountResponse[]>(client, Api + "/bank-accounts")).Id);
        Assert.Equal(own.Reading, (await Get<ReadingResponse>(client, $"{Api}/units/{own.Unit}/readings/{own.Reading}")).Id);
        Assert.Equal(own.Journal, (await Get<JournalResponse>(client, $"{Api}/journals/{own.Journal}")).Id);
        Assert.Equal(own.Tenant, (await Get<PaymentResponse>(client, $"{Api}/tenants/{own.Tenant}/payments/{own.Payment}")).TenantId);
        Assert.Equal(own.Row, Assert.Single((await Get<BankReviewQueueResponse>(client, $"{Api}/bank-accounts/{own.Account}/transactions/pending")).Items).Id);
        Assert.Equal(own.Row, (await Get<BankReviewResponse>(client, $"{Api}/bank-accounts/{own.Account}/transactions/{own.Row}")).Id);
        var balance = await Get<ReceivableBalanceResponse>(client, $"{Api}/tenants/{own.Tenant}/receivable-balance");
        Assert.Equal(97400L, balance.BalanceCents);
        var statement = await Get<TenantStatementResponse>(client, $"{Api}/tenants/{own.Tenant}/statements" + Range);
        Assert.Equal(balance.BalanceCents, statement.ClosingBalanceCents);
        using var pdf = await client.GetAsync($"{Api}/tenants/{own.Tenant}/statements/pdf" + Range);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.True(pdf.Headers.CacheControl?.NoStore == true);
    }

    private static async Task DenyForeignAsync(HttpClient client, Owned own, Owned other, Guid manualSource, Guid paymentSource)
    {
        var reads = new[] { $"properties/{other.Property}", $"properties/{other.Property}/units", $"units/{other.Unit}",
            $"tenants/{other.Tenant}", $"leases/{other.Lease}", $"tariffs/{other.Tariff}", $"units/{other.Unit}/readings",
            $"units/{other.Unit}/readings/{other.Reading}", $"units/{own.Unit}/readings/{other.Reading}", $"journals/{other.Journal}",
            $"tenants/{other.Tenant}/receivable-balance", $"tenants/{other.Tenant}/statements" + Range,
            $"tenants/{other.Tenant}/statements/pdf" + Range, $"tenants/{other.Tenant}/payments/{other.Payment}",
            $"bank-accounts/{other.Account}", $"bank-accounts/{other.Account}/transactions/pending",
            $"bank-accounts/{other.Account}/transactions/{other.Row}", $"bank-accounts/{own.Account}/transactions/{other.Row}",
            $"bank-accounts/{other.Account}/transactions/{own.Row}" };
        using var unknown = await client.GetAsync($"{Api}/journals/{Guid.NewGuid()}");
        var generic = await AssertProblem(unknown, HttpStatusCode.NotFound);
        foreach (var route in reads)
        {
            using var response = await client.GetAsync(Api + "/" + route);
            Assert.Equal(generic, await AssertProblem(response, HttpStatusCode.NotFound));
        }
        var writes = new (string Route, object Body)[]
        {
            ($"properties/{other.Property}/units", new { number = "Denied" }),
            ("leases", Lease(other.Unit, own.Tenant)), ("leases", Lease(own.Unit, other.Tenant)),
            ($"units/{other.Unit}/readings", new { date = Date, cumulativeWh = 102000 }),
            ("journals", Manual(other.Tenant, Guid.NewGuid())), ("journals", Manual(other.Tenant, manualSource)),
            ($"journals/{other.Journal}/reversal", new { postingDate = Date }),
            ($"tenants/{other.Tenant}/payments", Payment(Guid.NewGuid())), ($"tenants/{other.Tenant}/payments", Payment(paymentSource)),
            ($"bank-accounts/{other.Account}/transactions/{other.Row}/resolution", new { action = 2, reason = 1 }),
            ($"bank-accounts/{own.Account}/transactions/{other.Row}/resolution", new { action = 2, reason = 1 }),
            ($"bank-accounts/{own.Account}/transactions/{own.Row}/resolution", new { action = 1, tenantId = other.Tenant })
        };
        foreach (var (route, body) in writes)
        {
            using var response = await client.PostAsJsonAsync(Api + "/" + route, body);
            Assert.Equal(generic, await AssertProblem(response, HttpStatusCode.NotFound));
        }
        foreach (var csv in new[] { "transactionId,postedDate,amountCents,reference\nFOREIGN,2026-07-03,100,SHARED-21\n", PrivateMarker })
        {
            using var content = Upload(Encoding.UTF8.GetBytes(csv));
            using var response = await client.PostAsync($"{Api}/bank-accounts/{other.Account}/imports", content);
            Assert.Equal(generic, await AssertProblem(response, HttpStatusCode.NotFound));
        }
    }

    private async Task<string[]> SnapshotAsync(Guid owner)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var snapshot = new List<string>();
        foreach (var table in Tables)
        {
            await using var command = new NpgsqlCommand($"SELECT COALESCE(jsonb_agg(to_jsonb(t) ORDER BY to_jsonb(t)::text), '[]'::jsonb)::text FROM {table} t WHERE landlord_id = @owner", connection, transaction);
            command.Parameters.AddWithValue("owner", owner);
            snapshot.Add(Assert.IsType<string>(await command.ExecuteScalarAsync()));
        }
        await transaction.CommitAsync();
        return snapshot.ToArray();
    }

    private static async Task<string> AssertProblem(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(PrivateMarker, body);
        Assert.DoesNotContain("SHARED-21", body);
        Assert.DoesNotContain("0700000021", body);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal((int)status, root.GetProperty("status").GetInt32());
        Assert.Equal(Assert.Single(response.Headers.GetValues("X-Correlation-ID")), root.GetProperty("correlationId").GetString());
        return string.Join('|', new[] { root.GetProperty("type").GetString(), root.GetProperty("title").GetString(), root.GetProperty("detail").GetString() });
    }

    private static object Manual(Guid tenant, Guid source) => new { tenantId = tenant, sourceId = source, postingDate = Date,
        lines = new[] { new { account = 1100, debitCents = 200L, creditCents = 0L }, new { account = 3000, debitCents = 0L, creditCents = 200L } } };
    private static object Payment(Guid source) => new { sourceId = source, date = Date, amountCents = 1000L, method = 1 };
    private static object Lease(Guid unit, Guid tenant) => new { unitId = unit, tenantId = tenant, startDate = "2026-08-01", endDate = "2026-08-31", monthlyRentCents = 100000, depositCents = 0 };
    internal static MultipartFormDataContent Upload(byte[] bytes)
    {
        var body = new MultipartFormDataContent();
        body.Add(new ByteArrayContent(bytes), "file", PrivateMarker + ".csv");
        return body;
    }
    private static byte[] SizedCsv(int size, string id)
    {
        const int rows = 800;
        const string header = "transactionId,postedDate,amountCents,reference\n";
        var line = $"{id},2026-07-03,100," + new string('界', 200);
        var padding = size - Encoding.UTF8.GetByteCount(header) - rows * (Encoding.UTF8.GetByteCount(line) + 1);
        Assert.InRange(padding, 0, rows * 56);
        var csv = new StringBuilder(header);
        for (var i = 0; i < rows; i++)
        {
            var spaces = Math.Min(56, padding);
            csv.Append(line).Append(' ', spaces).Append('\n');
            padding -= spaces;
        }
        var bytes = Encoding.UTF8.GetBytes(csv.ToString());
        Assert.Equal(size, bytes.Length);
        return bytes;
    }
    private static HttpClient Client(ErrorApplication app, Guid owner)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner));
        return client;
    }
    private static async Task<T> Get<T>(HttpClient client, string route)
    {
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }
    private static async Task<T> Post<T>(HttpClient client, string route, object body)
    {
        using var response = await client.PostAsJsonAsync(route, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }
    private sealed record Owned(Guid Property, Guid Unit, Guid Tenant, Guid Lease, Guid Tariff, Guid Reading, Guid Journal, Guid Payment, Guid Account, Guid Row);
}
