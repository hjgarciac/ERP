using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Infrastructure.Migrations.Shard
{
    /// <inheritdoc />
    public partial class InitialPlatformTenant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "platform");

            migrationBuilder.CreateTable(
                name: "tenant_parameter",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: true),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    value = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_parameter", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_tenant_parameter_period", "valid_to IS NULL OR valid_to >= valid_from");
                    table.CheckConstraint("ck_tenant_parameter_single_level", "num_nonnulls(company_id, branch_id) <= 1");
                });

            migrationBuilder.CreateTable(
                name: "usage_active_user",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usage_active_user", x => new { x.tenant_id, x.period, x.user_id });
                });

            migrationBuilder.CreateTable(
                name: "usage_alert",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    metric = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    value = table.Column<long>(type: "bigint", nullable: false),
                    included = table.Column<long>(type: "bigint", nullable: false),
                    raised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usage_alert", x => new { x.tenant_id, x.period, x.metric });
                });

            migrationBuilder.CreateTable(
                name: "usage_counter",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    metric = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    value = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usage_counter", x => new { x.tenant_id, x.period, x.metric });
                });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_parameter_current",
                schema: "platform",
                table: "tenant_parameter",
                columns: new[] { "tenant_id", "key", "company_id", "branch_id" },
                unique: true,
                filter: "valid_to IS NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_tenant_parameter_tenant_id_key_valid_from",
                schema: "platform",
                table: "tenant_parameter",
                columns: new[] { "tenant_id", "key", "valid_from" });

            // Escrito a mano: segunda defensa de aislamiento entre tenants (RLS forzada).
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "tenant_parameter");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "usage_counter");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "usage_active_user");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "usage_alert");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "tenant_parameter");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "usage_counter");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "usage_active_user");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "usage_alert");

            migrationBuilder.DropTable(
                name: "tenant_parameter",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "usage_active_user",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "usage_alert",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "usage_counter",
                schema: "platform");
        }
    }
}
