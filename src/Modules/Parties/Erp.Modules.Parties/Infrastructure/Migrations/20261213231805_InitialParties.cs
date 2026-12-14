using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Parties.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialParties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "parties");

            // Con SQL y no en el modelo: al guardar el snapshot, Npgsql pierde el esquema y ve cambios pendientes siempre.
            migrationBuilder.Sql(
                """
                CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;
                CREATE EXTENSION IF NOT EXISTS btree_gin WITH SCHEMA public;
                """);

            // Sin tildes ni mayúsculas. La usa la columna generada search_text: cambiarla exige regenerar la columna.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION parties.fold(value text) RETURNS text
                LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
                AS $$ SELECT lower(regexp_replace(normalize(value, NFD), '[\u0300-\u036F]', '', 'g')) $$;
                """);

            migrationBuilder.CreateTable(
                name: "party",
                schema: "parties",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    id_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    id_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    id_check_digit = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    first_name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    middle_name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    last_name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    second_last_name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    legal_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    trade_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    display_name = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    search_text = table.Column<string>(type: "text", nullable: false, computedColumnSql: "parties.fold(display_name || ' ' || coalesce(trade_name, '') || ' ' || id_number || coalesce(id_check_digit, ''))", stored: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_party_kind", "kind IN ('person', 'organization')");
                    table.CheckConstraint("ck_party_names", "CASE kind WHEN 'person' THEN first_name IS NOT NULL AND last_name IS NOT NULL AND legal_name IS NULL ELSE legal_name IS NOT NULL END");
                });

            migrationBuilder.CreateTable(
                name: "party_address",
                schema: "parties",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    line = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    municipality_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_address", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_party_address_country", "country_code ~ '^[A-Z]{2}$'");
                    table.ForeignKey(
                        name: "fk_party_address_party_tenant_id_party_id",
                        columns: x => new { x.tenant_id, x.party_id },
                        principalSchema: "parties",
                        principalTable: "party",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_contact",
                schema: "parties",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    position = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_contact", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_party_contact_party_tenant_id_party_id",
                        columns: x => new { x.tenant_id, x.party_id },
                        principalSchema: "parties",
                        principalTable: "party",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_role",
                schema: "parties",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    payment_term_days = table.Column<int>(type: "integer", nullable: true),
                    price_list_id = table.Column<Guid>(type: "uuid", nullable: true),
                    credit_limit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    credit_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    salesperson_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_role", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_party_role_credit", "(credit_limit IS NULL) = (credit_currency IS NULL) AND credit_limit >= 0");
                    table.CheckConstraint("ck_party_role_payment_term", "payment_term_days BETWEEN 0 AND 3650");
                    table.CheckConstraint("ck_party_role_role", "role IN ('customer', 'supplier', 'employee', 'carrier', 'salesperson')");
                    table.ForeignKey(
                        name: "fk_party_role_party_tenant_id_party_id",
                        columns: x => new { x.tenant_id, x.party_id },
                        principalSchema: "parties",
                        principalTable: "party",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_party_role_party_tenant_id_salesperson_id",
                        columns: x => new { x.tenant_id, x.salesperson_id },
                        principalSchema: "parties",
                        principalTable: "party",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_tax_attribute",
                schema: "parties",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    is_voided = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_tax_attribute", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_party_tax_attribute_validity", "valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_party_tax_attribute_party_tenant_id_party_id",
                        columns: x => new { x.tenant_id, x.party_id },
                        principalSchema: "parties",
                        principalTable: "party",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_party_display_name",
                schema: "parties",
                table: "party",
                columns: new[] { "tenant_id", "display_name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_party_id_number",
                schema: "parties",
                table: "party",
                columns: new[] { "tenant_id", "id_type", "id_number" });

            migrationBuilder.CreateIndex(
                name: "ix_party_identification",
                schema: "parties",
                table: "party",
                columns: new[] { "tenant_id", "company_id", "id_type", "id_number" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_party_search",
                schema: "parties",
                table: "party",
                columns: new[] { "tenant_id", "search_text" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "uuid_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_party_address_tenant_id_party_id",
                schema: "parties",
                table: "party_address",
                columns: new[] { "tenant_id", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_party_contact_tenant_id_party_id",
                schema: "parties",
                table: "party_contact",
                columns: new[] { "tenant_id", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_party_role_party",
                schema: "parties",
                table: "party_role",
                columns: new[] { "tenant_id", "party_id", "role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_party_role_role",
                schema: "parties",
                table: "party_role",
                columns: new[] { "tenant_id", "role", "party_id" },
                filter: "is_active");

            migrationBuilder.CreateIndex(
                name: "ix_party_role_tenant_id_salesperson_id",
                schema: "parties",
                table: "party_role",
                columns: new[] { "tenant_id", "salesperson_id" });

            migrationBuilder.CreateIndex(
                name: "ix_party_tax_attribute_timeline",
                schema: "parties",
                table: "party_tax_attribute",
                columns: new[] { "tenant_id", "party_id", "key", "valid_from" },
                unique: true,
                filter: "NOT is_voided");

            migrationBuilder.EnableTenantRowLevelSecurity(schema: "parties", table: "party");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "parties", table: "party_role");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "parties", table: "party_contact");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "parties", table: "party_address");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "parties", table: "party_tax_attribute");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "party_address",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "party_contact",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "party_role",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "party_tax_attribute",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "party",
                schema: "parties");

            migrationBuilder.Sql("DROP FUNCTION parties.fold(text);");
        }
    }
}
