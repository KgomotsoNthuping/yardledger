using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PaymentAllocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.DropIndex(
                name: "IX_electricity_charges_landlord_id_tenant_id",
                table: "electricity_charges");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_rent_charges_landlord_id_tenant_id_id",
                table: "rent_charges",
                columns: new[] { "landlord_id", "tenant_id", "id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_electricity_charges_landlord_id_tenant_id_id",
                table: "electricity_charges",
                columns: new[] { "landlord_id", "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    method = table.Column<int>(type: "integer", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments", x => new { x.landlord_id, x.id });
                    table.UniqueConstraint("AK_payments_landlord_id_tenant_id_id", x => new { x.landlord_id, x.tenant_id, x.id });
                    table.CheckConstraint("ck_payments_amount", "amount_cents > 0");
                    table.CheckConstraint("ck_payments_method", "method IN (1, 2)");
                    table.ForeignKey(
                        name: "FK_payments_journals_landlord_id_journal_id",
                        columns: x => new { x.landlord_id, x.journal_id },
                        principalTable: "journals",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payments_tenants_landlord_id_tenant_id",
                        columns: x => new { x.landlord_id, x.tenant_id },
                        principalTable: "tenants",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_allocations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rent_charge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    electricity_charge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_allocations", x => x.id);
                    table.CheckConstraint("ck_payment_allocations_amount", "amount_cents > 0");
                    table.CheckConstraint("ck_payment_allocations_target", "(rent_charge_id IS NULL) <> (electricity_charge_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_payment_allocations_electricity_charges_landlord_id_tenant_~",
                        columns: x => new { x.landlord_id, x.tenant_id, x.electricity_charge_id },
                        principalTable: "electricity_charges",
                        principalColumns: new[] { "landlord_id", "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_allocations_payments_landlord_id_tenant_id_payment_~",
                        columns: x => new { x.landlord_id, x.tenant_id, x.payment_id },
                        principalTable: "payments",
                        principalColumns: new[] { "landlord_id", "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payment_allocations_rent_charges_landlord_id_tenant_id_rent~",
                        columns: x => new { x.landlord_id, x.tenant_id, x.rent_charge_id },
                        principalTable: "rent_charges",
                        principalColumns: new[] { "landlord_id", "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "(source_type IN ('manual', 'rent', 'electricity', 'payment') AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_landlord_id_payment_id_electricity_char~",
                table: "payment_allocations",
                columns: new[] { "landlord_id", "payment_id", "electricity_charge_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_landlord_id_payment_id_rent_charge_id",
                table: "payment_allocations",
                columns: new[] { "landlord_id", "payment_id", "rent_charge_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_landlord_id_tenant_id_electricity_charg~",
                table: "payment_allocations",
                columns: new[] { "landlord_id", "tenant_id", "electricity_charge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_landlord_id_tenant_id_payment_id",
                table: "payment_allocations",
                columns: new[] { "landlord_id", "tenant_id", "payment_id" });

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_landlord_id_tenant_id_rent_charge_id",
                table: "payment_allocations",
                columns: new[] { "landlord_id", "tenant_id", "rent_charge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_payments_landlord_id_journal_id",
                table: "payments",
                columns: new[] { "landlord_id", "journal_id" },
                unique: true);

            migrationBuilder.Sql("""
                CREATE FUNCTION public.check_payment_posting() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                DECLARE p record; j record; debit_count int; credit_count int;
                BEGIN
                    IF TG_TABLE_NAME = 'payments' THEN
                        SELECT * INTO p FROM public.payments WHERE landlord_id = NEW.landlord_id AND id = NEW.id;
                    ELSIF TG_TABLE_NAME = 'journals' THEN
                        IF NEW.source_type <> 'payment' THEN RETURN NULL; END IF;
                        SELECT * INTO p FROM public.payments WHERE landlord_id = NEW.landlord_id AND journal_id = NEW.id;
                    ELSE
                        SELECT * INTO j FROM public.journals WHERE id = NEW.journal_id;
                        IF j.source_type <> 'payment' THEN RETURN NULL; END IF;
                        SELECT * INTO p FROM public.payments WHERE landlord_id = j.landlord_id AND journal_id = j.id;
                    END IF;
                    IF p.id IS NULL THEN
                        RAISE EXCEPTION 'Payment journal is incomplete' USING ERRCODE = '23514', CONSTRAINT = 'ck_payment_posting';
                    END IF;
                    SELECT * INTO j FROM public.journals WHERE landlord_id = p.landlord_id AND id = p.journal_id;
                    SELECT count(*) FILTER (WHERE account = CASE WHEN p.method = 2 THEN 1010 ELSE 1000 END
                        AND debit_cents = p.amount_cents AND credit_cents = 0),
                        count(*) FILTER (WHERE account = 1100 AND debit_cents = 0 AND credit_cents = p.amount_cents)
                    INTO debit_count, credit_count FROM public.journal_entries WHERE journal_id = p.journal_id;
                    IF j.source_type IS DISTINCT FROM 'payment' OR j.source_id IS DISTINCT FROM p.id OR
                        j.tenant_id IS DISTINCT FROM p.tenant_id OR j.landlord_id IS DISTINCT FROM p.landlord_id OR
                        j.posting_date IS DISTINCT FROM p.payment_date OR debit_count <> 1 OR credit_count <> 1 OR
                        (SELECT count(*) FROM public.journal_entries WHERE journal_id = p.journal_id) <> 2 THEN
                        RAISE EXCEPTION 'Payment journal does not match payment' USING ERRCODE = '23514', CONSTRAINT = 'ck_payment_posting';
                    END IF;
                    RETURN NULL;
                END $body$;
                CREATE FUNCTION public.lock_payment_allocation() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                BEGIN
                    PERFORM pg_advisory_xact_lock(hashtextextended(replace(NEW.landlord_id::text,'-','') || replace(NEW.tenant_id::text,'-',''), 0));
                    RETURN NEW;
                END $body$;
                CREATE FUNCTION public.check_payment_allocation() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                DECLARE a record; p record; charge_amount bigint; charge_date date; total numeric;
                BEGIN
                    IF TG_TABLE_NAME = 'payments' THEN
                        SELECT * INTO p FROM public.payments WHERE landlord_id = NEW.landlord_id AND id = NEW.id;
                        SELECT coalesce(sum(amount_cents), 0) INTO total FROM public.payment_allocations WHERE landlord_id = p.landlord_id AND payment_id = p.id;
                        IF total > p.amount_cents THEN
                            RAISE EXCEPTION 'Payment is overallocated' USING ERRCODE = '23514', CONSTRAINT = 'ck_payment_allocation';
                        END IF;
                        RETURN NULL;
                    END IF;
                    SELECT * INTO a FROM public.payment_allocations WHERE id = NEW.id;
                    SELECT * INTO p FROM public.payments WHERE landlord_id = a.landlord_id AND id = a.payment_id;
                    SELECT coalesce(sum(amount_cents), 0) INTO total FROM public.payment_allocations WHERE landlord_id = p.landlord_id AND payment_id = p.id;
                    IF total > p.amount_cents THEN
                        RAISE EXCEPTION 'Payment is overallocated' USING ERRCODE = '23514', CONSTRAINT = 'ck_payment_allocation';
                    END IF;
                    IF a.rent_charge_id IS NOT NULL THEN
                        SELECT amount_cents, month INTO charge_amount, charge_date FROM public.rent_charges WHERE id = a.rent_charge_id;
                        SELECT coalesce(sum(amount_cents), 0) INTO total FROM public.payment_allocations WHERE landlord_id = a.landlord_id AND rent_charge_id = a.rent_charge_id;
                    ELSE
                        SELECT c.amount_cents, r.reading_date INTO charge_amount, charge_date
                        FROM public.electricity_charges c JOIN public.meter_readings r ON r.id = c.current_reading_id
                        WHERE c.id = a.electricity_charge_id;
                        SELECT coalesce(sum(amount_cents), 0) INTO total FROM public.payment_allocations WHERE landlord_id = a.landlord_id AND electricity_charge_id = a.electricity_charge_id;
                    END IF;
                    IF total > charge_amount OR charge_date > p.payment_date THEN
                        RAISE EXCEPTION 'Charge is overallocated or dated after payment' USING ERRCODE = '23514', CONSTRAINT = 'ck_payment_allocation';
                    END IF;
                    RETURN NULL;
                END $body$;
                CREATE CONSTRAINT TRIGGER ck_payment_journal AFTER INSERT ON public.journals
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_payment_posting();
                CREATE CONSTRAINT TRIGGER ck_payment_entry AFTER INSERT ON public.journal_entries
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_payment_posting();
                CREATE CONSTRAINT TRIGGER ck_payment_record AFTER INSERT ON public.payments
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_payment_posting();
                CREATE TRIGGER tr_payment_allocation_lock BEFORE INSERT ON public.payment_allocations
                    FOR EACH ROW EXECUTE FUNCTION public.lock_payment_allocation();
                CREATE CONSTRAINT TRIGGER ck_payment_allocation AFTER INSERT ON public.payment_allocations
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_payment_allocation();
                CREATE CONSTRAINT TRIGGER ck_payment_allocation_record AFTER INSERT ON public.payments
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_payment_allocation();
                CREATE TRIGGER tr_payments_immutable BEFORE UPDATE OR DELETE ON public.payments
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_payment_allocations_immutable BEFORE UPDATE OR DELETE ON public.payment_allocations
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_payments_no_truncate BEFORE TRUNCATE ON public.payments
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_payment_allocations_no_truncate BEFORE TRUNCATE ON public.payment_allocations
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER ck_payment_journal ON public.journals;
                DROP TRIGGER ck_payment_entry ON public.journal_entries;
                DROP FUNCTION public.check_payment_posting();
                DROP FUNCTION public.check_payment_allocation();
                DROP FUNCTION public.lock_payment_allocation();
                """);
            migrationBuilder.DropTable(
                name: "payment_allocations");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_rent_charges_landlord_id_tenant_id_id",
                table: "rent_charges");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_electricity_charges_landlord_id_tenant_id_id",
                table: "electricity_charges");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "(source_type IN ('manual', 'rent', 'electricity') AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");

            migrationBuilder.CreateIndex(
                name: "IX_electricity_charges_landlord_id_tenant_id",
                table: "electricity_charges",
                columns: new[] { "landlord_id", "tenant_id" });
        }
    }
}
