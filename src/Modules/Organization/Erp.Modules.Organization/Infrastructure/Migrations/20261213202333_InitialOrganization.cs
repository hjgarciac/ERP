using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialOrganization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "organization");

            migrationBuilder.CreateTable(
                name: "company",
                schema: "organization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    legal_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    base_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    tax_id_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    tax_id = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    tax_id_check_digit = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    localization_package = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    localization_version = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ext = table.Column<string>(type: "jsonb", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_company", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_company_base_currency", "base_currency ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_company_country_code", "country_code ~ '^[A-Z]{2}$'");
                    table.CheckConstraint("ck_company_ext", "jsonb_typeof(ext) = 'object'");
                    table.CheckConstraint("ck_company_localization", "(localization_package IS NULL) = (localization_version IS NULL)");
                    table.CheckConstraint("ck_company_tax_id", "(tax_id IS NULL) = (tax_id_type IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "branch",
                schema: "organization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_branch", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_branch_tenant_id_company_id_id", x => new { x.tenant_id, x.company_id, x.id });
                    table.ForeignKey(
                        name: "fk_branch_company_tenant_id_company_id",
                        columns: x => new { x.tenant_id, x.company_id },
                        principalSchema: "organization",
                        principalTable: "company",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "numbering_series",
                schema: "organization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    prefix = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    range_from = table.Column<long>(type: "bigint", nullable: false),
                    range_to = table.Column<long>(type: "bigint", nullable: true),
                    next_number = table.Column<long>(type: "bigint", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    is_fiscal = table.Column<bool>(type: "boolean", nullable: false),
                    alert_percent = table.Column<int>(type: "integer", nullable: true),
                    alert_days = table.Column<int>(type: "integer", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    last_issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_alert_on = table.Column<DateOnly>(type: "date", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_numbering_series", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_numbering_series_alert", "alert_percent BETWEEN 1 AND 100 AND alert_days >= 0");
                    table.CheckConstraint("ck_numbering_series_next", "next_number >= range_from AND next_number <= range_to + 1");
                    table.CheckConstraint("ck_numbering_series_range", "range_from >= 1 AND range_to >= range_from");
                    table.CheckConstraint("ck_numbering_series_validity", "valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_numbering_series_branch_tenant_id_company_id_branch_id",
                        columns: x => new { x.tenant_id, x.company_id, x.branch_id },
                        principalSchema: "organization",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "company_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "warehouse",
                schema: "organization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    allows_negative_stock = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_warehouse", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_warehouse_type", "type IN ('normal', 'transit', 'virtual')");
                    table.ForeignKey(
                        name: "fk_warehouse_branch_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalSchema: "organization",
                        principalTable: "branch",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "location",
                schema: "organization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_location", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_location_tenant_id_warehouse_id_id", x => new { x.tenant_id, x.warehouse_id, x.id });
                    table.CheckConstraint("ck_location_parent", "parent_id <> id");
                    table.ForeignKey(
                        name: "fk_location_location_tenant_id_warehouse_id_parent_id",
                        columns: x => new { x.tenant_id, x.warehouse_id, x.parent_id },
                        principalSchema: "organization",
                        principalTable: "location",
                        principalColumns: new[] { "tenant_id", "warehouse_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_location_warehouse_tenant_id_warehouse_id",
                        columns: x => new { x.tenant_id, x.warehouse_id },
                        principalSchema: "organization",
                        principalTable: "warehouse",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_branch_code",
                schema: "organization",
                table: "branch",
                columns: new[] { "tenant_id", "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_branch_list",
                schema: "organization",
                table: "branch",
                columns: new[] { "tenant_id", "code", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_company_legal_name",
                schema: "organization",
                table: "company",
                columns: new[] { "tenant_id", "legal_name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_company_tax_id",
                schema: "organization",
                table: "company",
                columns: new[] { "tenant_id", "country_code", "tax_id" },
                unique: true,
                filter: "tax_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_location_code",
                schema: "organization",
                table: "location",
                columns: new[] { "tenant_id", "warehouse_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_location_parent",
                schema: "organization",
                table: "location",
                columns: new[] { "tenant_id", "warehouse_id", "parent_id", "code" });

            migrationBuilder.CreateIndex(
                name: "ix_numbering_series_code",
                schema: "organization",
                table: "numbering_series",
                columns: new[] { "tenant_id", "branch_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_numbering_series_list",
                schema: "organization",
                table: "numbering_series",
                columns: new[] { "tenant_id", "code", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_numbering_series_range",
                schema: "organization",
                table: "numbering_series",
                columns: new[] { "tenant_id", "company_id", "document_type", "prefix" });

            migrationBuilder.CreateIndex(
                name: "ix_numbering_series_tenant_id_company_id_branch_id",
                schema: "organization",
                table: "numbering_series",
                columns: new[] { "tenant_id", "company_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_warehouse_code",
                schema: "organization",
                table: "warehouse",
                columns: new[] { "tenant_id", "branch_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_warehouse_list",
                schema: "organization",
                table: "warehouse",
                columns: new[] { "tenant_id", "code", "id" });

            migrationBuilder.EnableTenantRowLevelSecurity(schema: "organization", table: "company");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "organization", table: "branch");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "organization", table: "warehouse");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "organization", table: "location");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "organization", table: "numbering_series");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "location",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "numbering_series",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "warehouse",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "branch",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "company",
                schema: "organization");
        }
    }
}
