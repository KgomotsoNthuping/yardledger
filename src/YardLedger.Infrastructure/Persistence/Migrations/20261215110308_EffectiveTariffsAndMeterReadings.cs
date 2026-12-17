using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EffectiveTariffsAndMeterReadings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.CreateTable(
                name: "meter_readings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reading_date = table.Column<DateOnly>(type: "date", nullable: false),
                    cumulative_wh = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meter_readings", x => x.id);
                    table.UniqueConstraint("AK_meter_readings_landlord_id_id", x => new { x.landlord_id, x.id });
                    table.CheckConstraint("ck_meter_readings_values", "reading_date > DATE '0001-01-01' AND cumulative_wh >= 0");
                    table.ForeignKey(
                        name: "FK_meter_readings_units_landlord_id_unit_id",
                        columns: x => new { x.landlord_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tariffs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    block_threshold_wh = table.Column<long>(type: "bigint", nullable: false),
                    first_block_cents_per_kwh = table.Column<long>(type: "bigint", nullable: false),
                    second_block_cents_per_kwh = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tariffs", x => x.id);
                    table.CheckConstraint("ck_tariffs_values", "effective_from > DATE '0001-01-01' AND block_threshold_wh > 0 AND first_block_cents_per_kwh > 0 AND second_block_cents_per_kwh > 0");
                });

            migrationBuilder.CreateTable(
                name: "electricity_charges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_reading_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current_reading_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    usage_wh = table.Column<long>(type: "bigint", nullable: false),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_electricity_charges", x => x.id);
                    table.UniqueConstraint("AK_electricity_charges_landlord_id_id", x => new { x.landlord_id, x.id });
                    table.CheckConstraint("ck_electricity_charges_values", "usage_wh > 0 AND amount_cents > 0 AND previous_reading_id <> current_reading_id");
                    table.ForeignKey(
                        name: "FK_electricity_charges_journals_landlord_id_journal_id",
                        columns: x => new { x.landlord_id, x.journal_id },
                        principalTable: "journals",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electricity_charges_meter_readings_landlord_id_current_read~",
                        columns: x => new { x.landlord_id, x.current_reading_id },
                        principalTable: "meter_readings",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electricity_charges_meter_readings_landlord_id_previous_rea~",
                        columns: x => new { x.landlord_id, x.previous_reading_id },
                        principalTable: "meter_readings",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electricity_charges_tenants_landlord_id_tenant_id",
                        columns: x => new { x.landlord_id, x.tenant_id },
                        principalTable: "tenants",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electricity_charges_units_landlord_id_unit_id",
                        columns: x => new { x.landlord_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "meter_usage_days",
                columns: table => new
                {
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    usage_date = table.Column<DateOnly>(type: "date", nullable: false),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    usage_wh = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meter_usage_days", x => new { x.landlord_id, x.unit_id, x.usage_date });
                    table.CheckConstraint("ck_meter_usage_days_values", "usage_date > DATE '0001-01-01' AND usage_wh >= 0");
                    table.ForeignKey(
                        name: "FK_meter_usage_days_electricity_charges_landlord_id_charge_id",
                        columns: x => new { x.landlord_id, x.charge_id },
                        principalTable: "electricity_charges",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "(source_type IN ('manual', 'rent', 'electricity') AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");

            migrationBuilder.CreateIndex(
                name: "IX_electricity_charges_landlord_id_current_reading_id",
                table: "electricity_charges",
                columns: new[] { "landlord_id", "current_reading_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_electricity_charges_landlord_id_journal_id",
                table: "electricity_charges",
                columns: new[] { "landlord_id", "journal_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_electricity_charges_landlord_id_previous_reading_id",
                table: "electricity_charges",
                columns: new[] { "landlord_id", "previous_reading_id" });

            migrationBuilder.CreateIndex(
                name: "IX_electricity_charges_landlord_id_tenant_id",
                table: "electricity_charges",
                columns: new[] { "landlord_id", "tenant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_electricity_charges_landlord_id_unit_id",
                table: "electricity_charges",
                columns: new[] { "landlord_id", "unit_id" });

            migrationBuilder.CreateIndex(
                name: "IX_meter_readings_landlord_id_unit_id_reading_date",
                table: "meter_readings",
                columns: new[] { "landlord_id", "unit_id", "reading_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_meter_usage_days_landlord_id_charge_id",
                table: "meter_usage_days",
                columns: new[] { "landlord_id", "charge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tariffs_landlord_id_effective_from",
                table: "tariffs",
                columns: new[] { "landlord_id", "effective_from" },
                unique: true);

            migrationBuilder.Sql("""
                CREATE FUNCTION public.check_electricity_posting() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                DECLARE target uuid; charge record; journal record; previous_reading record;
                        current_reading record; day_count bigint; total_wh numeric;
                BEGIN
                    IF TG_TABLE_NAME = 'electricity_charges' THEN target := NEW.journal_id;
                    ELSIF TG_TABLE_NAME = 'meter_usage_days' THEN
                        SELECT journal_id INTO target FROM public.electricity_charges WHERE id = NEW.charge_id;
                    ELSIF TG_TABLE_NAME = 'journals' THEN target := NEW.id;
                    ELSE target := NEW.journal_id;
                    END IF;
                    SELECT * INTO journal FROM public.journals WHERE id = target AND source_type = 'electricity';
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    SELECT * INTO charge FROM public.electricity_charges WHERE journal_id = target;
                    SELECT * INTO previous_reading FROM public.meter_readings WHERE id = charge.previous_reading_id;
                    SELECT * INTO current_reading FROM public.meter_readings WHERE id = charge.current_reading_id;
                    SELECT count(*), coalesce(sum(usage_wh::numeric), 0) INTO day_count, total_wh
                    FROM public.meter_usage_days WHERE charge_id = charge.id;
                    IF charge.id IS NULL OR previous_reading.id IS NULL OR current_reading.id IS NULL OR
                       charge.landlord_id IS DISTINCT FROM journal.landlord_id OR
                       charge.tenant_id IS DISTINCT FROM journal.tenant_id OR
                       charge.unit_id IS DISTINCT FROM previous_reading.unit_id OR
                       charge.unit_id IS DISTINCT FROM current_reading.unit_id OR
                       journal.source_id IS DISTINCT FROM current_reading.id OR
                       journal.posting_date IS DISTINCT FROM current_reading.reading_date OR
                       previous_reading.reading_date >= current_reading.reading_date OR
                       previous_reading.cumulative_wh >= current_reading.cumulative_wh OR
                       charge.usage_wh::numeric <> current_reading.cumulative_wh::numeric - previous_reading.cumulative_wh::numeric OR
                       day_count <> current_reading.reading_date - previous_reading.reading_date OR
                       total_wh <> charge.usage_wh OR
                       EXISTS (SELECT 1 FROM public.meter_usage_days d WHERE d.charge_id = charge.id AND
                           (d.unit_id <> charge.unit_id OR d.usage_date < previous_reading.reading_date OR d.usage_date >= current_reading.reading_date)) OR
                       NOT EXISTS (SELECT 1 FROM public.leases l WHERE l.unit_id = charge.unit_id AND l.landlord_id = charge.landlord_id AND
                           l.tenant_id = charge.tenant_id AND l.start_date <= previous_reading.reading_date AND
                           (l.end_date IS NULL OR l.end_date >= current_reading.reading_date - 1)) OR
                       (SELECT count(*) FROM public.journal_entries WHERE journal_id = target) <> 2 OR
                       NOT EXISTS (SELECT 1 FROM public.journal_entries WHERE journal_id = target AND account = 1100 AND debit_cents = charge.amount_cents AND credit_cents = 0) OR
                       NOT EXISTS (SELECT 1 FROM public.journal_entries WHERE journal_id = target AND account = 4100 AND credit_cents = charge.amount_cents AND debit_cents = 0) THEN
                        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Electricity charge and journal must agree.',
                            CONSTRAINT = 'ck_electricity_posting';
                    END IF;
                    RETURN NULL;
                END;
                $$;
                CREATE FUNCTION public.check_meter_reading_sequence() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                DECLARE prior record; following record;
                BEGIN
                    SELECT * INTO prior FROM public.meter_readings
                    WHERE landlord_id = NEW.landlord_id AND unit_id = NEW.unit_id AND reading_date < NEW.reading_date
                    ORDER BY reading_date DESC LIMIT 1;
                    SELECT * INTO following FROM public.meter_readings
                    WHERE landlord_id = NEW.landlord_id AND unit_id = NEW.unit_id AND reading_date > NEW.reading_date
                    ORDER BY reading_date LIMIT 1;
                    IF (prior.id IS NOT NULL AND (prior.cumulative_wh >= NEW.cumulative_wh OR
                        NOT EXISTS (SELECT 1 FROM public.electricity_charges WHERE current_reading_id = NEW.id AND previous_reading_id = prior.id))) OR
                       (following.id IS NOT NULL AND (following.cumulative_wh <= NEW.cumulative_wh OR
                        NOT EXISTS (SELECT 1 FROM public.electricity_charges WHERE current_reading_id = following.id AND previous_reading_id = NEW.id))) THEN
                        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Meter readings must be consecutive and charged.',
                            CONSTRAINT = 'ck_meter_reading_sequence';
                    END IF;
                    RETURN NULL;
                END;
                $$;
                CREATE FUNCTION public.prevent_retroactive_tariff() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM public.meter_usage_days
                        WHERE landlord_id = NEW.landlord_id AND usage_date >= NEW.effective_from) THEN
                        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Billed tariff dates are immutable.',
                            CONSTRAINT = 'ck_tariffs_retroactive';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER tr_tariff_insert BEFORE INSERT ON public.tariffs
                    FOR EACH ROW EXECUTE FUNCTION public.prevent_retroactive_tariff();
                CREATE CONSTRAINT TRIGGER ck_meter_reading_sequence AFTER INSERT ON public.meter_readings
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_meter_reading_sequence();
                CREATE CONSTRAINT TRIGGER ck_electricity_journal AFTER INSERT ON public.journals
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_electricity_posting();
                CREATE CONSTRAINT TRIGGER ck_electricity_charge AFTER INSERT ON public.electricity_charges
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_electricity_posting();
                CREATE CONSTRAINT TRIGGER ck_electricity_day AFTER INSERT ON public.meter_usage_days
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_electricity_posting();
                CREATE CONSTRAINT TRIGGER ck_electricity_entry AFTER INSERT ON public.journal_entries
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.check_electricity_posting();
                CREATE TRIGGER tr_electricity_charges_immutable BEFORE UPDATE OR DELETE ON public.electricity_charges
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_electricity_days_immutable BEFORE UPDATE OR DELETE ON public.meter_usage_days
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_electricity_readings_immutable BEFORE UPDATE OR DELETE ON public.meter_readings
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_tariffs_immutable BEFORE UPDATE OR DELETE ON public.tariffs
                    FOR EACH ROW EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_electricity_charges_no_truncate BEFORE TRUNCATE ON public.electricity_charges
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_electricity_days_no_truncate BEFORE TRUNCATE ON public.meter_usage_days
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_electricity_readings_no_truncate BEFORE TRUNCATE ON public.meter_readings
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                CREATE TRIGGER tr_tariffs_no_truncate BEFORE TRUNCATE ON public.tariffs
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_ledger_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER ck_meter_reading_sequence ON public.meter_readings;
                DROP TRIGGER tr_tariff_insert ON public.tariffs;
                DROP TRIGGER ck_electricity_journal ON public.journals;
                DROP TRIGGER ck_electricity_entry ON public.journal_entries;
                DROP TRIGGER ck_electricity_charge ON public.electricity_charges;
                DROP TRIGGER ck_electricity_day ON public.meter_usage_days;
                DROP FUNCTION public.check_electricity_posting();
                DROP FUNCTION public.check_meter_reading_sequence();
                DROP FUNCTION public.prevent_retroactive_tariff();
                """);
            migrationBuilder.DropTable(
                name: "meter_usage_days");

            migrationBuilder.DropTable(
                name: "tariffs");

            migrationBuilder.DropTable(
                name: "electricity_charges");

            migrationBuilder.DropTable(
                name: "meter_readings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_source",
                table: "journals");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_source",
                table: "journals",
                sql: "(source_type IN ('manual', 'rent') AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");
        }
    }
}
