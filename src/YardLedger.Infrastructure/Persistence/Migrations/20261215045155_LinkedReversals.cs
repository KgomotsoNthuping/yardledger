using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkedReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.AddColumn<Guid>(
                name: "reverses_journal_id",
                table: "journals",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_journals_landlord_id_reverses_journal_id",
                table: "journals",
                columns: new[] { "landlord_id", "reverses_journal_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "(source_type = 'manual' AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");

            migrationBuilder.AddForeignKey(
                name: "FK_journals_journals_landlord_id_reverses_journal_id",
                table: "journals",
                columns: new[] { "landlord_id", "reverses_journal_id" },
                principalTable: "journals",
                principalColumns: new[] { "landlord_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE FUNCTION public.check_journal_reversal() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                DECLARE target uuid; reversal record; original record;
                BEGIN
                    IF TG_TABLE_NAME = 'journals' THEN target := NEW.id;
                    ELSE target := NEW.journal_id;
                    END IF;
                    SELECT * INTO reversal FROM public.journals WHERE id = target AND source_type = 'reversal';
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    SELECT * INTO original FROM public.journals WHERE id = reversal.reverses_journal_id;
                    IF original.source_type IS DISTINCT FROM 'manual' OR
                       original.landlord_id IS DISTINCT FROM reversal.landlord_id OR
                       original.tenant_id IS DISTINCT FROM reversal.tenant_id OR
                       reversal.posting_date < original.posting_date OR
                       EXISTS (
                         (SELECT account, debit_cents, credit_cents FROM public.journal_entries WHERE journal_id = target
                          EXCEPT ALL
                          SELECT account, credit_cents, debit_cents FROM public.journal_entries WHERE journal_id = original.id)
                         UNION ALL
                         (SELECT account, credit_cents, debit_cents FROM public.journal_entries WHERE journal_id = original.id
                          EXCEPT ALL
                          SELECT account, debit_cents, credit_cents FROM public.journal_entries WHERE journal_id = target)
                       ) THEN
                        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Journal reversal must mirror the original.',
                            CONSTRAINT = 'ck_journals_reversal';
                    END IF;
                    RETURN NULL;
                END;
                $$;
                CREATE CONSTRAINT TRIGGER ck_journals_reversal AFTER INSERT ON public.journals
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_journal_reversal();
                CREATE CONSTRAINT TRIGGER ck_journal_entries_reversal AFTER INSERT ON public.journal_entries
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_journal_reversal();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER ck_journal_entries_reversal ON public.journal_entries;
                DROP TRIGGER ck_journals_reversal ON public.journals;
                DROP FUNCTION public.check_journal_reversal();
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_journals_journals_landlord_id_reverses_journal_id",
                table: "journals");

            migrationBuilder.DropIndex(
                name: "IX_journals_landlord_id_reverses_journal_id",
                table: "journals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "reverses_journal_id",
                table: "journals");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "source_type = 'manual'");
        }
    }
}
