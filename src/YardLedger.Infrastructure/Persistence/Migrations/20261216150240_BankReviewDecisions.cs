using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BankReviewDecisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_bank_transactions_status",
                table: "bank_transactions");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_bank_transactions_landlord_id_id",
                table: "bank_transactions",
                columns: new[] { "landlord_id", "id" });

            migrationBuilder.CreateTable(
                name: "bank_review_decisions",
                columns: table => new
                {
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<int>(type: "integer", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<int>(type: "integer", nullable: true),
                    decided_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_review_decisions", x => new { x.landlord_id, x.bank_transaction_id });
                    table.CheckConstraint("ck_bank_review_decisions_action", "(action = 1 AND tenant_id IS NOT NULL AND payment_id IS NOT NULL AND reason IS NULL) OR (action = 2 AND tenant_id IS NULL AND payment_id IS NULL AND reason IN (1, 2, 3))");
                    table.CheckConstraint("ck_bank_review_decisions_date", "decided_at_utc > TIMESTAMPTZ '0001-01-01 00:00:00+00'");
                    table.ForeignKey(
                        name: "FK_bank_review_decisions_bank_transactions_landlord_id_bank_tr~",
                        columns: x => new { x.landlord_id, x.bank_transaction_id },
                        principalTable: "bank_transactions",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bank_review_decisions_payments_landlord_id_tenant_id_paymen~",
                        columns: x => new { x.landlord_id, x.tenant_id, x.payment_id },
                        principalTable: "payments",
                        principalColumns: new[] { "landlord_id", "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_bank_transactions_status",
                table: "bank_transactions",
                sql: "(status IN (1, 3) AND tenant_id IS NULL AND payment_id IS NULL) OR (status = 2 AND tenant_id IS NOT NULL AND payment_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_bank_review_decisions_landlord_id_tenant_id_payment_id",
                table: "bank_review_decisions",
                columns: new[] { "landlord_id", "tenant_id", "payment_id" });

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.protect_bank_transaction() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                BEGIN
                    IF TG_OP = 'DELETE' OR OLD.status <> 1 OR NEW.status NOT IN (2, 3) OR
                        NEW.id IS DISTINCT FROM OLD.id OR NEW.landlord_id IS DISTINCT FROM OLD.landlord_id OR
                        NEW.account_id IS DISTINCT FROM OLD.account_id OR NEW.transaction_id IS DISTINCT FROM OLD.transaction_id OR
                        NEW.posted_date IS DISTINCT FROM OLD.posted_date OR NEW.amount_cents IS DISTINCT FROM OLD.amount_cents OR
                        NEW.reference IS DISTINCT FROM OLD.reference OR NEW.has_bank_id IS DISTINCT FROM OLD.has_bank_id THEN
                        RAISE EXCEPTION 'Bank transaction is immutable'
                            USING ERRCODE = '23514', CONSTRAINT = 'ck_bank_transaction_immutable';
                    END IF;
                    RETURN NEW;
                END $body$;
                CREATE FUNCTION public.check_bank_review_decision() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                DECLARE r record; d record;
                BEGIN
                    IF TG_TABLE_NAME = 'bank_transactions' THEN
                        IF TG_OP = 'INSERT' AND NEW.status <> 3 THEN RETURN NULL; END IF;
                        SELECT * INTO r FROM public.bank_transactions WHERE landlord_id = NEW.landlord_id AND id = NEW.id;
                    ELSE
                        SELECT * INTO r FROM public.bank_transactions WHERE landlord_id = NEW.landlord_id AND id = NEW.bank_transaction_id;
                    END IF;
                    SELECT * INTO d FROM public.bank_review_decisions WHERE landlord_id = r.landlord_id AND bank_transaction_id = r.id;
                    IF d.bank_transaction_id IS NULL OR
                        (r.status = 2 AND (d.action <> 1 OR d.tenant_id IS DISTINCT FROM r.tenant_id OR
                            d.payment_id IS DISTINCT FROM r.payment_id)) OR
                        (r.status = 3 AND d.action <> 2) OR r.status NOT IN (2, 3) THEN
                        RAISE EXCEPTION 'Bank review decision does not match the transaction'
                            USING ERRCODE = '23514', CONSTRAINT = 'ck_bank_review_decision';
                    END IF;
                    RETURN NULL;
                END $body$;
                CREATE CONSTRAINT TRIGGER ck_bank_review_row AFTER INSERT OR UPDATE ON public.bank_transactions
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_bank_review_decision();
                CREATE CONSTRAINT TRIGGER ck_bank_review_decision AFTER INSERT ON public.bank_review_decisions
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_bank_review_decision();
                CREATE TRIGGER tr_bank_review_decisions_immutable BEFORE UPDATE OR DELETE ON public.bank_review_decisions
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_bank_review_decisions_no_truncate BEFORE TRUNCATE ON public.bank_review_decisions
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER ck_bank_review_row ON public.bank_transactions;
                DROP TRIGGER ck_bank_review_decision ON public.bank_review_decisions;
                DROP FUNCTION public.check_bank_review_decision();
                CREATE OR REPLACE FUNCTION public.protect_bank_transaction() RETURNS trigger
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
                """);
            migrationBuilder.DropTable(
                name: "bank_review_decisions");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_bank_transactions_landlord_id_id",
                table: "bank_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bank_transactions_status",
                table: "bank_transactions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bank_transactions_status",
                table: "bank_transactions",
                sql: "(status = 1 AND tenant_id IS NULL AND payment_id IS NULL) OR (status = 2 AND tenant_id IS NOT NULL AND payment_id IS NOT NULL)");
        }
    }
}
