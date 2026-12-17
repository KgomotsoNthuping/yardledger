using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MonthlyRentCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.CreateTable(
                name: "rent_charges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lease_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rent_charges", x => x.id);
                    table.CheckConstraint("ck_rent_charges_amount", "amount_cents > 0");
                    table.CheckConstraint("ck_rent_charges_month", "extract(day from month) = 1");
                    table.ForeignKey(
                        name: "FK_rent_charges_journals_landlord_id_journal_id",
                        columns: x => new { x.landlord_id, x.journal_id },
                        principalTable: "journals",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rent_charges_leases_lease_id",
                        column: x => x.lease_id,
                        principalTable: "leases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "(source_type IN ('manual', 'rent') AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");

            migrationBuilder.CreateIndex(
                name: "IX_rent_charges_landlord_id_journal_id",
                table: "rent_charges",
                columns: new[] { "landlord_id", "journal_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rent_charges_landlord_id_lease_id_month",
                table: "rent_charges",
                columns: new[] { "landlord_id", "lease_id", "month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rent_charges_lease_id",
                table: "rent_charges",
                column: "lease_id");

            migrationBuilder.Sql("""
                CREATE FUNCTION public.check_rent_charge() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                DECLARE target uuid; charge record; journal record; lease_record record;
                BEGIN
                    IF TG_TABLE_NAME = 'rent_charges' THEN target := NEW.journal_id;
                    ELSIF TG_TABLE_NAME = 'journals' THEN target := NEW.id;
                    ELSE target := NEW.journal_id;
                    END IF;
                    SELECT * INTO journal FROM public.journals WHERE id = target AND source_type = 'rent';
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    SELECT * INTO charge FROM public.rent_charges WHERE journal_id = target;
                    SELECT * INTO lease_record FROM public.leases WHERE id = charge.lease_id;
                    IF charge.id IS NULL OR lease_record.id IS NULL OR
                       charge.landlord_id IS DISTINCT FROM journal.landlord_id OR
                       lease_record.landlord_id IS DISTINCT FROM journal.landlord_id OR
                       charge.tenant_id IS DISTINCT FROM journal.tenant_id OR
                       lease_record.tenant_id IS DISTINCT FROM journal.tenant_id OR
                       charge.month IS DISTINCT FROM journal.posting_date OR
                       charge.amount_cents IS DISTINCT FROM lease_record.monthly_rent_cents OR
                       journal.source_id IS DISTINCT FROM charge.id OR
                       charge.month < lease_record.start_date OR
                       (lease_record.end_date IS NOT NULL AND charge.month > lease_record.end_date) OR
                       (SELECT count(*) FROM public.journal_entries WHERE journal_id = target) <> 2 OR
                       NOT EXISTS (SELECT 1 FROM public.journal_entries WHERE journal_id = target AND account = 1100 AND debit_cents = charge.amount_cents AND credit_cents = 0) OR
                       NOT EXISTS (SELECT 1 FROM public.journal_entries WHERE journal_id = target AND account = 4000 AND credit_cents = charge.amount_cents AND debit_cents = 0) THEN
                        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Rent charge and journal must agree.',
                            CONSTRAINT = 'ck_rent_charges_journal';
                    END IF;
                    RETURN NULL;
                END;
                $$;
                CREATE CONSTRAINT TRIGGER ck_rent_journal AFTER INSERT ON public.journals
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_rent_charge();
                CREATE CONSTRAINT TRIGGER ck_rent_charge AFTER INSERT ON public.rent_charges
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_rent_charge();
                CREATE CONSTRAINT TRIGGER ck_rent_entries AFTER INSERT ON public.journal_entries
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_rent_charge();
                CREATE TRIGGER tr_rent_charges_immutable BEFORE UPDATE OR DELETE ON public.rent_charges
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_rent_charges_no_truncate BEFORE TRUNCATE ON public.rent_charges
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER ck_rent_entries ON public.journal_entries;
                DROP TRIGGER ck_rent_journal ON public.journals;
                DROP TRIGGER ck_rent_charge ON public.rent_charges;
                DROP FUNCTION public.check_rent_charge();
                """);
            migrationBuilder.DropTable(
                name: "rent_charges");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "(source_type = 'manual' AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");
        }
    }
}
