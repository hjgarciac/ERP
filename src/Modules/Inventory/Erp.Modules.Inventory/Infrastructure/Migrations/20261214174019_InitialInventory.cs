using System;
using Erp.BuildingBlocks.Maintenance;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Inventory.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "inventory");

            migrationBuilder.CreateTable(
                name: "lot",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lot", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_lot_tenant_id_product_id_id", x => new { x.tenant_id, x.product_id, x.id });
                });

            // A mano: EF no sabe crear tablas particionadas. id con secuencia y no IDENTITY, porque PostgreSQL no deja adjuntar
            // como partición una tabla con columna de identidad.
            migrationBuilder.Sql("""
                CREATE SEQUENCE inventory.stock_movement_id_seq AS bigint;
                CREATE TABLE inventory.stock_movement (
                    tenant_id uuid NOT NULL,
                    created_at timestamp with time zone NOT NULL,
                    id bigint NOT NULL DEFAULT nextval('inventory.stock_movement_id_seq'),
                    product_id uuid NOT NULL,
                    warehouse_id uuid NOT NULL,
                    location_id uuid NULL,
                    lot_id uuid NULL,
                    serial_id uuid NULL,
                    kind character varying(20) NOT NULL,
                    quantity numeric(19,6) NOT NULL,
                    unit character varying(20) NOT NULL,
                    qty_base numeric(19,6) NOT NULL,
                    unit_cost numeric(24,8) NULL,
                    source_type character varying(60) NOT NULL,
                    source_id uuid NOT NULL,
                    source_line_id uuid NULL,
                    posting_date date NOT NULL,
                    rule_set_id uuid NULL,
                    created_by uuid NOT NULL,
                    updated_at timestamp with time zone NULL,
                    updated_by uuid NULL,
                    CONSTRAINT pk_stock_movement PRIMARY KEY (tenant_id, created_at, id),
                    CONSTRAINT ck_stock_movement_qty CHECK (qty_base <> 0 AND sign(quantity) = sign(qty_base)),
                    CONSTRAINT ck_stock_movement_unit_cost CHECK (unit_cost >= 0)
                ) PARTITION BY RANGE (created_at);
                ALTER SEQUENCE inventory.stock_movement_id_seq OWNED BY inventory.stock_movement.id;

                -- El libro no se corrige: un error se compensa con otro movimiento.
                CREATE TRIGGER insert_only BEFORE UPDATE OR DELETE ON inventory.stock_movement
                    FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                """);

            migrationBuilder.CreateTable(
                name: "serial",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_serial", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_serial_location", "location_id IS NULL OR warehouse_id IS NOT NULL");
                    table.CheckConstraint("ck_serial_place", "(status = 'in_stock') = (warehouse_id IS NOT NULL)");
                    table.CheckConstraint("ck_serial_status", "status IN ('in_stock', 'issued')");
                    table.ForeignKey(
                        name: "fk_serial_lot_tenant_id_product_id_lot_id",
                        columns: x => new { x.tenant_id, x.product_id, x.lot_id },
                        principalSchema: "inventory",
                        principalTable: "lot",
                        principalColumns: new[] { "tenant_id", "product_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_balance",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    on_hand = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    reserved = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    in_transit = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_balance", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_balance_in_transit", "in_transit >= 0");
                    table.CheckConstraint("ck_stock_balance_lot", "lot_id IS NULL OR on_hand >= 0");
                    table.CheckConstraint("ck_stock_balance_reserved", "reserved >= 0");
                    table.ForeignKey(
                        name: "fk_stock_balance_lot_tenant_id_product_id_lot_id",
                        columns: x => new { x.tenant_id, x.product_id, x.lot_id },
                        principalSchema: "inventory",
                        principalTable: "lot",
                        principalColumns: new[] { "tenant_id", "product_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_reservation",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    remaining = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_reservation", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_reservation_quantity", "quantity > 0 AND remaining BETWEEN 0 AND quantity");
                    table.CheckConstraint("ck_stock_reservation_remaining", "(status = 'active') = (remaining > 0)");
                    table.CheckConstraint("ck_stock_reservation_status", "status IN ('active', 'consumed', 'released', 'expired')");
                    table.ForeignKey(
                        name: "fk_stock_reservation_lot_tenant_id_product_id_lot_id",
                        columns: x => new { x.tenant_id, x.product_id, x.lot_id },
                        principalSchema: "inventory",
                        principalTable: "lot",
                        principalColumns: new[] { "tenant_id", "product_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_lot_number",
                schema: "inventory",
                table: "lot",
                columns: new[] { "tenant_id", "product_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_serial_number",
                schema: "inventory",
                table: "serial",
                columns: new[] { "tenant_id", "product_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_serial_tenant_id_product_id_lot_id",
                schema: "inventory",
                table: "serial",
                columns: new[] { "tenant_id", "product_id", "lot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_balance_key",
                schema: "inventory",
                table: "stock_balance",
                columns: new[] { "tenant_id", "product_id", "warehouse_id", "location_id", "lot_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_stock_balance_tenant_id_product_id_lot_id",
                schema: "inventory",
                table: "stock_balance",
                columns: new[] { "tenant_id", "product_id", "lot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_balance_warehouse",
                schema: "inventory",
                table: "stock_balance",
                columns: new[] { "tenant_id", "warehouse_id", "product_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_product",
                schema: "inventory",
                table: "stock_movement",
                columns: new[] { "tenant_id", "product_id", "warehouse_id", "posting_date", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_source",
                schema: "inventory",
                table: "stock_movement",
                columns: new[] { "tenant_id", "source_type", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_reservation_expiry",
                schema: "inventory",
                table: "stock_reservation",
                columns: new[] { "tenant_id", "expires_at" },
                filter: "status = 'active'");

            migrationBuilder.CreateIndex(
                name: "ix_stock_reservation_source",
                schema: "inventory",
                table: "stock_reservation",
                columns: new[] { "tenant_id", "source_type", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_reservation_tenant_id_product_id_lot_id",
                schema: "inventory",
                table: "stock_reservation",
                columns: new[] { "tenant_id", "product_id", "lot_id" });

            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "lot");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "serial");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_balance");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_reservation");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_movement");

            // Al final: las particiones copian los índices y las restricciones que ya tenga la tabla.
            migrationBuilder.EnableMonthlyPartitions(schema: "inventory", table: "stock_movement");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "serial",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_balance",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_movement",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_reservation",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "lot",
                schema: "inventory");
        }
    }
}
