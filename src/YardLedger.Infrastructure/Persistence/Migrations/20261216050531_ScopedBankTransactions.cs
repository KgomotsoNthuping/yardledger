using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScopedBankTransactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bank_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_accounts", x => x.id);
                    table.UniqueConstraint("AK_bank_accounts_landlord_id_id", x => new { x.landlord_id, x.id });
                    table.CheckConstraint("ck_bank_accounts_label", "btrim(label) <> ''");
                });

            migrationBuilder.CreateTable(
                name: "bank_transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_id = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    posted_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    reference = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    has_bank_id = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_transactions", x => x.id);
                    table.CheckConstraint("ck_bank_transactions_status", "(status = 1 AND tenant_id IS NULL AND payment_id IS NULL) OR (status = 2 AND tenant_id IS NOT NULL AND payment_id IS NOT NULL)");
                    table.CheckConstraint("ck_bank_transactions_values", "posted_date > DATE '0001-01-01' AND amount_cents > 0 AND btrim(transaction_id) <> '' AND length(transaction_id) <= 160 AND length(reference) <= 256 AND ((has_bank_id AND transaction_id NOT LIKE 'MISSING:%') OR (NOT has_bank_id AND transaction_id LIKE 'MISSING:%'))");
                    table.ForeignKey(
                        name: "FK_bank_transactions_bank_accounts_landlord_id_account_id",
                        columns: x => new { x.landlord_id, x.account_id },
                        principalTable: "bank_accounts",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bank_transactions_payments_landlord_id_tenant_id_payment_id",
                        columns: x => new { x.landlord_id, x.tenant_id, x.payment_id },
                        principalTable: "payments",
                        principalColumns: new[] { "landlord_id", "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bank_transactions_landlord_id_account_id_transaction_id",
                table: "bank_transactions",
                columns: new[] { "landlord_id", "account_id", "transaction_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bank_transactions_landlord_id_payment_id",
                table: "bank_transactions",
                columns: new[] { "landlord_id", "payment_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bank_transactions_landlord_id_tenant_id_payment_id",
                table: "bank_transactions",
                columns: new[] { "landlord_id", "tenant_id", "payment_id" });

            migrationBuilder.Sql("""
                CREATE FUNCTION public.check_bank_transaction_posted() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                DECLARE p record;
                BEGIN
                    IF NEW.status <> 2 THEN RETURN NULL; END IF;
                    SELECT * INTO p FROM public.payments WHERE landlord_id = NEW.landlord_id
                        AND tenant_id = NEW.tenant_id AND id = NEW.payment_id;
                    IF p.id IS NULL OR p.method IS DISTINCT FROM 2 OR p.payment_date IS DISTINCT FROM NEW.posted_date OR
                        p.amount_cents IS DISTINCT FROM NEW.amount_cents THEN
                        RAISE EXCEPTION 'Bank posting does not match the payment'
                            USING ERRCODE = '23514', CONSTRAINT = 'ck_bank_transaction_posting';
                    END IF;
                    RETURN NULL;
                END $body$;
                CREATE FUNCTION public.protect_bank_transaction() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                BEGIN
                    IF TG_OP = 'DELETE' OR OLD.status <> 1 OR NEW.status <> 2 OR
                        NEW.id IS DISTINCT FROM OLD.id OR NEW.landlord_id IS DISTINCT FROM OLD.landlord_id OR
                        NEW.account_id IS DISTINCT FROM OLD.account_id OR NEW.transaction_id IS DISTINCT FROM OLD.transaction_id OR
                        NEW.posted_date IS DISTINCT FROM OLD.posted_date OR NEW.amount_cents IS DISTINCT FROM OLD.amount_cents OR
                        NEW.reference IS DISTINCT FROM OLD.reference OR NEW.has_bank_id IS DISTINCT FROM OLD.has_bank_id THEN
                        RAISE EXCEPTION 'Bank transaction is immutable'
                            USING ERRCODE = '23514', CONSTRAINT = 'ck_bank_transaction_immutable';
                    END IF;
                    RETURN NEW;
                END $body$;
                CREATE CONSTRAINT TRIGGER ck_bank_transaction_posting AFTER INSERT OR UPDATE ON public.bank_transactions
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_bank_transaction_posted();
                CREATE TRIGGER tr_bank_transaction_update BEFORE UPDATE OR DELETE ON public.bank_transactions
                    FOR EACH ROW EXECUTE FUNCTION public.protect_bank_transaction();
                CREATE TRIGGER tr_bank_transaction_no_truncate BEFORE TRUNCATE ON public.bank_transactions
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_bank_account_immutable BEFORE UPDATE OR DELETE ON public.bank_accounts
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_bank_account_no_truncate BEFORE TRUNCATE ON public.bank_accounts
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION public.check_bank_transaction_posted() CASCADE;
                DROP FUNCTION public.protect_bank_transaction() CASCADE;
                """);
            migrationBuilder.DropTable(
                name: "bank_transactions");

            migrationBuilder.DropTable(
                name: "bank_accounts");
        }
    }
}
