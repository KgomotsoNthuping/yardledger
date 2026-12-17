using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BalancedJournals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "journals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_journals", x => x.id);
                    table.UniqueConstraint("AK_journals_landlord_id_id", x => new { x.landlord_id, x.id });
                    table.CheckConstraint("ck_journals_date", "posting_date > DATE '0001-01-01' AND posting_date <= DATE '9999-12-31'");
                    table.CheckConstraint("ck_journals_identifiers", "id <> '00000000-0000-0000-0000-000000000000'::uuid AND landlord_id <> '00000000-0000-0000-0000-000000000000'::uuid AND source_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_journals_source", "source_type = 'manual'");
                    table.ForeignKey(
                        name: "FK_journals_tenants_landlord_id_tenant_id",
                        columns: x => new { x.landlord_id, x.tenant_id },
                        principalTable: "tenants",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "journal_entries",
                columns: table => new
                {
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account = table.Column<int>(type: "integer", nullable: false),
                    debit_cents = table.Column<long>(type: "bigint", nullable: false),
                    credit_cents = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_journal_entries", x => new { x.journal_id, x.line_number });
                    table.CheckConstraint("ck_journal_entries_account", "account IN (1000, 1010, 1100, 2000, 3000, 4000, 4100)");
                    table.CheckConstraint("ck_journal_entries_amount", "(debit_cents > 0 AND credit_cents = 0) OR (credit_cents > 0 AND debit_cents = 0)");
                    table.CheckConstraint("ck_journal_entries_line", "line_number BETWEEN 1 AND 100");
                    table.ForeignKey(
                        name: "FK_journal_entries_journals_landlord_id_journal_id",
                        columns: x => new { x.landlord_id, x.journal_id },
                        principalTable: "journals",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_journal_entries_landlord_id_journal_id",
                table: "journal_entries",
                columns: new[] { "landlord_id", "journal_id" });

            migrationBuilder.CreateIndex(
                name: "IX_journals_landlord_id_source_type_source_id",
                table: "journals",
                columns: new[] { "landlord_id", "source_type", "source_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_journals_landlord_id_tenant_id_posting_date",
                table: "journals",
                columns: new[] { "landlord_id", "tenant_id", "posting_date" });

            migrationBuilder.Sql("""
                ALTER TABLE public.journals ADD COLUMN creation_transaction xid8 NOT NULL;

                CREATE FUNCTION public.stamp_journal_transaction() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                BEGIN
                    NEW.creation_transaction := pg_current_xact_id();
                    RETURN NEW;
                END;
                $$;

                CREATE FUNCTION public.guard_journal_entry_insert() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                DECLARE creator xid8;
                BEGIN
                    SELECT creation_transaction INTO creator FROM public.journals
                    WHERE id = NEW.journal_id AND landlord_id = NEW.landlord_id;
                    IF NOT FOUND THEN
                        RAISE EXCEPTION USING ERRCODE = '23503', MESSAGE = 'Journal owner link is invalid.';
                    END IF;
                    IF creator <> pg_current_xact_id() THEN
                        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Posted journals are immutable.',
                            CONSTRAINT = 'ck_journals_immutable';
                    END IF;
                    RETURN NEW;
                END;
                $$;

                CREATE FUNCTION public.reject_ledger_mutation() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                BEGIN
                    RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Posted journals are immutable.',
                        CONSTRAINT = 'ck_journals_immutable';
                END;
                $$;

                CREATE FUNCTION public.check_journal_balance() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                DECLARE target uuid; line_count bigint; debits numeric; credits numeric;
                BEGIN
                    IF TG_TABLE_NAME = 'journals' THEN target := NEW.id;
                    ELSE target := NEW.journal_id;
                    END IF;
                    SELECT count(*), coalesce(sum(debit_cents::numeric), 0), coalesce(sum(credit_cents::numeric), 0)
                    INTO line_count, debits, credits FROM public.journal_entries WHERE journal_id = target;
                    IF line_count < 2 OR line_count > 100 OR debits <> credits OR debits > 9223372036854775807 THEN
                        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Journal must be complete and balanced.',
                            CONSTRAINT = 'ck_journals_balanced';
                    END IF;
                    RETURN NULL;
                END;
                $$;

                CREATE TRIGGER tr_journals_creation BEFORE INSERT ON public.journals
                    FOR EACH ROW EXECUTE FUNCTION public.stamp_journal_transaction();
                CREATE TRIGGER tr_journal_entries_creation BEFORE INSERT ON public.journal_entries
                    FOR EACH ROW EXECUTE FUNCTION public.guard_journal_entry_insert();
                CREATE TRIGGER tr_journals_immutable BEFORE UPDATE OR DELETE ON public.journals
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_journal_entries_immutable BEFORE UPDATE OR DELETE ON public.journal_entries
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_journals_no_truncate BEFORE TRUNCATE ON public.journals
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_journal_entries_no_truncate BEFORE TRUNCATE ON public.journal_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE CONSTRAINT TRIGGER ck_journals_balanced AFTER INSERT ON public.journals
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_journal_balance();
                CREATE CONSTRAINT TRIGGER ck_journal_entries_balanced AFTER INSERT ON public.journal_entries
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_journal_balance();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "journal_entries");

            migrationBuilder.DropTable(
                name: "journals");

            migrationBuilder.Sql("""
                DROP FUNCTION public.check_journal_balance();
                DROP FUNCTION public.reject_ledger_mutation();
                DROP FUNCTION public.guard_journal_entry_insert();
                DROP FUNCTION public.stamp_journal_transaction();
                """);
        }
    }
}
