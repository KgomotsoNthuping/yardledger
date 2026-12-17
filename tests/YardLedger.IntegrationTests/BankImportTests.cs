using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using YardLedger.Api.Contracts.Banking;
using YardLedger.Api.Contracts.Payments;
using YardLedger.Domain.Banking;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

[Collection("PostgreSQL rentals")]
public sealed class BankImportTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Synthetic_overlapping_files_post_each_bank_id_once_and_keep_ambiguous_row_pending()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        var account = await Account(client);
        var route = $"/api/v1/bank-accounts/{account}/imports";
        Assert.Equal(new BankImportResponse(4, 0, 1), await Upload(client, route, Fixture("bank-a.csv")));
        await AssertBalances(owner, tenants, 80000, 100000, 0);
        Assert.Equal(new BankImportResponse(0, 5, 0), await Upload(client, route, Fixture("bank-a.csv")));
        Assert.Equal(new BankImportResponse(0, 4, 0), await Upload(client, route, Fixture("bank-overlap-only.csv")));
        Assert.Equal(new BankImportResponse(1, 4, 0), await Upload(client, route, Fixture("bank-b.csv")));
        Assert.Equal(new BankImportResponse(0, 5, 0), await Upload(client, route, Fixture("bank-b.csv")));
        await AssertBalances(owner, tenants, 0, 100000, 0);

        await using var db = postgres.CreateDatabase(owner);
        Assert.Equal(5, await db.Payments.Where(x => x.Method == YardLedger.Domain.Payments.PaymentMethod.Eft).CountAsync());
        Assert.Equal(6, await db.BankTransactions.CountAsync());
        Assert.Single(await db.BankTransactions.Where(x => x.Status == BankTransactionStatus.Pending).ToArrayAsync());
        Assert.Equal(2, await db.BankTransactions.Where(x => x.TransactionId == "TX-102" || x.TransactionId == "TX-103").CountAsync());
        var posted = await db.BankTransactions.SingleAsync(x => x.TransactionId == "TX-101");
        Assert.Equal(tenants[0], posted.TenantId);

        // A new row followed by an existing bank ID with a changed amount must roll back together.
        var conflicting = "transactionId,postedDate,amountCents,reference\nTX-NEW,2026-07-30,100,YL-001\nTX-101,2026-07-22,270001,YL-001\n";
        using var conflict = await UploadResponse(client, route, System.Text.Encoding.UTF8.GetBytes(conflicting));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.False(await db.BankTransactions.AnyAsync(x => x.TransactionId == "TX-NEW"));
        await AssertBalances(owner, tenants, 0, 100000, 0);
        using var invalidUtf8 = await UploadResponse(client, route, [0xFF]);
        Assert.Equal(HttpStatusCode.BadRequest, invalidUtf8.StatusCode);
        using var tooLarge = await UploadResponse(client, route, new byte[524_289]);
        Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);
        Assert.Equal(6, await db.BankTransactions.CountAsync());
        Assert.DoesNotContain("YL-001", string.Join('\n', app.Logs.Entries));

        using var foreign = Client(app, Guid.NewGuid());
        using var hidden = await UploadResponse(foreign, route, Fixture("bank-a.csv"));
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var unauthenticated = app.CreateClient();
        using var unauthorized = await UploadResponse(unauthenticated, route, Fixture("bank-a.csv"));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Concurrent_overlap_and_missing_ids_do_not_create_duplicate_receipts_across_feeds()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var first = Client(app, owner); using var second = Client(app, owner);
        var account = await Account(first); var route = $"/api/v1/bank-accounts/{account}/imports";
        var uploads = await Task.WhenAll(UploadResponse(first, route, Fixture("bank-a.csv")),
            UploadResponse(second, route, Fixture("bank-b.csv")));
        try { Assert.All(uploads, x => Assert.Equal(HttpStatusCode.OK, x.StatusCode)); }
        finally { foreach (var response in uploads) response.Dispose(); }
        await AssertBalances(owner, tenants, 0, 100000, 0);
        await using var db = postgres.CreateDatabase(owner);
        Assert.Equal(5, await db.Payments.CountAsync());
        Assert.Equal(6, await db.BankTransactions.CountAsync());

        var missing = "transactionId,postedDate,amountCents,reference\n,2026-07-30,100,YL-001\n";
        Assert.Equal(new BankImportResponse(0, 0, 1), await Upload(first, route, System.Text.Encoding.UTF8.GetBytes(missing)));
        Assert.Equal(new BankImportResponse(0, 1, 0), await Upload(first, route, System.Text.Encoding.UTF8.GetBytes(missing)));
        Assert.Equal(7, await db.BankTransactions.CountAsync());
        Assert.Equal(5, await db.Payments.CountAsync());

        var secondFeed = await Account(first);
        var sameBankId = "transactionId,postedDate,amountCents,reference\nTX-101,2026-07-22,270000,YL-001\n";
        Assert.Equal(new BankImportResponse(1, 0, 0), await Upload(first,
            $"/api/v1/bank-accounts/{secondFeed}/imports", System.Text.Encoding.UTF8.GetBytes(sameBankId)));
        Assert.Equal(2, await db.BankTransactions.CountAsync(x => x.TransactionId == "TX-101"));
        Assert.Equal(6, await db.Payments.CountAsync());
    }

    [Fact]
    public async Task Database_rejects_a_bank_row_linked_to_an_unrelated_payment()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner); var account = await Account(client);
        Assert.Equal(new BankImportResponse(4, 0, 1),
            await Upload(client, $"/api/v1/bank-accounts/{account}/imports", Fixture("bank-a.csv")));
        using var manual = await client.PostAsJsonAsync($"/api/v1/tenants/{tenants[0]}/payments",
            new { sourceId = Guid.NewGuid(), date = "2026-07-22", amountCents = 1000L, method = 2 });
        Assert.Equal(HttpStatusCode.Created, manual.StatusCode);
        var payment = (await manual.Content.ReadFromJsonAsync<PaymentResponse>())!;
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var spoof = new NpgsqlCommand("INSERT INTO bank_transactions(id,landlord_id,account_id,transaction_id,posted_date,amount_cents,reference,has_bank_id,status,tenant_id,payment_id) VALUES(@id,@owner,@account,'TX-SPOOF',DATE '2026-07-22',1,'YL-001',true,2,@tenant,@payment)", connection);
        spoof.Parameters.AddWithValue("id", Guid.NewGuid()); spoof.Parameters.AddWithValue("owner", owner);
        spoof.Parameters.AddWithValue("account", account); spoof.Parameters.AddWithValue("tenant", tenants[0]);
        spoof.Parameters.AddWithValue("payment", payment.Id);
        var error = await Assert.ThrowsAsync<PostgresException>(() => spoof.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("ck_bank_transaction_posting", error.ConstraintName);
    }

    [Fact]
    public async Task Reviewer_posts_one_pending_receipt_and_repeated_or_conflicting_decisions_are_safe()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        var account = await Account(client);
        Assert.Equal(new BankImportResponse(4, 0, 1),
            await Upload(client, $"/api/v1/bank-accounts/{account}/imports", Fixture("bank-a.csv")));
        var queue = (await client.GetFromJsonAsync<BankReviewQueueResponse>(
            $"/api/v1/bank-accounts/{account}/transactions/pending"))!;
        var row = Assert.Single(queue.Items);
        Assert.Null(queue.NextOffset);
        Assert.Equal("TX-104", row.TransactionId);
        Assert.Equal("EFT, JULY", row.Reference);
        Assert.Equal(30000, row.AmountCents);
        Assert.True(row.HasBankId);
        Assert.Equal(BankTransactionStatus.Pending, row.Status);
        var route = $"/api/v1/bank-accounts/{account}/transactions/{row.Id}";
        using var created = await client.PostAsJsonAsync(route + "/resolution",
            new { action = BankReviewAction.Post, tenantId = tenants[1] });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(route, created.Headers.Location!.AbsolutePath);
        var resolved = (await created.Content.ReadFromJsonAsync<BankReviewResponse>())!;
        Assert.Equal(BankTransactionStatus.Posted, resolved.Status);
        Assert.Equal(tenants[1], resolved.TenantId);
        Assert.NotNull(resolved.PaymentId);
        Assert.Equal(resolved.PaymentId, resolved.Decision!.PaymentId);
        Assert.Equal(TimeSpan.Zero, resolved.Decision.DecidedAtUtc.Offset);
        using var replay = await client.PostAsJsonAsync(route + "/resolution",
            new { action = BankReviewAction.Post, tenantId = tenants[1] });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var repeated = (await replay.Content.ReadFromJsonAsync<BankReviewResponse>())!;
        Assert.Equal(resolved.PaymentId, repeated.PaymentId);
        Assert.Equal(repeated.Decision!.DecidedAtUtc, (await client.GetFromJsonAsync<BankReviewResponse>(route))!.Decision!.DecidedAtUtc);
        using var conflict = await client.PostAsJsonAsync(route + "/resolution",
            new { action = BankReviewAction.Post, tenantId = tenants[0] });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var dismiss = await client.PostAsJsonAsync(route + "/resolution",
            new { action = BankReviewAction.Dismiss, reason = BankDismissReason.Other });
        Assert.Equal(HttpStatusCode.Conflict, dismiss.StatusCode);
        Assert.Equal(resolved.PaymentId, (await client.GetFromJsonAsync<BankReviewResponse>(route))!.PaymentId);
        Assert.Empty((await client.GetFromJsonAsync<BankReviewQueueResponse>(
            $"/api/v1/bank-accounts/{account}/transactions/pending"))!.Items);
        await AssertBalances(owner, tenants, 80000, 70000, 0);
        Assert.Equal(new BankImportResponse(0, 4, 0),
            await Upload(client, $"/api/v1/bank-accounts/{account}/imports", Fixture("bank-overlap-only.csv")));
        await using var db = postgres.CreateDatabase(owner);
        Assert.Equal(5, await db.Payments.CountAsync());
        Assert.Single(await db.BankReviewDecisions.ToArrayAsync());
        using var foreign = Client(app, Guid.NewGuid());
        using var hidden = await foreign.GetAsync(route);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var anonymous = app.CreateClient();
        using var unauthorized = await anonymous.GetAsync(route);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.DoesNotContain("EFT, JULY", string.Join('\n', app.Logs.Entries));
    }

    [Fact]
    public async Task Simultaneous_reviewers_create_one_decision_and_one_payment()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var first = Client(app, owner); using var second = Client(app, owner);
        var account = await Account(first);
        await Upload(first, $"/api/v1/bank-accounts/{account}/imports", Fixture("bank-a.csv"));
        var row = Assert.Single((await first.GetFromJsonAsync<BankReviewQueueResponse>(
            $"/api/v1/bank-accounts/{account}/transactions/pending"))!.Items);
        var route = $"/api/v1/bank-accounts/{account}/transactions/{row.Id}/resolution";
        var responses = await Task.WhenAll(
            first.PostAsJsonAsync(route, new { action = BankReviewAction.Post, tenantId = tenants[1] }),
            second.PostAsJsonAsync(route, new { action = BankReviewAction.Post, tenantId = tenants[1] }));
        try
        {
            Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, x => x.StatusCode == HttpStatusCode.OK);
            var records = await Task.WhenAll(responses.Select(x => x.Content.ReadFromJsonAsync<BankReviewResponse>()));
            Assert.Equal(records[0]!.PaymentId, records[1]!.PaymentId);
        }
        finally { foreach (var response in responses) response.Dispose(); }
        await using var db = postgres.CreateDatabase(owner);
        Assert.Single(await db.BankReviewDecisions.ToArrayAsync());
        Assert.Equal(5, await db.Payments.CountAsync());
        await AssertBalances(owner, tenants, 80000, 70000, 0);
    }

    [Fact]
    public async Task Missing_id_requires_confirmation_and_dismissal_never_posts_money()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        var account = await Account(client);
        var route = $"/api/v1/bank-accounts/{account}";
        var csv = "transactionId,postedDate,amountCents,reference\n,2026-07-25,500,YL-002\nTX-UNKNOWN,2026-07-26,700,UNKNOWN\nTX-OTHER,2026-07-27,100,UNKNOWN\n";
        Assert.Equal(new BankImportResponse(0, 0, 3),
            await Upload(client, route + "/imports", System.Text.Encoding.UTF8.GetBytes(csv)));
        var queue = (await client.GetFromJsonAsync<BankReviewQueueResponse>(route + "/transactions/pending?limit=1"))!;
        var missing = Assert.Single(queue.Items);
        Assert.False(missing.HasBankId);
        Assert.Equal(1, queue.NextOffset);
        var next = (await client.GetFromJsonAsync<BankReviewQueueResponse>(route + "/transactions/pending?offset=1&limit=1"))!;
        Assert.Equal("TX-UNKNOWN", Assert.Single(next.Items).TransactionId);
        var missingRoute = route + $"/transactions/{missing.Id}/resolution";
        using var unconfirmed = await client.PostAsJsonAsync(missingRoute,
            new { action = BankReviewAction.Post, tenantId = tenants[1] });
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        using var foreignTenant = await client.PostAsJsonAsync(missingRoute,
            new { action = BankReviewAction.Post, tenantId = Guid.NewGuid(), confirmUnidentified = true });
        Assert.Equal(HttpStatusCode.NotFound, foreignTenant.StatusCode);
        using var confirmed = await client.PostAsJsonAsync(missingRoute,
            new { action = BankReviewAction.Post, tenantId = tenants[1], confirmUnidentified = true });
        Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        var dismissRoute = route + $"/transactions/{next.Items[0].Id}/resolution";
        using var dismissed = await client.PostAsJsonAsync(dismissRoute,
            new { action = BankReviewAction.Dismiss, reason = BankDismissReason.NotTenantReceipt });
        Assert.Equal(HttpStatusCode.Created, dismissed.StatusCode);
        var decision = (await dismissed.Content.ReadFromJsonAsync<BankReviewResponse>())!;
        Assert.Equal(BankTransactionStatus.Dismissed, decision.Status);
        Assert.Null(decision.PaymentId);
        using var dismissalReplay = await client.PostAsJsonAsync(dismissRoute,
            new { action = BankReviewAction.Dismiss, reason = BankDismissReason.NotTenantReceipt });
        Assert.Equal(HttpStatusCode.OK, dismissalReplay.StatusCode);
        using var changedReason = await client.PostAsJsonAsync(dismissRoute,
            new { action = BankReviewAction.Dismiss, reason = BankDismissReason.Other });
        Assert.Equal(HttpStatusCode.Conflict, changedReason.StatusCode);
        await AssertBalances(owner, tenants, 350000, 199500, 180000);
        await using var db = postgres.CreateDatabase(owner);
        Assert.Single(await db.Payments.ToArrayAsync());
        Assert.Equal(2, await db.BankReviewDecisions.CountAsync());

        var unreviewed = await db.BankTransactions.SingleAsync(x => x.TransactionId == "TX-OTHER");
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var direct = new NpgsqlCommand("UPDATE bank_transactions SET status=3 WHERE id=@id", connection);
        direct.Parameters.AddWithValue("id", unreviewed.Id);
        var error = await Assert.ThrowsAsync<PostgresException>(() => direct.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("ck_bank_review_decision", error.ConstraintName);
    }

    [Fact]
    public async Task Reordered_overlapping_files_replay_stable_ids_without_changing_receivables()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        var account = await Account(client); var route = $"/api/v1/bank-accounts/{account}/imports";
        var a = Fixture("bank-a.csv"); var b = Fixture("bank-b.csv");
        Assert.Equal(new BankImportResponse(4, 0, 1), await Upload(client, route, a));
        Assert.Equal(new BankImportResponse(0, 5, 0), await Upload(client, route, Reordered(a)));
        Assert.Equal(new BankImportResponse(0, 4, 0),
            await Upload(client, route, Fixture("bank-overlap-only.csv")));
        Assert.Equal(new BankImportResponse(1, 4, 0), await Upload(client, route, Reordered(b)));
        Assert.Equal(new BankImportResponse(0, 5, 0), await Upload(client, route, b));
        Assert.Equal(new BankImportResponse(0, 5, 0), await Upload(client, route, a));

        await using var db = postgres.CreateDatabase(owner);
        var rows = await db.BankTransactions.AsNoTracking().ToArrayAsync();
        Assert.Equal(6, rows.Length);
        Assert.Single(rows, x => x.Status == BankTransactionStatus.Pending && x.TransactionId == "TX-104");
        Assert.Equal(5, rows.Count(x => x.Status == BankTransactionStatus.Posted));
        Assert.Equal(6, rows.Select(x => x.TransactionId).Distinct().Count());
        var payments = await db.Payments.AsNoTracking().ToArrayAsync();
        Assert.Equal(5, payments.Length);
        Assert.All(payments, payment => Assert.Single(rows, row => row.PaymentId == payment.Id));
        Assert.Equal(630000, payments.Sum(x => x.AmountCents));
        Assert.Equal(5, await db.Journals.CountAsync(x => x.SourceType == Journal.PaymentSource));
        await AssertBalances(owner, tenants, 0, 100000, 0);
    }

    [Fact]
    public async Task Simultaneous_replays_of_the_same_and_overlapping_files_post_each_receipt_once()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var clients = new ClientGroup(Enumerable.Range(0, 4).Select(_ => Client(app, owner)).ToArray());
        var account = await Account(clients.Items[0]);
        var route = $"/api/v1/bank-accounts/{account}/imports";
        var same = await Task.WhenAll(clients.Items.Select(client => Upload(client, route, Fixture("bank-a.csv"))));
        Assert.Single(same, x => x == new BankImportResponse(4, 0, 1));
        Assert.Equal(3, same.Count(x => x == new BankImportResponse(0, 5, 0)));
        var overlap = await Task.WhenAll(clients.Items.Select((client, index) => Upload(client, route,
            index % 2 == 0 ? Fixture("bank-b.csv") : Reordered(Fixture("bank-b.csv")))));
        Assert.Single(overlap, x => x == new BankImportResponse(1, 4, 0));
        Assert.Equal(3, overlap.Count(x => x == new BankImportResponse(0, 5, 0)));
        await using var db = postgres.CreateDatabase(owner);
        Assert.Equal(6, await db.BankTransactions.CountAsync());
        Assert.Equal(5, await db.Payments.CountAsync());
        Assert.Equal(5, await db.Journals.CountAsync(x => x.SourceType == Journal.PaymentSource));
        await AssertBalances(owner, tenants, 0, 100000, 0);
    }

    [Fact]
    public async Task Two_genuine_receipts_with_identical_visible_details_keep_distinct_ids_and_allocations()
    {
        var owner = Guid.NewGuid(); var tenants = await Seed(owner);
        await using var app = new ErrorApplication(includeProbes: false, connectionString: postgres.ConnectionString);
        using var client = Client(app, owner);
        var account = await Account(client); var route = $"/api/v1/bank-accounts/{account}/imports";
        var header = "transactionId,postedDate,amountCents,reference\n";
        var first = System.Text.Encoding.UTF8.GetBytes(header + "TX-LOOKALIKE-A,2026-07-23,50000,YL-002\n");
        var second = System.Text.Encoding.UTF8.GetBytes(header + "TX-LOOKALIKE-B,2026-07-23,50000,YL-002\n");
        Assert.Equal(new BankImportResponse(1, 0, 0), await Upload(client, route, first));
        Assert.Equal(new BankImportResponse(1, 0, 0), await Upload(client, route, second));
        var combined = System.Text.Encoding.UTF8.GetBytes(header +
            "TX-LOOKALIKE-B,2026-07-23,50000,YL-002\nTX-LOOKALIKE-A,2026-07-23,50000,YL-002\n");
        Assert.Equal(new BankImportResponse(0, 2, 0), await Upload(client, route, combined));
        await using var db = postgres.CreateDatabase(owner);
        var rows = await db.BankTransactions.AsNoTracking().Where(x => x.AccountId == account).ToArrayAsync();
        Assert.Equal(2, rows.Length);
        Assert.Equal(2, rows.Select(x => x.PaymentId).Distinct().Count());
        Assert.All(rows, row => Assert.Equal(BankTransactionStatus.Posted, row.Status));
        var payments = await db.Payments.AsNoTracking().Where(x => x.TenantId == tenants[1]).ToArrayAsync();
        Assert.Equal(2, payments.Length);
        Assert.Equal(100000, payments.Sum(x => x.AmountCents));
        Assert.Equal(100000, await db.PaymentAllocations.Where(x => x.TenantId == tenants[1])
            .SumAsync(x => x.AmountCents));
        Assert.Equal(2, await db.Journals.CountAsync(x => x.SourceType == Journal.PaymentSource));
        await AssertBalances(owner, tenants, 350000, 100000, 180000);
    }

    private static byte[] Reordered(byte[] csv)
    {
        var lines = System.Text.Encoding.UTF8.GetString(csv).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return System.Text.Encoding.UTF8.GetBytes(string.Join('\n', new[] { lines[0] }.Concat(lines.Skip(1).Reverse())) + "\n");
    }

    private sealed class ClientGroup(HttpClient[] items) : IDisposable
    {
        public HttpClient[] Items => items;
        public void Dispose() { foreach (var client in items) client.Dispose(); }
    }

    private async Task<Guid[]> Seed(Guid owner)
    {
        await using var db = postgres.CreateDatabase(owner);
        var property = new RentalProperty(owner, "Synthetic bank yard", "Synthetic address");
        var tenants = new[]
        {
            new Tenant(owner, "First", "Tenant", "YL-001"),
            new Tenant(owner, "Second", "Tenant", "YL-002"),
            new Tenant(owner, "Third", "Tenant", "YL-003")
        };
        var amounts = new long[] { 350000, 200000, 180000 };
        for (var index = 0; index < tenants.Length; index++)
        {
            var unit = property.AddUnit((index + 1).ToString());
            var lease = unit.AddLease(tenants[index], new(2026, 7, 1), new(2026, 7, 31), amounts[index], 0);
            db.Add(tenants[index]);
            var id = Guid.NewGuid(); var journal = Journal.CreateRent(owner, tenants[index].Id, id, new(2026, 7, 1), amounts[index]);
            db.Journals.Add(journal); db.RentCharges.Add(new RentCharge(id, lease, new(2026, 7, 1), journal.Id));
        }
        db.Add(property); await db.SaveChangesAsync();
        return tenants.Select(x => x.Id).ToArray();
    }

    private async Task AssertBalances(Guid owner, Guid[] tenants, params long[] expected)
    {
        await using var db = postgres.CreateDatabase(owner);
        for (var index = 0; index < tenants.Length; index++)
        {
            var tenant = tenants[index];
            var balance = await (from e in db.JournalEntries join j in db.Journals on e.JournalId equals j.Id
                where j.TenantId == tenant && e.Account == LedgerAccount.TenantReceivable
                select (decimal)e.DebitCents - e.CreditCents).SumAsync();
            Assert.Equal(expected[index], balance);
        }
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static async Task<Guid> Account(HttpClient client)
    {
        using var created = await client.PostAsJsonAsync("/api/v1/bank-accounts", new { label = "Synthetic operating feed" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = (await created.Content.ReadFromJsonAsync<BankAccountResponse>())!;
        Assert.Equal($"/api/v1/bank-accounts/{account.Id}", created.Headers.Location!.AbsolutePath);
        return account.Id;
    }

    private static async Task<BankImportResponse> Upload(HttpClient client, string route, byte[] bytes)
    {
        using var response = await UploadResponse(client, route, bytes);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BankImportResponse>())!;
    }

    private static async Task<HttpResponseMessage> UploadResponse(HttpClient client, string route, byte[] bytes)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(bytes), "file", "synthetic.csv");
        return await client.PostAsync(route, content);
    }

    private static HttpClient Client(ErrorApplication app, Guid owner)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(owner));
        return client;
    }
}
