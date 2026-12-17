using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Inventory.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Costing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "company_id",
                schema: "inventory",
                table: "stock_movement",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cost_basis",
                schema: "inventory",
                table: "stock_movement",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_id",
                schema: "inventory",
                table: "stock_movement",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "pair_id",
                schema: "inventory",
                table: "stock_movement",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "value",
                schema: "inventory",
                table: "stock_movement",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cost_layer",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_id = table.Column<long>(type: "bigint", nullable: false),
                    received_on = table.Column<DateOnly>(type: "date", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    remaining = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_layer", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_cost_layer_quantity", "quantity > 0 AND remaining BETWEEN 0 AND quantity");
                });

            migrationBuilder.CreateTable(
                name: "cost_recalculation",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revalued = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_recalculation", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_cost_recalculation_status", "status IN ('pending', 'done', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "cost_revaluation",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_id = table.Column<long>(type: "bigint", nullable: false),
                    cost_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recalculation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    previous_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_revaluation", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "cost_snapshot",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_end = table.Column<DateOnly>(type: "date", nullable: false),
                    cost_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    average_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    last_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_snapshot", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "inventory_alert",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    alert_date = table.Column<DateOnly>(type: "date", nullable: false),
                    affected_movements = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_alert", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_inventory_alert_kind", "kind IN ('cost_recalculated', 'negative_stock')");
                });

            migrationBuilder.CreateTable(
                name: "inventory_period",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    reopened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reopened_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reopen_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_period", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_inventory_period_status", "status IN ('closed', 'reopened')");
                });

            migrationBuilder.CreateTable(
                name: "product_cost",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    average_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    last_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    last_posting_date = table.Column<DateOnly>(type: "date", nullable: true),
                    recost_from = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_cost", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_product_cost_costs", "average_cost >= 0 AND last_cost >= 0");
                });

            migrationBuilder.CreateTable(
                name: "stock_adjustment",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    source_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    posted_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_adjustment", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_adjustment_reason", "reason IN ('physical_count', 'damage', 'loss', 'expiry', 'correction', 'transfer_difference', 'other')");
                    table.CheckConstraint("ck_stock_adjustment_status", "status IN ('pending_approval', 'posted', 'rejected')");
                });

            migrationBuilder.CreateTable(
                name: "stock_count",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    count_date = table.Column<DateOnly>(type: "date", nullable: false),
                    frozen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    adjustment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_count", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_count_status", "status IN ('counting', 'reconciled', 'adjusted', 'cancelled')");
                });

            migrationBuilder.CreateTable(
                name: "stock_snapshot",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_end = table.Column<DateOnly>(type: "date", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_snapshot", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    origin_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transit_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dispatch_date = table.Column<DateOnly>(type: "date", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    closing_adjustment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_transfer_status", "status IN ('in_transit', 'partially_received', 'received', 'closing', 'closed')");
                });

            migrationBuilder.CreateTable(
                name: "stock_adjustment_line",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    adjustment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: true),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    in_transit_to_warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    in_transit_to_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_adjustment_line", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_stock_adjustment_line_stock_adjustment_tenant_id_adjustment~",
                        columns: x => new { x.tenant_id, x.adjustment_id },
                        principalSchema: "inventory",
                        principalTable: "stock_adjustment",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_count_line",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    count_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    theoretical = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    counted = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: true),
                    counted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    counted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    difference = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_count_line", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_count_line_counted", "counted IS NULL OR counted >= 0");
                    table.ForeignKey(
                        name: "fk_stock_count_line_lot_tenant_id_product_id_lot_id",
                        columns: x => new { x.tenant_id, x.product_id, x.lot_id },
                        principalSchema: "inventory",
                        principalTable: "lot",
                        principalColumns: new[] { "tenant_id", "product_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_count_line_stock_count_tenant_id_count_id",
                        columns: x => new { x.tenant_id, x.count_id },
                        principalSchema: "inventory",
                        principalTable: "stock_count",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_line",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    qty_base = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    dispatch_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    received_qty = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    shortage_qty = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_line", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stock_transfer_line_quantities", "received_qty >= 0 AND shortage_qty >= 0 AND received_qty + shortage_qty <= qty_base");
                    table.ForeignKey(
                        name: "fk_stock_transfer_line_stock_transfer_tenant_id_transfer_id",
                        columns: x => new { x.tenant_id, x.transfer_id },
                        principalSchema: "inventory",
                        principalTable: "stock_transfer",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_receipt",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_receipt", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipt_stock_transfer_tenant_id_transfer_id",
                        columns: x => new { x.tenant_id, x.transfer_id },
                        principalSchema: "inventory",
                        principalTable: "stock_transfer",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_receipt_line",
                schema: "inventory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    qty_base = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_receipt_line", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipt_line_stock_transfer_receipt_tenant_i~",
                        columns: x => new { x.tenant_id, x.receipt_id },
                        principalSchema: "inventory",
                        principalTable: "stock_transfer_receipt",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_company",
                schema: "inventory",
                table: "stock_movement",
                columns: new[] { "tenant_id", "company_id", "posting_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_cost",
                schema: "inventory",
                table: "stock_movement",
                columns: new[] { "tenant_id", "cost_id", "posting_date", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_id",
                schema: "inventory",
                table: "stock_movement",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_pair",
                schema: "inventory",
                table: "stock_movement",
                columns: new[] { "tenant_id", "pair_id" },
                filter: "pair_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cost_layer_open",
                schema: "inventory",
                table: "cost_layer",
                columns: new[] { "tenant_id", "cost_id", "received_on", "id" },
                filter: "remaining > 0");

            migrationBuilder.CreateIndex(
                name: "ix_cost_recalculation_company",
                schema: "inventory",
                table: "cost_recalculation",
                columns: new[] { "tenant_id", "company_id", "from_date" },
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_cost_recalculation_pending",
                schema: "inventory",
                table: "cost_recalculation",
                columns: new[] { "tenant_id", "cost_id" },
                unique: true,
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_cost_revaluation_movement",
                schema: "inventory",
                table: "cost_revaluation",
                columns: new[] { "tenant_id", "movement_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_cost_revaluation_recalculation",
                schema: "inventory",
                table: "cost_revaluation",
                columns: new[] { "tenant_id", "recalculation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cost_snapshot_key",
                schema: "inventory",
                table: "cost_snapshot",
                columns: new[] { "tenant_id", "cost_id", "period_end" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cost_snapshot_period",
                schema: "inventory",
                table: "cost_snapshot",
                columns: new[] { "tenant_id", "company_id", "period_end" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_alert_daily",
                schema: "inventory",
                table: "inventory_alert",
                columns: new[] { "tenant_id", "kind", "product_id", "warehouse_id", "alert_date" },
                unique: true,
                filter: "kind = 'negative_stock'");

            migrationBuilder.CreateIndex(
                name: "ix_inventory_alert_open",
                schema: "inventory",
                table: "inventory_alert",
                columns: new[] { "tenant_id", "company_id", "id" },
                filter: "acknowledged_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_inventory_period_month",
                schema: "inventory",
                table: "inventory_period",
                columns: new[] { "tenant_id", "company_id", "starts_on" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_product_cost_key",
                schema: "inventory",
                table: "product_cost",
                columns: new[] { "tenant_id", "product_id", "company_id", "warehouse_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustment_pending",
                schema: "inventory",
                table: "stock_adjustment",
                columns: new[] { "tenant_id", "company_id", "posting_date" },
                filter: "status = 'pending_approval'");

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustment_warehouse",
                schema: "inventory",
                table: "stock_adjustment",
                columns: new[] { "tenant_id", "warehouse_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustment_line_no",
                schema: "inventory",
                table: "stock_adjustment_line",
                columns: new[] { "tenant_id", "adjustment_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_count_warehouse",
                schema: "inventory",
                table: "stock_count",
                columns: new[] { "tenant_id", "warehouse_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_count_line_key",
                schema: "inventory",
                table: "stock_count_line",
                columns: new[] { "tenant_id", "count_id", "product_id", "location_id", "lot_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_stock_count_line_tenant_id_product_id_lot_id",
                schema: "inventory",
                table: "stock_count_line",
                columns: new[] { "tenant_id", "product_id", "lot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_snapshot_period",
                schema: "inventory",
                table: "stock_snapshot",
                columns: new[] { "tenant_id", "company_id", "period_end", "product_id", "warehouse_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_snapshot_product",
                schema: "inventory",
                table: "stock_snapshot",
                columns: new[] { "tenant_id", "product_id", "warehouse_id", "period_end" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_destination",
                schema: "inventory",
                table: "stock_transfer",
                columns: new[] { "tenant_id", "destination_warehouse_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_origin",
                schema: "inventory",
                table: "stock_transfer",
                columns: new[] { "tenant_id", "origin_warehouse_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_line_no",
                schema: "inventory",
                table: "stock_transfer_line",
                columns: new[] { "tenant_id", "transfer_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipt_tenant_id_transfer_id",
                schema: "inventory",
                table: "stock_transfer_receipt",
                columns: new[] { "tenant_id", "transfer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipt_line_tenant_id_receipt_id",
                schema: "inventory",
                table: "stock_transfer_receipt_line",
                columns: new[] { "tenant_id", "receipt_id" });

            // Las columnas nuevas del libro quedan nulas en los movimientos anteriores al costeo: no tienen valor ni llave.
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "product_cost");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "cost_layer");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "cost_recalculation");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "cost_revaluation");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "inventory_alert");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_snapshot");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "cost_snapshot");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "inventory_period");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_adjustment");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_adjustment_line");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_count");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_count_line");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_transfer");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_transfer_line");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_transfer_receipt");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "inventory", table: "stock_transfer_receipt_line");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cost_layer",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "cost_recalculation",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "cost_revaluation",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "cost_snapshot",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "inventory_alert",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "inventory_period",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "product_cost",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_adjustment_line",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_count_line",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_snapshot",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_transfer_line",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_transfer_receipt_line",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_adjustment",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_count",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_transfer_receipt",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_transfer",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "ix_stock_movement_company",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropIndex(
                name: "ix_stock_movement_cost",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropIndex(
                name: "ix_stock_movement_id",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropIndex(
                name: "ix_stock_movement_pair",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropColumn(
                name: "company_id",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropColumn(
                name: "cost_basis",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropColumn(
                name: "cost_id",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropColumn(
                name: "pair_id",
                schema: "inventory",
                table: "stock_movement");

            migrationBuilder.DropColumn(
                name: "value",
                schema: "inventory",
                table: "stock_movement");
        }
    }
}
