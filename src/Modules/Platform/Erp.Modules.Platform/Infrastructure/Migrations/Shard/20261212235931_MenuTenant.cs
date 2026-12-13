using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Infrastructure.Migrations.Shard
{
    /// <inheritdoc />
    public partial class MenuTenant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "menu_favorite",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_favorite", x => new { x.tenant_id, x.user_id, x.item_code });
                });

            migrationBuilder.CreateTable(
                name: "menu_override",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: true),
                    is_hidden = table.Column<bool>(type: "boolean", nullable: false),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_override", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_menu_override_sort_order", "sort_order >= 0");
                });

            migrationBuilder.CreateTable(
                name: "menu_recent",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_recent", x => new { x.tenant_id, x.user_id, x.item_code });
                });

            migrationBuilder.CreateIndex(
                name: "ix_menu_override_tenant_id_item_code",
                schema: "platform",
                table: "menu_override",
                columns: new[] { "tenant_id", "item_code" },
                unique: true);

            // Escrito a mano: segunda defensa de aislamiento entre tenants (RLS forzada).
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "menu_override");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "menu_favorite");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "menu_recent");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "menu_override");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "menu_favorite");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "menu_recent");

            migrationBuilder.DropTable(
                name: "menu_favorite",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "menu_override",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "menu_recent",
                schema: "platform");
        }
    }
}
