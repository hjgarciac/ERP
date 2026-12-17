using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Currencies.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCurrencies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "currencies");

            migrationBuilder.CreateTable(
                name: "enabled_currency",
                schema: "currencies",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    decimal_places = table.Column<int>(type: "integer", nullable: false),
                    rounding = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_enabled_currency", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_enabled_currency_code", "code ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_enabled_currency_decimal_places", "decimal_places BETWEEN 0 AND 4");
                    table.CheckConstraint("ck_enabled_currency_rounding", "rounding IN ('half_up', 'half_even', 'down')");
                });

            migrationBuilder.CreateTable(
                name: "exchange_rate",
                schema: "currencies",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    to_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    rate_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    value_date = table.Column<DateOnly>(type: "date", nullable: false),
                    value_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    replaces_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    is_void = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchange_rate", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_exchange_rate_currencies", "from_currency <> to_currency");
                    table.CheckConstraint("ck_exchange_rate_rate", "rate > 0");
                    table.CheckConstraint("ck_exchange_rate_source", "(source = 'manual' AND provider_code IS NULL) OR (source = 'automatic' AND provider_code IS NOT NULL)");
                    table.CheckConstraint("ck_exchange_rate_void", "NOT is_void OR (replaces_id IS NOT NULL AND reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_exchange_rate_exchange_rate_tenant_id_replaces_id",
                        columns: x => new { x.tenant_id, x.replaces_id },
                        principalSchema: "currencies",
                        principalTable: "exchange_rate",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rate_type",
                schema: "currencies",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    provider_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rate_type", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_enabled_currency_code",
                schema: "currencies",
                table: "enabled_currency",
                columns: new[] { "tenant_id", "company_id", "code" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rate_date",
                schema: "currencies",
                table: "exchange_rate",
                columns: new[] { "tenant_id", "value_date", "value_time", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rate_latest",
                schema: "currencies",
                table: "exchange_rate",
                columns: new[] { "tenant_id", "rate_type", "from_currency", "to_currency", "value_date", "value_time" });

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rate_replaces",
                schema: "currencies",
                table: "exchange_rate",
                columns: new[] { "tenant_id", "replaces_id" },
                unique: true,
                filter: "replaces_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rate_slot",
                schema: "currencies",
                table: "exchange_rate",
                columns: new[] { "tenant_id", "from_currency", "to_currency", "rate_type", "value_date", "value_time" },
                unique: true,
                filter: "replaces_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_rate_type_code",
                schema: "currencies",
                table: "rate_type",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.EnableTenantRowLevelSecurity(schema: "currencies", table: "enabled_currency");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "currencies", table: "rate_type");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "currencies", table: "exchange_rate");

            // Una tasa no cambia, tampoco con SQL directo: hay documentos calculados con ella.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION currencies.protect_exchange_rate() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path = pg_catalog, pg_temp
                AS $function$
                BEGIN
                    RAISE EXCEPTION 'La tasa % no se puede cambiar: se corrige con otra', OLD.id
                        USING ERRCODE = 'restrict_violation';
                END
                $function$;
                CREATE TRIGGER protect_exchange_rate BEFORE UPDATE OR DELETE ON currencies.exchange_rate
                    FOR EACH ROW EXECUTE FUNCTION currencies.protect_exchange_rate();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "enabled_currency",
                schema: "currencies");

            migrationBuilder.DropTable(
                name: "exchange_rate",
                schema: "currencies");

            migrationBuilder.DropTable(
                name: "rate_type",
                schema: "currencies");

            migrationBuilder.Sql("DROP FUNCTION currencies.protect_exchange_rate();");
        }
    }
}
