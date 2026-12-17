using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YardLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialRentals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

            migrationBuilder.CreateTable(
                name: "properties",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_properties", x => x.id);
                    table.UniqueConstraint("AK_properties_landlord_id_id", x => new { x.landlord_id, x.id });
                    table.CheckConstraint("ck_properties_owner", "landlord_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_properties_text", "btrim(name) <> '' AND btrim(address) <> ''");
                });

            migrationBuilder.CreateTable(
                name: "tenants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payment_reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    phone_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenants", x => x.id);
                    table.UniqueConstraint("AK_tenants_landlord_id_id", x => new { x.landlord_id, x.id });
                    table.CheckConstraint("ck_tenants_names", "btrim(first_name) <> '' AND btrim(last_name) <> ''");
                    table.CheckConstraint("ck_tenants_owner", "landlord_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_tenants_reference", "payment_reference ~ '^[A-Z0-9][A-Z0-9-]{0,39}$'");
                });

            migrationBuilder.CreateTable(
                name: "units",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    normalized_number = table.Column<string>(type: "text", nullable: false, computedColumnSql: "upper(btrim(number))", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_units", x => x.id);
                    table.UniqueConstraint("AK_units_landlord_id_id", x => new { x.landlord_id, x.id });
                    table.CheckConstraint("ck_units_number", "btrim(number) <> ''");
                    table.ForeignKey(
                        name: "FK_units_properties_landlord_id_property_id",
                        columns: x => new { x.landlord_id, x.property_id },
                        principalTable: "properties",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "leases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    landlord_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    monthly_rent_cents = table.Column<long>(type: "bigint", nullable: false),
                    deposit_cents = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leases", x => x.id);
                    table.CheckConstraint("ck_leases_amounts", "monthly_rent_cents > 0 AND deposit_cents >= 0");
                    table.CheckConstraint("ck_leases_dates", "start_date > DATE '0001-01-01' AND (end_date IS NULL OR end_date >= start_date)");
                    table.ForeignKey(
                        name: "FK_leases_tenants_landlord_id_tenant_id",
                        columns: x => new { x.landlord_id, x.tenant_id },
                        principalTable: "tenants",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_leases_units_landlord_id_unit_id",
                        columns: x => new { x.landlord_id, x.unit_id },
                        principalTable: "units",
                        principalColumns: new[] { "landlord_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_leases_landlord_id_tenant_id",
                table: "leases",
                columns: new[] { "landlord_id", "tenant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_leases_landlord_id_unit_id",
                table: "leases",
                columns: new[] { "landlord_id", "unit_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tenants_landlord_id_payment_reference",
                table: "tenants",
                columns: new[] { "landlord_id", "payment_reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_units_landlord_id_property_id",
                table: "units",
                columns: new[] { "landlord_id", "property_id" });

            migrationBuilder.CreateIndex(
                name: "IX_units_property_id_normalized_number",
                table: "units",
                columns: new[] { "property_id", "normalized_number" },
                unique: true);
            migrationBuilder.Sql("""
                ALTER TABLE leases ADD CONSTRAINT ex_leases_unit_period
                EXCLUDE USING gist (unit_id WITH =, daterange(start_date, end_date, '[]') WITH &&);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "leases");

            migrationBuilder.DropTable(
                name: "tenants");

            migrationBuilder.DropTable(
                name: "units");

            migrationBuilder.DropTable(
                name: "properties");
        }
    }
}
